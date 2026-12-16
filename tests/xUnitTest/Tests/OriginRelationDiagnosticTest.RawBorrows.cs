// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.6.5, 5.2.2 (PLAN G1997; DECISIONS R7-M312): the Origin of a raw Place's borrow is an inner node of its body's chains. The
// premises prove it above every Origin of the body, an exclusive one's but `static` (R7-M300), not the Origins that the body's own
// relations put above it, so `x -> u -> t` is judged between x and t. Programs of `artifacts/units/g1997/`, labelled from SPEC before the runs (coverage.md).
public partial class OriginRelationDiagnosticTest
{
    private const string RawHead = "func f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref/i32 during t\n";
    private const string RawMeetHead = "func f(x: ref/i32, a: ref/i32, t: ref/i32, p: raw/i32) -> ref/i32 during t\n    origin a outlives t\n";
    private const string RawHeld = "    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n";
    private const string RawMeet = "    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during (u and a) = x\n";
    private const string RawPair = "    unsafe\n        let a1 = (*p)@ref\n        let a2 = (*p)@ref\n        var r1: ref/i32 during a1 = a1@follow@ref\n        var r2: ref/i32 during a2 = a2@follow@ref\n";
    private const string RawMaker = "func id(v: ref/i32 during k) -> ref/i32 during k => v\nfunc mk<T>(v: ref/T during k) -> ((ref/i32 during k) -> ref/i32 during k) => id\n";

