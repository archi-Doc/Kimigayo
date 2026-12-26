// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;
using Xunit.Sdk;

namespace XunitTest;

/// <summary>A5's Loan stratum on MIR (SPEC 15.6; design A3 with its 12 errata; docs/dev/DECISIONS.md R4-M57): each rule with valid and
/// invalid programs, through the problems <see cref="MirBorrows"/> adds over every body view of a built program, each as its function and
/// the first line of its subject.</summary>
public sealed partial class MirBorrowsTest(ITestOutputHelper output)
{
    private const string Prelude = """
        func inspect<T>(value: ref/T) => ()
        func pin(slot: ref/(ref/i32 during a)) -> ref/i32 during slot => slot@follow
        func keep(value: ref/i32) -> ref/i32 during value => value
        func put(slot: uniq/(ref/i32 during a), value: ref/i32 during a) => slot@follow = value
        func put4(slot: uniq/(uniq/(uniq/(uniq/(ref/i32 during a) during c) during d) during e), value: ref/i32 during a) => slot@follow@follow@follow@follow = value
        func size(value: ref/i32) -> i32 => value@follow
        func two(a: uniq/Pair, b: ref/Pair) => ()
        func both(a: ref/Pair, b: ref/Pair) => ()
        func split(a: uniq/i32, b: ref/i32) => ()
        func setN(s: uniq/S, n: i32) => s.n = n
        func setM(m: uniq/i32) => m@follow = 1
        func keepT<T>(value: uniq/T) -> uniq/T during value => value
        func give(a: uniq/i32, b: i32) => ()
        func stop() -> bool => false
        func save(slot: uniq/(ref/Data during s), value: ref/Data during s) -> bool => true
        struct Pair
            public var a: i32 = 1
            public var b: i32 = 2
            public init() => ()
        struct S {a}
            public var r: ref/i32 during a
            public var n: i32 = 0
            public var m: i32 = 0
            public init(r: ref/i32 during a) => self.r = r
        struct S3 {a}
            public var rs: ref/(uniq/i32 during a) during a
            public init(rs: ref/(uniq/i32 during a) during a) => self.rs = rs
        struct U {a}
            public var p: uniq/i32 during a
            public init(p: uniq/i32 during a) => self.p = p
        struct T39 {o}
            public var p: uniq/Array<i32> during o
            public init(p: uniq/Array<i32> during o) => self.p = p
        struct Task
            public var value: i32
            public init(value: i32) => self.value = value
        struct Inner
            public var v: i32 = 0
            public init() => ()
            public func takeWith(self: uniq/Self, f: i32) -> i32 => f
        struct H {a}
            public var inner: uniq/Inner during a
            public init(inner: uniq/Inner during a) => self.inner = inner
        struct D {a}
            public var r: uniq/i32 during a
            public init(r: uniq/i32 during a) => self.r = r
            drop
                self.r@follow = 0
        struct C {a}
            public var r: uniq/Array<i32> during a
            public init(r: uniq/Array<i32> during a) => self.r = r
            drop
                self.r@follow.clear()
        struct Q {a}
            public var r: uniq/i32 during a
            public var q: ref/i32 during a
            public init(r: uniq/i32 during a, q: ref/i32 during a)
                self.r = r
                self.q = q
            drop
                self.r@follow = 0
        struct R {a}
            public var r: ref/i32 during a
            public init(r: ref/i32 during a) => self.r = r
            drop => ()
        struct Tree
            public var value: i32 = 0
            public var children: Array<Tree> = []
            public init() => ()
            public func child(self: uniq/Self, i: i32) -> uniq/Tree during self => self.children[i]@uniq
        struct Data
            public var value: i32 = 0
            public var count: i32 = 0
            public init() => ()
        enum Packet {a}
            Data(Data)
            Link(ref/Data during a)
            Empty
        struct Holder {a}
            public var saved: ref/Data during a
            public init(saved: ref/Data during a) => self.saved = saved
        enum Choice
            Data(i32)
            Empty
        struct Nest<T>
            public var value: T
            public var next: Option<rc/Nest<(T, T)>> = .None
            public init(value: T) => self.value = value@move

        """;

    // The callees and Types of the rows on the values an access takes (A3 E13): by-value and named-argument callees, pair-layer callees,
    // a Copy struct with a by-value receiver, a setter, an unbound reference's receiver declared after a parameter, and holders that
    // refer to their own parts.
    private const string Order = """
        func give2(a: i32, b: i32) => ()
        func give2T<T>(a: T, b: i32) => ()
        func giveR(a: ref/i32, b: i32) => ()
        func giveS(a: uniq/i32, b: ref/i32) => ()
        func peek<T>(x: ref/T) -> i32 => 1
        func runF<F>(f: F, n: i32) => ()
        func inner11<s/T>(a: s/T, b: i32) -> ()
            s is ref or uniq
            return
        func inner2<s/T>(a: ref/(s/T), b: s/T) -> ()
            s is ref or uniq
            return
        func inner3<s/T>(a: s/T, b: ref/(s/T)) -> ()
            s is ref or uniq
            return
        func inner9<s/T>(a: s/T, b: s/T) -> ()
            s is ref or uniq
            return
        func innerR<s/T>(a: s/T, b: ref/T) -> ()
            s is ref or uniq
            return
        struct SU {a}
            public var r: uniq/i32 during a
            public var n: i32 = 0
            public init(r: uniq/i32 during a) => self.r = r
        struct Q2 {a}
            public var r: uniq/i32 during a
            public var n: i32 = 0
            public init(r: uniq/i32 during a) => self.r = r
            drop
                self.r@follow = 0
        struct S7 {a}
            public var r: uniq/i32 during a
            public var q: ref/i32 during a
            public init(r: uniq/i32 during a, q: ref/i32 during a)
                self.r = r
                self.q = q
        struct S5 {a}
            public var r: ref/i32 during a
            public init(r: ref/i32 during a) => self.r = r
        struct W5 {a}
            public var p: uniq/S5{b} during a
                origin b.a == a
            public var q: uniq/(ref/i32 during a) during a
            public init(p: uniq/S5{b} during a, q: uniq/(ref/i32 during a) during a)
                origin b.a == a
                self.p = p
                self.q = q
        struct Gauge
            public var level: i32 = 0
                set(value: i32) -> ()
                    storage = value
            public init() => ()
        struct Box
            public var v: i32 = 0
            public init() => ()
            public func f(a: ref/Box, self: ref/Self) => ()
        struct Num
            Self is Copy
            public var v: i32 = 0
            public init() => ()
            public func plus(self: Self, o: Num) -> i32 => 1

        """;

    // The callees of the rows on a call's stores (A3 E16): stores through two and three exclusive layers, a raw pointer and a Field, from
    // one part's reference into another, out of a taken-out layer-1 reference into its own storage, a depth-3 sibling copy; callees that
    // store nothing; loops over an exclusive parameter and a Field, then an append.
    private const string Stores = """
        func put2(slot: uniq/(uniq/(ref/i32 during a) during c), value: ref/i32 during a) => slot@follow@follow = value
        func put3(slot: uniq/(uniq/(uniq/(ref/i32 during a) during c) during d), value: ref/i32 during a) => slot@follow@follow@follow = value
        func putRaw(slot: uniq/(raw/(ref/i32 during a)), value: ref/i32 during a)
            unsafe => slot@follow[0] = value
        func moveIn(pair: uniq/(uniq/(ref/i32 during a) during c, ref/i32 during a)) => pair@follow.0@follow = pair@follow.1
        func keep4(slot: uniq/(ref/(ref/i32 during a) during c), value: ref/i32 during a) => ()
        func peek2(slot: uniq/(uniq/(ref/i32 during q) during c), n: i32 = 1) => ()
        struct Box2<T> {c}
            public var r: uniq/T during c
            public init(r: uniq/T during c) => self.r = r
        func putBox(box: uniq/(Box2<ref/i32 during a> during c), value: ref/i32 during a) => box.r@follow = value
        func takeOut(p: uniq/(Option<uniq/(S during a) during a>) during d)
            match Kimi.Intrinsics.exchange(p@follow@uniq, with: .None)
                .Some(let q) => q.r = q.n@ref
                .None => ()
        func keepOut(p: uniq/(Option<uniq/(S during a) during a>) during d) => ()
        func copyOver(q: uniq/(uniq/(ref/i32 during a) during c, uniq/(ref/i32 during a) during c))
            let v: ref/i32 during a = q@follow.1@follow
            q@follow.0@follow = v
        func copyDeep(p: uniq/(uniq/(uniq/(ref/i32 during a) during c, uniq/(ref/i32 during a) during c) during e) during f)
            copyOver(p@follow@follow@uniq)
        func bumpAll(values: uniq/Array<i32>)
            for v in values
                v@follow = v@follow + 1
            values.append(0)
        struct Bag
            public var items: Array<i32> = []
            public init() => ()
            public func bump(self: uniq/Self)
                for v in self.items
                    _ = v@follow
                self.items.append(0)

        """;

    // A Guard with a drop, and a layer over `a` with a Field without an initializer, so no constructor unless LayerInit declares one
    // (PLAN G215's l_ and d_ twins; SPEC 6.3.6).
    private const string LayerShapes = "struct LayerGuard {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n" +
        "    drop => ()\nstruct LayerHost {a}\n    public let p: ref/i32 during a\n";

    private const string LayerInit = "    public init(p: ref/i32 during a) => self.p = p\n";

    // Raw C's B1d twins `pick` and `pick-opt`: a copy read through two shared layers, of a kept Type or of its Case payload.
    private static readonly Dictionary<string, string> SafeChainForms = new()
    {
        ["pick"] = """
            func pick<T>(p: ref/(ref/T during b)) -> T
                T is Copy
                return p@follow@follow@copy

            func inspect<T>(value: T) => ()

            func g()
                var z: Array<i32> = [1]
                let a = z@ref
                let b = a@ref
                let r = pick<ref/Array<i32>>(p: b@ref)
                z = [2]
                inspect(r)

            public func main() => g()
            """,
        ["pickOpt"] = """
            func pickOpt<T>(p: ref/(ref/Option<T> during b)) -> Option<T>
                T is Copy
                return p@follow@follow@copy

            func inspect<T>(value: T) => ()

            func g()
                var z: Array<i32> = [1]
                let o: Option<ref/Array<i32>> = .Some(z@ref)
                let a = o@ref
                let r = pickOpt<ref/Array<i32>>(p: a@ref)
                z = [2]
                inspect(r)

            public func main() => g()
            """,
    };

    /// <summary>Gets the variants of the SPEC examples these rules decide: family F3's, SPEC 14.8.3's, 15.6.6's and 15.6.7's, and
    /// 15.6.4's calls (family F1; rule R).</summary>
    public static TheoryData<string> SpecVariants => [.. DiagnosticCorpus.SpecCases
        .Where(static x => x.Family == "F3" || x.Section is "14.8.3" or "15.6.6" or "15.6.7" || x is { Section: "15.6.4", Family: "F1" })
        .SelectMany(static x => x.Variants.Select((_, i) => $"{x.Name}/{i}"))];

    // The codes of A5's Loan stratum (A3 5's A6 table, the rows its rules decide).
    private static DiagnosticCode[] LoanCodes => [DiagnosticCode.ComparisonLoanConflict_Kd, DiagnosticCode.CallReservationConflict_Kd,
        DiagnosticCode.CallActivationConflict_Kd, DiagnosticCode.PlacementActivationConflict_Kd];

    // SPEC 4.8.1, 15.6 (G597): a view's storage is its receiver's, so the Loans its elements hold end with the view's last use: a fixed
    // array, an Array and a Slice of references, each read through a whole view and a prefix view, and written while an element is live.
    [Fact]
    public void AViewHoldsItsReceiversElementLoans()
        => Assert.Equal(
            ["fixedWrite: x = 5", "arrayWrite: x = 5", "sliceWrite: x = 5"],
            Problems("""
                func fixedRead(i: isize)
                    var x = 1
                    var y = 2
                    var arr: [2 of ref/i32] = [x@ref, y@ref]
                    let s = arr[..]
                    inspect(s[i])
                func fixedWrite(i: isize)
                    var x = 1
                    var y = 2
                    var arr: [2 of ref/i32] = [x@ref, y@ref]
                    let s = arr[..1]
                    let e = s[i]
                    x = 5
                    inspect(e)
                func arrayRead(i: isize)
                    var x = 1
                    var y = 2
                    var arr: Array<ref/i32> = [x@ref, y@ref]
                    let s = arr[..]
                    inspect(s[i])
                func arrayWrite(i: isize)
                    var x = 1
                    var y = 2
                    var arr: Array<ref/i32> = [x@ref, y@ref]
                    let s = arr[..^1]
                    let e = s[i]
                    x = 5
                    inspect(e)
                func sliceRead(i: isize)
                    var x = 1
                    var y = 2
                    var arr: Array<ref/i32> = [x@ref, y@ref]
                    let t = arr[1..]
                    let s = t[..]
                    inspect(s[i])
                func sliceWrite(i: isize)
                    var x = 1
                    var y = 2
                    var arr: Array<ref/i32> = [x@ref, y@ref]
                    let t = arr[1..]
                    let s = t[..1]
                    let e = s[i]
                    x = 5
                    inspect(e)
                """));

    // SPEC 4.8.4, 5.6, 15.6 (DECISIONS R4-M40, R4-M63's amendment; raw C plan B1a): `x[r]` is `x.slice(r)`, a Slice during the shared
    // borrow of an array or during a Slice's source, so a range selection's Slice reaches what its backing reaches and no storage the body
    // does not own of its own; a written `Raw.slice`, whose result Origin is a fresh anchor tied to no argument, reaches it, and so does a
    // Slice of a parameter. Each form passes spare (r's Loan) and a pointer into a Slice's elements to `stash`. V from B1a (S2-h3: a raw
    // argument retains nothing): stash stores nothing, so every form is valid at `kk = 2`, with values dead after (direct, tuple, dynamic)
    // or used after (usedAfter, subUsedAfter, readAfter), and with the pointer into storage the body does not own (written, writtenSub,
    // parameter, parameterArray). values holds raw pointers, so it is a holder by its Type (a Loan-free array is one once exposed:
    // MirBorrowsTest.Exposed's fSliceKeepDirectOk).
    [Fact]
    public void ARawArgumentBesideARangeSelectionRetainsNothing()
        => Assert.Empty(
            Problems("""
                func stash(slot: raw/(raw/u8), value: raw/u8) => ()
                func usev(v: ref/[2 of raw/u8]) => ()
                func direct()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let sl = values[..]
                    let p = sl[0]@raw
                    stash(p, spare)
                    kk = 2
                func usedAfter()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let sl = values[..]
                    let p = sl[0]@raw
                    stash(p, spare)
                    kk = 2
                    usev(values@ref)
                func tuple()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    var other: raw/u8 = null
                    let values: [2 of raw/u8] = [null, null]
                    let sl = values[..]
                    var o = (sl, other@raw)
                    stash(o.1, spare)
                    kk = 2
                func subUsedAfter()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let sl = values[..]
                    let part = sl[0..1]
                    let p = part[0]@raw
                    stash(p, spare)
                    kk = 2
                    usev(values@ref)
                func dynamic()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: Array<raw/u8> = [null, null]
                    let sl = values[0..1]
                    let p = sl[0]@raw
                    stash(p, spare)
                    kk = 2
                func readAfter()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    let sl = values[..]
                    let p = sl[0]@raw
                    stash(p, spare)
                    kk = 2
                    let z = sl[1]
                func written()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    unsafe
                        let sl = Raw.slice(values[0]@raw, 2)
                        let p = sl[0]@raw
                        stash(p, spare)
                    kk = 2
                func writtenSub()
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let values: [2 of raw/u8] = [null, null]
                    unsafe
                        let sl = Raw.slice(values[0]@raw, 2)
                        let part = sl[0..1]
                        let p = part[0]@raw
                        stash(p, spare)
                    kk = 2
                func parameter(src: Slice<raw/u8>)
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let part = src[0..1]
                    let p = part[0]@raw
                    stash(p, spare)
                    kk = 2
                func parameterArray(arr: ref/[2 of raw/u8])
                    var kk: u8 = 1
                    let r = kk@uniq
                    var spare: raw/u8 = r@follow@raw
                    let sl = arr@follow[..]
                    let p = sl[0]@raw
                    stash(p, spare)
                    kk = 2
                """));

    // SPEC 15.6, 15.6.2: an access conflicts with a Loan live after it that it hits: a write, a Move or an exclusive borrow with any Loan
    // of an overlapping Place, a read or a shared borrow with an exclusive one; Loans end with their last use, and distinct Fields are
    // disjoint.
    [Fact]
    public void AnAccessConflictsWithALiveLoanItHits()
        => Assert.Equal(
            ["sharedThenWrite: x = 2", "readUnderUnique: x", "twoUnique: x@uniq", "sameField: p.a = 3", "moveWhileShared: s"],
            Problems("""
                func sharedThenWrite()
                    var x = 1
                    let r = x@ref
                    x = 2
                    inspect(r)
                func writeAfterLastUse()
                    var x = 1
                    let r = x@ref
                    inspect(r)
                    x = 2
                func readUnderShared()
                    var x = 1
                    let r = x@ref
                    let y = x
                    inspect(r)
                func readUnderUnique()
                    var x = 1
                    let r = x@uniq
                    let y = x
                    inspect(r)
                func twoUnique()
                    var x = 1
                    let a = x@uniq
                    let b = x@uniq
                    inspect(a)
                func disjointFields()
                    var p = Pair.init()
                    let r = p.a@uniq
                    p.b = 3
                    inspect(r)
                func sameField()
                    var p = Pair.init()
                    let r = p.a@uniq
                    p.a = 3
                    inspect(r)
                func moveWhileShared()
                    let s = "text"
                    let r = s@ref
                    let t = s@move
                    inspect(r)
                """));

    // SPEC 15.6.2, 15.1.3 (D-910): paths compare step by step and stop at the first pair proven neither disjoint nor the same: an index
    // other than a constant one (15.1.3's literal on a fixed-array element, however the array is reached) is Unproven, so no later Field
    // or Tuple element proves them disjoint; an Array's element has no constant index. With r = ps[0].a@ref live, a write, update,
    // exclusive borrow, `replace` or `swap` of another part of an Array element conflicts (a1-a3, a5-a9, a13, a17, r16, r38; a18
    // through a stored reference), and so does a fixed array's at a runtime index (a10-a12, a16, r18 with one variable); a second exclusive
    // borrow meets the first at the selection's guard and at its own borrow (a14, a15). Equal constant indices with distinct Fields and
    // distinct constants stay disjoint (v1, v2, v6), also through a reference (r26, r27) and of a length parameter (r28, r29, r39, r40),
    // as do shared Loans (v3, v8, v11), a `for` item's reference (v4), Dictionary values read shared (v5), a Copy (v9), tryGetPairUniq's
    // pair (v10, SPEC 4.8.5), distinct roots (v13) and Loans that ended (v7, v12, v14).
    [Fact]
    public void AnUnprovenIndexStepProvesNoLaterStepDisjoint()
        => Assert.Equal(
            [
                "a1: ps[0].b += 1 PlacementActivationConflict_Kd", "a2: ps[0].b = 5", "a3: ps[1].b += 1 PlacementActivationConflict_Kd",
                "a5: ps[0].b@uniq",
                "a6: Kimi.Intrinsics.replace(ps[0].b@uniq, with: 3) CallActivationConflict_Kd",
                "a7: ts[0].1 += 1 PlacementActivationConflict_Kd", "a8: ps[0].b += 1 PlacementActivationConflict_Kd",
                "a9: vs[0][1] += 1 PlacementActivationConflict_Kd", "a10: fs[j].b += 1 PlacementActivationConflict_Kd",
                "a11: ts[j].1 += 1 PlacementActivationConflict_Kd", "a12: m[j][1] += 1 PlacementActivationConflict_Kd",
                "a13: Kimi.Intrinsics.swap(ps[0].a@uniq, ps[0].b@uniq) CallReservationConflict_Kd", "a14: ps[0]", "a14: ps[0].b@uniq",
                "a15: fs[j]", "a15: fs[j].b@uniq", "a16: fs[0].b += 1 PlacementActivationConflict_Kd",
                "a17: m[0][0].b += 1 PlacementActivationConflict_Kd", "a18: hs[0].b += 1 PlacementActivationConflict_Kd",
                "r16: ts[0].1.b += 1 PlacementActivationConflict_Kd", "r18: fs[i].b += 1 PlacementActivationConflict_Kd",
                "r38: g[0][0].b += 1 PlacementActivationConflict_Kd",
            ],
            Problems("""
                func touchI(value: uniq/i32) => ()
                func a1()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    ps[0].b += 1
                    inspect(r)
                func a2()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    ps[0].b = 5
                    inspect(r)
                func a3()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    ps[1].b += 1
                    inspect(r)
                func a5()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    let u = ps[0].b@uniq
                    inspect(r)
                    touchI(u)
                func a6()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    Kimi.Intrinsics.replace(ps[0].b@uniq, with: 3)
                    inspect(r)
                func a7()
                    var ts: Array<(i32, i32)> = [(1, 2)]
                    let r = ts[0].0@ref
                    ts[0].1 += 1
                    inspect(r)
                func a8(ps: uniq/Array<Pair>)
                    let r = ps[0].a@ref
                    ps[0].b += 1
                    inspect(r)
                func a9()
                    var vs: Array<[2 of i32]> = [[1, 2]]
                    let r = vs[0][0]@ref
                    vs[0][1] += 1
                    inspect(r)
                func a10(i: isize, j: isize)
                    var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                    let r = fs[i].a@ref
                    fs[j].b += 1
                    inspect(r)
                func a11(i: isize, j: isize)
                    var ts: [2 of (i32, i32)] = [(1, 2), (3, 4)]
                    let r = ts[i].0@ref
                    ts[j].1 += 1
                    inspect(r)
                func a12(i: isize, j: isize)
                    var m: [2 of [2 of i32]] = [[1, 2], [3, 4]]
                    let r = m[i][0]@ref
                    m[j][1] += 1
                    inspect(r)
                func a13()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    Kimi.Intrinsics.swap(ps[0].a@uniq, ps[0].b@uniq)
                func a14()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let u = ps[0].a@uniq
                    let w = ps[0].b@uniq
                    touchI(u)
                    touchI(w)
                func a15(i: isize, j: isize)
                    var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                    let u = fs[i].a@uniq
                    let w = fs[j].b@uniq
                    touchI(u)
                    touchI(w)
                func a16(i: isize)
                    var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                    let r = fs[i].a@ref
                    fs[0].b += 1
                    inspect(r)
                func a17()
                    var m: Array<Array<Pair>> = [[Pair.init()]]
                    let r = m[0][0].a@ref
                    m[0][0].b += 1
                    inspect(r)
                func a18()
                    var rs: [2 of Pair] = [Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq]
                    let r = hs[0]@follow.a@ref
                    hs[0].b += 1
                    inspect(r)
                func v1()
                    var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                    let r = fs[0].a@ref
                    fs[0].b += 1
                    fs[0].b = 3
                    inspect(r)
                func v2()
                    var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                    let r = fs[0].a@ref
                    fs[1].a += 1
                    fs[1].b = 3
                    inspect(r)
                func v3()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let s = ps[0..2]
                    let r = s[0].a@ref
                    let q = s[1].b@ref
                    inspect(r)
                    inspect(q)
                func v4()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    for p in ps@uniq
                        let r = p.a@ref
                        p.b += 1
                        inspect(r)
                func v5()
                    var d: Dictionary<i32, Pair> = [1: Pair.init()]
                    let r = d[1].a@ref
                    let q = d[1].b@ref
                    inspect(r)
                    inspect(q)
                    d[1].b += 1
                func v6()
                    var m: [2 of [2 of i32]] = [[1, 2], [3, 4]]
                    let r = m[0][0]@ref
                    m[0][1] += 1
                    m[1][0] += 1
                    inspect(r)
                func v7(ps: uniq/Array<Pair>)
                    let r = ps[0].a@ref
                    inspect(r)
                    ps[0].b += 1
                func v8()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    let q = ps[1].b@ref
                    inspect(r)
                    inspect(q)
                func v9()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let x = ps[0].a
                    ps[0].b += 1
                    inspect(x@ref)
                func v10()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    match ps.tryGetPairUniq(first: 0, second: 1)
                        .Some(let pair)
                            let r = pair.0.a@ref
                            pair.1.b += 1
                            inspect(r)
                        .None => ()
                func v11(i: isize, j: isize)
                    var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                    let r = fs[i].a@ref
                    let q = fs[j].b@ref
                    inspect(r)
                    inspect(q)
                func v12()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    inspect(r)
                    ps[1].b = 4
                    ps[0].b += 1
                func v13(p: uniq/Array<Pair>, q: uniq/Array<Pair>)
                    let r = p[0].a@ref
                    q[0].b += 1
                    inspect(r)
                func v14(ps: uniq/Array<Pair>)
                    for p in ps
                        let r = p.a@ref
                        inspect(r)
                    ps[0].b += 1
                func r16()
                    var ts: Array<(Pair, Pair)> = [(Pair.init(), Pair.init())]
                    let r = ts[0].0.a@ref
                    ts[0].1.b += 1
                    inspect(r)
                func r18(i: isize, j: isize)
                    var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                    let r = fs[i].a@ref
                    fs[i].b += 1
                    inspect(r)
                func r26(fs: uniq/[2 of Pair])
                    let r = fs[0].a@ref
                    fs[0].b += 1
                    inspect(r)
                func r27(fs: uniq/[2 of Pair])
                    let r = fs[0].a@ref
                    fs[1].a += 1
                    inspect(r)
                func r28<length N>(fs: uniq/[N of Pair])
                    let r = fs[0].a@ref
                    fs[0].b += 1
                    inspect(r)
                func r29<length N>(fs: uniq/[N of Pair])
                    let r = fs[0].a@ref
                    fs[1].b += 1
                    inspect(r)
                func r38()
                    var g: [2 of Array<Pair>] = [[Pair.init()], [Pair.init()]]
                    let r = g[0][0].a@ref
                    g[0][0].b += 1
                    inspect(r)
                func r39<length N>()
                    var fs: [N of (i32, i32)] = [N of (1, 2)]
                    let r = fs[0].0@ref
                    fs[0].1 += 1
                    inspect(r)
                func r40<length N>()
                    var fs: [N of (i32, i32)] = [N of (1, 2)]
                    let r = fs[0].0@ref
                    fs[1].1 += 1
                    inspect(r)
                """));

