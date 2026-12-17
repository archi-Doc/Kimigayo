// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.5 (the owner's O-844 (A), O-846 (b)(R)): a contract whose exclusive layer only a shared input may lend, at any depth of its
// result or of a storage it may write, needs the layer's referent proven Owned; a layer an input may also lend through no shared layer
// is unaffected. One record per layer at the declaration: its code, the output's declared Type as written and the lending input (Related,
// "input").
public partial class OwnedDefaultTest
{
    // A grant of a slot of an owning raw layer (SPEC 5.7; the foreign import of SPEC 15.5's example, here with a body), and a Type that
    // owns one beside a borrow.
    private const string Cellar = "group Native\n    public unsafe func make() -> raw/u8 => null\n    public unsafe func next(cellar: raw/u8) -> raw/u8 => cellar\n" +
        "struct Cells {a}\n    internal let cellar: raw/u8 during self\n    internal let first: ref/i32 during a\n" +
        "    public init(first: ref/i32 during a)\n        unsafe => self.cellar = Native.make()\n        self.first = first\n";

    // A Type nested 33 Tuple levels, past Binding's bound (RetentionTest.TheBoundCountsEntries): its contract is the Limit.
    private const string Nest33 = "(i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, ref/i32 during a)))))))))))))))))))))))))))))))))";

    // The slot of a cellar as `Cells.slot` lends it (SPEC 15.5's example), and a function that writes through it.
    private const string Reg = "    public func slot(self: ref/Self) -> uniq/(ref/i32 during self.a) during self\n        unsafe\n" +
        "            let p: raw/(ref/i32 during self.a) = Native.next(self.cellar)@raw/(ref/i32)\n            Raw.initialize(p, self.first)\n            return (*p)@uniq\n";

    // Types past Binding's height limit H (IMPL A.4, 21.3.2): D12<T>.Item doubles its Type at each level, so Box<(D12<i32>.Item, i32)>'s
    // Field v passes H (G2348 r4's twins).
    private static readonly string PastH = "contract HasItem\n    associate Item\nstruct D0<T>\n    Self is HasItem\n    associate HasItem.Item is (T, i32)\n" +
        string.Concat(Enumerable.Range(1, 12).Select(static i => $"struct D{i}<T>\n    Self is HasItem\n    associate HasItem.Item is D{i - 1}<D{i - 1}<T>.Item>.Item\n")) +
        "struct Box<T>\n    var v: D12<T>.Item\nstruct Outer<T>\n    var b: Box<T>\nstruct Two<T> {a}\n    var c: Cells during a\n    var o: Outer<T>\n";

    [Theory]
    [InlineData("result", Reg, "UnprovenConstraint_Kd uniq/(ref/i32 during self.a) during self <- ref/Self")] // design row 1
    [InlineData("owned", "    public func slot(self: ref/Self) -> uniq/i64 during self\n        unsafe\n            let p: raw/i64 = Native.next(self.cellar)@raw/i64\n            return (*p)@uniq\n", "")] // its twin: an Owned referent
    [InlineData("option", "    func slot(self: ref/Self) -> Option<uniq/(ref/i32 during self.a) during self> => .None\n", "UnprovenConstraint_Kd Option<uniq/(ref/i32 during self.a) during self> <- ref/Self")] // row 3: a Case payload
    [InlineData("tuple", "    func slot(self: ref/Self) -> (i32, uniq/(ref/i32 during self.a) during self) => $abort(\"x\")\n", "UnprovenConstraint_Kd (i32, uniq/(ref/i32 during self.a) during self) <- ref/Self")] // a Tuple element
    [InlineData("array", "    func slot(self: ref/Self) -> [1 of uniq/(ref/i32 during self.a) during self] => $abort(\"x\")\n", "UnprovenConstraint_Kd [1 of uniq/(ref/i32 during self.a) during self] <- ref/Self")] // a fixed-array element
    [InlineData("written", "    func put(self: ref/Self, o: uniq/Option<uniq/(ref/i32 during self.a) during self>) => ()\n", "UnprovenConstraint_Kd uniq/Option<uniq/(ref/i32 during self.a) during self> <- ref/Self")] // a written output
    [InlineData("mixed", "    func slotOf(self: ref/Self, w: uniq/(ref/i32 during self.a) during u) -> Option<uniq/(ref/i32 during self.a) during (self and u)> => .Some(w)\n", "")] // row 5: w lends through no shared layer
    [InlineData("exclusive", "    func slotUniq(self: uniq/Self) -> uniq/(ref/i32 during self.a) during self => $abort(\"x\")\n", "")] // lent through the exclusive self
    public void AContractsExclusiveLayerLentOnlyThroughSharedAccessNeedsAnOwnedReferent(string form, string member, string record)
        => Assert.Equal((form, record), (form, SharedLendingRecords(Cellar.Replace("        self.first = first\n", "        self.first = first\n" + member, StringComparison.Ordinal))));

