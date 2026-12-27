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
        "struct Cells {origin a}\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\n" +
        "    public init(first: ref{a}/i32)\n        unsafe => self.cellar = Native.make()@raw/(ref/i32)\n        self.first = first\n";

    // A Type nested 33 Tuple levels, past Binding's bound (RetentionTest.ANestIsDecidedAtEveryDepth): its contract is the Limit.
    private const string Nest33 = "(i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, (i32, ref{a}/i32)))))))))))))))))))))))))))))))))";

    // The slot of a cellar as `Cells.slot` lends it (SPEC 15.5's example), and a function that writes through it.
    private const string Reg = "    public func slot(self: ref/Self) -> uniq{self}/ref{self.a}/i32\n        unsafe\n" +
        "            let p: raw/ref{self.a}/i32 = Native.next(self.cellar@raw/u8)@raw/(ref/i32)\n            Raw.initialize(p, self.first)\n            return (*p)@uniq\n";

    // G2519's programs (artifacts g2519/p, m-review/p): a Type whose Field is bounded by a meet, and the functions whose input k lends it.
    private const string MeetQm = "struct Qm {origin x, origin y}\n    internal let h: ref{x and y}/Q0\n";
    private const string MeetP = "func p(k: ref{origin c}/Qm{x: origin k1X, y: origin k1Y}, z: ref{origin u}/ref{origin a}/i32) -> uniq{u}/ref{a}/i32\n";
    private const string MeetThree = "func p(k: ref{origin c}/Qm{x: origin k1X, y: origin k1Y, z: origin k1Z}, z: ref{origin u}/ref{origin a}/i32) -> uniq{u}/ref{a}/i32\n";
    private const string MeetTwo = "func p(k: ref{origin c}/Qm{x: origin k1X, y: origin k1Y}, z: ref{origin u}/ref{origin a}/i32, o: uniq{origin v}/Option<uniq{origin w}/ref{a}/i32>) -> uniq{u}/ref{a}/i32\n";
    private const string MeetClosure = "func outer(k: ref{origin c}/Qm{x: origin k1X, y: origin k1Y}, z: ref{origin u}/ref{origin a}/i32) -> i32\n    origin k1X outlives u\n";
    private const string MeetClosureBody = "    let f = func [k] (z2: ref{u}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n";
    private const string MeetPMeet = "func p(k: ref{origin c}/Qm{x: origin k1X, y: origin k1Y}, z: ref{u and w}/ref{origin a}/i32, pu: ref{origin u}/i32, pw: ref{origin w}/i32) -> uniq{u and w}/ref{a}/i32\n    origin k1X outlives u\n";
    private const string MeetRecord = "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- ref{origin c}/Qm{x: origin k1X, y: origin k1Y}";

    // Types past Binding's height limit H (IMPL A.4, 21.3.2): D12<T>.Item doubles its Type at each level, so Box<(D12<i32>.Item, i32)>'s
    // Field v passes H (G2348 r4's twins).
    private static readonly string PastH = "contract HasItem\n    associate Item\nstruct D0<T>\n    Self is HasItem\n    associate HasItem.Item is (T, i32)\n" +
        string.Concat(Enumerable.Range(1, 12).Select(static i => $"struct D{i}<T>\n    Self is HasItem\n    associate HasItem.Item is D{i - 1}<D{i - 1}<T>.Item>.Item\n")) +
        "struct Box<T>\n    var v: D12<T>.Item\nstruct Outer<T>\n    var b: Box<T>\nstruct Two<T> {origin a}\n    var c: Cells{a}\n    var o: Outer<T>\n";

    [Theory]
    [InlineData("result", Reg, "UnprovenConstraint_Kd uniq{self}/ref{self.a}/i32 <- ref/Self")] // design row 1
    [InlineData("owned", "    public func slot(self: ref/Self) -> uniq{self}/i64\n        unsafe\n            let p: raw/i64 = Native.next(self.cellar@raw/u8)@raw/i64\n            return (*p)@uniq\n", "")] // its twin: an Owned referent
    [InlineData("option", "    func slot(self: ref/Self) -> Option<uniq{self}/ref{self.a}/i32> => .None\n", "UnprovenConstraint_Kd Option<uniq{self}/ref{self.a}/i32> <- ref/Self")] // row 3: a Case payload
    [InlineData("tuple", "    func slot(self: ref/Self) -> (i32, uniq{self}/ref{self.a}/i32) => $abort(\"x\")\n", "UnprovenConstraint_Kd (i32, uniq{self}/ref{self.a}/i32) <- ref/Self")] // a Tuple element
    [InlineData("array", "    func slot(self: ref/Self) -> [1 of uniq{self}/ref{self.a}/i32] => $abort(\"x\")\n", "UnprovenConstraint_Kd [1 of uniq{self}/ref{self.a}/i32] <- ref/Self")] // a fixed-array element
    [InlineData("written", "    func put(self: ref/Self, o: uniq/Option<uniq{self}/ref{self.a}/i32>) => ()\n", "UnprovenConstraint_Kd uniq/Option<uniq{self}/ref{self.a}/i32> <- ref/Self")] // a written output
    [InlineData("mixed", "    func slotOf(self: ref/Self, w: uniq{origin u}/ref{self.a}/i32) -> Option<uniq{self and u}/ref{self.a}/i32> => .Some(w)\n", "")] // row 5: w lends through no shared layer
    [InlineData("exclusive", "    func slotUniq(self: uniq/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "")] // lent through the exclusive self
    public void AContractsExclusiveLayerLentOnlyThroughSharedAccessNeedsAnOwnedReferent(string form, string member, string record)
        => Assert.Equal((form, record), (form, SharedLendingRecords(Cellar.Replace("        self.first = first\n", "        self.first = first\n" + member, StringComparison.Ordinal))));

    [Theory]
    [InlineData("generic", "func lend<T>(t: ref/T) -> uniq{t}/T\n    unsafe => return (*(t@follow@raw))@uniq\n", "UnprovenConstraint_Kd uniq{t}/T <- ref/T")] // row 2: T may hold an owning raw layer
    [InlineData("generic-owned", "func lend<T>(t: ref/T) -> uniq{t}/T\n    T is Owned\n    unsafe => return (*(t@follow@raw))@uniq\n", "")] // its twin
    [InlineData("hidden", "func head<T>(xs: uniq/Array<T>) -> uniq{xs}/T => xs[0]@uniq\n", "")] // C6: a shared layer T may hide counts as none
    [InlineData("plain", "struct Plain {origin a}\n    let first: ref{a}/i32\n    func slot(self: ref/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "")] // O-843: no raw storage, no lending path
    [InlineData("pick", "func pick<K, T>(key: ref/K, slot: uniq/T) -> uniq/T => slot\n", "")] // row 5: an exclusive route
    [InlineData("owned-cellar", "struct Bytes {origin a}\n    let bytes: raw{own}/u8\n    let first: ref{a}/i32\n    func slot(self: ref/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "")] // SPEC 15.5's Cells.slot: a cellar of u8 shows Places of u8 alone
    [InlineData("owned-cellar-generic", "struct Bytes<T>\n    let bytes: raw{own}/u8\n    func slot(self: ref/Self) -> uniq{self}/T => $abort(\"x\")\n", "")] // any referent
    [InlineData("owned-cellar-beside", "struct Both {origin a}\n    let bytes: raw{own}/u8\n    let items: raw{own}/ref{a}/i32\n    func slot(self: ref/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{self}/ref{self.a}/i32 <- ref/Self")] // the other cellar lends it
    [InlineData("abstract-cellar", "struct Slots<T>\n    let items: raw{own}/T\n    func slot(self: ref/Self) -> uniq{self}/T => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{self}/T <- ref/Self")] // T may hold a borrow
    [InlineData("loan-cellar", "struct Keep\n    let loan: Loan<ref{static}/i64>\nstruct Shelf {origin a}\n    let first: ref{a}/i32\n    let items: raw{own}/Keep\n    func slot(self: ref/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{self}/ref{self.a}/i32 <- ref/Self")] // o-keep: a Loan Field shows Places of any Type, behind an owning raw layer too
    [InlineData("loan-cellar-generic", "struct Keep\n    let loan: Loan<ref{static}/i64>\nstruct Shelf<T>\n    let items: raw{own}/Keep\n    func slot(self: ref/Self) -> uniq{self}/T => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{self}/T <- ref/Self")] // u-keep
    [InlineData("loan-cellar-deep", "struct Keep\n    let loan: Loan<ref{static}/i64>\nstruct Entry\n    let keep: Option<Keep>\nstruct Shelf {origin a}\n    let first: ref{a}/i32\n    let items: raw{own}/(Entry, i32)\n    func slot(self: ref/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{self}/ref{self.a}/i32 <- ref/Self")] // in a Field of a Field: a Tuple, a struct, an Option
    [InlineData("owned-cellar-nested", "struct Bytes\n    let bytes: raw{own}/u8\nstruct Pool {origin a}\n    let first: ref{a}/i32\n    let items: raw{own}/Bytes\n    func slot(self: ref/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "")] // each cellar shows Places of its own pointee
    [InlineData("rc", "func slot(k: ref/(rc/Cells{origin a})) -> uniq{k}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{k}/ref{a}/i32 <- ref/(rc/Cells{origin a})")] // row 4: a counted handle
    [InlineData("requirement", "contract Lender\n    func slot(self: ref/Self) -> uniq{self}/ref{self}/i32\n", "UnprovenConstraint_Kd uniq{self}/ref{self}/i32 <- ref/Self")] // row 6: no body
    [InlineData("property", "contract SlotsP\n    associate Item\n    property slot: uniq/Self.Item has get\n", "UnprovenConstraint_Kd uniq/Self.Item <- property slot: uniq/Self.Item has get")] // design-r2 2.2: a bodyless accessor requirement's `get` has ref/Self
    [InlineData("property-owned", "contract SlotsP\n    property slot: uniq/i64 has get\n", "")]
    [InlineData("closure", "func g()\n    let z: i32 = 1\n    var o = Cells.init(z@ref)\n    let k = o@ref\n    let f = func [k] () -> uniq{k}/ref{k}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{k}/ref{k}/i32 <- func [k] () -> uniq{k}/ref{k}/i32 => $abort(\"x\")")] // 2.2: its receiver, input 0
    [InlineData("closure-owned", "func g()\n    let z: i32 = 1\n    var o = Cells.init(z@ref)\n    let k = o@ref\n    let f = func [k] () -> uniq{k}/i64 => $abort(\"x\")\n", "")]
    [InlineData("closure-identity", "func g<Y>(a: ref{origin k}/i32, r: ref{origin c}/i32)\n    Y is ref{k}/Cells{c}\n    origin c outlives k\n    let f = func [] (t: Y) -> uniq{k}/ref{c}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{k}/ref{c}/i32 <- Y")] // t-arr-c-i (PLAN G2643): the shared layer that the premise shows, as the nested function's
    [InlineData("function-identity", "func g<Y>(a: ref{origin k}/i32, r: ref{origin c}/i32)\n    Y is ref{k}/Cells{c}\n    origin c outlives k\n    func f(t: Y) -> uniq{k}/ref{c}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{k}/ref{c}/i32 <- Y")] // its twin
    [InlineData("shared-field", "struct PS {origin a}\n    let peer: ref{a}/Cells{a}\n    func s(self: uniq/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{self}/ref{self.a}/i32 <- uniq/Self")] // 2.3: behind a shared Field of an exclusive input
    [InlineData("shared-field-mixed", "struct PS {origin a}\n    var mine: ref{a}/i32\n    let peer: ref{a}/Cells{a}\n    func s(self: uniq/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "")] // its twin: an own Field lends exclusively
    [InlineData("byval-rc", "func lend(k: rc/Cells{origin a}) -> uniq{a}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{a}/ref{a}/i32 <- rc/Cells{origin a}")] // M's F1: a handle is a shared layer, by value too
    [InlineData("nest-rc", "func lend(k: uniq{origin u}/(rc/Cells{origin a})) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- uniq{origin u}/(rc/Cells{origin a})")] // inside an exclusive borrow
    [InlineData("nest-arc", "func lend(k: uniq{origin u}/(arc/Cells{origin a})) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- uniq{origin u}/(arc/Cells{origin a})")]
    [InlineData("shared-field-rc", "struct PR {origin a}\n    let peer: rc/Cells{a}\n    func s(self: uniq/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{self}/ref{self.a}/i32 <- uniq/Self")] // behind an rc Field
    [InlineData("refref", "func lend(k: ref{origin u}/ref{origin v}/Cells{origin a}) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- ref{origin u}/ref{origin v}/Cells{origin a}")] // two shown shared layers (rs-refref-i)
    [InlineData("read-route-short", "func lend(k: ref{origin u}/Cells{origin a}) -> uniq{a}/ref{a}/i32 => $abort(\"x\")\n", "")] // k's path lasts only u (15.5 ¶6, O-853 (I); rs-byval-own-i, V by M's blind labels)
    [InlineData("by-value-own", "func lend(k: ref{origin u}/Cells{origin a}, v: Cells{a}) -> uniq{u and a}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u and a}/ref{a}/i32 <- ref{origin u}/Cells{origin a}")] // rs-and-own-v, I by the owner's O-895 (A) (G2416): v's own cellar is storage the body owns, which lasts no Origin of the contract
    [InlineData("byval-abstract", "func lend<T>(k: ref{origin u}/Cells{origin w}, t: Option<T>) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{w}/i32 <- ref{origin u}/Cells{origin w}")] // G2416 x-gt-i (SPEC 15.5, 15.6.5, O-881): storage the body owns, t's abstract part, lasts no Origin of the contract
    [InlineData("byval-type", "func lend<T>(k: ref{origin u}/Cells{origin w}, t: T) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{w}/i32 <- ref{origin u}/Cells{origin w}")] // x-gtt-i
    [InlineData("byval-member-param", "struct CellsT<T> {origin a}\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\n    func slot(self: ref/Self, t: T) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{self}/ref{self.a}/i32 <- ref/Self")] // x-m-gtt-i
    [InlineData("byval-requirement", "contract Lends\n    func lend(self: Self, k: ref{origin u}/Cells{origin w}) -> uniq{u}/ref{w}/i32\n", "UnprovenConstraint_Kd uniq{u}/ref{w}/i32 <- ref{origin u}/Cells{origin w}")] // x-req-i: a requirement's Self by value
    [InlineData("byval-raw", "func lend(k: ref{origin u}/Cells{origin w}, c: Cells{w}) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{w}/i32 <- ref{origin u}/Cells{origin w}")] // x-cel-i: c's own cellar
    [InlineData("byval-owned-pointee", "struct OBox<T>\n    let cel: raw{own}/T\nfunc lend(k: ref{origin u}/Cells{origin w}, b: OBox<uniq{origin v}/ref{w}/i32>) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{w}/i32 <- ref{origin u}/Cells{origin w}")] // d-own-ex-i: an owning pointee keeps the body's bound (O-881), and its layer during v lasts no u
    [InlineData("byval-owned-constraint", "func lend<T>(k: ref{origin u}/Cells{origin w}, t: Option<T>) -> uniq{u}/ref{w}/i32\n    T is Owned\n    return $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{w}/i32 <- ref{origin u}/Cells{origin w}")] // l4-own-i, n-cown-i's contract
    [InlineData("byval-held", "func lend(k: ref{origin u}/Cells{origin w}, h: Option<uniq{u}/ref{w}/i32>) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "")] // d-bv-held-v: an exclusive layer held by value lends with its own Origin, as intoUniq
    [InlineData("byval-owned-layer", "struct OBox<T>\n    let cel: raw{own}/T\nfunc lend(k: ref{origin u}/Cells{origin w}, b: OBox<uniq{u}/ref{w}/i32>) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "")] // d-own-ex-v
    [InlineData("exclusive-abstract", "func lend<T>(k: ref{origin u}/Cells{origin w}, t: uniq{u}/T) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "")] // x-gtuniq-v: t's layer bounds its abstract part by u
    [InlineData("exclusive-raw", "func lend(k: ref{origin u}/Cells{origin w}, c: uniq{u}/Cells{w}) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "")] // x-celuu-v
    [InlineData("byval-undecided", "func lend(k: ref{origin u}/Cells{origin w}, t: Option<Nope>) -> uniq{u}/ref{w}/i32 => $abort(\"x\")\n", "UnresolvedBinding_Kd Nope <- ")] // d-und-i: an unbound part is never bounded by the body, so it rests the position (SPEC 23.1.2)
    [InlineData("pair-raw", "func lend<s/T>(k: ref{origin u}/Cells{origin w}, t: s/Cells{u}) -> uniq{u}/ref{w}/i32\n    s is raw\n    return $abort(\"x\")\n", "")] // pr-raw (V): a pair's raw case is a non-owning raw layer, its pointee bounded by its own Origins (O-878), as `raw-input`
    [InlineData("pair-owner-raw", "func lend<s/T>(k: ref{origin u}/Cells{origin w}, t: s/Cells{u}) -> uniq{u}/ref{w}/i32\n    s is owner or raw\n    return $abort(\"x\")\n", "")] // pr-owner-raw (V by M's B1, as `case-root-own`): a lender found in any admitted case counts, so the raw case lends through
    [InlineData("ctor-slot", "struct US {origin a}\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let slot: uniq{a}/ref{a}/i32\n    public init(slot: uniq{a}/ref{a}/i32)\n        unsafe => self.cellar = Native.make()@raw/(ref/i32)\n        self.slot = slot\nstruct PU {origin a}\n    let peer: ref{a}/US{a}\n    public init(peer: ref{a}/US{a}) => self.peer = peer\n", "")] // M's R1: a layer past the result's own shared layer is no position (m-ctor-slot-v)
    [InlineData("spurious-mix", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{origin b}/i64) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- ref{origin u}/Cells{origin a}")] // G2374: w's exclusive layer cannot hold the position's borrow
    [InlineData("inner-direct", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{a}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // rs2-dir-i, V by M's blind labels: k's path lasts only u
    [InlineData("premise", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{origin b}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // rs2-prem-v
    [InlineData("split", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{origin v}/uniq{a}/ref{a}/i32, x: uniq{u}/uniq{u}/i64) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- ref{origin u}/Cells{origin a}")] // 15.5 ¶7: w gives the Type, x the lifetime; neither one path (split-i)
    [InlineData("split-own", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{a}/ref{a}/i32, x: uniq{u}/uniq{u}/i64) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // split-v: w alone gives access, Type and lifetime
    [InlineData("rc-by-value", "struct Bv {origin b}\n    public let e: uniq{b}/ref{b}/i32\n    public init(e: uniq{b}/ref{b}/i32) => self.e = e@move\nfunc lend(k: ref{origin u}/Cells{origin a}, w: (rc/Bv{a}, i32)) -> uniq{u and a}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u and a}/ref{a}/i32 <- ref{origin u}/Cells{origin a}")] // b-tupbv-i: a handle grants no write authority, by value too
    [InlineData("rc-by-value-nested", "struct Bv {origin b}\n    public let e: uniq{b}/ref{b}/i32\n    public init(e: uniq{b}/ref{b}/i32) => self.e = e@move\nfunc lend(k: ref{origin u}/Cells{origin a}, w: rc/Bv{a}) -> uniq{u and a}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u and a}/ref{a}/i32 <- ref{origin u}/Cells{origin a}")] // rcbv2-i
    [InlineData("open-own", "open struct Base {origin a}\n    public let first: ref{a}/i32\nfunc lend(k: objref{origin u}/Base{origin a}) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- objref{origin u}/Base{origin a}")] // lay-open-i: the open object met past k's view is Shared
    [InlineData("nest-shared", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/ref{origin b}/uniq{origin c}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- ref{origin u}/Cells{origin a}")] // nestsh-i: w's exclusive layer lies past its shared one
    [InlineData("ctor-generic", "struct HG<T> {origin a}\n    public var peer: ref{a}/T\n    public var u: Option<uniq{a}/T>\n    public var slot: raw/T\n    public init(peer: ref{a}/T)\n        self.peer = peer\n        self.u = .None\n        self.slot = null\n", "UnprovenConstraint_Kd init(peer: ref{a}/T)\n        self.peer = peer\n        self.u = .None\n        self.slot = null <- ref{a}/T")] // HG<T>.init, lend<T>'s family (O-853 (I)); MirBorrowsTest's HG states no u
    [InlineData("sibling-same-type", "func lendInto(k: ref{origin u}/Cells{origin a}, out: uniq{u}/((Option<uniq{u}/ref{a}/i32>, Option<uniq{u}/ref{a}/i32>))) => ()\n", "")] // sib2-v (C-c: Places 2); fails on 41d6744f0, cells-r1 UC 32:66
    [InlineData("sibling-array", "func lendInto(k: ref{origin u}/Cells{origin a}, out: uniq{u}/([2 of Option<uniq{u}/ref{a}/i32>])) => ()\n", "")] // sib-arr-v (a Repeated step counts 2); fails on 41d6744f0, cells-r1 UC 32:71
    [InlineData("sibling", "func lendInto(k: ref{origin u}/Cells{origin a}, out: uniq{u}/((Option<uniq{u}/ref{a}/i32>, Cells{a}))) => ()\n", "")] // rs2-sib-v: out's sibling Cells lends with authority
    [InlineData("field-own-origin", "struct Bv {origin b}\n    public let e: uniq{b}/ref{b}/i32\n    public init(e: uniq{b}/ref{b}/i32) => self.e = e@move\nfunc lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/Bv{a}) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // fld-v (c1 refused it)
    [InlineData("deep-own-origin", "struct Bv {origin b}\n    public let e: uniq{b}/ref{b}/i32\n    public init(e: uniq{b}/ref{b}/i32) => self.e = e@move\nfunc lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{origin b}/Bv{a}) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // deep-v (c1 refused it)
    [InlineData("raw-own", "struct Bag<T>\n    internal var p: raw{own}/T\n    public init() => self.p = null\nfunc lend(k: ref{origin u}/Cells{origin a}) -> Bag<uniq{u}/ref{a}/i32> => $abort(\"x\")\n", "UnprovenConstraint_Kd Bag<uniq{u}/ref{a}/i32> <- ref{origin u}/Cells{origin a}")] // raw-own-i: an owning raw pointee is stored content (15.6.4)
    [InlineData("loan-out", "struct Lu<T> {origin s}\n    let l: Loan<uniq{s}/T>\n    public init(r: uniq{s}/T) => self.l = Loan.init(r)\nfunc keep(k: ref{origin u}/Cells{origin a}) -> Lu<ref{a}/i32>{u} => $abort(\"x\")\n", "")] // loan-out-v: no position past a Type argument (15.3.5); fails on 41d6744f0, cells-r1 UC 35:46
    [InlineData("loan-in", "struct Ar\n    let h: raw{own}/i32\n    public init() => self.h = null\nstruct Lo<T> {origin s}\n    let l: Loan<ref{s}/T>\n    public init(r: ref{s}/T) => self.l = Loan.init(r)\nfunc via(m: uniq{origin p}/i32, k: Lo<Ar>{p}) -> uniq{p}/ref{p}/i32 => $abort(\"x\")\n", "")] // rs2-loan-ar-v: nothing past a Type argument lends (C-b)
    [InlineData("self-peer", "struct PSv {origin a}\n    public let peer: ref{a}/Cells{a}\n    public let spur: uniq{a}/ref{a}/i32\n    public init(peer: ref{a}/Cells{a}, spur: uniq{a}/ref{a}/i32)\n        self.peer = peer\n        self.spur = spur@move\n    public func s(self: uniq/Self) -> uniq{self}/ref{self.a}/i32 => $abort(\"x\")\n", "")] // self2-v (c1 refused it): self's spur lends outside the position's pointee
    [InlineData("punned-abstract-own", "func lend<T>(t: ref{origin u}/T, w: uniq{u}/T) -> uniq{u}/T => $abort(\"x\")\n", "")] // pun-abs-v
    [InlineData("case-uniq", "func lend<s/T>(h: ref{origin u}/s{origin a}/T, k: ref{u}/Cells{origin x}, w: uniq{a}/uniq{a}/ref{x}/i32) -> uniq{u}/ref{x}/i32\n    s is uniq\n    return $abort(\"x\")\n", "")] // case-v
    [InlineData("case-access-own", "func lend<s/T>(k: ref{origin u}/Cells{origin a}, w: uniq{u}/s{origin v}/T) -> uniq{u}/T\n    s is owner or uniq\n    return $abort(\"x\")\n", "")] // acc-case2-v, V under both readings of O-861
    [InlineData("case-access-pointee", "func lend<s/T>(k: ref{origin u}/Cells{origin a}, w: uniq{u}/s{u}/T) -> uniq{u}/T\n    s is owner or uniq\n    return $abort(\"x\")\n", "")] // acc-case-v, V by O-861 (B): w's own pointee lends through no shared layer in each case
    [InlineData("own-origin", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{u}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // rs2-own-i's program, V by O-861 (B): w's inner layer during u is w's own pointee, a permitted lending path
    [InlineData("sibling-shared", "func lendInto(k: ref{origin u}/Cells{origin a}, out: uniq{u}/((Option<uniq{u}/ref{a}/i32>, ref{u}/(Option<uniq{u}/ref{a}/i32>)))) => ()\n", "")] // sib2-i's program, V by O-861 (B)
    [InlineData("sibling-rc", "struct Bx<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\nfunc lendInto(k: ref{origin u}/Cells{origin a}, out: uniq{u}/((Option<uniq{u}/ref{a}/i32>, rc/Bx<Option<uniq{u}/ref{a}/i32>>))) => ()\n", "")] // sib-rc-i's program, V by O-861 (B)
    [InlineData("field-own", "struct Bx<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\nfunc lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/(Bx<uniq{u}/ref{a}/i32>)) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // fld-own-i's program, V by O-861 (B)
    [InlineData("tuple-own", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/((uniq{u}/ref{a}/i32, i32))) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // tup-own-i's program, V by O-861 (B)
    [InlineData("case-root-own", "func lend<s/T>(k: ref{origin u}/Cells{origin a}, w: s{u}/T) -> uniq{u}/T\n    s is owner or uniq\n    return $abort(\"x\")\n", "")] // acc-root-v (M's B1)
    [InlineData("punned-abstract", "func lend<T>(t: ref{origin u}/T, w: uniq{u}/i64) -> uniq{u}/T => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/T <- ref{origin u}/T")] // pun-abs-i: the must side reads the shown fit alone, never Punnable's May (C1)
    [InlineData("punned-raw", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{origin b}/i16) -> uniq{u}/(raw/ref{a}/i32) => $abort(\"x\")\n", "Unsupported_Kd uniq{u}/(raw/ref{a}/i32) <- ")] // pun-raw-i: a punned Place, G562's sized fit (5.2)
    [InlineData("punned-raw-own", "func lend(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{origin b}/i64) -> uniq{u}/(raw/ref{a}/i32) => $abort(\"x\")\n", "Unsupported_Kd uniq{u}/(raw/ref{a}/i32) <- ")] // pun-raw-v, valid: located Unsupported until G562 (K's consent 00:42)
    [InlineData("limit", "func lend(c: ref/Cells{origin a}, d: " + Nest33 + ") -> uniq{c}/ref{a}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{c}/ref{a}/i32 <- ref/Cells{origin a}")] // I by SPEC 15.5 (M 12-17 11:02): c lends past Cells' raw layer, d by value lends nothing through; the fact reads no contract Limit
    [InlineData("refuted", "func slot(c: ref/Cells{origin a}) -> uniq{c}/WriteWindow{a} => $abort(\"x\")\n", "UnsatisfiedConstraint_Kd uniq{c}/WriteWindow{a} <- ref/Cells{origin a}")] // 2.1: a referent refuted Owned
    [InlineData("raw-field", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: ref{origin u}/PinN{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/PinN{u}")] // G2404 (O-874 (I)+(R)): xp-i, a non-owning raw Field followed past k's shared layer to Cells' cellar
    [InlineData("raw-exclusive-after", "struct PinE {origin a}\n    internal var cel: raw/uniq{a}/Cells{a}\nfunc p(k: ref{origin u}/PinE{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/PinE{u}")] // s-e-i: crossing a raw layer keeps k's shared restriction
    [InlineData("raw-payload", "enum PinV {origin a}\n    Pin(raw/Cells{a})\nfunc p(k: ref{origin u}/PinV{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/PinV{u}")] // s-en-i: a Case payload (O-876 (A): a raw layer)
    [InlineData("raw-referent", "func p(k: ref{origin u}/(raw/Cells{u})) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/(raw/Cells{u})")] // s-ri-i: a raw referent
    [InlineData("raw-input-before-shared", "struct PinR {origin a}\n    internal let r: ref{a}/Cells{a}\nfunc p(c: raw/PinR{origin u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- raw/PinR{origin u}")] // s-rs-i: a raw input's pointee shares Cells
    [InlineData("raw-of-raw", "struct PinRR {origin a}\n    internal var cel: raw/(raw/Cells{a})\nfunc p(k: ref{origin u}/PinRR{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/PinRR{u}")] // s-rr-i: O-876's PinR
    [InlineData("raw-tuple", "struct PinT {origin a}\n    internal var cel: (raw/Cells{a}, i32)\nfunc p(k: ref{origin u}/PinT{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/PinT{u}")] // s-tu-i: O-876's PinT
    [InlineData("raw-cycle", "struct PinC {origin a}\n    internal var next: raw/PinC{a}\n    internal var cel: raw/Cells{a}\nfunc p(k: ref{origin u}/PinC{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/PinC{u}")] // a raw cycle: each state once
    [InlineData("raw-not-retained", "struct QP\n    internal let h: raw/Cells{static}\nfunc p(k: ref{origin s}/QP) -> uniq{origin u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{origin u}/ref{u}/i32 <- ref{origin s}/QP")] // qp-nof-i (B1 (a), O-874's 15.6.4 sentence): k is not retained; past h its static cellar lasts u
    [InlineData("raw-let-static", "struct QP\n    let h: raw/Cells{static}\nfunc p<T>(k: ref{origin s}/QP, z: ref{origin u}/ref{origin a}/i32, f: (ref{s}/QP) -> T) -> (uniq{u}/ref{a}/i32, T) => $abort(\"x\")\n", "UnprovenConstraint_Kd (uniq{u}/ref{a}/i32, T) <- ref{origin s}/QP")] // r5-qp
    [InlineData("raw-nested-origin", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: ref{origin s}/PinN{origin u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin s}/PinN{origin u}")] // s-nest-i (O-878 (R4)): past cel the bound is Cells during u, which lasts u
    [InlineData("raw-in-owned", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nstruct QO {origin a}\n    internal let o: raw{own}/PinN{a}\nfunc p(k: ref{origin s}/QO{origin u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin s}/QO{origin u}")] // s-oq-i (O-876 (A)): an owning raw layer is crossed too
    [InlineData("raw-rc", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: rc/PinN{origin u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- rc/PinN{origin u}")] // s-rc-i: past an rc handle
    [InlineData("raw-closure", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\n    public init(c: ref{a}/Cells{a}) => self.cel = c@follow@raw\nfunc g(c: ref{static}/Cells{static})\n    let pin = PinN.init(c)\n    let k = pin@ref\n    let f = func [k] () -> uniq{k}/ref{k}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{k}/ref{k}/i32 <- func [k] () -> uniq{k}/ref{k}/i32 => $abort(\"x\")")] // s-clc-i: a ref Closure's receiver
    [InlineData("raw-requirement", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\ncontract LenderC\n    func slot(k: ref{origin u}/PinN{u}) -> uniq{u}/ref{u}/i32\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/PinN{u}")] // s-req-i
    [InlineData("raw-exclusive-input", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: ref{origin u}/Cells{u}, w: uniq{u}/PinN{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // O-876's pc: w lends through no shared layer past its raw Field
    [InlineData("raw-exclusive-input-sw", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(w: uniq{origin u}/PinN{u}, k: ref{u}/Cells{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // the other order
    [InlineData("raw-input", "func p(k: ref{origin u}/Cells{u}, c: raw/Cells{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // s-in-v: c's pointee lends through no shared layer
    [InlineData("raw-input-sw", "func p(c: raw/Cells{origin u}, k: ref{u}/Cells{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // the other order
    [InlineData("raw-life-through", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: ref{origin u}/Cells{u}, w: uniq{origin v}/PinN{v}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/Cells{u}")] // s-life-t (O-878 (R4)): past cel w's path lasts only v
    [InlineData("raw-life-through-sw", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(w: uniq{origin v}/PinN{v}, k: ref{origin u}/Cells{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/Cells{u}")] // the other order
    [InlineData("raw-field-owned", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: ref{origin u}/PinN{u}) -> uniq{u}/i64 => $abort(\"x\")\n", "")] // xp-v: an Owned referent
    [InlineData("raw-mixed", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: ref{origin u}/PinN{u}, w: uniq{u}/PinN{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // s-kw-v
    [InlineData("raw-uniq", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: uniq{origin u}/PinN{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // s-u-v: through no shared layer
    [InlineData("raw-result", "struct PinN {origin a}\n    internal var cel: raw/Cells{a}\nfunc p(k: ref{origin u}/PinN{u}) -> raw/(uniq/ref{u}/i32) => $abort(\"x\")\n", "")] // s-res-v: a raw result layer holds nothing (15.6.4)
    [InlineData("raw-pointee-type-argument", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nstruct PinB<T>\n    internal var cel: raw/Box2<T>{static}\nfunc pb<C>(k: ref{origin s}/(PinB<C>)) -> uniq{origin u}/ref{u}/i32 => $abort(\"x\")\n", "Unsupported_Kd ref{origin s}/(PinB<C>) <- ")] // pb (V by OwnedOrigins, O-888 B1): past cel C's Origins bound the path too, which G2404 does not read yet: the named Unsupported_Kd (O-889 (A'), PLAN G2415)
    [InlineData("raw-pointee-type-argument-plain", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nstruct PinB<T>\n    internal var cel: raw/Box2<T>{static}\nfunc pbi(k: ref{origin s}/(PinB<i32>)) -> uniq{origin u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{origin u}/ref{u}/i32 <- ref{origin s}/(PinB<i32>)")] // its twin: a Type argument holding no Origin, the bound {static} read
    [InlineData("raw-input-type-argument", "struct PinG<C>\n    internal var cel: raw/C\nstruct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nfunc pc2<C, D>(k: ref{origin u}/(PinG<C>), c: raw/Box2<D>{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "Unsupported_Kd raw/Box2<D>{u} <- ")] // pc2 (I): c's bound holds D's Origins, not read yet: Unsupported_Kd, not c lending through (O-889 (A'))
    [InlineData("raw-input-type-argument-alone", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nfunc pc3<D>(k: ref{origin u}/Cells{u}, c: raw/Box2<D>{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "Unsupported_Kd raw/Box2<D>{u} <- ")] // pc3 (I; UC on G2348): c's bound holds D's Origins, not read yet (O-889 (A'))
    [InlineData("raw-input-abstract", "func pc3d<D>(k: ref{origin u}/Cells{u}, c: raw/D) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin u}/Cells{u}")] // pc3d: c's bound OwnedOrigins(D) lasts no u (O-887 (B)); k lends past its shared layer
    [InlineData("raw-input-type-argument-plain", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nfunc pc3v(k: ref{origin u}/Cells{u}, c: raw/Box2<i64>{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // pc3v (V; UC on G2348): c lends through no shared layer, bound {u}
    [InlineData("raw-pointee-tuple", "struct PinTu<C>\n    internal var cel: raw/(C, i32)\nfunc pt<C>(k: ref{origin s}/(PinTu<C>), w: ref{origin u}/i32) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // pt (O-888): the bound OwnedOrigins(C) outlives only s
    [InlineData("raw-unsupported-unneeded", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nfunc po<D>(c: raw/Box2<D>{origin u}, w: uniq{u}/Cells{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // po: w lends through, so no judgment reads c's crossing (the code review's RA1)
    [InlineData("raw-unsupported-unneeded-sw", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nfunc po<D>(w: uniq{origin u}/Cells{u}, c: raw/Box2<D>{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // the other order
    [InlineData("raw-pointee-layer", "struct PinU<T> {origin a}\n    internal var cel: raw/uniq{a}/T\nfunc pu(w: uniq{origin u}/PinU<Cells{origin v}>{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // pu (RA2): a borrow-layer pointee is crossed; w's well-formedness makes v outlive u
    [InlineData("raw-pointee-layer-tuple", "struct PinU<T> {origin a}\n    internal var cel: raw/((uniq{a}/T), i32)\nfunc pu(w: uniq{origin u}/PinU<Cells{origin v}>{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // its Tuple control
    [InlineData("raw-pointee-static-argument", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nfunc pcs(k: ref{origin u}/Cells{u}, c: raw/Box2<ref{static}/i32>{u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "")] // pcs: a static Origin in a Type argument lasts every Origin
    [InlineData("raw-pointee-pair-owner", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nfunc pp<s/T, D>(k: ref{origin u}/Cells{u}, c: raw/s{u}/Box2<D>{u}) -> uniq{u}/ref{u}/i32\n    s is owner or uniq\n    return $abort(\"x\")\n", "Unsupported_Kd raw/s{u}/Box2<D>{u} <- ")] // pp (I; UC on dev): the owner case holds Box2<D> by value, its Origins unbound (the code review's RA3)
    [InlineData("raw-pointee-pair-borrow", "struct Box2<T> {origin a}\n    internal let item: T\n    internal let cellar: raw{own}/ref{a}/i32\n    internal let first: ref{a}/i32\nfunc pp<s/T, D>(k: ref{origin u}/Cells{u}, c: raw/s{u}/Box2<D>{u}) -> uniq{u}/ref{u}/i32\n    s is uniq\n    return $abort(\"x\")\n", "")] // pp-b: a borrow case only, its well-formedness bounds D
    [InlineData("raw-pointee-pair-unneeded", "unsafe func get<s/T>(p: raw/(s/T)) -> uniq{origin o}/(s/T)\n    unsafe\n        let a = (*p)@uniq\n        return a\n", "Unsupported_Kd raw/(s/T) <- ")] // g1997 p3-pairuniq (V): the owner case leaves T's carrier out of the crossing's bound, so p rests the position (O-889 (A'); V again with PLAN G2415)
    [InlineData("raw-pointee-past-shared", "struct Box3<T> {origin a}\n    internal let item: T\n    internal let r: ref{a}/Cells{a}\nfunc pq<D>(c: raw/Box3<D>{origin u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "Unsupported_Kd raw/Box3<D>{origin u} <- ")] // pq (I; accepted on dev): past the unwalked crossing r's shared layer lends Cells' cellar, so the crossing rests the position wherever no input lends it through (O-891 (a))
    [InlineData("raw-pointee-past-shared-phantom", "struct Box4<T> {origin a}\n    internal let r: ref{a}/Cells{a}\nfunc pq<D>(c: raw/Box4<D>{origin u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "Unsupported_Kd raw/Box4<D>{origin u} <- ")] // pq-p (I): pq with a phantom T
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
    [InlineData("pos-past-h", "func p(x: ref/Outer<(D12<i32>.Item, i32)>, k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{a}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/Outer<(D12<i32>.Item, i32)> <- ")] // w lends the result layer through no shared layer; named LIM loss (O-883 (1)): w.*'s walk examines x, not retained, past its shared layer (G2404, O-874's 15.6.4 sentence)
    [InlineData("pph-nox", "func p(k: ref{origin u}/Cells{origin a}, w: uniq{u}/uniq{a}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")]
    [InlineData("pph-nopos", "func p(x: ref/Outer<(D12<i32>.Item, i32)>, k: ref{origin u}/Cells{origin a}) -> i64 => $abort(\"x\")\n", "")] // no lending position: no premise, no lender
    [InlineData("pph-xonly", "func p(x: ref/Outer<(D12<i32>.Item, i32)>, w: uniq{origin u}/uniq{origin a}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/Outer<(D12<i32>.Item, i32)> <- ")] // named LIM loss (O-883 (1)), as pos-past-h
    [InlineData("pph-res-v", "func p(k: ref{origin u}/Cells{origin a}) -> ref{u}/Outer<(D12<i32>.Item, i32)> => $abort(\"x\")\n", "")] // the result's Own-root walk stops at its shared layer
    [InlineData("pph-life-i", "func p(x: ref/Outer<(D12<i32>.Item, i32)>, k: ref{origin u}/Cells{origin a}) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "TypeHeightLimit_Kd ref/Outer<(D12<i32>.Item, i32)> <-  | UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- ref{origin u}/Cells{origin a}")] // x is not retained, and examined past its shared layer for a raw layer (G2404; O-883 (1)'s named LIM)
    [InlineData("pph-nest-i", "struct Pin {origin a}\n    var cel: ref{a}/Cells{a}\nfunc p(x: ref{origin s}/Pin{origin u}) -> uniq{u}/ref{u}/i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd uniq{u}/ref{u}/i32 <- ref{origin s}/Pin{origin u}")] // a deeper shared layer that lasts u
    [InlineData("pph-stat-i", "struct Q\n    let h: ref{static}/Cells{static}\nfunc p(k: ref{origin s}/Q, z: ref{origin u}/ref{origin a}/i32) -> (uniq{u}/ref{a}/i32, ref{s}/Q) => $abort(\"x\")\n", "UnprovenConstraint_Kd (uniq{u}/ref{a}/i32, ref{s}/Q) <- ref{origin s}/Q")] // M's C1: tuple.1 retains k, whose static Field lends
    [InlineData("pph-need-i", "func p(k: ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a}) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "TypeHeightLimit_Kd ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a} <- ")] // k resumed past its layer: the part past H
    [InlineData("pph-need-v", "func p(k: ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a}, w: uniq{u}/uniq{a}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "TypeHeightLimit_Kd ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a} <- ")] // named LIM loss: w's inner layer needs k past H
    [InlineData("need-noown", "func p(k: ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a}, w: uniq{u}/uniq{a}/ref{a}/i32) => ()\n", "TypeHeightLimit_Kd ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a} <- ")] // named LIM loss, as pph-need-v
    [InlineData("need-noinner", "func p(k: ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a}, w: uniq{u}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n", "")] // pph-need-i's V twin: w lends the result layer
    [InlineData("pph-wr-lim", "func p(w: uniq{origin u}/Outer<(D12<i32>.Item, i32)>) => ()\n", "TypeHeightLimit_Kd uniq{origin u}/Outer<(D12<i32>.Item, i32)> <- ")] // named LIM loss: written storage past H
    [InlineData("c2-m", "func p(k: ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a}, c: ref{origin v}/Cells{origin b}) -> (uniq{u}/ref{a}/i32, uniq{v}/ref{b}/i32) => $abort(\"x\")\n", "TypeHeightLimit_Kd ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a} <-  | UnprovenConstraint_Kd (uniq{u}/ref{a}/i32, uniq{v}/ref{b}/i32) <- ref{origin v}/Cells{origin b}")] // M's C2 (r4-read §1): k's Undecided lender (u) rests position u alone; c lends position v past Cells' raw layer: judged
    [InlineData("c2-swap", "func p(k: ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a}, c: ref{origin v}/Cells{origin b}) -> (uniq{v}/ref{b}/i32, uniq{u}/ref{a}/i32) => $abort(\"x\")\n", "TypeHeightLimit_Kd ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a} <-  | UnprovenConstraint_Kd (uniq{v}/ref{b}/i32, uniq{u}/ref{a}/i32) <- ref{origin v}/Cells{origin b}")] // c2-m swapped: the order of the walks decides no rest
    [InlineData("q2-two", "func p(k: ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a}, c: ref{a}/Cells{a}, w: uniq{origin v}/uniq{a}/ref{a}/i32) -> uniq{a}/ref{a}/i32 => $abort(\"x\")\n", "TypeHeightLimit_Kd ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a} <-  | UnprovenConstraint_Kd uniq{origin v}/uniq{a}/ref{a}/i32 <- ref{a}/Cells{a} | UnprovenConstraint_Kd uniq{a}/ref{a}/i32 <- ref{a}/Cells{a}")] // the result layer and w.* are one judgment: k's Undecided (u) lasts neither a, c lends both
    public void APartPastTheHeightLimitIsWalkedOnlyWhereAJudgmentNeedsIt(string form, string declaration, string record)
        => Assert.Equal((form, record), (form, SharedLendingRecords(Cellar + PastH + declaration)));

    // R4.3's memo: a warm pass reads the fact's Limit and fails its site again, so the record stays.
    [Theory]
    [InlineData("pph-need-i", "func p(k: ref{origin u}/Two<(D12<i32>.Item, i32)>{origin a}) -> uniq{u}/ref{a}/i32 => $abort(\"x\")\n")]
    [InlineData("pph-wr-lim", "func p(w: uniq{origin u}/Outer<(D12<i32>.Item, i32)>) => ()\n")]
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
    [InlineData("ref", "func stash(k: ref/Cells{origin a}, v: ref{a}/i32)\n    let r = k.slot()\n    r@follow = v\n")]
    [InlineData("rc", "func g() -> i32\n    let z: i32 = 1\n    var o = Cells.init(z@ref)@rc\n    do\n        var x: i32 = 7\n        let c = Kimi.Intrinsics.clone(o@ref)\n        let r = c.slot()\n        r@follow = x@ref\n    return 0\n")]
    public void ARegistryThatLendsItsCellarThroughASharedSelfIsRefused(string form, string caller)
        => Assert.Equal((form, "UnprovenConstraint_Kd uniq{self}/ref{self.a}/i32 <- ref/Self"), (form, SharedLendingRecords(Cellar.Replace("        self.first = first\n", "        self.first = first\n" + Reg, StringComparison.Ordinal) + caller)));

    // Design-r2 2.4 (O-846 (R)'s message): the record names the Origin through which the referent's OwnedOrigins member is not static, from
    // the proof's own work.
    [Fact]
    public void TheLendingRecordNamesTheOriginThatIsNotStatic()
    {
        var c = MinimalEmissionTest.Analyze(Cellar.Replace("        self.first = first\n", "        self.first = first\n" + Reg, StringComparison.Ordinal) + "public func main() => ()\n");
        var record = Assert.Single(CompilationTestHelper.BindingErrors(c));
        Assert.Equal("Exclusive lending through shared access requires an Owned referent (SPEC 15.5, 15.2.3); input 1 may lend this exclusive layer only past a shared layer, and ref{self.a}/i32 names the Origin self.a, which is not static", record.Note);
    }

    // PLAN G2519 (SPEC 15.5 with 15.3.6's meet): a layer bounded by a meet lasts a position where each part does, though the walk interns the
    // meet after the position's closure (OriginPremiseClosure.Outlives): k's path through h lasts u, so k may lend the slot of Q0's cellar.
    // Accepted before at each `-i` row but sigcl-i, whose clause names the meet first (two spellings, one verdict); m-two-i and m-two-rev-i
    // are one meet asked at two positions in either order, and their `-v` twins state one part only (15.5 ¶4).
    [Theory]
    [InlineData("fld-i", MeetQm + MeetP + "    origin k1X outlives u\n    origin k1Y outlives u\n", MeetRecord)]
    [InlineData("sigcl-i", MeetQm + MeetP + "    origin (k1X and k1Y) outlives u\n", MeetRecord)]
    [InlineData("fld-v", MeetQm + MeetP + "    origin k1X outlives u\n", "")]
    [InlineData("nest-i", "struct R0 {origin m}\n    internal let h: ref{m}/Q0\nstruct Qm {origin x, origin y}\n    internal let r: R0{x and y}\n" + MeetP + "    origin k1X outlives u\n    origin k1Y outlives u\n", MeetRecord)]
    [InlineData("raw-i", "struct Q1 {origin b}\n    internal let cellar: raw{own}/ref{b}/i32\n    internal let f: ref{b}/i32\nstruct Qm {origin x, origin y}\n    internal let h: raw/Q1{x and y}\n" + MeetP + "    origin k1X outlives u\n    origin k1Y outlives u\n", MeetRecord)]
    [InlineData("wr-i", MeetQm + "func p(k: ref{origin c}/Qm{x: origin k1X, y: origin k1Y}, z: ref{origin u}/ref{origin a}/i32, o: uniq{origin v}/Option<uniq{u}/ref{a}/i32>) -> ()\n    origin k1X outlives u\n    origin k1Y outlives u\n", "UnprovenConstraint_Kd uniq{origin v}/Option<uniq{u}/ref{a}/i32> <- ref{origin c}/Qm{x: origin k1X, y: origin k1Y}")]
    [InlineData("ofld-i", "struct Sl {origin a, origin s}\n    internal var p: uniq{s}/ref{a}/i32\n" + MeetQm + "func p(k: ref{origin c}/Qm{x: origin k1X, y: origin k1Y}, o: uniq{origin v}/Sl{s: origin s1}) -> ()\n    origin k1X outlives s1\n    origin k1Y outlives s1\n", "UnprovenConstraint_Kd uniq{origin v}/Sl{s: origin s1} <- ref{origin c}/Qm{x: origin k1X, y: origin k1Y}")]
    [InlineData("three-i", "struct Qm {origin x, origin y, origin z}\n    internal let h: ref{x and y and z}/Q0\n" + MeetThree + "    origin k1X outlives u\n    origin k1Y outlives u\n    origin k1Z outlives u\n", "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- ref{origin c}/Qm{x: origin k1X, y: origin k1Y, z: origin k1Z}")]
    [InlineData("three-v", "struct Qm {origin x, origin y, origin z}\n    internal let h: ref{x and y and z}/Q0\n" + MeetThree + "    origin k1X outlives u\n    origin k1Y outlives u\n", "")]
    [InlineData("relf-i", MeetQm + MeetP + "    origin k1X outlives k1Y\n    origin k1Y outlives u\n", MeetRecord)]
    [InlineData("relf-v", MeetQm + MeetP + "    origin k1X outlives k1Y\n    origin k1X outlives u\n", "")]
    [InlineData("rels-v", "struct Qm {origin x, origin y}\n    internal let h: ref{x and y}/Q0\n    origin x outlives y\n" + MeetP + "    origin k1X outlives u\n", "")]
    [InlineData("m-two-i", MeetQm + MeetTwo + "    origin k1X outlives u\n    origin k1Y outlives u\n    origin k1X outlives w\n", MeetRecord)]
    [InlineData("m-two-rev-i", MeetQm + MeetTwo + "    origin k1X outlives u\n    origin k1X outlives w\n    origin k1Y outlives w\n", "UnprovenConstraint_Kd uniq{origin v}/Option<uniq{origin w}/ref{a}/i32> <- ref{origin c}/Qm{x: origin k1X, y: origin k1Y}")]
    [InlineData("m-two-v", MeetQm + MeetTwo + "    origin k1X outlives u\n    origin k1X outlives w\n", "")]
    [InlineData("m-clo-i", MeetQm + MeetClosure + "    origin k1Y outlives u\n" + MeetClosureBody, "UnprovenConstraint_Kd uniq{u}/ref{a}/i32 <- func [k] (z2: ref{u}/ref{a}/i32) -> uniq{u}/ref{a}/i32 => $abort(\"x\")")]
    [InlineData("m-clo-v", MeetQm + MeetClosure + MeetClosureBody, "")]
    [InlineData("m-pmeet2-i", MeetQm + MeetPMeet + "    origin k1Y outlives w\n", "UnprovenConstraint_Kd uniq{u and w}/ref{a}/i32 <- ref{origin c}/Qm{x: origin k1X, y: origin k1Y}")]
    [InlineData("m-pmeet2-v", MeetQm + MeetPMeet, "")]
    public void AMeetBoundingALendingPathLastsAPositionWhereEachPartDoes(string form, string declaration, string record)
        => Assert.Equal((form, record), (form, SharedLendingRecords("struct Q0\n    internal let cellar: raw{own}/ref{static}/i32\n" + declaration + "    return $abort(\"x\")\n")));

    // Binding's Errors of a program: each code, the text it is at and its related input's text.
    private static string SharedLendingRecords(string declarations)
    {
        var program = declarations + "public func main() => ()\n";
        var c = MinimalEmissionTest.Analyze(program);
        return string.Join(" | ", CompilationTestHelper.BindingErrors(c).Where(static x => x.Severity == DiagnosticSeverity.Error)
            .Select(x => $"{x.Code} {x.Text} <- {string.Join(", ", (x.Related ?? []).Where(static r => r.Role == "input").Select(r => program.Substring(r.Span!.Value.Start, r.Span.Value.Length)))}"));
    }
}