    // SPEC 15.1.3, 15.6.2 (D-910): an out-of-range literal is still a constant index (it forms no Move Path, and Binding warns that its
    // bounds check fails), so equal constants with distinct Fields (r03) and distinct constants (r04, r05: also the same Field) are
    // disjoint; a runtime index beside one is Unproven (r05i).
    [Fact]
    public void AnOutOfRangeLiteralIsAConstantIndex()
    {
        var c = MirBuildTest.Compile(Prelude + """
            func r03()
                var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                let r = fs[5].a@ref
                fs[5].b += 1
                inspect(r)
            func r04()
                var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                let r = fs[0].a@ref
                fs[5].b += 1
                inspect(r)
            func r05()
                var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                let r = fs[0].a@ref
                fs[5].a += 1
                inspect(r)
            func r05i(i: isize)
                var fs: [2 of Pair] = [Pair.init(), Pair.init()]
                let r = fs[i].a@ref
                fs[5].b += 1
                inspect(r)
            """);
        Assert.All(c.Binding.Issues, static x => Assert.Equal(DiagnosticCode.PositionAlwaysFails_Kd, x.Code));
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        new Stratum(c.Types).Run(program);
        Assert.Equal(["r05i: fs[5].b += 1 PlacementActivationConflict_Kd"], Problems(c, program, LoanCodes));
    }

    // SPEC 4.7.1, 15.6.2, 15.6.3 (D-920): an Array's element is the referent of its `index` or `indexUniq` call, which borrows the whole
    // Array, so a Borrow through it carries that call's receiver Loan of the Array, past the element's Deref too. With r =
    // hs[0]@follow.a@ref live (hs: Array<uniq/Pair>), a write, `replace` or destruction of any element or of the Array conflicts (e01-e05,
    // the storage end x03), through a local reference (e10), a parameter (w01), inside a fixed array (e11) or an Array (e12, w20), and of
    // a fixed array's element inside an Array (w09); with q = hs[0]@follow@uniq live, an access of the Array that selects no element
    // conflicts too (w15, w16, x07), and a write of another element meets q at the selection's guard and at the write (e07, e08, as a14
    // and a15 above). A destroying `replace` of the Array writes it, so a Loan through its element is met there, not by err(destroy): a
    // shared one at the activation (x01), an exclusive one at the reservation's formation (x02). A fixed array's element stays a built-in
    // projection (v01-v05, w10, x03v: not reached past its Deref, the Move Path's destruction ends the Loan); valid stay shared beside
    // shared (v07-v09, w08, w19), a reservation's shared reads (w12, w13), a Deref above the Array (v10, w17), distinct Fields before the
    // element (v12, w18), Slices (v13), index calls (UniqSlice, Dictionary: v14, v15, w05, w07) and Loans that ended (v06, v16, w02,
    // w11); the other controls keep their records (e06, e09, e13-e17, w03, w06, w14, w21).
    [Fact]
    public void AnArrayElementLoanIsMetAtItsReceiver()
        => Assert.Equal(
            [
                "e01: hs[1] = rs[2]@uniq", "e02: hs[0] = rs[2]@uniq",
                "e03: Kimi.Intrinsics.replace(hs[1]@uniq, with: rs[2]@uniq) CallActivationConflict_Kd", "e04: hs = [rs[2]@uniq]",
                "e05: Kimi.Intrinsics.replace(hs@uniq, with: [rs[2]@uniq]) CallActivationConflict_Kd", "e06: hs[1]@follow.b = 5", "e07: hs[1]",
                "e07: hs[1] = rs[2]@uniq", "e08: hs[1]", "e08: hs[1] = rs[2]@uniq", "e09: ts[1].1 += 1 PlacementActivationConflict_Kd",
                "e10: hs[1] = rs[2]@uniq", "e11: g[0][1] = rs[4]@uniq", "e12: m[1] = [rs[2]@uniq]", "e13: u[1] CallActivationConflict_Kd",
                "e14: u = qs.sliceUniq()", "e15: d[2] CallActivationConflict_Kd", "e16: ps[1].b = 3", "e17: ps = [Pair.init()]",
                "w01: hs[1] = x@move", "w03: hs[1] = rs[2]@uniq", "w06: d[1] CallActivationConflict_Kd", "w09: vs[0][1] = rs[2]@uniq",
                "w14: cs[0].setR(cs[1].b@ref) CallActivationConflict_Kd", "w15: hs.length", "w16: hs = [rs[2]@uniq]", "w20: m[0][0] = rs[2]@uniq",
                "w21: hs@ref", "x01: Kimi.Intrinsics.replace(arr@uniq, with: [DropR.init(r: y@uniq)]) CallActivationConflict_Kd", "x02: arr@uniq",
                "x03: var hs: Array<uniq/Pair> = [rs[0]@uniq]", "x07: hs@uniq",
            ],
            Problems("""
                func touchP(value: uniq/Pair) => ()
                struct HP
                    public var hs: Array<Pair> = []
                    public var n: i32 = 0
                    public init() => ()
                struct Cell
                    public var a: i32 = 1
                    public var b: i32 = 2
                    public init() => ()
                    public func setA(self: uniq/Self, v: i32) => self.a = v
                    public func setR(self: uniq/Self, v: ref/i32) => ()
                    public func setN(self: uniq/Self, v: isize) => ()
                struct DropR {a}
                    public var r: uniq/i32 during a
                    public init(r: uniq/i32 during a) => self.r = r
                    drop
                        self.r@follow = 0
                func e01()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    hs[1] = rs[2]@uniq
                    inspect(r)
                func e02()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    hs[0] = rs[2]@uniq
                    inspect(r)
                func e03()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    Kimi.Intrinsics.replace(hs[1]@uniq, with: rs[2]@uniq)
                    inspect(r)
                func e04()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    hs = [rs[2]@uniq]
                    inspect(r)
                func e05()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    Kimi.Intrinsics.replace(hs@uniq, with: [rs[2]@uniq])
                    inspect(r)
                func e06()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    hs[1]@follow.b = 5
                    inspect(r)
                func e07()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let q = hs[0]@follow@uniq
                    hs[1] = rs[2]@uniq
                    inspect(q)
                func e08()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let q = hs[0]
                    hs[1] = rs[2]@uniq
                    inspect(q)
                func e09()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var ts: Array<(uniq/Pair, i32)> = [(rs[0]@uniq, 1), (rs[1]@uniq, 2)]
                    let r = ts[0].0@follow.a@ref
                    ts[1].1 += 1
                    inspect(r)
                func e10()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs0: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    var hs = hs0@uniq
                    let r = hs[0]@follow.a@ref
                    hs[1] = rs[2]@uniq
                    inspect(r)
                func e11()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var g: [2 of Array<uniq/Pair>] = [[rs[0]@uniq, rs[1]@uniq], [rs[2]@uniq, rs[3]@uniq]]
                    let r = g[0][0]@follow.a@ref
                    g[0][1] = rs[4]@uniq
                    inspect(r)
                func e12()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var m: Array<Array<uniq/Pair>> = [[rs[0]@uniq], [rs[1]@uniq]]
                    let r = m[0][0]@follow.a@ref
                    m[1] = [rs[2]@uniq]
                    inspect(r)
                func e13()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    var u = hs.sliceUniq()
                    let r = u[0]@follow.a@ref
                    u[1] = rs[2]@uniq
                    inspect(r)
                func e14()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    var qs: Array<Pair> = [Pair.init()]
                    var u = ps.sliceUniq()
                    let r = u[0].a@ref
                    u = qs.sliceUniq()
                    inspect(r)
                func e15()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var d: Dictionary<i32, uniq/Pair> = [1: rs[0]@uniq, 2: rs[1]@uniq]
                    let r = d[1]@follow.a@ref
                    d[2] = rs[2]@uniq
                    inspect(r)
                func e16()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let s = ps[0..2]
                    let r = s[0].a@ref
                    ps[1].b = 3
                    inspect(r)
                func e17()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    ps = [Pair.init()]
                    inspect(r)
                func v01()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: [2 of uniq/Pair] = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    hs[1] = rs[2]@uniq
                    inspect(r)
                func v02()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: [2 of uniq/Pair] = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    hs[0] = rs[2]@uniq
                    inspect(r)
                func v03()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: [2 of uniq/Pair] = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    Kimi.Intrinsics.replace(hs[1]@uniq, with: rs[2]@uniq)
                    inspect(r)
                func v04()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: [2 of uniq/Pair] = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    hs = [rs[2]@uniq, rs[3]@uniq]
                    inspect(r)
                func v05()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: [2 of uniq/Pair] = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    Kimi.Intrinsics.replace(hs@uniq, with: [rs[2]@uniq, rs[3]@uniq])
                    inspect(r)
                func v06()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    inspect(r)
                    hs[1] = rs[2]@uniq
                func v07()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    let q = hs[1]@follow.b@ref
                    inspect(r)
                    inspect(q)
                func v08()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    let x = hs[1]@follow.b
                    inspect(r)
                    inspect(x@ref)
                func v09()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    let n = hs.length
                    inspect(r)
                    inspect(n@ref)
                func v10()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    var hs2: Array<uniq/Pair> = [rs[2]@uniq]
                    var p = hs@uniq
                    let r = p[0]@follow.a@ref
                    p = hs2@uniq
                    inspect(r)
                func v11()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var g: [2 of Array<uniq/Pair>] = [[rs[0]@uniq, rs[1]@uniq], [rs[2]@uniq, rs[3]@uniq]]
                    let r = g[0][0]@follow.a@ref
                    g[1][0] = rs[4]@uniq
                    inspect(r)
                func v12()
                    var h = HP.init()
                    h.hs.append(Pair.init())
                    let r = h.hs[0].a@ref
                    h.n = 3
                    inspect(r)
                func v13()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    var s = ps[0..2]
                    let r = s[0].a@ref
                    s = ps[1..2]
                    inspect(r)
                func v14()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    var u = hs.sliceUniq()
                    let r = u[0]@follow.a@ref
                    inspect(r)
                    u[1] = rs[2]@uniq
                func v15()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var d: Dictionary<i32, uniq/Pair> = [1: rs[0]@uniq, 2: rs[1]@uniq]
                    let r = d[1]@follow.a@ref
                    inspect(r)
                    d[2] = rs[2]@uniq
                func v16()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    inspect(r)
                    hs = [rs[2]@uniq]
                func w01(hs: uniq/Array<uniq/Pair during a>, x: uniq/Pair during a)
                    let r = hs[0]@follow.a@ref
                    hs[1] = x@move
                    inspect(r)
                func w02(hs: uniq/Array<uniq/Pair during a>, x: uniq/Pair during a)
                    let r = hs[0]@follow.a@ref
                    inspect(r)
                    hs[1] = x@move
                func w03()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let s = hs[0..2]
                    let r = s[0]@follow.a@ref
                    hs[1] = rs[2]@uniq
                    inspect(r)
                func w05()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    var u = hs.sliceUniq()
                    let r = u[0]@follow.a@ref
                    let q = u[1]@follow.b@ref
                    inspect(r)
                    inspect(q)
                func w06()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var d: Dictionary<i32, Array<uniq/Pair>> = [1: [rs[0]@uniq, rs[1]@uniq]]
                    let r = d[1][0]@follow.a@ref
                    d[1][1] = rs[2]@uniq
                    inspect(r)
                func w07()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var d: Dictionary<i32, Array<uniq/Pair>> = [1: [rs[0]@uniq, rs[1]@uniq]]
                    let r = d[1][0]@follow.a@ref
                    let q = d[1][1]@follow.b@ref
                    inspect(r)
                    inspect(q)
                func w08()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    let x = ps[1].b
                    let q = ps[0].b@ref
                    inspect(r)
                    inspect(q)
                    inspect(x@ref)
                func w09()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var vs: Array<[2 of uniq/Pair]> = [[rs[0]@uniq, rs[1]@uniq]]
                    let r = vs[0][0]@follow.a@ref
                    vs[0][1] = rs[2]@uniq
                    inspect(r)
                func w10()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var f: [2 of [2 of uniq/Pair]] = [[rs[0]@uniq, rs[1]@uniq], [rs[2]@uniq, rs[3]@uniq]]
                    let r = f[0][0]@follow.a@ref
                    f[0][1] = rs[4]@uniq
                    inspect(r)
                func w11()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let r = hs[0]@follow.a@ref
                    inspect(r)
                    hs[0] = rs[2]@uniq
                    let q = hs[0]@follow.b@ref
                    inspect(q)
                func w12()
                    var cs: Array<Cell> = [Cell.init(), Cell.init()]
                    cs[0].setA(cs[1].b)
                func w13()
                    var cs: Array<Cell> = [Cell.init(), Cell.init()]
                    cs[0].setN(cs.length)
                func w14()
                    var cs: Array<Cell> = [Cell.init(), Cell.init()]
                    cs[0].setR(cs[1].b@ref)
                func w15()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let q = hs[0]@follow@uniq
                    let n = hs.length
                    touchP(q)
                    inspect(n@ref)
                func w16()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let q = hs[0]@follow@uniq
                    hs = [rs[2]@uniq]
                    touchP(q)
                func w17()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    var hs2: Array<uniq/Pair> = [rs[2]@uniq]
                    var p = hs@uniq
                    let q = p[0]@follow@uniq
                    p = hs2@uniq
                    touchP(q)
                func w18(h: uniq/HP)
                    let r = h.hs[0].a@ref
                    h.n = 3
                    inspect(r)
                func w19()
                    var ps: Array<Pair> = [Pair.init(), Pair.init()]
                    let r = ps[0].a@ref
                    let s = ps[0..2]
                    inspect(s)
                    inspect(r)
                func w20()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var m: Array<Array<uniq/Pair>> = [[rs[0]@uniq, rs[1]@uniq]]
                    let r = m[0][1]@follow.a@ref
                    m[0][0] = rs[2]@uniq
                    inspect(r)
                func w21()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let q = hs[0]@follow@uniq
                    inspect(hs@ref)
                    touchP(q)
                func x01()
                    var x = 1
                    var y = 2
                    var arr: Array<DropR> = [DropR.init(r: x@uniq)]
                    let c = arr[0].r@follow@ref
                    Kimi.Intrinsics.replace(arr@uniq, with: [DropR.init(r: y@uniq)])
                    inspect(c)
                func x02()
                    var x = 1
                    var y = 2
                    var arr: Array<DropR> = [DropR.init(r: x@uniq)]
                    let q = arr[0].r@follow@uniq
                    Kimi.Intrinsics.replace(arr@uniq, with: [DropR.init(r: y@uniq)])
                    inspect(q@follow)
                func x03()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var other = 2
                    var v = other@ref
                    label b: do
                        var hs: Array<uniq/Pair> = [rs[0]@uniq]
                        v = hs[0]@follow.a@ref
                    inspect(v)
                func x03v()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var other = 2
                    var v = other@ref
                    label b: do
                        var hs: [1 of uniq/Pair] = [rs[0]@uniq]
                        v = hs[0]@follow.a@ref
                    inspect(v)
                func x07()
                    var rs: [5 of Pair] = [Pair.init(), Pair.init(), Pair.init(), Pair.init(), Pair.init()]
                    var hs: Array<uniq/Pair> = [rs[0]@uniq, rs[1]@uniq]
                    let q = hs[0]@follow@uniq
                    Kimi.Intrinsics.replace(hs@uniq, with: [rs[2]@uniq])
                    touchP(q)
                """));

    // SPEC 15.6, 15.6.1, 15.2.3 (PLAN G405): a Loan is live while a value that carries it may be used, and the carriers are the borrow,
    // its Copies, references derived from it and the aggregates, Closures or storage holding one of these; Origin regions and `outlives`
    // relations never keep a Loan live (15.6), so 15.6.1's Liveness puts a later use of a value whose Type names `y` only in y's Origin's
    // region, and a signature's or Type's Origins are dependencies that imply no Loan (15.2.3). `x = 7` is therefore valid while a Closure,
    // a Function value, an empty Option, a Tuple holding the Closure or a nested function names `y` but holds nothing of it (each also
    // called before the write), and while a Function value whose result names `y` returns what its argument carries; a value holding `y`
    // (`.Some(y)`, a `[y]` capture) carries its Loan, so the write conflicts.
    [Fact]
    public void ATypeThatNamesALocalOriginKeepsNoLoanLive()
        => Assert.Equal(
            ["someCarryingY: x = 7", "closureCapturingY: x = 7"],
            Problems("""
                func take(s: Option<ref/i32 during a>) -> i32 => 0
                func closureNamingYButCarryingNothing() -> i32
                    var x = 5
                    let y = x@ref
                    var z = 1
                    let w = z@ref
                    let h = func [] (p: ref/(ref/i32 during y)) -> i32 => p@follow@follow
                    x = 7
                    return h(w@ref)
                func closureNamingYCalledBeforeTheWrite() -> i32
                    var x = 5
                    let y = x@ref
                    var z = 1
                    let w = z@ref
                    let h = func [] (p: ref/(ref/i32 during y)) -> i32 => p@follow@follow
                    let v = h(w@ref)
                    x = 7
                    return v
                func functionTypeNamingYButCarryingNothing() -> i32
                    var x = 5
                    let y = x@ref
                    var z = 1
                    let w = z@ref
                    let f: (ref/(ref/i32 during y)) -> i32 = func (p) => p@follow@follow
                    x = 7
                    return f(w@ref)
                func functionTypeNamingYCalledBeforeTheWrite() -> i32
                    var x = 5
                    let y = x@ref
                    var z = 1
                    let w = z@ref
                    let f: (ref/(ref/i32 during y)) -> i32 = func (p) => p@follow@follow
                    let v = f(w@ref)
                    x = 7
                    return v
                func noneNamingYButCarryingNothing() -> i32
                    var x = 5
                    let y = x@ref
                    let s: Option<ref/i32 during y> = .None
                    x = 7
                    return take(s)
                func someCarryingY() -> i32
                    var x = 5
                    let y = x@ref
                    let s: Option<ref/i32 during y> = .Some(y)
                    x = 7
                    return take(s)
                func functionTypeResultNamingY() -> i32
                    var x = 5
                    let y = x@ref
                    var z = 1
                    let w = z@ref
                    let f: (ref/(ref/i32 during y)) -> ref/i32 during y = func (p) => p@follow
                    x = 7
                    let r = f(w@ref)
                    return r@follow
                func tupleHoldingAClosureNamingY() -> i32
                    var x = 5
                    let y = x@ref
                    var z = 1
                    let w = z@ref
                    let h = func [] (p: ref/(ref/i32 during y)) -> i32 => p@follow@follow
                    let t = (h@move, 1)
                    x = 7
                    return t.0(w@ref)
                func nestedFunctionNamingY() -> i32
                    var x = 5
                    let y = x@ref
                    var z = 1
                    let w = z@ref
                    func g(p: ref/(ref/i32 during y)) -> i32 => p@follow@follow
                    let h = g
                    x = 7
                    return h(w@ref)
                func closureCapturingY() -> i32
                    var x = 5
                    let y = x@ref
                    let h = func [y] () -> i32 => y@follow
                    x = 7
                    return h()
                """));

    // SPEC 4.3.3, 4.4.2, 15.6 (DECISIONS R4-M81): a fill holds its value's Loans, at a generic length (which may be positive), at a
    // constant one and at length 0 (the owner's Q2: the value is acquired once even then), so a write while the array lives conflicts
    // (fail-before: the generic fill was an Opaque value and the zero-length one had no operand, neither a problem).
    [Fact]
    public void AFillCarriesItsValuesLoans()
        => Assert.Equal(
            ["generic: x = 2", "constant: x = 2", "zero: x = 2"],
            Problems("""
                func generic<length N>()
                    var x = 1
                    let a = [N of x@ref]
                    x = 2
                    let b = a
                func constant()
                    var x = 1
                    let a = [3 of x@ref]
                    x = 2
                    let b = a
                func zero()
                    var x = 1
                    let a = [0 of x@ref]
                    x = 2
                    let b = a
                func afterLastUse()
                    var x = 1
                    let a = [3 of x@ref]
                    let b = a
                    x = 2
                """));

    // SPEC 15.1.6, 15.6 (DECISIONS R5-M38): a pattern binding of a Never payload borrows the subject in place and keeps that Loan, so a
    // write to the subject while the binding lives conflicts, in an arm that never runs too.
    [Fact]
    public void ANeverPayloadBindingKeepsItsLoan()
        => Assert.Equal(
            ["written: s = NeverErr.Ok(1)"],
            Problems("""
                enum NeverErr
                    Ok(i32)
                    Err(Never)
                func written(r: NeverErr) -> i32
                    var s = r@move
                    return match s
                        .Ok(let v) => v
                        .Err(let e)
                            s = NeverErr.Ok(1)
                            _ = e
                            yield 0
                func unwritten(r: NeverErr) -> i32
                    var s = r@move
                    return match s
                        .Ok(let v) => v
                        .Err(let e)
                            _ = e
                            yield 0
                """));