    [Theory]
    [InlineData("generic", "func lend<T>(t: ref/T) -> uniq/T during t\n    unsafe => return (*(t@follow@raw))@uniq\n", "UnprovenConstraint_Kd uniq/T during t <- ref/T")] // row 2: T may hold an owning raw layer
    [InlineData("generic-owned", "func lend<T>(t: ref/T) -> uniq/T during t\n    T is Owned\n    unsafe => return (*(t@follow@raw))@uniq\n", "")] // its twin
    [InlineData("hidden", "func head<T>(xs: uniq/Array<T>) -> uniq/T during xs => xs[0]@uniq\n", "")] // C6: a shared layer T may hide counts as none
    [InlineData("plain", "struct Plain {a}\n    let first: ref/i32 during a\n    func slot(self: ref/Self) -> uniq/(ref/i32 during self.a) during self => $abort(\"x\")\n", "")] // O-843: no raw storage, no lending path
    [InlineData("pick", "func pick<K, T>(key: ref/K, slot: uniq/T) -> uniq/T => slot\n", "")] // row 5: an exclusive route
    [InlineData("rc", "func slot(k: ref/(rc/(Cells during a))) -> uniq/(ref/i32 during a) during k => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during k <- ref/(rc/(Cells during a))")] // row 4: a counted handle
    [InlineData("requirement", "contract Lender\n    func slot(self: ref/Self) -> uniq/(ref/i32 during self) during self\n", "UnprovenConstraint_Kd uniq/(ref/i32 during self) during self <- ref/Self")] // row 6: no body
    [InlineData("property", "contract SlotsP\n    associate Item\n    property slot: uniq/Self.Item has get\n", "UnprovenConstraint_Kd uniq/Self.Item <- property slot: uniq/Self.Item has get")] // design-r2 2.2: a bodyless accessor requirement's `get` has ref/Self
    [InlineData("property-owned", "contract SlotsP\n    property slot: uniq/i64 has get\n", "")]
    [InlineData("closure", "func g()\n    let z: i32 = 1\n    var o = Cells.init(z@ref)\n    let k = o@ref\n    let f = func [k] () -> uniq/(ref/i32 during k) during k => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during k) during k <- func [k] () -> uniq/(ref/i32 during k) during k => $abort(\"x\")")] // 2.2: its receiver, input 0
    [InlineData("closure-owned", "func g()\n    let z: i32 = 1\n    var o = Cells.init(z@ref)\n    let k = o@ref\n    let f = func [k] () -> uniq/i64 during k => $abort(\"x\")\n", "")]
    [InlineData("shared-field", "struct PS {a}\n    let peer: ref/(Cells during a) during a\n    func s(self: uniq/Self) -> uniq/(ref/i32 during self.a) during self => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during self.a) during self <- uniq/Self")] // 2.3: behind a shared Field of an exclusive input
    [InlineData("shared-field-mixed", "struct PS {a}\n    var mine: ref/i32 during a\n    let peer: ref/(Cells during a) during a\n    func s(self: uniq/Self) -> uniq/(ref/i32 during self.a) during self => $abort(\"x\")\n", "")] // its twin: an own Field lends exclusively
    [InlineData("byval-rc", "func lend(k: rc/(Cells during a)) -> uniq/(ref/i32 during a) during a => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during a <- rc/(Cells during a)")] // M's F1: a handle is a shared layer, by value too
    [InlineData("nest-rc", "func lend(k: uniq/(rc/(Cells during a)) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- uniq/(rc/(Cells during a)) during u")] // inside an exclusive borrow
    [InlineData("nest-arc", "func lend(k: uniq/(arc/(Cells during a)) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- uniq/(arc/(Cells during a)) during u")]
    [InlineData("shared-field-rc", "struct PR {a}\n    let peer: rc/(Cells during a)\n    func s(self: uniq/Self) -> uniq/(ref/i32 during self.a) during self => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during self.a) during self <- uniq/Self")] // behind an rc Field
    [InlineData("refref", "func lend(k: ref/(ref/(Cells during a) during v) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- ref/(ref/(Cells during a) during v) during u")] // two shown shared layers (rs-refref-i)
    [InlineData("read-route-short", "func lend(k: ref/(Cells during a) during u) -> uniq/(ref/i32 during a) during a => $abort(\"x\")\n", "")] // k's path lasts only u (15.5 ¶6, O-853 (I); rs-byval-own-i, V by M's blind labels)
    [InlineData("by-value-own", "func lend(k: ref/(Cells during a) during u, v: Cells during a) -> uniq/(ref/i32 during a) during (u and a) => $abort(\"x\")\n", "")] // its V twin: v lends its own cellar with authority (rs-and-own-v)
    [InlineData("ctor-slot", "struct US {a}\n    internal let cellar: raw/u8 during self\n    internal let slot: uniq/(ref/i32 during a) during a\n    public init(slot: uniq/(ref/i32 during a) during a)\n        unsafe => self.cellar = Native.make()\n        self.slot = slot\nstruct PU {a}\n    let peer: ref/(US during a) during a\n    public init(peer: ref/(US during a) during a) => self.peer = peer\n", "")] // M's R1: a layer past the result's own shared layer is no position (m-ctor-slot-v)
    [InlineData("spurious-mix", "func lend(k: ref/(Cells during a) during u, w: uniq/(uniq/i64 during b) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- ref/(Cells during a) during u")] // G2374: w's exclusive layer cannot hold the position's borrow
    [InlineData("inner-direct", "func lend(k: ref/(Cells during a) during u, w: uniq/(uniq/(ref/i32 during a) during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // rs2-dir-i, V by M's blind labels: k's path lasts only u
    [InlineData("premise", "func lend(k: ref/(Cells during a) during u, w: uniq/(uniq/(ref/i32 during a) during b) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // rs2-prem-v
    [InlineData("split", "func lend(k: ref/(Cells during a) during u, w: uniq/(uniq/(ref/i32 during a) during a) during v, x: uniq/(uniq/i64 during u) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- ref/(Cells during a) during u")] // 15.5 ¶7: w gives the Type, x the lifetime; neither one path (split-i)
    [InlineData("split-own", "func lend(k: ref/(Cells during a) during u, w: uniq/(uniq/(ref/i32 during a) during a) during u, x: uniq/(uniq/i64 during u) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // split-v: w alone gives access, Type and lifetime
    [InlineData("rc-by-value", "struct Bv {b}\n    public let e: uniq/(ref/i32 during b) during b\n    public init(e: uniq/(ref/i32 during b) during b) => self.e = e@move\nfunc lend(k: ref/(Cells during a) during u, w: (rc/(Bv during a), i32)) -> uniq/(ref/i32 during a) during (u and a) => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during (u and a) <- ref/(Cells during a) during u")] // b-tupbv-i: a handle grants no write authority, by value too
    [InlineData("rc-by-value-nested", "struct Bv {b}\n    public let e: uniq/(ref/i32 during b) during b\n    public init(e: uniq/(ref/i32 during b) during b) => self.e = e@move\nfunc lend(k: ref/(Cells during a) during u, w: rc/(Bv during a)) -> uniq/(ref/i32 during a) during (u and a) => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during (u and a) <- ref/(Cells during a) during u")] // rcbv2-i
    [InlineData("open-own", "open struct Base {a}\n    public let first: ref/i32 during a\nfunc lend(k: objref/(Base during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- objref/(Base during a) during u")] // lay-open-i: the open object met past k's view is Shared
    [InlineData("nest-shared", "func lend(k: ref/(Cells during a) during u, w: uniq/(ref/(uniq/(ref/i32 during a) during c) during b) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- ref/(Cells during a) during u")] // nestsh-i: w's exclusive layer lies past its shared one
    [InlineData("ctor-generic", "struct HG<T> {a}\n    public var peer: ref/T during a\n    public var u: Option<uniq/T during a>\n    public var slot: raw/T\n    public init(peer: ref/T during a)\n        self.peer = peer\n        self.u = .None\n        self.slot = null\n", "UnprovenConstraint_Kd init(peer: ref/T during a)\n        self.peer = peer\n        self.u = .None\n        self.slot = null <- ref/T during a")] // HG<T>.init, lend<T>'s family (O-853 (I)); MirBorrowsTest's HG states no u
    [InlineData("sibling-same-type", "func lendInto(k: ref/(Cells during a) during u, out: uniq/((Option<uniq/(ref/i32 during a) during u>, Option<uniq/(ref/i32 during a) during u>)) during u) => ()\n", "")] // sib2-v (C-c: Places 2); fails on 41d6744f0, cells-r1 UC 32:66
    [InlineData("sibling-array", "func lendInto(k: ref/(Cells during a) during u, out: uniq/([2 of Option<uniq/(ref/i32 during a) during u>]) during u) => ()\n", "")] // sib-arr-v (a Repeated step counts 2); fails on 41d6744f0, cells-r1 UC 32:71
    [InlineData("sibling", "func lendInto(k: ref/(Cells during a) during u, out: uniq/((Option<uniq/(ref/i32 during a) during u>, Cells during a)) during u) => ()\n", "")] // rs2-sib-v: out's sibling Cells lends with authority
    [InlineData("field-own-origin", "struct Bv {b}\n    public let e: uniq/(ref/i32 during b) during b\n    public init(e: uniq/(ref/i32 during b) during b) => self.e = e@move\nfunc lend(k: ref/(Cells during a) during u, w: uniq/(Bv during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // fld-v (c1 refused it)
    [InlineData("deep-own-origin", "struct Bv {b}\n    public let e: uniq/(ref/i32 during b) during b\n    public init(e: uniq/(ref/i32 during b) during b) => self.e = e@move\nfunc lend(k: ref/(Cells during a) during u, w: uniq/(uniq/(Bv during a) during b) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // deep-v (c1 refused it)
    [InlineData("raw-own", "struct Bag<T>\n    internal var p: raw/T during self\n    public init() => self.p = null\nfunc lend(k: ref/(Cells during a) during u) -> Bag<uniq/(ref/i32 during a) during u> => $abort(\"x\")\n", "UnprovenConstraint_Kd Bag<uniq/(ref/i32 during a) during u> <- ref/(Cells during a) during u")] // raw-own-i: an owning raw pointee is stored content (15.6.4)
    [InlineData("loan-out", "struct Lu<T> {s}\n    let l: Loan<uniq/T during s>\n    public init(r: uniq/T during s) => self.l = Loan.init(r)\nfunc keep(k: ref/(Cells during a) during u) -> Lu<ref/i32 during a> during u => $abort(\"x\")\n", "")] // loan-out-v: no position past a Type argument (15.3.5); fails on 41d6744f0, cells-r1 UC 35:46
    [InlineData("loan-in", "struct Ar\n    let h: raw/i32 during self\n    public init() => self.h = null\nstruct Lo<T> {s}\n    let l: Loan<ref/T during s>\n    public init(r: ref/T during s) => self.l = Loan.init(r)\nfunc via(m: uniq/i32 during p, k: Lo<Ar> during p) -> uniq/(ref/i32 during p) during p => $abort(\"x\")\n", "")] // rs2-loan-ar-v: nothing past a Type argument lends (C-b)
    [InlineData("self-peer", "struct PSv {a}\n    public let peer: ref/(Cells during a) during a\n    public let spur: uniq/(ref/i32 during a) during a\n    public init(peer: ref/(Cells during a) during a, spur: uniq/(ref/i32 during a) during a)\n        self.peer = peer\n        self.spur = spur@move\n    public func s(self: uniq/Self) -> uniq/(ref/i32 during self.a) during self => $abort(\"x\")\n", "")] // self2-v (c1 refused it): self's spur lends outside the position's pointee
    [InlineData("punned-abstract-own", "func lend<T>(t: ref/T during u, w: uniq/T during u) -> uniq/T during u => $abort(\"x\")\n", "")] // pun-abs-v
    [InlineData("case-uniq", "func lend<s/T>(h: ref/(s/T during a) during u, k: ref/(Cells during x) during u, w: uniq/(uniq/(ref/i32 during x) during a) during a) -> uniq/(ref/i32 during x) during u\n    s is uniq\n    return $abort(\"x\")\n", "")] // case-v
    [InlineData("case-access-own", "func lend<s/T>(k: ref/(Cells during a) during u, w: uniq/(s/T during v) during u) -> uniq/T during u\n    s is owner or uniq\n    return $abort(\"x\")\n", "")] // acc-case2-v, V under both readings of O-861
    [InlineData("case-access-pointee", "func lend<s/T>(k: ref/(Cells during a) during u, w: uniq/(s/T during u) during u) -> uniq/T during u\n    s is owner or uniq\n    return $abort(\"x\")\n", "")] // acc-case-v, V by O-861 (B): w's own pointee lends through no shared layer in each case
    [InlineData("own-origin", "func lend(k: ref/(Cells during a) during u, w: uniq/(uniq/(ref/i32 during a) during u) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // rs2-own-i's program, V by O-861 (B): w's inner layer during u is w's own pointee, a permitted lending path
    [InlineData("sibling-shared", "func lendInto(k: ref/(Cells during a) during u, out: uniq/((Option<uniq/(ref/i32 during a) during u>, ref/(Option<uniq/(ref/i32 during a) during u>) during u)) during u) => ()\n", "")] // sib2-i's program, V by O-861 (B)
    [InlineData("sibling-rc", "struct Bx<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\nfunc lendInto(k: ref/(Cells during a) during u, out: uniq/((Option<uniq/(ref/i32 during a) during u>, rc/Bx<Option<uniq/(ref/i32 during a) during u>>)) during u) => ()\n", "")] // sib-rc-i's program, V by O-861 (B)
    [InlineData("field-own", "struct Bx<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\nfunc lend(k: ref/(Cells during a) during u, w: uniq/(Bx<uniq/(ref/i32 during a) during u>) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // fld-own-i's program, V by O-861 (B)
    [InlineData("tuple-own", "func lend(k: ref/(Cells during a) during u, w: uniq/((uniq/(ref/i32 during a) during u, i32)) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // tup-own-i's program, V by O-861 (B)
    [InlineData("case-root-own", "func lend<s/T>(k: ref/(Cells during a) during u, w: s/T during u) -> uniq/T during u\n    s is owner or uniq\n    return $abort(\"x\")\n", "")] // acc-root-v (M's B1)
    [InlineData("punned-abstract", "func lend<T>(t: ref/T during u, w: uniq/i64 during u) -> uniq/T during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/T during u <- ref/T during u")] // pun-abs-i: the must side reads the shown fit alone, never Punnable's May (C1)
    [InlineData("punned-raw", "func lend(k: ref/(Cells during a) during u, w: uniq/(uniq/i16 during b) during u) -> uniq/(raw/(ref/i32 during a)) during u => $abort(\"x\")\n", "Unsupported_Kd uniq/(raw/(ref/i32 during a)) during u <- ")] // pun-raw-i: a punned Place, G562's sized fit (5.2)
    [InlineData("punned-raw-own", "func lend(k: ref/(Cells during a) during u, w: uniq/(uniq/i64 during b) during u) -> uniq/(raw/(ref/i32 during a)) during u => $abort(\"x\")\n", "Unsupported_Kd uniq/(raw/(ref/i32 during a)) during u <- ")] // pun-raw-v, valid: located Unsupported until G562 (K's consent 00:42)
    [InlineData("limit", "func lend(c: ref/(Cells during a), d: " + Nest33 + ") -> uniq/(ref/i32 during a) during c => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during a) during c <- ref/(Cells during a)")] // I by SPEC 15.5 (M 12-17 11:02): c lends past Cells' raw layer, d by value lends nothing through; the fact reads no contract Limit
    [InlineData("refuted", "func slot(c: ref/(Cells during a)) -> uniq/(WriteWindow during a) during c => $abort(\"x\")\n", "UnsatisfiedConstraint_Kd uniq/(WriteWindow during a) during c <- ref/(Cells during a)")] // 2.1: a referent refuted Owned
    [InlineData("raw-field", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: ref/(PinN during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(PinN during u) during u")] // G2404 (O-874 (I)+(R)): xp-i, a non-owning raw Field followed past k's shared layer to Cells' cellar
    [InlineData("raw-exclusive-after", "struct PinE {a}\n    internal var cel: raw/(uniq/(Cells during a) during a)\nfunc p(k: ref/(PinE during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(PinE during u) during u")] // s-e-i: crossing a raw layer keeps k's shared restriction
    [InlineData("raw-payload", "enum PinV {a}\n    Pin(raw/(Cells during a))\nfunc p(k: ref/(PinV during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(PinV during u) during u")] // s-en-i: a Case payload (O-876 (A): a raw layer)
    [InlineData("raw-referent", "func p(k: ref/(raw/(Cells during u)) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(raw/(Cells during u)) during u")] // s-ri-i: a raw referent
    [InlineData("raw-input-before-shared", "struct PinR {a}\n    internal let r: ref/(Cells during a) during a\nfunc p(c: raw/(PinR during u)) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- raw/(PinR during u)")] // s-rs-i: a raw input's pointee shares Cells
    [InlineData("raw-of-raw", "struct PinRR {a}\n    internal var cel: raw/(raw/(Cells during a))\nfunc p(k: ref/(PinRR during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(PinRR during u) during u")] // s-rr-i: O-876's PinR
    [InlineData("raw-tuple", "struct PinT {a}\n    internal var cel: (raw/(Cells during a), i32)\nfunc p(k: ref/(PinT during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(PinT during u) during u")] // s-tu-i: O-876's PinT
    [InlineData("raw-cycle", "struct PinC {a}\n    internal var next: raw/(PinC during a)\n    internal var cel: raw/(Cells during a)\nfunc p(k: ref/(PinC during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(PinC during u) during u")] // a raw cycle: each state once
    [InlineData("raw-not-retained", "struct QP\n    internal let h: raw/(Cells during static)\nfunc p(k: ref/QP during s) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/QP during s")] // qp-nof-i (B1 (a), O-874's 15.6.4 sentence): k is not retained; past h its static cellar lasts u
    [InlineData("raw-let-static", "struct QP\n    let h: raw/(Cells during static)\nfunc p<T>(k: ref/QP during s, z: ref/(ref/i32 during a) during u, f: (ref/QP during s) -> T) -> (uniq/(ref/i32 during a) during u, T) => $abort(\"x\")\n", "UnprovenConstraint_Kd (uniq/(ref/i32 during a) during u, T) <- ref/QP during s")] // r5-qp
    [InlineData("raw-nested-origin", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: ref/(PinN during u) during s) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(PinN during u) during s")] // s-nest-i (O-878 (R4)): past cel the bound is Cells during u, which lasts u
    [InlineData("raw-in-owned", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nstruct QO {a}\n    internal let o: raw/(PinN during a) during self\nfunc p(k: ref/(QO during u) during s) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(QO during u) during s")] // s-oq-i (O-876 (A)): an owning raw layer is crossed too
    [InlineData("raw-rc", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: rc/(PinN during u)) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- rc/(PinN during u)")] // s-rc-i: past an rc handle
    [InlineData("raw-closure", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\n    public init(c: ref/(Cells during a) during a) => self.cel = c@follow@raw\nfunc g(c: ref/(Cells during static) during static)\n    let pin = PinN.init(c)\n    let k = pin@ref\n    let f = func [k] () -> uniq/(ref/i32 during k) during k => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during k) during k <- func [k] () -> uniq/(ref/i32 during k) during k => $abort(\"x\")")] // s-clc-i: a ref Closure's receiver
    [InlineData("raw-requirement", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\ncontract LenderC\n    func slot(k: ref/(PinN during u) during u) -> uniq/(ref/i32 during u) during u\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(PinN during u) during u")] // s-req-i
    [InlineData("raw-exclusive-input", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: ref/(Cells during u) during u, w: uniq/(PinN during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "")] // O-876's pc: w lends through no shared layer past its raw Field
    [InlineData("raw-exclusive-input-sw", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(w: uniq/(PinN during u) during u, k: ref/(Cells during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "")] // the other order
    [InlineData("raw-input", "func p(k: ref/(Cells during u) during u, c: raw/(Cells during u)) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "")] // s-in-v: c's pointee lends through no shared layer
    [InlineData("raw-input-sw", "func p(c: raw/(Cells during u), k: ref/(Cells during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "")] // the other order
    [InlineData("raw-life-through", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: ref/(Cells during u) during u, w: uniq/(PinN during v) during v) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(Cells during u) during u")] // s-life-t (O-878 (R4)): past cel w's path lasts only v
    [InlineData("raw-life-through-sw", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(w: uniq/(PinN during v) during v, k: ref/(Cells during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(Cells during u) during u")] // the other order
    [InlineData("raw-field-owned", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: ref/(PinN during u) during u) -> uniq/i64 during u => $abort(\"x\")\n", "")] // xp-v: an Owned referent
    [InlineData("raw-mixed", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: ref/(PinN during u) during u, w: uniq/(PinN during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "")] // s-kw-v
    [InlineData("raw-uniq", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: uniq/(PinN during u) during u) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "")] // s-u-v: through no shared layer
    [InlineData("raw-result", "struct PinN {a}\n    internal var cel: raw/(Cells during a)\nfunc p(k: ref/(PinN during u) during u) -> raw/(uniq/(ref/i32 during u)) => $abort(\"x\")\n", "")] // s-res-v: a raw result layer holds nothing (15.6.4)
    public void EveryDeclarationsOwnContractIsJudged(string form, string declaration, string record)
        => Assert.Equal((form, record), (form, SharedLendingRecords(Cellar + declaration)));

    // G2348 r4 (M's rule, O-863; R4.2's gate, M's C1 and C2): the twins of a part past Binding's height limit H (PastH). An input is walked
    // past its shared layer only where no input lends the position through no shared layer and the position's output may retain it
    // (15.6.4, per argument); where a judgment needs a part past H, the record is one located TypeHeightLimit_Kd at that input's written
    // Type (IMPL 21.3.2, R7-M99), never an internal error. pph-need-v and need-noown are named LIM losses (V by SPEC; w's inner layer of
    // Origin a needs k's part past H, M's ruling of 12-17 10:3x), as is pph-wr-lim (written storage past H). G2404 (O-874's 15.6.4
    // sentence) also examines an input the position's output does not retain, for a lender past a raw layer: the owner's O-883 (1) names
    // the class, an input whose lending-path walk reaches a Type past H through any layer, one located TypeHeightLimit_Kd at that input
    // (pos-past-h, pph-xonly; pph-life-i's added record; PLAN G2410 regains them).
    [Theory]
    [InlineData("pos-past-h", "func p(x: ref/Outer<(D12<i32>.Item, i32)>, k: ref/(Cells during a) during u, w: uniq/(uniq/(ref/i32 during a) during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/Outer<(D12<i32>.Item, i32)> <- ")] // w lends the result layer through no shared layer; named LIM loss (O-883 (1)): w.*'s walk examines x, not retained, past its shared layer (G2404, O-874's 15.6.4 sentence)
    [InlineData("pph-nox", "func p(k: ref/(Cells during a) during u, w: uniq/(uniq/(ref/i32 during a) during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")]
    [InlineData("pph-nopos", "func p(x: ref/Outer<(D12<i32>.Item, i32)>, k: ref/(Cells during a) during u) -> i64 => $abort(\"x\")\n", "")] // no lending position: no premise, no lender
    [InlineData("pph-xonly", "func p(x: ref/Outer<(D12<i32>.Item, i32)>, w: uniq/(uniq/(ref/i32 during a) during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/Outer<(D12<i32>.Item, i32)> <- ")] // named LIM loss (O-883 (1)), as pos-past-h
    [InlineData("pph-res-v", "func p(k: ref/(Cells during a) during u) -> ref/Outer<(D12<i32>.Item, i32)> during u => $abort(\"x\")\n", "")] // the result's Own-root walk stops at its shared layer
    [InlineData("pph-life-i", "func p(x: ref/Outer<(D12<i32>.Item, i32)>, k: ref/(Cells during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/Outer<(D12<i32>.Item, i32)> <-  | UnprovenConstraint_Kd uniq/(ref/i32 during a) during u <- ref/(Cells during a) during u")] // x is not retained, and examined past its shared layer for a raw layer (G2404; O-883 (1)'s named LIM)
    [InlineData("pph-nest-i", "struct Pin {a}\n    var cel: ref/(Cells during a) during a\nfunc p(x: ref/(Pin during u) during s) -> uniq/(ref/i32 during u) during u => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq/(ref/i32 during u) during u <- ref/(Pin during u) during s")] // a deeper shared layer that lasts u
    [InlineData("pph-stat-i", "struct Q\n    let h: ref/(Cells during static) during static\nfunc p(k: ref/Q during s, z: ref/(ref/i32 during a) during u) -> (uniq/(ref/i32 during a) during u, ref/Q during s) => $abort(\"x\")\n", "UnprovenConstraint_Kd (uniq/(ref/i32 during a) during u, ref/Q during s) <- ref/Q during s")] // M's C1: tuple.1 retains k, whose static Field lends
    [InlineData("pph-need-i", "func p(k: ref/(Two<(D12<i32>.Item, i32)> during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/(Two<(D12<i32>.Item, i32)> during a) during u <- ")] // k resumed past its layer: the part past H
    [InlineData("pph-need-v", "func p(k: ref/(Two<(D12<i32>.Item, i32)> during a) during u, w: uniq/(uniq/(ref/i32 during a) during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/(Two<(D12<i32>.Item, i32)> during a) during u <- ")] // named LIM loss: w's inner layer needs k past H
    [InlineData("need-noown", "func p(k: ref/(Two<(D12<i32>.Item, i32)> during a) during u, w: uniq/(uniq/(ref/i32 during a) during a) during u) => ()\n", "TypeHeightLimit_Kd ref/(Two<(D12<i32>.Item, i32)> during a) during u <- ")] // named LIM loss, as pph-need-v
    [InlineData("need-noinner", "func p(k: ref/(Two<(D12<i32>.Item, i32)> during a) during u, w: uniq/(ref/i32 during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n", "")] // pph-need-i's V twin: w lends the result layer
    [InlineData("pph-wr-lim", "func p(w: uniq/Outer<(D12<i32>.Item, i32)> during u) => ()\n", "TypeHeightLimit_Kd uniq/Outer<(D12<i32>.Item, i32)> during u <- ")] // named LIM loss: written storage past H
    [InlineData("c2-m", "func p(k: ref/(Two<(D12<i32>.Item, i32)> during a) during u, c: ref/(Cells during b) during v) -> (uniq/(ref/i32 during a) during u, uniq/(ref/i32 during b) during v) => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/(Two<(D12<i32>.Item, i32)> during a) during u <-  | UnprovenConstraint_Kd (uniq/(ref/i32 during a) during u, uniq/(ref/i32 during b) during v) <- ref/(Cells during b) during v")] // M's C2 (r4-read §1): k's Undecided lender (u) rests position u alone; c lends position v past Cells' raw layer: judged
    [InlineData("c2-swap", "func p(k: ref/(Two<(D12<i32>.Item, i32)> during a) during u, c: ref/(Cells during b) during v) -> (uniq/(ref/i32 during b) during v, uniq/(ref/i32 during a) during u) => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/(Two<(D12<i32>.Item, i32)> during a) during u <-  | UnprovenConstraint_Kd (uniq/(ref/i32 during b) during v, uniq/(ref/i32 during a) during u) <- ref/(Cells during b) during v")] // c2-m swapped: the order of the walks decides no rest
    [InlineData("q2-two", "func p(k: ref/(Two<(D12<i32>.Item, i32)> during a) during u, c: ref/(Cells during a) during a, w: uniq/(uniq/(ref/i32 during a) during a) during v) -> uniq/(ref/i32 during a) during a => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/(Two<(D12<i32>.Item, i32)> during a) during u <-  | UnprovenConstraint_Kd uniq/(uniq/(ref/i32 during a) during a) during v <- ref/(Cells during a) during a | UnprovenConstraint_Kd uniq/(ref/i32 during a) during a <- ref/(Cells during a) during a")] // the result layer and w.* are one judgment: k's Undecided (u) lasts neither a, c lends both
    public void APartPastTheHeightLimitIsWalkedOnlyWhereAJudgmentNeedsIt(string form, string declaration, string record)
        => Assert.Equal((form, record), (form, SharedLendingRecords(Cellar + PastH + declaration)));

    // R4.3's memo: a warm pass reads the fact's Limit and fails its site again, so the record stays.
    [Theory]
    [InlineData("pph-need-i", "func p(k: ref/(Two<(D12<i32>.Item, i32)> during a) during u) -> uniq/(ref/i32 during a) during u => $abort(\"x\")\n")]
    [InlineData("pph-wr-lim", "func p(w: uniq/Outer<(D12<i32>.Item, i32)> during u) => ()\n")]
    public void AWarmPassKeepsTheHeightLimitRecord(string form, string declaration)
    {
        var c = MinimalEmissionTest.Analyze(Cellar + PastH + declaration + "public func main() => ()\n");
        var cold = Assert.Single(CompilationTestHelper.BindingErrors(c));
        c.Binding.Bind(BindingMode.Final);
        var warm = Assert.Single(CompilationTestHelper.BindingErrors(c));
        Assert.Equal((form, "TypeHeightLimit_Kd", cold), (form, warm.Code, warm));
    }

    // Design row 7, G2348's regression (attack-rc/p/n-st-val-i, n-cl-rc-i): a registry's `slot` lends its cellar's slot through the shared
    // self, and a caller through a shared borrow or an rc handle stores a shorter borrow there. Accepted before; refused at `slot` now.
    [Theory]
    [InlineData("ref", "func stash(k: ref/(Cells during a), v: ref/i32 during a)\n    let r = k.slot()\n    r@follow = v\n")]
    [InlineData("rc", "func g() -> i32\n    let z: i32 = 1\n    var o = Cells.init(z@ref)@rc\n    do\n        var x: i32 = 7\n        let c = Kimi.Intrinsics.clone(o@ref)\n        let r = c.slot()\n        r@follow = x@ref\n    return 0\n")]
    public void ARegistryThatLendsItsCellarThroughASharedSelfIsRefused(string form, string caller)
        => Assert.Equal((form, "UnprovenConstraint_Kd uniq/(ref/i32 during self.a) during self <- ref/Self"), (form, SharedLendingRecords(Cellar.Replace("        self.first = first\n", "        self.first = first\n" + Reg, StringComparison.Ordinal) + caller)));

    // Design-r2 2.4 (O-846 (R)'s message): the record names the Origin through which the referent's OwnedOrigins member is not static, from
    // the proof's own work.
    [Fact]
    public void TheLendingRecordNamesTheOriginThatIsNotStatic()
    {
        var c = MinimalEmissionTest.Analyze(Cellar.Replace("        self.first = first\n", "        self.first = first\n" + Reg, StringComparison.Ordinal) + "public func main() => ()\n");
        var record = Assert.Single(CompilationTestHelper.BindingErrors(c));
        Assert.Equal("Exclusive lending through shared access requires an Owned referent (SPEC 15.5, 15.2.3); input 1 may lend this exclusive layer only past a shared layer, and ref/i32 during self.a names the Origin self.a, which is not static", record.Note);
    }

    // Binding's Errors of a program: each code, the text it is at and its related input's text.
    private static string SharedLendingRecords(string declarations)
    {
        var program = declarations + "public func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(program);
        return string.Join(" | ", CompilationTestHelper.BindingErrors(c).Where(static x => x.Severity == DiagnosticSeverity.Error)
            .Select(x => $"{x.Code} {x.Text} <- {string.Join(", ", (x.Related ?? []).Where(static r => r.Role == "input").Select(r => program.Substring(r.Span!.Value.Start, r.Span.Value.Length)))}"));
    }
}