    // Each program relates x and t through a raw borrow alone, so x may be a caller's own local: an error, and valid with `premise`. The
    // borrow's two modes (c1), a Place below the pointer (pay, slot), a pointer in a Field (with), a pair layer (pair2), two raw borrows
    // in a row, a Reborrow, the value forms (store, arr, opt, ifx, jk4, meth), no written relation over the borrow (fnc6) and no local of it
    // (fnc9), a call that relates two borrows (eqcall, gen2), a join that decides their common Type itself (joinuniq; jcall and jtuple, a
    // source that waited: the premises prove two shared raw borrows equal, and the join's fit leaves the relation; joinuniq-u, two exclusive
    // ones, whose meet is the joined Type), a use before the bound (late), `static` at the end, a meet with the borrow
    // (m1, m1a, keepm), and the borrow itself leaving while x stays (keepc, keepm; keepcvar, its `var` twin).
    [Theory]
    [InlineData("c1-r", RawHead + RawHeld + "        return m\n", "x outlives t", "UnprovenOriginRelation@5:16")]
    [InlineData("c1-u", RawHead + "    unsafe\n        let u = (*p)@uniq\n        let m: ref/i32 during u = x\n        return m\n", "x outlives t", "UnprovenOriginRelation@5:16")]
    [InlineData("two2", RawHead + RawHeld + "        let w = (*p)@ref\n        let n: ref/i32 during w = m\n        return n\n", "x outlives t", "UnprovenOriginRelation@7:16")]
    [InlineData("child", RawHead + "    unsafe\n        let u = (*p)@ref\n        let w = u@follow@ref\n        let m: ref/i32 during w = x\n        return m\n", "x outlives t", "UnprovenOriginRelation@6:16")]
    [InlineData("pay", "struct Item\n    public var n: i32\n    public init() => self.n = 1\nstruct Box\n    public var b: obj/Item\n    public init(b: obj/Item) => self.b = b@move\nfunc f(x: ref/i32, t: ref/i32, p: raw/Box) -> ref/i32 during t\n    unsafe\n        let u = (*p).b.n@ref\n        let m: ref/i32 during u = x\n        return m\n", "x outlives t", "UnprovenOriginRelation@11:16")]
    [InlineData("slot", "func f(x: ref/i32, t: ref/i32, p: raw/(i32, i32)) -> ref/i32 during t\n    unsafe\n        let u = (*p).1@ref\n        let n: (ref/i32 during u, ref/i32 during t) = (x, t)\n        return n.0\n", "x outlives t", "UnprovenOriginRelation@5:16")]
    [InlineData("with", "struct Buf\n    public let p: raw/i32\n    public init(p: raw/i32) => self.p = p\nfunc f(x: ref/i32, s: ref/Buf) -> ref/i32 during s\n    unsafe\n        let u = (*s.p)@ref\n        let m: ref/i32 during u = x\n        return m\n", "x outlives s", "UnprovenOriginRelation@8:16")]
    // pair2 (o757 rulings 9.2, 10.3, 12.3; PLAN G2134): mk's `ref/T during k` also relates T's owned atom, `the omitted Origin of s/T
    // outlives t`, which nothing proves: a genuine record at c(x) beside x's, kept by the premise twin (pair2-v is I), and 8:18 the counted
    // record at x (ruling 12.3: counted, its producer O-747's reader).
    [InlineData("pair2", RawMaker + "func f<s/T>(x: ref/i32, t: ref/i32, p: raw/T) -> ref/i32 during t\n    s is ref or uniq\n    unsafe\n        let u = (*p)@s\n        let c = mk(u@follow@ref)\n        return c(x)\n", "x outlives t", "UnprovenOriginRelation@8:16 UnprovenOriginRelation@8:16 UnprovenOriginRelation@8:18", "UnprovenOriginRelation@9:16")]
    [InlineData("store", "func f(x: ref/i32, target: uniq/(ref/i32 during t), p: raw/i32)\n" + RawHeld + "        target@follow = m\n", "x outlives t", "UnprovenOriginRelation@5:25")]
    [InlineData("arr", RawHead + RawHeld + "        let q: [1 of ref/i32 during t] = [m]\n        return q[0]\n", "x outlives t", "UnprovenOriginRelation@5:43")]
    [InlineData("opt", "func f(x: ref/i32, t: ref/i32, p: raw/i32) -> Option<ref/i32 during t>\n" + RawHeld + "        return .Some(m)\n", "x outlives t", "UnprovenOriginRelation@5:22")]
    [InlineData("ifx", RawHead + RawHeld + "        return if t@follow > 0 => m else => t\n", "x outlives t", "UnprovenOriginRelation@5:35")]
    [InlineData("jk4", "struct K {s}\n    let k: (ref/i32 during s) -> ()\n    public init(k: (ref/i32 during s) -> ()) => self.k = k@move\n    public func put(self: ref/Self, v: ref/i32 during s) => (self.k)(v)\nfunc f(x: ref/i32, t: ref/i32, p: raw/i32, kx: K during x, kt: K during t)\n    unsafe\n        let u = (*p)@ref\n        let a: K during u = kx@move\n        let r: K during u = if t@follow > 0 => a@move else => kt@move\n        r.put(x)\n", "x outlives t", "UnprovenOriginRelation@9:63")]
    [InlineData("meth", "struct CellM {o}\n    var v: ref/i32 during o\n    public init(v: ref/i32 during o) => self.v = v\n    public func set(self: uniq/Self, v: ref/i32 during o) => self.v = v\n    public func get(self: ref/Self) -> ref/i32 during o => self.v\n" + RawHead + "    unsafe\n        let u = (*p)@ref\n        var c: CellM during u = CellM.init(v: u@follow@ref)\n        c.set(x)\n        return c.get()\n", "x outlives t", "UnprovenOriginRelation@11:16")]
    [InlineData("fnc6", RawMaker + RawHead + "    unsafe\n        let u = (*p)@ref\n        let c = mk(u@follow@ref)\n        return c(x)\n", "x outlives t", "UnprovenOriginRelation@7:16")]
    [InlineData("fnc9", RawMaker + RawHead + "    unsafe\n        return mk((*p)@ref@follow@ref)(x)\n", "x outlives t", "UnprovenOriginRelation@5:16")]
    [InlineData("eqcall", "func exch(a: uniq/(ref/i32 during k), b: uniq/(ref/i32 during k))\n    let h = a@follow\n    a@follow = b@follow\n    b@follow = h\n" + RawHead + "    unsafe\n        let a1 = (*p)@ref\n        let a2 = (*p)@ref\n        var r1: ref/i32 during a1 = x\n        var r2: ref/i32 during a2 = a2@follow@ref\n        exch(r1@uniq, r2@uniq)\n        return r2\n", "x outlives t", "UnprovenOriginRelation@12:16")]
    [InlineData("gen2", "func same<T>(a: T, b: T) -> T => b@move\n" + RawHead + "    unsafe\n        let a1 = (*p)@ref\n        let a2 = (*p)@ref\n        let m: ref/i32 during a1 = x\n        let j = same(a2@follow@ref, m)\n        return j\n", "x outlives t", "UnprovenOriginRelation@8:16")]
    [InlineData("joinuniq", RawHead + RawPair + "        let j = if t@follow > 0 => r1@uniq else => r2@uniq\n        j@follow = x\n        return r2\n", "x outlives t", "UnprovenOriginRelation@8:20 UnprovenOriginRelation@9:16")]
    [InlineData("joinuniq-u", RawHead + "    unsafe\n        let a1 = (*p)@uniq\n        let a2 = (*p)@uniq\n        var r1: ref/i32 during a1 = a1@follow@ref\n        var r2: ref/i32 during a2 = a2@follow@ref\n        let j = if t@follow > 0 => r1@uniq else => r2@uniq\n        j@follow = x\n        return r2\n", "x outlives t", "UnprovenOriginRelation@8:20 UnprovenOriginRelation@9:16")]
    [InlineData("jcall", "func same<T>(a: T) -> T => a@move\n" + RawHead + RawPair + "        let j = if t@follow > 0 => r1@uniq else => same(r2@uniq)\n        j@follow = x\n        return r2\n", "x outlives t", "UnprovenOriginRelation@9:20 UnprovenOriginRelation@10:16")]
    [InlineData("jtuple", RawHead + RawPair + "        let j = if t@follow > 0 => (r1@uniq, 1) else => (r2@uniq, 2)\n        j.0@follow = x\n        return r2\n", "x outlives t", "UnprovenOriginRelation@8:22 UnprovenOriginRelation@9:16")]
    [InlineData("late", RawHead + "    unsafe\n        let u = (*p)@ref\n        var w: ref/i32 during t = t\n        var k: ref/i32 during u = u@follow@ref\n        var i = 0\n        while i < 2\n            w = k\n            k = x\n            i += 1\n        return w\n", "x outlives t", "UnprovenOriginRelation@8:17")]
    [InlineData("anystat", "func f(x: ref/i32, p: raw/i32) -> ref/i32 during static\n" + RawHeld + "        return m\n", "x outlives static", "UnprovenOriginRelation@5:16")]
    [InlineData("m1", RawMeetHead + RawMeet + "        return m\n", "x outlives t", "UnprovenOriginRelation@5:43 UnprovenOriginRelation@6:16")]
    [InlineData("m1a", RawMeetHead + RawMeet + "        return m\n", "x outlives a", "UnprovenOriginRelation@5:43 UnprovenOriginRelation@6:16")]
    [InlineData("keepc", RawHead + "    unsafe\n        let u = (*p)@uniq\n        let m: ref/i32 during u = x\n        let k = m@follow\n        return u@follow@ref\n", "x outlives t", "UnprovenOriginRelation@6:16")]
    [InlineData("keepcvar", RawHead + "    unsafe\n        var u = (*p)@uniq\n        let m: ref/i32 during u = x\n        let k = m@follow\n        return u@follow@ref\n", "x outlives t", "UnprovenOriginRelation@6:16")]
    [InlineData("keepm", RawMeetHead + "    unsafe\n        let u = (*p)@uniq\n        let m: ref/i32 during (u and a) = x\n        let k = m@follow\n        return u@follow@ref\n", "x outlives t", "UnprovenOriginRelation@5:43")]
    public void AChainThroughARawBorrowIsJudgedBetweenItsEnds(string form, string program, string premise, string records, string twinRecords = "")
        => AssertTwins(form, program, premise, records, twinRecords);

