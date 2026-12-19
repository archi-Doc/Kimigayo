// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// SPEC 15.3.5: Kimi.Loan<T> is a zero-sized struct over a complete ref, uniq, objref or objuniq borrow Type. A Loan<T> Field is
// analyzed as storing a T, so the slot it uses takes its variance from it and is not a Phantom Origin; it is Copy exactly
// when T is Copy, has no address and grants no access.
public class LoanFieldTest
{
    private const string Shared = "struct View {source}\n    Self is Copy\n    let loan: Loan<ref/i32 during source>\n    public init(target: ref/i32 during source) => self.loan = Loan<ref/i32 during source>.init(target)\n";

    private const string Exclusive = "struct View {source}\n    let loan: Loan<uniq/i32 during source>\n    public init(target: uniq/i32 during source) => self.loan = Loan<uniq/i32 during source>.init(target@move)\n";

    private const string Phantom = "struct View {source}\n    Self is Copy\n    let length: isize\n    public init(target: ref/i32 during source) => self.length = 0\n";

    // A holder of a raw pointer into what its Loan Field names, which lends a Type that no Type of the holder shows (PLAN G2594).
    private const string Window = "func inspect<T>(value: ref/T) => ()\nfunc consume<T>(value: T) => ()\nstruct Key\n    internal let p: raw/(Array<i64>)\n    public init() => self.p = null\n" +
        "struct Window {a}\n    internal let at: raw/(Array<i64>)\n    internal let loan: Loan<uniq/Key during a>\n" +
        "    public init(x: uniq/Key during a)\n        self.at = x@follow.p\n        self.loan = Loan.init(x)\n" +
        "    public func items(self: uniq/Self) -> uniq/Array<i64> during self\n        unsafe => return (*self.at)@uniq\n" +
        "    public func take(self: ref/Self) -> uniq/Array<i64> during self\n        unsafe => return (*self.at)@uniq\n" +
        "    public func takeOwn(self: ref/Self) -> uniq/Array<i64> during self.a\n        unsafe => return (*self.at)@uniq\n";

    // A holder that a generic callee sees only by its Contract, which lends what its Window does (PLAN G2636).
    private const string Own = "contract Lends\n    func lend(self: ref/Self) -> uniq/Array<i64> during self\nstruct Own {a}\n    Self is Lends\n    internal let w: Window during a\n" +
        "    public init(w: Window during a) => self.w = w@move\n    public func lend(self: ref/Self) -> uniq/Array<i64> during self => self.w.take()\n";

    private const string NextItems = " -> uniq/Array<i64> during t\n    match it.next()\n        .Some(let x) => return x";

    private const string TakeOut = "func takeOut(o: uniq/Option<uniq/(Window during a) during t> during u) -> uniq/Array<i64> during t\n" +
        "    match Kimi.Intrinsics.exchange(o, with: .None)\n        .Some(let x) => return x@move.items()\n        .None => $abort(\"x\")\n";

    private const string UniqSlotSharedK = PairAnnotationBindingTest.HolderOwnerUniq + "func make(r: uniq/i32, k: ref/i32) -> Holder<uniq/i32 during r> during k => $abort(\"x\")\nfunc use(h: ref/Holder<uniq/i32 during q>) => ()\n";