    // SPEC 14.9, 14.10.3 (F10): Loans flow forward over every path, joined at heads, around loops into the next iteration, and into code
    // only the checks reach; a holder reassigned before its next use carries nothing across. Every check applies in the assumed state: a
    // Loan formed after a `return` conflicts there (formedAfterReturn), one whose last use precedes the write does not (afterReturnEnded);
    // a write after a `return` with no live Loan is accepted (checkOnlyWrite, PLAN G106's check-only row) and one after `$abort` meets a
    // live Loan (abortedWrite); an unreachable parameter's referent is checked as a local is (deadParameter, deadParameterEnded; STATUS's
    // former R1 limit).
    [Fact]
    public void LoansFlowOverJoinsLoopsAndCheckOnlyCode()
        => Assert.Equal(
            ["loopCarry: x = 3", "joined: x = 3", "afterReturn: x = 2", "formedAfterReturn: x = 2", "abortedWrite: x = \"new\"", "deadParameter: p@follow = 5"],
            Problems("""
                func loopCarry(flag: bool)
                    var x = 1
                    var y = 2
                    var r = y@ref
                    while flag
                        x = 3
                        inspect(r)
                        r = x@ref
                func loopReassigned(flag: bool)
                    var x = 1
                    var y = 2
                    var r = y@ref
                    while flag
                        inspect(r)
                        x = 3
                        r = x@ref
                func joined(ready: bool)
                    var x = 1
                    var y = 2
                    let r = if ready => x@ref else => y@ref
                    x = 3
                    inspect(r)
                func afterReturn() -> i32
                    var x = 1
                    let r = x@ref
                    return 1
                    x = 2
                    inspect(r)
                    return 2
                func afterReturnEnded() -> i32
                    var x = 1
                    let r = x@ref
                    return 1
                    inspect(r)
                    x = 2
                    return 2
                func formedAfterReturn() -> i32
                    var x = 1
                    return 1
                    let r = x@ref
                    x = 2
                    inspect(r)
                    return 2
                func checkOnlyWrite()
                    var x = "s"
                    return
                    x = "new"
                    inspect(x@ref)
                func abortedWrite()
                    var x = "s"
                    let r = x@ref
                    $abort("t")
                    x = "new"
                    inspect(r)
                func deadParameter(p: uniq/i32) -> i32
                    return 1
                    let c = p@follow@uniq
                    p@follow = 5
                    c@follow = 2
                    return 2
                func deadParameterEnded(p: uniq/i32) -> i32
                    return 1
                    let c = p@follow@uniq
                    c@follow = 2
                    p@follow = 5
                    return 2
                """));

    // SPEC 15.6.3 (R2): a Reborrow carries the Loans of every reference it follows, so its parent's Place stays in use while it lives; a
    // read through the parent is an access of the child's Place; a parameter's referent is storage the body does not own (Φ_E).
    [Fact]
    public void AReborrowCarriesItsParents()
        => Assert.Equal(
            ["parentRead: x", "readThroughParent: h@follow + 1", "parentWrite: h@follow = 5", "parameterReborrow: p@follow = 5", "parameterField: p.n = 3"],
            Problems("""
                func parentRead()
                    var x = 1
                    var h = x@uniq
                    let c = h@follow@uniq
                    let v = x
                    c@follow = 2
                func parentReadAfter()
                    var x = 1
                    var h = x@uniq
                    let c = h@follow@uniq
                    c@follow = 2
                    let v = x
                func readThroughParent()
                    var x = 1
                    var h = x@uniq
                    let c = h@follow@uniq
                    let y = h@follow + 1
                    c@follow = 2
                func copiedThrough()
                    var x = 1
                    let h = x@ref
                    let y = h@follow + 1
                    x = 3
                    inspect(y)
                func parentWrite()
                    var x = 1
                    var h = x@uniq
                    let c = h@follow@uniq
                    h@follow = 5
                    c@follow = 2
                func parameterReborrow(p: uniq/i32)
                    let c = p@follow@uniq
                    p@follow = 5
                    c@follow = 2
                func parameterReborrowEnded(p: uniq/i32)
                    let c = p@follow@uniq
                    c@follow = 2
                    p@follow = 5
                func parameterField(p: uniq/S)
                    let v = p.n@ref
                    p.n = 3
                    inspect(v)
                """));

    // SPEC 3.5.1, 15.6.3: a bare read of a holder of `uniq/i32` is a Reborrow, a child Loan whose access path the holder prefixes, so
    // Moving the holder while the child is live is an error, whether the holder is a parameter or a local, the child is written or only read
    // after the Move, or a Closure captures it; a child used before the Move or never, and a Copy of a shared `ref` holder, are valid.
    // PLAN G268: before H5 the old analysis accepted the four errors (its Loans were keyed by the root referent; frozen, D5).
    [Fact]
    public void MovingAHolderConflictsWithItsLiveReborrow()
        => Assert.Equal(
            ["parameterHolder: value", "localHolder: value", "readAfterMove: value", "capturedHolder: value"],
            Problems("""
                func parameterHolder(value: uniq/i32)
                    let first = value
                    let m = value@move
                    first@follow += 1
                func parameterHolderUsedBefore(value: uniq/i32)
                    let first = value
                    first@follow += 1
                    let m = value@move
                func parameterHolderUnused(value: uniq/i32)
                    let first = value
                    let m = value@move
                func localHolder()
                    var x: i32 = 1
                    let value = x@uniq
                    let first = value
                    let m = value@move
                    first@follow += 1
                func localHolderUnused()
                    var x: i32 = 1
                    let value = x@uniq
                    let first = value
                    let m = value@move
                func sharedHolder(value: ref/i32) -> i32
                    let first = value
                    let m = value@move
                    return first@follow
                func readAfterMove(value: uniq/i32) -> i32
                    let first = value
                    let m = value@move
                    return first@follow
                func capturedHolder(value: uniq/i32)
                    var bump = func [value] () => value@follow += 1
                    let m = value@move
                    bump()
                func capturedHolderCalledBefore(value: uniq/i32)
                    var bump = func [value] () => value@follow += 1
                    bump()
                    let m = value@move
                """));

    // SPEC 15.6, 15.6.4 (A3's transit, 25a, 25b, 29c): a value a location stores into a holder live after it is checked with its access,
    // so storing what borrows the destination into it is an error, unless the destination is dead; a write through a reference stores
    // into the holders its Loans name (P10). `pin`'s result is `ref/i32 during slot`, so by rule R (SPEC 15.6.4, the signature alone;
    // DECISIONS Q34, which replaces R4-M154's reading of what such a result can hold) it carries the argument's Loan, and selfStore and
    // partStore store a borrow of their destination into it.
    [Fact]
    public void AStoredValueIsCheckedInTransit()
        => Assert.Equal(
            ["selfStore: x = pin(x@ref)", "partStore: s.r = pin(s.r@ref)", "throughStore: x = 3"],
            Problems("""
                func selfStore(y: ref/i32)
                    var x = y
                    x = pin(x@ref)
                    inspect(x)
                func selfStoreDead(y: ref/i32)
                    var x = y
                    x = pin(x@ref)
                func partStore()
                    var x = 1
                    var s = S.init(r: x@ref)
                    s.r = pin(s.r@ref)
                    inspect(s)
                func partStoreDead()
                    var x = 1
                    var s = S.init(r: x@ref)
                    s.r = pin(s.r@ref)
                func throughStore()
                    var x = 1
                    var y = 2
                    var slot = y@ref
                    let p = slot@uniq
                    p@follow = x@ref
                    x = 3
                    inspect(slot)
                func throughStoreEnded()
                    var x = 1
                    var y = 2
                    var slot = y@ref
                    let p = slot@uniq
                    p@follow = x@ref
                    inspect(slot)
                    x = 3
                """));

    // SPEC 15.6 (rule R, PLAN G3008): each Origin in a local's Type is one of its own, so what a store through one part of a holder brings
    // enters the Origins behind that part alone: through t.1 into q, a fixed Origin, whose Loans live to the end of the body
    // (tupleParameter); through t.0 into local, which no use follows, whatever t's other part reaches (tupleLocal, tupleSibling, tupleOwned,
    // tupleOwnedOnly); a Borrow of a local holder writes into that holder (direct).
    [Fact]
    public void StorageTheBodyDoesNotOwnFollowsItsHolder()
        => Assert.Equal(
            ["tupleParameter: v@follow = 9"],
            Problems("""
                func direct<s/T>(value: s/T, other: s/T, x: T)
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    var link = slot@uniq
                    let child = v
                    link@follow = child@move
                    _ = slot@follow
                    v@follow = x
                func tupleLocal(value: uniq/i32 during q, w: uniq/i32 during q, w2: uniq/(uniq/i32 during q) during p)
                    var v = value@move
                    var local = w@move
                    var t = (local@uniq, w2@move)
                    let child = v
                    t.0@follow = child@move
                    _ = local@follow
                    v@follow = 9
                func tupleParameter(value: uniq/i32 during q, w: uniq/i32 during q, w2: uniq/(uniq/i32 during q) during p)
                    var v = value@move
                    var local = w@move
                    var t = (local@uniq, w2@move)
                    let child = v
                    t.1@follow = child@move
                    _ = local@follow
                    v@follow = 9
                func tupleSibling(value: uniq/i32 during q, w: uniq/i32 during q)
                    var v = value@move
                    var local = w@move
                    var other: i32 = 3
                    var loc2 = other@uniq
                    var t = (local@uniq, loc2@uniq)
                    let child = v
                    t.0@follow = child@move
                    _ = local@follow
                    v@follow = 9
                    _ = loc2@follow
                func tupleOwned(value: uniq/i32 during q, w2: uniq/(uniq/i32 during q) during p)
                    var v = value@move
                    var n2: i32 = 0
                    var local = n2@uniq
                    var t = (local@uniq, w2@move)
                    let child = v
                    t.0@follow = child@move
                    _ = local@follow
                    v@follow = 9
                func tupleOwnedOnly(value: uniq/i32 during q)
                    var v = value@move
                    var n2: i32 = 0
                    var n3: i32 = 0
                    var local = n2@uniq
                    var local3 = n3@uniq
                    var t = (local@uniq, local3@uniq)
                    let child = v
                    t.0@follow = child@move
                    _ = local@follow
                    v@follow = 9
                """));

    // SPEC 15.6.4: a call's result and the storage it writes carry the Loans of the inputs its contract lets them retain (TyCtxt.Retains),
    // and nothing else.
    [Fact]
    public void ACallCarriesWhatItRetains()
        => Assert.Equal(
            ["retained: x = 2", "stored: x = 3"],
            Problems("""
                func retained()
                    var x = 1
                    let r = keep(x@ref)
                    x = 2
                    inspect(r)
                func notRetained()
                    var x = 1
                    let n = size(x@ref)
                    x = 2
                    inspect(n)
                func stored()
                    var x = 1
                    var y = 2
                    var slot = y@ref
                    put(slot@uniq, x@ref)
                    x = 3
                    inspect(slot)
                """));

    // SPEC 8.11.3 rule 1 (the adopted proposal Abstract Calls Reach by Paths): an abstract call reaches its inputs' Places by path, as a
    // concrete call does, so an earlier result kept across a later call of the same or another value is no conflict; a LendingIterator
    // item that names `step` keeps the receiver Loan of its call, which the next call meets.
    [Fact]
    public void AnAbstractCallReachesByPaths()
        => Assert.Equal(
            ["lend: it"],
            Problems("""
                contract Take
                    associate Item
                    func take(self: uniq/Self) -> Option<Self.Item>
                func takeTwo<S>(source: uniq/S) -> (Option<S.Item>, Option<S.Item>)
                    S is Take
                    let first = source.take()
                    let second = source.take()
                    return (first@move, second@move)
                func zip<I>(left: uniq/I, right: uniq/I) -> (Option<I.Item>, Option<I.Item>)
                    I is Iterator
                    let a = right.next()
                    let b = left.next()
                    return (a@move, b@move)
                func lend<L>(it: uniq/L)
                    L is LendingIterator
                    let first = it.next()
                    let second = it.next()
                    inspect(first)
                """));

    // SPEC 15.6.4 (DECISIONS BU-1): a value stored into writable storage brings its whole Type, so Array<rc/S>.append stores the borrow
    // its element's payload holds into the Array, below the rc layer: a write of the borrowed Place while the Array is used later errs; a
    // read, or a write before the append, does not.
    [Fact]
    public void ACallStoresBelowAnRcLayer()
        => Assert.Equal(
            ["appended: x = 2"],
            Problems("""
                func appended()
                    var x = 1
                    var e: Array<rc/S> = []
                    e.append(Kimi.Intrinsics.makeRc(S.init(r: x@ref)))
                    x = 2
                    inspect(e@ref)
                func appendedRead()
                    var x = 1
                    var e: Array<rc/S> = []
                    e.append(Kimi.Intrinsics.makeRc(S.init(r: x@ref)))
                    inspect(x@ref)
                    inspect(e@ref)
                func writtenBefore()
                    var x = 1
                    var e: Array<rc/S> = []
                    x = 2
                    e.append(Kimi.Intrinsics.makeRc(S.init(r: x@ref)))
                    inspect(e@ref)
                """));

    // SPEC 15.6, 15.6.2, 15.6.4 (A3 E16; rule R, PLAN G3008): a call passes an argument's Loans along the relations of its signature, past each
    // exclusive layer, a struct's Field and a parameter's referent (E), as its direct twin's store does, so a write of the stored borrow's
    // Place while the route is used errs: through two or three layers, a Box2's Field, a moved parameter's route and one part's reference into
    // another (acrossLayers); S's one Origin a, at which the layer-1 reference stands too, brings s's own Loan into s whether the callee
    // stores through it (takenOut) or not (keptOut); a depth-3 sibling copy (siblingCopy, s2e) and a local's borrow stored through a
    // parameter's route (escapes, v1: b's end). The route's own Loan stands at the Origin of its exclusive layer alone, which the route's
    // holder does not name, so the holder's next use (inspect(w), w1@follow, and `w2 = x1@ref` in swapped) is valid once the route is dead,
    // and s.r@follow reads through a shared reference stored in the holder that lends to itself (15.6.2). Valid too: a shared reborrow's
    // parent (sharedParent), reads through the argument's own holder
    // (peeked, peekedGiven), a loop over an exclusive parameter or a Field then an append (bumped, bagged: their elements hold no Loan) and
    // Milestone24's writer, whose Loan<uniq/u8> refers to Loan-free storage (the guard stops at it). rawPointee's x end holds nothing: p, a
    // raw layer without an Origin that putRaw writes, retains nothing stored through it (S2-h2/h3; V, FIRST A2); V from B1a (S2-h2: a raw
    // layer is no borrow in an argument or in what may retain it), its `b = 3` is valid too: w keeps nothing putRaw stores through p.
    [Fact]
    public void ACallStoresIntoEveryHolderItsArgumentReaches()
        => Assert.Equal(
            [
                "twoLayers: b = 3", "threeLayers: b = 3", "hiddenLayer: b = 3", "parameterRoute: b = 3", "acrossLayers: z = 5",
                "takenOut: s.n = 5", "keptOut: s.n = 5", "siblingCopy: x2 = 5", "escapes: var b = 2",
            ],
            Problems(Stores + """
                func twoLayers()
                    var x = 1
                    var b = 2
                    var w = x@ref
                    var s = w@uniq
                    put2(s@uniq, b@ref)
                    b = 3
                    inspect(w)
                func threeLayers()
                    var x = 1
                    var b = 2
                    var w = x@ref
                    var s = w@uniq
                    var t = s@uniq
                    put3(t@uniq, b@ref)
                    b = 3
                    inspect(w)
                func hiddenLayer()
                    var x = 1
                    var b = 2
                    var w = x@ref
                    var h = Box2<ref/i32>.init(r: w@uniq)
                    putBox(h@uniq, b@ref)
                    b = 3
                    inspect(w)
                func rawPointee()
                    var x = 1
                    var b = 2
                    var w = x@ref
                    var p = w@raw
                    putRaw(p@uniq, b@ref)
                    b = 3
                    unsafe => inspect(p[0])
                func parameterRoute(q: uniq/(ref/i32 during a))
                    var b = 2
                    var s = q@move
                    put2(s@uniq, b@ref)
                    b = 3
                func acrossLayers()
                    var x = 1
                    var z = 3
                    var w = x@ref
                    var t = (w@uniq, z@ref)
                    moveIn(t@uniq)
                    z = 5
                    inspect(w)
                func takenOut()
                    var z = 0
                    var s = S.init(r: z@ref)
                    var o: Option<uniq/S> = .Some(s@uniq)
                    takeOut(o@uniq)
                    s.n = 5
                    inspect(s.r@follow)
                func keptOut()
                    var z = 0
                    var s = S.init(r: z@ref)
                    var o: Option<uniq/S> = .Some(s@uniq)
                    keepOut(o@uniq)
                    s.n = 5
                    inspect(s.r@follow)
                func siblingCopy()
                    var x1 = 1
                    var x2 = 2
                    var w1 = x1@ref
                    var w2 = x2@ref
                    var u = (w1@uniq, w2@uniq)
                    var s = u@uniq
                    copyDeep(s@uniq)
                    x2 = 5
                    inspect(w1@follow)
                func swapped()
                    var x1 = 1
                    var x2 = 2
                    var w1 = x1@ref
                    var w2 = x2@ref
                    var s1 = w1@uniq
                    var s2 = w2@uniq
                    Kimi.Intrinsics.swap(s1@uniq, s2@uniq)
                    w2 = x1@ref
                    inspect(w1@follow)
                func escapes(q: uniq/(ref/i32 during a))
                    var b = 2
                    var t = (q@move, b@ref)
                    moveIn(t@uniq)
                func sharedParent()
                    var x = 1
                    var b = 2
                    var w = x@ref
                    var s = w@uniq
                    var r = s@follow@ref
                    keep4(r@uniq, b@ref)
                    b = 3
                    inspect(w)
                func peeked()
                    var x = 1
                    var w = x@ref
                    var s = w@uniq
                    peek2(s@uniq)
                    inspect(s@follow@follow)
                    inspect(s@follow@follow)
                func peekedGiven()
                    var x = 1
                    var w = x@ref
                    var s = w@uniq
                    peek2(s@uniq, 2)
                    inspect(s@follow@follow)
                    inspect(s@follow@follow)
                func bumped()
                    var a: Array<i32> = []
                    a.append(1)
                    bumpAll(a@uniq)
                    inspect(a)
                func bagged()
                    var b = Bag.init()
                    b.bump()
                func written()
                    var bytes = [64 of 0@u8]
                    var buffer = Text.fixed(bytes@uniq)
                    var writer = Text.writer(buffer@uniq)
                    _ = $tryWrite(writer@uniq, "x")
                    _ = buffer.text()
                """));