    // SPEC 15.8.2 (PLAN G1997): a Closure's result held during a raw borrow of its body. A written one ends the chain in the body (cin2,
    // cc1); an inferred one leaves the borrow out and takes the sources that the body's relations put above it, so x leaves by its own
    // Origin, an error where the caller asks more of it: alone (cinf2), during `static` (cinfs), in an Option (cinfopt2), as one of two
    // sources (cpub), through a Closure inside the Closure (cc2) and one that captures the value (cc3; cc4 in the declaring body). In a meet
    // with the borrow the result is t alone, and x is asked against it in the Closure's body, also where the caller only reads the result
    // (cinfm, cinfmr). A local of the Closure's body held there is Refuted at the return (cown, below).
    [Theory]
    [InlineData("cin2", RawHead + "    let g = func [x, p] () -> ref/i32 during t\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during u = x\n            return m\n    return g()\n", "x outlives t", "UnprovenOriginRelation@6:20")]
    [InlineData("cc1", RawHead + "    let g = func [x, p] () -> ref/i32 during t\n        let h = func [x, p] () -> ref/i32 during t\n            unsafe\n                let u = (*p)@ref\n                let m: ref/i32 during u = x\n                return m\n        return h()\n    return g()\n", "x outlives t", "UnprovenOriginRelation@7:24")]
    [InlineData("cinf2", RawHead + "    let g = func [x, p] ()\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during u = x\n            return m\n    return g()\n", "x outlives t", "UnprovenOriginRelation@7:12")]
    [InlineData("cinfs", "func f(x: ref/i32, p: raw/i32)\n    let g = func [x, p] ()\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during u = x\n            return m\n    let r: ref/i32 during static = g()\n", "x outlives static", "UnprovenOriginRelation@7:36")]
    [InlineData("cinfm", RawHead + "    let g = func [x, t, p] ()\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during (u and t) = x\n            return m\n    return g()\n", "x outlives t", "UnprovenOriginRelation@5:47 UnprovenOriginRelation@6:20")]
    [InlineData("cinfmr", "func f(x: ref/i32, t: ref/i32, p: raw/i32) -> i32\n    let g = func [x, t, p] ()\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during (u and t) = x\n            return m\n    let r = g()\n    return r@follow\n", "x outlives t", "UnprovenOriginRelation@5:47 UnprovenOriginRelation@6:20")]
    [InlineData("cinfopt2", RawHead + "    let g = func [x, p] ()\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during u = x\n            return Option.Some(m)\n    match g()\n        .Some(let v) => return v\n        .None => return t\n", "x outlives t", "UnprovenOriginRelation@8:32")]
    [InlineData("cpub", "func f(x: ref/i32, z: ref/i32, t: ref/i32, p: raw/i32, k: bool) -> ref/i32 during t\n    origin x outlives t\n    let g = func [x, z, p, k] ()\n        unsafe\n            let u = (*p)@ref\n            var m: ref/i32 during u = x\n            if k => m = z\n            return m\n    return g()\n", "z outlives t", "UnprovenOriginRelation@9:12")]
    [InlineData("cc2", RawHead + "    let g = func [x, p] ()\n        let h = func [x, p] ()\n            unsafe\n                let u = (*p)@ref\n                let m: ref/i32 during u = x\n                return m\n        return h()\n    return g()\n", "x outlives t", "UnprovenOriginRelation@9:12")]
    [InlineData("cc3", RawHead + "    let g = func [x, p] ()\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during u = x\n            let h = func [m] () => m\n            return h()\n    return g()\n", "x outlives t", "UnprovenOriginRelation@8:12")]
    [InlineData("cc4", RawHead + "    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        let g = func [m] () => m\n        let h = func [g@move] () => g()\n        return h()\n", "x outlives t", "UnprovenOriginRelation@7:16")]
    public void AClosuresResultTakesTheSourcesOfItsRawBorrow(string form, string program, string premise, string records)
        => AssertTwins(form, program, premise, records, string.Empty);