    [Theory]
    [InlineData("Loan<i32>")]
    [InlineData("Loan<raw/i32>")]
    [InlineData("Loan<string>")]
    [InlineData("Loan<Option<ref/i32 during source>>")]
    public void OnlyABorrowTypeFormsALoan(string type)
    {
        var source = "struct Holder {source}\n    let loan: " + type + "\n    let target: ref/i32 during source\npublic func main() => ()\n";
        var diagnostic = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.InvalidTypeFormation_Kd), diagnostic.Code);
        Assert.Equal(type, source.Substring(diagnostic.Span!.Value.Start, diagnostic.Span.Value.Length));
        Assert.Contains("complete ref, uniq, objref or objuniq borrow Type", diagnostic.Note);
    }

    [Theory]
    [InlineData("Loan<ref/i32 during source>")]
    [InlineData("Loan<uniq/i32 during source>")]
    [InlineData("Loan<uniq/(i32, i64) during source>")]
    public void ABorrowTypeFormsALoan(string type)
        => Assert.Empty(DiagnosticCorpus.Check("struct Holder {source}\n    let loan: " + type + "\npublic func main() => ()\n").Diagnostics);

    // SPEC 15.3.5 with 10.8.1, 8.1.2, 8.3.4 (PLAN G1831, G1830): every formation of a Loan is over a borrow Type: an inferred construction's
    // Type as a written occurrence, and a pair layer in each case its binder admits.
    [Theory]
    [InlineData("public func main()\n    let l = Loan.init(5)\n", "Loan.init(5)")]
    [InlineData("public func main()\n    let x = 5\n    let l = Loan.init(x@ref)\n", null)]
    [InlineData("func keep<s/T>(x: s/T)\n    s is ref or uniq\n    let l = Loan.init(x@move)\npublic func main() => ()\n", null)]
    [InlineData("func keep<s/T>(x: s/T)\n    s is ref or owner\n    let l = Loan.init(x@move)\npublic func main() => ()\n", "Loan.init(x@move)")]
    [InlineData("struct Holder<s/T> {a}\n    s is ref or uniq\n    let loan: Loan<s/T during a>\npublic func main() => ()\n", null)]
    [InlineData("struct Holder<s/T> {a}\n    s is ref or owner\n    let loan: Loan<s/T during a>\npublic func main() => ()\n", "Loan<s/T during a>")]
    public void EveryFormationOfALoanIsOverABorrowType(string source, string? site)
    {
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics;
        if (site is null)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(nameof(DiagnosticCode.InvalidTypeFormation_Kd), diagnostic.Code);
        Assert.Equal(site, source.Substring(diagnostic.Span!.Value.Start, diagnostic.Span.Value.Length));
        Assert.Contains("complete ref, uniq, objref or objuniq borrow Type", diagnostic.Note);
    }

    // SPEC 15.3.5, 23.1.2: each occurrence's formation is its own requirement, so two Loan Fields over no borrow Type are two records, each
    // at its occurrence with the formation condition.
    [Fact]
    public void EachLoanOccurrenceIsItsOwnRecord()
    {
        var source = "struct Holder {source}\n    let a: Loan<i32>\n    let b: Loan<string>\n    let target: ref/i32 during source\npublic func main() => ()\n";
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(["Loan<i32>", "Loan<string>"], diagnostics.Select(x => source.Substring(x.Span!.Value.Start, x.Span.Value.Length)));
        Assert.All(diagnostics, static x => Assert.Equal(nameof(DiagnosticCode.InvalidTypeFormation_Kd), x.Code));
        Assert.All(diagnostics, static x => Assert.Contains("complete ref, uniq, objref or objuniq borrow Type", x.Note));
    }

    // R8-A1d: Loan's parameterless constructor is internal to the Kimi Kotonoha: a user's call selects nothing.
    [Fact]
    public void AUserFormsNoLoanFromNothing()
    {
        var source = "struct V {s}\n    let loan: Loan<ref/i32 during s>\n    public init(p: ref/i32 during s) => self.loan = Loan<ref/i32 during s>.init()\npublic func main() => ()\n";
        Assert.Equal(nameof(DiagnosticCode.NoApplicableOverload_Kd), Assert.Single(DiagnosticCorpus.Check(source).Diagnostics).Code);
    }

    // An exclusive Loan Field keeps the exclusive Loan of its source.
    [Fact]
    public void AnExclusiveLoanFieldKeepsItsLoan()
    {
        var source = Exclusive + "public func main()\n    var number: i32 = 1\n    let view = View.init(number@uniq)\n    let read = number\n    let kept = view@move\n";
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), Assert.Single(DiagnosticCorpus.Check(source).Diagnostics).Code);
    }

    // SPEC 15.6.4 (PLAN G2594): `rearm` gives its holder a new Loan and then a borrow formed through the holder, of a Type that no Type of the
    // holder shows: the result keeps the holder's borrow and, through the holder, k2's Loan. Accepted on 5c6d58142, natively a read of k2's
    // freed Array; the valid twin uses the result first.
    [Theory]
    [InlineData("    consume(k2@move)\n    inspect(r)\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    inspect(r)\n    consume(k2@move)\n", null)]
    public void ABorrowGivenOutThroughTheHolderKeepsWhatTheHolderHolds(string use, string? code)
    {
        var diagnostics = DiagnosticCorpus.Check(
            Window + "func rearm(w: uniq/(Window during a) during u, y: uniq/Key during a) -> uniq/Array<i64> during u\n    w@follow = Window.init(y)\n    return w.items()\n" +
            "public func main()\n    var k1 = Key.init()\n    var k2 = Key.init()\n    var w = Window.init(k1@uniq)\n    let r = rearm(w@uniq, k2@uniq)\n" + use).Diagnostics;
        Assert.Equal(code, diagnostics.Length == 0 ? null : Assert.Single(diagnostics).Code);
    }

    // SPEC 15.6.4 (PLAN G2594, the review's R1): the argument holds the borrow of the holder, and a safe body takes that borrow whole (a library
    // iterator's `next`, an `exchange`; a shared one by a Copy) and gives out what the holder lends through it, at its Origin `t`: the result or
    // written storage keeps what a read through the argument carries, so neither the storage of the holder ends nor lends it again while the
    // result lives. Each row: the safe adapter, its use, and the later operation, invalid before the result's last use and valid after it.
    // Fail-before on affdaff2e: every invalid half was accepted; on revision 2, every one of a shared borrow (`take`).
    [Theory]
    [InlineData("func next(it: uniq/(ArrayUniqIterator<Window during a> during t) during u)" + NextItems + ".items()\n        .None => $abort(\"x\")\n", "var ws: Array<Window> = [w@move]\n    var it = ws.iterateUniq()\n    let r = next(it@uniq)", "consume(ws@move)")]
    [InlineData("func next(it: uniq/(ArrayUniqIterator<Window during a> during t) during u)" + NextItems + ".items()\n        .None => $abort(\"x\")\n", "var ws: Array<Window> = [w@move]\n    var it = ws.iterateUniq()\n    let r = next(it@uniq)", "ws[0].items()@follow = []")] // two exclusive lends
    [InlineData("func next(it: uniq/(DictionaryUniqIterator<i64, Window during a> during t) during u)" + NextItems + ".1.items()\n        .None => $abort(\"x\")\n", "var ws: Dictionary<i64, Window> = [:]\n    _ = ws.insertOrReplace(1, w@move)\n    var it = ws.iterateUniq()\n    let r = next(it@uniq)", "consume(ws@move)")]
    [InlineData(TakeOut, "var o: Option<uniq/Window> = .Some(w@uniq)\n    let r = takeOut(o@uniq)", "consume(key@move)")]
    [InlineData(TakeOut, "var o: Option<uniq/Window> = .Some(w@uniq)\n    var g = func [var o@move] () => takeOut(o@uniq)\n    let r = g()", "consume(key@move)")] // a Closure's environment
    [InlineData("struct Slot {a, t}\n    internal var h: Option<uniq/(Window during a) during t>\n    public init(h: uniq/(Window during a) during t) => self.h = .Some(h@move)\n    public func leave(self: uniq/Self) -> uniq/Array<i64> during self.t\n        match Kimi.Intrinsics.exchange(self.h@uniq, with: .None)\n            .Some(let x) => return x@move.items()\n            .None => $abort(\"x\")\n", "var s = Slot.init(w@uniq)\n    let r = s.leave()", "consume(key@move)")] // a Field
    [InlineData("func fill(o: uniq/Option<uniq/(Window during a) during t> during u, out: uniq/Option<uniq/Array<i64> during t> during v)\n    match Kimi.Intrinsics.exchange(o, with: .None)\n        .Some(let x) => out@follow = .Some(x@move.items())\n        .None => ()\n", "var o: Option<uniq/Window> = .Some(w@uniq)\n    var r: Option<uniq/Array<i64>> = .None\n    fill(o@uniq, r@uniq)", "consume(key@move)")] // written storage
    [InlineData("func lend(h: ref/(ref/(Window during a) during t) during u) -> uniq/Array<i64> during t => h@follow.take()\n", "let i = w@ref\n    let r = lend(i@ref)", "consume(key@move)")]
    [InlineData("func next(it: uniq/(ArrayIterator<Window during a> during t) during u)" + NextItems + ".take()\n        .None => $abort(\"x\")\n", "let ws: Array<Window> = [w@move]\n    var it = ws.iterate()\n    let r = next(it@uniq)", "consume(ws@move)")]
    [InlineData("struct Slot {a, t}\n    internal let h: ref/(Window during a) during t\n    public init(h: ref/(Window during a) during t) => self.h = h\n    public func leave(self: ref/Self) -> uniq/Array<i64> during self.t => self.h.take()\n", "let s = Slot.init(w@ref)\n    let r = s.leave()", "consume(key@move)")] // a Field
    [InlineData("", "let i = w@ref\n    let g = func [i] () => i.take()\n    let r = g()", "consume(key@move)")] // a Closure's environment
    [InlineData("func mapNext<X, Y>(it: uniq/(ArrayIterator<X> during t) during u, f: (ref/X during t) -> Y) -> Y\n    match it.next()\n        .Some(let x) => return f(x)\n        .None => $abort(\"x\")\nfunc give(w: ref/(Window during a) during t) -> uniq/Array<i64> during t => w.take()\n", "let ws: Array<Window> = [w@move]\n    var it = ws.iterate()\n    let r = mapNext(it@uniq, give)", "consume(ws@move)")] // a generic result, given by a handed function
    public void ABorrowLentThroughABorrowTakenWholeKeepsWhatAReadGives(string adapter, string use, string later)
    {
        var source = Window + adapter + "public func main()\n    var key = Key.init()\n    var w = Window.init(key@uniq)\n    " + use + "\n    ";
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), Assert.Single(DiagnosticCorpus.Check(source + later + "\n    inspect(r)\n").Diagnostics).Code);
        Assert.Empty(DiagnosticCorpus.Check(source + "inspect(r)\n    " + later + "\n").Diagnostics);
    }

    // SPEC 5.2.2, 15.6.4 (PLAN G2594): given out at the holder's own slot Origin, a borrow is not tied to the holder, so an iterator's items live
    // together, whatever the Loan's mode.
    [Theory]
    [InlineData("uniq")]
    [InlineData("ref")]
    public void ABorrowAtTheHoldersSlotOriginIsNotTiedToTheHolder(string mode)
        => Assert.Empty(DiagnosticCorpus.Check(
            $"func inspect<T>(value: ref/T) => ()\nstruct Key\n    internal let p: raw/(Array<i64>)\n    public init() => self.p = null\nstruct Rows {{a}}\n    internal let at: raw/(Array<i64>)\n    internal let loan: Loan<{mode}/Key during a>\n" +
            $"    public init(x: {mode}/Key during a)\n        self.at = x@follow.p\n        self.loan = Loan.init(x)\n" +
            $"    public func next(self: uniq/Self) -> Option<{mode}/Array<i64> during self.a>\n        unsafe => return .Some((*self.at)@{mode})\n" +
            $"public func main()\n    var key = Key.init()\n    var rows = Rows.init(key@{mode})\n    let x = rows.next()\n    let y = rows.next()\n    inspect(x)\n    inspect(y)\n").Diagnostics);

    // The same through a borrow of the holder that the argument holds (SPEC 5.2.2, 15.6.4): the borrow's Origin does not last the slot's, so the
    // holder moves while the lend lives.
    [Theory]
    [InlineData("func lend(h: ref/(ref/(Window during a) during t) during u) -> uniq/Array<i64> during a => h@follow.takeOwn()\n", "let i = w@ref\n    let r = lend(i@ref)\n    consume(w@move)")]
    [InlineData("func lend(it: uniq/(ArrayIterator<Window during a> during t) during u) -> uniq/Array<i64> during a\n    match it.next()\n        .Some(let x) => return x.takeOwn()\n        .None => $abort(\"x\")\n", "let ws: Array<Window> = [w@move]\n    var it = ws.iterate()\n    let r = lend(it@uniq)\n    consume(ws@move)")]
    public void ABorrowAtTheHoldersSlotOriginIsNotTiedToABorrowHeld(string adapter, string use)
        => Assert.Empty(DiagnosticCorpus.Check(Window + adapter + "public func main()\n    var key = Key.init()\n    var w = Window.init(key@uniq)\n    " + use + "\n    inspect(r)\n").Diagnostics);

    // SPEC 15.6.4, 8.15.1 (PLAN G2636): a body cannot turn an opaque value into another Type, so an abstract part behind a reference in what it holds
    // lends that part alone, never hidden storage of any Type: the result of a handed callable keeps no borrow of the Closure, local or argument that holds
    // a reference to the callable. Fail-before on 7c1554853: every row was refused, a ComparisonLoanConflict.
    [Theory]
    [InlineData("func g<K, F>(f0: F, k1: K, z: ref/i32) -> K\n    K is Copy\n    F is Callable<(ref/i32) -> K>\n    let c = func [f0@ref] (e: ref/i32) -> K => f0(e)\n    return c(z)\nfunc k(z: ref/i32 during x, y: uniq/Array<i32> during x) -> i32\n    let h: ref/i32 during x = y@follow[0]@ref\n    let b: ref/i32 during x = g(func [h] (e: ref/i32) -> ref/i32 during x => h, z, z)\n    return b@follow\n")] // a Closure that captures a handed callable by reference and returns its result
    [InlineData("func g<K, F>(f0: F, k1: K, z: ref/i32) -> K\n    K is Copy\n    F is Callable<(ref/i32) -> K>\n    let c = func [f0@ref] (e: ref/i32) -> K => f0(e)\n    let b = c(z)\n    return b\nfunc k(z: ref/i32 during x, y: uniq/Array<i32> during x) -> i32\n    let h: ref/i32 during x = y@follow[0]@ref\n    let b: ref/i32 during x = g(func [h] (e: ref/i32) -> ref/i32 during x => h, z, z)\n    return b@follow\n")] // and the result in a local
    [InlineData("func give(s: uniq/(ref/i32 during w) during u) -> uniq/(ref/i32 during w) during u => s@move\nfunc wr(b: uniq/(ref/i32 during w) during u, e: ref/i32 during w) -> () => b@follow = e\nfunc g<V, B>(s: uniq/(ref/V during w) during u, z: ref/i32 during w, y: uniq/Array<i32> during w, mk: (uniq/(ref/V during w) during u) -> B, wr: (B, ref/i32 during w) -> ()) -> ()\n    y@follow = [5, 6, 7, 8]\nfunc k(p: ref/i32 during w, y: uniq/Array<i32> during w) -> i32\n    var t = p\n    g(t@uniq, p, y, give, wr)\n    let other: Array<i32> = [91, 92, 93]\n    return t@follow\n")] // a callable that writes through what another gives
    [InlineData("group P1436c\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x\n    struct Vv {a}\n        Self is Lend\n        public let r: ref/i32 during a\n        public init(r: ref/i32 during a) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x => self.r\n    struct Ob<T>\n        public let x: T\n        public init(x: T) => self.x = x@move\n    func carry<T>(o: T, p: ref/i32 during e, w8: Option<ref/(T) during e>) -> ref/i32 during e\n        T is Lend\n        let w0: Option<uniq/T during e> = .None\n        let g = func [w0@move] (v: T, p: ref/i32 during e) -> ref/i32 during e\n            return v.lend(.None)\n        return g(o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\n")] // a requirement beside a capture over `uniq/T`
    public void AnOpaquePartBehindABorrowLendsItselfAlone(string source)
        => Assert.Empty(DiagnosticCorpus.Check(source + "public func main() => ()\n").Diagnostics);

    // What a callable that knows the part lends from it is kept all the same: by its record in the composition, and by the instance's Types at the call.
    // Each adapter over the opaque holder, its use, and the end of the lent storage's owner: invalid before the result's last use, valid after it.
    [Theory]
    [InlineData("struct H<T> {s}\n    internal let g: ref/T during s\n    public init(g: ref/T during s) => self.g = g\nfunc f<T>(h: ref/(H<T> during t) during u) -> uniq/Array<i64> during t\n    T is Lends\n    return h.g.lend()\n", "let h = H.init(o@ref)\n    let r = f(h@ref)")] // a requirement, the part behind a reference in a Field
    [InlineData("struct H<T> {s}\n    internal let g: uniq/T during s\n    public init(g: uniq/T during s) => self.g = g@move\nfunc f<T>(h: uniq/(H<T> during t) during u) -> uniq/Array<i64> during u\n    T is Lends\n    return h.g.lend()\n", "var h = H.init(o@uniq)\n    let r = f(h@uniq)")] // behind an exclusive one
    [InlineData("func f<T>(h: ref/T during t) -> uniq/Array<i64> during t\n    T is Lends\n    let c = func [h] () -> uniq/Array<i64> during t => h.lend()\n    return c()\n", "let r = f(o@ref)")] // captured by a Closure
    [InlineData("struct H<T> {s}\n    internal let g: ref/T during s\n    public init(g: ref/T during s) => self.g = g\nfunc f<T, K>(h: ref/(H<T> during t) during u, k: (ref/T during t) -> K) -> K => k(h.g)\nfunc give(x: ref/(Own during a) during t) -> uniq/Array<i64> during t => x.lend()\n", "let h = H.init(o@ref)\n    let r = f(h@ref, give)")] // a Function value that gives K
    [InlineData("func f<F, K>(k: F) -> K\n    F is Callable<() -> K>\n    let c = func [k@ref] () -> K => k()\n    return c()\nfunc use(i: ref/(Own during a) during x) -> uniq/Array<i64> during x => f(func [i] () -> uniq/Array<i64> during x => i.lend())\n", "let r = use(o@ref)")] // a Callable bound, the part among its captures
    [InlineData("struct H<T>\n    internal let g: T\n    public init(g: T) => self.g = g@move\nfunc f<F, K>(h: ref/H<F> during u) -> K\n    F is Callable<() -> K>\n    let k = h.g@ref\n    return k()\nfunc use(i: ref/(Own during a) during x) -> uniq/Array<i64> during x\n    let c = func [i] () -> uniq/Array<i64> during x => i.lend()\n    let h = H.init(c@move)\n    return f(h@ref)\n", "let r = use(o@ref)")] // a Closure in a Field
    [InlineData("struct H<T> {s}\n    internal let g: ref/T during s\n    public init(g: ref/T during s) => self.g = g\nfunc f<T, K>(h: ref/(H<T> during t) during u, k: (uniq/Array<i64> during t) -> K) -> K\n    T is Lends\n    return k(h.g.lend())\nfunc pass(x: uniq/Array<i64> during t) -> uniq/Array<i64> during t => x@move\n", "let h = H.init(o@ref)\n    let r = f(h@ref, pass)")] // a requirement's result handed on
    [InlineData("contract Src\n    associate Item\n    func get(self: ref/Self) -> Self.Item\nstruct Sg {s, a}\n    Self is Src\n    associate Src.Item is uniq/Array<i64> during s\n    internal let g: ref/(Own during a) during s\n    public init(g: ref/(Own during a) during s) => self.g = g\n    public func get(self: ref/Self) -> uniq/Array<i64> during s => self.g.lend()\nfunc f<S>(s: ref/S during q) -> S.Item\n    S is Src\n    let c = func [s] () -> S.Item => s.get()\n    return c()\n", "let s = Sg.init(o@ref)\n    let r = f(s@ref)")] // an associated Type
    public void WhatACallableLendsFromAnOpaquePartIsKept(string adapter, string use)
    {
        var source = Window + Own + adapter + "public func main()\n    var key = Key.init()\n    var o = Own.init(Window.init(key@uniq))\n    " + use + "\n    ";
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), Assert.Single(DiagnosticCorpus.Check(source + "consume(key@move)\n    inspect(r)\n").Diagnostics).Code);
        Assert.Empty(DiagnosticCorpus.Check(source + "inspect(r)\n    consume(key@move)\n").Diagnostics);
    }

    // SPEC 15.6.4 ("or in turn through a borrow so read", PLAN G2636): a borrow that the body reads out of several layers and hands to a callable keeps,
    // in that callable's result, what a chain of reads through the argument carries, though the closure reaches only an occurrence of the argument. Each
    // row: the adapter, its use, and the end of the storage, invalid before the result's last use and valid after it. Fail-before on 79e205953:
    // every invalid half was accepted, as on f92e13d5d, natively a read of the freed storage; the last three rows were refused, and are what holds
    // when the gate asks the whole path (AComposedValueIsKeptOnlyWhereItsWholePathLasts): without the Chain row they were accepted then.
    [Theory]
    [InlineData("func f<T, K>(h: ref/(ref/(ref/T during t) during v) during u, k: (ref/T during t) -> K) -> K => k(h@follow@follow)\nfunc give(x: ref/Array<i64> during t) -> ref/Array<i64> during t => x\n", "var xs: Array<i64> = [5]\n    let i = xs@ref\n    let j = i@ref\n    let r = f(j@ref, give)", "consume(xs@move)")] // no holder: out of three references
    [InlineData("func f<T, K>(h: ref/(ref/(ref/T during t) during v) during u, k: (ref/T during t) -> K) -> K => k(h@follow@follow)\nfunc give(x: ref/(Own during a) during t) -> uniq/Array<i64> during t => x.lend()\n", "let i = o@ref\n    let j = i@ref\n    let r = f(j@ref, give)", "consume(key@move)")] // a holder there, which the function lends from
    [InlineData("func f<T, K>(h: uniq/(uniq/(ref/T during t) during v) during u, k: (uniq/Array<i64> during t) -> K) -> K\n    T is Lends\n    return k(h@follow@follow.lend())\nfunc give(x: uniq/Array<i64> during t) -> uniq/Array<i64> during t => x@move\n", "var i = o@ref\n    var j = i@uniq\n    let r = f(j@uniq, give)", "consume(key@move)")] // a requirement's result handed on
    [InlineData("func f<I, K>(h: uniq/(uniq/I during t) during u, k: (I.Item) -> K) -> K\n    I is Iterator\n    match h@follow.next()\n        .Some(let x) => return k(x@move)\n        .None => $abort(\"x\")\nfunc give(x: ref/(Own during a) during t) -> uniq/Array<i64> during t => x.lend()\n", "let ws: Array<Own> = [o@move]\n    var it = ws.iterate()\n    var i = it@uniq\n    let r = f(i@uniq, give)", "consume(key@move)")] // an abstract Iterator's item
    [InlineData("func f<T, K>(h: uniq/Option<uniq/Option<uniq/T during t> during v> during u, k: (uniq/T during t) -> K) -> K\n    let x = match Kimi.Intrinsics.exchange(h, with: .None)\n        .Some(let a) => a@move\n        .None => $abort(\"x\")\n    let y = match Kimi.Intrinsics.exchange(x, with: .None)\n        .Some(let a) => a@move\n        .None => $abort(\"y\")\n    return k(y@move)\nfunc give(x: uniq/Array<i64> during t) -> uniq/Array<i64> during t => x@move\n", "var xs: Array<i64> = [5]\n    var i: Option<uniq/Array<i64>> = .Some(xs@uniq)\n    var j: Option<uniq/Option<uniq/Array<i64>>> = .Some(i@uniq)\n    let r = f(j@uniq, give)", "consume(xs@move)")] // an exclusive borrow taken out of two slots
    [InlineData("func f<T, K>(h: uniq/Option<uniq/Option<uniq/T during t> during v> during u, k: (uniq/T during t) -> K) -> K\n    let x = match Kimi.Intrinsics.exchange(h, with: .None)\n        .Some(let a) => a@move\n        .None => $abort(\"x\")\n    let y = match Kimi.Intrinsics.exchange(x, with: .None)\n        .Some(let a) => a@move\n        .None => $abort(\"y\")\n    return k(y@move)\nfunc give(x: uniq/(Own during a) during t) -> uniq/Array<i64> during t => x.lend()\n", "var i: Option<uniq/Own> = .Some(o@uniq)\n    var j: Option<uniq/Option<uniq/Own>> = .Some(i@uniq)\n    let r = f(j@uniq, give)", "consume(key@move)")] // of a holder
    [InlineData("func f<T, K>(h: uniq/Option<uniq/Option<uniq/T during t> during v> during u, k: (uniq/T during t) -> K) -> K\n    let x = match Kimi.Intrinsics.exchange(h, with: .None)\n        .Some(let a) => a@move\n        .None => $abort(\"x\")\n    let y = match Kimi.Intrinsics.exchange(x, with: .None)\n        .Some(let a) => a@move\n        .None => $abort(\"y\")\n    return k(y@move)\nfunc give(x: uniq/(Own during a) during t) -> uniq/Array<i64> during s\n    origin t outlives s\n    return x.lend()\n", "var i: Option<uniq/Own> = .Some(o@uniq)\n    var j: Option<uniq/Option<uniq/Own>> = .Some(i@uniq)\n    let r = f(j@uniq, give)", "consume(key@move)")] // and at a shorter Origin
    [InlineData("func give(w: ref/Array<i64> during t) -> ref/Array<i64> during t => w\nfunc item(h: ref/(ref/Array<i64> during t) during u, g: (ref/Array<i64>) -> ref/Array<i64>) -> ref/Array<i64> during t => g(h@follow)\nfunc run<T, R, F>(f: F, t: T, g: (ref/Array<i64>) -> ref/Array<i64>) -> R\n    F is Callable<(ref/T, (ref/Array<i64>) -> ref/Array<i64>) -> R>\n    let l = t@move\n    return f(l@ref, g@move)\n", "var xs: Array<i64> = [5]\n    let i = xs@ref\n    let r = run(item, i, give)", "consume(xs@move)")] // a record that states Chain is itself composed: Chain covers the first read (dev refuses it)
    public void ABorrowReadOutOfSeveralLayersAndHandedOnIsKept(string adapter, string use, string later)
    {
        var source = Window + Own + adapter + "public func main()\n    var key = Key.init()\n    var o = Own.init(Window.init(key@uniq))\n    " + use + "\n    ";
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), Assert.Single(DiagnosticCorpus.Check(source + later + "\n    inspect(r)\n").Diagnostics).Code);
        Assert.Empty(DiagnosticCorpus.Check(source + "inspect(r)\n    " + later + "\n").Diagnostics);
    }

    // SPEC 15.6.4 (DECISIONS R7-M453, PLAN G2411, G2649): an abstract Type's own Origins are fixed outside the body that sees it abstract, so what a
    // Closure's call gives of that Type carries no Loan on the local that the Closure captured by borrow, by either name of its value, the carrier or
    // the owned atom. A result that states an Origin still does (SPEC's ownedCapture, the last row). Fail-first: the first four rows.
    [Theory]
    [InlineData("func g<K, F>(f: F, z: ref/i32, q: (K) -> i32) -> i32\n    F is Gv<K>\n    let c = func [f@ref] (e: ref/i32) -> K => f.give(e)\n    return q(c(z))\n", false)]
    [InlineData("func g<K, F>(f: F, z: ref/i32, q: (K) -> i32) -> i32\n    K is Owned\n    F is Gv<K>\n    let c = func [f@ref] (e: ref/i32) -> K => f.give(e)\n    return q(c(z))\n", false)]
    [InlineData("func g<K, F>(xs: ref/Array<i32>, f: F, q: (K) -> i32) -> i32\n    F is Gv<K>\n    let c = func [f@ref] (e: ref/i32) -> K => f.give(e)\n    var t = 0\n    for x in xs => t += q(c(x))\n    return t\n", false)]
    [InlineData("func ho<K, F>(h: ref/(ref/F during a), e: ref/i32) -> K\n    F is Gv<K>\n    return h@follow.give(e)\nfunc g<K, F>(f: F, z: ref/i32, q: (K) -> i32) -> i32\n    F is Gv<K>\n    let r = f@ref\n    return q(ho(r@ref, z))\n", false)]
    [InlineData("func g<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is Owned\n    let c = func [z@ref] (y: ref/i32 during q) -> ref/i32 during q => y\n    return c(x)\n", true)]
    public void AnAbstractTypesOwnValueBringsNoChain(string function, bool conflicts)
    {
        var diagnostics = DiagnosticCorpus.Check("contract Gv<K>\n    func give(self: ref/Self, e: ref/i32) -> K\n" + function + "public func main() => ()\n").Diagnostics;
        Assert.Equal(conflicts ? [nameof(DiagnosticCode.ComparisonLoanConflict_Kd)] : [], diagnostics.Select(x => x.Code));
    }

    // The price of that rule (PLAN G2649): a valid program. `b` holds what the requirement reads three layers down and never the borrow of the local between,
    // but a record has one kind for a chain of reads, and it includes the first; so pointing that local elsewhere is refused while b lives.
    [Fact]
    public void AChainOfReadsKeepsTheLayersBetweenToo()
    {
        var source = "contract Gv<K>\n    func give(self: ref/Self, e: ref/i32) -> K\nstruct Kr {a}\n    Self is Gv<ref/i32 during a>\n    Self is Copy\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n    public func give(self: ref/Self, e: ref/i32) -> ref/i32 during a => self.r\nfunc g<C, F>(h: ref/(ref/(ref/F during q1) during q2), e: ref/i32, out: uniq/(C)) -> ()\n    F is Gv<C>\n    out@follow = h@follow@follow.give(e)\nfunc k(x: ref/i32 during w, y: uniq/Array<i32> during w) -> i32\n    let z: i32 = 1\n    let kr: Kr during w = Kr.init(y@follow[0]@ref)\n    let kq: Kr during w = Kr.init(x)\n    var r0 = kr@ref\n    let r1 = r0@ref\n    var b: ref/i32 during w = x\n    g<ref/i32 during w, Kr during w>(r1@ref, z@ref, b@uniq)\n    r0 = kq@ref\n    return b@follow\n";
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), Assert.Single(DiagnosticCorpus.Check(source + "public func main() => ()\n").Diagnostics).Code);
    }

    // SPEC 15.6.4 (PLAN G2636): what a callable gives is kept by an argument's own borrow only where every layer on its path lasts the result's Origin,
    // as for a direct row; else by what a read through the argument carries. So a local that the argument borrows at a shorter Origin ends freely.
    // Fail-before: every row was refused, a ComparisonLoanConflict on the local.
    [Theory]
    [InlineData("func inspect<T>(value: ref/T) => ()\nfunc consume<T>(value: T) => ()\nstruct Bx\n    internal let p: raw/i64 during self\n    public init() => self.p = null\ncontract Lend\n    func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x\nstruct Vv {a}\n    Self is Lend\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n    public func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x => self.r\nfunc f<T>(h: ref/Option<uniq/Bx during e>, v: T, p: ref/i32 during e) -> ref/i32 during e\n    T is Lend\n    return p\nfunc carry<T>(o: T, p: ref/i32 during e) -> ref/i32 during e\n    T is Lend\n    let w0: Option<uniq/Bx during e> = .None\n    return f(w0@ref, o@move, p)\npublic func main()\n    let one: i32 = 1\n    Console.writeLine(\"\\(carry(Vv.init(one@ref), one@ref)@follow)\")\n")] // a local behind a shared borrow of no name, with a requirement that lends
    [InlineData("func inspect<T>(value: ref/T) => ()\nfunc consume<T>(value: T) => ()\nstruct Bx\n    internal let p: raw/i64 during self\n    public init() => self.p = null\ncontract Lend\n    func lend(self: ref/Self) -> ref/i32 during self\nstruct Vv {a}\n    Self is Lend\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n    public func lend(self: ref/Self) -> ref/i32 during self => self.r\nfunc f<T>(h: ref/Option<uniq/(ArrayIterator<i64> during e) during e>, v: T, p: ref/i32 during e) -> ref/i32 during e\n    T is Lend\n    return p\nfunc carry<T>(o: T, p: ref/i32 during e) -> ref/i32 during e\n    T is Lend\n    let w0: Option<uniq/(ArrayIterator<i64> during e) during e> = .None\n    return f(w0@ref, o@move, p)\npublic func main()\n    let one: i32 = 1\n    Console.writeLine(\"\\(carry(Vv.init(one@ref), one@ref)@follow)\")\n")] // a library iterator in it
    [InlineData("group P1436c\n    contract Lend\n        func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x\n    struct Vv {a}\n        Self is Lend\n        public let r: ref/i32 during a\n        public init(r: ref/i32 during a) => self.r = r\n        public func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x => self.r\n    struct Bx\n        internal let p: raw/i64 during self\n        public init()\n            self.p = null\n    struct Ob<T>\n        public let x: T\n        public init(x: T) => self.x = x@move\n    func carry<T>(o: T, p: ref/i32 during e, w8: Option<ref/(T) during e>) -> ref/i32 during e\n        T is Lend\n        let w0: Option<uniq/Bx during e> = .None\n        let g = func [w0@move] (v: T, p: ref/i32 during e) -> ref/i32 during e\n            return v.lend(.None)\n        return g(o@move, p)\n    public func run() -> i32\n        let short: i32 = 7\n        let one: i32 = 1\n        let d = carry(Vv.init(short@ref), one@ref, .None)\n        return d@follow\npublic func main() => Console.writeLine(\"read \\(P1436c.run())\")\n")] // a Closure's environment
    public void AComposedValueIsKeptOnlyWhereItsWholePathLasts(string source)
        => Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);

    // SPEC 8.13.2: a specialization knows the part, so a lend from it that the original's contract does not decide is refused at the specialization.
    [Fact]
    public void ASpecializationLendingFromAnOpaquePartIsRefusedAtItsBody()
    {
        var source = Window + Own + "func f<T>(h: ref/(ref/T during t) during u) -> Option<uniq/Array<i64> during t> => .None\n" +
            "specialize func f<Own>(h: ref/(ref/Own during t) during u) -> Option<uniq/Array<i64> during t> => .Some(h@follow.lend())\npublic func main() => ()\n";
        Assert.Equal(nameof(DiagnosticCode.Unsupported_Kd), Assert.Single(DiagnosticCorpus.Check(source).Diagnostics).Code);
    }

    // SPEC 15.6.4 ("also behind a borrow or handle", PLAN G2594): a guard holds its lock's storage only behind a shared layer, a reference or a
    // Loan Field, and lends it through `uniq/Self`: the tie is the borrow of the guard, in its mode, so two lends never live together. Accepted on
    // 5c6d58142 (safe code then wrote what the other lend read). A lend through `ref/Self` is tied shared, and two of them live together.
    [Theory]
    [InlineData("ref/Mutex during s", "m", "let x = g.value()\n    let y = g.value()\n    x@follow = 3\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("ref/Mutex during s", "m", "let x = g.value()\n    x@follow = 3\n    let y = g.value()\n    y@follow = 4\n", null)]
    [InlineData("ref/Mutex during s", "m", "let x = g.value()\n    end(g@move)\n    x@follow = 3\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("ref/Mutex during s", "m", "let x = g.look()\n    let y = g.look()\n    end(x@follow + y@follow)\n    end(g@move)\n", null)]
    [InlineData("ref/Mutex during s", "m", "let x = g.look()\n    let y = g.value()\n    end(x@follow)\n", nameof(DiagnosticCode.CallActivationConflict_Kd))]
    [InlineData("Loan<ref/Mutex during s>", "Loan.init(m)", "let x = g.value()\n    let y = g.value()\n    x@follow = 3\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("Loan<ref/Mutex during s>", "Loan.init(m)", "let x = g.value()\n    x@follow = 3\n    let y = g.value()\n    y@follow = 4\n", null)]
    public void AGuardsLendIsTiedToTheBorrowOfTheGuard(string field, string initial, string use, string? code)
    {
        var diagnostics = DiagnosticCorpus.Check(
            "func end<T>(value: T) => ()\nstruct Mutex\n    internal let data: raw/i64 during self\n    public init() => self.data = null\n" +
            $"struct Guard {{s}}\n    internal let mutex: {field}\n    internal let at: raw/i64\n    public init(m: ref/Mutex during s)\n        self.at = m.data@raw/u8@raw/i64\n        self.mutex = {initial}\n" +
            "    public func value(self: uniq/Self) -> uniq/i64 during self\n        unsafe => return (*self.at)@uniq\n" +
            "    public func look(self: ref/Self) -> ref/i64 during self\n        unsafe => return (*self.at)@ref\n" +
            "public func main()\n    let m = Mutex.init()\n    var g = Guard.init(m@ref)\n    " + use).Diagnostics;
        Assert.Equal(code, diagnostics.Length == 0 ? null : Assert.Single(diagnostics).Code);
    }

    // SPEC 15.6 ("regions never keep a Loan live"), 15.6.4, 22.2.2 (PLAN G2594): a holder whose borrow goes into a call and comes back, in a value of
    // the caller's choice, is free again once that value is done, wherever its Loan Field's Origin comes from: no call stores a borrow of the holder
    // into the holder by a relation of Origins that no contract states. While the value is used, the holder stays borrowed. Each first row is
    // fail-first: a ComparisonLoanConflict at the holder.
    [Theory]
    [InlineData("    for x in Kimi.Iteration.borrowing(it@uniq) => t += x@follow\n", null)]
    [InlineData("    for x in Kimi.Iteration.borrowing(it@uniq)\n        _ = it.next()\n        t += x@follow\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let b = same(it@uniq)\n    _ = b.next()\n    _ = it.next()\n", null)]
    [InlineData("    let b = same(it@uniq)\n    _ = it.next()\n    _ = b.next()\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    match some(it@uniq)\n        .Some(let b) => _ = b.next()\n        .None => ()\n", null)] // in a Case payload
    [InlineData("    let b = some(it@uniq)\n    _ = it.next()\n    inspect(b)\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let b = Hold.init(it@uniq).into()\n    _ = b.cur.next()\n", null)] // in a Field, through a method by value
    [InlineData("    let b = Hold.init(it@uniq).into()\n    _ = it.next()\n    _ = b.cur.next()\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    both(it@uniq, at@uniq)\n    _ = it.next()\n    _ = at.next()\n", null)] // two holders at one Type parameter
    [InlineData("    let b = pick(it@uniq, at@uniq)\n    _ = it.next()\n    _ = b.next()\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    public void AHolderLentIntoACallIsFreeWhenWhatCameBackIsDone(string use, string? code)
    {
        var diagnostics = DiagnosticCorpus.Check(
            "func inspect<T>(value: ref/T) => ()\nfunc same<X>(x: X) -> X => x@move\nfunc some<X>(x: X) -> Option<X> => .Some(x@move)\nfunc both<X>(x: X, y: X) => ()\nfunc pick<X>(x: X, y: X) -> X => y@move\n" +
            "struct Hold<I> {s}\n    public var cur: uniq/I during s\n    public init(cur: uniq/I during s) => self.cur = cur@move\n    public func into(self: Self) -> Self => self@move\n" +
            "func sum(xs: ref/Array<i32>) -> i32\n    var t = 0\n    var it = xs.iterate()\n    var at = xs.iterate()\n" + use + "    return t\npublic func main() => ()\n").Diagnostics;
        Assert.Equal(code, diagnostics.Length == 0 ? null : diagnostics[0].Code);
    }

    // SPEC 15.6.4 (PLAN G2594): the same holder, a guard, through a handed callable: what it lends is tied to the guard's borrow, by the callable's record,
    // and the guard is free once the lend is done. The last three rows state one Origin for the holder and its borrow: the holder keeps the borrow.
    [Theory]
    [InlineData("    let r = conv(g@uniq, give)\n    r@follow = 3\n    g.value()@follow = 4\n", false)] // fail-first
    [InlineData("    let r = conv(g@uniq, give)\n    g.value()@follow = 4\n    r@follow = 3\n", true)]
    [InlineData("    let r = Conv.init(give).go(g@uniq)\n    r@follow = 3\n    g.value()@follow = 4\n", false)] // fail-first
    [InlineData("    let r = Conv.init(give).go(g@uniq)\n    g.value()@follow = 4\n    r@follow = 3\n", true)]
    [InlineData("    var k = Knot.init(g@move)\n    tie(k@uniq)\n", false)]
    [InlineData("    var k = Knot.init(g@move)\n    tie(k@uniq)\n    k.g.value()@follow = 4\n    inspect(k.slot@ref)\n", true)]
    [InlineData("    var k = Knot.init(g@move)\n    act(k@uniq, tie)\n    k.g.value()@follow = 4\n    inspect(k.slot@ref)\n", true)]
    public void AGuardLentThroughAHandedCallableIsTiedByTheCallablesRecord(string use, bool conflicts)
    {
        var diagnostics = DiagnosticCorpus.Check(
            "func inspect<T>(value: ref/T) => ()\nstruct Mutex\n    internal let data: raw/i64 during self\n    public init() => self.data = null\n" +
            "struct Guard {s}\n    internal let mutex: Loan<ref/Mutex during s>\n    internal let at: raw/i64\n    public init(m: ref/Mutex during s)\n        self.at = m.data@raw/u8@raw/i64\n        self.mutex = Loan.init(m)\n" +
            "    public func value(self: uniq/Self) -> uniq/i64 during self\n        unsafe => return (*self.at)@uniq\n" +
            "struct Knot {s}\n    public var g: Guard during s\n    public var slot: Option<uniq/i64 during s>\n    public init(g: Guard during s)\n        self.g = g@move\n        self.slot = .None\n" +
            "func tie(k: uniq/(Knot during s) during s) => k.slot = .Some(k.g.value())\nfunc act<X>(x: X, f: (X) -> ()) => f(x@move)\n" +
            "func give(g: uniq/(Guard during s) during u) -> uniq/i64 during u => g.value()\nfunc conv<X, Y>(x: X, f: (X) -> Y) -> Y => f(x@move)\n" +
            "struct Conv<X, Y>\n    internal let f: (X) -> Y\n    public init(f: (X) -> Y) => self.f = f@move\n    public func go(self: ref/Self, x: X) -> Y => (self.f)(x@move)\n" +
            "public func main()\n    let m = Mutex.init()\n    var g = Guard.init(m@ref)\n" + use).Diagnostics;
        Assert.Equal(conflicts ? nameof(DiagnosticCode.ComparisonLoanConflict_Kd) : null, diagnostics.Length == 0 ? null : diagnostics[0].Code);
    }

    // SPEC 15.6.4, 22.9.1 (PLAN G2594): an adapter holding a Loan Field, handed on to a requirement by a call's own borrow of it, keeps no
    // borrow of itself in itself (Bring's own-value gate): a pointer is no part of its own pointee unless an Origin says so.
    [Fact]
    public void AnAdapterHandedOnKeepsNoBorrowOfItself()
        => Assert.Empty(DiagnosticCorpus.Check(
            "public func main()\n    var buffer = Text.heap(8)\n    var w = Text.writer(buffer@uniq)\n    _ = (w@uniq).write(5)\n    _ = (w@uniq).write(6)\n    let text = \"a\\(1)\"\n").Diagnostics);

    // Loan<T> is Copy exactly when T is Copy, so only a shared Loan Field admits a Copy holder.
    [Theory]
    [InlineData("ref", true)]
    [InlineData("uniq", false)]
    public void ALoanIsCopyExactlyWhenItsBorrowIs(string semantics, bool copy)
    {
        var source = "struct View {source}\n    Self is Copy\n    let loan: Loan<" + semantics + "/i32 during source>\npublic func main() => ()\n";
        Assert.Equal(copy, !DiagnosticCorpus.Check(source).Diagnostics.Any());
    }

    // A shared Loan Field allows reads and Copies, and rejects writes while the holder is live; a Phantom Origin keeps none.
    [Theory]
    [InlineData(Shared, "    let read = number\n    let again = view\n", null)]
    [InlineData(Shared, "    number = 2\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData(Phantom, "    number = 2\n", null)]
    public void ASharedLoanFieldKeepsASharedLoan(string declaration, string use, string? code)
    {
        var source = declaration + "public func main()\n    var number: i32 = 1\n    let view = View.init(number@ref)\n" + use + "    let kept = view\n";
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics;
        if (code is null)
        {
            Assert.Empty(diagnostics);
        }
        else
        {
            Assert.Equal(code, Assert.Single(diagnostics).Code);
        }
    }

    // SPEC 15.3.5, 15.6 (DECISIONS BU-44): a holder keeps the Loan of a slot only a conditional pair slot uses as its instance's case
    // requires it: none in an owner case, also of `s is owner` and of a nested `Inner<i32>`, so `y` is written while `h` is live; shared
    // in a `ref` case, which a write conflicts with, and exclusive in a `uniq` case, which a read conflicts with, `s is uniq`'s included.
    // With `k: ref/i32` the `uniq` case keeps no Loan of `y`: no exclusive borrow is formed through a shared one, and naming its Origin keeps
    // none (SPEC 15.6.4; owner O-843 (A)), so `y` is read and written while `h` is live.
    [Theory]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "func make(r: ref/i32) -> Holder<i32> during r => $abort(\"x\")\nfunc use(h: ref/Holder<i32>) => ()\n", "y@ref", "y = 3", null)]
    [InlineData("struct V<s/T> {a}\n    s is owner\n    public let item: s/T during a\nfunc make(k: ref/i32) -> V<i32> during k => $abort(\"x\")\nfunc use(h: ref/V<i32>) => ()\n", "y@ref", "y = 3", null)]
    [InlineData(
        PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer {a}\n    public let j: Inner<i32> during a\nfunc make(k: ref/i32) -> Outer during k => $abort(\"x\")\nfunc use(h: ref/Outer) => ()\n",
        "y@ref",
        "y = 3",
        null)]
    [InlineData(
        PairAnnotationBindingTest.HolderRefUniq + "func make(r: ref/i32, k: ref/i32) -> Holder<ref/i32 during r> during k => $abort(\"x\")\nfunc use(h: ref/Holder<ref/i32 during q>) => ()\n",
        "x@ref, y@ref",
        "y = 3",
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData(
        PairAnnotationBindingTest.HolderOwnerUniq + "func make(r: uniq/i32, k: uniq/i32) -> Holder<uniq/i32 during r> during k => $abort(\"x\")\nfunc use(h: ref/Holder<uniq/i32 during q>) => ()\n",
        "x@uniq, y@uniq",
        "let z = y",
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData(
        PairAnnotationBindingTest.HolderOwnerUniq + "func make(r: uniq/i32, k: uniq/i32) -> Holder<uniq/i32 during r> during k => $abort(\"x\")\nfunc use(h: ref/Holder<uniq/i32 during q>) => ()\n",
        "x@uniq, y@uniq",
        "y = 3",
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData(
        PairAnnotationBindingTest.HolderUniq + "func make(r: uniq/i32, k: uniq/i32) -> Holder<uniq/i32 during r> during k => $abort(\"x\")\nfunc use(h: ref/Holder<uniq/i32 during q>) => ()\n",
        "x@uniq, y@uniq",
        "let z = y",
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData(UniqSlotSharedK, "x@uniq, y@ref", "let z = y", null)]
    [InlineData(UniqSlotSharedK, "x@uniq, y@ref", "y = 3", null)]
    public void AConditionalSlotKeepsTheLoanOfItsCase(string declarations, string arguments, string access, string? code)
        => AssertLoans(declarations, arguments, access, code);

    // SPEC 15.3.5, 15.6.4: a concrete `uniq/i32` Field keeps the Loan of an argument that can lend it, as the conditional slot's `uniq` case
    // does: none of `k: ref/i32`, whose Origin alone the holder names (owner O-843 (A)), and the exclusive one of `k: uniq/i32`.
    [Theory]
    [InlineData("ref", "let z = y", null)]
    [InlineData("ref", "y = 3", null)]
    [InlineData("uniq", "let z = y", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("uniq", "y = 3", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    public void AUniqFieldKeepsOnlyItsOwnArgumentsLoan(string lender, string access, string? code)
        => AssertLoans(
            "struct Holder {a}\n    public let item: uniq/i32 during a\nfunc make(r: uniq/i32, k: " + lender + "/i32) -> Holder during k => $abort(\"x\")\nfunc use(h: ref/Holder) => ()\n",
            "x@uniq, y@" + lender,
            access,
            code);

    // A covariant view keeps a raw/() address beside its Loan Field and converts the address just before an access. The view is made
    // from a parameter's borrow; made from a local's it is valid too, since its constructor stores nothing through its own pointer at
    // Window's raw Field (SPEC 15.6.4 as S2 h3 revises it; MirBorrowsTest's loanFieldWindowBad).
    [Fact]
    public void ACovariantViewAccessesThroughItsAddress()
    {
        var source = """
            struct Window<T> {source}
                let loan: Loan<ref/T during source>
                let data: raw/()
                let length: isize
                public init(values: ref/[3 of T] during source)
                    self.loan = Loan<ref/T during source>.init(values[0]@ref)
                    self.data = values[0]@raw@raw/()
                    self.length = 3
                public func get(self: ref/Self, index: isize) -> ref/T during source
                    require 0 <= index and index < self.length else => $abort("index")
                    unsafe => return (self.data@raw/T)[index]@ref
            func check(numbers: ref/[3 of i32])
                let window = Window<i32>.init(numbers)
                require window.get(2) == 30 else => $abort("element")
            var numbers: [3 of i32] = [10, 20, 30]
            check(numbers@ref)
            Console.writeLine("windowed")
            """;
        ScalarEmissionTest.EmitFixture("LoanFieldWindow", source, "windowed\n");
    }

    // The published codes of `run`, which makes a holder `h` from `x` and `y`, accesses `y` while `h` is live and then uses `h`.
    private static void AssertLoans(string declarations, string arguments, string access, string? code)
    {
        var source = declarations + $"func run() -> i32\n    var x: i32 = 0\n    var y: i32 = 1\n    let h = make({arguments})\n    {access}\n    use(h@ref)\n    return x + y\npublic func main() => ()\n";
        Assert.Equal(code is null ? [] : [code], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
    }
}