    // SPEC 15.6.4, 15.6 (A3 E16; rule R, PLAN G3008): where a call's Loans go is decided per Origin of its signature: the route's own Loan
    // stands at the Origin of its exclusive layer, which its holder's Type does not name, so reading the holder twice after the route's
    // last use is valid (twoLayersRead, acrossLayersRead), as rustc accepts it. An exclusive
    // iteration over a local collection of shared references, then reads (iterated), over exclusive elements, then a shared one
    // (exclusiveElements, MemberThroughLayersTest's program), or over an exclusive parameter's elements, then an append (bumpRefs), is
    // valid and accepted from raw-c C1d (SPEC 14.6.2: the iterator keeps the Subject Loan only while it or an escaped item needs it;
    // 15.6.4, S2-h2: `next` writes only its iterator, whose `UniqRemainder.storage` is a raw layer stating no Origin that adds no reach,
    // and 15.3.5: its `Loan<uniq/E during source>` Field has no address). Their I twins stay rejected: a read inside the loop conflicts
    // with the next `next` (iteratedInLoop, mtlNested's inner shared iteration; 14.6.2), and `exclusive` carries b's exclusive Loan while
    // it is used (exclusiveB; 15.6).
    [Fact]
    public void ACallStoreFollowsSpecsPerArgumentRule()
    {
        var c = MirBuildTest.Compile(Prelude + Stores + """
                func twoLayersRead()
                    var x = 1
                    var b = 2
                    var w = x@ref
                    var s = w@uniq
                    put2(s@uniq, b@ref)
                    inspect(w@follow@ref)
                    inspect(w@follow@ref)
                func acrossLayersRead()
                    var x = 1
                    var z = 3
                    var w = x@ref
                    var t = (w@uniq, z@ref)
                    moveIn(t@uniq)
                    inspect(w@follow@ref)
                    inspect(w@follow@ref)
                func iterated()
                    var x = 1
                    var y = 2
                    var refs: Array<ref/i32> = []
                    refs.append(x@ref)
                    for e in refs@uniq
                        e@follow = y@ref
                    inspect(refs@ref)
                    inspect(refs@ref)
                func iteratedInLoop()
                    var x = 1
                    var y = 2
                    var refs: Array<ref/i32> = []
                    refs.append(x@ref)
                    for e in refs@uniq
                        e@follow = y@ref
                        inspect(refs@ref)
                    inspect(refs@ref)
                    inspect(refs@ref)
                func exclusiveElements()
                    var b = Data.init()
                    var exclusive: [1 of uniq/Data] = [b@uniq]
                    for v in exclusive@uniq
                        v.value += 10
                    for v in exclusive
                        inspect(v)
                func exclusiveB()
                    var b = Data.init()
                    var exclusive: [1 of uniq/Data] = [b@uniq]
                    for v in exclusive@uniq
                        v.value += 10
                    inspect(b)
                    for v in exclusive
                        inspect(v)
                func mtlNested()
                    var b = Data.init()
                    var exclusive: [1 of uniq/Data] = [b@uniq]
                    for v in exclusive@uniq
                        v.value += 10
                        for w in exclusive
                            inspect(w)
                    for v in exclusive
                        inspect(v)
                func bumpRefs(values: uniq/Array<ref/i32 during a>, y: ref/i32 during a)
                    for v in values
                        v@follow = y
                    values.append(y)
                """);
        Assert.Equal(
            [
                "iteratedInLoop: refs@ref", "exclusiveB: b", "mtlNested: exclusive",
            ],
            Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]));
    }

    // G147 (1), G160-3 (SPEC 5.7, 15.6.4, 15.6 Addresses): a Dictionary literal places each entry by one call of placeEntry over its
    // exclusive borrow (R8-K1b-2), an insertion's published effect that stores the key and the value in the Dictionary, so an element
    // keeps its Loan there: writing the borrowed Place while the Dictionary is used afterwards errs, and once it is dead the write is valid.
    [Fact]
    public void ADictionaryLiteralKeepsItsElementsLoans()
        => Assert.Equal(
            ["literal: value = 99"],
            Problems("""
                func literal()
                    var value = 42
                    let entries = [1: value@ref]
                    value = 99
                    inspect(entries)
                func deadLiteral()
                    var value = 42
                    let entries = [1: value@ref]
                    value = 99
                """));

    // SPEC 13.7.1, 14.10.3, 15.6 (DECISIONS R4-M62, per value and so per path; the owner's O-371 (a)): on a path on which an assignment's
    // right side has no value nothing is destroyed and nothing is written, as for the static `x = fail()` (n1s), so the builder sends
    // that path around the overwrite's Drop and Use and A5 sees neither there. A Loan of the target that is live after the assignment
    // conflicts only on the paths that hold the value: where the value path first points the reference elsewhere, the program is valid
    // (n1, an i32 target; n2, an Array target, with its Drop; fail-before: a conflict at the assignment), and where the value path
    // writes the borrowed target the conflict stays (n1c, n2c). A reference the assignment replaces on the value path keeps its Loan on
    // the value-less path, so a write of its referent while it is used afterwards conflicts (k1; fail-before: accepted), not where the
    // use comes first (k1v). At run time, where the path without a value is no incoming path of the code after (SPEC 14.10.3), n1r and
    // k1r stay valid.
    [Fact]
    public void AnOverwriteWritesOnlyOnThePathsThatHoldItsValue()
        => Assert.Equal(
            ["n1c: x = if c => 2", "n2c: a = (", "k1: a = 3"],
            Problems("""
                func fail() -> Never => $abort("no")
                func peekI(r: ref/i32) => ()
                func peekA(a: ref/Array<i32>) => ()
                func n1(c: bool)
                    var x: i32 = 1
                    var z: i32 = 3
                    var r: ref/i32 = x@ref
                    return
                    x = (label w: do
                        if c
                            r = z@ref
                            exit to w 2
                        exit to w fail()
                    )
                    peekI(r)
                func n1s(c: bool)
                    var x: i32 = 1
                    var r: ref/i32 = x@ref
                    return
                    x = fail()
                    peekI(r)
                func n1c(c: bool)
                    var x: i32 = 1
                    var r: ref/i32 = x@ref
                    return
                    x = if c => 2 else => fail()
                    peekI(r)
                func n1r(c: bool)
                    var x: i32 = 1
                    var z: i32 = 3
                    var r: ref/i32 = x@ref
                    x = (label w: do
                        if c
                            r = z@ref
                            exit to w 2
                        exit to w fail()
                    )
                    peekI(r)
                func n2(c: bool, y: i32)
                    var a: Array<i32> = [y]
                    var z: Array<i32> = [y]
                    var r: ref/Array<i32> = a@ref
                    return
                    a = (label w: do
                        if c
                            r = z@ref
                            exit to w [y]
                        exit to w fail()
                    )
                    peekA(r)
                func n2c(c: bool, y: i32)
                    var a: Array<i32> = [y]
                    var r: ref/Array<i32> = a@ref
                    return
                    a = (label w: do
                        if c
                            exit to w [y]
                        exit to w fail()
                    )
                    peekA(r)
                func k1(c: bool)
                    var a: i32 = 1
                    var b: i32 = 2
                    var x: ref/i32 = a@ref
                    return
                    x = if c => b@ref else => fail()
                    a = 3
                    peekI(x)
                func k1v(c: bool)
                    var a: i32 = 1
                    var b: i32 = 2
                    var x: ref/i32 = a@ref
                    return
                    x = if c => b@ref else => fail()
                    peekI(x)
                    a = 3
                func k1r(c: bool)
                    var a: i32 = 1
                    var b: i32 = 2
                    var x: ref/i32 = a@ref
                    x = if c => b@ref else => fail()
                    a = 3
                    peekI(x)
                """));

    // PLAN G255 (C2) (SPEC 4.9.6, 12.4.3, 15.6.4; DECISIONS R8-K1b-2): from the second entry on, a literal's placement is the same one
    // call, so a raw layer beside an entry's Loan reaches no earlier entry's holder: a write after the Dictionary is dead and two `uniq`
    // Loans of distinct locals are valid (fail-before: ComparisonLoanConflict_Kd at the writes, and at the locals' declarations), while a
    // write while it is used afterwards keeps its one record (fail-before: also one at the second local's declaration).
    [Fact]
    public void ADictionaryLiteralOfRawLayersKeepsOnlyItsEntriesLoans()
        => Assert.Equal(
            ["live: x = 3"],
            Problems("""
                func dead(q: raw/u8)
                    var x = 1
                    var y = 2
                    let d: Dictionary<i32, (raw/u8, ref/i32)> = [1: (q, x@ref), 2: (q, y@ref)]
                    inspect(d@ref)
                    x = 3
                    y = 4
                func distinct(q: raw/u8)
                    var x = 1
                    var y = 2
                    let d: Dictionary<i32, (raw/u8, uniq/i32)> = [1: (q, x@uniq), 2: (q, y@uniq)]
                    inspect(d@ref)
                func live(q: raw/u8)
                    var x = 1
                    var y = 2
                    let d: Dictionary<i32, (raw/u8, ref/i32)> = [1: (q, x@ref), 2: (q, y@ref)]
                    x = 3
                    inspect(d@ref)
                """));

    // SPEC 15.6, 15.6.4 (A3 E14, review B4): an intrinsic's call retains as its library declaration says. V from B1a (S2-h2: a raw layer is
    // no borrow in an argument or in what may retain it; S2-h3: a raw argument retains nothing): Raw.initialize's raw storage, which the
    // body does not own (E), retains nothing of the value stored through p, so a write or an exclusive use of the borrowed Place after it
    // (rawStored, rawStoredParameter, rawStoredUniq) and the local's end (rawStoredLocal) are valid; reading the stored value back is the
    // unsafe code's obligation (5.2.1). clone keeps its payload's Loans (Content), not the borrow of its handle, which may then be moved
    // (135b, 135c); an object creation keeps its value's Loans.
    [Fact]
    public void AnIntrinsicRetainsAsItsDeclarationSays()
        => Assert.Equal(
            ["clonedPayload: x = 5", "made: x = 2", "madeArc: x = 2"],
            Problems("""
                func rawStored()
                    var x = 1
                    let p: raw/(ref/i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(p, x@ref)
                    x = 2
                    unsafe
                        let q: ref/i32 = p[0]
                        inspect(q)
                        Raw.release(p)
                func rawStoredLocal()
                    var x = 1
                    let p: raw/(ref/i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(p, x@ref)
                    inspect(x)
                func rawStoredParameter(y: uniq/i32)
                    let p: raw/(ref/i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(p, y@follow@ref)
                    y@follow = 2
                func rawStoredParameterWrittenBefore(y: uniq/i32)
                    let p: raw/(ref/i32) = Raw.allocate(1)
                    y@follow = 2
                    unsafe => Raw.initialize(p, y@follow@ref)
                func rawStoredParameterRead(y: uniq/i32)
                    let p: raw/(ref/i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(p, y@follow@ref)
                    let v = y@follow
                func rawStoredUniq(y: uniq/i32)
                    let p: raw/(uniq/i32) = Raw.allocate(1)
                    unsafe => Raw.initialize(p, y@follow@uniq)
                    let v = y@follow
                func cloned()
                    var x = 1
                    let owner = Kimi.Intrinsics.makeRc(S.init(r: x@ref))
                    let c = Kimi.Intrinsics.clone(owner@ref)
                    _ = owner@move
                    inspect(c@ref)
                func clonedPayload()
                    var x = 1
                    let owner = Kimi.Intrinsics.makeRc(S.init(r: x@ref))
                    let c = Kimi.Intrinsics.clone(owner@ref)
                    _ = owner@move
                    x = 5
                    inspect(c@ref)
                func made()
                    var x = 1
                    let h = Kimi.Intrinsics.makeObj(S.init(r: x@ref))
                    x = 2
                    inspect(h@ref)
                func madeArc()
                    var x = 1
                    let h = Kimi.Intrinsics.makeArc(S.init(r: x@ref))
                    x = 2
                    inspect(h@ref)
                """));

    // SPEC 15.6.3 (S1, A3 E3, PLAN G110): a Borrow past a shared Deref forms no Loan; it carries the Loans of the layers from its last
    // shared reference on, so its source may be moved or written while it lives, but not what it refers to (39a–39f, 39l–39n).
    [Fact]
    public void ABorrowPastASharedDerefFormsNoLoan()
        => Assert.Equal(
            ["g39b: x = 5", "g39d: x = 5", "g39f: x = 5", "g39l: slot@follow = 5", "g39n: t = [4]"],
            Problems("""
                func g39a()
                    var x = 1
                    var s = S.init(r: x@ref)
                    let v = s.r@follow@ref
                    let t = s@move
                    inspect(v)
                func g39b()
                    var x = 1
                    var s = S.init(r: x@ref)
                    let v = s.r@follow@ref
                    let t = s@move
                    x = 5
                    inspect(v)
                func g39c()
                    var x = 1
                    var s = S.init(r: x@ref)
                    var p = s@uniq
                    let v = p.r@follow@ref
                    s.n = 1
                    inspect(v)
                func g39d()
                    var x = 1
                    var s = S.init(r: x@ref)
                    var p = s@uniq
                    let v = p.r@follow@ref
                    x = 5
                    inspect(v)
                func g39e()
                    var x = 1
                    var y = 2
                    var s = S.init(r: x@ref)
                    let v = s.r@follow@ref
                    s.r = y@ref
                    inspect(v)
                func g39f()
                    var x = 1
                    var y = 2
                    var s = S.init(r: x@ref)
                    let v = s.r@follow@ref
                    s.r = y@ref
                    x = 5
                    inspect(v)
                func g39l()
                    var x = 1
                    var slot = x@uniq
                    var s = S3.init(rs: slot@ref)
                    var p = s@uniq
                    let v = p.rs@follow@follow@ref
                    slot@follow = 5
                    inspect(v)
                func g39m()
                    var x = 1
                    var o = 2
                    var other = o@uniq
                    var slot = x@uniq
                    var s = S3.init(rs: slot@ref)
                    var p = s@uniq
                    let v = p.rs@follow@follow@ref
                    s.rs = other@ref
                    inspect(v)
                func g39n()
                    var t: Array<i32> = [1, 2, 3]
                    var s = T39.init(p: t@uniq)
                    let q = s@ref
                    let e = q.p@follow@ref
                    t = [4]
                    inspect(e@follow)
                """));

    // SPEC 15.6 ("a value is also used wherever…"; A3 E5, 39o, 100): a borrow is checked with the states of the holders its own Loans name,
    // so borrowing a holder that refers to itself conflicts with that reference though the holder is not used afterwards.
    [Fact]
    public void ABorrowsOwnLoansSeedTheClosure()
        => Assert.Equal(
            ["e39o: s@uniq", "e100: r@follow@uniq"],
            Problems("""
                func e39o()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    var p = s@uniq
                    p.n = 5
                    inspect(p.r@follow)
                func e100()
                    var z = 0
                    var s = S.init(r: z@ref)
                    let r = s@uniq
                    r.r = r.n@ref
                    let q = r@follow@uniq
                    q.n = 5
                    inspect(q.r@follow)
                func e100b()
                    var z = 0
                    var s = S.init(r: z@ref)
                    let r = s@uniq
                    r.r = r.n@ref
                    let q = r@follow@ref
                    inspect(q.r@follow)
                """));

    // SPEC 4.8.1, 4.8.2 (A3 E6, 42a, 42b, 42d): a Slice element is its handle's referent, so a borrow of one carries the backing's Loan
    // and none on the handle variable, also through reference layers to the handle (3.4.3, R7-P9 U6's rv3: its borrow and address).
    [Fact]
    public void ASliceIndexIsASharedDeref()
        => Assert.Equal(
            ["s42a: arr[0] = 5"],
            Problems("""
                func s42a(i: isize)
                    var arr: [3 of i32] = [1, 2, 3]
                    var arr2: [1 of i32] = [4]
                    var s = arr[..]
                    var other = arr2[..]
                    let e = s[i]@ref
                    s = other
                    arr[0] = 5
                    inspect(e)
                func s42b(i: isize)
                    var arr: [3 of i32] = [1, 2, 3]
                    var arr2: [1 of i32] = [4]
                    var s = arr[..]
                    var other = arr2[..]
                    let e = s[i]@ref
                    s = other
                    inspect(e)
                func first<T>(s: Slice<T>) -> ref/T during s.source
                    return s[0]@ref
                func pick(s: Slice<i32>) -> ref/i32 during s.source
                    let r = s@ref
                    let rr = r@ref
                    return rr[0]@ref
                func address(s: Slice<i32>) -> raw/i32
                    let r = s@ref
                    let rr = r@ref
                    return rr[0]@raw
                """));

    // SPEC 15.6.3 (A3 E8; 23a, 34a, 34c, 29a): destroying a Move Path in place ends every Loan whose path it exactly prefixes, across
    // borrow Derefs: replacing a holder ends the children through it, but a constant index ends nothing borrowed at a runtime one (so
    // k34a's later selection guard, which lends arr shared where it locates arr[i] (G94), meets c as its write does), and a deep borrow of
    // a holder still meets its children. k23b repeats k23a's replacement in two loops in turn, valid by the same rule in every iteration:
    // c's Loan reaches each loop's replacement by that loop's Join, not by a store there, and the second is ended after the first emptied
    // c's slot (E8's held slots keep a flow slot to the end of the Run, MirBorrows.Solve).
    [Fact]
    public void DestroyingAMovePathEndsTheLoansItPrefixes()
        => Assert.Equal(
            ["k29a: q@follow@ref", "k34a: arr[i]", "k34a: arr[i]@follow = 7"],
            Problems("""
                func k23a()
                    var x = 1
                    var z = 3
                    var slot = x@uniq
                    var slot2 = z@uniq
                    var rr = slot@uniq
                    let c = rr@follow@follow@uniq
                    rr = slot2@uniq
                    rr@follow@follow = 7
                    c@follow = 1
                func k23b(flag: bool, p: uniq/(uniq/i32 during a))
                    var z = 3
                    var slot2 = z@uniq
                    var rr = p@move
                    let c = rr@follow@follow@uniq
                    while flag
                        rr = slot2@uniq
                        rr@follow@follow = 7
                    while flag
                        rr = slot2@uniq
                        rr@follow@follow = 8
                    c@follow = 1
                func k29a()
                    var t = 1
                    var u = 2
                    var s = U.init(p: t@uniq)
                    var o = U.init(p: u@uniq)
                    var q = s@uniq
                    let c = q.p@follow@uniq
                    let w = q@follow@ref
                    q = o@uniq
                    let a = w.p@follow
                    c@follow = 5
                    inspect(w.p@follow)
                func k34a(i: isize)
                    var x = 1
                    var y = 2
                    var z = 3
                    var arr: [2 of uniq/i32] = [x@uniq, y@uniq]
                    let c = arr[i]@follow@uniq
                    arr[0] = z@uniq
                    arr[i]@follow = 7
                    c@follow = 1
                func k34c(i: isize)
                    var x = 1
                    var y = 2
                    var z = 3
                    var w = 4
                    var arr: [2 of uniq/i32] = [x@uniq, y@uniq]
                    let c = arr[i]@follow@uniq
                    arr = [z@uniq, w@uniq]
                    arr[i]@follow = 7
                    c@follow = 1
                """));

    // SPEC 15.6.7, 15.7.1, 4.9.6 (A3 err(activate); 10a–10d, 28a–28d, 31a, 31b): a reservation is shared until its call activates it, as
    // an exclusive borrow checked against the holders live into the call but its own, so a read during it is valid, and so are disjoint or
    // shared arguments and two parameters; an overlapping reservation or shared argument, or a live view, conflicts at the activation, a
    // stored exclusive borrow where the shared argument is formed and at the activation of its Reborrow, its parent Loan (SPEC 15.6.7).
    [Fact]
    public void AReservationIsSharedUntilItsActivation()
        => Assert.Equal(
            [
                "r10b: tasks.remove(0) CallReservationConflict_Kd", "r10d: Kimi.Intrinsics.swap(p@uniq, p@uniq) CallReservationConflict_Kd",
                "r28a: two(a@uniq, a@ref) CallActivationConflict_Kd", "r28d: a@ref", "r28d: two(r, a@ref) CallActivationConflict_Kd",
                "r31b: r31a(x@uniq, x@uniq) CallReservationConflict_Kd",
                "sorted: values.sort() CallActivationConflict_Kd",
            ],
            Problems("""
                func r10a()
                    var p: i32 = 1
                    Kimi.Intrinsics.replace(p@uniq, with: p + 1)
                func r10b()
                    var tasks: Array<Task> = []
                    tasks.append(tasks.remove(0))
                func r10c()
                    var tasks: Array<Task> = []
                    tasks.insert(tasks.length, Task.init(value: 9))
                func r10d()
                    var p: i32 = 0
                    Kimi.Intrinsics.swap(p@uniq, p@uniq)
                func r28a()
                    var a = Pair.init()
                    two(a@uniq, a@ref)
                func r28b()
                    var a = Pair.init()
                    both(a@ref, a@ref)
                func r28c()
                    var a = Pair.init()
                    split(a.a@uniq, a.b@ref)
                func r28d()
                    var a = Pair.init()
                    let r = a@uniq
                    two(r, a@ref)
                func r31a(a: uniq/i32, b: uniq/i32) => Kimi.Intrinsics.swap(a, b)
                func r31b()
                    var x = 1
                    r31a(x@uniq, x@uniq)
                func sorted()
                    var values: Array<i32> = [3, 1, 2]
                    let view = values[..]
                    values.sort()
                    let first = view[0]
                """));

    // SPEC 15.6.7 (DECISIONS R4-M68): the target is checked once, so each Loan and reservation are one problem. An activation conflicts only
    // with a Loan shared in the holder it is found in (f3, a live view, an overlapping reservation); an exclusive Loan that hits the
    // reservation is reported where the later Borrow met the other: at the reservation's formation, a call's (f1, i2), a writeback's (f4) or
    // a destroying call's (i4), or at its own formation or inner activation while the reservation waits (issuedDuring, a reservation then).
    [Fact]
    public void AReservationMeetsEachLoanOnce()
        => Assert.Equal(
            [
                "f1: x@uniq", "f3: give(x@uniq, 1) CallActivationConflict_Kd", "f4: x += 1", "i2: x@uniq", "i4: s@uniq",
                "sortView: values.sort() CallActivationConflict_Kd", "issuedDuring: takeU(arr[0]@uniq) CallReservationConflict_Kd",
                "swapSame: Kimi.Intrinsics.swap(p@uniq, p@uniq) CallReservationConflict_Kd", "f6: giveTwo(x@uniq, x@uniq) CallReservationConflict_Kd",
            ],
            Problems("""
                func giveTwo(a: uniq/i32, b: uniq/i32) => ()
                func takeU(a: uniq/i32) -> i32 => a@follow
                func f1()
                    var x = 1
                    let c = x@uniq
                    give(x@uniq, 1)
                    inspect(c)
                func f3()
                    var x = 1
                    let r = x@ref
                    give(x@uniq, 1)
                    inspect(r)
                func f4()
                    var x = 1
                    let c = x@uniq
                    x += 1
                    inspect(c)
                func i2()
                    var x = 1
                    let c = x@uniq
                    giveTwo(x@uniq, c)
                func i4()
                    var s: Array<i32> = [1]
                    let k = s@uniq
                    Kimi.Intrinsics.replace(s@uniq, with: [2])
                    inspect(k)
                func sortView()
                    var values: Array<i32> = [3, 1]
                    let view = values.slice()
                    values.sort()
                    inspect(view)
                func issuedDuring()
                    var arr: Array<i32> = [1, 2]
                    arr.append(takeU(arr[0]@uniq))
                func swapSame()
                    var p = 1
                    Kimi.Intrinsics.swap(p@uniq, p@uniq)
                func f6()
                    var x = 1
                    giveTwo(x@uniq, x@uniq)
                """));

    // SPEC 7.7.3, 15.6.7 (A3 5's use of the callee operand): an Exclusive call takes its Closure as uniq/Self, so a Value callee's receiver
    // reservation activates at its Call as an argument's does, also through a reference and beside arguments; a Shared call borrows its
    // Closure shared, and a read of the Closure while the arguments are evaluated precedes the activation.
    [Fact]
    public void AValueCalleesReceiverActivatesAtItsCall()
        => Assert.Equal(
            ["called: bump() CallActivationConflict_Kd", "throughUniq: u() CallActivationConflict_Kd", "withArgument: bump(2) CallActivationConflict_Kd"],
            Problems("""
                func called()
                    var value: i32 = 1
                    let r = value@uniq
                    var bump = func [r] () => r@follow += 1
                    let v = bump@ref
                    bump()
                    inspect(v)
                func throughUniq()
                    var value: i32 = 1
                    let r = value@uniq
                    var bump = func [r] () => r@follow += 1
                    let u = bump@uniq
                    let v = u@ref
                    u()
                    inspect(v)
                func withArgument()
                    var value: i32 = 1
                    let r = value@uniq
                    var bump = func [r] (n: i32) => r@follow += n
                    let v = bump@ref
                    bump(2)
                    inspect(v)
                func sharedCall()
                    var value: i32 = 1
                    let r = value@ref
                    var show = func [r] () => inspect(r)
                    let v = show@ref
                    show()
                    inspect(v)
                func readInArgument()
                    var value: i32 = 1
                    let r = value@uniq
                    var bump = func [r] (n: i32) => r@follow += n
                    bump(label w: do
                        let v = bump@ref
                        inspect(v)
                        exit to w 1
                    )
                """));

    // SPEC 13.7.2, 15.6 (A3's writeback row; 109, 121): a compound assignment reserves its destination and activates it at the write, which
    // conflicts with a live shared Loan of it, also one the holder's own state carries (E5) where the holder is used after it (w109Used);
    // where it is not, the write is its last use and no conflict (SPEC 15.6, "An operation is checked against each Loan that a value carries
    // before it if the value is used after it"; rule R, DECISIONS Q34).
    [Fact]
    public void TheWritebackActivatesItsReservation()
        => Assert.Equal(
            ["shared: x += 1 PlacementActivationConflict_Kd", "w109Used: s.n += 1 PlacementActivationConflict_Kd"],
            Problems("""
                func counter()
                    var x = 1
                    x += 1
                func shared()
                    var x = 1
                    let v = x@ref
                    x += 1
                    inspect(v)
                func field()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.n += 1
                func w109()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    s.n += 1
                func w109Used()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    s.n += 1
                    inspect(s)
                func w121()
                    var z = 0
                    var s = S.init(r: z@ref)
                    let r = s@uniq
                    r.r = r.n@ref
                    r.n += 1
                """));

    // SPEC 13.7.2, 11.3.1 (Z11, 2d-2): an update through a setter reserves the setter's receiver where it locates it, the getter and the
    // standard get read the receiver beside the reservation, and the setter's call activates it. Shared reads coexist with it (the getter's
    // Borrow, a user operator's operand Borrows, SPEC 13.7.2's `holder.item += delta`, a shared Borrow ended before the update, a written
    // `@uniq` receiver); a shared Borrow of the receiver live across the write conflicts at the activation, for every receiver: a local, a
    // parameter's referent, a Field path and an element, in a compound assignment and with a standard get; a simple assignment
    // starts no writeback (SPEC 13.7.1). A live `uniq` Loan of the receiver, or of a Field of it, across the update conflicts where the
    // update first reads the receiver (SPEC 15.6.2), and with a standard get also at its read of the storage; a written `@uniq` receiver
    // meets a live shared Loan where it is formed.
    [Fact]
    public void ASettersReservationProtectsItsReceiverUntilTheWrite()
        => Assert.Equal(
            [
                "iLocal: g.level += 1 CallActivationConflict_Kd", "iParam: g.level += 1 CallActivationConflict_Kd",
                "iField: h.gauge.level += 1 CallActivationConflict_Kd", "iElement: gs[1].level += 1 CallActivationConflict_Kd",
                "iStoredSetter: g.mark += 1 CallActivationConflict_Kd",
                "iAssign: g.level = 5 CallActivationConflict_Kd", "iUniq: g", "iUniqStoredSetter: g", "iUniqStoredSetter: g.mark += 1",
                "iUniqField: g", "iWrittenUniq: g@uniq",
            ],
            Problems("""
                struct WGauge
                    var hits: i32 = 0
                    public var count: i32 = 0
                    public var mark: i32 = 0
                        set(value: i32) -> () => storage = value
                    public computed level: i32
                        get() -> i32 => self.hits
                        set(value: i32) -> () => self.hits = value
                    public init() => ()
                struct WRack
                    public var gauge: WGauge = WGauge.init()
                    public init() => ()
                struct WAmount
                    Self is Addable<WAmount>
                    associate Addable<WAmount>.Output is WAmount
                    public let n: i32
                    public init(n: i32) => self.n = n
                    public func added(self: ref/Self, right: ref/WAmount) -> WAmount => WAmount.init(self.n + right.n)
                struct WPurse
                    var total: i32 = 0
                    public computed amount: WAmount
                        get() -> WAmount => WAmount.init(self.total)
                        set(value: WAmount) -> () => self.total = value.n
                    public init() => ()
                func vLocal() -> i32
                    var g = WGauge.init()
                    g.level += 2
                    g.mark *= 3
                    g.level = 5
                    g.level += 1
                    let old = g.level
                    g.level -= 1
                    return old
                func vParam(g: uniq/WGauge)
                    g.level += 1
                    g.level -= 1
                func vField()
                    var h = WRack.init()
                    h.gauge.level += 1
                func vElement(i: isize)
                    var gs: [2 of WGauge] = [WGauge.init(), WGauge.init()]
                    gs[1].level += 1
                    var all: Array<WGauge> = [WGauge.init()]
                    all[i].level += 1
                func vOperator(delta: WAmount)
                    var p = WPurse.init()
                    let other = WPurse.init()
                    p.amount += delta
                    p.amount += other.amount
                func vEnded(g: uniq/WGauge)
                    let r = g@ref
                    inspect(r)
                    g.level += 1
                func iLocal()
                    var g = WGauge.init()
                    let r = g@ref
                    g.level += 1
                    inspect(r)
                func iParam(g: uniq/WGauge)
                    let r = g@ref
                    g.level += 1
                    inspect(r)
                func iField()
                    var h = WRack.init()
                    let r = h.gauge@ref
                    h.gauge.level += 1
                    inspect(r)
                func iElement()
                    var gs: [2 of WGauge] = [WGauge.init(), WGauge.init()]
                    let r = gs[1]@ref
                    gs[1].level += 1
                    inspect(r)
                func iStoredSetter()
                    var g = WGauge.init()
                    let r = g@ref
                    g.mark += 1
                    inspect(r)
                func iAssign()
                    var g = WGauge.init()
                    let r = g@ref
                    g.level = 5
                    inspect(r)
                func inspectU(value: uniq/WGauge) => ()
                func inspectI(value: uniq/i32) => ()
                func vWrittenUniq()
                    var g = WGauge.init()
                    g@uniq.level += 1
                func iUniq()
                    var g = WGauge.init()
                    let u = g@uniq
                    g.level += 1
                    inspectU(u)
                func iUniqStoredSetter()
                    var g = WGauge.init()
                    let u = g@uniq
                    g.mark += 1
                    inspectU(u)
                func iUniqField()
                    var g = WGauge.init()
                    let u = g.count@uniq
                    g.level += 1
                    inspectI(u)
                func iWrittenUniq()
                    var g = WGauge.init()
                    let r = g@ref
                    g@uniq.level += 1
                    inspect(r)
                """));

    // SPEC 15.6.7 (A3 E1, PLAN G119; 36h, 38a–38c, 38e–38i, 107): while a reservation waits for its call, a write or destruction of its
    // Place's prefix reaches it across references, a destroying activation included, but neither a write of what is not on its route nor of
    // a distinct constant index; replacing a cursor ends the Loan of its old route (38f, SPEC 15.6.3's deepest).
    [Fact]
    public void AWriteOfAReservationsRouteReachesIt()
        => Assert.Equal(
            [
                "e36h: cur = b CallReservationConflict_Kd", "e38a: r = y@uniq CallReservationConflict_Kd",
                "e38b: cur.inner = i2@uniq CallReservationConflict_Kd", "e38c: cur@follow = H.init(inner: i2@uniq) CallReservationConflict_Kd",
                "e38g: Kimi.Intrinsics.replace(cur@uniq, with: b) CallReservationConflict_Kd", "e38i: arr[j] = z@uniq CallReservationConflict_Kd",
                "e107: p@follow = h2@uniq CallReservationConflict_Kd",
            ],
            Problems("""
                func e36h(a: uniq/H, b: uniq/H) -> i32
                    var cur = a
                    let first = cur.inner.takeWith(label w: do
                        cur = b
                        exit to w 0
                    )
                    return first
                func e38a()
                    var x = 1
                    var y = 2
                    var r = x@uniq
                    Kimi.Intrinsics.replace(r@follow@uniq, with: label w: do
                        r = y@uniq
                        exit to w 5
                    )
                    inspect(r)
                func e38b()
                    var i1 = Inner.init()
                    var i2 = Inner.init()
                    var h = H.init(inner: i1@uniq)
                    let cur = h@uniq
                    let first = cur.inner.takeWith(label w: do
                        cur.inner = i2@uniq
                        exit to w 0
                    )
                    inspect(first)
                func e38c()
                    var i1 = Inner.init()
                    var i2 = Inner.init()
                    var h = H.init(inner: i1@uniq)
                    let cur = h@uniq
                    let first = cur.inner.takeWith(label w: do
                        cur@follow = H.init(inner: i2@uniq)
                        exit to w 0
                    )
                    inspect(first)
                func e38e()
                    var i1 = Inner.init()
                    var i2 = Inner.init()
                    var h1 = H.init(inner: i1@uniq)
                    var h2 = H.init(inner: i2@uniq)
                    var a = h1@uniq
                    var b = h2@uniq
                    var cur = a
                    let first = cur.inner.takeWith(label w: do
                        a = b
                        exit to w 0
                    )
                    inspect(first)
                func e38f(root: uniq/Tree) -> uniq/Tree during root
                    var cursor = root
                    while cursor.children.length > 0
                        let next = cursor.children[0]@uniq
                        cursor = next
                    return cursor
                func e38g(a: uniq/H, b: uniq/H) -> i32
                    var cur = a
                    let first = cur.inner.takeWith(label w: do
                        Kimi.Intrinsics.replace(cur@uniq, with: b)
                        exit to w 0
                    )
                    return first
                func e38h()
                    var x = 1
                    var y = 2
                    var z = 3
                    var arr: [2 of uniq/i32] = [x@uniq, y@uniq]
                    Kimi.Intrinsics.replace(arr[0]@follow@uniq, with: label w: do
                        arr[1] = z@uniq
                        exit to w 5
                    )
                    inspect(arr)
                func e38i(i: isize, j: isize)
                    var x = 1
                    var y = 2
                    var z = 3
                    var arr: [2 of uniq/i32] = [x@uniq, y@uniq]
                    Kimi.Intrinsics.replace(arr[i]@follow@uniq, with: label w: do
                        arr[j] = z@uniq
                        exit to w 5
                    )
                    inspect(arr)
                func e107()
                    var i1 = Inner.init()
                    var i2 = Inner.init()
                    var h1 = H.init(inner: i1@uniq)
                    var h2 = H.init(inner: i2@uniq)
                    var slot = h1@uniq
                    let p = slot@uniq
                    let first = p@follow.inner.takeWith(label w: do
                        p@follow = h2@uniq
                        exit to w 0
                    )
                    inspect(first)
                """));

    // SPEC 15.6.6, 15.6.3, 15.7.1 (A3 err(destroy), E8, E11; 26a, 26b, 123, 123c, 15a, 15b): a call that destroys its target in place
    // reads the target where it is reserved and writes it at activation, and its old value's observing destruction uses the Places past it,
    // before the call ends the Loans it prefixes (SPEC 15.6.3's replace keeps c's parent Loan, 15b); a `clear` activates as an exclusive
    // borrow, and its receiver's reservation met c's Loan at its formation, which reports the pair (R4-M68, as for s2 and in
    // AReservationMeetsEachLoanOnce).
    [Fact]
    public void ADestroyingCallChecksWhatItDestroys()
        => Assert.Equal(
            [
                "d26a: Kimi.Intrinsics.replace(s@uniq, with: C.init(r: y@uniq))", "d26b: arr",
                "d123: Kimi.Intrinsics.replace(s@uniq, with: Q.init(r: y@uniq, q: z@ref))",
                "d123c: Kimi.Intrinsics.replace(s@uniq, with: Q.init(r: y@uniq, q: z@ref))", "d15b: x = 3",
            ],
            Problems("""
                func d26a()
                    var x: Array<i32> = [1, 2]
                    var y: Array<i32> = [3]
                    var s = C.init(r: x@uniq)
                    let c = s.r@follow[0]@uniq
                    Kimi.Intrinsics.replace(s@uniq, with: C.init(r: y@uniq))
                    inspect(c@follow)
                func d26b()
                    var x = 1
                    var arr: Array<D> = [D.init(r: x@uniq)]
                    let c = arr[0].r@follow@uniq
                    arr.clear()
                    inspect(c@follow)
                func d123()
                    var x = 1
                    var y = 2
                    var z = 0
                    var s = Q.init(r: x@uniq, q: z@ref)
                    s.q = s.r@follow@ref
                    Kimi.Intrinsics.replace(s@uniq, with: Q.init(r: y@uniq, q: z@ref))
                func d123c()
                    var x = 1
                    var y = 2
                    var z = 0
                    var s = Q.init(r: x@uniq, q: z@ref)
                    s.q = s.r@follow@ref
                    Kimi.Intrinsics.replace(s@uniq, with: Q.init(r: y@uniq, q: z@ref))
                    inspect(s)
                func d123v()
                    var x = 1
                    var y = 2
                    var z = 0
                    var s = Q.init(r: x@uniq, q: z@ref)
                    Kimi.Intrinsics.replace(s@uniq, with: Q.init(r: y@uniq, q: z@ref))
                    inspect(s)
                func d15a()
                    var x = 1
                    var y = 2
                    var r = x@uniq
                    let c = r@follow@uniq
                    Kimi.Intrinsics.replace(r@uniq, with: y@uniq)
                    c@follow = 3
                func d15b()
                    var x = 1
                    var y = 2
                    var r = x@uniq
                    let c = r@follow@uniq
                    Kimi.Intrinsics.replace(r@uniq, with: y@uniq)
                    x = 3
                    c@follow = 1
                """));

    // SPEC 15.6.6 (A3 obs; 24a, 24b, 27, 29b's store through a reference): a destruction that may observe a Loan, the old value's at `=`
    // or a holder's at its scope end, is an exclusive use of its Place and of what it reaches through exclusive references, checked before
    // the ending, with the value it destroys (A3 E13 (1d), SPEC 15.6: so s's own end in 29b, whose new value carries p's Loan on s as its
    // reborrow's parent, SPEC 15.6.3); one whose Type observes nothing, or that a shared reference leads past, is shallow.
    [Fact]
    public void AnObservingDestructionIsAnExclusiveDeepUse()
        => Assert.Equal(
            [
                "o1566: s = D.init(r: y@uniq)", "o24a: s = D.init(r: s.r@follow@uniq)", "o29b: p@follow = D.init(r: p.r@follow@uniq)",
                "o29b: var s = D.init(r: x@uniq)",
            ],
            Problems("""
                func o1566()
                    var x = 1
                    var y = 2
                    var s = D.init(r: x@uniq)
                    let c = s.r@follow@uniq
                    s = D.init(r: y@uniq)
                    c@follow = 1
                func o24a()
                    var x = 1
                    var s = D.init(r: x@uniq)
                    s = D.init(r: s.r@follow@uniq)
                    inspect(s)
                func o24b()
                    var x = 1
                    var s = U.init(p: x@uniq)
                    s = U.init(p: s.p@follow@uniq)
                    inspect(s)
                func o27()
                    var x = 1
                    var other = 2
                    var v = other@ref
                    label b: do
                        let s = R.init(r: x@ref)
                        v = s.r@follow@ref
                    inspect(v)
                func o29b()
                    var x = 1
                    var s = D.init(r: x@uniq)
                    let p = s@uniq
                    p@follow = D.init(r: p.r@follow@uniq)
                """));

    // SPEC 8.15.2, 16.3.3, 15.6.6, 15.6 Holders (PLAN G1507): a Drop whose Type a case substitutes is judged in each case, also where view
    // 0's destroys nothing (ref). The obj case destroys the object and the rc case's release may be final, U's erased destruction that may
    // observe a Loan: the old v's at `=` is an exclusive use of *v.1 while c is live (reassignObjBad; `=` then ends that Loan, and c keeps
    // x's, which no later operation meets), and v's at its end uses the whole holder v, which carries x's Loan (liveObjOk, rcLiveBad,
    // optionObjLiveBad's Case payload). Under ref and uniq no case's destruction observes (reassignUniqOk). Fail-before: the obj and rc
    // views were never run.
    [Fact]
    public void ADestructionACaseDecidesIsCheckedInEachCase()
        => Assert.Equal(
            [
                "reassignObjBad: v = (w2@move, y@uniq)", "liveObjOk: x = 2", "rcLiveBad: x = 2", "optionObjLiveBad: x = 2",
            ],
            Problems("""
                func reassignObjBad<s/U>(w: s/U, w2: s/U)
                    s is ref or obj
                    var x = 1
                    var y = 2
                    var v = (w@move, x@uniq)
                    let c = v.1@follow@ref
                    v = (w2@move, y@uniq)
                    _ = c@follow
                func reassignUniqOk<s/U>(w: s/U, w2: s/U)
                    s is ref or uniq
                    var x = 1
                    var y = 2
                    var v = (w@move, x@uniq)
                    let c = v.1@follow@ref
                    v = (w2@move, y@uniq)
                    _ = c@follow
                func liveObjOk<s/U>(w: s/U)
                    s is ref or obj
                    var x = 1
                    let v = (w@move, x@ref)
                    x = 2
                func rcLiveBad<s/U>(w: s/U)
                    s is ref or rc
                    var x = 1
                    let v = (w@move, x@ref)
                    x = 2
                func optionObjLiveBad<s/U>(w: Option<s/U>)
                    s is ref or obj
                    var x = 1
                    let v = (w@move, x@ref)
                    x = 2
                """));

    // SPEC 8.15.2, 8.15 (PLAN G1507): a Drop whose Type, as the body's identity premises make it, contains a pair layer makes its body
    // view-dependent, since A2 judges per view what it destroys: a by-value `w: s/U` (own) and `x: T` under `T is s/string during a`
    // (premised) do; `w: ref/(s/U)` has no Drop (borrowed). No body has a case-dependent access or a case branch.
    [Fact]
    public void ADropWhoseTypeACaseSubstitutesMakesTheBodyViewDependent()
    {
        var c = MirBuildTest.Compile(Prelude + """
                func own<s/U>(w: s/U)
                    s is owner or ref
                    return
                func borrowed<s/U>(w: ref/(s/U))
                    s is owner or ref
                    return
                func premised<T, s/U>(r: ref/i32 during a, x: T, w: ref/(s/U))
                    s is owner or ref
                    T is s/string during a
                    return
                """);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Equal(["own: True", "borrowed: False", "premised: True"], new[] { "own", "borrowed", "premised" }.Select(Dependent));

        string Dependent(string name)
        {
            var stratum = new Stratum(c.Types);
            stratum.Run(program, Body(program, name));
            return $"{name}: {stratum.ViewDependent}";
        }
    }

    // SPEC 3.6, 15.6.6 (DECISIONS R4-M129): a call's result that borrows its argument's temporary and observes it in its destruction is
    // destroyed before that temporary, so the Loan its destruction observes is still valid (fail-before: the argument's storage ended first,
    // a conflict at each argument).
    [Fact]
    public void AResultIsDestroyedBeforeTheTemporaryItBorrows()
        => Assert.Empty(Problems("func lend(value: ref/i32) -> R => R.init(r: value)\nfunc t()\n    inspect(lend(1 + 1))\n    inspect(lend(size(3)))\n"));

    // SPEC 14.2.1, 16.2.2 step 3, 15.6.6 (DECISIONS R4-M129): an if clause's, a match arm's and a do's body is its own Body, so the
    // temporaries of its result end with it, and a result that borrows one and observes it in its destruction outlives it: an error at
    // the temporary (fail-before: an if clause's and a do's temporaries were the enclosing statement's, destroyed after the result).
    [Fact]
    public void AnArmsResultDoesNotOutliveItsTemporaries()
        => Assert.Equal(
            ["t1: 1 + 1", "t2: 1 + 1", "t3: 1 + 1"],
            Problems("""
                func lend(value: ref/i32) -> R => R.init(r: value)
                func t1(c: bool)
                    inspect(if c => lend(1 + 1) else => return)
                func t2(c: bool)
                    inspect(match c
                        true => lend(1 + 1)
                        false => return
                    )
                func t3()
                    inspect(do => lend(1 + 1))
                """));

    // SPEC 8.15.1, 15.6, 15.6.6, 3.6 (PLAN10-X1 and abstract temporaries; the R5 plan's Q1 programs, its Q5 and ask A-3): a generic body is
    // checked for every instance, so a holder of an abstract Type may observe its Loans when it is destroyed: replacing `local` while the
    // iterator it lent is live conflicts in `hold<C>`, as in its twin over a Bin whose iterator's drop observes the source, while the twin
    // over Array<i32>, whose iterator observes nothing, is valid; and a borrow of an abstract call's temporary ends with its full
    // expression, so a later use errs, as in its twin over Array<i32>. hold<C>'s abstract iterator passes the guard (an abstract part may
    // be an exclusive reference, the owner's Q1 (a), DECISIONS R4-M147), so its conflict is the Language problem its twin's is; its
    // erased destruction (16.3.3, BU-47's `0 Content store 0`), composed as a uniq/Self call (R4-M150), may store past `it` into storage
    // the body does not own what `it` carries, its own Loan after `it.next()`'s self-row (R4-M154), so `it`'s storage end errs too.
    [Fact]
    public void AnAbstractDestructionOrTemporaryIsCheckedInItsDefinition()
    {
        var c = MirBuildTest.Compile(Prelude + """
                struct Bin
                    Self is Iterable
                    associate Iterable.IteratorType(source) is BinIterator during source
                    var items: Array<i32>
                    public init(items: Array<i32>) => self.items = items@move
                    public func iterate(self: ref/Self during source) -> BinIterator during source => BinIterator.init(self.items.iterate())
                struct BinIterator {source}
                    Self is Iterator
                    associate Iterator.Item is i32
                    var inner: ArrayIterator<i32> during source
                    public init(inner: ArrayIterator<i32> during source) => self.inner = inner@move
                    public func next(self: uniq/Self) -> Option<i32>
                        match self.inner.next()
                            .Some(let v) => return .Some(v@follow)
                            .None => return .None
                    drop
                        match self.inner.next()
                            .Some(let v) => Console.writeLine("drop sees \(v@follow)")
                            .None => Console.writeLine("drop sees none")
                func hold<C>(first: C, second: C) -> ()
                    C is Iterable
                    var local = first@move
                    var it = local.iterate()
                    _ = it.next()
                    local = second@move
                func holdBin(first: Bin, second: Bin) -> ()
                    var local = first@move
                    var it = local.iterate()
                    _ = it.next()
                    local = second@move
                func holdArray(first: Array<i32>, second: Array<i32>) -> ()
                    var local = first@move
                    var it = local.iterate()
                    _ = it.next()
                    local = second@move
                func keep<T>(make: () -> T) -> ()
                    let r = make()@ref
                    inspect(r)
                func keepArray(make: () -> Array<i32>) -> ()
                    let r = make()@ref
                    inspect(r)
                """);
        Assert.Equal(
            ["hold: local = second@move", "hold: var it = local.iterate()", "holdBin: local = second@move", "keep: make()", "keepArray: make()"],
            Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]));
    }

    // SPEC 12.2, 15.6 (A3 E13 (1a), (2); prototype round 13's 136-137, n1-n2, s1-s2, fr-rs1, 131 and 130g): an operation evaluates its
    // operands in order and uses each one's value after its access, so operand i's access is checked with the values of the operands up to
    // it and the holders of the later ones: a Place read before a later operand reads through an exclusive reference to it errs, read
    // after it is valid, whether the operands are a call's (named ones, an unbound reference's receiver supplied after a parameter, a
    // setter's value before its receiver, a Value callee before its arguments), a by-value receiver's, an aggregate's or an operator's; a
    // later shared argument also meets the earlier argument's activation at its Reborrow's parent Loan (131c; SPEC 15.6.7, 23.1.2).
    [Fact]
    public void AnOperandIsCheckedWithTheValuesEvaluatedAroundIt()
        => Assert.Equal(
            [
                "o136b: give2(x, r@follow)", "o136d: (x, r@follow)", "o136f: x + r@follow", "o136g: x.plus(r@follow)", "o137b: (x@uniq, x)",
                "o137c: (r, x)", "o137e: x", "n2: x", "s2: g", "rs1: x",
                "o131a: give(r, x)", "o131b: giveR(r, x)", "o131c: x", "o131c: giveS(r, x) CallActivationConflict_Kd", "o130g: bump(value)",
            ],
            Problems(Order + """
                func o136a()
                    var x = 1
                    let r = x@uniq
                    give2(r@follow, x)
                func o136b()
                    var x = 1
                    let r = x@uniq
                    give2(x, r@follow)
                func o136c()
                    var x = 1
                    let r = x@uniq
                    let t = (r@follow, x)
                    inspect(t)
                func o136d()
                    var x = 1
                    let r = x@uniq
                    let t = (x, r@follow)
                    inspect(t)
                func o136e()
                    var x = 1
                    let r = x@uniq
                    let s = r@follow + x
                func o136f()
                    var x = 1
                    let r = x@uniq
                    let s = x + r@follow
                func o136g()
                    var x = Num.init()
                    let r = x@uniq
                    _ = x.plus(r@follow)
                func o136h()
                    var x = Num.init()
                    let r = x@uniq
                    _ = r@follow.plus(x)
                func o137a()
                    var x = 1
                    _ = (x, x@uniq)
                func o137b()
                    var x = 1
                    let t = (x@uniq, x)
                    inspect(t)
                func o137c()
                    var x = 1
                    let r = x@uniq
                    _ = (r, x)
                func o137d()
                    var x = 1
                    let r = x@ref
                    _ = (r, x)
                func o137e()
                    var x = 1
                    let r = x@uniq
                    _ = (x, r)
                func n1()
                    var x = 1
                    let r = x@uniq
                    give2(b: r@follow, a: x)
                func n2()
                    var x = 1
                    let r = x@uniq
                    give2(b: x, a: r@follow)
                func s1()
                    var g = Gauge.init()
                    let r = g@uniq
                    g.level = r@follow.level
                func s2()
                    var g = Gauge.init()
                    let r = g@uniq
                    g.level = r@follow.level
                    inspect(r)
                func rs1()
                    var b = Box.init()
                    var x = b@ref
                    let r = x@uniq
                    Box.f(x, r@follow)
                func o131a()
                    var x = 1
                    let r = x@uniq
                    give(r, x)
                func o131b()
                    var x = 1
                    let r = x@uniq
                    giveR(r, x)
                func o131c()
                    var x = 1
                    let r = x@uniq
                    giveS(r, x)
                func o131d()
                    var x = 1
                    give(x@uniq, x)
                func o131e()
                    var x = 1
                    let r = x@uniq
                    give(r, r@follow)
                func o131f()
                    var z = 0
                    var s = S.init(r: z@ref)
                    setN(s@uniq, s.n)
                func o130g()
                    var value: i32 = 1
                    let r = value@uniq
                    var bump = func [r] (n: i32) => r@follow += n
                    bump(value)
                """));

    // SPEC 15.6 (A3 E13 (1a) as superseded by (c2); rule R, PLAN G3008; prototype 140, u1-u2, c1): an operand's own value is used by its
    // operation after its access where the operation keeps it, an rvalue's value operands and a call's inputs, so moving a holder that
    // carries a Loan on its own part errs where it is evaluated, whether the value is used later or not; a holder whose Loan is on another root
    // does not, nor does the Copy of a part whose own Type names no Origin, though the holder carries an exclusive Loan on it (u1, u2).
    [Fact]
    public void AnOperandIsCheckedWithItsOwnValue()
        => Assert.Equal(
            ["o140a: s", "o140b: s", "o140c: s", "o140e: s", "o140f: s", ": func [s@move]() => ()"],
            Problems(Order + """
                func o140a()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    give2T(s@move, 1)
                func o140b()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    _ = (s@move, 1)
                func o140c()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    let t = (s@move, 1)
                    inspect(t)
                func o140d()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    give2(s.n, s.n)
                func o140e()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    let t = s@move
                func o140f()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    let t = s@move
                    inspect(t)
                func o140g()
                    var z = 0
                    var y = 0
                    var s = S.init(r: z@ref)
                    let r2 = y@ref
                    s.r = r2
                    let t = s@move
                func u1()
                    var z = 0
                    var s = SU.init(r: z@uniq)
                    s.r = s.n@uniq
                    give2(s.n, 1)
                func u2()
                    var z = 0
                    var s = SU.init(r: z@uniq)
                    s.r = s.n@uniq
                    let t = s.n
                func c1()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    let c = func [s@move] () => ()
                """));

    // SPEC 15.6 ((c2), superseding A3 E13 (1a)'s operand sentence; rule R, PLAN G3008): an operation that keeps none of its operands (a
    // comparison, arithmetic) uses them at its point and gives a value that carries none, so its read of a holder carrying a Loan on its own
    // Place is checked only against the values used after it and the values it stores: u2eqUsed errs, for s is used after. A value carries the
    // Loans in the Origins of its Type, and an i32 has none, so change3 leaves the Loan on value in item alone and every later use of value is
    // valid (sibling, siblingReturn, siblingTwice, siblingHolder, siblingStored), as is a call that keeps a Copy of s.n (u2call).
    [Fact]
    public void AnOperationKeepingNoOperandUsesItAtItsPoint()
        => Assert.Equal(
            [
                "u2eqUsed: s.n == 1", "u2eqUsed: s@ref",
            ],
            Problems(Order + """
                func change3(target: uniq/i32, amount: i32) => target@follow = amount + 1
                func giveN(a: i32) => ()
                func sibling() -> bool
                    var value = 42
                    let item = (value@uniq, 7)
                    change3(item.0, item.1)
                    return value == 8
                func siblingReturn() -> i32
                    var value = 42
                    let item = (value@uniq, 7)
                    change3(item.0, item.1)
                    let b = value == 8
                    return 1
                func siblingTwice() -> bool
                    var value = 42
                    let item = (value@uniq, 7)
                    change3(item.0, item.1)
                    let b = value == 8
                    return b and value == 9
                func siblingHolder() -> i32
                    var value = 42
                    let item = (value@uniq, 7)
                    change3(item.0, item.1)
                    let k = item.1
                    let w = value
                    return k + w
                func siblingStored() -> i32
                    var value = 42
                    let item = (value@uniq, 7)
                    change3(item.0, item.1)
                    let w = value
                    value = 3
                    return w
                func u2eq() -> bool
                    var z = 0
                    var s = SU.init(r: z@uniq)
                    s.r = s.n@uniq
                    return s.n == 1
                func u2eqUsed() -> bool
                    var z = 0
                    var s = SU.init(r: z@uniq)
                    s.r = s.n@uniq
                    let b = s.n == 1
                    inspect(s@ref)
                    return b
                func u2arith() -> i32
                    var z = 0
                    var s = SU.init(r: z@uniq)
                    s.r = s.n@uniq
                    return s.n + 1
                func u2call()
                    var z = 0
                    var s = SU.init(r: z@uniq)
                    s.r = s.n@uniq
                    giveN(s.n)
                """));

    // SPEC 15.6, 15.6.3, 15.6.7 (A3 E13 (1b), (1c), (1d); prototype a1-a2, rf1-rf2, b1-b2, 41o, d1-d3): an activation takes the other
    // operands' values, not the holders live into its call, so a reference read before the call and not used after it does not conflict;
    // a borrow takes its R2 parents within E3's bound, whatever its destination's liveness, and E5's seed; a borrow past w.p's exclusive layer
    // carries, at W5's one Origin, the exclusive Loan on w.p@follow.r. The value that stores r lends to itself, whatever leads to it (15.6.2; rule R,
    // PLAN G3008): b1 and b5 are valid, for the borrow alone is used after and may write nothing; b8 too, whose c may hold an exclusive reference, but at
    // no Origin that has the Loan; b2 and b6 use a holder that may write there, b3's borrow is exclusive, b4's w.p is a shared borrow of the s that
    // is lent, and in b7 a fixed Origin has the Loan. An observing destruction takes the value it destroys, so a holder that carries a Loan on its
    // own part errs where it is destroyed.
    [Fact]
    public void AnActivationABorrowAndADestructionTakeTheirValues()
        => Assert.Equal(
            [
                "a2: give(y@uniq, r@follow) CallActivationConflict_Kd", "rf1: s.r@follow@uniq", "rf2: s.r@follow@uniq",
                "b2: w.p@follow.r@follow@ref", "b3: w.p@follow.r@uniq", "b4: s.r@uniq", "b6: p@follow.r@follow@ref", "b7: v.p@follow.r@follow@ref",
                "o41o: s@uniq", "d1: var q = Q2.init(r: z@uniq)", "d3: q = Q2.init(r: z2@uniq)",
            ],
            Problems(Order + """
                struct W6 {a}
                    public var p: ref/S5{b} during a
                        origin b.a == a
                    public var q: uniq/(ref/i32 during a) during a
                    public init(p: ref/S5{b} during a, q: uniq/(ref/i32 during a) during a)
                        origin b.a == a
                        self.p = p
                        self.q = q
                struct S9 {a}
                    public var r: ref/i32 during a
                    public var q: uniq/(ref/i32 during a) during a
                    public init(r: ref/i32 during a, q: uniq/(ref/i32 during a) during a)
                        self.r = r
                        self.q = q
                struct WT<T> {a}
                    public var k: ref/T during a
                    public var q: uniq/(ref/T during a) during a
                    public init(k: ref/T during a, q: uniq/(ref/T during a) during a)
                        self.k = k
                        self.q = q
                struct C<T> {a}
                    public var r: ref/T during a
                    public var v: T
                    public init(r: ref/T during a, v: T)
                        self.r = r
                        self.v = v@move
                func a1()
                    var y = 1
                    let r = y@ref
                    give(y@uniq, r@follow)
                func a2()
                    var y = 1
                    let r = y@ref
                    give(y@uniq, r@follow)
                    inspect(r)
                func rf1()
                    var z = 0
                    var w = 0
                    var s = S7.init(r: z@uniq, q: w@ref)
                    s.q = s.r@follow@ref
                    let t = s.r@follow@uniq
                func rf2()
                    var z = 0
                    var w = 0
                    var s = S7.init(r: z@uniq, q: w@ref)
                    s.q = s.r@follow@ref
                    let t = s.r@follow@uniq
                    inspect(t)
                func b1()
                    var y = 0
                    var o = y@ref
                    var s = S5.init(r: y@ref)
                    var w = W5.init(p: s@uniq, q: o@uniq)
                    w.q = w.p@follow.r@uniq
                    let t = w.p@follow.r@follow@ref
                    inspect(t)
                func b2()
                    var y = 0
                    var o = y@ref
                    var s = S5.init(r: y@ref)
                    var w = W5.init(p: s@uniq, q: o@uniq)
                    w.q = w.p@follow.r@uniq
                    let t = w.p@follow.r@follow@ref
                    inspect(t)
                    inspect(w.q)
                func b3()
                    var y = 0
                    var o = y@ref
                    var s = S5.init(r: y@ref)
                    var w = W5.init(p: s@uniq, q: o@uniq)
                    w.q = w.p@follow.r@uniq
                    let t = w.p@follow.r@uniq
                    inspect(t)
                func b4()
                    var y = 0
                    var o = y@ref
                    var s = S5.init(r: y@ref)
                    var w = W6.init(p: s@ref, q: o@uniq)
                    w.q = s.r@uniq
                    let t = w.p@follow.r@follow@ref
                    inspect(t)
                func b5()
                    var y = 0
                    var o = y@ref
                    var s = S9.init(r: y@ref, q: o@uniq)
                    let p = s@uniq
                    p@follow.q = p@follow.r@uniq
                    let t = p@follow.r@follow@ref
                    inspect(t)
                func b6()
                    var y = 0
                    var o = y@ref
                    var s = S9.init(r: y@ref, q: o@uniq)
                    let p = s@uniq
                    p@follow.q = p@follow.r@uniq
                    let t = p@follow.r@follow@ref
                    inspect(t)
                    inspect(p@follow.q)
                func b7(w: W5{o})
                    var v = w@move
                    v.q = v.p@follow.r@uniq
                    let t = v.p@follow.r@follow@ref
                    inspect(t)
                func b8<T>(x: T, y: T)
                    var o = x@ref
                    var w = WT<T>.init(k: x@ref, q: o@uniq)
                    w.q = w.k@uniq
                    let c = C<T>.init(r: w.k@follow@ref, v: y@move)
                    let t = w.k@follow@ref
                    inspect(c)
                    inspect(t)
                func o41o()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    let p = s@uniq
                    p.n = 5
                    inspect(p.r@follow)
                func d1()
                    var z = 0
                    var q = Q2.init(r: z@uniq)
                    q.r = q.n@uniq
                func d2()
                    var z = 0
                    var y = 0
                    var q = Q2.init(r: z@uniq)
                    q.r = y@uniq
                func d3()
                    var z = 0
                    var z2 = 0
                    var q = Q2.init(r: z@uniq)
                    q.r = q.n@uniq
                    q = Q2.init(r: z2@uniq)
                """));

    // SPEC 8.14, 15.6.7 (A3 E13 (3), (4), review N3; prototype 132, 134, 138, 139): a pair-layer acquisition is its own Assign's borrow in its
    // marker's mode: an invocation's input reserves in its exclusive case, activated at its Call, so a shared borrow of its Place before
    // the Call is valid; elsewhere (a local, a tuple's element, a capture) it is a live exclusive borrow; and in a view where the pair
    // layer is a reference its step is a borrow Deref's, so a borrow through the layer meets it. Each body errs in its uniq view, p139d at
    // `x@ref`, which no store causes (an Unsupported_Kd until R4-M147 removed P13's body hold).
    [Fact]
    public void APairLayerAcquisitionBorrowsAsItsMarkerSays()
    {
        var c = MirBuildTest.Compile(Prelude + Order + """
                func p132a<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    inner2(v@ref, v)
                func p132c<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    inner3(v, v@ref)
                func p132h<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    inner9(v, v)
                func p132m<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    let u = v@follow@ref
                    innerR(v, u)
                func p134a<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    let u = v@follow@ref
                    _ = (v, u)
                func p134c<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    inner11(do => v, peek(v@follow@ref))
                func p134e<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    let t = (v, peek(v@follow@ref))
                func p138a<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    let u = v@follow@ref
                    let c = func [v, u] () => ()
                func p138c<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    let u = v@follow@ref
                    let c = func [u, v] () => ()
                func p138d<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    runF(func [v] () => (), peek(v@follow@ref))
                func p139a<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    inner11(v, peek(v@follow@ref))
                func p139c<s/T>(p: s/T, item: T) -> ()
                    s is ref or uniq
                    T is Copy
                    var x = item
                    inner11(x@s, peek(x@ref))
                func p139d<s/T>(p: s/T, item: T) -> ()
                    s is ref or uniq
                    T is Copy
                    var x = item
                    let a = x@s
                    let k = peek(x@ref)
                    inner11(a, k)
                func pN3<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    let a = v
                    let k = peek(v@follow@ref)
                    inner11(a, k)
                func pIn<s/T>(p: s/T) -> ()
                    s is ref or uniq
                    var v = p
                    inner11(v, 1)
                """);
        Assert.Equal(
            [
                "p132a: inner2(v@ref, v) CallActivationConflict_Kd", "p132c: inner3(v, v@ref) CallActivationConflict_Kd",
                "p132h: inner9(v, v) CallReservationConflict_Kd", "p132m: innerR(v, u) CallActivationConflict_Kd", "p134a: v",
                "p134c: v@follow@ref", "p134e: v@follow@ref", ": func [v, u]() => ()", ": func [u, v]() => ()", "p138d: v@follow@ref",
                "p139d: x@ref", "pN3: v@follow@ref",
            ],
            Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.Unsupported_Kd]));
    }

    // A3 E5, CS_call (100d, 101, 110, 111): an activation is checked with the states of the holders its reservation's own Loans name, so
    // reserving a holder that refers to itself conflicts at the call though the holder is not used afterwards; a sibling Field does not.
    [Fact]
    public void AnActivationIsCheckedWithItsReservationsHolders()
        => Assert.Equal(
            ["e100d: keepT(r@follow@uniq) CallActivationConflict_Kd", "e101: setN(s@uniq, 5) CallActivationConflict_Kd"],
            Problems("""
                func e100d()
                    var z = 0
                    var s = S.init(r: z@ref)
                    let r = s@uniq
                    r.r = r.n@ref
                    let q = keepT(r@follow@uniq)
                    q.n = 5
                    inspect(q.r@follow)
                func e101()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    setN(s@uniq, 5)
                func e110()
                    var y = 0
                    var x = y@ref
                    inspect(x@uniq)
                func e111()
                    var z = 0
                    var s = S.init(r: z@ref)
                    s.r = s.n@ref
                    setM(s.m@uniq)
                """));

    // R4-M36, R4-M51, A3 5: a Drop whose Type's destruction walk passes its depth bound and a call whose contract Binding does not
    // instantiate (CallRetention.Limit: storage nested past its depth bound, as a growing recursive Type's) are not classified:
    // OwnershipDepthLimit_Kd there (the owner's 「G272: (1)」, R4-M153), and no Loan problem; a body without a Loan, which no conflict can
    // depend on, reports neither. The parameter's Drop is located at its parameter (DECISIONS BU-48's locations, settled (a): a parameter's
    // record at its Type occurrence, R4-M90 D6's rule extended).
    [Fact]
    public void AnUnclassifiedDestructionOrCallIsUnsupported()
    {
        var c = MirBuildTest.Compile(Prelude + "func deep(n: Nest<ref/i32 during a>)\n    let r = n@ref\n" +
            "func unborrowed(n: Nest<ref/i32 during a>)\n    let r = 1\nfunc made()\n    var y = 1\n    let n = Nest<ref/i32>.init(value: y@ref)\n" +
            "func unlent(x: ref/i32)\n    let n = Nest<ref/i32>.init(value: x)\n");
        var program = Analyze(c);
        Assert.Equal(
            ["OwnershipDepthLimit_Kd Nest<ref/i32 during a>", "OwnershipDepthLimit_Kd Nest<ref/i32>.init(value: y@ref)"], // The parameter's at its Type (BU-48 (a)).
            program.Problems.All.ToArray().Where(static x => !x.IsRecord && x.Subject.Module == 0).Select(x => $"{x.Code} {Line(c, x.Subject)}"));
    }

    // R4-M70 (SPEC 23.1.2, R4-M10): an Opaque site's value is {Φ_E}. The site rests on a recorded error, so a conflict found only through it
    // is derived and never arises (the 1c design's op6; R5's Q21 review N3: a failed member access whose operand's Loan a kept temp holds,
    // `get(x@ref).missing` and `(p@uniq).missing`), while a Loan another holder keeps is checked: op5's p, o7's r, and j1's h on the path
    // that does not replace it.
    [Fact]
    public void AnOpaqueValueCarriesNoLoan()
        => Assert.Equal(
            ["op5: x = 2", "o7: x = 2", "j1: x = 2"],
            RejectedProblems("""
                func get(a: ref/i32) -> ref/i32 during a => a
                func op5()
                    var x = 1
                    let p = x@ref
                    let r = bogus(p)
                    x = 2
                    inspect(r)
                    inspect(p)
                func op6()
                    var x = 1
                    let p = x@ref
                    let r: ref/i32 = bogus(p)
                    x = 2
                    inspect(r)
                func o7()
                    var x = 1
                    let r = x@ref
                    let s: ref/i32 = undefinedFn(r)
                    x = 2
                    inspect(s)
                    inspect(r)
                func j1(c: bool)
                    var x = 1
                    let r = x@ref
                    var h: ref/i32 = r
                    if c
                        h = undefinedFn(0)
                    x = 2
                    inspect(h)
                func kept()
                    var x = 1
                    let r: ref/i32 = get(x@ref).missing
                    x = 5
                    _ = r@follow
                func keptUnique()
                    var p = Pair.init()
                    let r: uniq/Pair = (p@uniq).missing
                    _ = p.a
                    _ = r.a
                """));

    // SPEC 4.8.2 (A3 E6, ret): a Slice handle is a borrow, so a call retaining it by its own Origin also carries what a read through it
    // reaches, and one retaining only its elements' Origins (toArray) keeps their Loans but not the handle's (SliceToArrayTest's References),
    // also through a view of a view (m27): retained's Type names the elements' Origin alone (rule R, SPEC 15.6, "A value carries the Loans in
    // the Origins of its Type"; DECISIONS Q34).
    [Fact]
    public void ASliceHandleIsABorrowForRetention()
        => Assert.Equal(
            ["elementsKept: number = 5"],
            Problems("""
                func copiedThenWritten()
                    var first = 4
                    var second = 7
                    var values: [2 of ref/i32] = [first@ref, second@ref]
                    let copied = values.slice().toArray()
                    values[0] = second@ref
                    inspect(copied)
                func copiedThenReplaced()
                    var number = 42
                    var copied = 1
                    var references: [_ of ref/i32] = [number@ref]
                    let retained = references.slice().toArray()
                    references = [copied@ref]
                    inspect(retained)
                func elementsKept()
                    var number = 42
                    var references: [_ of ref/i32] = [number@ref]
                    let retained = references.slice().toArray()
                    number = 5
                    inspect(retained)
                func m27()
                    var number = 42
                    var copied = 1
                    var references: [_ of ref/i32] = [number@ref]
                    let retained = references.sliceUniq().slice().toArray()
                    references = [copied@ref]
                    inspect(retained)
                """));

    // SPEC 14.8.3 (A3 E7; 43a, 92, 102, 103, 104, 44a–44c): a guard candidate's guard-local Origin ends at the guard's cleanup, so a value
    // that keeps it, stored into a holder used afterwards or through a live reference, escapes the guard at the candidate; a value read or
    // copied out of the candidate does not, nor one overwritten before its next use; another EndBorrow, which a transfer abandoning a
    // reservation or a comparison operand ends on its edge, checks nothing. The builder names every candidate through the Subject's
    // temporary, past its shared Deref (so 92g, 93 and 93g are 92 in MIR).
    [Fact]
    public void AGuardCandidatesOriginEndsAtItsCleanup()
        => Assert.Equal(
            ["g43a: let d", "g92: let d", "g102: let d"],
            Problems("""
                func g43a()
                    let fallback = Data.init()
                    let packet: Packet = .Data(Data.init())
                    var saved = fallback@ref
                    match packet
                        .Data(let d) if save(saved@uniq, d) => ()
                        .Link(let r) if save(saved@uniq, r@follow@copy) => ()
                        _ => ()
                    inspect(saved)
                func g92()
                    var x: Choice = .Data(1)
                    var z: Choice = .Empty
                    var other = 0
                    var slot = x@uniq
                    var slot2 = z@uniq
                    var rr = slot@uniq
                    var saved = other@ref
                    match rr@follow@follow
                        .Data(let d) if (label w: do
                            saved = d@follow@ref
                            rr = slot2@uniq
                            exit to w true
                        ) => ()
                        _ => ()
                    inspect(saved)
                func g102()
                    let fallback = Data.init()
                    let packet: Packet = .Data(Data.init())
                    var holder = Holder.init(saved: fallback@ref)
                    let w = holder@uniq
                    match packet
                        .Data(let d) if (label g: do
                            w.saved = d
                            exit to g true
                        ) => ()
                        _ => ()
                    inspect(w)
                func g103()
                    let packet: Packet = .Data(Data.init())
                    var n = 0
                    match packet
                        .Data(let d) if (label g: do
                            n = d@follow.count
                            exit to g true
                        ) => ()
                        _ => ()
                    inspect(n)
                func g104(c: bool)
                    let other = Data.init()
                    let packet: Packet = .Data(Data.init())
                    var tmp = other@ref
                    while c
                        match packet
                            .Data(let d) if (label g: do
                                tmp = d
                                exit to g true
                            ) => ()
                            _ => ()
                        tmp = other@ref
                    inspect(tmp)
                func g44a(p: bool) -> i32
                    var x = 1
                    give(x@uniq, label w: do
                        if p => return 0
                        exit to w 1
                    )
                    inspect(x)
                    return 1
                func g44b(p: bool) -> i32
                    var x = 1
                    var y = 2
                    let same = x == label w: do
                        if p => return 0
                        exit to w y
                    x = 3
                    inspect(same)
                    return 1
                func g44c(root: uniq/Tree)
                    var cursor = root
                    while cursor.children.length > 0
                        cursor = cursor.child(label w: do
                            if stop() => exit
                            exit to w 0
                        )
                    cursor.value = 1
                """));

    // SPEC 14.8.3 (A3 E7; 1c design review item 4): a guard candidate's guard-local Origin needs no Loan, so a view without one still checks
    // its guards: a value that keeps the candidate in a holder used afterwards, or in the result, escapes at the candidate; a guard that only
    // reads the candidate does not.
    [Fact]
    public void AGuardIsCheckedInAViewWithoutALoan()
        => Assert.Equal(
            ["localNoLoan: let d", "pickNoLoan: let d"],
            Problems("""
                func localNoLoan(packet: ref/Packet, fallback: ref/Data)
                    var saved = fallback
                    match packet@follow
                        .Data(let d) if (label g: do
                            saved = d
                            exit to g true
                        ) => ()
                        _ => ()
                    inspect(saved)
                func pickNoLoan(packet: ref/Packet during p, fallback: ref/Data during p) -> ref/Data during p
                    var saved = fallback
                    match packet@follow
                        .Data(let d) if (label g: do
                            saved = d
                            exit to g true
                        ) => ()
                        _ => ()
                    return saved
                func localValid(packet: ref/Packet, fallback: ref/Data)
                    var saved = fallback
                    match packet@follow
                        .Data(let d) if (label g: do
                            inspect(d)
                            exit to g true
                        ) => ()
                        _ => ()
                    inspect(saved)
                """));

    // The SPEC examples of the guard, reservation and destruction sections (tests/diagnostics/spec-cases.json: family F3, SPEC 14.8.3,
    // 15.6.6, 15.6.7 and 15.6.4's calls) get exactly the Loan problems their records give, from A5 run on the MIR here;
    // VerifiedSpecExampleTest checks the driver's records of the landed families (F1 and F3, unit 1b-5b-1).
    [Theory]
    [MemberData(nameof(SpecVariants))]
    public void TheSpecExamplesGetTheirLoanCodes(string name)
    {
        var example = DiagnosticCorpus.SpecCases.Single(x => x.Name == name[..name.LastIndexOf('/')]);
        var variant = example.Variants[int.Parse(name[(name.LastIndexOf('/') + 1)..], System.Globalization.CultureInfo.InvariantCulture)];
        var source = DiagnosticCorpus.Source(example, variant);
        var c = CompilationTestHelper.ParseSuccess(source, "Hello.kimi");
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        var program = c.BuildMir();
        new Stratum(c.Types).Run(program);
        Assert.Equal(
            variant.Expected.Where(static x => LoanCodes.Contains(Enum.Parse<DiagnosticCode>(x.Code)))
                .Select(x => $"{x.Code} {source.AsSpan(0, new SyntaxLocation(x.Line).Resolve(source).Start).Count('\n') + 1}").Order(StringComparer.Ordinal),
            program.Problems.All.ToArray().Where(static x => LoanCodes.Contains(x.Code) && x.Subject.Module == 0)
                .Select(x => $"{x.Code} {source.AsSpan(0, c.SyntaxOf(x.Subject).Span.Start).Count('\n') + 1}").Order(StringComparer.Ordinal));
    }

    // A3 6.4, R4-M3a: a problem's facts are its Loan's or guard candidate's anchor and its witness: the holder's next use in its chain (for
    // an activation from its call on; past it the holder's declaration as a Store, as `saved` after the match), or the store that carries
    // the Loan (selfStore, by rule R, AStoredValueIsCheckedInTransit; TheWarningCarriesItsFacts's `Store b`); and an activation's
    // reservation.
    [Fact]
    public void AProblemNamesItsLoanAndWitness()
    {
        var c = MirBuildTest.Compile(Prelude + """
            func sharedThenWrite()
                var x = 1
                let r = x@ref
                x = 2
                inspect(r)
            func selfStore(y: ref/i32)
                var x = y
                x = pin(x@ref)
                inspect(x)
            func activated()
                var a = Pair.init()
                two(a@uniq, a@ref)
            func escaped()
                let fallback = Data.init()
                let packet: Packet = .Data(Data.init())
                var saved = fallback@ref
                match packet
                    .Data(let d) if save(saved@uniq, d) => ()
                    _ => ()
                inspect(saved)
            """);
        var program = Analyze(c);
        var problems = program.Problems.All.ToArray();
        Assert.Equal(
            [
                "x = 2: Anchor x@ref, Use inspect(r)", "x = pin(x@ref): Anchor x@ref, Store x = pin(x@ref)",
                "two(a@uniq, a@ref): Anchor a@ref, Use two(a@uniq, a@ref), Reservation a@uniq",
                "let d: Anchor let d, Store var saved = fallback@ref",
            ],
            problems.Select((x, i) => (x, i)).Where(static x => LoanCodes.Contains(x.x.Code)).Select(x =>
                $"{Line(c, x.x.Subject)}: {string.Join(", ", program.Problems.Facts(x.i).ToArray().Select(f => $"{f.Kind} {Line(c, f.Site)}"))}"));
    }

    // A3 6.4 (DIAGNOSTICS A6 `Store`): a holder whose next use lies past the chain, after the `if` it leaves, is witnessed by its
    // declaration, the value retaining the Loan: a chain between body Origins (OriginRelationDiagnosticTest) and a fixed input's capture
    // (InputDependentValueCallTest), its slot written `during r`: unwritten, a captured `let` local's slot is its own region (PLAN G492-a
    // (ii)), carried at its candidate, r's published value (the owner's O-385 (a)), while the Closure's signature only names r's region,
    // which gives no premise there (SPEC 15.6.5's last clause; R7-O2 A1), so the body's store is Unknown and no Loan is followed
    // (InputDependentValueCallTest.AFixedInputIsNoPerCallInput's hp1 row; whether a `let` bound reads as published is D-993's).
    [Theory]
    [InlineData(
        "struct H {s}\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\nfunc f() -> ()\n    let v = 7\n    let h = H.init(v@ref)\n" +
        "    var keep = h.item\n    if true\n        let w = 9\n        let r: ref/i32 during h.s = w@ref\n        keep = r\n    Console.writeLine(\"\\(keep@follow)\")\npublic func main() => ()\n",
        "let w = 9: Anchor w@ref, Store var keep = h.item")]
    [InlineData(
        "func use() -> i32\n    let x: i32 = 4\n    let r = x@ref\n    let start: ref/i32 during r = r\n    var c = func [var start] (n: ref/i32 during r) -> ref/i32 during r\n        let old = start\n" +
        "        start = n\n        return old\n    if x > 0\n        let y: i32 = 5\n        c(y@ref)\n    let z = c(r)\n    return z@follow\npublic func main() => ()\n",
        "let y: i32 = 5: Anchor y@ref, Store var c = func [var start](n: ref/i32 during r) -> ref/i32 during r")]
    public void AHolderUsedPastTheChainIsWitnessedByItsDeclaration(string source, string problem)
        => Assert.Equal([problem], Witnessed(source));

    // DIAGNOSTICS A6 `Use`: an undecided holder and its decided twin (BlockEscapeLoanTest) leave a labeled do by its exits only, whose
    // drop chain reaches the holder's next use, which witnesses: since R4-M175 the body end of a do that is no Never form has no check
    // edge, where the walk stopped at the declaration witness before (a record-selection move, DECISIONS Q13: same code, subject, count).
    [Theory]
    [InlineData(
        "func inspect<T>(value: ref/T) => ()\nfunc show(c: bool) -> ()\n    let z = 1\n    var o: Option<ref/i32> = .Some(z@ref)\n    let k = label block: do\n        let n = 5\n" +
        "        o = .Some(n@ref)\n        if c\n            exit to block 0\n        exit to block 1\n    inspect(o@ref)\n    Console.writeLine(\"\\(k)\")\n\npublic func main() -> ()\n    show(true)\n",
        "let n = 5: Anchor n@ref, Use o@ref")]
    [InlineData(
        "func inspect<T>(value: ref/T) => ()\nfunc show(c: bool) -> ()\n    let z = 1\n    var o = z@ref\n    let k = label block: do\n        let n = 5\n        o = n@ref\n" +
        "        if c\n            exit to block 0\n        exit to block 1\n    inspect(o@ref)\n    Console.writeLine(\"\\(k)\")\n\npublic func main() -> ()\n    show(true)\n",
        "let n = 5: Anchor n@ref, Use o@ref")]
    public void AHolderLeavingADoByItsExitsIsWitnessedByItsUse(string source, string problem)
        => Assert.Equal([problem], Witnessed(source));

    // DIAGNOSTICS A6 `Store` (Z18b, PLAN G396 (4)'s E1): a problem whose element (a Loan, or for err(ended) the guard value's γ_H) the
    // check found in E names E's store: the nearest location backward from the access, along the edges the forward solve carries a
    // state on (MirDataflow.Carries), whose entries put the element into E (MirBorrows.Flow's eStores), never past one that ends it. An
    // access: a write and the storage end (also in a closure's body), a call's W, a derived one (Cause, rule W); a loop's back edge;
    // err(ended) via E, derived (one save) and shown (two); an activation (its Reservation kept); a raw pointer's store and a
    // destruction's Keep into E; assumed paths (SPEC 14.10.3: after a return, both sides, and a store there that never reaches the real
    // path, no problem); a nearer store into E without the Loan (.None) skipped; nested loops; the access's own ending read on the back
    // edge. Stores that share their text: ALoanFoundInEIsWitnessedByTheStoreOnItsPath; the effect rule's row:
    // AnEffectOnALoanKeptInEIsWitnessedByItsStore. Fail-before (28ea0beac): each Store was the access's own subject.
    [Theory]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>)) -> i32\n    var short = 2\n    p@follow = .Some(short@ref)\n    short = 3\n" +
        "    return 0\n",
        "short = 3: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>)) -> i32\n    let short = 2\n    p@follow = .Some(short@ref)\n    return 0\n",
        "let short = 2: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref")]
    [InlineData(
        "func put7(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: (ref/i32 during b, Option<ref/(ref/i32 during b) during a>))\n" +
        "    slot@follow = v\nfunc bad(s: uniq/(ref/i32 during q)) -> i32\n    var short = 2\n" +
        "    put7(s, short@ref, (short@ref, .None))\n    short = 3\n    return 0\n",
        "short = 3: Anchor short@ref, Store put7(s, short@ref, (short@ref, .None)), Cause (short@ref, .None), Cause (short@ref, .None)")]
    [InlineData(
        "func put7(slot: uniq/(ref/i32 during a), v: ref/i32 during b, w: (ref/i32 during b, Option<ref/(ref/i32 during b) during a>))\n" +
        "    slot@follow = v\nfunc use(p: uniq/(ref/i32 during q)) -> i32\n    let f = func [] (s: uniq/(ref/i32 during q)) -> ()\n" +
        "        let short = 2\n        put7(s, short@ref, (short@ref, .None))\n    f(p)\n    return 0\n",
        "let short = 2: Anchor short@ref, Store put7(s, short@ref, (short@ref, .None)), Cause (short@ref, .None), Cause (short@ref, .None)")]
    [InlineData(
        "func put(slot: uniq/(Option<ref/i32 during a>), v: ref/i32 during a) => slot@follow = .Some(v)\n" +
        "func bad(p: uniq/(Option<ref/i32 during q>)) -> i32\n    var short = 2\n    put(p, short@ref)\n    short = 3\n    return 0\n",
        "short = 3: Anchor short@ref, Store put(p, short@ref), Cause short@ref")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>), c: bool) -> i32\n    var short = 2\n    while c\n        short = 3\n" +
        "        p@follow = .Some(short@ref)\n    return 0\n",
        "short = 3: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref | var short = 2: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref")]
    [InlineData(
        "struct Data\n    public var value: i32 = 0\n    public init() => ()\nenum Packet\n    Data(Data)\n    Empty\n" +
        "func save(slot: uniq/(ref/Data during s), value: ref/Data during s) -> bool => true\n" +
        "func escE(slot: uniq/(ref/Data during s))\n    let packet: Packet = .Data(Data.init())\n    match packet\n" +
        "        .Data(let d) if save(slot, d) => ()\n        _ => ()\n",
        "let d: Anchor let d, Store save(slot, d), Cause d | let packet: Packet = .Data(Data.init()): Anchor packet, Store save(slot, d), Cause d")]
    [InlineData(
        "struct Data\n    public var value: i32 = 0\n    public init() => ()\nenum Packet\n    Data(Data)\n    Empty\n" +
        "func save(slot: uniq/(ref/Data during s), value: ref/Data during s) -> bool => true\n" +
        "func escE(slot: uniq/(ref/Data during s))\n    let packet: Packet = .Data(Data.init())\n    match packet\n" +
        "        .Data(let d) if save(slot, d) and save(slot, d) => ()\n        _ => ()\n",
        "let d: Anchor let d, Store save(slot, d), Cause d, Cause d | let packet: Packet = .Data(Data.init()): Anchor packet, Store save(slot, d), Cause d, Cause d")]
    [InlineData(
        "struct Meter\n    public var n: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.n += 1\n" +
        "func bad(p: uniq/(Option<ref/Meter during q>)) -> i32\n    var m = Meter.init()\n    p@follow = .Some(m@ref)\n    m.bump()\n" +
        "    return 0\n",
        "m.bump(): Anchor m@ref, Store p@follow = .Some(m@ref), Reservation m, Cause m@ref | var m = Meter.init(): Anchor m@ref, Store p@follow = .Some(m@ref), Cause m@ref")]
    [InlineData(
        "func bad(p: raw/(raw/i32)) -> i32\n    var short = 2\n    let r: ref/i32 = short@ref\n    unsafe => *p = r@follow@raw\n" +
        "    short = 3\n    return 0\n",
        "")] // V from raw C A3a (SPEC 5, S1-h18; S2-h31): a write through a raw pointer retains nothing and reaches no storage the body does not own (until A3a: short = 3, Store *p = r@follow@raw)
    // V from B1a (S2-h3: a destruction whose drop stores through a raw layer retains nothing, so x's replacement keeps short's Loan nowhere).
    [InlineData(
        "struct WriterI\n    public var p: raw/(raw/i32)\n    public var q: raw/i32\n    public init(q: raw/i32)\n" +
        "        self.p = null\n        self.q = q\n    drop\n        unsafe => *self.p = self.q\nfunc bad(p: raw/(raw/i32)) -> i32\n" +
        "    var short = 2\n    let r: ref/i32 = short@ref\n    var x = WriterI.init(q: null)\n    x.q = r@follow@raw\n    x.p = p\n" +
        "    x = WriterI.init(q: null)\n    short = 3\n    return 0\n",
        "")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>)) -> i32\n    var short = 2\n    p@follow = .Some(short@ref)\n    return 0\n" +
        "    short = 3\n",
        "short = 3: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref | var short = 2: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>)) -> i32\n    var short = 2\n    return 0\n    p@follow = .Some(short@ref)\n" +
        "    short = 3\n",
        "short = 3: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>), c: bool) -> i32\n    var short = 2\n    if c\n        return 0\n" +
        "        p@follow = .Some(short@ref)\n    short = 3\n    return 1\n",
        "")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>)) -> i32\n    var short = 2\n    p@follow = .Some(short@ref)\n    p@follow = .None\n" +
        "    short = 3\n    return 0\n",
        "short = 3: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>), c: bool, d: bool) -> i32\n    var short = 2\n    while c\n        short = 3\n" +
        "        while d\n            p@follow = .Some(short@ref)\n    return 0\n",
        "short = 3: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref | var short = 2: Anchor short@ref, Store p@follow = .Some(short@ref), Cause short@ref")]
    public void ALoanFoundInEIsWitnessedByItsStore(string source, string problems)
        => Assert.Equal(problems.Length == 0 ? [] : problems.Split(" | ").Order(StringComparer.Ordinal), Witnessed(source).Order(StringComparer.Ordinal));

    // The same rule where a Loan's candidate stores share their text, so each problem's subject and Store are named by line (review C1):
    // two stores on disjoint paths, each access naming its own path's (never the other path's, Revision 0's least location); a path
    // whose Loan ended before the access (short = 4) names the other path's store, never the ended one; a second uniq Borrow stored in a
    // loop names the first store (3), never its own (6).
    [Theory]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>), c: bool) -> i32\n    var short = 2\n    let r = short@ref\n    if c\n" +
        "        p@follow = .Some(r)\n        return 1\n    p@follow = .Some(r)\n    short = 3\n    return 0\n",
        "8: Anchor short@ref, Store 7, Cause r, Cause r | 2: Anchor short@ref, Store 5, Cause r, Cause r")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>), c: bool) -> i32\n    var short = 2\n    let r = short@ref\n    if c\n" +
        "        p@follow = .Some(r)\n        short = 3\n        return 1\n    p@follow = .Some(r)\n    return 0\n",
        "6: Anchor short@ref, Store 5, Cause r, Cause r | 2: Anchor short@ref, Store 8, Cause r, Cause r")]
    [InlineData(
        "func bad(p: uniq/(Option<ref/i32 during q>), c: bool) -> i32\n    var short = 2\n    let r = short@ref\n    if c\n" +
        "        p@follow = .Some(r)\n        short = 4\n    else\n        p@follow = .Some(r)\n    short = 3\n    return 0\n",
        "6: Anchor short@ref, Store 5, Cause r, Cause r | 9: Anchor short@ref, Store 8, Cause r, Cause r")]
    [InlineData(
        "func bad(p: uniq/(Option<uniq/i32 during q>), c: bool) -> i32\n    var short = 2\n    p@follow = .Some(short@uniq)\n" +
        "    while c\n        let a = short\n        p@follow = .Some(short@uniq)\n        short = 4\n    return 0\n",
        "5: Anchor short@uniq, Store 3, Cause short@uniq | 6: Anchor short@uniq, Store 3, Cause short@uniq | 7: Anchor short@uniq, Store 3, Cause short@uniq, Cause short@uniq | 2: Anchor short@uniq, Store 3, Cause short@uniq")]
    public void ALoanFoundInEIsWitnessedByTheStoreOnItsPath(string source, string problems)
    {
        var c = MirBuildTest.Compile(source);
        var program = Analyze(c);
        int At(SourceRef site) => source.AsSpan(0, c.SyntaxOf(site).Span.Start).Count('\n') + 1;
        string Fact(ProblemFact f) => f.Kind == ProblemFactKind.Store ? $"Store {At(f.Site)}" : $"{f.Kind} {Line(c, f.Site)}";
        Assert.Equal(
            problems.Split(" | ").Order(StringComparer.Ordinal),
            program.Problems.All.ToArray().Select((x, i) => (x, i)).Where(static x => LoanCodes.Contains(x.x.Code) && x.x.Subject.Module == 0)
                .Select(x => $"{At(x.x.Subject)}: {string.Join(", ", program.Problems.Facts(x.i).ToArray().Select(Fact))}").Order(StringComparer.Ordinal));
    }

    // V16 (A3 6.3, shapes 1–6): N Copies of one reference, N loops with three live references and N writes through one reference keep the
    // work linear; a straight line of N borrowed locals, N borrow/write pairs of one root and N borrow/write pairs in loops grow it within
    // the bound's dense terms, quadratically at most: each write, StorageLive and StorageDead ends its Loans in every held slot, each borrow's
    // temporary included ((ended points) × held slots), and N references used at the end make each borrow scan the live holders (accesses ×
    // live nodes). N loops that each write a root, borrow it again into one reference and read it (review V1) leave k Loans in the
    // reference in loop k, an output quadratic in N: the worklist settles each loop before the next (R4-M65), so the passes stay constant
    // and the work and the Loan-set bytes (ν) are dense, not cubic. One operation with N operands, each carrying a Loan and each an
    // access of a borrowed root, gathers its check sets once (A3 E13 (5)), so it stays linear. N calls storing through a four-layer chain
    // write every layer (A3 E16), each accumulating every call's Loan, which the next call's walk scans: dense too (R4-M73). N addressed
    // holders read through their live pointers across N writes (each write scans the live holders, the addressed ones among them) and a
    // raw chain of depth N (each pointer addressing the one before, read through at the end) stay within the dense bound (R4-M116, B §7).
    // The gather's Limit read keys (PLAN G775) keep it there: N holders whose addresses a rested store put in E, each read at Limit through
    // E and decidedly by its own later borrow, and N vias whose own states carry Φ_U over one Shared set beside a decided one (cc), each
    // Shared set read in full by two vias per tier (MirBorrows.States' Scanned).
    [Theory]
    [InlineData("    var x = 1\n    let r = x@ref\n", "    var x{0} = {0}\n    let r{0} = x{0}@ref\n    inspect(r{0})\n", "", true)]
    [InlineData("    var x = 1\n    let r = x@ref\n", "    var x{0} = {0}\n    let r{0} = x{0}@ref\n", "    inspect(r{0})\n", true)]
    [InlineData("    var x = 1\n    let r = x@ref\n", "    let c{0} = r\n", "    inspect(c{0})\n", false)]
    [InlineData(
        "    var x = 1\n    let r = x@ref\n    var y = 2\n    let u = y@ref\n    var z = 3\n    var p = z@uniq\n",
        "    while flag\n        inspect(r)\n        inspect(u)\n        p@follow = {0}\n",
        "",
        false)]
    [InlineData("    var z = 3\n    var p = z@uniq\n", "    p@follow = {0}\n", "", false)]
    [InlineData("    var x = 0\n    var r = x@ref\n", "    x = {0}\n    r = x@ref\n    inspect(r)\n", "", true)]
    [InlineData(
        "    var t = 0\n    var x = 1\n    let r = x@ref\n",
        "    while flag\n        let a{0} = t@uniq\n        a{0}@follow = {0}\n        t = {0}\n        inspect(r)\n",
        "",
        true)]
    [InlineData("    var x = 0\n    var r = x@ref\n", "    while flag\n        x = {0}\n        r = x@ref\n        inspect(r)\n", "", true)]
    [InlineData("    var x = 1\n    let r = x@ref\n    let rr = r@ref\n", "", "", false, "r")]
    [InlineData("    var x = 1\n    var b = 2\n    var w = x@ref\n    var s1 = w@uniq\n    var s2 = s1@uniq\n    var s3 = s2@uniq\n", "    put4(s3@uniq, b@ref)\n", "", true)]
    [InlineData(
        "    var y = 1\n    var z = 0\n", "    var w{0}: ref/i32 = y@ref\n    let p{0} = w{0}@raw\n    z = {0}\n", "    unsafe => inspect(*p{0})\n", true)]
    [InlineData("    var y = 1\n    var w: ref/i32 = y@ref\n    let p0 = w@raw\n", "    let p{1} = p{0}@raw\n", "    _ = p{1} == null\n", true)]
    [InlineData(
        "    var kk: u8 = 1\n    let r = kk@uniq\n    var spare: raw/u8 = r@follow@raw\n    var w: raw/u8 = null\n    var h: (u64, raw/(raw/u8)) = (0, w@raw)\n" +
        "    let tp = h@raw@raw/u16\n    unsafe => *tp = 7\n    let hp = h.1\n",
        "    var o{0}: raw/u8 = spare\n    unsafe => *hp = o{0}@raw@raw/u8\n",
        "    inspect(o{0}@ref)\n",
        true)]
    [InlineData(
        "    var kk: u8 = 1\n    let r = kk@uniq\n    var spare: raw/u8 = r@follow@raw\n    var cc: raw/u8 = null\n    var p: raw/(raw/u8) = cc@raw\n",
        "    var w{0}: raw/u8 = null\n    var g{0}: (u64, raw/(raw/u8)) = (0, w{0}@raw)\n    let t{0} = g{0}@raw@raw/u16\n    unsafe => *t{0} = 7\n    let gp{0} = g{0}.1\n    var a{0}: raw/u8 = null\n    unsafe => a{0} = *gp{0}\n    if flag\n        p = a{0}@raw\n    unsafe => *p = spare\n",
        "    inspect(a{0}@ref)\n    inspect(cc@ref)\n",
        true)]
    public void TheWorkScalesWithTheProgram(string head, string each, string after, bool dense, string operand = "")
    {
        var (work, bytes) = this.Scaled(head, each, after, operand);
        Assert.True(Grows(work, dense ? 5 : 2), $"work {string.Join(", ", work)}");
        Assert.True(Grows(bytes, dense ? 5 : 2), $"bytes {string.Join(", ", bytes)}");
    }

    // V16 and A3 E13 (5) (G135): a location reads each (holder, node) entry once however many operands take it, its entries by holder, and
    // each set's content and an output's referents once, so N copies of a holder carrying K Loans in one operation, a call moving N
    // arguments with K holders live across it, N retention rows of one argument carrying K Loans and N rows into one output carrying K cost
    // N + K, not N × K. N × K is linear in each, so the rule is the mixed difference over N = 32, 128 and K = 32, 64, which cancels the
    // terms in N or K alone: within a quarter step per (N, K) pair. The work and ν are also linear in N at K = 32, over N = 32, 96 and 224:
    // steps of 64 and 128 holders' words, so a term counted per 64-holder word (A3 6.2's ⌈H/64⌉ at each gathering location,
    // MirBorrows.CheckSets' Based pass) grows by its slope in each step. Where the shape builds its K holders linearly (the copies), the
    // work is also linear in K at N = 32. N stores into E in a loop of a value carrying K Loans (Z18b's E stores, gathered at each entry
    // into E: one union per entry, in every pass that plans the location) stay linear in N.
    [Theory]
    [InlineData(
        "func shape()\n«K:    var x{0} = {0}\n»    let t = («K:x{0}@ref, »1)\n    var z = 1\n    let q = z@ref\n    _ = («N:t, »z)\n    inspect(q)\n",
        false)]
    [InlineData(
        "func takeN(«N:p{0}: uniq/i32, »n: i32) => ()\nfunc shape(«N:s{0}: uniq/i32, »m: i32)\n    var x = 1\n    let r = x@ref\n«K:    let c{0} = r\n»" +
        "    var z = 1\n    let q = z@ref\n    takeN(«N:s{0}@move, »z)\n    inspect(q)\n«K:    inspect(c{0})\n»",
        true)]
    [InlineData(
        "func keepN(«N:v{0}: ref/i32 during a, »n: i32) -> ref/i32 during a => v0\nfunc shape(flag: bool)\n«K:    var x{0} = {0}\n»" +
        "    var r = x0@ref\n«K:    if flag\n        r = x{0}@ref\n»    let y = keepN(«N:r, »0)\n    inspect(y)\n",
        false)]
    [InlineData(
        "func fillN(out: uniq/(ref/i32 during a), «N:v{0}: ref/i32 during a, »n: i32) => ()\n" +
        "func shape(flag: bool, v: ref/i32 during a, «K:o{0}: uniq/(ref/i32 during a), »m: i32)\n    var p = o0@follow@uniq\n" +
        "«K:    if flag\n        p = o{0}@follow@uniq\n»    fillN(p, «N:v, »0)\n",
        false)]
    [InlineData(
        "func shape(flag: bool, out: uniq/(ref/i32 during a), «K:x{0}: uniq/i32 during a, »m: i32)\n    var v = x0@follow@ref\n" +
        "«K:    if flag\n        v = x{0}@follow@ref\n»    while flag\n«N:        out@follow = v\n»",
        false)]

    // The Var twin (G768-E8): K let-bound y_k, three endings each; dev's End gives 6 per (N, K) pair, which `mixed` rejects.
    [InlineData(
        "func shape(flag: bool, out: uniq/(ref/i32 during a), «K:x{0}: uniq/i32 during a, »m: i32)\n«K:    let y{0} = x{0}@move\n»" +
        "    var v = y0@follow@ref\n«K:    if flag\n        v = y{0}@follow@ref\n»    while flag\n«N:        out@follow = v\n»",
        false)]
    public void ALocationReadsEachEntryOnce(string template, bool linearInK)
    {
        var at = new Dictionary<(int N, int K), (long Work, long Bytes)>();
        foreach (var (n, k) in new[] { (32, 32), (96, 32), (224, 32), (128, 32), (32, 64), (128, 64), (32, 128) })
        {
            at[(n, k)] = Measured(Prelude + Expand(template, n, k));
        }

        var mixed = at[(128, 64)].Work - at[(128, 32)].Work - at[(32, 64)].Work + at[(32, 32)].Work;
        long[] work = [at[(32, 32)].Work, at[(96, 32)].Work, at[(224, 32)].Work];
        long[] bytes = [at[(32, 32)].Bytes, at[(96, 32)].Bytes, at[(224, 32)].Bytes];
        long[] inK = [at[(32, 32)].Work, at[(32, 64)].Work, at[(32, 128)].Work];
        output.WriteLine($"N at K 32: work {string.Join(", ", work)}, bytes {string.Join(", ", bytes)}");
        output.WriteLine($"K at N 32: work {string.Join(", ", inK)}; mixed {mixed}");
        Assert.True(mixed <= 96 * 32 / 4, $"mixed {mixed}");
        Assert.True(Grows(work, 2) && Grows(bytes, 2), $"work {string.Join(", ", work)}, bytes {string.Join(", ", bytes)}");
        Assert.True(!linearInK || Grows(inK, 2), $"work in K {string.Join(", ", inK)}");
    }

    // V16 (A3 6.2, 6.3, shape 7, K1): a copy chain of K holders in a loop, copied against the chain's order, carries the Loan one holder
    // further per pass, so the passes grow with K and the work with K × K, the bound's (passes − 1) × locations term; the holders share two
    // Loans, so the Loan-set bytes (ν) stay constant.
    [Fact]
    public void AnInLoopCopyChainTakesAPassPerHolder()
    {
        const string Chain = "func shape(flag: bool)\n    var x = 1\n    var y = 2\n    var r0 = x@ref\n    let q = y@ref\n«K:    var r{1} = q\n»" +
            "    while flag\n«R:        r{1} = r{0}\n»«K:    inspect(r{1})\n»";
        var runs = new[] { 32, 64, 128 }.Select(k => Measured(Prelude + Expand(Chain, 0, k))).ToArray();
        long[] work = [.. runs.Select(static x => x.Work)];
        long[] bytes = [.. runs.Select(static x => x.Bytes)];
        output.WriteLine($"K 32, 64, 128: work {string.Join(", ", work)}, bytes {string.Join(", ", bytes)}");
        Assert.True(Grows(work, 5), $"work {string.Join(", ", work)}");
        Assert.True(Grows(bytes, 2), $"bytes {string.Join(", ", bytes)}");
    }

    // V16 (A3 6.2, 6.3, shape 8): K holders whose nodes overlap (each joins the one before with one more Loan) live across N writes of a
    // disjoint Field, each a candidate access that scans the distinct live nodes, K × K / 2 entries: the work is linear in N at K = 32, and
    // the cost of 32 more writes is quadratic in K, the bound's accesses × node sizes term (building the nested nodes is cubic there too,
    // each store a candidate scanning the nodes before it, and its ν quadratic, the live Loans per point).
    [Fact]
    public void AnAccessScansTheDistinctLiveNodes()
    {
        const string Overlap = "func shape(flag: bool)\n    var p0 = Pair.init()\n«K:    var p{1} = Pair.init()\n»    let h0 = p0.a@ref\n" +
            "«K:    let h{1} = if flag => h{0} else => p{1}.a@ref\n»«N:    p0.b = {0}\n»«K:    inspect(h{1})\n»";
        long[] inN = [.. new[] { 32, 64, 128 }.Select(n => Measured(Prelude + Expand(Overlap, n, 32)).Work)];
        long[] writes = [.. new[] { 32, 64, 128 }.Select(k =>
            Measured(Prelude + Expand(Overlap, 64, k)).Work - Measured(Prelude + Expand(Overlap, 32, k)).Work)];
        output.WriteLine($"N at K 32: work {string.Join(", ", inN)}; 32 writes at K 32, 64, 128: {string.Join(", ", writes)}");
        Assert.True(Grows(inN, 2), $"work in N {string.Join(", ", inN)}");
        Assert.True(Grows(writes, 5), $"writes in K {string.Join(", ", writes)}");
    }

    // A3 12 E8, V16 (review B3): destroying a Move Path ends the Loans of its subtree as one set, made once per path, so N borrow/write pairs
    // of one root make Loan-set bytes (ν) linearly, though their work is dense ((ended points) × held slots).
    [Fact]
    public void TheEndedSetsOfAMovePathAreMadeOnce()
    {
        var (_, bytes) = this.Scaled("    var x = 0\n    var r = x@ref\n", "    x = {0}\n    r = x@ref\n    inspect(r)\n", string.Empty);
        Assert.True(Grows(bytes, 2), $"bytes {string.Join(", ", bytes)}");
    }

    // V16, DIAGNOSTICS A6 `Store` (Z18b, design review 1's C6): N reads of `short` meet its unique Loan kept in E by one store, each
    // record's Store that store. The checks cost O(1) per record (81a7be6f5: work 3,439 / 6,387 / 12,343 at N = 32, 64, 128), and each
    // record's backward search crosses the reads before it, O(records × path), the class of NextUse's O(records × chain), only on a
    // rejected body (a PLAN open issue): the work stays within the dense bound.
    [Fact]
    public void AStoreWitnessCostsItsPath()
    {
        var (sizes, work) = (new[] { 32, 64, 128 }, new long[3]);
        for (var i = 0; i < sizes.Length; i++)
        {
            var text = new StringBuilder("func bad(p: uniq/(Option<uniq/i32 during q>)) -> i32\n    var short = 2\n    p@follow = .Some(short@uniq)\n");
            for (var k = 0; k < sizes[i]; k++)
            {
                text.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "    let a{0} = short\n", k);
            }

            var c = MirBuildTest.Compile(text.Append("    return 0\n").ToString());
            var program = c.BuildMir();
            var stratum = new Stratum(c.Types);
            stratum.Run(program);
            work[i] = stratum.Borrows.Work;
            Assert.Equal(
                [$"{sizes[i] + 1} p@follow = .Some(short@uniq)"],
                program.Problems.All.ToArray().Select((x, j) => (x, j)).Where(static x => LoanCodes.Contains(x.x.Code))
                    .GroupBy(x => string.Join(",", program.Problems.Facts(x.j).ToArray().Where(static f => f.Kind == ProblemFactKind.Store).Select(f => Line(c, f.Site))))
                    .Select(static g => $"{g.Count()} {g.Key}"));
        }

        output.WriteLine($"N {string.Join(", ", sizes)}: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 5), $"work {string.Join(", ", work)}");
    }

    // V16 (re-review): a view's work is its own: after a body of 512 Loans, a small body takes the steps it takes alone, since a view clears
    // only the checks' stamps it uses.
    [Fact]
    public void AViewsWorkIsItsOwn()
    {
        var text = new StringBuilder(Prelude).Append("func big()\n    var x = 0\n");
        for (var n = 0; n < 512; n++)
        {
            text.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, "    let r{0} = x@ref\n", n);
        }

        var c = MirBuildTest.Compile(text.Append("    inspect(r0)\nfunc small(a: i32)\n    var y = a\n    let q = y@ref\n    inspect(q)\n").ToString());
        var program = c.BuildMir();
        var (alone, after) = (new Stratum(c.Types), new Stratum(c.Types));
        alone.Run(program, Body(program, "small"));
        after.Run(program, Body(program, "big"));
        var work = after.Borrows.Work;
        after.Run(program, Body(program, "small"));
        Assert.Equal(alone.Borrows.Work, after.Borrows.Work - work);
    }

    // V16: A5 on a program version it checked before allocates nothing: its sets, tables, call rows (an intrinsic's too), a raw Ref's
    // and a `during self` layer's reads (selfRead's beside a Loan, ownStepOnly's alone), a Chain row's closure and the dataflow keep their
    // storage. The record count is the form's precondition, not the allocation assertion: 7 from raw C A3a, whose raw pointer value
    // carries no Loan and no address (SPEC 5, S1-h18; S2-h5), so addressed's `y = 2` went (V, FIRST A3a; p = w@raw kept w's holder used
    // until then). selfRead's `y = 2` stays until A3b: p, a Copy of b's `during self` layer, still carries b's state (V by S1-h26 and
    // S2-h13, ra2f's class; ST-2), and went at A3b: 6.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRunAllocatesNothing()
    {
        var c = MirBuildTest.Compile(Prelude + RawShapes + ChainShapes + "func chained()\n    var y = 1\n    var w: ref/i32 = y@ref\n" +
            "    var h: raw/u8 = w@raw@raw/u8\n    var h2: raw/(raw/u8) = h@raw\n    let r = getRRR(h2@raw)\n    usep(r)\n" +
            "func addressed()\n    var y = 1\n    var w: ref/i32 = y@ref\n    let p = w@raw\n    y = 2\n" +
            "    _ = p == null\nfunc selfRead()\n    var y = 1\n    var b = Buf<ref/i32>.init(4)\n    b.push(y@ref)\n    let p = b.data\n    y = 2\n" +
            "    _ = p == null\nfunc loopCarry(flag: bool)\n    var x = 1\n    var y = 2\n    var r = y@ref\n    while flag\n" +
            "        x = 3\n        inspect(r)\n        r = x@ref\nfunc stored()\n    var x = 1\n    var y = 2\n    var slot = y@ref\n" +
            "    put(slot@uniq, x@ref)\n    x = 3\n    inspect(slot)\nfunc reserved()\n    var tasks: Array<Task> = []\n    tasks.append(tasks.remove(0))\n" +
            "func written()\n    var x = 1\n    let v = x@ref\n    x += 1\n    inspect(v)\nfunc destroyed()\n    var x = 1\n    var y = 2\n" +
            "    var s = D.init(r: x@uniq)\n    let c = s.r@follow@uniq\n    s = D.init(r: y@uniq)\n    c@follow = 1\nfunc escaped()\n" +
            "    let fallback = Data.init()\n    let packet: Packet = .Data(Data.init())\n    var saved = fallback@ref\n    match packet\n" +
            "        .Data(let d) if save(saved@uniq, d) => ()\n        _ => ()\n    inspect(saved)\nfunc raw()\n    var x = 1\n" +
            "    let p: raw/(ref/i32) = Raw.allocate(1)\n    unsafe => Raw.initialize(p, x@ref)\n    x = 2\nfunc ownStepOnly()\n    var b = Buf<i32>.init(4)\n" +
            "    let p = b.data\n    let c = b@move\n    _ = p == null\n");
        var program = c.BuildMir();
        var stratum = new Stratum(c.Types);
        Assert.Equal(0, AllocationMeasurement.Measure(() => stratum.Run(program)));
        Assert.Equal(6, program.Problems.All.ToArray().Count(static x => LoanCodes.Contains(x.Code))); // selfRead's `y = 2` went with A3b (S2-h13, FIRST A3b); addressed's `y = 2` went with raw C A3a (S1-h18, S2-h5); chained's `var y = 1` went with S2-h3 (O-609; V, FIRST A2); raw's `x = 2` with B1a (S2-h2: Raw.initialize's raw storage retains nothing).
    }

    // V16, design §8 (DECISIONS R4-M154): A5's second pass over a program allocates nothing, the Origin stratum's and the Loan stratum's
    // runs alike: whichever role the Loan stratum's two swapped Loan arrays then hold (MirBorrows.Order keeps them one capacity; Milestone7
    // regrew 32 Loans before), and whatever atoms the first pass added to a body's table (MirOrigins sizes its Anchor table by the Refs'
    // own atoms; Milestone7 regrew it by 64 B before). The standard window (AllocationMeasurement) warms up before it measures, which
    // absorbs a second-pass regrow, so this pass is measured on its own.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void A5sSecondPassAllocatesNothing()
    {
        var (c, _) = SemanticSnapshotTest.Bind("milestone/Milestone7");
        var program = c.BuildMir();
        var stratum = new Stratum(c.Types);
        stratum.Run(program);
        Assert.Equal(0, AllocationMeasurement.MeasureOnce(() => stratum.Run(program)));
    }

    // V16 (DECISIONS R4-M140): the holding memo answers for one program version; a rebind's version clears it, and A5's views over the new
    // version fill it again within the capacity it keeps, so a warm rebind, its MIR build and A5 over a program, the library bodies it
    // reaches included (its compilation's build, PLAN G951 U2), allocate nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ARebindRefillsTheHoldingMemoWithoutAllocating()
    {
        var (c, _) = SemanticSnapshotTest.Bind("milestone/Milestone34");
        var stratum = new Stratum(c.Types);
        stratum.Run(c.BuildMir());
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            stratum.Run(c.BuildMir());
        }));
    }

    // G308 D3, SPEC 13.4: the left operand of a comparison of a DAG Tuple with string leaves is inspected through a shared Loan live while
    // the right operand is evaluated, so moving it there is rejected; comparing it with another value is accepted. A plain string
    // operand is inspected the same way: bad2 is rejected and good2 accepted.
    [Fact]
    public void ADagComparisonsInspectionLoanRejectsAMoveOfItsOperand()
    {
        const string Tuple = "(((\"a\", 1), (\"b\", 2)), ((\"c\", 3), (\"d\", 4)))";
        Assert.Equal(
            ["bad: t", "bad2: s"],
            Problems($"func take<T>(value: T) -> T => value@move\nfunc bad() -> bool\n    let t = {Tuple}\n    return t == take(t@move)\n" +
                $"func good() -> bool\n    let t = {Tuple}\n    let other = {Tuple}\n    return t == other\n" +
                "func bad2() -> bool\n    let s = \"a\"\n    return s == take(s@move)\n" +
                "func good2() -> bool\n    let s = \"a\"\n    let other = \"b\"\n    return s == other\n"));
    }

    // SPEC 15.6.2, 15.6.5 (PLAN G215, G403; DECISIONS R7-M115): a Field initializer's Loans are judged in its constructor's body and in a
    // constructorless layer's body alike: a write under a live shared Loan (l_; accepted before), and a Guard built from a block's local
    // into the layer's Origin, Refuted in each branch (d_); the valid twins read the value before the write and drop the Guard in the block.
    [Theory]
    [InlineData("        var x = 1\n        let r = x@ref\n        let k = r@follow\n        x = 2\n        yield k\n", "")]
    [InlineData("        var x = 1\n        let r = x@ref\n        x = 2\n        yield r@follow\n", "", ": x = 2")]
    [InlineData("        var x = 1\n        let r = x@ref\n        x = 2\n        yield r@follow\n", LayerInit, ": x = 2")]
    [InlineData("        let x = 1\n        do\n            let k = LayerGuard.init(x@ref)\n        yield 0\n", "")]
    public void AFieldInitializersLoanIsJudgedInItsBody(string block, string constructor, params string[] expected)
        => Assert.Equal(expected, Problems($"{LayerShapes}    public var n: i32 = if true\n{block}    else => 0\n{constructor}"));

    // d_ (above): the Guard's Field initializer, with a constructor and without one alike: per branch the call Refuted (15.6.5) and
    // the local's storage ending while the Guard holds its Loan (15.6.6), caused only by that branch's Refuted relation (15.6.5), still
    // reported since A3 does not read it (AGENTS Diagnostics).
    [Theory]
    [InlineData("")]
    [InlineData(LayerInit)]
    public void AFieldInitializersGuardIntoTheLayersOriginIsRefutedInEachBranch(string constructor)
    {
        var c = MirBuildTest.Compile(Prelude + LayerShapes + "    public let g: LayerGuard during a = if true\n        let x = 1\n" +
            "        yield LayerGuard.init(x@ref)\n    else\n        let y = 1\n        yield LayerGuard.init(y@ref)\n" + constructor);
        Assert.Equal(
            [": LayerGuard.init(y@ref) UnsatisfiedOriginRelation_Kd", ": LayerGuard.init(x@ref) UnsatisfiedOriginRelation_Kd", ": let x = 1",
                ": let y = 1"],
            Problems(c, Analyze(c), [.. LoanCodes, DiagnosticCode.UnsatisfiedOriginRelation_Kd]));
    }

    // SPEC 15.6.4 (raw C plan B1d, review B1): a generic callee's kept Type keeps a Chain past two safe borrow layers, so a copy read
    // through them keeps the Loan the inner layer carries, whether the kept Type is the referent or a Case payload of it. Raw C's B1a
    // removes only the Chain from raw layers stating no Origin; these rows must not move. Each records at its line and column.
    [Theory]
    [InlineData("pick", "12:5")] // I at 12:5 (15.6.4): r is a@follow, a borrow of z, and z = [2] writes z while r is used below.
    [InlineData("pickOpt", "12:5")] // I at 12:5 (15.6.4): r's payload is a@follow's payload, a borrow of z, used below z = [2].
    public void AChainPastTwoSafeLayersKeepsItsLoan(string form, string expected)
        => Assert.Equal($"{form}: [{expected}]", $"{form}: [{Cells(SafeChainForms[form])}]");

    // G136 N1: construction records must not hide an internal failure; an unsupported form is still an expected test outcome.
    [Fact]
    public void SoundRejectsInternalConstructionRecords()
    {
        var program = new MirProgram();
        Assert.Same(program, Sound(program));
        program.Report(default, DiagnosticCode.Unsupported_Kd);
        Assert.Same(program, Sound(program));
        program.Report(default, DiagnosticCode.InternalInvariant_Kd);
        Assert.ThrowsAny<XunitException>(() => Sound(program));
    }

    // Whether a measure over three sizes, each double the one before, grows over the second doubling at most a factor times as much as
    // over the first, with a constant's slack.
    internal static bool Grows(long[] measure, double factor) => measure[2] - measure[1] <= (factor * (measure[1] - measure[0])) + 64;

    // A5's work and Loan-set bytes on a program with no Loan problem.
    internal static (long Work, long Bytes) Measured(string source)
    {
        var c = MirBuildTest.Compile(source);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(c.Binding.Issues);
        var stratum = new Stratum(c.Types);
        stratum.Run(program);
        Assert.DoesNotContain(Sound(program).Problems.All.ToArray(), static x => LoanCodes.Contains(x.Code));
        return (stratum.Borrows.Work, stratum.Borrows.Bytes);
    }

    // The Loan problems of a program's own bodies.
    private static string[] Problems(string source)
    {
        var c = MirBuildTest.Compile(Prelude + source);
        return Problems(c, Analyze(c), LoanCodes);
    }

    // The Loan problems of a program Binding rejects, whose failed nodes the MIR builds as Opaque values (SPEC 23.1.2).
    private static string[] RejectedProblems(string source)
    {
        var c = MirBuildTest.Compile(Prelude + source);
        Assert.NotEmpty(c.Binding.Issues);
        var program = c.BuildMir();
        new Stratum(c.Types).Run(program);
        return Problems(c, Sound(program), LoanCodes);
    }

    // A program's problems of some codes in its own bodies: function and the subject's first line, with the code unless it is a comparison's.
    private static string[] Problems(Compilation c, MirProgram program, DiagnosticCode[] codes)
    {
        return [.. program.Problems.All.ToArray().Where(x => !x.IsRecord && codes.Contains(x.Code) && x.Subject.Module == 0)
            .Select(x => $"{Function(c.SyntaxOf(x.Subject))}: {Line(c, x.Subject)}{Suffix(x.Code)}")];
    }

    private static string Suffix(DiagnosticCode code) => code == DiagnosticCode.ComparisonLoanConflict_Kd ? string.Empty : " " + code;

    // A program's records as its complete check publishes them (SPEC 23.1), each as its line and column, with the code unless it is a
    // comparison's.
    private static string Cells(string source)
        => string.Join("; ", DiagnosticCorpus.LocatedRecords(source).Select(static x => x.Split(' ', 3))
            .Select(static x => x[0] == nameof(DiagnosticCode.ComparisonLoanConflict_Kd) ? x[1] : $"{x[1]} {x[0]}"));

    // The function a node lies in: the nearest enclosing declaration's name.
    private static string? Function(Koto node) => node is FunctionKoto function ? function.Name : node.Parent is { } parent ? Function(parent) : null;

    // A5 over a program Binding accepts.
    private static MirProgram Analyze(Compilation c)
    {
        var program = c.BuildMir();
        Assert.Empty(c.Binding.Issues);
        new Stratum(c.Types).Run(program);
        return Sound(program);
    }

    // A program after A5's runs: no validator finding and no internal failure in construction or analysis (InternalInvariant_Kd, which the
    // codes the tests read leave out).
    private static MirProgram Sound(MirProgram program)
    {
        Assert.Empty(program.Findings);
        Assert.DoesNotContain(program.Records(MirRecordClass.Construction), static x => x.Code == DiagnosticCode.InternalInvariant_Kd);
        Assert.DoesNotContain(program.Problems.All.ToArray(), static x => x.Code == DiagnosticCode.InternalInvariant_Kd);
        return program;
    }

    private static MirBody Body(MirProgram program, string name) => program.Bodies.ToArray().Single(x => x.Key.Decl?.Name == name);

    private static string Line(Compilation c, SourceRef site) => c.SyntaxOf(site).ToString().Split('\n')[0].Trim();

    // A program's Loan problems in its own module, each "subject: fact kind and site, ...", the witnesses A6 selects (A3 6.4).
    private static string[] Witnessed(string source)
    {
        var c = MirBuildTest.Compile(source);
        var program = Analyze(c);
        return program.Problems.All.ToArray().Select((x, i) => (x, i)).Where(static x => LoanCodes.Contains(x.x.Code) && x.x.Subject.Module == 0).Select(x =>
            $"{Line(c, x.x.Subject)}: {string.Join(", ", program.Problems.Facts(x.i).ToArray().Select(f => $"{f.Kind} {Line(c, f.Site)}"))}").ToArray();
    }

    // A shape's source at N and K: each «N:text» or «K:text» run repeated N or K times, «R:text» K times in reverse order, {0} the index
    // and {1} the index plus one.
    private static string Expand(string template, int n, int k)
    {
        MatchEvaluator runs = x =>
        {
            var indices = Enumerable.Range(0, x.Groups[1].Value == "N" ? n : k);
            return string.Concat((x.Groups[1].Value == "R" ? indices.Reverse() : indices)
                .Select(i => string.Format(System.Globalization.CultureInfo.InvariantCulture, x.Groups[2].Value, i, i + 1)));
        };
        return Regex.Replace(template, "«([NKR]):(.*?)»", runs, RegexOptions.Singleline);
    }

    // A5's work and Loan-set bytes on a shape's body at N = 32, 64 and 128: its head, then N each lines, a Tuple of N operands where one is
    // given, and N after lines ({0} the index, {1} the index plus one), with no Loan problem.
    private (long[] Work, long[] Bytes) Scaled(string head, string each, string after, string operand = "")
    {
        var (sizes, work, bytes) = (new[] { 32, 64, 128 }, new long[3], new long[3]);
        for (var i = 0; i < sizes.Length; i++)
        {
            var text = new StringBuilder(Prelude).Append("func shape(flag: bool)\n").Append(head);
            for (var pass = 0; pass < 2; pass++)
            {
                for (var n = 0; n < sizes[i]; n++)
                {
                    text.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, pass == 0 ? each : after, n, n + 1);
                }

                if (pass == 0 && operand.Length > 0)
                {
                    text.Append("    _ = (").AppendJoin(", ", Enumerable.Repeat(operand, sizes[i])).Append(")\n");
                }
            }

            (work[i], bytes[i]) = Measured(text.ToString());
        }

        output.WriteLine($"N {string.Join(", ", sizes)}: work {string.Join(", ", work)}, bytes {string.Join(", ", bytes)}");
        return (work, bytes);
    }

    // A5 over every view of every body of a built program, as the driver's step 4 runs it over the views A1 and A2 completed (R4-M57),
    // after its own A4's summaries and keys of the program version (the driver's steps 2 and 3, once per version; R4-M92). BuildMir has
    // already run the driver, so a run here adds only the problems of views the driver left out and merges the others into the driver's
    // (MirReport keeps the first problem and its facts); Work and Bytes count this instance's A5 runs only.
    private sealed class Stratum
    {
        private readonly MirDataflow flow;
        private readonly MirMoveData moves;
        private readonly MirReport obligations = new(); // A4's obligation problems, which A5 does not read.
        private readonly MirCases cases;
        private readonly MirEffects effects;
        private readonly MirOrigins origins; // The Origin stratum, which judges each body first, as the driver's step 4 does (rule W).
        private ulong version; // The program version A4 last solved.

        internal Stratum(TyCtxt types)
        {
            this.moves = new(types);
            this.cases = new(types);
            this.flow = new(new MirReach(), this.cases);
            this.effects = new(types, this.cases, this.flow);
            this.origins = new(types, this.cases);
            this.Borrows = new(types, this.flow, this.moves, this.cases, this.effects);
        }

        internal MirBorrows Borrows { get; }

        internal MirOrigins Origins => this.origins;

        internal int Walked => this.effects.Walked; // A4's excluded queries' nodes since its last run (V16).

        internal bool ViewDependent => this.moves.ViewDependent; // False: MirBorrows' one run covers every view (no Drop a case decides).

        internal void Run(MirProgram program)
        {
            foreach (var body in program.Bodies)
            {
                this.Run(program, body);
            }
        }

        internal void Run(MirProgram program, MirBody body) => this.Run(program, body, static () => { });

        // The views in order, each read after its run.
        internal void Run(MirProgram program, MirBody body, Action read)
        {
            this.Begin(program, body);
            for (var view = 0L; view < MirCases.Count(body); view++)
            {
                this.cases.Select(body, view);
                this.Borrows.Run(program, body, view, this.origins);
                read();
            }
        }

        internal BoundType? TypeOf(MirBody body, int local) => this.cases.KnownType(body.Locals[local].Type); // In the view read.

        // A4's summaries of the program version, then the body's dataflow, Moves and Origin stratum, before its views.
        private void Begin(MirProgram program, MirBody body)
        {
            this.Summaries(program);
            this.flow.Begin(body);
            this.moves.Build(body, this.flow);
            this.origins.Judge(body, MirCases.Count(body));
            this.origins.Record(program.Problems);
        }

        // A4 over a program version it has not solved: each body's views' local facts, then the summaries and keys.
        private void Summaries(MirProgram program)
        {
            if (program.Version == this.version)
            {
                return;
            }

            this.version = program.Version;
            this.effects.BeginLibrary();
            this.Local(program, program.LibraryBodies);
            this.effects.BeginProgram();
            this.Local(program, program.VersionBodies);
            this.obligations.Clear();
            Assert.True(this.effects.Run(program, this.obligations, 0)); // No obligation: A5 reads none, and a library one's body may be unbuilt.
        }

        // A segment's bodies' views' local facts.
        private void Local(MirProgram program, ReadOnlySpan<MirBody> bodies)
        {
            foreach (var body in bodies)
            {
                this.flow.Begin(body);
                for (var view = 0L; view < MirCases.Count(body); view++)
                {
                    this.cases.Select(body, view);
                    this.effects.Local(program, body, view);
                }
            }
        }
    }
}