    // SPEC 7.7.4, 15.2.3, 15.6.5: a literal that captures a raw borrow, or a value held during one, is erased by the body that formed the borrow
    // (PLAN G2245), which reads the borrow by its sources once it is bound (here x, a later store's included; borrow: u, with m's source), as
    // it does where the Closure is held in a local first. For a time: the owner's O-822 (B) makes such a Closure not Owned in either spelling,
    // and PLAN G2266 (with G2267) turns the accepted rows of this member and the next to errors.
    [Theory]
    [InlineData("let", "func f(x: ref/i32, p: raw/i32) -> () -> i32\n" + RawHeld + "        let h: () -> i32 = func [m] () => m@follow\n        return h@move\n", "UnprovenConstraint@5:28")]
    [InlineData("return", "func f(x: ref/i32, p: raw/i32) -> () -> i32\n" + RawHeld + "        return func [m] () => m@follow\n", "UnprovenConstraint@5:16")]
    [InlineData("argument", "func take<T>(t: T, g: (T) -> i32) -> i32 => 0\nfunc f(x: ref/i32, p: raw/i32) -> i32\n" + RawHeld + "        return take(1, func [m] (n) => m@follow)\n", "UnprovenConstraint@6:24")]
    [InlineData("later", "func f(x: ref/i32, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        var m: ref/i32 during u = u@follow@ref\n        let h: () -> i32 = func [m] () => m@follow\n        m = x\n        return h@move\n", "UnprovenConstraint@5:28")]
    [InlineData("borrow", "func f(x: ref/i32, p: raw/i32) -> () -> i32\n" + RawHeld + "        let h: () -> i32 = func [u] () => u@follow\n        return h@move\n", "UnprovenConstraint@5:28")]
    [InlineData("borrow and value", "func f(x: ref/i32, p: raw/i32) -> () -> i32\n" + RawHeld + "        let h: () -> i32 = func [u, m] () => u@follow + m@follow\n        return h@move\n", "UnprovenConstraint@5:28")]
    public void AnErasureReadsARawBorrowByItsSources(string form, string program, string records)
        => AssertTwins(form, program, "x outlives static", records, string.Empty);

    // A borrow without a source is Owned; one above which a local's own borrow stands is never `static`.
    [Theory]
    [InlineData("let", "func f(p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let h: () -> i32 = func [u] () => u@follow\n        return h@move\n", "")]
    [InlineData("argument", "func take(g: () -> i32) -> i32 => 0\nfunc f(p: raw/i32) -> i32\n    unsafe\n        let u = (*p)@ref\n        return take(func [u] () => u@follow)\n", "")]
    [InlineData("local", "func f(p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let own: i32 = 7\n        let m: ref/i32 during u = own@ref\n        let h: () -> i32 = func [u] () => u@follow\n        return h@move\n", "UnsatisfiedConstraint@6:28")]
    [InlineData("local and value", "func f(p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let own: i32 = 7\n        let m: ref/i32 during u = own@ref\n        let h: () -> i32 = func [u, m] () => u@follow + m@follow\n        return h@move\n", "UnsatisfiedConstraint@6:28")]
    public void AnErasureOverARawBorrowIsOwnedWithoutASource(string form, string program, string records) => AssertPositions(form, program, records);

    // The same chain where its end asks nothing: the meet is never returned (nr), a local's own borrow held there (locn); returned, the
    // local's borrow is Refuted at both relations (loc), and at the return of a Closure's inferred result (cown). A join of two locals'
    // borrows has one record for each (jloc). An exclusive borrow is Refuted at `static` alone, so a chain through it there has that record
    // (st1-v, x outlives static) and x's own beside it (st1-i): two independent failures.
    [Theory]
    [InlineData("nr", RawMeetHead + RawMeet + "        return t\n", "")]
    [InlineData("locn", RawMeetHead + "    unsafe\n        let u = (*p)@ref\n        let own: i32 = 7\n        let m: ref/i32 during (u and a) = own@ref\n        return t\n", "")]
    [InlineData("loc", RawMeetHead + "    unsafe\n        let u = (*p)@ref\n        let own: i32 = 7\n        let m: ref/i32 during (u and a) = own@ref\n        return m\n", "UnsatisfiedOriginRelation@6:43 UnsatisfiedOriginRelation@7:16")]
    [InlineData("st1-i", "func f(x: ref/i32, p: raw/i32) -> ref/i32 during static\n    unsafe\n        let u = (*p)@uniq\n        let m: ref/i32 during u = x\n        return m\n", "UnprovenOriginRelation@5:16 UnsatisfiedOriginRelation@5:16")]
    [InlineData("st1-v", "func f(x: ref/i32, p: raw/i32) -> ref/i32 during static\n    origin x outlives static\n    unsafe\n        let u = (*p)@uniq\n        let m: ref/i32 during u = x\n        return m\n", "UnsatisfiedOriginRelation@6:16")]
    [InlineData("jloc", "func f(t: ref/i32) -> ref/i32 during t\n    var a: i32 = 1\n    var b: i32 = 2\n    var r1 = a@ref\n    var r2 = b@ref\n    let j = if t@follow > 0 => r1@uniq else => r2@uniq\n    j@follow = t\n    return r2\n", "UnsatisfiedOriginRelation@8:12 UnsatisfiedOriginRelation@8:12")]
    [InlineData("cown", "func f(t: ref/i32, p: raw/i32) -> ref/i32 during t\n    let g = func [p] ()\n        let own: i32 = 7\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during u = own@ref\n            return m\n    return g()\n", "UnsatisfiedOriginRelation@7:20")]
    public void ARawBorrowsChainEndsOnlyWhereItLeads(string form, string program, string records)
        => AssertPositions(form, program, records);

    // `program`'s records, and none where its f states `premise`.
    // The program's records, and its twin's with `premise` (its records `twinRecords`; none for a valid twin).
    private static void AssertTwins(string form, string program, string premise, string records, string twinRecords)
    {
        AssertPositions(form, program, records);
        var body = program.IndexOf('\n', program.IndexOf("func f", StringComparison.Ordinal)) + 1;
        AssertPositions($"{form} with {premise}", program.Insert(body, $"    origin {premise}\n"), twinRecords);
    }
}
