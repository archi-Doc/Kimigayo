// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

/// <summary>A Closure over a `var` local without a stated Origin (SPEC 15.3.6, 15.8.2, 7.7.2, 7.7.3; DECISIONS G553, G570): the local's Type
/// holds a local region, one Origin solved over all its bounds, which the Closure's environment and its published result name alike. A
/// result keeps its dependence on the call receiver and the capture's Loans exactly as over a `let` binding or a stated Origin.</summary>
public sealed partial class MirBorrowsTest
{
    private const string OverParameter = "func f(value: uniq/i32 during q) -> ()\n    var v = value@move\n";

    private const string OverLocal = "func inspect<T>(value: ref/T) => ()\nfunc f() -> ()\n    var x: i32 = 1\n    var v = x@ref\n";

    private const string Arrow = "    var h = func [v] () => v\n";

    private const string TwoLive = "    let r = h()\n    let r2 = h()\n    r@follow = 1\n    r2@follow = 2\npublic func main() => ()\n";

    private const string WriteLive = "    let r = h()\n    x = 5\n    inspect(r)\npublic func main() => ()\n";

    private const string Main = "public func main() => ()\n";

    // Two views whose Origins a clause relates, each an Option, whose `.None` gives its Origin no candidate.
    private const string OpenSlots = "struct D {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n";

    // A slot s that a later bound or write fills, of a value whose call region q nothing bounds; H carries a view out (PLAN G1974).
    private const string HeldC = "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nstruct H {h}\n    public let r: ref/i32 during h\n    public init(r: ref/i32 during h) => self.r = r\n" +
        "func mc() -> C during q => C.init()\nfunc two() -> (C during q, C during q) => (C.init(), C.init())\nfunc twod() -> (C during q, C during r) => (C.init(), C.init())\nfunc nn() -> ref/i32 during q => $abort(\"no\")\nfunc mo() -> Option<ref/i32 during q> => $abort(\"no\")\n";

    // The same two views exclusive: a raw anchor of the exclusive kind fills q (`(*p)@uniq`).
    private const string UniqSlots = "struct U {a, b}\n    origin a outlives b\n    public let p: Option<uniq/i32 during a>\n    public let q: Option<uniq/i32 during b>\n    public init(p: Option<uniq/i32 during a>, q: Option<uniq/i32 during b>)\n        self.p = p@move\n        self.q = q@move\n    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\n";

    private const string See = "func see(p: ref/i32) => ()\n";
    private const string OutFn = "func apply<F>(g: ref/F) -> ref/i32 during static\n    F is Callable<() -> ref/i32>\n    return g()\n";

    // A generic body that keeps an Owned value in a Function value erased to `() -> i32` (SPEC 15.2.3, 7.7.4): the raw anchor rows (PLAN G1997).
    private const string Keep = "func keep<T>(x: T, rd: (T) -> i32) -> () -> i32\n    T is Owned\n    T is Copy\n    return func [x, rd@move] () => rd(x)\n" +
        "func rd(r: ref/i32) -> i32 => r@follow\n";

    // A value call beside a pair limit, whose region its call leaves open (SPEC 15.3.6), with x held during a raw Borrow's region (OpenHeld).
    private const string Open = Keep + "func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
        "func f<s/T>(x: ref/i32, sv: ref/i32 during static, z: s/i32 during k, z2: s/i32 during k, p: raw/i32) -> () -> i32\n    s is owner or ref\n    origin k outlives static\n";

    // A call's result over a `var` b, whose region the call's region has for a source (SPEC 15.3.6), and erasures over it (PLAN G2297).
    private const string Id2 = "func id2(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\n";

    private const string CallOfVar = Id2 + "func need<T>(t: T) -> i32\n    T is Owned\n    return 0\nfunc takeFn(g: () -> i32) -> i32 => g()\nopen struct Base\n    protected init() => ()\nstruct Leaf<T>: Base\n    public init(): base() => ()\n" + Main +
        "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let t = id2(.Some(b))\n";

    // Two clauses for a function reference (PLAN G2331): one reads a region, the other need not.
    private const string RefBoth = "func refBoth<T, U>(t: T, u: U) -> i32\n    T is Owned\n    U is Copy\n    return 0\n";

    private const string OpenHeld = "    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        let g = g5<s/i32>\n";

    // `need` and a Type whose slot s is contravariant (a stored Function Type's input, SPEC 15.3.5): the reading-cycle rows (LR-cyc).
    private const string NeedSlot = "func need<T>(t: T) -> ()\n    T is Owned\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n" +
        "    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";

    // Slots of each variance, contravariant (C), covariant (D, Cell) and invariant (I), and calls whose result lies within a meet (both) or
    // one Origin (one): the rows of ALowerReadingsUpperEndOutlivesWhatItsRegionMustOutlive.
    private const string LowerReader = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
        "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" +
        "struct I {s}\n    public let both: (ref/i32 during s) -> ref/i32 during s\n    public init(both: (ref/i32 during s) -> ref/i32 during s) => self.both = both@move\n" +
        "struct Cell {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n    public func set(self: uniq/Self, w: ref/i32 during s) => self.v = w\n" +
        "func both(a: ref/i32, b: ref/i32) -> ref/i32 => a\nfunc one(a: ref/i32 during o, b: ref/i32 during o) -> ref/i32 during o => a\n";

    // A Closure over a `var` r with two bounds, p and a local's Borrow, whose body holds a clause: the rows of AClauseOverAnEnclosingRegionIsARow.
    private const string ClauseOver = See + "func f(p: ref/i32)\n    var q: i32 = 1\n    var r = p\n    let c = func [r] () -> i32\n";

    private const string ClauseEnd = "        return w\n    r = q@ref\n    let n = c()\n    see(n@ref)\n" + Main;

    // A call's and a constructor's Function Type parameter, the destinations of a named Closure value (the rows ag2v, ag7v).
    private const string TakeFn = "func takeFn(g: () -> i32) -> i32 => g()\n";

    private const string HoldFn = "struct H\n    public var f: () -> i32\n    public init(f: () -> i32)\n        self.f = f@move\n";

    // A Closure header over an enclosing `let` region r (the rows of AClosuresHeaderReadsARegionItCarriesAsItsValue): Box's slot takes the
    // header result's default, which reads r's region as its value exactly where the Closure carries it.
    private const string HeaderBox = "struct Box {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n";

    private const string HeaderLet = Main + "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    let r = p\n";

    private const string HeaderOf = "(k: Option<ref/i32 during r>) -> Box => $abort(\"no\")";

    private const string TakeG = "func takeG<T>(g: (Option<ref/i32 during static>) -> T) -> i32 => 0\n";

    // The same header over a `var` region r with candidate `static` so far, or over a `let` r bound to a body local's Borrow, and a body
    // that returns r in a Box (the rows of AClosuresHeaderDefaultIsJudgedOnceItsBodyIsBound and its invalid twins, R7-O2 O2-F).
    private const string HeaderVar = Main + "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n";

    private const string HeaderBorrow = Main + "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    let r = n@ref\n";

    private const string HeaderInit = "(k: Option<ref/i32 during r>) -> Box => Box.init(r)";

    private const string TakeG2 = "func takeG2<T>(g: (Option<ref/i32 during static>) -> T, x: i32) -> i32 => 0\n";

    // f with a caller's borrow s, and a body-local annotation's Function Type over the `var` r (the rows fsh*, bod2*, fty*; R7-O2 O2-F).
    private const string HeaderS = Main + "func f(p: ref/i32 during static, s: ref/i32) -> i32\n";

    private const string AnnotatedG = "    let g: (Option<ref/i32 during r>) -> Box = ";

    // A Function Item whose input's result names its universal o (SPEC 15.3.4), and a header with a conditional direct-borrow input y
    // (SPEC 15.4.3, 8.1.2): the rows fda2v/fda2n/fda3v and pm2v/pm2n/pm3v (R7-O2 O2-F, design §10.7's C3).
    private const string TakeO = "func take(h: (Option<ref/i32 during static>) -> Box during o, x: ref/i32 during o) -> i32 => 0\n";

    private const string PairG = Main + "func g<s/T>(p: ref/i32 during static, x: s/T) -> i32\n    s is owner or ref\n    T is Owned\n    let n: i32 = 1\n    var r = p\n";

    private const string PairOf = "(y: s/T during r, k: Option<ref/i32 during r>) -> Box => $abort(\"no\")";

    // The same g over a caller's application `x: s/i32` (its signature continues with x's annotation and g's result), and c's header
    // over an application input y, whose own outer-Origin slot a call images (SPEC 8.1.2, 15.6.4): the rows u1*, sj2, sj3 (ZC2-1).
    private const string AppG = Main + "func g<s/T>(p: ref/i32 during static, x: s/i32";

    private const string GBody = "\n    s is owner or ref\n    T is Owned\n    let n: i32 = 1\n    var r = p\n";

    private const string AppOf = "(y: s/i32, k: Option<ref/i32 during r>) -> Box => $abort(\"no\")";

    private const string AppPairOf = "(y: s/i32, k: Option<ref/i32 during r>) -> (Box, Box) => $abort(\"no\")";

    // The same g's signature over the original `x: s/T`, and c's header over the original `y: s/T`, whose outer Origin is g's o in the
    // borrow case (SPEC 8.1.1, 15.4.2): the rows pm4v, t4c, i1*, i2*, j1-j3, v2, T4 (ZC2-1).
    private const string OriginalG = Main + "func g<s/T>(p: ref/i32 during static, x: s/T";

    private const string OriginalOf = "(y: s/T, k: Option<ref/i32 during r>) -> Box => $abort(\"no\")";

    // A named function's header over its own original `x: s/T` (SPEC 15.4.3 rules 2 and 4; the rows h, h_n).
    private const string NamedH = Main + "func h<s/T>(x: s/T) -> Box\n    s is owner or ref\n";

    // A view D over one Origin and use's Array n, whose element x borrows; a maker mk over x whose `let` region y.s has no candidate (the
    // `.None` fixes none) and k, x during y.s, returning a Closure over k; g's use after n is written or before (the rows of
    // AReturnedClosureKeepsTheSourcesOfItsMakersValuelessRegion).
    private const string OneView = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n";

    private const string UseLocal = "func use() -> i32\n    var n: Array<i32> = [7, 8, 9]\n    let x = n[0]@ref\n";

    private const string NoCandidate = "        let b: Option<D{y}> = .None\n        let k: ref/i32 during y.s = x\n";

    private const string MakerOfK = "    let mk = func [x] ()\n" + NoCandidate + "        return func [k] () -> i32 => k@follow\n";

    private const string ReadLate = "    n = [1, 2, 3, 4]\n    let r1 = g()\n    return r1\n";

    private const string ReadFirst = "    let r1 = g()\n    n = [1, 2, 3, 4]\n    return r1\n";

    private const string WriteN = "ComparisonLoanConflict_Kd: n = [1, 2, 3, 4]";

    private const string WriteP = "ComparisonLoanConflict_Kd: p@follow = 5";

    // A returned Closure c that keeps a Borrow of a's element, and r, what it gives back (AReturnedClosureGivesBackWhatItKeepsWithItsLoans).
    private const string KeptArray = "func use() -> i32\n    let z: i32 = 5\n    var a: Array<i32> = [7, 8]\n    let s0 = z@ref\n";

    private const string MakerOfKept = "    let mk = func (p: ref/i32)\n        let last: Option<ref/i32 during p> = .Some(p)\n        return func [last] () -> Option<ref/i32 during p> => last\n" +
        "    var c = mk(a[0]@ref)\n    let r = c()\n";

    private const string MakerOfWritten = "    let mk = func [s0] ()\n        var t = mc()\n        var last: Option<ref/i32 during (t.s and s0)> = .None\n" +
        "        return func [var last] (w: ref/i32 during (t.s and s0)) -> Option<ref/i32 during (t.s and s0)>\n            let old = last\n            last = .Some(w)\n            return old\n" +
        "    var c = mk()\n    let u = c@uniq\n    _ = u(a[0]@ref)\n    let r = c(z@ref)\n";

    private const string WriteA = "    a = [1, 2, 3, 4]\n";

    private const string ReadKept = "    return match r\n        .Some(let o) => o@follow\n        .None => 0\n";

    // SPEC 15.8.2's table, an exclusive capture: "Reborrow of a captured exclusive reference ... in a Shared or Exclusive call, depends on
    // the call receiver", so while a result is live a second Exclusive call (7.7.3, 15.6.2), or a Move of the Closure, conflicts: an arrow
    // and a block body, only the first result used, a local's borrow, an elided Origin, a second capture, a Closure held in a Field, one
    // called through `uniq/F`, `[var v]` and `[v@move]`, an assigned `var`, a Move of the Closure, a Tuple part, an explicit Reborrow, a
    // Shared call's Reborrow, a Closure in a Closure's environment, a generic body. The local region's sources need not be the
    // signature's: one assigned after the capture, which the signature lacks, and two distinct ones. The rows the `let` forms and a stated
    // Origin have, which stay. A shared capture "keeps its external Origin", and the capture's Loans with it, so `x = 5` errs while r is
    // live: with and without a capture list, in a block whose Closure is dead, in a struct, in a Closure's environment. An owned Array
    // replaced under r is the use after destruction. A Consuming call "transfers its Origin and capability": a struct holding the shared
    // reference, an exclusive reference, and that one from a `let` binding. An Exclusive call whose body writes its `var` capture may
    // exchange it for the parameter it returns, and its result keeps the capture's Loan (15.6.4), as the Shared call's does whose body
    // returns the parameter: a signature's Origins alone say what a result keeps (the owner's O-1113 (A), PLAN G3008, superseding O-843
    // (A)). In h, v's region is one with its candidate q (15.6.5), and each call passes Loans along that equality, so the result at q
    // carries the Loan on `*v` that the capture carries. A Closure
    // read through another keeps all this: called in its environment, through a borrow of it, defined in its body, held in a Field of it.
    // An annotation `during r` names the region itself, and a call adds to it: stored in a `var` binding, and the argument the result may
    // hold though the body returns the capture. A result over a `var` region one of whose sources is a captured `let` local's value may
    // retain that capture, the local's region being its solved value (PLAN G492-a (ii); each accepted before): the body returning the
    // parameter, the source added after the Closure, two bodies deep, a call's region in the capture, a meet with a parameter Origin, a
    // Closure over the Closure.
    [Theory]
    [InlineData(OverParameter + Arrow + TwoLive, "let r2 = h()", "h")]
    [InlineData(OverParameter + "    var h = func [v] ()\n        return v\n" + TwoLive, "let r2 = h()", "h")]
    [InlineData(OverParameter + Arrow + "    let r = h()\n    let r2 = h()\n    r@follow = 1\n" + Main, "let r2 = h()", "h")]
    [InlineData("func f() -> ()\n    var x: i32 = 1\n    var v = x@uniq\n" + Arrow + TwoLive, "let r2 = h()", "h")]
    [InlineData("func f(value: uniq/i32) -> ()\n    var v = value@move\n" + Arrow + TwoLive, "let r2 = h()", "h")]
    [InlineData("func f(value: uniq/i32 during q, other: uniq/i32 during q) -> ()\n    var v = value@move\n    var w = other@move\n    var h = func [v, w] () => v\n" + TwoLive, "let r2 = h()", "h")]
    [InlineData("struct Keeper<F>\n    public var f: F\n    public init(f: F) => self.f = f@move\n" + OverParameter + "    var k = Keeper.init(func [v] () => v)\n    let r = k.f()\n    let r2 = k.f()\n    r@follow = 1\n    r2@follow = 2\n" + Main, "let r2 = k.f()", "k.f")]
    [InlineData(OverParameter + Arrow + "    let g = h@uniq\n    let r = g()\n    let r2 = g()\n    r@follow = 1\n    r2@follow = 2\n" + Main, "let r2 = g()", "g")]
    [InlineData(OverParameter + "    var h = func [var v] () => v\n" + TwoLive, "let r2 = h()", "h")]
    [InlineData(OverParameter + "    var h = func [v@move] () => v\n" + TwoLive, "let r2 = h()", "h")]
    [InlineData("func f(value: uniq/i32 during q, other: uniq/i32 during q) -> ()\n    var v = value@move\n    v = other@move\n" + Arrow + TwoLive, "let r2 = h()", "h")]
    [InlineData(OverParameter + Arrow + "    let r = h()\n    let moved = h@move\n    r@follow = 1\n" + Main, "let moved = h@move", "h")]
    [InlineData("func f(value: uniq/i32 during q) -> ()\n    var t = (value@move, true)\n    var h = func [t@move] () => t.0\n" + TwoLive, "let r2 = h()", "h")]
    [InlineData(OverParameter + "    var h = func [v] () => v@follow@uniq\n" + TwoLive, "let r2 = h()", "h")]
    [InlineData("func inspect<T>(value: ref/T) => ()\n" + OverParameter + "    var h = func [v] () => v@follow@ref\n    let r = h()\n    let moved = h@move\n    inspect(r)\n" + Main, "let moved = h@move", "h")]
    [InlineData(OverParameter + Arrow + "    var g = func [var h@move] () => h()\n    let r = g()\n    let r2 = g()\n    r@follow = 1\n    r2@follow = 2\n" + Main, "let r2 = g()", "g")]
    [InlineData("func f<T>(value: uniq/T during q, x: T) -> ()\n    T is Copy\n    var v = value@move\n" + Arrow + "    let r = h()\n    let r2 = h()\n    r@follow = x\n    r2@follow = x\n" + Main, "let r2 = h()", "h")]
    [InlineData("func f(value: uniq/i32 during p, other: uniq/i32 during q) -> ()\n    var v = value@move\n" + Arrow + "    let r = h()\n    let r2 = h()\n    r@follow = 1\n    r2@follow = 2\n    v = other@move\n" + Main, "let r2 = h()", "h")]
    [InlineData("func f(value: uniq/i32 during p, other: uniq/i32 during q, c: bool) -> ()\n    var v = value@move\n    if c\n        v = other@move\n" + Arrow + TwoLive, "let r2 = h()", "h")]
    [InlineData("func f(value: uniq/i32 during q) -> ()\n    let v = value\n" + Arrow + TwoLive, "let r2 = h()", "h")]
    [InlineData("func f() -> ()\n    var x: i32 = 1\n    let v = x@uniq\n" + Arrow + TwoLive, "let r2 = h()", "h")]
    [InlineData("func f(value: uniq/i32 during q) -> ()\n    var v: uniq/i32 during q = value@move\n" + Arrow + TwoLive, "let r2 = h()", "h")]
    [InlineData(OverLocal + Arrow + WriteLive, "x = 5", null)]
    [InlineData(OverLocal + "    var h = func () => v\n" + WriteLive, "x = 5", null)]
    [InlineData("func inspect<T>(value: ref/T) => ()\nfunc f() -> ()\n    var x: i32 = 1\n    var r: ref/i32 = x@ref\n    do\n        var v = x@ref\n        var h = func [v] () => v\n        r = h()\n    x = 5\n    inspect(r)\n" + Main, "x = 5", null)]
    [InlineData("struct View {a}\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\nfunc inspect<T>(value: ref/T) => ()\nfunc f() -> ()\n    var x: i32 = 1\n    var w = View.init(x@ref)\n    var h = func [w@move] () => w.r\n" + WriteLive, "x = 5", null)]
    [InlineData(OverLocal + Arrow + "    var g = func [h@move] () => h()\n    let r = g()\n    x = 5\n    inspect(r)\n" + Main, "x = 5", null)]
    [InlineData("func inspect<T>(value: ref/T) => ()\nfunc f() -> ()\n    var a: Array<i32> = [1, 2]\n    var v = a@ref\n" + Arrow + "    let r = h()\n    a = [3]\n    inspect(r)\n" + Main, "a = [3]", null)]
    [InlineData("struct View {a}\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\nfunc inspect<T>(value: ref/T) => ()\nfunc f() -> ()\n    var x: i32 = 1\n    var w = View.init(x@ref)\n    var h = func [w@move] () => w@move\n    let r = h@move()\n    x = 5\n    inspect(r.r)\n" + Main, "x = 5", null)]
    [InlineData("func f() -> ()\n    var x: i32 = 1\n    var v = x@uniq\n    var h = func [v@move] () => v@move\n    let r = h@move()\n    x = 5\n    r@follow = 1\n" + Main, "x = 5", null)]
    [InlineData("func f() -> ()\n    var x: i32 = 1\n    let v = x@uniq\n    var h = func [v@move] () => v@move\n    let r = h@move()\n    x = 5\n    r@follow = 1\n" + Main, "x = 5", null)]
    [InlineData("func f(value: uniq/i32 during q, other: uniq/i32 during q) -> ()\n    var v = value@move\n    var h = func [var v] (p: uniq/i32 during q) -> uniq/i32 during q\n        v@follow = 0\n        return p\n    let a = h(other)\n    v@follow = 3\n    a@follow = 1\n" + Main, "v@follow = 3", null)]
    [InlineData(See + "func t()\n    var x: i32 = 1\n    var r = x@ref\n    let inner = func [r] () => r\n    let outer = func [inner] () => inner()\n    let v = outer()\n    x = 2\n    see(v)\n" + Main, "x = 2", null)]
    [InlineData("func t()\n    var x: i32 = 1\n    var r = x@uniq\n    var inner = func [r] () => r\n    var outer = func [inner@uniq] () => inner@follow()\n    let a = outer()\n    let b = outer()\n    a@follow = 2\n    b@follow = 3\n" + Main, "let b = outer()", "outer")]
    [InlineData(See + "func t()\n    var x: i32 = 1\n    var r = x@ref\n    let outer = func [r] ()\n        let inner = func [r] () => r\n        return inner()\n    let v = outer()\n    x = 2\n    see(v)\n" + Main, "x = 2", null)]
    [InlineData("struct H<F>\n    public var f: F\n    public init(f: F)\n        self.f = f@move\n" + See + "func t()\n    var x: i32 = 1\n    var r = x@ref\n    let h = H.init(func [r] () => r)\n    let d = func [h@ref] () => h.f()\n    let v = d()\n    x = 2\n    see(v)\n" + Main, "x = 2", null)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    var r = a@ref\n    var c = func [var r] (p: ref/i32 during r) -> ref/i32 during r\n        r = p\n        return r\n    _ = c(b@ref)\n    b = 3\n    let v = c(a@ref)\n    see(v)\n" + Main, "b = 3", null)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    var r = a@ref\n    let c = func [r] (p: ref/i32 during r) -> ref/i32 during r => r\n    let v = c(b@ref)\n    b = 3\n    see(v)\n" + Main, "b = 3", null)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    var r = sa\n    r = sb\n    let c = func [sa] (p: ref/i32 during r) -> ref/i32 during r => p\n    let v = c(r)\n    a = 3\n    see(v)\n" + Main, "a = 3", null)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    var r = sa\n    let c = func [sa] (p: ref/i32 during r) -> ref/i32 during r => p\n    r = b@ref\n    let v = c(r)\n    a = 3\n    see(v)\n" + Main, "a = 3", null)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    var r = sa\n    r = b@ref\n    let outer = func [sa] (p: ref/i32 during r) -> ref/i32 during r\n        let w = sa\n        let inner = func [w] (q: ref/i32 during r) -> ref/i32 during r => q\n        return inner(p)\n    let v = outer(r)\n    a = 3\n    see(v)\n" + Main, "a = 3", null)]
    [InlineData("func id(p: ref/i32) -> ref/i32 during p => p\n" + See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    let x = id(sa)\n    var r = sa\n    r = b@ref\n    let c = func [x] (q: ref/i32 during r) -> ref/i32 during r => q\n    let v = c(r)\n    a = 3\n    see(v)\n" + Main, "a = 3", null)]
    [InlineData(See + "func f(q: ref/i32, k: bool)\n    var a: i32 = 1\n    let sa = a@ref\n    var r = q\n    if k => r = sa\n    let c = func [sa] (z: ref/i32 during r) -> ref/i32 during r => z\n    let v = c(q)\n    a = 3\n    see(v)\n" + Main, "a = 3", null)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    var r = sa\n    r = b@ref\n    let inner = func [sa] (z: ref/i32 during r) -> ref/i32 during r => z\n    let outer = func [inner] (z: ref/i32 during r) -> ref/i32 during r => inner(z)\n    let v = outer(r)\n    a = 3\n    see(v)\n" + Main, "a = 3", null)]
    [InlineData("func f(value: uniq/i32 during q, other: uniq/i32 during q) -> ()\n    var v = value@move\n    var h = func [v] (p: uniq/i32 during q) -> uniq/i32 during q => p\n    let a = h(other)\n    v@follow = 3\n    a@follow = 1\n" + Main, "v@follow = 3", null)]
    [InlineData("func f(value: uniq/i32 during q, other: uniq/i32 during q) -> ()\n    let v = value\n    var h = func [v] (p: uniq/i32 during q) -> uniq/i32 during q => p\n    let a = h(other)\n    v@follow = 3\n    a@follow = 1\n" + Main, "v@follow = 3", null)]
    public void AResultOverACapturedRegionKeepsTheReceiverAndTheCapture(string source, string context, string? subject)
        => MirTargetSide.Check(source, (DiagnosticCode.ComparisonLoanConflict_Kd, MirTargetSide.At(context, subject)));

    // The valid twins: one call, a first result dead at the second call (also the second alone used, and a later source), a shared capture's
    // two results, also over a Move of the Closure, a Copy result, a Shared call's two Reborrows, `v` after the last use of the Closure's
    // results, a result that is the parameter with its capture unused, a Consuming call's result dead before the write; each result over a
    // region a captured `let` local's value is a source of, dead before the write.
    [Theory]
    [InlineData(OverParameter + Arrow + "    let r = h()\n    r@follow = 1\n" + Main)]
    [InlineData(OverParameter + Arrow + "    let r = h()\n    r@follow = 1\n    let r2 = h()\n    r2@follow = 2\n" + Main)]
    [InlineData(OverParameter + Arrow + "    let r = h()\n    let r2 = h()\n    r2@follow = 2\n" + Main)]
    [InlineData("func f(value: uniq/i32 during p, other: uniq/i32 during q) -> ()\n    var v = value@move\n" + Arrow + "    let r = h()\n    r@follow = 1\n    let r2 = h()\n    r2@follow = 2\n    v = other@move\n" + Main)]
    [InlineData("func inspect<T>(value: ref/T) => ()\nfunc f(value: ref/i32 during q) -> ()\n    var v = value\n" + Arrow + "    let r = h()\n    let r2 = h()\n    inspect(r)\n    inspect(r2)\n" + Main)]
    [InlineData("func inspect<T>(value: ref/T) => ()\nfunc f(value: ref/i32 during q) -> ()\n    var v = value\n" + Arrow + "    let r = h()\n    let moved = h@move\n    inspect(r)\n" + Main)]
    [InlineData(OverParameter + "    var h = func [v] () => v@follow\n    let r = h()\n    let r2 = h()\n    _ = r + r2\n" + Main)]
    [InlineData("func inspect<T>(value: ref/T) => ()\n" + OverParameter + "    var h = func [v] () => v@follow@ref\n    let r = h()\n    let r2 = h()\n    inspect(r)\n    inspect(r2)\n" + Main)]
    [InlineData(OverParameter + Arrow + "    let r = h()\n    r@follow = 1\n    v@follow = 2\n" + Main)]
    [InlineData("func f(value: uniq/i32 during q, other: uniq/i32 during q, third: uniq/i32 during q) -> ()\n    var v = value@move\n    var h = func [v] (p: uniq/i32 during q) -> uniq/i32 during q => p\n    let a = h(other)\n    let b = h(third)\n    a@follow = 1\n    b@follow = 2\n" + Main)]
    [InlineData("func f() -> ()\n    var x: i32 = 1\n    var v = x@uniq\n    var h = func [v@move] () => v@move\n    let r = h@move()\n    r@follow = 1\n    x = 5\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    var r = sa\n    r = sb\n    let c = func [sa] (p: ref/i32 during r) -> ref/i32 during r => p\n    let v = c(r)\n    see(v)\n    a = 3\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    var r = sa\n    let c = func [sa] (p: ref/i32 during r) -> ref/i32 during r => p\n    r = b@ref\n    let v = c(r)\n    see(v)\n    a = 3\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    var r = sa\n    r = b@ref\n    let outer = func [sa] (p: ref/i32 during r) -> ref/i32 during r\n        let w = sa\n        let inner = func [w] (q: ref/i32 during r) -> ref/i32 during r => q\n        return inner(p)\n    let v = outer(r)\n    see(v)\n    a = 3\n" + Main)]
    [InlineData("func id(p: ref/i32) -> ref/i32 during p => p\n" + See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    let x = id(sa)\n    var r = sa\n    r = b@ref\n    let c = func [x] (q: ref/i32 during r) -> ref/i32 during r => q\n    let v = c(r)\n    see(v)\n    a = 3\n" + Main)]
    [InlineData(See + "func f(q: ref/i32, k: bool)\n    var a: i32 = 1\n    let sa = a@ref\n    var r = q\n    if k => r = sa\n    let c = func [sa] (z: ref/i32 during r) -> ref/i32 during r => z\n    let v = c(q)\n    see(v)\n    a = 3\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    var r = sa\n    r = b@ref\n    let inner = func [sa] (z: ref/i32 during r) -> ref/i32 during r => z\n    let outer = func [inner] (z: ref/i32 during r) -> ref/i32 during r => inner(z)\n    let v = outer(r)\n    see(v)\n    a = 3\n" + Main)]
    public void ACapturedRegionConflictsWithNothingLive(string source) => MirTargetSide.Check(source);

    // SPEC 15.3.6, 15.6.4 (the consent review's B1): a local has one region, the meet of all its sources, and a meet outlives what all its
    // sources do, so a result naming one source of several cannot hold the capture and keeps
    // none of its Loans: a source added after the capture, one before it, either order of a replaced source, two parameters' exclusive
    // references, `static` beside a local Borrow, a Closure that reads its capture, a Consuming call, a Closure over a Closure, one in a Field.
    // The same where a source is a `let` local, whose region is its solved value (PLAN G492-a (ii)): added after the capture, beside a
    // parameter; and a capture over a third local that is no source of the result's region, which the result cannot hold either.
    [Theory]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let s = b@ref\n    var r = a@ref\n    let c = func [r] (p: ref/i32 during s) -> ref/i32 during s => p\n    r = s\n    let v = c(s)\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let s = b@ref\n    let u = a@ref\n    var r = u\n    r = s\n    let c = func [r] (p: ref/i32 during u) -> ref/i32 during u => p\n    let v = c(u)\n    b = 3\n    see(v)\n    see(b@ref)\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let s = b@ref\n    var r = s\n    r = a@ref\n    let c = func [r] (p: ref/i32 during s) -> ref/i32 during s => p\n    let v = c(s)\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "func f(q: ref/i32, k: bool)\n    var a: i32 = 1\n    var r = q\n    if k => r = a@ref\n    let c = func [r] (p: ref/i32 during q) -> ref/i32 during q => p\n    let v = c(q)\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData("func f(value: uniq/i32 during p, other: uniq/i32 during q, m: uniq/i32 during p, k: bool)\n    var v = value@move\n    if k => v = other@move\n    var h = func [v] (z: uniq/i32 during p) -> uniq/i32 during p => z\n    let a = h(m)\n    v@follow = 3\n    a@follow = 1\n" + Main)]
    [InlineData(See + "func t(s: ref/i32 during static, k: bool)\n    var a: i32 = 1\n    var r = s\n    if k => r = a@ref\n    let c = func [r] (p: ref/i32 during static) -> ref/i32 during static => p\n    let v = c(s)\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "func pick(q: ref/i32, k: bool) -> ref/i32 during q\n    var a: i32 = 1\n    var r = q\n    if k => r = a@ref\n    let log = func [r] (p: ref/i32 during q) -> ref/i32 during q\n        see(r)\n        return p\n    let v = log(q)\n    a = 3\n    return v\n" + Main)]
    [InlineData(See + "func consumeText(s: string) => ()\nfunc f(q: ref/i32, k: bool)\n    var a: i32 = 1\n    var r = q\n    if k => r = a@ref\n    let t = \"x\"\n    let c = func [r, t@move] (p: ref/i32 during q) -> ref/i32 during q\n        consumeText(t@move)\n        return p\n    let v = c@move(q)\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "func f(q: ref/i32, k: bool)\n    var a: i32 = 1\n    var r = q\n    if k => r = a@ref\n    let inner = func [r] (p: ref/i32 during q) -> ref/i32 during q => p\n    let outer = func [inner] (p: ref/i32 during q) -> ref/i32 during q => inner(p)\n    let v = outer(q)\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "struct H<F>\n    public var f: F\n    public init(f: F)\n        self.f = f@move\nfunc f(q: ref/i32, k: bool)\n    var a: i32 = 1\n    var r = q\n    if k => r = a@ref\n    let h = H.init(func [r] (p: ref/i32 during q) -> ref/i32 during q => p)\n    let v = h.f(q)\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let sa = a@ref\n    let sb = b@ref\n    var r = sa\n    let c = func [r] (p: ref/i32 during sb) -> ref/i32 during sb => p\n    r = sb\n    let v = c(sb)\n    a = 3\n    see(v)\n" + Main)]
    [InlineData(See + "func f(q: ref/i32, k: bool)\n    var a: i32 = 1\n    let sa = a@ref\n    var r = q\n    if k => r = sa\n    let c = func [r] (z: ref/i32 during q) -> ref/i32 during q => z\n    let v = c(q)\n    a = 3\n    see(v)\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    var d: i32 = 4\n    let sd = d@ref\n    var r = a@ref\n    r = b@ref\n    let c = func [sd] (p: ref/i32 during r) -> ref/i32 during r => p\n    let v = c(r)\n    d = 5\n    see(v)\n" + Main)]
    public void AResultNamingOneSourceCannotHoldTheCapture(string source) => MirTargetSide.Check(source);

    // SPEC 15.3.6, 15.6.4, 15.6.5 (DECISIONS: G570; G553's limit under the owner's O-51 and O-52, which it removes): the region is one meet,
    // so a position naming a source of several holds no capture of the region, whenever the bound arrives: two Closures over one `var` (k2),
    // a bound after the literal with the capture's Loan elsewhere (v7) and its exclusive form (v7u), a literal in a `while`, a `for`, a position
    // over a local, a `defer` with a bound below it (z57, z64, z34, z67). A contract read while the body binds is no contract of the final
    // region: with a parameter's region, an erasure's read of the literal changes nothing (e1) against its twin with no erasure (e1n).
    [Theory]
    [InlineData(See + "func both<A, B, T>(x: ref/A, y: ref/B, t: T) -> T\n    return t@move\nfunc t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let s = a@ref\n    var r = s\n    let c1 = func [r] () => r\n    r = b@ref\n    let c2 = func [r] () => r\n    let v = both(c1@ref, c2@ref, s)\n    b = 3\n    see(v)\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    var c: i32 = 3\n    let s = a@ref\n    let w = b@ref\n    var r = s\n    let h = func [r, w] (p: ref/i32 during s) -> ref/i32 during s => p\n    let v = h(s)\n    r = c@ref\n    b = 3\n    see(v)\n    see(r)\n" + Main)]
    [InlineData("func t(value: uniq/i32 during q, other: uniq/i32 during q, third: uniq/i32 during z)\n    var v = value@move\n    var h = func [v] (p: uniq/i32 during q) -> uniq/i32 during q => p\n    let a = h(other)\n    v@follow = 3\n    a@follow = 1\n    v = third@move\n" + Main)]
    [InlineData(See + "func f(q: ref/i32, n: i32)\n    var a: i32 = 1\n    var r = q\n    var v = q\n    var i: i32 = 0\n    while i < n\n        let c = func [r] (p: ref/i32 during q) -> ref/i32 during q => p\n        v = c(q)\n        r = a@ref\n        i += 1\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "func f(q: ref/i32)\n    var a: i32 = 1\n    var r = q\n    var v = q\n    for n in 0..2\n        let c = func [r] (p: ref/i32 during q) -> ref/i32 during q => p\n        v = c(q)\n        r = a@ref\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let u = a@ref\n    let s = b@ref\n    var r = s\n    var v = s\n    var i: i32 = 0\n    while i < 2\n        let c = func [r] (p: ref/i32 during s) -> ref/i32 during s => p\n        v = c(s)\n        r = u\n        i += 1\n    a = 3\n    see(v)\n    see(a@ref)\n" + Main)]
    [InlineData(See + "func f(q: ref/i32)\n    var a: i32 = 1\n    var r = q\n    var v = q\n    defer\n        let c = func [r] (p: ref/i32 during q) -> ref/i32 during q => p\n        v = c(q)\n        a = 3\n        see(v)\n        see(a@ref)\n    r = a@ref\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    var d: i32 = 3\n    let s = a@ref\n    var r = s\n    let c = func (x: ref/i32 during r, p: ref/i32 during s) -> ref/i32 during s => p\n    let f: (ref/i32 during r, ref/i32 during s) -> ref/i32 during s = c\n    r = d@ref\n    let v = c(b@ref, s)\n    b = 3\n    see(v)\n    see(r)\n" + Main)]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    var d: i32 = 3\n    let s = a@ref\n    var r = s\n    let c = func (x: ref/i32 during r, p: ref/i32 during s) -> ref/i32 during s => p\n    r = d@ref\n    let v = c(b@ref, s)\n    b = 3\n    see(v)\n    see(r)\n" + Main)]
    public void APositionNamingOneSourceHoldsNoCaptureWheneverTheBoundArrives(string source) => MirTargetSide.Check(source);

    // SPEC 15.6.4 (DECISIONS: G570, a named move): a local region's atom reaches its sources in any contract, a named generic call's too, so
    // a `var` over one source is read as its `let` twin, per argument (d2's reasoning). PLAN G935 (the owner's O-360 (a), RG1's second
    // half): keep's result, of its own U, holds u (s, a's Loan) and no read through t, a T, which no premise makes a U, so v carries no
    // Loan on b and both rows are valid (relabelled from the instantiated reading); the var/let reading is pinned where it decides a row
    // in the callee's terms by the rows that follow it in G570's unit.
    [Theory]
    [InlineData(See + "func keep<T, U>(t: ref/T, u: U) -> U\n    return u@move\nfunc t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let s = a@ref\n    var x = s\n    var w = b@ref\n    var h = (x, w)\n    let v = keep(h@ref, s)\n    b = 3\n    see(v)\n" + Main)]
    [InlineData(See + "func keep<T, U>(t: ref/T, u: U) -> U\n    return u@move\nfunc t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let s = a@ref\n    let x = s\n    let w = b@ref\n    let h = (x, w)\n    let v = keep(h@ref, s)\n    b = 3\n    see(v)\n" + Main)]
    public void AGenericCallReadsAVarOverOneSourceAsItsLetTwin(string source)
        => MirTargetSide.Check(source);

    // G570's purpose where the retention stands in the callee's terms (PLAN G935): readT's result, a borrow formed through t (SPEC
    // 15.6.4), reaches h, which holds w, a `var` over b's shared borrow (x5r) or its `let` twin (x5lr); v is used after `b = 3`, so the
    // write conflicts in both.
    [Theory]
    [InlineData("func seeT<T>(p: T) => ()\nfunc readT<T>(t: ref/T) -> ref/T during t => t\nfunc t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let s = a@ref\n    var x = s\n    var w = b@ref\n    var h = (x, w)\n    let v = readT(h@ref)\n    b = 3\n    seeT(v)\n" + Main)]
    [InlineData("func seeT<T>(p: T) => ()\nfunc readT<T>(t: ref/T) -> ref/T during t => t\nfunc t()\n    var a: i32 = 1\n    var b: i32 = 2\n    let s = a@ref\n    let x = s\n    let w = b@ref\n    let h = (x, w)\n    let v = readT(h@ref)\n    b = 3\n    seeT(v)\n" + Main)]
    public void AResultBorrowedThroughAVarOverOneSourceIsReadAsItsLetTwin(string source)
        => MirTargetSide.Check(source, (DiagnosticCode.ComparisonLoanConflict_Kd, MirTargetSide.At("b = 3", null)));

    // SPEC 10.1, 8.3.3, 15.2.3, 15.3.6 (DECISIONS: G572 U2a): an Unknown at step 5 is an obligation judged after every body is bound, when a
    // local region's bounds are complete, so `T is Owned` over a region whose bounds are all `static` holds: a bound over a Closure's result
    // (s1), a constructor's bound (s4), a local (g4), beside a waiting Closure argument (w1) and through a method (w1m). The rows left
    // AConstraintOverAnEnclosingRegionIsARecordedLimit (s1, s4), valid by SPEC 15.2.3 (Q13: a valid program rejected before). x `static` above
    // a meet whose other operand the premises make `static` (meetvarrun-v; PLAN G2080).
    [Theory]
    [InlineData("func need<T>(x: T)\n    T is Owned\nfunc f(s: ref/i32 during static)\n    var r = s\n    let c = func [r] () => r\n    need(c())\n" + Main)]
    [InlineData(See + "struct Box<T>\n    public var v: T\n    public init(v: T)\n        T is Owned\n        self.v = v@move\nfunc f(s: ref/i32 during static)\n    var r = s\n    let c = func [r] () => r\n    let b = Box.init(c())\n    see(b.v)\n" + Main)]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc t(x: ref/i32 during static)\n    var s = x\n    need(s)\n" + Main)]
    [InlineData("func apply<T>(t: T, f: (T) -> ()) -> ()\n    T is Owned\n    return\nfunc t(x: ref/i32 during static)\n    var s = x\n    apply(s, func (v) => ())\n" + Main)]
    [InlineData("struct K\n    public init() => ()\n    public func need<T>(self: ref/Self, t: T) -> ()\n        T is Owned\n        ()\nfunc t(x: ref/i32 during static)\n    let k = K.init()\n    var s = x\n    k.need(s)\n" + Main)]
    [InlineData(NeedSlot + "func t(p: ref/i32 during static, q: ref/i32)\n    origin q outlives static\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let g: ref/i32 during q = z\n    a = z\n    need(z)\n" + Main)] // b1-q-v: V (SPEC 15.2.3, 15.3.6): a is no proven lower bound of x.s, but q is proven to outlive it from the premise alone, so x.s = q and z is Owned
    [InlineData(NeedSlot + "func t(p: ref/i32 during static)\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let g: ref/i32 during static = z\n    a = z\n    need(z)\n" + Main)] // b1-static-v: V (SPEC 15.3.6): a is no proven lower bound of x.s, `static` outlives every Origin, so x.s = static
    [InlineData(NeedSlot + "func t(p: ref/i32 during static)\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = a\n    a = z\n    need(z)\n" + Main)] // l8-keep-static: V (SPEC 15.3.6): a and x.s are one outlives variable, solved as invariant, its covariant candidate `static`
    [InlineData(NeedSlot + "func t(p: ref/i32 during static)\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    var k: Option<C{y}> = .None\n    let z: ref/i32 during x.s = a\n    let w: ref/i32 during y.s = z\n    a = w\n    need(z)\n" + Main)] // l9: V (SPEC 15.3.6): a, x.s and y.s are one outlives variable whose covariant candidate is `static`
    [InlineData(NeedSlot + "func t(p: ref/i32 during static, q: ref/i32)\n    origin q outlives static\n    var h: Option<C{x}> = .None\n    var k: Option<C{y}> = .None\n    let z: ref/i32 during x.s = p\n    let l: ref/i32 = z\n    let w: ref/i32 during y.s = z\n    let g: ref/i32 during q = w\n    var b: ref/i32 = l\n    b = w\n    need(z)\n" + See + Main)] // q13-exit: V (SPEC 15.3.6; the owner's O-730 (A)): x.s outlives y.s, y.s outlives q, and q is `static`
    [InlineData(NeedSlot + "func t(p: ref/i32 during static)\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    var k: Option<C{y}> = .None\n    let w: ref/i32 during y.s = p\n    let z: ref/i32 during x.s = a\n    let v: ref/i32 during x.s = w\n    a = z\n    need(a)\n" + Main)] // r3b1: V (SPEC 15.3.6): x.s and y.s have no candidate and give a nothing, so a is `static`, as without them
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> () -> i32\n    origin t outlives static\n    origin x outlives static\n    var u: ref/i32 = s\n    let m: ref/i32 during (u and t) = x\n    return keep(m, rd)\n" + Main)] // meetvarrun-v
    [InlineData(Keep + "func id(x: ref/i32 during a) -> ref/i32 during a => x\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    origin t outlives static\n    origin x outlives static\n    unsafe\n        let u = s\n        let m: ref/i32 during (u and t) = x\n        let r = id(m)\n        return keep(r, rd)\n" + Main)] // meetid-v: meetid-i with a `static` source in the Borrow's place
    public void AStaticOnlyRegionIsOwnedOnceEveryBodyIsBound(string source) => MirTargetSide.Check(source);

    // SPEC 10.1, 15.2.3: the invalid twins, a later local source, so the region is not `static` and the obligation fails at the call (h5, and
    // w1n beside a waiting argument), and a raw Borrow's anchor carried into a Closure through a pointer that states no Origin, a fixed
    // Origin with no premise there (SPEC 15:914; PLAN G1526 P2a so1). x held during a raw shared borrow's region, which is never Owned in its
    // own body (ARawBorrowIsNeverOwnedInItsOwnBody; PLAN G1997): own-i, a later line (ownlate-i), a constructor (ownbox-i), and a
    // generic body that keeps the reference past its source's end, returned (a1), in a `var` outside the block (a2) or in a container (a3):
    // each read ended storage natively before (g1997/atk2). An operand the premises make `static` leaves a meet (SPEC 15.2.2; PLAN G2080), so
    // `x outlives (u and t)` makes x u's source: meetx-i, meetvar-i, meetvarrun-i, meetrun-i (g1997/review-c2: natively 0 for 57, 0 for 55 before) and fold-i.
    [Theory]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc t(x: ref/i32 during static)\n    var a: i32 = 1\n    var s = x\n    need(s)\n    s = a@ref\n    see(s)\n" + See + Main, "need(s)")]
    [InlineData("func apply<T>(t: T, f: (T) -> ()) -> ()\n    T is Owned\n    return\nfunc t(x: ref/i32 during static)\n    var a: i32 = 1\n    var s = x\n    apply(s, func (v) => ())\n    s = a@ref\n    see(s)\n" + See + Main, "apply(s, func (v) => ())")]
    [InlineData("func need<T>(value: T) -> i64\n    T is Owned\n    return 0\nfunc f(p: raw/i64) -> i64\n    unsafe\n        let a = (*p)@ref\n        let g = func [a] () -> i64 => need(a)\n    return 0\n" + Main, "need(a)")]
    [InlineData(NeedSlot + "func t(p: ref/i32)\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    a = z\n    need(z)\n" + Main, "need(z)")] // b1-static-i: I (SPEC 15.3.6): {a}, {x.s} is a reading cycle, so a is no proven lower bound and x.s has no candidate
    [InlineData(NeedSlot + "func t(p: ref/i32)\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = a\n    a = z\n    need(z)\n" + Main, "need(z)")] // l8-keep: I (SPEC 15.3.6, 15.2.3): x.s = a = p, which is not `static`
    [InlineData(NeedSlot + "func f(p: ref/i32)\n    var a: ref/i32 = p\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    a = z\n    need(a)\n" + Main, "need(a)")] // l6-keep: I (SPEC 15.3.6, 15.2.3): a = (p and x.s), and p is not `static`
    [InlineData(NeedSlot + "func f(p: ref/i32)\n    var h: Option<C{x}> = .None\n    var k: Option<C{y}> = .None\n    let z: ref/i32 during x.s = p\n    let w: ref/i32 during y.s = z\n    let u: ref/i32 during x.s = w\n    need(z)\n" + Main, "need(z)")] // l7-keep: I (SPEC 15.3.6): x.s and y.s are one contravariant variable with no lower bound outside it, so it has no candidate
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        need(m)\n" + Main, "need(m)")]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        var k: ref/i32 during u = u@follow@ref\n        var i = 0\n        while i < 2\n            need(k)\n            k = x\n            i += 1\n" + Main, "need(k)")]
    [InlineData("struct OwnBox<T>\n    T is Owned\n    let v: T\n    public init(v: T) => self.v = v@move\nfunc f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref/i32 during t\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        let r = OwnBox.init(m)\n        return t\n" + Main, "OwnBox.init(m)")]
    [InlineData(Keep + "func f(x: ref/i32, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        return keep(m, rd)\nfunc make(p: raw/i32) -> () -> i32\n    let own: i32 = 41\n    return f(own@ref, p)\n" + Main, "keep(m, rd)")]
    [InlineData("func put<T>(slot: uniq/(() -> i32), x: T, rd: (T) -> i32)\n    T is Owned\n    T is Copy\n    slot@follow = func [x, rd@move] () => rd(x)\nfunc zero() -> i32 => 0\nfunc rd(r: ref/i32) -> i32 => r@follow\nfunc f(x: ref/i32, p: raw/i32) -> () -> i32\n    var out: () -> i32 = zero\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        put(out@uniq, m, rd)\n    return out@move\n" + Main, "put(out@uniq, m, rd)")]
    [InlineData("func keepIn<T>(xs: uniq/Array<() -> i32>, x: T, rd: (T) -> i32)\n    T is Owned\n    T is Copy\n    xs.append(func [x, rd@move] () => rd(x))\nfunc rd(r: ref/i32) -> i32 => r@follow\nfunc f(xs: uniq/Array<() -> i32>, x: ref/i32, p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        keepIn(xs, m, rd)\n" + Main, "keepIn(xs, m, rd)")]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, t: ref/i32, p: raw/i32)\n    origin t outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during (u and t) = x\n        need(m)\n" + Main, "need(m)")] // meetx-i
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static)\n    origin t outlives static\n    var u: ref/i32 = s\n    let m: ref/i32 during (u and t) = x\n    need(m)\n" + Main, "need(m)")] // meetvar-i
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> () -> i32\n    origin t outlives static\n    var u: ref/i32 = s\n    let m: ref/i32 during (u and t) = x\n    return keep(m, rd)\n" + Main, "keep(m, rd)")] // meetvarrun-i
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, p: raw/i32) -> () -> i32\n    origin t outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during (u and t) = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // meetrun-i
    [InlineData(Keep + "func id(x: ref/i32 during a) -> ref/i32 during a => x\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    origin t outlives static\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during (u and t) = x\n        let r = id(m)\n        return keep(r, rd)\n" + Main, "keep(r, rd)")] // meetid-i: what leaves the meet gives the call's region nothing (blind .70, 1225el: prem-id-xs-own)
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static)\n    origin t outlives static\n    var u: ref/i32 = s\n    let m: ref/i32 during (u and t) = x\n    need(u)\n" + Main, "need(u)")] // fold-i
    public void AnOwnedRegionWithALaterSourceIsUnproven(string source, string context)
        => MirTargetSide.Check(source, (DiagnosticCode.UnprovenConstraint_Kd, MirTargetSide.At(context, null)));

    // SPEC 15.2.3, 15.3.6, 15.6.5 (the owner's O-766 (B), O-770 (B2), O-822 (B); PLAN G2081): the region of a raw Place's shared Borrow has no
    // candidate in the body that forms it, whatever the body's relations put above it, so no value held during it is Owned there (an
    // UnprovenConstraint_Kd at the question): the Borrow itself (a temporary, a method's result), a value held during it with x `static`
    // or not, in a `var` with no other source, a struct, a view, a meet (with a `static` parameter, a `var`'s region, a second Borrow), in a
    // nested body, in a generic body's keep, and whose `during static` is written past the question (f-exp-i). Each row whose x is not
    // `static` reads ended storage where it is accepted (g1997/atk2; b-closanc-i read 32759 for 63: g2080-anchor, g1997/review-b-g2080w).
    // A call's region left open by a waiting argument beside a pair limit (Open) reads its sources, such a Borrow or a value held during it
    // among them, each region of a meet alike (two-open-i); PLAN G2274 read the Borrow by what its body holds during it (x read 32758 for 7), which
    // accepted v-raw-tmp-i and v-raw-xs-i. A call's region over a raw Borrow, which has that Borrow's region for value (O-747 (A)), likewise
    // (late*-i, ring-i: PLAN G2297 related x to the Borrow's reading, late-i natively -842150451 for 7; late-xs-i and ring-xs-i, x `static`,
    // were accepted). A variable with another source: the next method.
    [Theory]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, p: raw/i32)\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        need(m)\n" + Main, "need(m)")] // own-v
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, p: raw/i32)\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        var k: ref/i32 during u = u@follow@ref\n        var i = 0\n        while i < 2\n            need(k)\n            k = x\n            i += 1\n" + Main, "need(k)")] // ownlate-v
    [InlineData("struct OwnBox<T>\n    T is Owned\n    let v: T\n    public init(v: T) => self.v = v@move\nfunc f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref/i32 during t\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        let r = OwnBox.init(m)\n        return t\n" + Main, "OwnBox.init(m)")] // ownbox-v
    [InlineData(Keep + "func f(x: ref/i32, p: raw/i32) -> () -> i32\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // a1-v
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        need(u)\n" + Main, "need(u)")] // ownone-v
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, t: ref/i32, p: raw/i32)\n    origin t outlives static\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during (u and t) = x\n        need(m)\n" + Main, "need(m)")] // meetx-v
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32, p2: raw/i32) -> () -> i32\n    var v: ref/i32 = s2\n    let h = func [x, v, p] () -> () -> i32\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during (u and v) = x\n            return keep(m, rd)\n    return h()\n" + Main, "keep(m, rd)")] // b-closanc-i
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32, p2: raw/i32) -> () -> i32\n    origin x outlives static\n    var v: ref/i32 = s2\n    let h = func [x, v, p] () -> () -> i32\n        unsafe\n            let u = (*p)@ref\n            let m: ref/i32 during (u and v) = x\n            return keep(m, rd)\n    return h()\n" + Main, "keep(m, rd)")] // b-closanc-v2
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(p: raw/i32)\n    unsafe\n        need((*p)@ref)\n" + Main, "need((*p)@ref)")] // a-temp-i
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct R\n    public let v: i32\n    public init(v: i32) => self.v = v\n    public func g(self: ref/Self) -> ref/i32 during self => self.v@ref\nfunc f(p: raw/R)\n    unsafe\n        need((*p).g())\n" + Main, "need((*p).g())")] // n-recv-i
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32, p2: raw/i32) -> i32\n    origin x outlives static\n    unsafe\n        var w: ref/i32 = s\n        let u = (*p)@ref\n        let k0: ref/i32 during u = w\n        w = u\n        var v: ref/i32 = s2\n        let m: ref/i32 during (u and v) = x\n        need(m)\n        return 0\n" + Main, "need(m)")] // b-cyc2-v
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct S {a}\n    Self is Copy\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a) => self.p = p\nfunc f(p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        let k = S.init(u)\n        need(k)\n" + Main, "need(k)")] // d-structl-i
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(p: raw/i32)\n    let g = func [p] ()\n        unsafe\n            let u = (*p)@ref\n            need(u)\n    g()\n" + Main, "need(u)")] // e-in-i
    [InlineData("open struct Base\n    public init() => ()\n    public func read(self: objref/Self) -> i32 => 7\nstruct Leaf<T> : Base\n    public let v: T\n    public init(v: T) : base() => self.v = v@move\nfunc f(p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        let o = Leaf.init(u)@obj\n        let r = o@objref/Base\n" + Main, "o@objref/Base")] // q-view-i
    [InlineData(Keep + Id2 + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        let t = id2(.Some(u))\n        let m: ref/i32 during t = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // late-xs-i
    [InlineData(Keep + Id2 + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let t = id2(.Some(u))\n        let m: ref/i32 during t = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // late-i
    [InlineData(Keep + Id2 + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let t = id2(.Some(id2(.Some(u))))\n        let m: ref/i32 during t = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // latechain-i
    [InlineData(Keep + Id2 + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        var b = u\n        let t = id2(.Some(b))\n        let m: ref/i32 during t = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // latevar-i
    [InlineData(Keep + Id2 + "func j1(r: ref/i32 during q, o: Option<ref/i32 during q>) -> ref/i32 during q => r\nfunc f(y: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let t = id2(.Some(u))\n        let x = j1(u, .Some(y))\n        let m: ref/i32 during t = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // latecall-i
    [InlineData(Keep + Id2 + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let v = (*p)@ref\n        let r: ref/i32 during u = v\n        let w: ref/i32 during v = u\n        let t = id2(.Some(u))\n        let m: ref/i32 during t = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // ring-i
    [InlineData(Keep + Id2 + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        let v = (*p)@ref\n        let r: ref/i32 during u = v\n        let w: ref/i32 during v = u\n        let t = id2(.Some(u))\n        let m: ref/i32 during t = x\n        return keep(m, rd)\n" + Main, "keep(m, rd)")] // ring-xs-i
    [InlineData("func own<T>(x: T) -> T\n    T is Owned\n    return x@move\nfunc f(p: raw/i32)\n    unsafe\n        let v: ref/i32 during static = own((*p)@ref)\n" + Main, "own((*p)@ref)")] // f-exp-i
    [InlineData(Open + "    unsafe\n        let g = g5<s/i32>\n        let t = g(.Some((*p)@ref), z@move)\n        return keep(t, rd)\n" + Main, "keep(t, rd)")] // v-raw-tmp-i
    [InlineData(Open + "    origin x outlives static\n" + OpenHeld + "        let t = g(.Some(m), z@move)\n        return keep(t, rd)\n" + Main, "keep(t, rd)")] // v-raw-xs-i
    [InlineData("func pick(a: ref/i32 during a1, b: ref/i32 during b1) -> ref/i32 during (a1 and b1) => a\n" + Open + "    unsafe\n        let g = g5<s/i32>\n        let t = g(.Some(sv), z@move)\n        let t2 = g(.Some((*p)@ref), z2@move)\n        return keep(pick(t, t2), rd)\n" + Main, "keep(pick(t, t2), rd)")] // two-open-i
    public void ARawBorrowIsNeverOwnedInItsOwnBody(string source, string context)
        => MirTargetSide.Check(source, (DiagnosticCode.UnprovenConstraint_Kd, MirTargetSide.At(context, null)));

    // SPEC 15.3.6 ("What a bound gives"), 15.2.3 (the owner's O-1140 (A), beside his O-822 (B) and O-848 (V); PLAN G2090, no. 2): that region gives a
    // variable with another source nothing, in either order of the declarations (c-after, c-before), so where the other source is `static` the
    // variable is, and is Owned, the length written (c-way, c-read) or not; the Borrow itself stays unproven (ownone-v above). What the storage of p
    // lasts for is owed by the unsafe code that formed the Borrow (5.2.2). What is stored must outlive `static`: a value held during the Borrow does
    // where x does (-v, c-before-xs-v), and is told at its value where nothing says so of x (-i). `unowned`: the call's own failure beside it, in
    // another case (SPEC 23.1.2): where s is ref, k bounds t too, which x must outlive; where s is owner, t has the Borrow alone (v-raw-x-i, v-hop-x-i).
    // Through a `var` w the argument is w's region, not m's: "the relation that leads into its last end fails" (15.6.5), so x fails where w, which has the
    // candidate `static`, takes m (d-late-x-i), and nowhere but at the call's own Constraint where m alone bounds w (d-onew-x-i). `owed`: each value and its place in it ("": all of it).
    [Theory]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(s: ref/i32 during static, p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        var w = s\n        w = u\n        need(w)\n" + Main, null)] // c-after
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(s: ref/i32 during static, p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        var w = s\n        need(w)\n        w = u\n" + Main, null)] // c-asked-first: the second question, once the store is recorded
    [InlineData(Keep + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    origin x outlives static\n    unsafe\n        var w: ref/i32 = s\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        w = m\n        return keep(w, rd)\n" + Main, null)] // c-before-xs-v
    [InlineData(Keep + "func f(s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        var w = s\n        let u = (*p)@ref\n        w = u\n        return keep(w, rd)\n" + Main, null)] // c-before: the same in the other order
    [InlineData(Keep + "func f(s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        let u: ref/i32 during static = (*p)@ref\n        var w = s\n        w = u\n        return keep(w, rd)\n" + Main, null)] // c-way: the length written at the Borrow
    [InlineData(Keep + "func f(s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        var w: ref/i32 during static = s\n        let u = (*p)@ref\n        w = u\n        return keep(w, rd)\n" + Main, null)] // c-read: at the variable
    [InlineData(Keep + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        var w: ref/i32 = s\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        w = m\n        return keep(w, rd)\n" + Main, null, "w = m", "m")] // c-before-x-i: PLAN G2267's guard too
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32) -> () -> i32\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        var v: ref/i32 = s2\n        let m: ref/i32 during (u and v) = x\n        var w: ref/i32 = s\n        w = m\n        return keep(w, rd)\n" + Main, null)] // keep-raw-anchor-varstore-v
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        var v: ref/i32 = s2\n        let m: ref/i32 during (u and v) = x\n        var w: ref/i32 = s\n        w = m\n        return keep(w, rd)\n" + Main, null, "w = m", "m")] // keep-raw-anchor-varstore-i
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32, p2: raw/i32) -> () -> i32\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        let v = (*p2)@ref\n        let m: ref/i32 during (u and v) = x\n        var w: ref/i32 = s\n        w = m\n        return keep(w, rd)\n" + Main, null)] // keep-anc-varstore-v
    [InlineData(Keep + "func f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32, p2: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let v = (*p2)@ref\n        let m: ref/i32 during (u and v) = x\n        var w: ref/i32 = s\n        w = m\n        return keep(w, rd)\n" + Main, null, "(u and v) = x", "x", "w = m", "m")] // keep-anc-varstore-i
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct S {a}\n    Self is Copy\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a)\n        self.p = p\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32) -> i32\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        var v: ref/i32 = s2\n        let m: ref/i32 during (u and v) = x\n        var k2 = S.init(p: m)\n        need(k2.p)\n        return 0\n" + Main, null)] // need-raw-anchor-structstore-v
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nstruct S {a}\n    Self is Copy\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a)\n        self.p = p\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32) -> i32\n    unsafe\n        let u = (*p)@ref\n        var v: ref/i32 = s2\n        let m: ref/i32 during (u and v) = x\n        var k2 = S.init(p: m)\n        need(k2.p)\n        return 0\n" + Main, null, "S.init(p: m)", "")] // need-raw-anchor-structstore-i
    [InlineData(Keep + "func both(r: ref/i32 during (a and b), a0: ref/i32 during a, b0: ref/i32 during b) -> ref/i32 during (a and b)\n    return r\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32, p2: raw/i32) -> () -> i32\n    origin x outlives static\n    unsafe\n        let u = (*p)@ref\n        var v: ref/i32 = s2\n        let m = both(x, u, v)\n        return keep(m, rd)\n" + Main, null)] // b-call-v2
    [InlineData(Keep + "func both(r: ref/i32 during (a and b), a0: ref/i32 during a, b0: ref/i32 during b) -> ref/i32 during (a and b)\n    return r\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static, s2: ref/i32 during static, p: raw/i32, p2: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        var v: ref/i32 = s2\n        let m = both(x, u, v)\n        return keep(m, rd)\n" + Main, null, "both(x, u, v)", "")] // b-call-i
    [InlineData(Keep + Id2 + "func f(x: ref/i32, s: ref/i32 during static, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let t = id2(.Some(if s@follow > 0 => s else => u))\n        let m: ref/i32 during t = x\n        return keep(m, rd)\n" + Main, null, "during t = x", "x")] // latejoin-i
    [InlineData(Open + OpenHeld + "        var w = sv\n        let t = g(.Some(w), z@move)\n        w = m\n        return keep(t, rd)\n" + Main, null, "w = m", "m")] // d-late-x-i
    [InlineData(Open + OpenHeld + "        let t = g(.Some(m), z@move)\n        return keep(t, rd)\n" + Main, "keep(t, rd)", "(m), z@move)", "m")] // v-raw-x-i
    [InlineData(Open + OpenHeld + "        var w = m\n        let t = g(.Some(w), z@move)\n        return keep(t, rd)\n" + Main, "keep(t, rd)")] // d-onew-x-i
    [InlineData(Open + OpenHeld + "        let t = g(.Some(m), z@move)\n        let t2 = g(.Some(t), z2@move)\n        return keep(t2, rd)\n" + Main, "keep(t2, rd)", "(m), z@move)", "m")] // v-hop-x-i
    public void ARawBorrowGivesAVariableWithAnotherSourceNothing(string source, string? unowned, params string[] owed)
        => MirTargetSide.Check(source, [
            .. owed.Chunk(2).Select(static x => (DiagnosticCode.UnprovenOriginRelation_Kd, MirTargetSide.At(x[0], x[1].Length == 0 ? null : x[1]))),
            .. unowned is null ? [] : new[] { (DiagnosticCode.UnprovenConstraint_Kd, MirTargetSide.At(unowned)) }]);

    // PLAN G2312: raw Borrows that outlive each other, each asked (a stack overflow of the compiler before).
    [Fact]
    public void RawBorrowsThatOutliveEachOtherAreNeverOwned()
        => MirTargetSide.Check(
            "func need<T>(t: T) -> ()\n    T is Owned\nfunc f(s: ref/i32 during static, p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        let v = (*p)@ref\n        let a: ref/i32 during v = u\n        let b: ref/i32 during u = v\n        let c: ref/i32 during (u and v) = s\n        need(u)\n        need(v)\n" + Main,
            (DiagnosticCode.UnprovenConstraint_Kd, MirTargetSide.At("need(u)", null)),
            (DiagnosticCode.UnprovenConstraint_Kd, MirTargetSide.At("need(v)", null)));

    // The valid counterparts: `during static` written where the Borrow's value is asked, at a local, a parameter, a result and the local
    // of a later one, also before an erasure, where what is held during the Borrow's own region must outlive `static` (g-hop-x-i, at its value);
    // a call's open region whose sources are all `static` (v-static-v).
    [Theory]
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(p: raw/i32)\n    unsafe\n        let v: ref/i32 during static = (*p)@ref\n        need(v)\n" + Main, null)] // g-let-v
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc h(v: ref/i32 during static) -> () => need(v)\nfunc f(p: raw/i32)\n    unsafe\n        h((*p)@ref)\n" + Main, null)] // g-param-v
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc mk(p: raw/i32) -> ref/i32 during static\n    unsafe => return (*p)@ref\nfunc f(p: raw/i32) => need(mk(p))\n" + Main, null)] // g-result2-v
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(p: raw/i32)\n    unsafe\n        let u = (*p)@ref\n        let v: ref/i32 during static = u\n        need(v)\n" + Main, null)] // g-hop-v
    [InlineData("func f(p: raw/i32) -> () -> i32\n    unsafe\n        let v: ref/i32 during static = (*p)@ref\n        let h: () -> i32 = func [v] () -> i32 => v@follow\n        return h@move\n" + Main, null)] // g-erase-v
    [InlineData(Open + "    let g = g5<s/i32>\n    let t = g(.Some(sv), z@move)\n    return keep(t, rd)\n" + Main, null)] // v-static-v
    [InlineData(Keep + "func f(x: ref/i32, p: raw/i32) -> () -> i32\n    unsafe\n        let u = (*p)@ref\n        let m: ref/i32 during u = x\n        let v: ref/i32 during static = m\n        return keep(v, rd)\n" + Main, "during static = m")] // g-hop-x-i
    public void ARawBorrowWrittenDuringStaticIsOwned(string source, string? unproven)
        => MirTargetSide.Check(source, unproven is null ? [] : [(DiagnosticCode.UnprovenOriginRelation_Kd, MirTargetSide.At(unproven, "m"))]);

    // SPEC 15.6.5 (the owner's O-744 (A); PLAN G2080): a region whose candidate a Closure body or a Constraint proof takes as its value
    // outlives that candidate (read in turn) in its own body, one of that body's relations, so `x outlives (u and t)` asks x to outlive the
    // candidate `static` of u: a Closure body that carries u (clos-i, and clos2-i, where u's chain reaches t but the meet asked only x
    // outlives t2), Owned in a Closure body (closown-i), Owned over two `var` regions (m2var-i) and over a `var` w that m is stored into
    // (varout-i: w's candidate read in turn, through u and v); a meet with a `var` region whose value is another's (meet2-clos-i), written
    // in a loop (loopw-clos-i), or a struct's region (struct-clos-i). Each was accepted, and clos-i, clos2-i, m2var-i and varout-i read
    // ended storage natively (g1997/b1; g2080a-rescope/probes). The record is the meet's alone, where its read gives u's candidate as a
    // choice (15.6.5's RS-F11 sentence; DECISIONS R7-M302). A raw shared anchor gives the meet no candidate: such a value is not Owned
    // (ARawBorrowIsNeverOwnedInItsOwnBody). varloc-v, where m is read in f alone, is an error by
    // RS-F11's sentence itself (u's candidate `static` is a choice of the meet, so x outlives t is asked); its V label predates that
    // sentence (W-549).
    [Theory]
    [InlineData("func f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> ref/i32 during t\n    var u: ref/i32 = s\n    let m: ref/i32 during (u and t) = x\n    let g = func [m] () -> ref/i32 during t\n        return m\n    return g()\n" + Main, "let m: ref/i32 during (u and t) = x")] // clos-i
    [InlineData("func f(x: ref/i32, t: ref/i32, t2: ref/i32, s: ref/i32 during static) -> ref/i32 during t2\n    origin x outlives t\n    var u: ref/i32 = s\n    let k: ref/i32 during t = u\n    let m: ref/i32 during (u and t2) = x\n    let g = func [m] () -> ref/i32 during t2\n        return m\n    return g()\n" + Main, "let m: ref/i32 during (u and t2) = x")] // clos2-i
    [InlineData("func need<T>(t: T) -> ()\n    T is Owned\nfunc f(x: ref/i32, s: ref/i32 during static)\n    var u: ref/i32 = s\n    var v: ref/i32 = s\n    let m: ref/i32 during (u and v) = x\n    let g = func [m] () => need(m)\n    g()\n" + Main, "let m: ref/i32 during (u and v) = x")] // closown-i
    [InlineData(Keep + "func f(x: ref/i32, s: ref/i32 during static) -> () -> i32\n    var u: ref/i32 = s\n    var v: ref/i32 = s\n    let m: ref/i32 during (u and v) = x\n    return keep(m, rd)\n" + Main, "let m: ref/i32 during (u and v) = x")] // m2var-i
    [InlineData(Keep + "func f(x: ref/i32, s: ref/i32 during static) -> () -> i32\n    var u: ref/i32 = s\n    var v: ref/i32 = s\n    let m: ref/i32 during (u and v) = x\n    var w: ref/i32 = s\n    w = m\n    return keep(w, rd)\n" + Main, "let m: ref/i32 during (u and v) = x")] // varout-i
    [InlineData("func f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> ref/i32 during t\n    var u: ref/i32 = s\n    var w: ref/i32 = u\n    let m: ref/i32 during (w and t) = x\n    let g = func [m] () -> ref/i32 during t\n        return m\n    return g()\n" + Main, "let m: ref/i32 during (w and t) = x")] // meet2-clos-i
    [InlineData("func f(x: ref/i32, t: ref/i32, s: ref/i32 during static, k: bool) -> ref/i32 during t\n    var u: ref/i32 = s\n    var w: ref/i32 = s\n    while k\n        w = u\n    let m: ref/i32 during (w and t) = x\n    let g = func [m] () -> ref/i32 during t\n        return m\n    return g()\n" + Main, "let m: ref/i32 during (w and t) = x")] // loopw-clos-i
    [InlineData("struct S {a}\n    Self is Copy\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a)\n        self.p = p\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> ref/i32 during t\n    var u: ref/i32 = s\n    var k = S.init(p: u)\n    let m: ref/i32 during (k.a and t) = x\n    let g = func [m] () -> ref/i32 during t\n        return m\n    return g()\n" + Main, "let m: ref/i32 during (k.a and t) = x")] // struct-clos-i
    [InlineData("func f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> i32\n    var u: ref/i32 = s\n    let m: ref/i32 during (u and t) = x\n    return m@follow\n" + Main, "let m: ref/i32 during (u and t) = x")] // varloc-v
    public void ARegionReadAsItsCandidateOutlivesItInItsOwnBody(string source, string context)
        => MirTargetSide.Check(source, (DiagnosticCode.UnprovenOriginRelation_Kd, MirTargetSide.At(context, "x")));

    // Their valid twins (g1997/b1, g2080a-rescope/probes): x outlives t (clos-v, meet2-clos-v, loopw-clos-v, struct-clos-v), x `static`
    // (m2var-v).
    [Theory]
    [InlineData("func f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> ref/i32 during t\n    origin x outlives t\n    var u: ref/i32 = s\n    let m: ref/i32 during (u and t) = x\n    let g = func [m] () -> ref/i32 during t\n        return m\n    return g()\n" + Main)] // clos-v
    [InlineData(Keep + "func f(x: ref/i32, s: ref/i32 during static) -> () -> i32\n    origin x outlives static\n    var u: ref/i32 = s\n    var v: ref/i32 = s\n    let m: ref/i32 during (u and v) = x\n    return keep(m, rd)\n" + Main)] // m2var-v
    [InlineData("func f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> ref/i32 during t\n    origin x outlives t\n    var u: ref/i32 = s\n    var w: ref/i32 = u\n    let m: ref/i32 during (w and t) = x\n    let g = func [m] () -> ref/i32 during t\n        return m\n    return g()\n" + Main)] // meet2-clos-v
    [InlineData("func f(x: ref/i32, t: ref/i32, s: ref/i32 during static, k: bool) -> ref/i32 during t\n    origin x outlives t\n    var u: ref/i32 = s\n    var w: ref/i32 = s\n    while k\n        w = u\n    let m: ref/i32 during (w and t) = x\n    let g = func [m] () -> ref/i32 during t\n        return m\n    return g()\n" + Main)] // loopw-clos-v
    [InlineData("struct S {a}\n    Self is Copy\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a)\n        self.p = p\nfunc f(x: ref/i32, t: ref/i32, s: ref/i32 during static) -> ref/i32 during t\n    origin x outlives t\n    var u: ref/i32 = s\n    var k = S.init(p: u)\n    let m: ref/i32 during (k.a and t) = x\n    let g = func [m] () -> ref/i32 during t\n        return m\n    return g()\n" + Main)] // struct-clos-v
    public void ARegionReadAsItsCandidateBelowItsSourcesIsValid(string source) => MirTargetSide.Check(source);

    // SPEC 15.6.4 step 3: a struct's clause at its constructor over an enclosing region (t31) bounds the construction's own Origin, so it is
    // accepted (PLAN G966). It was a recorded limit (the owner's O-57, verbatim 「両方とも(a)でお願いします。」, amended by O-59, verbatim
    // 「すべて (a)」; G572 U2c). Its bound and constructor forms (s1, s4) left the class with G572 U2a
    // (AStaticOnlyRegionIsOwnedOnceEveryBodyIsBound); the erasure (s2) is G572 U2b's.
    [Theory]
    [InlineData(See + "struct P {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\nfunc f(p: ref/i32)\n    var r = p\n    let c = func [r] () => r\n    let b = P.init(c(), p)\n    see(b.x)\n" + Main)]
    public void AConstructionOverAnEnclosingRegionTakesItsTypesClause(string source) => MirTargetSide.Check(source);

    // SPEC 15.6.1, 7.7.4 (the owner's O-1243 (A), verbatim 「O-1243 A」, which ends the last scope of his O-61 (a)): a Callable bound over a `var`'s region leaves its
    // relation to the body, whose facts judge it: valid where every bound of r is `static` (c12), and refused at the call where one is an input that no premise lets
    // outlive `static` (c12-i, c12-input-i) or a Borrow of a local, before the capture (c12-before-i) or behind it in a loop (c12-after-i).
    [Theory]
    [InlineData(See + "func apply<F>(g: ref/F) -> i32\n    F is Callable<() -> ref/i32>\n    let w = g()\n    return w@follow\nfunc f(s: ref/i32 during static)\n    var r = s\n    let c = func [r] () => r\n    let n = apply(c@ref)\n    see(n@ref)\n" + Main, "")]
    [InlineData(See + "func apply<F>(g: ref/F) -> i32\n    F is Callable<() -> ref/i32>\n    let w = g()\n    return w@follow\nfunc f(s: ref/i32)\n    var r = s\n    let c = func [r] () => r\n    let n = apply(c@ref)\n    see(n@ref)\n" + Main, "UnprovenOriginRelation_Kd: let n = apply(c@ref)")]
    [InlineData(OutFn + "func f(s: ref/i32 during static, x: ref/i32) -> ref/i32 during static\n    var r = s\n    r = x\n    let c = func [r] () => r\n    return apply(c@ref)\n" + Main, "UnprovenOriginRelation_Kd: return apply(c@ref)")]
    [InlineData(OutFn + "func f(s: ref/i32 during static) -> ref/i32 during static\n    var r = s\n    let b: Array<i32> = [1, 2]\n    r = b[1]@ref\n    let c = func [r] () => r\n    return apply(c@ref)\n" + Main, "UnsatisfiedOriginRelation_Kd: return apply(c@ref)")]
    [InlineData(OutFn + "func f(s: ref/i32 during static, k: i32) -> ref/i32 during static\n    var r = s\n    var i = 0\n    var q = s\n    let b: Array<i32> = [1, 2]\n    while i < k\n        let c = func [r] () => r\n        q = apply(c@ref)\n        r = b[1]@ref\n        i += 1\n    return q\n" + Main, "UnsatisfiedOriginRelation_Kd: q = apply(c@ref)")]
    public void ACallableBoundOverAVarsRegionIsJudgedByTheBody(string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines("c12", source, records);

    // SPEC 10.7, 7.7.4, 15.6.1 (DECISIONS: G570): the conversion's Owned condition reads a local `var`
    // region as its candidate once its body is bound (the owner's O-481 (b), verbatim 「O-481 は (b) でよいです」; R7-O2 A1+A2), so its
    // erasures at a stated `let` (e6v, s2h) are valid (AnErasuresOwnedReadsAVarRegionsCandidateOnceItsBodyIsBound), and so are those at a
    // call's or a constructor's argument (s2c, e6c, s9): applicability answers by the bounds recorded so far and the selected one is judged
    // again once the body is bound (PLAN G2331; the located limit of the owner's O-406 (a), G379 (a) R4-R5, before). The limit stays for a
    // named value in a nested body over a carried `var` region, which has no answer while the body is bound: at a call's
    // argument (ag2v) and a constructor's (ag7v), valid, and their invalid twins (ag2n, ag7n; R7-O2 A1+A2 moved all four from
    // UnprovenConstraint_Kd, Q13: dev read no carried `var` region). G572 U1's f3v (an erasure
    // whose input needs `p outlives R`, R's one bound p) is invalid: R is only named by the nested signature, which gives no premise
    // (SPEC 15.6.5's last clause; R7-O2 A1's ruling 2): MirBorrowsTest.Comparisons.cs.
    [Theory]
    [InlineData(TakeFn + "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32\n        let g = func [r] () -> i32 => r@follow\n        return takeFn(g@move)\n    r = p\n    return c()\n" + Main, DiagnosticCode.Unsupported_Kd, "g@move", null)]
    [InlineData(TakeFn + "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32\n        let g = func [r] () -> i32 => r@follow\n        return takeFn(g@move)\n    r = n@ref\n    return c()\n" + Main, DiagnosticCode.Unsupported_Kd, "g@move", null)]
    [InlineData(HoldFn + "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32\n        let g = func [r] () -> i32 => r@follow\n        let h = H.init(g@move)\n        return 1\n    r = p\n    return c()\n" + Main, DiagnosticCode.Unsupported_Kd, "g@move", null)]
    [InlineData(HoldFn + "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32\n        let g = func [r] () -> i32 => r@follow\n        let h = H.init(g@move)\n        return 1\n    r = n@ref\n    return c()\n" + Main, DiagnosticCode.Unsupported_Kd, "g@move", null)]
    public void AnErasureOverACarriedVarRegionIsTheLimit(string source, DiagnosticCode code, string context, string? subject)
        => MirTargetSide.Check(source, (code, MirTargetSide.At(context, subject)));

    // SPEC 15.3.6, 15.6.5 (DECISIONS: G572 U1): a region at a fixed longer end reads as its solved value, each bound outliving the target, and
    // A5 reads it, once every body is bound. The limit of O-57 for these forms ends here: (n1) a stated result, (n2) a store, (n6v) over a
    // call's result in a `var`, (n12) three bodies, (w1) a stated `let`, (w2) a stated parameter, each one bound. The same read through a
    // written result (z24b), two bounds a premise relates (a2), a meet at the position (a3), a body `var` (a5), a later bound a premise
    // relates (a13), slots as separate regions (t23); a join (n26), a stated Type argument (n27) and an Array slot's call (t21) in a nested
    // body, Binding's judge leaving the row; and own-body joins, `Unsupported_Kd` before, which take the same row: with no Closure (g1, g7,
    // g8), and over a Closure's result at a stated local (t29) and at the return (t37), O-59's. An enclosing `var` region's value reached
    // through the Closure's own `var` region, which an invariant call makes equal to another enclosing region, with that Equality row at
    // the chain's last edge (eqw, rejected before) and with a store there (eqwp; PLAN G492-a (ii), the Middle's C-350 C2 (a)).
    [Theory]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let outer = func [r] () -> ref/i32 during p\n        let inner = func [r] () => r\n        return inner()\n    see(outer())\n" + Main)]
    [InlineData("func f(p: ref/i32, o: uniq/(ref/i32 during p))\n    var r = p\n    var w = func [r, o] ()\n        let inner = func [r] () => r\n        o@follow = inner()\n    w()\n" + Main)]
    [InlineData(See + "func id(p: ref/i32) -> ref/i32 during p\n    return p\nfunc f(p: ref/i32)\n    var y = id(p)\n    let outer = func [y] () -> ref/i32 during p\n        let inner = func [y] () => y\n        return inner()\n    see(outer())\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    let top = func [p] () -> ref/i32 during p\n        var y = p\n        let mid = func [y] () -> ref/i32 during p\n            let low = func [y] () => y\n            return low()\n        return mid()\n    see(top())\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let outer = func [r] () -> i32\n        let inner = func [r] () => r\n        let w: ref/i32 during p = inner()\n        return w@follow\n    let n = outer()\n    see(n@ref)\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let outer = func [r] () -> i32\n        let inner = func [r] () => r\n        let g = func (z: ref/i32 during p) -> i32 => z@follow\n        return g(inner())\n    let n = outer()\n    see(n@ref)\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let c = func [r] () -> ref/i32 during p => r\n    see(c())\n" + Main)]
    [InlineData(See + "func f(p: ref/i32, q: ref/i32)\n    origin p outlives q\n    var r = p\n    r = q\n    let c = func [r] () -> ref/i32 during q => r\n    see(c())\n" + Main)]
    [InlineData(See + "func f(p: ref/i32, q: ref/i32)\n    var r = p\n    r = q\n    let c = func [r] () -> ref/i32 during (p and q) => r\n    see(c())\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let c = func [r] () -> ref/i32 during p\n        var y = r\n        return y\n    see(c())\n" + Main)]
    [InlineData(See + "func f(p: ref/i32, q: ref/i32)\n    origin q outlives p\n    var r = p\n    let c = func [r] () -> ref/i32 during p => r\n    r = q\n    see(c())\n" + Main)]
    [InlineData(See + "func f(p: ref/i32) -> ref/i32 during p\n    var a: i32 = 1\n    var t = (p, p)\n    let c = func [t] () -> ref/i32 during p => t.0\n    t.1 = a@ref\n    return c()\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let outer = func [r, p] () -> ref/i32 during p\n        let inner = func [r] () => r\n        let v: ref/i32 during p = if true => inner() else => p\n        return v\n    see(outer())\n" + Main)]
    [InlineData(See + "func id<T>(v: T) -> T => v@move\nfunc f(p: ref/i32)\n    var r = p\n    let outer = func [r] () -> ref/i32 during p\n        let inner = func [r] () => r\n        return id<ref/i32 during p>(inner())\n    see(outer())\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let outer = func [r, p] () -> i32\n        let inner = func [r] () => r\n        var a: Array<ref/i32 during p> = [p]\n        a.append(inner())\n        return a[1]@follow\n    let n = outer()\n    see(n@ref)\n" + Main)]
    [InlineData("func f(p: ref/i32, k: bool) -> ref/i32 during p\n    var r = p\n    let v: ref/i32 during p = if k => r else => p\n    return v\n" + Main)]
    [InlineData("func f(p: ref/i32, q: ref/i32, k: bool) -> ref/i32 during (p and q)\n    var r = p\n    var s = q\n    return if k => r else => s\n" + Main)]
    [InlineData("struct Box {o}\n    public let r: ref/i32 during o\n    public init(r: ref/i32 during o)\n        self.r = r\nfunc f(p: ref/i32, k: bool) -> ref/i32 during p\n    var r = p\n    let b: Box during p = if k => Box.init(r) else => Box.init(p)\n    return b.r\n" + Main)]
    [InlineData(See + "func f(p: ref/i32, k: bool)\n    var r = p\n    let c = func [r] () => r\n    let v: ref/i32 during p = if k => c() else => p\n    see(v)\n" + Main)]
    [InlineData(See + "func f(p: ref/i32, k: bool) -> ref/i32 during p\n    var r = p\n    let c = func [r] () => r\n    return if k => c() else => p\n" + Main)]
    [InlineData("func same(x: uniq/(ref/i32 during a), y: uniq/(ref/i32 during a)) => ()\nfunc use(p: ref/i32) -> i32\n    var r = p\n    var s = r\n    var f = func [var r, s] () -> ()\n        var w = s\n        same(r@uniq, w@uniq)\n    f()\n    return 0\n" + Main)]
    [InlineData("func put(t: uniq/(ref/i32 during a), v: ref/i32 during a) => ()\nfunc use(p: ref/i32) -> i32\n    var r = p\n    var s = r\n    var f = func [var r, s] () -> ()\n        var w = s\n        put(r@uniq, w)\n    f()\n    return 0\n" + Main)]
    [InlineData(See + "func t()\n    var b: i32 = 2\n    let s = b@ref\n    var r = s\n    let c = func [r] () -> ref/i32 during s => r\n    let v = c()\n    see(v)\n" + Main)] // PLAN G2514: V by the owner's O-948 (3) (b1n: s is the Borrow of b in c, and r's candidate reads to it)
    public void AFixedPositionReadsARegionsSolvedValue(string source)
        => MirTargetSide.Check(source);

    // The same rule, a bound that does not outlive the position (15.6.5, one tense): a later local (b3), a later parameter (b2), a source
    // through a reference before the literal (b5), a call's argument to a `during r` parameter (b4), a nested body with a later source (b8),
    // a loop's back edge (c1), a second capture's Origin (v7r). A result written `during s` over a `let s` is s's region, in the Closure a
    // fixed Origin equal to its candidate, the Borrow of b (the owner's O-948 (3); PLAN G2514), which r's candidate reads to: b1n is valid
    // (above), and b1-stated-var, with a later write of the borrowed local, keeps the write's Loan conflict alone (SPEC 15.6.1, 23.1.2):
    // the Closure's retention reads r's region as its solved value, s's region (PLAN G492-a (ii), N6), so the result retains the capture. eqw's twin
    // over a second parameter (eqwi): `q outlives` the other region's value is Unknown at the call.
    [Theory]
    [InlineData(See + "func f(p: ref/i32) -> ref/i32 during p\n    var a: i32 = 1\n    var r = p\n    let c = func [r] () -> ref/i32 during p => r\n    r = a@ref\n    return c()\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "=> r", "r", null, null)]
    [InlineData(See + "func f(p: ref/i32, q: ref/i32)\n    var r = p\n    let c = func [r] () -> ref/i32 during p => r\n    r = q\n    see(c())\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "=> r", "r", null, null)]
    [InlineData(See + "func f(p: ref/i32) -> ref/i32 during p\n    var a: i32 = 1\n    var r = p\n    let h = r@uniq\n    h@follow = a@ref\n    let c = func [r] () -> ref/i32 during p => r\n    return c()\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "=> r", "r", null, null)]
    [InlineData(See + "func f(p: ref/i32) -> ref/i32 during p\n    var a: i32 = 1\n    var r = p\n    let g = func (x: ref/i32 during r) -> ref/i32 during p => x\n    return g(a@ref)\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "=> x", "x", null, null)]
    [InlineData(See + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    var r = p\n    let outer = func [r] () -> ref/i32 during p\n        let inner = func [r] () -> ref/i32 during p => r\n        return inner()\n    r = q\n    return outer()\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "=> r", "r", null, null)]
    [InlineData(See + "func t(s: ref/i32, n: i32)\n    var a: i32 = 1\n    var r = s\n    var last = s\n    var i = 0\n    while i < n\n        let c = func [r] (p: ref/i32 during s) -> ref/i32 during s => r\n        last = c(s)\n        r = a@ref\n        i += 1\n    see(last)\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "=> r", "r", null, null)]
    [InlineData(See + "func t()\n    var b: i32 = 2\n    let s = b@ref\n    var r = s\n    let c = func [r] () -> ref/i32 during s => r\n    let v = c()\n    b = 3\n    see(v)\n" + Main, DiagnosticCode.ComparisonLoanConflict_Kd, "b = 3", null, null, null)] // PLAN G2514: I by the owner's O-948 (3) (the record at its owed place): b1n's write
    [InlineData("func same(x: uniq/(ref/i32 during a), y: uniq/(ref/i32 during a)) => ()\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    var r = p\n    var s = q\n    var f = func [var r, s] () -> ()\n        var w = s\n        same(r@uniq, w@uniq)\n    f()\n    return 0\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "same(r@uniq, w@uniq)", "w@uniq", null, null)]
    public void ABoundThatDoesNotOutliveThePositionStaysRejected(string source, DiagnosticCode code, string context, string? subject, DiagnosticCode? second, string? secondContext)
        => MirTargetSide.Check(source, second is not { } other ? [(code, MirTargetSide.At(context, subject))] : [(code, MirTargetSide.At(context, subject)), (other, MirTargetSide.At(secondContext!))]);

    // PLAN G492-a (ii), N6 (design-ii.md §13.18.12; labels rev5\labels-n6.md; SPEC 15.6.4, 15.8.2, 23.1.2): a Closure callee's
    // retention reads an enclosing local region as its solved value (Binding.AddRegionMeet), so a result over the value a capture holds
    // retains the capture's Loans and the write meets them: a `var` capture whose relation holds (f4bv), its holder twin (f5holdv), no
    // Closure (n1), a capture and a result over one region (n2, a `var` one n3, one Closure level deeper n4); n2ok's use comes first.
    [Theory]
    [InlineData("f4bv", "func see(p: ref/i32) => ()\nfunc t()\n    var b: i32 = 2\n    var s = b@ref\n    var r = s\n    let c = func [r] () -> ref/i32 during s => r\n    let v = c()\n    b = 3\n    see(v)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: b = 3")]
    [InlineData("f5holdv", "func use() -> i32\n    let x: i32 = 4\n    var r = x@ref\n    let start = r\n    var c = func [var start] (n: ref/i32 during r) -> ref/i32 during r\n        let old = start\n        start = n\n        return old\n    if x > 0\n        let y: i32 = 5\n        c(y@ref)\n    let z = c(r)\n    return z@follow\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: let y: i32 = 5")] // R7-O2 A1 (O-466 (b)): start's carried candidate is r's region, so `start = n` holds; the conflict stays
    [InlineData("n1", "func see(p: ref/i32) => ()\nfunc t()\n    var b: i32 = 2\n    let s = b@ref\n    var r = s\n    let v = r\n    b = 3\n    see(v)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: b = 3")]
    [InlineData("n2", "func see(p: ref/i32) => ()\nfunc t()\n    var b: i32 = 2\n    let s = b@ref\n    let c = func [s] () -> ref/i32 during s => s\n    let v = c()\n    b = 3\n    see(v)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: b = 3")]
    [InlineData("n3", "func see(p: ref/i32) => ()\nfunc t()\n    var b: i32 = 2\n    var s = b@ref\n    let c = func [s] () -> ref/i32 during s => s\n    let v = c()\n    b = 3\n    see(v)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: b = 3")]
    [InlineData("n4", "func see(p: ref/i32) => ()\nfunc t()\n    var b: i32 = 2\n    let s = b@ref\n    let c = func [s] () -> ref/i32 during s\n        let d = func [s] () -> ref/i32 during s => s\n        return d()\n    let v = c()\n    b = 3\n    see(v)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: b = 3")]
    [InlineData("n2ok", "func see(p: ref/i32) => ()\nfunc t()\n    var b: i32 = 2\n    let s = b@ref\n    let c = func [s] () -> ref/i32 during s => s\n    let v = c()\n    see(v)\n    b = 3\npublic func main() => ()\n", "")]
    public void AClosuresRetentionReadsARegionAsItsValue(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.6.5's Closure sentence, 15.3.6 (R7-O2 A1; the owner's O-443 (a)): a Closure body that receives an enclosing local's region
    // through a capture entry reads it as its value at either end of a relation and at an inner chain node: a `let` region's published value
    // (p2v `r == p`, p8v `r == (p and q)`, p9v `p outlives r`, eq_let, lv_let, e1l `p outlives r outlives` the receiver), a contravariant
    // `let` slot's (p5v), a retention through it (p10v, ret_v2) and a `var` region's candidate by its row (lv_var, eq_var, p10v_var, a `var`
    // Pattern binding pc_eq_var). Each was rejected with BU-127's shorter-end limit (Q-542's nine, O-443 (a); the `var` rows G572 (ii)).
    // j1, cmp (PLAN G2255): the carried region's candidate also reads a bound that a comparison records on another region after that one was
    // fixed as it (j1's unannotated Closure, cmp's w.s); without the relation to that end each was accepted.
    [Theory]
    [InlineData("p2v", "func see(p: ref/i32) => ()\nfunc f(p: ref/i32)\n    let r = p\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin r == p\n        return w\n    let n = c()\n    see(n@ref)\npublic func main() => ()\n", "")]
    [InlineData("p5v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f(a: ref/i32, g: (ref/i32 during a) -> i32) -> i32\n    let h = C.init(g@move)\n    let k = func [h@move, a] () -> i32 => (h.call)(a)\n    return k@move()\npublic func main() => ()\n", "")]
    [InlineData("p8v", "func see(p: ref/i32) => ()\nfunc f(p: ref/i32, q: ref/i32, k: bool)\n    let r = if k => p else => q\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin r == (p and q)\n        return w\n    let n = c()\n    see(n@ref)\npublic func main() => ()\n", "")]
    [InlineData("p9v", "func f(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    let r = p\n    let c = func [r] (x: ref/i32 during q) -> ref/i32 during q\n        let w: i32 = 1\n            origin p outlives r\n        return x\n    return c(q)\npublic func main() => ()\n", "")]
    [InlineData("p10v", "func f(z: uniq/i32, x: ref/i32)\n    origin z outlives x\n    let first = x\n    var remember = func [var first] (value: ref/i32 during x) => first = value\n    remember(z@follow@ref)\n    remember(x)\npublic func main() => ()\n", "")]
    [InlineData("ret_v2", "public func main() => ()\nfunc f(z: uniq/i32, x: ref/i32)\n    origin z outlives x\n    let first = x\n    let second = first\n    var remember = func [var second] (value: ref/i32 during x) => second = value\n    remember(z@follow@ref)\n    remember(x)\n", "")]
    [InlineData("eq_let", "public func main() => ()\nfunc same(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o)) => ()\nfunc f(p: ref/i32, h: uniq/(ref/i32 during p))\n    let r = p\n    var c = func [var r, h] ()\n        same(h, r@uniq)\n    c()\n", "")]
    [InlineData("lv_let", "public func main() => ()\nfunc see(p: ref/i32) => ()\nfunc f(p: ref/i32)\n    let r = p\n    var c = func [var r, p] ()\n        r = p\n        see(r)\n    c()\n", "")]
    [InlineData("e1l", "public func main() => ()\nfunc same(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o)) => ()\nfunc f(p: ref/i32, q: ref/i32)\n    let r = p\n    var s = p\n    var outer = func [var r] (h: uniq/(ref/i32 during p))\n        same(h, r@uniq)\n    outer(s@uniq)\n", "")]
    [InlineData("lv_var", "public func main() => ()\nfunc see(p: ref/i32) => ()\nfunc f(p: ref/i32)\n    var r = p\n    var c = func [var r, p] ()\n        r = p\n        see(r)\n    c()\n", "")]
    [InlineData("eq_var", "public func main() => ()\nfunc same(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o)) => ()\nfunc f(p: ref/i32, h: uniq/(ref/i32 during p))\n    var r = p\n    var c = func [var r, h] ()\n        same(h, r@uniq)\n    c()\n", "")]
    [InlineData("p10v_var", "public func main() => ()\nfunc f(z: uniq/i32, x: ref/i32)\n    origin z outlives x\n    var first = x\n    var remember = func [var first] (value: ref/i32 during x) => first = value\n    remember(z@follow@ref)\n    remember(x)\n", "")]
    [InlineData("pc_eq_var", "public func main() => ()\nfunc f(p: ref/i32, o: Option<ref/i32 during p>) -> i32\n    match o@move\n        .Some(var r)\n            let c = func [r] () -> i32\n                let w: i32 = 1\n                    origin r == p\n                return w\n            return c()\n        .None => return 0\n", "")]
    [InlineData("j1-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y\n    origin q outlives hz.s\n    origin y outlives hz.s\n    let f1 = func [hz@move, y, q] ()\n        var zk: C{z} = hz@move\n        let zz = func [] (w: ref/i32 during z.s) -> ref/i32 during z.s => w\n        let p3: (ref/i32 during z.s) -> ref/i32 during y = zz@move\n        let e = func [zk@move, p3@move, q] () -> ref/i32 during y => p3(q)\n        return e()\n    return f1@move()\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let e = func [zk@move, p3@move, q] () -> ref/i32 during y => p3(q)")]
    [InlineData("j1-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f(q: ref/i32, y: ref/i32, hz: C) -> ref/i32 during y\n    origin q outlives hz.s\n    origin y outlives hz.s\n    origin q outlives y\n    let f1 = func [hz@move, y, q] ()\n        var zk: C{z} = hz@move\n        let zz = func [] (w: ref/i32 during z.s) -> ref/i32 during z.s => w\n        let p3: (ref/i32 during z.s) -> ref/i32 during y = zz@move\n        let e = func [zk@move, p3@move, q] () -> ref/i32 during y => p3(q)\n        return e()\n    return f1@move()\npublic func main() => ()\n", "")]
    [InlineData("cmp-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f(hz: C, hw: C, t: ref/i32, x: ref/i32) -> i32\n    origin x outlives hz.s\n    origin hz.s outlives hw.s\n    origin t outlives hz.s\n    var kz: C{z} = hz@move\n    let p: (C{w}, Option<ref/i32 during w.s>) = (hw@move, .None)\n        origin z.s outlives w.s\n    let h = func [] (v: ref/i32 during t) -> i32 => 0\n    let h2: (ref/i32 during w.s) -> i32 = h@move\n    let d = func [kz@move] (a: ref/i32 during x) -> ref/i32 during z.s => a\n    return h2(d(x))\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let d = func [kz@move] (a: ref/i32 during x) -> ref/i32 during z.s => a")]
    [InlineData("cmp-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f(hz: C, hw: C, t: ref/i32, x: ref/i32) -> i32\n    origin x outlives hz.s\n    origin hz.s outlives hw.s\n    origin t outlives hz.s\n    origin x outlives t\n    var kz: C{z} = hz@move\n    let p: (C{w}, Option<ref/i32 during w.s>) = (hw@move, .None)\n        origin z.s outlives w.s\n    let h = func [] (v: ref/i32 during t) -> i32 => 0\n    let h2: (ref/i32 during w.s) -> i32 = h@move\n    let d = func [kz@move] (a: ref/i32 during x) -> ref/i32 during z.s => a\n    return h2(d(x))\npublic func main() => ()\n", "")]
    public void ACarriedRegionReadsAsItsValueAtEitherEnd(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.3.6 ("a `let` local's region has only the candidate its declaration fixes"), 15.4.4, 15.6.5's Closure sentence (PLAN G1974;
    // DECISIONS R7-M305): the region of `let t = mc()`, whose call's region nothing bounds, has no candidate, and the later bound p of z
    // gives it none, so a Closure that carries t, or a b whose candidate is t's region (a copy, a waiting call's result), reads no premise
    // for it: each was accepted, e01-safe returning m during w with nothing relating them (wait-i had its record at `return d(m)` alone). A
    // candidate the declaration gives (-v) is the premise; f05-letlet-v and waitref-v name the region itself, which r's candidate is
    // (rejected before), and g2's meet asks nothing of it (15.6.5). The last five read such a region's floor in the oracle (R7-M352): a
    // call's (d06-safe), a slot of `.None` (capslotlate-i), a local input (alias-i), the record in d (a10-conlate-i) and a pair binder
    // (letfel-t0-i); the floor fill reads RegionValue's gate, so the later bound of z gives none there either. letfel-v is valid (blind
    // f-blind-1222r): the bounds of k.input's own row are w.source alone, so "followed without passing that other" they "reach nothing", it "is no
    // bound in the candidate of another variable of that declaration", and w.source is x.source, which outlives t0 (15.3.6); letfel-t0-i lacks that relation.
    [Theory]
    [InlineData("e01-safe", "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mc() -> C during q => C.init()\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t = mc()\n    let z: ref/i32 during t.s = p\n    let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("e01-v", "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mc() -> C during q => C.init()\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    origin m outlives w\n    let t: C during p = mc()\n    let z: ref/i32 during t.s = p\n    let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n    return d(m)\n", "")]
    [InlineData("e02-raw", "func nn(p: raw/i32) -> ref/i32 during q\n    unsafe\n        return (*p)@ref\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let s: i32 = 3\n    let t = nn(s@raw)\n    let z: ref/i32 during t = p\n    let d = func [t] (y: ref/i32 during (t and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [t] (y: ref/i32 during (t and w)) -> ref/i32 during w => y")]
    [InlineData("caplate-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(n: ref/i32, w: ref/i32) -> i32\n    let t = nn()\n    let z: ref/i32 during t = n\n    let g = func [t] () -> ref/i32 during n => t\n    return 0\n", "UnprovenOriginRelation_Kd: let g = func [t] () -> ref/i32 during n => t")]
    [InlineData("caplate-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(n: ref/i32, w: ref/i32) -> i32\n    let t: ref/i32 during n = nn()\n    let z: ref/i32 during t = n\n    let g = func [t] () -> ref/i32 during n => t\n    return 0\n", "")]
    [InlineData("letcopy-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t = nn()\n    let b = t\n    let z: ref/i32 during t = p\n    let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y")]
    [InlineData("varcopy-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t = nn()\n    var b = t\n    let z: ref/i32 during t = p\n    let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y")]
    [InlineData("wait-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc mkw(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t = nn()\n    let b = mkw(.Some(t))\n    let z: ref/i32 during t = p\n    let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y")]
    [InlineData("waitvar-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc mkw(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t = nn()\n    var b = mkw(.Some(t))\n    let z: ref/i32 during t = p\n    let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y")]
    [InlineData("wait-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc mkw(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    origin m outlives w\n    let t: ref/i32 during p = nn()\n    let b = mkw(.Some(t))\n    let z: ref/i32 during t = p\n    let d = func [b] (y: ref/i32 during (b and w)) -> ref/i32 during w => y\n    return d(m)\n", "")]
    [InlineData("ann1-i", "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mcc() -> (C during q, C during q) => (C.init(), C.init())\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t: (C{i}, C{j}) = mcc()\n    let z: ref/i32 during i.s = p\n    let d = func [t@move] (y: ref/i32 during (i.s and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (i.s and w)) -> ref/i32 during w => y")]
    [InlineData("letinv-i", "struct V {s}\n    public let both: (ref/i32 during s) -> ref/i32 during s\n    public init(both: (ref/i32 during s) -> ref/i32 during s) => self.both = both@move\nfunc mvv() -> (V during q, V during q) => $abort(\"no\")\nfunc mv() -> V during q => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t = mv()\n    let z: ref/i32 during t.s = p\n    let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("f05-letlet-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k() -> i32\n    let t = nn()\n    let r = t\n    let g = func [r] () -> ref/i32 during t => r\n    return 0\n", "")]
    [InlineData("waitref-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc mkw(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k() -> i32\n    let t = nn()\n    let r = mkw(.Some(t))\n    let g = func [r] () -> ref/i32 during t => r\n    return 0\n", "")]
    [InlineData("g2", "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mc() -> C during q => C.init()\nfunc g2(p: ref/i32, q: ref/i32, m: ref/i32) -> i32\n    let c = mc()\n    let z: ref/i32 during c.s = p\n    let u: ref/i32 during (c.s and q) = m\n    return 0\n", "")]
    [InlineData("d06-safe", "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mc() -> C during q => C.init()\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t: C{i} = mc()\n    let z: ref/i32 during i.s = p\n    let d = func [t@move] (y: ref/i32 during (i.s and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (i.s and w)) -> ref/i32 during w => y")]
    [InlineData("capslotlate-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k(n: ref/i32, w: ref/i32) -> i32\n    let h: Option<D{k}> = .None\n    let z: ref/i32 during k.s = n\n    var v: Option<ref/i32 during k.s> = .None\n    let g = func [h@move, v] () -> Option<ref/i32 during n> => v\n    return 0\n", "UnprovenOriginRelation_Kd: let g = func [h@move, v] () -> Option<ref/i32 during n> => v")]
    [InlineData("alias-i", "func mkw(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t = mkw(Option<ref/i32>.None)\n    let z: ref/i32 during t = p\n    let d = func [t] (y: ref/i32 during (t and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [t] (y: ref/i32 during (t and w)) -> ref/i32 during w => y")]
    [InlineData("a10-conlate-i", "struct H {k}\n    public let call: (ref/i32 during k) -> i32\n    public init(call: (ref/i32 during k) -> i32) => self.call = call@move\nfunc mh() -> H during q => $abort(\"no\")\nfunc mhp(x: ref/i32) -> H during x => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    let t = mh()\n    let z: Option<ref/i32 during t.k> = .None\n    let z2: Option<ref/i32 during p> = z\n    let d = func [t@move] (y: ref/i32 during (t.k and w)) -> ref/i32 during w => y\n    return d(m)\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (t.k and w)) -> ref/i32 during w => y | UnprovenOriginRelation_Kd: return d(m)")]
    [InlineData("letfel-v", "struct View<T> {source}\n    public let data: ref/T during source\nstruct Sink<T> {input}\n    public let call: (View<T> during input) -> ()\nstruct Reader<T>\n    public let call: (T) -> i32\nfunc demo<s/T>(x: View<i32>, t0: ref/i32) -> i32\n    s is owner or ref\n    origin x.source outlives t0\n    let b: (View<i32>{w}, Option<Sink<i32>{k}>, Option<Reader<s/(View<i32> during w.source) during k.input>>) = (x@move, .None, .None)\n        origin k.input outlives w.source\n    let d = func [b@move] (z: ref/i32 during w.source) -> ref/i32 during t0 => z\n    return 0\n", "")]
    [InlineData("letfel-t0-i", "struct View<T> {source}\n    public let data: ref/T during source\nstruct Sink<T> {input}\n    public let call: (View<T> during input) -> ()\nstruct Reader<T>\n    public let call: (T) -> i32\nfunc demo<s/T>(x: View<i32>, t0: ref/i32) -> i32\n    s is owner or ref\n    let b: (View<i32>{w}, Option<Sink<i32>{k}>, Option<Reader<s/(View<i32> during w.source) during k.input>>) = (x@move, .None, .None)\n        origin k.input outlives w.source\n    let d = func [b@move] (z: ref/i32 during w.source) -> ref/i32 during t0 => z\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [b@move] (z: ref/i32 during w.source) -> ref/i32 during t0 => z")]
    public void ALetRegionWithNoCandidateGivesAClosureNoPremise(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6, 15.6.5 (PLAN G1974, G1544; DECISIONS R7-M305): in its own body such a region is an inferred region, which counts as
    // reached: it may go out where nothing bounds it, or where its later bounds allow, as a `var`'s does, never as `static` (15.2.3). A
    // waiting input's lower bound is a candidate (waitcon, conlate3), and a name outside the body reads the region itself (mergename, path).
    [Theory]
    [InlineData("find-v", "func k(p: ref/i32) -> Option<ref/i32 during p>\n    let none: Option<ref/i32> = .None\n    return none\n", "")]
    [InlineData("arg-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc keep(x: ref/i32 during static) -> i32 => 0\nfunc k() -> i32\n    let t = nn()\n    return keep(t)\n", "")]
    [InlineData("later-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(n: ref/i32, w: ref/i32) -> i32\n    origin n outlives w\n    let t = nn()\n    let z: ref/i32 during t = n\n    let e: ref/i32 during w = t\n    return 0\n", "")]
    [InlineData("through-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc id(x: ref/i32 during r) -> ref/i32 during r => x\nfunc k(w: ref/i32) -> i32\n    let t = id(nn())\n    let e: ref/i32 during w = t\n    return 0\n", "")]
    [InlineData("patshare-v", "func mp() -> (ref/i32 during q, ref/i32 during q) => $abort(\"no\")\nfunc k(w: ref/i32) -> i32\n    match mp()\n        (let a, var b)\n            let e: ref/i32 during w = a\n    return 0\n", "")]
    [InlineData("waitcon-v", "func mkc(x: Option<(ref/i32 during q) -> i32>) -> ref/i32 during q => $abort(\"no\")\nfunc k(a: (ref/i32 during l) -> i32, l: ref/i32, w: ref/i32) -> i32\n    origin l outlives w\n    let t = mkc(.Some(a@move))\n    let e: ref/i32 during w = t\n    return 0\n", "")]
    [InlineData("conlate3-v", "func mkc(x: Option<(ref/i32 during q) -> i32>) -> ref/i32 during q => $abort(\"no\")\nfunc k(a: (ref/i32 during l) -> i32, l: ref/i32, p: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    origin p outlives l\n    origin l outlives w\n    let t = mkc(.Some(a@move))\n    let z: ref/i32 during t = p\n    let d = func [t] () -> ref/i32 during w => t\n    return d()\n", "")]
    [InlineData("mergename-v", "func mp() -> (ref/i32 during q, ref/i32 during q) => $abort(\"no\")\nfunc k() -> i32\n    let t = mp()\n    match t@copy\n        (let a, let b)\n            func inner(x: ref/i32 during a) -> ref/i32 during a => x\n    return 0\n", "")]
    [InlineData("path-v", "func mp() -> (ref/i32 during q, ref/i32 during q) => $abort(\"no\")\nfunc k(m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin m outlives w\n    let t = mp()\n    match t@copy\n        (let a, let b)\n            func inner(x: ref/i32 during a) -> ref/i32 during a => x\n            return inner(m)\n", "")]
    [InlineData("path-i", "func mp() -> (ref/i32 during q, ref/i32 during q) => $abort(\"no\")\nfunc k(m: ref/i32, w: ref/i32) -> ref/i32 during w\n    let t = mp()\n    match t@copy\n        (let a, let b)\n            func inner(x: ref/i32 during a) -> ref/i32 during a => x\n            return inner(m)\n", "UnprovenOriginRelation_Kd: return inner(m)")]
    [InlineData("own-late-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc need<T>(t: T) -> ()\n    T is Owned\n    return ()\nfunc k(s0: ref/i32 during static) -> ()\n    let t = nn()\n    let z: ref/i32 during t = s0\n    need(t)\n", "UnprovenConstraint_Kd: need(t)")]
    [InlineData("waitown-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc mkw(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc need<T>(t: T) -> ()\n    T is Owned\n    return ()\nfunc k(s0: ref/i32 during static) -> ()\n    let t = nn()\n    let b = mkw(.Some(t))\n    let z: ref/i32 during t = s0\n    need(b)\n", "UnprovenConstraint_Kd: need(b)")]
    [InlineData("eraseslot-i", "func apply(f: () -> i32) -> i32 => f()\nfunc k() -> i32\n    let a: Option<ref/i32> = .None\n    let k = func [a] () -> i32 => 0\n    let r = apply(k)\n    return 0\n", "UnprovenConstraint_Kd: let r = apply(k)")]
    public void ALetRegionWithNoCandidateIsAnInferredRegionInItsBody(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.8.2 ("outlived by every source of the returned values"; PLAN G1974; DECISIONS R7-M305): an inferred result over such a region
    // publishes all that entered it, a later bound too.
    [Theory]
    [InlineData("pubz-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(m: ref/i32) -> ref/i32 during m\n    let g = func [m] ()\n        let t = nn()\n        let z: ref/i32 during t = m\n        return z\n    return g()\n", "")]
    [InlineData("pubz-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(m: ref/i32, w: ref/i32) -> ref/i32 during w\n    let g = func [m] ()\n        let t = nn()\n        let z: ref/i32 during t = m\n        return z\n    return g()\n", "UnprovenOriginRelation_Kd: return g()")]
    [InlineData("pubt-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(m: ref/i32) -> ref/i32 during m\n    let g = func [m] ()\n        let t = nn()\n        let z: ref/i32 during t = m\n        return t\n    return g()\n", "")]
    [InlineData("pubt-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc k(m: ref/i32, w: ref/i32) -> ref/i32 during w\n    let g = func [m] ()\n        let t = nn()\n        let z: ref/i32 during t = m\n        return t\n    return g()\n", "UnprovenOriginRelation_Kd: return g()")]
    [InlineData("pubwait-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc mkw(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(m: ref/i32) -> ref/i32 during m\n    let g = func [m] ()\n        let t = nn()\n        let z: ref/i32 during t = m\n        let b = mkw(.Some(z))\n        return b\n    return g()\n", "")]
    [InlineData("pubwait-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc mkw(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(m: ref/i32, w: ref/i32) -> ref/i32 during w\n    let g = func [m] ()\n        let t = nn()\n        let z: ref/i32 during t = m\n        let b = mkw(.Some(z))\n        return b\n    return g()\n", "UnprovenOriginRelation_Kd: return g()")]
    [InlineData("pubslot-v", "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mc() -> C during q => C.init()\nfunc k(m: ref/i32) -> ref/i32 during m\n    let g = func [m] ()\n        let t: C{i} = C.init()\n        let z: ref/i32 during i.s = m\n        return z\n    return g()\n", "")]
    [InlineData("pubslot-i", "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mc() -> C during q => C.init()\nfunc k(m: ref/i32, w: ref/i32) -> ref/i32 during w\n    let g = func [m] ()\n        let t: C{i} = C.init()\n        let z: ref/i32 during i.s = m\n        return z\n    return g()\n", "UnprovenOriginRelation_Kd: return g()")]
    public void AResultOverALetRegionWithNoCandidatePublishesItsSources(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6, 14.8.2 (DECISIONS R7-M305): a `let` Pattern binding or `for` slot stores its construct's region of the Subject's call
    // region (FormBindingTypes), so a `let` over it reaches an earlier local's region, whose candidate it is (-v), and a Closure that reads that
    // region has no premise for it (-i).
    [Theory]
    [InlineData("c20-pat-refl-v", "func mo() -> Option<ref/i32 during q> => $abort(\"no\")\nfunc ma() -> Array<ref/i32 during q> => $abort(\"no\")\nfunc k() -> i32\n    match mo()\n        .Some(let t)\n            let r = t\n            let g = func [r] () -> ref/i32 during t => r\n        _ => ()\n    return 0\n", "")]
    [InlineData("c20-patcall-refl-v", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc id(x: ref/i32) -> ref/i32 during x => x\nfunc mo() -> Option<ref/i32 during q> => $abort(\"no\")\nfunc ma() -> Array<ref/i32 during q> => $abort(\"no\")\nfunc k() -> i32\n    match mo()\n        .Some(let t)\n            let r = id(t)\n            let g = func [r] () -> ref/i32 during t => r\n        _ => ()\n    return 0\n", "")]
    [InlineData("c20-for-refl-v", "func mo() -> Option<ref/i32 during q> => $abort(\"no\")\nfunc ma() -> Array<ref/i32 during q> => $abort(\"no\")\nfunc k() -> i32\n    for t in ma()\n        let r = t\n        let g = func [r] () -> ref/i32 during t => r\n    return 0\n", "")]
    [InlineData("c22-pat-argin-v", "func mo() -> Option<ref/i32 during q> => $abort(\"no\")\nfunc ma() -> Array<ref/i32 during q> => $abort(\"no\")\nfunc k() -> i32\n    match mo()\n        .Some(let t)\n            let r = t\n            let g = func [r] (x: ref/i32 during r) -> ref/i32 during t => x\n            let u = g(r)\n        _ => ()\n    return 0\n", "")]
    [InlineData("c22-for-argin-v", "func mo() -> Option<ref/i32 during q> => $abort(\"no\")\nfunc ma() -> Array<ref/i32 during q> => $abort(\"no\")\nfunc k() -> i32\n    for t in ma()\n        let r = t\n        let g = func [r] (x: ref/i32 during r) -> ref/i32 during t => x\n        let u = g(r)\n    return 0\n", "")]
    [InlineData("a3b-for-nolate-i", "func nn() -> ref/i32 during q => $abort(\"no\")\nfunc id(x: ref/i32) -> ref/i32 during x => x\nfunc ma() -> Array<ref/i32 during q> => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    for t in ma()\n        let d = func [t] (y: ref/i32 during (t and w)) -> ref/i32 during w => y\n        return d(m)\n    return w\n", "UnprovenOriginRelation_Kd: let d = func [t] (y: ref/i32 during (t and w)) -> ref/i32 during w => y")]
    [InlineData("c22-pat-nolate-i", "func mo() -> Option<ref/i32 during q> => $abort(\"no\")\nfunc ma() -> Array<ref/i32 during q> => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match mo()\n        .Some(let t)\n            let d = func [t] () -> ref/i32 during w => t\n            return d()\n        _ => ()\n    return w\n", "UnprovenOriginRelation_Kd: let d = func [t] () -> ref/i32 during w => t")]
    [InlineData("c22-for-nolate-i", "func mo() -> Option<ref/i32 during q> => $abort(\"no\")\nfunc ma() -> Array<ref/i32 during q> => $abort(\"no\")\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    for t in ma()\n        let d = func [t] () -> ref/i32 during w => t\n        return d()\n    return w\n", "UnprovenOriginRelation_Kd: let d = func [t] () -> ref/i32 during w => t")]
    public void ALetOverAPatternBindingReachesItsRegion(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.1.6, 14.8.3, 15.3.6 (O-735 (A): a variable that a `let` local's Subject forms), 14.8.2 (PLAN G1974; FormBindingTypes): a `let`-bound
    // part of the value a Pattern takes apart, a match Subject not borrowed in place or a for item: each variable of it that a `let` binding
    // or an immutable for slot stores is one region of the construct with only the candidate its declaration fixes. A later `during t.s = p`
    // gives it none, so a Closure, a nested function or a returned Field that carries t has no premise for it (-own, -i: each accepted before;
    // -ref keeps its Loan's record and adds the Closure's, an independent failure, SPEC 23.1.2). A candidate the Subject gives (cand-clo-v), two
    // bindings of one variable (two-v, 14.8.3) and bounds in the own body (pl-patb, pl-ford) stay accepted. A `var` binding (14.8.2, 14.6.1) reads
    // as a `var` local: the region of the call or of the Subject that its Type names has no candidate and gives it nothing (15.3.6, "What a bound
    // gives"), so its candidate is what is stored through it: in an all-`var` construct (b-*-let-v, a-*-wr-v) and beside a `let` one, in the same
    // Tuple, another arm or a for slot (md-clo-v, xa-clo-v, fi-clo-v), or beside a `let` binding its Case leaf rests (rl-clo-v; SPEC 23.1.2: it stores
    // nothing). No sentence of SPEC says so where a `let` binding of the construct stores the same variable (ms-clo, rl-clo: the readers lean to it).
    // Two `var` bindings of one variable keep its limit: b-two-var-ba-v, the other binding written; b-two-var-i, no premise orders p and w (RS-7f
    // c1b-1 round 5).
    [Theory]
    [InlineData("pm-clo-own", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match Option.Some(mc())\n        .Some(let t)\n            let z: ref/i32 during t.s = p\n            let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n            return d(m)\n        .None => return w\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("pm-fld-own", HeldC + "func kf(p: ref/i32, m: ref/i32, w: ref/i32) -> H during w\n    origin p outlives w\n    match Option.Some(mc())\n        .Some(let t)\n            let z: ref/i32 during t.s = p\n            let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n            return H.init(r: d(m))\n        .None => return H.init(r: w)\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("pg-clo-own", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match Option.Some(mc())\n        .Some(let t) if p@follow > 0\n            let z: ref/i32 during t.s = p\n            let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n            return d(m)\n        _ => return w\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("pm-call-own", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match Option.Some(mc())\n        .Some(let t)\n            let z: ref/i32 during t.s = p\n            func g(y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n            return g(m)\n        .None => return w\n", "UnprovenOriginRelation_Kd: func g(y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("pm-call-ref", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match Option.Some(mc())@ref\n        .Some(let t)\n            let z: ref/i32 during t.s = p\n            func g(y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n            return g(m)\n        .None => return w\n", "UnprovenOriginRelation_Kd: func g(y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("pg-call-ref", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match Option.Some(mc())@ref\n        .Some(let t) if p@follow > 0\n            let z: ref/i32 during t.s = p\n            func g(y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n            return g(m)\n        _ => return w\n", "UnprovenOriginRelation_Kd: func g(y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("pf-clo-own", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    for t in [mc()]\n        let z: ref/i32 during t.s = p\n        let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n        return d(m)\n    return w\n", "UnprovenOriginRelation_Kd: let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("pf-call-own", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    for t in [mc()]\n        let z: ref/i32 during t.s = p\n        func g(y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n        return g(m)\n    return w\n", "UnprovenOriginRelation_Kd: func g(y: ref/i32 during (t.s and w)) -> ref/i32 during w => y")]
    [InlineData("pm-clo-ref", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match Option.Some(mc())@ref\n        .Some(let t)\n            let u = t\n            let z: ref/i32 during t.s = p\n            let d = func [u] (y: ref/i32 during (u.s and w)) -> ref/i32 during w => y\n            return d(m)\n        .None => return w\n", "UnprovenOriginRelation_Kd: let d = func [u] (y: ref/i32 during (u.s and w)) -> ref/i32 during w => y")]
    [InlineData("pf-clo-ref", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    for t in [mc()]@ref\n        let u = t\n        let z: ref/i32 during t.s = p\n        let d = func [u] (y: ref/i32 during (u.s and w)) -> ref/i32 during w => y\n        return d(m)\n    return w\n", "UnprovenOriginRelation_Kd: let d = func [u] (y: ref/i32 during (u.s and w)) -> ref/i32 during w => y")]
    [InlineData("pl-e01-i", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match Option.Some(nn())\n        .Some(let t0)\n            let t = t0\n            let z: ref/i32 during t0 = p\n            let d = func [t] (y: ref/i32 during (t and w)) -> ref/i32 during w => y\n            return d(m)\n        .None => return w\n", "UnprovenOriginRelation_Kd: let d = func [t] (y: ref/i32 during (t and w)) -> ref/i32 during w => y")]
    [InlineData("pl-pat-xo", HeldC + "func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    origin x outlives y\n    match mo()\n        .Some(let t)\n            let r = t\n            let z: ref/i32 during t = x\n            let k = func [r] () -> ref/i32 during y => r\n            return k()\n        .None => return y\n", "UnprovenOriginRelation_Kd: let k = func [r] () -> ref/i32 during y => r")]
    [InlineData("pl-pat-y", HeldC + "func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    match mo()\n        .Some(let t)\n            let r = t\n            let z: ref/i32 during t = y\n            let k = func [r] () -> ref/i32 during y => r\n            return k()\n        .None => return y\n", "UnprovenOriginRelation_Kd: let k = func [r] () -> ref/i32 during y => r")]
    [InlineData("pl-for-xo", HeldC + "func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    origin x outlives y\n    for t in [nn()]\n        let r = t\n        let z: ref/i32 during t = x\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\n    return y\n", "UnprovenOriginRelation_Kd: let k = func [r] () -> ref/i32 during y => r")]
    [InlineData("pl-for-y", HeldC + "func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    for t in [nn()]\n        let r = t\n        let z: ref/i32 during t = y\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\n    return y\n", "UnprovenOriginRelation_Kd: let k = func [r] () -> ref/i32 during y => r")]
    [InlineData("pl-patb-xo", HeldC + "func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    origin x outlives y\n    match mo()\n        .Some(let t)\n            let z: ref/i32 during t = x\n            let r: ref/i32 during t = z\n            return r\n        .None => return y\n", "")]
    [InlineData("pl-patb-y", HeldC + "func f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    match mo()\n        .Some(let t)\n            let z: ref/i32 during t = y\n            let r: ref/i32 during t = z\n            return r\n        .None => return y\n", "")]
    [InlineData("pl-ford-xo", OpenSlots + "    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\nfunc f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    origin x outlives y\n    for t in [D.init(p: .None, q: .None)]\n        let r = t\n        return r.thru(x)\n    return y\n", "")]
    [InlineData("pl-ford-y", OpenSlots + "    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\nfunc f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    for t in [D.init(p: .None, q: .None)]\n        let r = t\n        return r.thru(y)\n    return y\n", "")]
    [InlineData("cand-clo-v", HeldC + "struct E {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match Option.Some(E.init(v: p))\n        .Some(let t)\n            let d = func [t@move] (y: ref/i32 during (t.s and w)) -> ref/i32 during w => y\n            return d(p)\n        .None => return w\n", "")]
    [InlineData("two-v", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    match two()\n        (let a, let b)\n            let d = func [a@move, b@move] (y: ref/i32 during a.s) -> ref/i32 during b.s => y\n            return w\n", "")]
    [InlineData("two-for-v", HeldC + "func k(p: ref/i32, m: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin p outlives w\n    for (a, b) in [two()]\n        let d = func [a@move, b@move] (y: ref/i32 during a.s) -> ref/i32 during b.s => y\n        return w\n    return w\n", "")]
    [InlineData("b-mv-let-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match Option.Some(mc())\n        .Some(var t)\n            t.v = .Some(p)\n            let u = t.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n        .None => return .None\n", "")]
    [InlineData("b-fv-let-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    for var t in [mc()]\n        t.v = .Some(p)\n        let u = t.v\n        let d = func [u] () -> Option<ref/i32 during w> => u\n        return d()\n    return .None\n", "")]
    [InlineData("b-two-var-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match two()\n        (var a, var b)\n            b.v = .Some(p)\n            let u = a.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n", "Unsupported_Kd: let d = func [u] () -> Option<ref/i32 during w> => u")]
    [InlineData("b-two-var-ba-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match two()\n        (var a, var b)\n            a.v = .Some(p)\n            let u = b.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n", "Unsupported_Kd: let d = func [u] () -> Option<ref/i32 during w> => u")]
    [InlineData("b-two-var-i", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    match two()\n        (var a, var b)\n            b.v = .Some(p)\n            let u = a.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n", "Unsupported_Kd: let d = func [u] () -> Option<ref/i32 during w> => u")]
    [InlineData("a-mv-wr-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match Option.Some(mc())\n        .Some(var t)\n            t.v = .Some(p)\n            let d = func [t@move] () -> Option<ref/i32 during w> => t.v\n            return d()\n        .None => return .None\n", "")]
    [InlineData("a-fv-wr-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    for var t in [mc()]\n        t.v = .Some(p)\n        let d = func [t@move] () -> Option<ref/i32 during w> => t.v\n        return d()\n    return .None\n", "")]
    [InlineData("md-clo-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match twod()\n        (let a, var b)\n            b.v = .Some(p)\n            let u = b.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n", "")]
    [InlineData("xa-clo-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match Option.Some(twod())\n        .Some((let a, _)) if p@follow > 5 => return .None\n        .Some((_, var b))\n            b.v = .Some(p)\n            let u = b.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n        .None => return .None\n", "")]
    [InlineData("fi-clo-v", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    for (a, var b) in [twod()]\n        b.v = .Some(p)\n        let u = b.v\n        let d = func [u] () -> Option<ref/i32 during w> => u\n        return d()\n    return .None\n", "")]
    [InlineData("ms-clo", HeldC + "func kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match two()\n        (let a, var b)\n            b.v = .Some(p)\n            let u = b.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n", "")]
    [InlineData("rl-clo-v", HeldC + "enum F {s}\n    A(C during s, Nope)\n    B(C during s)\nfunc mf() -> F during q => $abort(\"no\")\nfunc kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match mf()\n        .A(let a, let n) => return .None\n        .B(var b)\n            b.v = .Some(p)\n            let u = b.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n", "UnresolvedBinding_Kd: A(C during s, Nope)")]
    [InlineData("rl-clo", HeldC + "enum F {s}\n    A(C during s, Nope)\n    B(C during s)\nfunc mf() -> F during q => $abort(\"no\")\nfunc kv(p: ref/i32, w: ref/i32) -> Option<ref/i32 during w>\n    origin p outlives w\n    match mf()\n        .A(let a, let n) => return .None\n        .B(let a2) if p@follow > 5 => return .None\n        .B(var b)\n            b.v = .Some(p)\n            let u = b.v\n            let d = func [u] () -> Option<ref/i32 during w> => u\n            return d()\n", "UnresolvedBinding_Kd: A(C during s, Nope)")]
    public void AHeldSubjectsVariableIsALetRegionOfItsConstruct(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6 ("equal and solved as one"), 15.6.5 (PLAN G1974; DECISIONS R7-M305): one call region s, or one meet, at two invariant slots
    // of a `let` local's Type is one variable, so where it has no candidate both slots are one region, and a Closure passes a Borrow from the
    // one to the other (-v); an invalid use keeps its own record alone (-i). A raw Borrow's anchor is reached: let-raw-k-i's t.a is no t.b;
    // the anchor takes no part in t.a's candidate, and what k(w) puts above it is judged against that candidate, at the construction (15.3.6,
    // PLAN G2267). t2-invmeetann-ba-*: the Borrow passed the other way. Without a candidate t.a and t.b still read the meet of the call's regions,
    // which their declaration publishes as one region (RS-7f c1b-1 round 5; labels `artifacts/units/rs-7/c1b-r4/build/r5/labels.md`).
    [Theory]
    [InlineData("t2-inv-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>) -> J{d}\n    origin d.a == s\n    origin d.b == s\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = mk(.None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n        let last = out@follow\n        out = y\n    return y\n", "")]
    [InlineData("t2-inv-i", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>) -> J{d}\n    origin d.a == s\n    origin d.b == s\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = mk(.None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    let last = out@follow\n    return y\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("t2-invback-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>) -> J{d}\n    origin d.a == s\n    origin d.b == s\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = mk(.None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.b) -> ref/i32 during t.a => z\n        out = k(own@ref)\n        let last = out@follow\n        out = y\n    return y\n", "")]
    [InlineData("t2-invparam-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>) -> J{d}\n    origin d.a == s\n    origin d.b == s\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    origin w outlives y\n    let t = mk(.None)\n    let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(w)\n", "")]
    [InlineData("t2-invparam-i", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>) -> J{d}\n    origin d.a == s\n    origin d.b == s\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = mk(.None)\n    let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(w)\n", "UnprovenOriginRelation_Kd: return k(w)")]
    [InlineData("t2-invid-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>) -> J{d}\n    origin d.a == s\n    origin d.b == s\n    return $abort(\"no\")\nfunc id<T>(v: T) -> T => v@move\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = id(mk(.None))\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n        let last = out@follow\n        out = y\n    return y\n", "")]
    [InlineData("t2-invtwo-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>) -> J{d}\n    origin d.a == s\n    origin d.b == s\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = mk(.None)\n    let u = t@move\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [u@move] (z: ref/i32 during u.a) -> ref/i32 during u.b => z\n        out = k(own@ref)\n        let last = out@follow\n        out = y\n    return y\n", "")]
    [InlineData("t2-invmeet-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>, x: Option<ref/i32 during r>) -> J{d}\n    origin d.a == (s and r)\n    origin d.b == (s and r)\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = mk(.None, .None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n        let last = out@follow\n        out = y\n    return y\n", "")]
    [InlineData("t2-invmeet-i", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>, x: Option<ref/i32 during r>) -> J{d}\n    origin d.a == (s and r)\n    origin d.b == (s and r)\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = mk(.None, .None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    let last = out@follow\n    return y\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("t2-invmeetann-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>, x: Option<ref/i32 during r>) -> J{d}\n    origin d.a == (s and r)\n    origin d.b == (s and r)\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t: J = mk(.None, .None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n        let last = out@follow\n        out = y\n    return y\n", "")]
    [InlineData("t2-invmeetann-i", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>, x: Option<ref/i32 during r>) -> J{d}\n    origin d.a == (s and r)\n    origin d.b == (s and r)\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t: J = mk(.None, .None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    let last = out@follow\n    return y\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("t2-invmeetann-ba-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>, x: Option<ref/i32 during r>) -> J{d}\n    origin d.a == (s and r)\n    origin d.b == (s and r)\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t: J = mk(.None, .None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.b) -> ref/i32 during t.a => z\n        out = k(own@ref)\n        let last = out@follow\n        out = y\n    return y\n", "")]
    [InlineData("t2-invmeetann-ba-i", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc mk(z: Option<ref/i32 during s>, x: Option<ref/i32 during r>) -> J{d}\n    origin d.a == (s and r)\n    origin d.b == (s and r)\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t: J = mk(.None, .None)\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.b) -> ref/i32 during t.a => z\n        out = k(own@ref)\n    let last = out@follow\n    return y\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("t2-invwait-v", "struct J {a, b}\n    public let p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>\n    public let q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>\n    public init(p: Option<(ref/i32 during a) -> Option<ref/i32 during a>>, q: Option<(ref/i32 during b) -> Option<ref/i32 during b>>)\n        self.p = p@move\n        self.q = q@move\nfunc nn() -> ref/i32 during q => $abort(\"no\")\nfunc mk(z: Option<ref/i32 during s>) -> J{d}\n    origin d.a == s\n    origin d.b == s\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32) -> ref/i32 during y\n    let t = mk(.Some(nn()))\n    let n: i32 = 5\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t@move] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n        let last = out@follow\n        out = y\n    return y\n", "")]
    [InlineData("let-raw-k-i", OpenSlots + "func id<T>(v: T) -> T => v@move\nfunc tie<s/T>(x: s/T during h) -> Option<ref/i32 during h>\n    s is owner or ref\n    return $abort(\"no\")\nfunc f(y: ref/i32, w: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let t = D.init(p: .Some((*p)@ref), q: .Some(y))\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        return k(w)\n", "UnprovenOriginRelation_Kd: let t = D.init(p: .Some((*p)@ref), q: .Some(y))")]
    public void ACallsRegionWithNoCandidateIsOneRegionAtEachSlot(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.6.1, 15.3.6 (PLAN G1974, G1995; DECISIONS R7-M305, R7-M310): two slots of one Type that its clause relates, one with no
    // candidate or both: the relation is a row of the local's own (FormInferredType), since the call's region is no longer the local's, and a
    // Closure that assumes it passes own's Borrow, or a longer Origin, from the one slot to the other (-i), a member function too (PLAN
    // G2045). The empty slot is no bound in the filled one's candidate (15.3.6, the owner's O-735 (A): n-let, pick, fin-let-a) and is checked
    // against it (late, copy-late: own does not outlive y; the repair leaves out the annotation). A slot that a shared raw Borrow alone
    // fills ends at its anchor, an inferred region (15.6.5), whose relation only a reader of the Borrow states: the local's relation is a
    // row unless EndsAtAnchor, read at its use, finds one (not through the call's clause), so the chain from x runs through both slots to y
    // (raw-b-u4-x; through a `let`, r2-rblet-u4-x), and own's Borrow keeps its record at the returned value (raw-b-u4-own). An exclusive
    // anchor is read the same way, by EndsAtAnchor alone (R7-M310's `Held`: never as a body local through the call's value), so x's chain is
    // unproven at the return (a-qex-u4-x; through `id`, x-id-u4-x; a meet's second operand, x3-m2-u4-x; in a Closure body, x3-nest-u4-x),
    // own's Borrow keeps its record there (a-qex-u4-own), and x that outlives y, or y itself, is accepted (a-qex-u1-xo, a-qex-u4-y).
    // A slot that a stored Function Type makes invariant (15.3.5) is bounded by its own call's region in the declaration's
    // fit; that region is a variable of the same declaration, followed (ReachedRegion), so t.b stays y (inv-fn-nlet-v) and a
    // local's Borrow into it is Refuted (inv-fn-c1-let-i).
    [Theory]
    [InlineData("letnone-i", OpenSlots + "    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\nfunc f(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    origin y outlives x\n    let own: i32 = 7\n    let t = D.init(p: .None, q: .None)\n    let u: ref/i32 during t.b = x\n    return t.thru(own@ref)\n", "UnsatisfiedOriginRelation_Kd: return t.thru(own@ref)")]
    [InlineData("wr6-i", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mk = func [x, p] ()\n        unsafe => return D.init(p: .Some((*p)@ref), q: .Some(x))\n    let t = mk()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let t = mk()")]
    [InlineData("wr7-i", OpenSlots + "func f(x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let own: i32 = 7\n    let mk = func [x, p] ()\n        unsafe => return D.init(p: .Some((*p)@ref), q: .Some(x))\n    let t = mk()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(own@ref)\n", "UnsatisfiedOriginRelation_Kd: let t = mk()")]
    [InlineData("tup8-i", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mk = func [x, p] ()\n        unsafe => return (D.init(p: .Some((*p)@ref), q: .Some(x)), 1)\n    let t = mk().0\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let t = mk().0")]
    [InlineData("mak9-i", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mm = func [x, p] ()\n        return func [x, p] ()\n            unsafe => return D.init(p: .Some((*p)@ref), q: .Some(x))\n    let mk = mm()\n    let t = mk()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let t = mk()")]
    [InlineData("cb9-i", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let go = func [x, p, a] () -> ref/i32 during x\n        let mk = func [x, p] ()\n            unsafe => return D.init(p: .Some((*p)@ref), q: .Some(x))\n        let t = mk()\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        return k(a)\n    return go()\n", "UnprovenOriginRelation_Kd: let t = mk()")]
    [InlineData("rrk-i", OpenSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mk = func [p] ()\n        unsafe => return D.init(p: .Some((*p)@ref), q: .Some((*p)@ref))\n    let t = mk()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(y)\n", "UnprovenOriginRelation_Kd: return k(y)")]
    [InlineData("nn-i", OpenSlots + "\nfunc f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let t = D.init(p: .None, q: .None)\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    return out@follow\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("nn-v", OpenSlots + "\nfunc f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let t = D.init(p: .None, q: .None)\n    var out = y\n    let own: i32 = 7\n    do\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    return out@follow\n", "")]
    [InlineData("nf-i", OpenSlots + "\nfunc f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let t = D.init(p: .None, q: .Some(n@ref))\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    return out@follow\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("n-let-v", OpenSlots + "\nfunc f(y: ref/i32) -> Option<ref/i32 during y>\n    let t = D.init(p: .None, q: .Some(y))\n    let k = func [t] () -> Option<ref/i32 during y> => t.q\n    return k()\n", "")]
    [InlineData("letlet-i", "struct D {a, b}\n    Self is Copy\n    origin a == b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n\nfunc f(y: ref/i32) -> i32\n    let s = D.init(p: .None, q: .None)\n    let t = s\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    return out@follow\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("cyc-i", "struct D {a, b}\n    Self is Copy\n    origin a outlives b\n    origin b outlives a\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n\nfunc f(y: ref/i32) -> i32\n    let t = D.init(p: .None, q: .None)\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    return out@follow\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("eqab-i", "struct T {a, b, c}\n    Self is Copy\n    origin a == b\n    origin b outlives c\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public let r: Option<ref/i32 during c>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, r: Option<ref/i32 during c>)\n        self.p = p\n        self.q = q\n        self.r = r\n\nfunc f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let m: i32 = 2\n    let t = T.init(p: .None, q: .None, r: .Some(m@ref))\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n        out = k(own@ref)\n    return out@follow\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("three-i", "struct T {a, b, c}\n    Self is Copy\n    origin a == b\n    origin b outlives c\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public let r: Option<ref/i32 during c>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, r: Option<ref/i32 during c>)\n        self.p = p\n        self.q = q\n        self.r = r\n\nfunc f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let m: i32 = 2\n    let t = T.init(p: .None, q: .None, r: .Some(m@ref))\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.c => z\n        out = k(own@ref)\n    return out@follow\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    [InlineData("three-v", "struct T {a, b, c}\n    Self is Copy\n    origin a == b\n    origin b outlives c\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public let r: Option<ref/i32 during c>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, r: Option<ref/i32 during c>)\n        self.p = p\n        self.q = q\n        self.r = r\n\nfunc f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let m: i32 = 2\n    let t = T.init(p: .None, q: .None, r: .Some(m@ref))\n    var out = y\n    do\n        let own: i32 = 7\n        let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.c => z\n        out = k(y)\n    return out@follow\n", "")]
    [InlineData("pick-v", "struct Cfg {ns, ky}\n    origin ns outlives ky\n    public let key: ref/i32 during ky\n    public let cache: Option<ref/i32 during ns>\n    public init(key: ref/i32 during ky, cache: Option<ref/i32 during ns>)\n        self.key = key\n        self.cache = cache@move\nfunc pick(y: ref/i32) -> ref/i32 during y\n    let c = Cfg.init(key: y, cache: .None)\n    let k = func [c@move] () -> ref/i32 during y => c.key\n    return k()\n", "")]
    [InlineData("fin-let-a-v", OpenSlots + "func f(y: ref/i32) -> i32\n    let n: i32 = 1\n    let m = n@ref\n    let t = D.init(p: .None, q: .Some(m))\n    let k = func [t, m] () -> Option<ref/i32 during m> => t.q\n    match k()\n        .Some(let r) => return r@follow\n        .None => return 0\n", "")]
    [InlineData("late-i", "struct Cfg {ns, ky}\n    origin ns outlives ky\n    public let key: ref/i32 during ky\n    public let cache: Option<ref/i32 during ns>\n    public init(key: ref/i32 during ky, cache: Option<ref/i32 during ns>)\n        self.key = key\n        self.cache = cache@move\nfunc late(y: ref/i32) -> i32\n    let own: i32 = 7\n    let c = Cfg.init(key: y, cache: .None)\n    let m: ref/i32 during c.ns = own@ref\n    return m@follow + c.key@follow\n", "UnsatisfiedOriginRelation_Kd: let c = Cfg.init(key: y, cache: .None)")]
    [InlineData("late-rep-v", "struct Cfg {ns, ky}\n    origin ns outlives ky\n    public let key: Option<ref/i32 during ky>\n    public let cache: Option<ref/i32 during ns>\n    public init(key: Option<ref/i32 during ky>, cache: Option<ref/i32 during ns>)\n        self.key = key@move\n        self.cache = cache@move\nfunc late(y: ref/i32) -> i32\n    let own: i32 = 7\n    let c = Cfg.init(key: .Some(y), cache: .None)\n    let m: ref/i32 = own@ref\n    return m@follow\n", "")]
    [InlineData("copy-late-i", OpenSlots + "func f(y: ref/i32) -> i32\n    let own: i32 = 7\n    let t = D.init(p: .None, q: .Some(y))\n    let u = t\n    let m: ref/i32 during u.a = own@ref\n    return 0\n", "UnsatisfiedOriginRelation_Kd: let t = D.init(p: .None, q: .Some(y))")]
    [InlineData("fi-ab-a2b-none-dir-i", "struct S {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public func f(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n    public func run(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => self.f(z)\nfunc f() -> i32\n    let y: i32 = 1\n    let y2: i32 = 2\n    var x: i32 = 3\n    let s = S.init(.None, .None)\n    let r = s.f(x@ref)\n    x = 5\n    return r@follow\n", "ComparisonLoanConflict_Kd: x = 5")]
    [InlineData("raw-b-u4-x", OpenSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let s = D.init(p: .None, q: .Some((*p)@ref))\n        let k = func [s] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(x)\n", "UnprovenOriginRelation_Kd: return k(x)")]
    [InlineData("r2-rblet-u4-x", OpenSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let ra = (*p)@ref\n        let s = D.init(p: .None, q: .Some(ra))\n        let k = func [s] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(x)\n", "UnprovenOriginRelation_Kd: return k(x)")]
    [InlineData("raw-b-u4-xo", OpenSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    origin x outlives y\n    unsafe\n        let s = D.init(p: .None, q: .Some((*p)@ref))\n        let k = func [s] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(x)\n", "")]
    [InlineData("raw-b-u1-y", OpenSlots + "    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\nfunc f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let s = D.init(p: .None, q: .Some((*p)@ref))\n        return s.thru(y)\n", "")]
    [InlineData("raw-b-u4-own", OpenSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    let own: i32 = 7\n    unsafe\n        let s = D.init(p: .None, q: .Some((*p)@ref))\n        let k = func [s] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(own@ref)\n", "UnsatisfiedOriginRelation_Kd: return k(own@ref)")]
    [InlineData("a-qex-u4-x", UniqSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let s = U.init(p: .None, q: .Some((*p)@uniq))\n        let k = func [s@move] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(x)\n", "UnprovenOriginRelation_Kd: return k(x)")]
    [InlineData("x-id-u4-x", UniqSlots + "func id<T>(v: T) -> T => v@move\nfunc f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let s = id(U.init(p: .None, q: .Some((*p)@uniq)))\n        let k = func [s@move] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(x)\n", "UnprovenOriginRelation_Kd: return k(x)")]
    [InlineData("x3-m2-u4-x", UniqSlots + "func bothu2(w: ref/i32 during r, u: uniq/i32 during s) -> uniq/i32 during (r and s) => u@move\nfunc f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let s = U.init(p: .None, q: .Some(bothu2(y, (*p)@uniq)))\n        let k = func [s@move] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(x)\n", "UnprovenOriginRelation_Kd: let s = U.init(p: .None, q: .Some(bothu2(y, (*p)@uniq))) | UnprovenOriginRelation_Kd: let k = func [s@move] (z: ref/i32 during s.a) -> ref/i32 during s.b => z | UnprovenOriginRelation_Kd: return k(x)")] // PLAN G3231: owed, 14:16 alone (SPEC 15.6.5; one failure, one record, 23.1.2)
    [InlineData("x3-nest-u4-x", UniqSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    let g = func [x, y, p] () -> ref/i32 during y\n        unsafe\n            let s = U.init(p: .None, q: .Some((*p)@uniq))\n            let k = func [s@move] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n            return k(x)\n    return g()\n", "UnprovenOriginRelation_Kd: return k(x)")]
    [InlineData("a-qex-u4-own", UniqSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    let own: i32 = 7\n    unsafe\n        let s = U.init(p: .None, q: .Some((*p)@uniq))\n        let k = func [s@move] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(own@ref)\n", "UnsatisfiedOriginRelation_Kd: return k(own@ref)")]
    [InlineData("a-qex-u1-xo", UniqSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    origin x outlives y\n    unsafe\n        let s = U.init(p: .None, q: .Some((*p)@uniq))\n        return s.thru(x)\n", "")]
    [InlineData("a-qex-u4-y", UniqSlots + "func f(x: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let s = U.init(p: .None, q: .Some((*p)@uniq))\n        let k = func [s@move] (z: ref/i32 during s.a) -> ref/i32 during s.b => z\n        return k(y)\n", "")]
    [InlineData("inv-fn-nlet-v", "struct I {a, b}\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public let h: Option<(ref/i32 during a) -> Option<ref/i32 during a>> = .None\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f(y: ref/i32) -> Option<ref/i32 during y>\n    let t = I.init(p: .None, q: .Some(y))\n    let k = func [t@move] () -> Option<ref/i32 during y> => t.q\n    return k()\n", "")]
    [InlineData("inv-fn-c1-let-i", "struct I {a, b}\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public let h: Option<(ref/i32 during a) -> Option<ref/i32 during a>> = .None\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f(y: ref/i32) -> i32\n    let x: i32 = 3\n    let s = I.init(p: .None, q: .Some(y))\n    let m: ref/i32 during s.b = x@ref\n    return m@follow\n", "UnsatisfiedOriginRelation_Kd: let m: ref/i32 during s.b = x@ref")]
    public void RelatedSlotsWithNoCandidateKeepTheirRelation(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.6.4, 8.15.2 (DECISIONS R7-M351; PLAN G1801 (8)): retention reads a captured region at each borrow pattern of the call's view,
    // never at its case-free value. `var r = z1` is `o1` where s is owner and `o1 and o` where it is ref, but m's Loan is in the Origin of
    // h's capture m alone (SPEC 15.6: "Of a Closure the Origins of its captures count", a named one "passes no Loan"), so h's result `during o1` has it in
    // no case (rvf-par-w-v; with two binders, rvf-par2-w-v) and one `during m` has it (rvf-par-i); without the write nothing conflicts (rvf-par-v).
    [Theory]
    [InlineData("rvf-par-w-v", "func k<s/T>(z1: ref/i32 during o1, x2: s/T during o) -> i32\n    s is owner or ref\n    var loc: i32 = 1\n    var r = z1\n    let c = func [r] (y: s/T during r) -> i32 => 0\n    let e = c(x2@move)\n    var m = loc@ref\n    let h = func [r, m] (z: ref/i32 during o1) -> ref/i32 during o1 => z\n    let a = h(z1)\n    loc = 2\n    return a@follow + e\n", "")]
    [InlineData("rvf-par-i", "func k<s/T>(z1: ref/i32 during o1, x2: s/T during o) -> i32\n    s is owner or ref\n    var loc: i32 = 1\n    var r = z1\n    let c = func [r] (y: s/T during r) -> i32 => 0\n    let e = c(x2@move)\n    var m = loc@ref\n    let h = func [r, m] (z: ref/i32 during o1) -> ref/i32 during m => m\n    let a = h(z1)\n    loc = 2\n    return a@follow + e\n", "ComparisonLoanConflict_Kd: loc = 2")]
    [InlineData("rvf-par2-w-v", "func k<s/T, t/U>(z1: ref/i32 during o1, x2: s/T during o, x3: t/U during o2) -> i32\n    s is owner or ref\n    t is owner or ref\n    var loc: i32 = 1\n    var r = z1\n    let c = func [r] (y: s/T during r) -> i32 => 0\n    let e = c(x2@move)\n    let c2 = func [r] (y: t/U during r) -> i32 => 0\n    let e2 = c2(x3@move)\n    var m = loc@ref\n    let h = func [r, m] (z: ref/i32 during o1) -> ref/i32 during o1 => z\n    let a = h(z1)\n    loc = 2\n    return a@follow + e + e2\n", "")]
    [InlineData("rvf-par-v", "func k<s/T>(z1: ref/i32 during o1, x2: s/T during o) -> i32\n    s is owner or ref\n    var loc: i32 = 1\n    var r = z1\n    let c = func [r] (y: s/T during r) -> i32 => 0\n    let e = c(x2@move)\n    var m = loc@ref\n    let h = func [r, m] (z: ref/i32 during o1) -> ref/i32 during o1 => z\n    let a = h(z1)\n    return a@follow + e\n", "")]
    public void AClosureResultRetainsItsCapturedRegionAtEachCase(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.6.5 (a region solved from its lower bounds with no candidate outlives only its fixed or finite ends), 15.3.6 (DECISIONS
    // R7-M351): where x.s reads its lower bounds and has no strongest end (s ref, v owner: q and w), it outlives only q and w there, never its
    // upper bound `static`, so g's result `during t` retains nothing of the receiver (rvl-e3-v). One `during w`, an end of every case, has what is in
    // z's Origin, never the Loan in mm's (SPEC 15.6; rvl-e3-w-v), which one `during mm` has (rvl-e3-i).
    [Theory]
    [InlineData("rvl-e3-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, w: ref/i32, t: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    var loc: i32 = 1\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    var mm = loc@ref\n    let g = func [z, mm] (y: ref/i32 during t) -> ref/i32 during t => y\n    let a = g(t)\n    loc = 2\n    return a@follow\n", "")]
    [InlineData("rvl-e3-w-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    var loc: i32 = 1\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    var mm = loc@ref\n    let g = func [z, mm] (y: ref/i32 during w) -> ref/i32 during w => y\n    let a = g(w)\n    loc = 2\n    return a@follow\n", "")]
    [InlineData("rvl-e3-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, v/U>(p: ref/i32 during static, q: ref/i32, m: ref/i32, w: ref/i32) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin m outlives q\n    origin m outlives w\n    var loc: i32 = 1\n    var h: Option<C{x}> = .None\n    let z: ref/i32 during x.s = p\n    let k: Option<s/(ref/i32 during x.s) during q> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let k3: Option<v/(ref/i32 during x.s) during m> = .None\n    var mm = loc@ref\n    let g = func [z, mm] (y: ref/i32 during w) -> ref/i32 during mm => mm\n    let a = g(w)\n    loc = 2\n    return a@follow\n", "ComparisonLoanConflict_Kd: loc = 2")]
    public void ALowerRegionWithNoStrongestEndRetainsOnlyThroughItsEnds(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.6.1 (DECISIONS R7-M305, R7-M318): a clause of a Type over a `let` region of the body with no candidate, which
    // its call's region was before the declaration, is a row of the call that instantiates the Type (RequireClause), as over that call's
    // region: a generic or method call on the local proves nothing of it from the premises (-v; b4-arg-v was a false UnprovenConstraint_Kd),
    // and a use that the relation does not allow keeps its own record (-i).
    [Theory]
    [InlineData("b4-arg-v", "struct S {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc use<T>(v: T) => ()\nfunc f() -> i32\n    var x: i32 = 3\n    let s = S.init(.None, .None)\n    use(s)\n    let z: ref/i32 during s.a = x@ref\n    return z@follow\n", "")]
    [InlineData("c4-thru-half-v", "struct S {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public func m(self: ref/Self) -> i32 => 1\n    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    let s = S.init(.None, .Some(y))\n    return s.thru(y)\n", "")]
    [InlineData("d1-thru-i", "struct S {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public func m(self: ref/Self) -> i32 => 1\n    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    let s = S.init(.None, .None)\n    return s.thru(x)\n", "UnprovenOriginRelation_Kd: return s.thru(x)")]
    [InlineData("d2-w-i", "struct S {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public func m(self: ref/Self) -> i32 => 1\n    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nstruct W<T>\n    public let s: T\n    public init(s: T) => self.s = s@move\nfunc conv(w: ref/W<S{d}>, z: ref/i32 during d.a) -> ref/i32 during d.b => z\nfunc f(x: ref/i32, y: ref/i32) -> ref/i32 during y\n    let s = S.init(.None, .None)\n    let w = W.init(s)\n    return conv(w@ref, x)\n", "UnprovenOriginRelation_Kd: return conv(w@ref, x)")]
    [InlineData("e1-loan-i", "struct S {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public func m(self: ref/Self) -> i32 => 1\n    public func thru(self: ref/Self, z: ref/i32 during a) -> ref/i32 during b => z\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f(y: ref/i32) -> i32\n    let s = S.init(.None, .None)\n    var out = y\n    do\n        let own: i32 = 7\n        out = s.thru(own@ref)\n    return out@follow\n", "ComparisonLoanConflict_Kd: let own: i32 = 7")]
    public void AClauseOverALetRegionWithNoCandidateIsTheCallsRow(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 3.2.1, 15.3.4, 15.4.4 (DECISIONS R4-M159, R7-M305): a Closure's Type names an Origin of its environment again where its signature
    // does: one variable of a `let` local, whichever captures hold it (ea-et: e and t both), through a copy, a Tuple and a Closure's result;
    // pub2-v holds it in a Function value's signature alone, a contract. A copy of the local states the relation no second time (e-local2-i).
    [Theory]
    [InlineData("envres-i", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mm = func [x, p] ()\n        unsafe\n            let t = D.init(p: .Some((*p)@ref), q: .Some(x))\n            return func [t] () => t\n    let g = mm()\n    let t = g()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let g = mm()")]
    [InlineData("envres-v", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    origin a outlives x\n    let mm = func [x, p] ()\n        unsafe\n            let t = D.init(p: .Some((*p)@ref), q: .Some(x))\n            return func [t] () => t\n    let g = mm()\n    let t = g()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "")]
    [InlineData("ev-copy-i", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mm = func [x, p] ()\n        unsafe\n            let t = D.init(p: .Some((*p)@ref), q: .Some(x))\n            return func [t] () => t\n    let g = mm()\n    let h = g\n    let t = h()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let g = mm()")]
    [InlineData("ev-tup-i", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mm = func [x, p] ()\n        unsafe\n            let t = D.init(p: .Some((*p)@ref), q: .Some(x))\n            return func [t] () => t\n    let g = (mm(), 1)\n    let t = g.0()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let g = (mm(), 1)")]
    [InlineData("ee-loc-i", OpenSlots + "struct E {s}\n    Self is Copy\n    public let v: Option<ref/i32 during s>\n    public init(v: Option<ref/i32 during s>)\n        self.v = v\nfunc f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mm = func [x, p] ()\n        unsafe\n            let t = D.init(p: .Some((*p)@ref), q: .Some(x))\n            let e = E.init(t.p)\n            return func [e, t] () => t\n    let g = mm()\n    let t = g()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let g = mm()")]
    [InlineData("ee-tup-i", OpenSlots + "struct E {s}\n    Self is Copy\n    public let v: Option<ref/i32 during s>\n    public init(v: Option<ref/i32 during s>)\n        self.v = v\nfunc f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mm = func [x, p] ()\n        unsafe\n            let t = D.init(p: .Some((*p)@ref), q: .Some(x))\n            return (t, func [t] () => t)\n    let g = mm()\n    let t = g.1()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let g = mm()")]
    [InlineData("ea-et-i", OpenSlots + "struct E {s}\n    Self is Copy\n    public let v: Option<ref/i32 during s>\n    public init(v: Option<ref/i32 during s>)\n        self.v = v\nfunc f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let mm = func [x, p] ()\n        unsafe\n            let t = D.init(p: .Some((*p)@ref), q: .Some(x))\n            let e: E during t.a = E.init(t.p)\n            return func [e, t] () => t\n    let g = mm()\n    let t = g()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let g = mm()")]
    [InlineData("ea-et-v", OpenSlots + "struct E {s}\n    Self is Copy\n    public let v: Option<ref/i32 during s>\n    public init(v: Option<ref/i32 during s>)\n        self.v = v\nfunc f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    origin a outlives x\n    let mm = func [x, p] ()\n        unsafe\n            let t = D.init(p: .Some((*p)@ref), q: .Some(x))\n            let e: E during t.a = E.init(t.p)\n            return func [e, t] () => t\n    let g = mm()\n    let t = g()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "")]
    [InlineData("pub2-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc pass(v: ref/i32) -> ref/i32 during v => v\nfunc both(a: ref/i32, b: ref/i32) -> ref/i32 => a\nfunc f(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n    origin hz.s outlives t\n    let f1 = func [hz@move, t] ()\n        var zk: C{z} = hz@move\n        var n: ref/i32 = t\n        let p2: (ref/i32 during z.s) -> ref/i32 during n = func [] (y: ref/i32 during z.s) -> ref/i32 during z.s => y\n        let p3: (ref/i32 during z.s) -> ref/i32 during t = p2@move\n        return func [p3@move] (y: ref/i32 during z.s) -> ref/i32 during t => p3(y)\n    let g = f1@move()\n    return g(x)\n", "")]
    [InlineData("e-local2-i", OpenSlots + "func f(a: ref/i32, x: ref/i32, p: raw/i32) -> ref/i32 during x\n    let d = D.init(p: .None, q: .Some(x))\n    let g = func [d] () => d\n    let h = g\n    let t = h()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: let d = D.init(p: .None, q: .Some(x))")]
    public void AClosureTypesOriginArgumentIsItsEnvironmentsRegion(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.6.1 (DECISIONS: G572 U1): a body's clause is an obligation, so one over an enclosing region is A5's row, judged at the clause: a
    // later bound that does not hold (c1i), in a meet (e3), two bodies below the region (e6), through a slot (e2).
    [Theory]
    [InlineData(ClauseOver + "        let w: i32 = 1\n            origin r outlives p\n" + ClauseEnd, "origin r outlives p")]
    [InlineData(ClauseOver + "        let w: i32 = 1\n            origin (r and p) outlives p\n" + ClauseEnd, "origin (r and p) outlives p")]
    [InlineData(See + "func f(p: ref/i32)\n    var q: i32 = 1\n    var r = p\n    let c = func [r] () -> i32\n        let d = func [r] () -> i32\n            let w: i32 = 1\n                origin r outlives p\n            return w\n        return d()\n    r = q@ref\n    let n = c()\n    see(n@ref)\n" + Main, "origin r outlives p")]
    [InlineData(See + "struct H {s}\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\nfunc f(p: ref/i32)\n    var q: i32 = 1\n    var r = p\n    let c = func [r, p] () -> i32\n        let h0 = H.init(p)\n        let h: H{x} = h0@move\n            origin r outlives x.s\n            origin x.s == p\n        return h.item@follow\n    r = q@ref\n    let n = c()\n    see(n@ref)\n" + Main, "origin r outlives x.s")]
    public void AClauseOverAnEnclosingRegionIsARow(string source, string clause)
        => MirTargetSide.Check(source, (DiagnosticCode.UnprovenOriginRelation_Kd, MirTargetSide.At(clause, null)));

    // SPEC 15.6.5's Closure sentence, 15.3.6 (R7-O2 A1; was G572's recorded limit, BU-127): a region at the shorter end of a direction of a
    // relation the body checks (of `==` or `outlives`) reads as its value where the body carries it. R's one bound p makes R outlive p and
    // p outlive R: a stated local through `uniq` (i1), a call's equal Origins in either order (e1, also q5; i3), a clause `r == p` (c5i,
    // also a4v) and `s == r` (v3), the laws `r == (r and p)` (l2v) and `(r and p) outlives r` (l4v), and the Closure writing p into its
    // `[var r]` (z3v). Each was rejected with UnprovenOriginRelation_Kd before.
    [Theory]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    var outer = func [var r] ()\n        let u = r@uniq\n        let h: uniq/(ref/i32 during p) = u\n        see(h@follow)\n    outer()\n" + Main)]
    [InlineData("func same(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o))\n    ()\nfunc f(p: ref/i32)\n    var r = p\n    var s = p\n    var outer = func [var r] (h: uniq/(ref/i32 during p))\n        same(h, r@uniq)\n    outer(s@uniq)\n" + Main)]
    [InlineData("func same(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o))\n    ()\nfunc f(p: ref/i32)\n    var r = p\n    var s = p\n    var outer = func [var r] (h: uniq/(ref/i32 during p))\n        same(r@uniq, h)\n    outer(s@uniq)\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin r == p\n        return w\n    let n = c()\n    see(n@ref)\n" + Main)]
    [InlineData(See + "func f(s: ref/i32)\n    var r = s\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin s == r\n        return w\n    let n = c()\n    see(n@ref)\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin r == (r and p)\n        return w\n    let n = c()\n    see(n@ref)\n" + Main)]
    [InlineData(See + "func f(p: ref/i32)\n    var a: i32 = 3\n    var r = p\n    r = a@ref\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin (r and p) outlives r\n        return w\n    let n = c()\n    see(n@ref)\n" + Main)]
    [InlineData("func put(h: uniq/(ref/i32 during o), v: ref/i32 during o)\n    h@follow = v\nfunc f(p: ref/i32) -> ref/i32 during p\n    var r = p\n    var c = func [var r, p] () -> ref/i32 during p\n        put(r@uniq, p)\n        return r\n    return c()\n" + Main)]
    public void ARegionAtTheShorterEndReadsAsItsValue(string source)
        => MirTargetSide.Check(source);

    // SPEC 15.6.5 ("`a == b` is edges both ways"; DECISIONS: G572 U1): with the region second of `==`, the backward direction has it at the
    // longer end, so it is a row too and Binding's judge never takes it as holding. R's bound p: a clause `static == r` (q1), an explicit Type
    // argument naming R at `uniq` with a `static` holder (q14, base's record at the argument), a meet first (w6); R's bounds `static` and p
    // (v1i), `static` and a local Borrow (v2i).
    [Theory]
    [InlineData(See + "func f(p: ref/i32)\n    var r = p\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin static == r\n        return w\n    let n = c()\n    see(n@ref)\n" + Main, "origin static == r", null)]
    [InlineData(See + "func id<T>(v: T) -> T => v@move\nfunc f(p: ref/i32)\n    var r = p\n    let outer = func (h0: uniq/(ref/i32 during static))\n        let h = id<uniq/(ref/i32 during r)>(h0)\n        see(h@follow)\n    see(r)\n" + Main, "id<uniq/(ref/i32 during r)>(h0)", "h0")]
    [InlineData(See + "func f(p: ref/i32)\n    var a: i32 = 1\n    var r = a@ref\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin (static and p) == r\n        return w\n    let n = c()\n    see(n@ref)\n" + Main, "origin (static and p) == r", null)]
    [InlineData(See + "func f(s: ref/i32 during static, p: ref/i32)\n    var r = s\n    r = p\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin static == r\n        return w\n    let n = c()\n    see(n@ref)\n" + Main, "origin static == r", null)]
    [InlineData("func id<T>(v: T) -> T => v@move\nfunc f(x: uniq/(ref/i32 during static), s: ref/i32 during static)\n    var a: i32 = 7\n    var r = s\n    r = a@ref\n    let outer = func [r] (h0: uniq/(ref/i32 during static))\n        let h = id<uniq/(ref/i32 during r)>(h0)\n        h@follow = r\n    outer(x)\n" + Main, "id<uniq/(ref/i32 during r)>(h0)", "h0")]
    public void AnEqualityWithTheRegionSecondIsA5s(string source, string context, string? subject)
        => MirTargetSide.Check(source, (DiagnosticCode.UnprovenOriginRelation_Kd, MirTargetSide.At(context, subject)));

    // Their valid twins: R's only bound is `static`, so both directions hold, at a clause (v1) and at a Type argument with the store (v2).
    [Theory]
    [InlineData(See + "func f(s: ref/i32 during static)\n    var r = s\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin static == r\n        return w\n    let n = c()\n    see(n@ref)\n" + Main)]
    [InlineData("func id<T>(v: T) -> T => v@move\nfunc f(x: uniq/(ref/i32 during static), s: ref/i32 during static)\n    var r = s\n    let outer = func [r] (h0: uniq/(ref/i32 during static))\n        let h = id<uniq/(ref/i32 during r)>(h0)\n        h@follow = r\n    outer(x)\n" + Main)]
    public void AnEqualityWithTheRegionSecondHoldsByItsBound(string source)
        => MirTargetSide.Check(source);

    // The twin of c1i: the region's one bound holds, and the row is judged, not skipped.
    [Fact]
    public void AClauseAnEnclosingRegionMeetsHolds()
        => MirTargetSide.Check(See + "func f(p: ref/i32)\n    var r = p\n    let c = func [r] () -> i32\n        let w: i32 = 1\n            origin r outlives p\n        return w\n    let n = c()\n    see(n@ref)\n" + Main);

    // SPEC 15.2.3, 15.3.6, 7.7.4 (the owner's O-481 (b), verbatim 「O-481 は (b) でよいです」; O-471 (a); R7-O2 A1+A2): an erasure's Owned
    // condition reads a local `var` region as its candidate once its body is bound, its own body's region (A2's half) or one the body
    // carries (O-443 (a), O-466 (b)), in turn: an Owned proof that reads a region with no answer yet while a body is bound is the erasure's
    // obligation, judged in Binding's Final prologue (JudgeErasedOwned). Valid, each `static` through R's one bound: the erasure in the
    // region's own body of a literal (s2: through y's `let`; eo0v, eol0v: a later `r = p`, `b = p`) or of a named Closure value (e6v, s2h,
    // rv1v: its result during R itself; dev's O-61 (a) reading superseded for the Owned condition); in a nested body that carries R (c11,
    // c11own0, s2own0), at a `return` (rt1v) and at a call's argument (ag1v: a Closure literal bound at its destination, judged at the
    // literal, not by the applicability row that judges a named value's erasure, s2c). An object view's payload erasure reads the same
    // (obj1v, SPEC 15.8.1: RequireObjectErasure takes the same obligation). Each was rejected with UnprovenConstraint_Kd before. Where a
    // call's region has R for a source, the bounds so far prove the erasure, which is judged again there: ec*v stay valid, and a function
    // reference's Constraints over that region are judged again alike (ecrefv). A reference's Constraints that read such a region with no
    // answer yet wait in the same way (SPEC 10.5, 8.3.3; PLAN G2331): the `var` itself, plain, in parentheses, twice and beside a clause that
    // holds at once (rfv, rfpv, rf2v, rfbv), and an enclosing body's in a Closure that carries it (rfcv). Each was rejected with
    // UnprovenConstraint_Kd at the reference before.
    [Theory]
    [InlineData("s2", See + "func f(s: ref/i32 during static)\n    var r = s\n    let c = func [r] () => r\n    let y = c()\n    var g: () -> ref/i32 during static = func [y] () => y\n    see(g())\n" + Main)]
    [InlineData("e6v", See + "func t(x: ref/i32 during static)\n    var s = x\n    let c = func [s] () => s\n    let f: () -> ref/i32 during static = c@move\n    see(f())\n" + Main)]
    [InlineData("s2h", See + "func f(s: ref/i32 during static)\n    var r = s\n    let c = func [r] () => r\n    let y = c()\n    let g = func [y] () => y\n    var h: () -> ref/i32 during static = g@move\n    see(h())\n" + Main)]
    [InlineData("eo0v", "func keepStatic(x: ref/i32 during static) -> i32 => x@follow\nfunc needOwned<T>(x: T) -> i32\n    T is Owned\n    return 0\npublic func main() => ()\nfunc f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let g: () -> i32 = func [r] () -> i32 => r@follow\n    r = p\n    return g()\n")]
    [InlineData("eol0v", "func keepStatic(x: ref/i32 during static) -> i32 => x@follow\nfunc needOwned<T>(x: T) -> i32\n    T is Owned\n    return 0\npublic func main() => ()\nfunc f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let r = b\n    let g: () -> i32 = func [r] () -> i32 => r@follow\n    b = p\n    return g()\n")]
    [InlineData("ag1v", "func takeFn(g: () -> i32) -> i32 => g()\npublic func main() => ()\nfunc f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32\n        return takeFn(func [r] () -> i32 => r@follow)\n    r = p\n    return c()\n")]
    [InlineData("obj1v", "open struct Base\n    protected init() => ()\nstruct Leaf<T>: Base\n    public init(): base() => ()\npublic func main() => ()\nfunc f(s: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = s\n    let h = Kimi.Intrinsics.makeObj(Leaf<ref/i32 during r>.init())\n    let v = h@objref/Base\n    r = s\n    return 0\n")]
    [InlineData("rt1v", "func takeFn(g: () -> i32) -> i32 => g()\npublic func main() => ()\nfunc f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> () -> i32\n        return func [r] () -> i32 => r@follow\n    r = p\n    return c()()\n")]
    [InlineData("c11", See + "func f(p: ref/i32 during static)\n    var r = p\n    let outer = func [r] ()\n        let inner = func [r] () => r\n        let g: () -> ref/i32 during static = inner@move\n        see(g())\n    outer()\n" + Main)]
    [InlineData("c11own0", "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let outer = func [r] () -> i32\n        let inner = func [r] () -> i32 => r@follow\n        let g: () -> i32 = inner@move\n        return g()\n    return outer()\n" + Main)]
    [InlineData("s2own0", "func f(s: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = s\n    let c = func [r] () => r\n    let y = c()\n    var g: () -> i32 = func [y] () => y@follow\n    return g()\n" + Main)]
    [InlineData("rv1v", "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> ref/i32 during r => r\n    let g: () -> ref/i32 during r = c@move\n    r = p\n    return g()@follow\n" + Main)]
    [InlineData("ec1v", CallOfVar + "    let g: () -> i32 = func [t] () -> i32 => t@follow\n    b = p\n    return 0\n")]
    [InlineData("ec2v", CallOfVar + "    let c = func [t] () -> i32 => t@follow\n    let g: () -> i32 = c@move\n    b = p\n    return 0\n")]
    [InlineData("ecag2v", CallOfVar + "    let c = func [t] () -> i32 => t@follow\n    let g = takeFn(c@move)\n    b = p\n    return 0\n")]
    [InlineData("ecchv", CallOfVar + "    let t2 = id2(.Some(t))\n    let g = takeFn(func [t2] () -> i32 => t2@follow)\n    b = p\n    return 0\n")]
    [InlineData("ecobjv", CallOfVar + "    let h = Kimi.Intrinsics.makeObj(Leaf<ref/i32 during t>.init())\n    let v = h@objref/Base\n    b = p\n    return 0\n")]
    [InlineData("ecrefv", CallOfVar + "    let r = need<ref/i32 during t>\n    b = p\n    return r(t)\n")]
    [InlineData("rfv", CallOfVar + "    let r = need<ref/i32 during b>\n    b = p\n    return r(b)\n")]
    [InlineData("rfpv", CallOfVar + "    let r = (need<ref/i32 during b>)\n    b = p\n    return r(b)\n")]
    [InlineData("rf2v", CallOfVar + "    let r = need<ref/i32 during b>\n    let r2 = need<ref/i32 during b>\n    b = p\n    return r(b) + r2(b)\n")]
    [InlineData("rfbv", RefBoth + CallOfVar + "    let r = refBoth<ref/i32 during b, i32>\n    b = p\n    return r(b, 1)\n")]
    [InlineData("rfcv", CallOfVar + "    let c = func [b] () -> i32\n        let r = need<ref/i32 during b>\n        return r(b)\n    b = p\n    return c()\n")]
    [InlineData("s2c", See + "func two(f: () -> ref/i32 during static)\n    see(f())\nfunc t(x: ref/i32 during static)\n    var s = x\n    let c = func [s] () => s\n    two(c@move)\n" + Main)]
    [InlineData("e6c", See + "struct H\n    public var f: () -> ref/i32 during static\n    public init(f: () -> ref/i32 during static)\n        self.f = f@move\nfunc g(s: ref/i32 during static)\n    var r = s\n    let c = func [r] () => r\n    let h = H.init(c@move)\n    see(h.f())\n" + Main)]
    [InlineData("s9", See + "func two(f: () -> ref/i32 during static)\n    see(f())\nfunc k(s: ref/i32 during static)\n    var r = s\n    let c = func [r] () => r\n    let y = c()\n    let g = func [y] () => y\n    two(g@move)\n" + Main)]
    public void AnErasuresOwnedReadsAVarRegionsCandidateOnceItsBodyIsBound(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);

    // SPEC 15.3.6 (a candidate over all of the variable's bounds), 15.2.3, 15.6.5 (R7-O2 A1+A2; the owner's O-471 (a), O-481 (b)): a `var`
    // region's candidate has an answer only once its body is bound (RegionValue's gate, RegionBounded), so an erasure's Owned proof that
    // reads it while a body is bound is judged at Final (JudgeErasedOwned). A bound recorded after the literal (`r = n@ref`; through
    // `var r = b` in c11b; `b = n@ref` through `let r = b` in eol0n) is in the candidate: rejected. In the region's own body, where `n@ref` is a
    // Borrow local to the body, the chain to `static` is Refuted (SPEC 15.6.5): UnsatisfiedConstraint_Kd (s2own, s2late, eo0n, eol0n, rv1n;
    // dev's Unknown was judged before the bound existed, a record-kind move under Q13); in a nested body (c11own, c11late, c11b, rt1n)
    // `n@ref` is an enclosing Borrow, fixed there: Unknown, UnprovenConstraint_Kd. A relation's record stays beside it (c11late, s2late,
    // c11b). Their valid twins: AnErasuresOwnedReadsAVarRegionsCandidateOnceItsBodyIsBound. Through a call's result the same (PLAN G2297):
    // ec*n were accepted, and one written in a loop read ended storage natively (g2245/review: -842150451 for 7); so does a function
    // reference whose Constraint asks Owned of that region (ecrefn, SPEC 8.3.3, 10.5). A reference that waited is told once, at the reference
    // (PLAN G2331): the `var` itself, plain and twice (rfn, rf2n: each its own) and in a Closure that carries it (rfcn); beside a clause that
    // is never proven: FunctionReferenceConditionTest. A refuted clause never waits (rfrn: `uniq/T` is not Copy). An erasure at an argument
    // is judged again likewise (PLAN G2331; O-406 (a)'s located limit before): s2cn, e6cn, s9n, twins of s2c, e6c, s9.
    [Theory]
    [InlineData("c11own", "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let outer = func [r] () -> i32\n        let inner = func [r] () -> i32 => r@follow\n        let g: () -> i32 = inner@move\n        return g()\n    r = n@ref\n    return outer()\n" + Main, "UnprovenConstraint_Kd: let g: () -> i32 = inner@move")]
    [InlineData("s2own", "func f(s: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = s\n    let c = func [r] () => r\n    let y = c()\n    var g: () -> i32 = func [y] () => y@follow\n    r = n@ref\n    return g()\n" + Main, "UnsatisfiedConstraint_Kd: var g: () -> i32 = func [y] () => y@follow")]
    [InlineData("c11late", See + "func f(p: ref/i32 during static)\n    let n: i32 = 1\n    var r = p\n    let outer = func [r] ()\n        let inner = func [r] () => r\n        let g: () -> ref/i32 during static = inner@move\n        see(g())\n    r = n@ref\n    outer()\n" + Main, "UnprovenConstraint_Kd: let g: () -> ref/i32 during static = inner@move | UnprovenOriginRelation_Kd: let g: () -> ref/i32 during static = inner@move")]
    [InlineData("s2late", See + "func f(s: ref/i32 during static)\n    let n: i32 = 1\n    var r = s\n    let c = func [r] () => r\n    let y = c()\n    var g: () -> ref/i32 during static = func [y] () => y\n    r = n@ref\n    see(g())\n" + Main, "UnsatisfiedConstraint_Kd: var g: () -> ref/i32 during static = func [y] () => y | UnprovenOriginRelation_Kd: var g: () -> ref/i32 during static = func [y] () => y")]
    [InlineData("c11b", See + "func f(p: ref/i32 during static)\n    let n: i32 = 1\n    var b = p\n    var r = b\n    let outer = func [r] ()\n        let inner = func [r] () => r\n        let g: () -> ref/i32 during static = inner@move\n        see(g())\n    b = n@ref\n    outer()\n" + Main, "UnprovenConstraint_Kd: let g: () -> ref/i32 during static = inner@move | UnprovenOriginRelation_Kd: let g: () -> ref/i32 during static = inner@move")]
    [InlineData("eo0n", "func keepStatic(x: ref/i32 during static) -> i32 => x@follow\nfunc needOwned<T>(x: T) -> i32\n    T is Owned\n    return 0\npublic func main() => ()\nfunc f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let g: () -> i32 = func [r] () -> i32 => r@follow\n    r = n@ref\n    return g()\n", "UnsatisfiedConstraint_Kd: let g: () -> i32 = func [r] () -> i32 => r@follow")]
    [InlineData("eol0n", "func keepStatic(x: ref/i32 during static) -> i32 => x@follow\nfunc needOwned<T>(x: T) -> i32\n    T is Owned\n    return 0\npublic func main() => ()\nfunc f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var b = p\n    let r = b\n    let g: () -> i32 = func [r] () -> i32 => r@follow\n    b = n@ref\n    return g()\n", "UnsatisfiedConstraint_Kd: let g: () -> i32 = func [r] () -> i32 => r@follow")]
    [InlineData("ag1n", "func takeFn(g: () -> i32) -> i32 => g()\npublic func main() => ()\nfunc f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> i32\n        return takeFn(func [r] () -> i32 => r@follow)\n    r = n@ref\n    return c()\n", "UnprovenConstraint_Kd: return takeFn(func [r] () -> i32 => r@follow)")]
    [InlineData("obj1n", "open struct Base\n    protected init() => ()\nstruct Leaf<T>: Base\n    public init(): base() => ()\npublic func main() => ()\nfunc f(s: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = s\n    let h = Kimi.Intrinsics.makeObj(Leaf<ref/i32 during r>.init())\n    let v = h@objref/Base\n    r = n@ref\n    return 0\n", "UnprovenConstraint_Kd: let v = h@objref/Base")]
    [InlineData("rt1n", "func takeFn(g: () -> i32) -> i32 => g()\npublic func main() => ()\nfunc f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> () -> i32\n        return func [r] () -> i32 => r@follow\n    r = n@ref\n    return c()()\n", "UnprovenConstraint_Kd: return func [r] () -> i32 => r@follow")]
    [InlineData("rv1n", "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func [r] () -> ref/i32 during r => r\n    let g: () -> ref/i32 during r = c@move\n    r = n@ref\n    return g()@follow\n" + Main, "UnsatisfiedConstraint_Kd: let g: () -> ref/i32 during r = c@move")]
    [InlineData("ec1n", CallOfVar + "    let g: () -> i32 = func [t] () -> i32 => t@follow\n    b = n@ref\n    return 0\n", "UnsatisfiedConstraint_Kd: let g: () -> i32 = func [t] () -> i32 => t@follow")]
    [InlineData("ec2n", CallOfVar + "    let c = func [t] () -> i32 => t@follow\n    let g: () -> i32 = c@move\n    b = n@ref\n    return 0\n", "UnsatisfiedConstraint_Kd: let g: () -> i32 = c@move")]
    [InlineData("ecag2n", CallOfVar + "    let c = func [t] () -> i32 => t@follow\n    let g = takeFn(c@move)\n    b = n@ref\n    return 0\n", "UnsatisfiedConstraint_Kd: let g = takeFn(c@move)")]
    [InlineData("ecchn", CallOfVar + "    let t2 = id2(.Some(t))\n    let g = takeFn(func [t2] () -> i32 => t2@follow)\n    b = n@ref\n    return 0\n", "UnsatisfiedConstraint_Kd: let g = takeFn(func [t2] () -> i32 => t2@follow)")]
    [InlineData("ecobjn", CallOfVar + "    let h = Kimi.Intrinsics.makeObj(Leaf<ref/i32 during t>.init())\n    let v = h@objref/Base\n    b = n@ref\n    return 0\n", "UnprovenConstraint_Kd: let v = h@objref/Base")]
    [InlineData("ecrefn", CallOfVar + "    let r = need<ref/i32 during t>\n    b = n@ref\n    return 0\n", "UnprovenConstraint_Kd: let r = need<ref/i32 during t>")]
    [InlineData("rfn", CallOfVar + "    let r = need<ref/i32 during b>\n    b = n@ref\n    return 0\n", "UnprovenConstraint_Kd: let r = need<ref/i32 during b>")]
    [InlineData("rf2n", CallOfVar + "    let r = need<ref/i32 during b>\n    let r2 = need<ref/i32 during b>\n    b = n@ref\n    return 0\n", "UnprovenConstraint_Kd: let r = need<ref/i32 during b> | UnprovenConstraint_Kd: let r2 = need<ref/i32 during b>")]
    [InlineData("rfcn", CallOfVar + "    let c = func [b] () -> i32\n        let r = need<ref/i32 during b>\n        return r(b)\n    b = n@ref\n    return c()\n", "UnprovenConstraint_Kd: let r = need<ref/i32 during b>")]
    [InlineData("rfrn", RefBoth + CallOfVar + "    let r = refBoth<ref/i32 during b, uniq/(ref/i32 during b)>\n    b = p\n    return 0\n", "UnsatisfiedConstraint_Kd: let r = refBoth<ref/i32 during b, uniq/(ref/i32 during b)>")]
    [InlineData("s2cn", See + "func two(f: () -> ref/i32 during static)\n    see(f())\nfunc t(x: ref/i32 during static)\n    let n: i32 = 1\n    var s = x\n    let c = func [s] () => s\n    two(c@move)\n    s = n@ref\n" + Main, "UnsatisfiedConstraint_Kd: two(c@move) | UnsatisfiedOriginRelation_Kd: two(c@move)")]
    [InlineData("e6cn", See + "struct H\n    public var f: () -> ref/i32 during static\n    public init(f: () -> ref/i32 during static)\n        self.f = f@move\nfunc g(s: ref/i32 during static)\n    let n: i32 = 1\n    var r = s\n    let c = func [r] () => r\n    let h = H.init(c@move)\n    see(h.f())\n    r = n@ref\n" + Main, "UnsatisfiedConstraint_Kd: let h = H.init(c@move) | UnsatisfiedOriginRelation_Kd: let h = H.init(c@move)")]
    [InlineData("s9n", See + "func two(f: () -> ref/i32 during static)\n    see(f())\nfunc k(s: ref/i32 during static)\n    let n: i32 = 1\n    var r = s\n    let c = func [r] () => r\n    let y = c()\n    let g = func [y] () => y\n    two(g@move)\n    r = n@ref\n" + Main, "UnsatisfiedConstraint_Kd: two(g@move) | UnsatisfiedOriginRelation_Kd: two(g@move)")]
    public void ACarriedVarRegionsCandidateIsReadOnceItsBodyIsBound(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.2.3, 7.7.4, 8.3.3 (PLAN G2931): the same where only a held Closure's signature names t's region, so that no Type in the value
    // states an Origin (MayNameOrigin): a Closure inside a captured Tuple or object, whose complete Type is asked, and a function
    // reference's bound argument. A Closure that is itself the capture brings only its own captures.
    [Theory]
    [InlineData("tuple", "    let k = (g@move, 1)\n    let e: () -> i32 = func [k@move] () -> i32 => 0\n", "UnsatisfiedConstraint_Kd: let e: () -> i32 = func [k@move] () -> i32 => 0")]
    [InlineData("handle", "    let h = g@move@obj\n    let e: () -> i32 = func [h@move] () -> i32 => 0\n", "UnsatisfiedConstraint_Kd: let e: () -> i32 = func [h@move] () -> i32 => 0")]
    [InlineData("reference", "    let e = apply(g@move, need)\n", "UnprovenConstraint_Kd: let e = apply(g@move, need)")]
    public void ARegionThatOnlyAHeldClosuresSignatureNamesIsReadOnceItsBodyIsBound(string form, string erasure, string records)
    {
        const string Head = "func apply<T, H>(v: T, h: H) -> i32\n    H is Callable<(T) -> i32>\n    return h(v@move)\n" + CallOfVar +
            "    let g = func [] (x: ref/i32 during t) -> i32 => 0\n";
        CompilationTestHelper.AssertRecordsAtLines(form, Head + erasure + "    b = n@ref\n    return 0\n", records);
        CompilationTestHelper.AssertRecordsAtLines(form, Head + erasure + "    b = p\n    return 0\n", string.Empty);
    }

    // SPEC 15.4.3 rule 4, 15.6.5, 7.7.2 (R7-O2 O2-H; the owner's O-443 (a), O-487 (a)): a Closure's header reads an enclosing body's region
    // as its value exactly when the Closure carries it, as its body does. A written list's entries name their regions before any binding
    // of the header (Binding.ClosureHeaderScope): at the commitment (ann1l, lc6v with a later `let`; hx1v through `[r@ref]`), the header
    // probe (h6v) and the call-signature evidence (hxg1v); and while a body is bound a region is carried in turn through the enclosing
    // Closures' own entries, reading no candidate (AdmittedEntry: lc5v, h1v; forwarded by an enclosing omitted list, h5v; one whose body
    // captured r first, hw1v). Each `let` region's value is `static`. Each was rejected with MissingOriginBinding_Kd at the header before
    // (the header bound before the entries recorded their regions); dev accepted them. Their twins that do not carry r:
    // AClosuresHeaderOverARegionItDoesNotCarryIsAFixedOrigin.
    [Theory]
    [InlineData("ann1l", HeaderBox + HeaderLet + "    let c = func [r] " + HeaderOf + "\n    return 0\n")]
    [InlineData("lc6v", HeaderBox + HeaderLet + "    let c = func [r] " + HeaderOf + "\n    let q = 1\n    return q\n")]
    [InlineData("hx1v", HeaderBox + HeaderLet + "    let c = func [r@ref] " + HeaderOf + "\n    return 0\n")]
    [InlineData("h6v", HeaderBox + HeaderLet + "    let c: (Option<ref/i32 during r>) -> Box = func [r] (k) -> Box => $abort(\"no\")\n    return 0\n")]
    [InlineData("hxg1v", HeaderBox + TakeG + HeaderLet + "    return takeG(func [r] " + HeaderOf + ")\n")]
    [InlineData("lc5v", HeaderBox + HeaderLet + "    let c = func [r] () -> i32\n        let d = func [r] " + HeaderOf + "\n        return 1\n    return c()\n")]
    [InlineData("h1v", HeaderBox + HeaderLet + "    let c = func [r] () -> i32\n        let d = func [r] () -> i32\n            let e = func [r] " + HeaderOf + "\n            return 1\n        return d()\n    return c()\n")]
    [InlineData("h5v", HeaderBox + HeaderLet + "    let c = func () -> i32\n        let d = func [r] " + HeaderOf + "\n        return 1\n    return c()\n")]
    [InlineData("hw1v", HeaderBox + HeaderLet + "    let c = func () -> i32\n        let z = r\n        let d = func [r] " + HeaderOf + "\n        return 1\n    return c()\n")]
    public void AClosuresHeaderReadsARegionItCarriesAsItsValue(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);

    // SPEC 15.6.5, 15.3.4 (D-862; R7-O2 O2-H): a region a Closure's header names but the Closure does not carry is a fixed Origin; a `let`
    // region with a candidate is equal to it there (the owner's O-948 (3); PLAN G2514), so the header result's default holds, r's value being
    // `static`, where the entry names another binding (h0n; at a generic argument, hxg1n, whose lone candidate applies, the default judged
    // once f's body is bound: R7-O2 O2-F), across a chain broken by an inner list (h2n) and with an omitted list whose body uses nothing
    // (lc7v). A carried region whose value is a body-local Borrow (h1n) is read as it, which does
    // not outlive `static`. A named function over r is no Closure (SPEC 15.3.4), with the original `y: s/T` beside k (d_dc_named).
    [Theory]
    [InlineData("h0n", HeaderBox + HeaderLet + "    let q: i32 = 1\n    let c = func [q] " + HeaderOf + "\n    return 0\n", "")] // PLAN G2514: V by the owner's O-948 (3)
    [InlineData("hxg1n", HeaderBox + TakeG + HeaderLet + "    let q: i32 = 1\n    return takeG(func [q] " + HeaderOf + ")\n", "")] // PLAN G2514: V by the owner's O-948 (3)
    [InlineData("h2n", HeaderBox + HeaderLet + "    let c = func [r] () -> i32\n        let q: i32 = 1\n        let d = func [q] " + HeaderOf + "\n        return 1\n    return c()\n", "")] // PLAN G2514: V by the owner's O-948 (3)
    [InlineData("lc7v", HeaderBox + HeaderLet + "    let c = func " + HeaderOf + "\n    return 0\n", "")] // PLAN G2514: V by the owner's O-948 (3)
    [InlineData("h1n", HeaderBox + Main + "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    let r = n@ref\n    let c = func [r] () -> i32\n        let d = func [r] () -> i32\n            let e = func [r] " + HeaderOf + "\n            return 1\n        return d()\n    return c()\n", "MissingOriginBinding_Kd: let e = func [r] " + HeaderOf)]
    [InlineData("d_dc_named", HeaderBox + PairG + "    func h(y: s/T, k: Option<ref/i32 during r>) -> Box => $abort(\"no\")\n    r = p\n    let b = h(x@move, .None)\n    return 0\n", "MissingOriginBinding_Kd: func h(y: s/T, k: Option<ref/i32 during r>) -> Box => $abort(\"no\")")]
    public void AClosuresHeaderOverARegionItDoesNotCarryIsAFixedOrigin(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.4.3 rule 4, 15.4.4, 8.3.3 (R7-O2 O2-F): a header result's default needs its inputs provably Owned; where that proof reads
    // a fact complete only once the body is bound, the default is judged under Finality, the slot naming its own atom until then. An
    // omitted list's own capture of r (h3v; with an erasure of c, f6v; over a `var` r, f4v), a `var` r's candidate `static` (ann1v; a body
    // returning r, f2v; forwarded by an enclosing omitted list, h5vv) and a body-local annotation's Function Type over a `var` r (fty1v)
    // are valid; each was rejected with MissingOriginBinding_Kd at the slot before (fty1v also UnresolvedBinding_Kd at the literal). So
    // are the readers of the atom, which take its completion `static`: a call of c (f7v), its result where `T is Owned` is checked
    // (own1v), at a `during static` parameter (take1v), returned (ret1v), held by a `var` (vb1v), in a nested body (nst1v), a call of g
    // (fty3v), an erasure to g whose written result is p's (fsh1v, fsh2v), a body returning a carried value (bod2v), a second default over
    // a value read from c's result (def3v), a condition with take's universal at its shorter end (fda3v) and an annotated original's
    // borrow case, rule 1's operand r (pm3v; `static` at Final). The original `y: s/T` is rule 1's operand o in its borrow cases (SPEC
    // 8.1.1; ZC2-1): a call of c (pm4v), its header alone (t4c) and a named function's own (h) are valid; each was rejected with
    // MissingOriginBinding_Kd at the slot before. Over an application input y (ZC2-1) the slot's provisional Origin is its meet with the
    // pending atom, which a call images operand by operand: a `let`-bound result (u1v; two slots, u1v2) and a returned one imaged to x's
    // `static` (u1s; two slots, u1s2) are valid; u1s and u1s2 threw BU-102's broken contract before (the completion named c's Input atom).
    [Theory]
    [InlineData("h3v", HeaderBox + HeaderLet + "    let c = func " + HeaderInit + "\n    return 0\n")]
    [InlineData("f6v", HeaderBox + HeaderLet + "    let c = func " + HeaderInit + "\n    let g: (Option<ref/i32 during r>) -> Box = c@move\n    return 0\n")]
    [InlineData("f4v", HeaderBox + HeaderVar + "    let c = func " + HeaderInit + "\n    r = p\n    return 0\n")]
    [InlineData("ann1v", HeaderBox + HeaderVar + "    let c = func [r] " + HeaderOf + "\n    r = p\n    return 0\n")]
    [InlineData("f2v", HeaderBox + HeaderVar + "    let c = func [r] " + HeaderInit + "\n    r = p\n    return 0\n")]
    [InlineData("h5vv", HeaderBox + HeaderVar + "    let c = func () -> i32\n        let d = func [r] " + HeaderOf + "\n        return 1\n    return c()\n")]
    [InlineData("fty1v", HeaderBox + HeaderVar + AnnotatedG + "func [r] (k) -> Box => $abort(\"no\")\n    r = p\n    return 0\n")]
    [InlineData("f7v", HeaderBox + HeaderVar + "    let c = func " + HeaderInit + "\n    r = p\n    let b = c(.None)\n    return 0\n")]
    [InlineData("own1v", HeaderBox + "func need<T>(x: T) -> i32\n    T is Owned\n    return 1\n" + HeaderVar + "    let c = func " + HeaderInit + "\n    r = p\n    return need(c(.None))\n")]
    [InlineData("take1v", HeaderBox + "func take(b: Box during static) -> i32 => 0\n" + HeaderVar + "    let c = func " + HeaderInit + "\n    r = p\n    return take(c(.None))\n")]
    [InlineData("ret1v", HeaderBox + Main + "func f(p: ref/i32 during static) -> Box\n    var r = p\n    let c = func " + HeaderInit + "\n    r = p\n    return c(.None)\n")]
    [InlineData("vb1v", HeaderBox + HeaderVar + "    let c = func " + HeaderInit + "\n    r = p\n    var b = c(.None)\n    b = Box.init(p)\n    return 0\n")]
    [InlineData("nst1v", HeaderBox + HeaderVar + "    let c = func [r] () -> i32\n        let d = func " + HeaderInit + "\n        let b = d(.None)\n        return 1\n    r = p\n    return c()\n")]
    [InlineData("fty3v", HeaderBox + HeaderVar + AnnotatedG + "func [r] (k) -> Box => $abort(\"no\")\n    r = p\n    let b = g(.None)\n    return 0\n")]
    [InlineData("fsh1v", HeaderBox + HeaderS + "    var r = p\n" + AnnotatedG + "func [p] (k) -> Box during p => Box.init(p)\n    r = p\n    return 0\n")]
    [InlineData("fsh2v", HeaderBox + HeaderS + "    var r = p\n" + AnnotatedG + "func (k) -> Box during p => $abort(\"no\")\n    r = p\n    return 0\n")]
    [InlineData("bod2v", HeaderBox + HeaderS + "    var r = p\n    let c = func [r, p] (k: Option<ref/i32 during r>) -> Box => Box.init(p)\n    r = p\n    return 0\n")]
    [InlineData("def3v", HeaderBox + HeaderVar + "    let c = func " + HeaderInit + "\n    r = p\n    let v = c(.None).v\n    let e = func [v] (q: Option<ref/i32 during v>) -> Box => Box.init(v)\n    return 0\n")]
    [InlineData("fda3v", HeaderBox + TakeO + HeaderVar + "    let t = take(func [r] " + HeaderOf + ", p)\n    r = p\n    return t\n")]
    [InlineData("pm3v", HeaderBox + PairG + "    let c = func [r] " + PairOf + "\n    r = p\n    return 0\n")]
    [InlineData("u1v", HeaderBox + AppG + ") -> i32" + GBody + "    let c = func [r] " + AppOf + "\n    r = p\n    let b = c(x, .None)\n    return 0\n")]
    [InlineData("u1v2", HeaderBox + AppG + ") -> i32" + GBody + "    let c = func [r] " + AppPairOf + "\n    r = p\n    let b = c(x, .None)\n    return 0\n")]
    [InlineData("u1s", HeaderBox + AppG + " during static) -> Box during static" + GBody + "    let c = func [r] " + AppOf + "\n    r = p\n    return c(x, .None)\n")]
    [InlineData("u1s2", HeaderBox + AppG + " during static) -> (Box during static, Box during static)" + GBody + "    let c = func [r] " + AppPairOf + "\n    r = p\n    return c(x, .None)\n")]
    [InlineData("pm4v", HeaderBox + PairG + "    let c = func [r] " + OriginalOf + "\n    r = p\n    let b = c(x@move, .None)\n    return 0\n")]
    [InlineData("t4c", HeaderBox + PairG + "    let c = func [r] " + OriginalOf + "\n    r = p\n    return 0\n")]
    [InlineData("h", HeaderBox + NamedH + "    T is Owned\n    return $abort(\"no\")\n")]
    public void AClosuresHeaderDefaultIsJudgedOnceItsBodyIsBound(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);

    // SPEC 15.4.4, 23.1.2 (R7-O2 O2-F): a deferred default refuted at Final is the slot's MissingOriginBinding_Kd; its atom stays Unbound
    // resting on the failed slot, so the records naming it (the body's `Box.init(r)`, a call of c) rest on it: ann1n, f1n, f3n, f5n, f7n,
    // f8n. A literal a candidate trial reads and nothing commits keeps that trial's default, judged at Final beside the call's record
    // (hxg3n; hxg2n, over a `let` region it does not carry, keeps the call's record alone: PLAN G2514). An annotation's slot and the literal's own slot fail apart, and the erasure to the
    // annotated Type naming the failed atom rests, as does a call of g (fty1n, fty3n: two records on one line). The slot's owner is its
    // declaration, never an enclosing Closure: c's use keeps its record (fty2n). A body's record independent of the slot stays (fz1n),
    // and a deferred slot proven at Final records nothing (fz3n; MissingOriginBinding_Kd before). A literal whose omitted list carries no
    // region keeps a `var` r a fixed Origin (lc7v's class), at a call argument whose result condition then rests (fda2n, fda2v: the call's
    // NoApplicableOverload_Kd beside it before) and with a conditional direct-borrow input (pm2n, pm2v). Over an application input y
    // (ZC2-1) the refuted atom rests while its meet's other operand is judged in its own case (SPEC 8.15.2, 23.1.2): x's `static` image
    // adds nothing (sj2; an omitted list, sj3), and x's own per-call slot gives the return's record beside the slot's (u1nr). So does
    // the original `y: s/T`'s o, rule 1's operand in the borrow case, at g's `static` result (j2; an omitted list, j3), and without a
    // reader of o only the slot records: a body-local r (i1; with a call, i1b), an omitted list (i2, i2b) and a named function's T
    // not provably Owned (h_n, at the header).
    [Theory]
    [InlineData("ann1n", HeaderBox + HeaderVar + "    let c = func [r] " + HeaderOf + "\n    r = n@ref\n    return 0\n", "MissingOriginBinding_Kd: let c = func [r] " + HeaderOf)]
    [InlineData("f1n", HeaderBox + HeaderBorrow + "    let c = func " + HeaderInit + "\n    return 0\n", "MissingOriginBinding_Kd: let c = func " + HeaderInit)]
    [InlineData("f3n", HeaderBox + HeaderVar + "    let c = func [r] " + HeaderInit + "\n    r = n@ref\n    return 0\n", "MissingOriginBinding_Kd: let c = func [r] " + HeaderInit)]
    [InlineData("f5n", HeaderBox + HeaderVar + "    let c = func " + HeaderInit + "\n    r = n@ref\n    return 0\n", "MissingOriginBinding_Kd: let c = func " + HeaderInit)]
    [InlineData("f7n", HeaderBox + HeaderBorrow + "    let c = func " + HeaderInit + "\n    let b = c(.None)\n    return 0\n", "MissingOriginBinding_Kd: let c = func " + HeaderInit)]
    [InlineData("f8n", HeaderBox + HeaderVar + "    let c = func " + HeaderInit + "\n    r = n@ref\n    let b = c(.None)\n    return 0\n", "MissingOriginBinding_Kd: let c = func " + HeaderInit)]
    [InlineData("hxg3n", HeaderBox + TakeG2 + HeaderBorrow + "    return takeG2(func " + HeaderInit + ", true)\n", "NoApplicableOverload_Kd: return takeG2(func " + HeaderInit + ", true) | MissingOriginBinding_Kd: return takeG2(func " + HeaderInit + ", true)")]
    [InlineData("hxg2n", HeaderBox + TakeG2 + HeaderLet + "    let q: i32 = 1\n    return takeG2(func [q] " + HeaderOf + ", true)\n", "NoApplicableOverload_Kd: return takeG2(func [q] " + HeaderOf + ", true)")] // PLAN G2514: I by the owner's O-948 (3) (the record at its owed place): the header holds, as h0n's
    [InlineData("fty1n", HeaderBox + HeaderVar + AnnotatedG + "func [r] (k) -> Box => $abort(\"no\")\n    r = n@ref\n    return 0\n", "MissingOriginBinding_Kd: let g: (Option<ref/i32 during r>) -> Box = func [r] (k) -> Box => $abort(\"no\")")]
    [InlineData("fty3n", HeaderBox + HeaderVar + AnnotatedG + "func [r] (k) -> Box => $abort(\"no\")\n    r = n@ref\n    let b = g(.None)\n    return 0\n", "MissingOriginBinding_Kd: let g: (Option<ref/i32 during r>) -> Box = func [r] (k) -> Box => $abort(\"no\")")]
    [InlineData("fty2n", HeaderBox + HeaderVar + "    let c = func [r] () -> i32\n        let g: (Option<ref/i32 during r>) -> Box = $abort(\"no\")\n        return 1\n    let x: bool = c()\n    r = n@ref\n    return 0\n", "MissingOriginBinding_Kd: let g: (Option<ref/i32 during r>) -> Box = $abort(\"no\") | TypeMismatch_Kd: let x: bool = c()")]
    [InlineData("fz1n", HeaderBox + HeaderBorrow + "    let c = func (k: Option<ref/i32 during r>) -> Box\n        let z: bool = 1\n        return Box.init(r)\n    return 0\n", "MissingOriginBinding_Kd: let c = func (k: Option<ref/i32 during r>) -> Box | TypeMismatch_Kd: let z: bool = 1")]
    [InlineData("fz3n", HeaderBox + HeaderVar + "    let c = func (k: Option<ref/i32 during r>) -> Box\n        let z: bool = 1\n        return Box.init(r)\n    r = p\n    return 0\n", "TypeMismatch_Kd: let z: bool = 1")]
    [InlineData("fda2n", HeaderBox + TakeO + HeaderVar + "    let t = take(func " + HeaderOf + ", p)\n    r = n@ref\n    return t\n", "MissingOriginBinding_Kd: let t = take(func " + HeaderOf + ", p)")]
    [InlineData("fda2v", HeaderBox + TakeO + HeaderVar + "    let t = take(func " + HeaderOf + ", p)\n    r = p\n    return t\n", "MissingOriginBinding_Kd: let t = take(func " + HeaderOf + ", p)")]
    [InlineData("pm2n", HeaderBox + PairG + "    let c = func " + PairOf + "\n    r = n@ref\n    return 0\n", "MissingOriginBinding_Kd: let c = func " + PairOf)]
    [InlineData("pm2v", HeaderBox + PairG + "    let c = func " + PairOf + "\n    r = p\n    return 0\n", "MissingOriginBinding_Kd: let c = func " + PairOf)]
    [InlineData("sj2", HeaderBox + AppG + " during static) -> Box during static" + GBody + "    let c = func [r] " + AppOf + "\n    r = n@ref\n    return c(x, .None)\n", "MissingOriginBinding_Kd: let c = func [r] " + AppOf)]
    [InlineData("sj3", HeaderBox + AppG + " during static) -> Box during static" + GBody + "    let c = func " + AppOf + "\n    r = p\n    return c(x, .None)\n", "MissingOriginBinding_Kd: let c = func " + AppOf)]
    [InlineData("u1nr", HeaderBox + AppG + ") -> Box during static" + GBody + "    let c = func [r] " + AppOf + "\n    r = n@ref\n    return c(x, .None)\n", "MissingOriginBinding_Kd: let c = func [r] " + AppOf + " | UnprovenOriginRelation_Kd: return c(x, .None)")]
    [InlineData("j2", HeaderBox + OriginalG + ") -> Box during static" + GBody + "    let c = func [r] " + OriginalOf + "\n    r = n@ref\n    return c(x@move, .None)\n", "MissingOriginBinding_Kd: let c = func [r] " + OriginalOf + " | UnprovenOriginRelation_Kd: return c(x@move, .None)")]
    [InlineData("j3", HeaderBox + OriginalG + ") -> Box during static" + GBody + "    let c = func " + OriginalOf + "\n    r = p\n    return c(x@move, .None)\n", "MissingOriginBinding_Kd: let c = func " + OriginalOf + " | UnprovenOriginRelation_Kd: return c(x@move, .None)")]
    [InlineData("i1", HeaderBox + PairG + "    let c = func [r] " + OriginalOf + "\n    r = n@ref\n    return 0\n", "MissingOriginBinding_Kd: let c = func [r] " + OriginalOf)]
    [InlineData("i1b", HeaderBox + PairG + "    let c = func [r] " + OriginalOf + "\n    r = n@ref\n    let b = c(x@move, .None)\n    return 0\n", "MissingOriginBinding_Kd: let c = func [r] " + OriginalOf)]
    [InlineData("i2", HeaderBox + PairG + "    let c = func " + OriginalOf + "\n    r = p\n    return 0\n", "MissingOriginBinding_Kd: let c = func " + OriginalOf)]
    [InlineData("i2b", HeaderBox + PairG + "    let c = func " + OriginalOf + "\n    r = p\n    let b = c(x@move, .None)\n    return 0\n", "MissingOriginBinding_Kd: let c = func " + OriginalOf)]
    [InlineData("h_n", HeaderBox + NamedH + "    return $abort(\"no\")\n", "MissingOriginBinding_Kd: func h<s/T>(x: s/T) -> Box")]
    public void AClosuresDeferredHeaderDefaultRefutedAtFinalIsTheSlotsRecord(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.4.4, 15.3.7, 7.7.4 (R7-O2 O2-F): a deferred default proven at Final is `static`, and the conditions that named its atom are
    // judged against it then: an erasure of a literal whose written result is a caller's borrow s to g's annotated Type over the `var` r
    // needs `s outlives static`, beside the environment's Owned where the literal captures s (fsh1n) and alone where it captures nothing
    // (fsh2n; A5's row, where an undeferred target gives the comparison's UnprovenOriginContract_Kd: PLAN's open issue on one condition's
    // two kinds); and a literal whose slot is proven `static` cannot return s (bod2n). A call's result over an application input y,
    // imaged to x's own per-call slot, cannot be g's `static` result (u1n, ZC2-1; a throw of BU-102's broken contract before), nor one
    // over the original `y: s/T`, whose borrow case is g's o (j1; x annotated, v2; no k, v2nk; MissingOriginBinding_Kd at the slot
    // before); a bare Place of the non-Copy x is not moved (T4: TransferRequired_Kd alone, the slot's record beside it before).
    [Theory]
    [InlineData("fsh1n", HeaderBox + HeaderS + "    let n: i32 = 1\n    var r = p\n" + AnnotatedG + "func [s] (k) -> Box during s => Box.init(s)\n    r = p\n    return 0\n", "UnprovenConstraint_Kd: let g: (Option<ref/i32 during r>) -> Box = func [s] (k) -> Box during s => Box.init(s) | UnprovenOriginRelation_Kd: let g: (Option<ref/i32 during r>) -> Box = func [s] (k) -> Box during s => Box.init(s)")]
    [InlineData("fsh2n", HeaderBox + HeaderS + "    let n: i32 = 1\n    var r = p\n" + AnnotatedG + "func (k) -> Box during s => $abort(\"no\")\n    r = p\n    return 0\n", "UnprovenOriginRelation_Kd: let g: (Option<ref/i32 during r>) -> Box = func (k) -> Box during s => $abort(\"no\")")]
    [InlineData("bod2n", HeaderBox + HeaderS + "    var r = p\n    let c = func [r, s] (k: Option<ref/i32 during r>) -> Box => Box.init(s)\n    r = p\n    return 0\n", "UnprovenOriginRelation_Kd: let c = func [r, s] (k: Option<ref/i32 during r>) -> Box => Box.init(s)")]
    [InlineData("u1n", HeaderBox + AppG + ") -> Box during static" + GBody + "    let c = func [r] " + AppOf + "\n    r = p\n    return c(x, .None)\n", "UnprovenOriginRelation_Kd: return c(x, .None)")]
    [InlineData("j1", HeaderBox + OriginalG + ") -> Box during static" + GBody + "    let c = func [r] " + OriginalOf + "\n    r = p\n    return c(x@move, .None)\n", "UnprovenOriginRelation_Kd: return c(x@move, .None)")]
    [InlineData("v2", HeaderBox + OriginalG + " during static) -> Box during static" + GBody + "    let c = func [r] " + OriginalOf + "\n    r = p\n    return c(x@move, .None)\n", "UnprovenOriginRelation_Kd: return c(x@move, .None)")]
    [InlineData("v2nk", HeaderBox + OriginalG + " during static) -> Box during static\n    s is owner or ref\n    T is Owned\n    let c = func (y: s/T) -> Box => $abort(\"no\")\n    return c(x@move)\n", "UnprovenOriginRelation_Kd: return c(x@move)")]
    [InlineData("T4", HeaderBox + PairG + "    let c = func [r] " + OriginalOf + "\n    r = p\n    let b = c(x, .None)\n    return 0\n", "TransferRequired_Kd: let b = c(x, .None)")]
    public void AClosuresDeferredHeaderDefaultProvenAtFinalJudgesItsReaders(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 8.15.2, 8.1.2, 15.3.6, 15.6.5, 23.1.2 (DECISIONS R7-M185 R2, R5): a bound of a `var` region present only in a pair
    // binder's borrow case is read in that case alone, by A5's oracle under the class's borrows. t4d_w (I): where s is owner the fit of
    // `x@move` gives r no bound (q's slot exists only when s is ref), so r = `static` and c's body returning q needs `q outlives static`,
    // Unknown; accepted before (the oracle read `RegionValue(r)`, the meet of every case's bounds, as r's value in the owner case). Its V
    // twins: c returning the captured r into `during q` (t4d_wr: r is `static` or q) and r bounded by q in every case (t4d_wv: R1's merge
    // keeps q's Condition-0 entry). Guards, rule 4 of c's header (15.4.3) unchanged here: t4d (V) and t4d_b (V, the fit's `b outlives r`
    // in the ref case alone) keep MissingOriginBinding_Kd at c's `Box` until R3, and t4d_i (I: r = n's Loan in the owner case) keeps it.
    // s2_na_i (V; (s2) m-ruling item 44 (a)): P's `{r}` is a declared Origin slot in every case (15.3.2); in the owner case it is
    // Phantom, which keeps its dependency (8.1.2, 15.3.5), so h's declaration fit gives `h1.r outlives x.r` in every case (15.6.1): x.r's
    // candidate is h1.r (15.3.6), d reads x.r as h1.r (15.6.5) and `origin h1.r outlives t` proves d's requirement. Its I twin na-noprem,
    // without that premise, is Unknown at d. The pair pins the declaration fit's Condition 0.
    [Theory]
    [InlineData("t4d_w", Main + "func g<s/T>(p: ref/i32 during static, q: ref/i32, x: s/T during q) -> i32\n    s is owner or ref\n    T is Owned\n    var r = p\n    let c = func [r, q] (y: s/T during r) -> ref/i32 during r => q\n    r = p\n    let b = c(x@move)\n    return 0\n", "UnprovenOriginRelation_Kd: let c = func [r, q] (y: s/T during r) -> ref/i32 during r => q")]
    [InlineData("t4d_wr", Main + "func g<s/T>(p: ref/i32 during static, q: ref/i32, x: s/T during q) -> i32\n    s is owner or ref\n    T is Owned\n    var r = p\n    let c = func [r, q] (y: s/T during r) -> ref/i32 during q => r\n    r = p\n    let b = c(x@move)\n    return 0\n", "")]
    [InlineData("t4d_wv", Main + "func g<s/T>(p: ref/i32 during static, q: ref/i32, x: s/T during q) -> i32\n    s is owner or ref\n    T is Owned\n    var r = p\n    let c = func [r, q] (y: s/T during r) -> ref/i32 during r => q\n    r = q\n    let b = c(x@move)\n    return 0\n", "")]
    [InlineData("t4d", HeaderBox + PairG + "    let c = func [r] " + PairOf + "\n    r = p\n    let b = c(x@move, .None)\n    return 0\n", "MissingOriginBinding_Kd: let c = func [r] " + PairOf)]
    [InlineData("t4d_b", HeaderBox + Main + "func g<s/T>(p: ref/i32 during static, x: s/T during b) -> i32\n    s is owner or ref\n    T is Owned\n    let n: i32 = 1\n    var r = p\n    let c = func [r] " + PairOf + "\n    r = p\n    let e = c(x@move, .None)\n    return 0\n", "MissingOriginBinding_Kd: let c = func [r] " + PairOf)]
    [InlineData("t4d_i", HeaderBox + PairG + "    let c = func [r] " + PairOf + "\n    r = n@ref\n    let b = c(x@move, .None)\n    return 0\n", "MissingOriginBinding_Kd: let c = func [r] " + PairOf)]
    [InlineData("s2_na_i", Main + "struct P<s2/U> {r}\n    s2 is owner or ref\n    public let v: s2/U during r\n    public init(v: s2/U during r) => self.v = v@move\nfunc f<s/T>(t: ref/i32, h1: P<s/T>) -> i32\n    s is owner or ref\n    origin h1.r outlives t\n    var h: P<s/T>{x} = h1@move\n    let d = func [h@move] (y: ref/i32 during x.r) -> ref/i32 during t => y\n    return 0\n", "")]
    [InlineData("na-noprem", Main + "struct P<s2/U> {r}\n    s2 is owner or ref\n    public let v: s2/U during r\n    public init(v: s2/U during r) => self.v = v@move\nfunc f<s/T>(t: ref/i32, h1: P<s/T>) -> i32\n    s is owner or ref\n    var h: P<s/T>{x} = h1@move\n    let d = func [h@move] (y: ref/i32 during x.r) -> ref/i32 during t => y\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [h@move] (y: ref/i32 during x.r) -> ref/i32 during t => y")]
    public void ARegionsConditionalBoundIsReadInItsCase(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // R7-O2 O2-F (design §10.6): the result default reads the slot's row once per resolution and writes it only where a proof defers, so
    // a warm rebind of a header proven at its resolution (ann1l) allocates nothing.
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void AWarmRebindOfAProvenHeaderDefaultAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(HeaderBox + HeaderLet + "    let c = func [r] " + HeaderOf + "\n    return 0\n");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.6, 15.6.5, 15.8.2 (DECISIONS: G570): an inferred result names an enclosing region itself, as an annotated one does, so what
    // the region takes after the literal stays in it. A later call's argument to a `during r` parameter, captured or not: the Loan (u1, u1a)
    // and the chain (u2, u2c). A store in a `[var r]` binding (u3). A source below a literal in a loop (z50) or a `defer` (z65). The same
    // chain with the literal before the loop (u16i), since relations are judged with neither flow nor liveness (the Front's C-108).
    [Theory]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    var b: i32 = 2\n    var r = a@ref\n    let c = func (p: ref/i32 during r) => p\n    let v = c(b@ref)\n    b = 3\n    see(v)\n" + Main, DiagnosticCode.ComparisonLoanConflict_Kd, "b = 3", null)]
    [InlineData(See + "func t()\n    var a: Array<i32> = [1]\n    var b: Array<i32> = [2]\n    var r = a[0]@ref\n    let c = func (p: ref/i32 during r) => p\n    let v = c(b[0]@ref)\n    b = [3]\n    see(v)\n" + Main, DiagnosticCode.ComparisonLoanConflict_Kd, "b = [3]", null)]
    [InlineData("func f(p: ref/i32 during x, q: ref/i32 during y) -> ref/i32 during x\n    var r = p\n    let c = func (a: ref/i32 during r) => a\n    return c(q)\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "return c(q)", "c(q)")]
    [InlineData("func f(p: ref/i32 during x, q: ref/i32 during y) -> ref/i32 during x\n    var r = p\n    let c = func [r] (a: ref/i32 during r) => a\n    return c(q)\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "return c(q)", "c(q)")]
    [InlineData("func f(p: ref/i32 during x, q: ref/i32 during y) -> ref/i32 during x\n    var r = p\n    var c = func [var r] (a: ref/i32 during r)\n        let out = r\n        r = a\n        return out\n    _ = c(q)\n    return c(q)\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "return c(q)", "c(q)")]
    [InlineData("func f(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    var r = p\n    var out = p\n    var i: i32 = 0\n    while i < 2\n        let c = func [r] () => r\n        out = c()\n        r = q\n        i += 1\n    return out\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "return out", "out")]
    [InlineData("func f(p: ref/i32, q: ref/i32, o: uniq/(ref/i32 during p))\n    var r = p\n    defer\n        let c = func [r] () => r\n        o@follow = c()\n    r = q\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "o@follow = c()", "c()")]
    [InlineData(See + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    var r = p\n    var out = p\n    let c = func [r] () => r\n    var i: i32 = 0\n    while i < 2\n        out = c()\n        r = q\n        i += 1\n    see(r)\n    return out\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "return out", "out")]
    public void ALaterBoundOfAnEnclosingRegionReachesTheResult(string source, DiagnosticCode code, string context, string? subject)
        => MirTargetSide.Check(source, (code, MirTargetSide.At(context, subject)));

    // SPEC 15.8.2, R4-M159 (DECISIONS: G570): a region of a maker's body leaves it through the Closure Type's Origin arguments, inferred or
    // stated, so a caller reads the Origins its call bound.
    [Theory]
    [InlineData("func f(p: ref/i32 during x) -> ref/i32 during x\n    let make = func (a: ref/i32)\n        var r = a\n        return func [r] () => r\n    let g = make(p)\n    return g()\n" + Main)]
    [InlineData("func f(p: ref/i32 during x) -> ref/i32 during x\n    let make = func (a: ref/i32)\n        var r = a\n        return func [r] () -> ref/i32 during r => r\n    let g = make(p)\n    return g()\n" + Main)]
    [InlineData("func f(p: ref/i32 during x) -> ref/i32 during x\n    let outer = func (a: ref/i32)\n        let make = func (b: ref/i32)\n            var r = b\n            return func [r] () => r\n        return make(a)\n    let g = outer(p)\n    return g()\n" + Main)]
    public void AMakersRegionReachesItsCallerAsItsSources(string source) => MirTargetSide.Check(source);

    // The invalid counterparts: the caller's write under the result (m3) and a chain between two parameters of the maker's call (m14, at
    // the returned value: R7-O1 H, A5's record at the value).
    [Theory]
    [InlineData(See + "func t()\n    var a: i32 = 1\n    let make = func (p: ref/i32)\n        var r = p\n        return func [r] () => r\n    let g = make(a@ref)\n    let v = g()\n    a = 2\n    see(v)\n" + Main, DiagnosticCode.ComparisonLoanConflict_Kd, "a = 2", null)]
    [InlineData("func f(p: ref/i32 during x, q: ref/i32 during y, k: bool) -> ref/i32 during x\n    let make = func (a: ref/i32, b: ref/i32)\n        var r = a\n        if k => r = b\n        return func [r] () -> ref/i32 during r => r\n    let g = make(p, q)\n    return g()\n" + Main, DiagnosticCode.UnprovenOriginRelation_Kd, "return g()", "g()")]
    public void AMakersRegionKeepsItsSourcesAtTheCaller(string source, DiagnosticCode code, string context, string? subject)
        => MirTargetSide.Check(source, (code, MirTargetSide.At(context, subject)));

    // SPEC 15.8.2, 15.6.4, 15.6.5, 15.3.6 (DECISIONS R7-M444; PLAN G2538): a `let` region of the maker's body with no candidate (y.s) is an
    // inner node of that body's chains, outlived by each of its sources (x), and the call `mk()` runs that body, so the returned Closure
    // keeps its capture's Loans: `n = ` while g is used later is a Loan conflict (-i), none where g is used first (-v). The result read
    // directly (env) and through a generic `run` (b-run); the maker through two generic forwarders (fwd2) and held in a generic struct's
    // Field (hold); the Closure stored and moved before its return (sto); a Closure returning one with its own such region (n3b); the
    // maker's maker (mm); a result `during y.s` (rr); a parameter's referent as the source, alone (ut) or second (twp). Each -i was accepted
    // on dev 1e155f64c.
    [Theory]
    [InlineData("env-i", OneView + UseLocal + MakerOfK + "    let g = mk()\n" + ReadLate, WriteN)]
    [InlineData("env-v", OneView + UseLocal + MakerOfK + "    let g = mk()\n" + ReadFirst, "")]
    [InlineData("b-run-i", OneView + "func run<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n    return f()\n" + UseLocal + MakerOfK + "    let g = mk()\n    n = [1, 2, 3, 4]\n    let r1 = run(g@ref)\n    return r1\n", WriteN)]
    [InlineData("b-run-v", OneView + "func run<F>(f: ref/F) -> i32\n    F is Callable<() -> i32>\n    return f()\n" + UseLocal + MakerOfK + "    let g = mk()\n    let r1 = run(g@ref)\n    n = [1, 2, 3, 4]\n    return r1\n", "")]
    [InlineData("fwd2-i", OneView + "func call0<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return f()\nfunc call1<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return call0(f)\n" + UseLocal + MakerOfK + "    let g = call1(mk@ref)\n" + ReadLate, WriteN)]
    [InlineData("fwd2-v", OneView + "func call0<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return f()\nfunc call1<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return call0(f)\n" + UseLocal + MakerOfK + "    let g = call1(mk@ref)\n" + ReadFirst, "")]
    [InlineData("hold-i", OneView + "struct H<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n" + UseLocal + MakerOfK + "    let h = H.init(mk@move)\n    let g = (h.f)()\n" + ReadLate, WriteN)]
    [InlineData("hold-v", OneView + "struct H<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n" + UseLocal + MakerOfK + "    let h = H.init(mk@move)\n    let g = (h.f)()\n" + ReadFirst, "")]
    [InlineData("sto-i", OneView + UseLocal + "    let mk = func [x] ()\n" + NoCandidate + "        let c = func [k] () -> i32 => k@follow\n        let t = c@move\n        return t@move\n    let g = mk()\n" + ReadLate, WriteN)]
    [InlineData("sto-v", OneView + UseLocal + "    let mk = func [x] ()\n" + NoCandidate + "        let c = func [k] () -> i32 => k@follow\n        let t = c@move\n        return t@move\n    let g = mk()\n" + ReadFirst, "")]
    [InlineData("n3b-i", OneView + UseLocal + "    let mk = func [x] ()\n" + NoCandidate + "        return func [k] ()\n            let c: Option<D{w}> = .None\n            let j: ref/i32 during w.s = k\n            return func [j] () -> i32 => j@follow\n    let g = mk()\n    let h = g()\n    n = [1, 2, 3, 4]\n    let r1 = h()\n    return r1\n", WriteN)]
    [InlineData("n3b-v", OneView + UseLocal + "    let mk = func [x] ()\n" + NoCandidate + "        return func [k] ()\n            let c: Option<D{w}> = .None\n            let j: ref/i32 during w.s = k\n            return func [j] () -> i32 => j@follow\n    let g = mk()\n    let h = g()\n    let r1 = h()\n    n = [1, 2, 3, 4]\n    return r1\n", "")]
    [InlineData("mm-i", OneView + UseLocal + "    let mm = func [x] ()\n        return func [x] ()\n            let b: Option<D{y}> = .None\n            let k: ref/i32 during y.s = x\n            return func [k] () -> i32 => k@follow\n    let mk = mm()\n    let g = mk()\n" + ReadLate, WriteN)]
    [InlineData("mm-v", OneView + UseLocal + "    let mm = func [x] ()\n        return func [x] ()\n            let b: Option<D{y}> = .None\n            let k: ref/i32 during y.s = x\n            return func [k] () -> i32 => k@follow\n    let mk = mm()\n    let g = mk()\n" + ReadFirst, "")]
    [InlineData("rr-i", OneView + UseLocal + "    let mk = func [x] ()\n" + NoCandidate + "        return func [k] () -> ref/i32 during y.s => k\n    let g = mk()\n    let r = g()\n    n = [1, 2, 3, 4]\n    let r1 = r@follow\n    return r1\n", WriteN)]
    [InlineData("rr-v", OneView + UseLocal + "    let mk = func [x] ()\n" + NoCandidate + "        return func [k] () -> ref/i32 during y.s => k\n    let g = mk()\n    let r = g()\n    let r1 = r@follow\n    n = [1, 2, 3, 4]\n    return r1\n", "")]
    [InlineData("ut-i", OneView + "func use(p: uniq/i32) -> i32\n    let x = p@follow@ref\n" + MakerOfK + "    let g = mk()\n    p@follow = 5\n    return g()\n", WriteP)]
    [InlineData("ut-v", OneView + "func use(p: uniq/i32) -> i32\n    let x = p@follow@ref\n" + MakerOfK + "    let g = mk()\n    let r = g()\n    p@follow = 5\n    return r\n", "")]
    [InlineData("twp-i", OneView + "func use(p: uniq/i32) -> i32\n    var n: Array<i32> = [7, 8, 9]\n    let x = n[0]@ref\n    let q = p@follow@ref\n    let mk = func [x, q] ()\n" + NoCandidate + "        let k2: ref/i32 during y.s = q\n        return func [k2] () -> i32 => k2@follow\n    let g = mk()\n    p@follow = 5\n    let r1 = g()\n    return r1\n", WriteP)]
    [InlineData("twp-v", OneView + "func use(p: uniq/i32) -> i32\n    var n: Array<i32> = [7, 8, 9]\n    let x = n[0]@ref\n    let q = p@follow@ref\n    let mk = func [x, q] ()\n" + NoCandidate + "        let k2: ref/i32 during y.s = q\n        return func [k2] () -> i32 => k2@follow\n    let g = mk()\n    let r1 = g()\n    p@follow = 5\n    return r1\n", "")]
    public void AReturnedClosureKeepsTheSourcesOfItsMakersValuelessRegion(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.8.2, 15.3.6 (PLAN G2664): what a returned Closure keeps in a captured binding, it gives back at a later call with the Loans it had:
    // a Borrow that its maker put there (made), and one that a call through a `let` local's exclusive borrow of it wrote (written).
    [Theory]
    [InlineData("made-i", KeptArray + MakerOfKept + WriteA + ReadKept, "ComparisonLoanConflict_Kd: a = [1, 2, 3, 4]")]
    [InlineData("made-v", KeptArray + MakerOfKept + ReadKept, "")]
    [InlineData("written-i", HeldC + KeptArray + MakerOfWritten + WriteA + ReadKept, "ComparisonLoanConflict_Kd: a = [1, 2, 3, 4]")]
    [InlineData("written-v", HeldC + KeptArray + MakerOfWritten + ReadKept, "")]
    public void AReturnedClosureGivesBackWhatItKeepsWithItsLoans(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.6 ("Each variable's other bounds are then checked against its candidate"), 15.6.5 (PLAN G1961, G1962): z.s reads its lower
    // bound hz.s, and a bound outside that comparison (on a reading cycle, through another variable, a call's region or a meet) requires it
    // to outlive t too. A Closure that carries z.s reads `x outlives z.s` only by an Origin that outlives both: without the second premise
    // (-i) `d` would return `x` as a reference that lives for t, so its body's relation is unproven; with it (-v) each program is valid.
    // optret, optmeet, init: the path passes an Origin that a local's annotation or initializer omits (FollowedIn), in init at the longer
    // end of the relation that needs t. Through an exclusive raw Borrow's Origin (PLAN G1997) no premise helps: it is an end that nothing orders with t (the owner's O-1010 (A); MirOriginsTest, rawVar-i). reach: t itself outlives hz.s, so the end is t. rc-mem: the end is the one of hz.s and hm.s that outlives the other. case: the bound
    // exists only where s is ref. contra2, viaw: the end lies behind another lower reader. lower: z.s read at its longer end alone needs no
    // upper one. outer-end, outer-value: an end, or z.s's own candidate, that is an enclosing body's region.
    [Theory]
    [InlineData("varq", "(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    return q\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("hop", "(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    var r = q\n    return r\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("meet", "(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    return both(d(x), t)\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("same", "(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    return one(d(x), t)\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("optret", "(x: ref/i32, hz: C, t: ref/i32) -> Option<ref/i32 during t>\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    let o: Option<ref/i32> = .Some(q)\n    return o\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("optmeet", "(x: ref/i32, hz: C, t: ref/i32) -> Option<ref/i32 during t>\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    let o: Option<ref/i32> = .Some(both(d(x), t))\n    return o\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("init", "(x: ref/i32, hz: C, t: ref/i32) -> i32\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    let g = func [] (v: Option<ref/i32 during t>) -> i32 => 0\n    let o = g(Option<ref/i32>.Some(q))\n    return o\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("contra2", "(x: ref/i32, hz: C, hw: C, hn: D, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n    origin hw.s outlives t\n", "    origin hz.s outlives hw.s\n", "    var zk: C{z} = hz@move\n    var wk: C{w} = hw@move\n    var nk: D{n} = hn@move\n    let e1: Option<ref/(ref/i32 during z.s) during n.s> = .None\n    let e2: Option<ref/(ref/i32 during w.s) during n.s> = .None\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    let g = func [wk@move] (y: ref/i32 during w.s) -> ref/i32 during t => y\n    return g(d(x))\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("viaw", "(x: ref/i32, hw: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hw.s\n", "    origin hw.s outlives t\n", "    var wk: C{w} = hw@move\n    var zk: Option<C{z}> = .None\n    let e1: Option<ref/(ref/i32 during z.s) during w.s> = .None\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    return q\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("inv", "(x: ref/i32, l: ref/i32, t: ref/i32) -> ref/i32 during t\n    origin x outlives l\n", "    origin l outlives t\n", "    var ik: Option<I{i}> = .None\n    let e0: Option<ref/(ref/i32 during i.s) during l> = .None\n    let d = func [ik@move] (y: ref/i32 during x) -> ref/i32 during i.s => y\n    var q = d(x)\n    return q\n", "UnprovenOriginRelation_Kd: let d = func [ik@move] (y: ref/i32 during x) -> ref/i32 during i.s => y")]
    [InlineData("input", "(x: ref/i32, p: ref/i32, r: ref/i32, t: ref/i32) -> ref/i32 during t\n    origin r outlives t\n    origin x outlives p\n", "    origin p outlives t\n", "    var a: ref/i32 = r\n    var g: (Option<ref/i32>) -> i32 = func [] (o: Option<ref/i32 during a>) -> i32 => 0\n    g = func [] (o: Option<ref/i32 during p>) -> i32 => 0\n    let d = func [g@move] (y: ref/i32 during x) -> i32 => g(.Some(y))\n    return a\n", "UnprovenOriginRelation_Kd: let d = func [g@move] (y: ref/i32 during x) -> i32 => g(.Some(y))")]
    [InlineData("cov", "(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    var n: ref/i32 = t\n    let e1: Option<ref/(ref/i32 during z.s) during n> = .None\n    let e2: Option<ref/(ref/i32 during n) during t> = .None\n    let d = func [zk@move, n] (y: ref/i32 during x) -> ref/i32 during n => y\n    return d(x)\n", "UnprovenOriginRelation_Kd: let d = func [zk@move, n] (y: ref/i32 during x) -> ref/i32 during n => y")]
    [InlineData("case", "<s/T>(x: ref/i32, hz: C, t: ref/i32, w0: s/i32 during static) -> i32\n    s is owner or ref\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    let e: Option<s/(ref/i32 during q) during t> = .None\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("cell", "(x: ref/i32, hz: C, u: ref/i32, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n    origin u outlives t\n", "    origin hz.s outlives u\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    var h = Cell.init(v: u)\n    h.set(q)\n    return h.v\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("bor", "(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var zk: C{z} = hz@move\n    let b0 = zk@ref\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    let b = q@ref\n    return b@follow\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("reach", "(x: ref/i32, hz: C, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n    origin t outlives hz.s\n", "    origin x outlives t\n", "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    return q\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("rc-mem", "<s/T>(x: ref/i32, hz: C, hm: C, hn: D) -> i32\n    s is owner or ref\n    origin hm.s outlives hz.s\n    origin hn.s outlives hm.s\n    origin x outlives hz.s\n", "    origin x outlives hm.s\n", "    var zk: C{z} = hz@move\n    var mk: C{m} = hm@move\n    var nk: D{n} = hn@move\n    let e1: Option<ref/(ref/i32 during z.s) during m.s> = .None\n    let e2: Option<ref/(ref/i32 during z.s) during n.s> = .None\n    let e3: Option<ref/(ref/i32 during n.s) during m.s> = .None\n    let e4: Option<s/(ref/i32 during m.s) during n.s> = .None\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("lower", "(hz: C, t: ref/i32, t0: ref/i32) -> i32\n", "    origin hz.s outlives t0\n", "    var zk: C{z} = hz@move\n    var n: ref/i32 = t\n    let e1: Option<ref/(ref/i32 during z.s) during n> = .None\n    let e2: Option<ref/(ref/i32 during n) during t> = .None\n    let d = func [zk@move] (y: ref/i32 during z.s) -> ref/i32 during t0 => y\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during z.s) -> ref/i32 during t0 => y")]
    [InlineData("outer-end", "(x: ref/i32, hz: C, p: ref/i32) -> ref/i32 during p\n    origin x outlives hz.s\n", "    origin hz.s outlives p\n", "    var r = p\n    let e = func [hz@move, r, x] () -> ref/i32 during r\n        var zk: C{z} = hz@move\n        let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n        var q = d(x)\n        return q\n    return e@move()\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    [InlineData("outer-value", "(x: ref/i32, hz: C, t: ref/i32) -> i32\n    origin x outlives hz.s\n", "    origin hz.s outlives t\n", "    var ok: C{o} = hz@move\n    let e = func [ok@move, t, x] () -> i32\n        var zk: C{z} = ok@move\n        let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n        var q = d(x)\n        let w: Option<ref/(ref/i32 during q) during t> = .None\n        return 0\n    return e@move()\n", "UnprovenOriginRelation_Kd: let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y")]
    public void ALowerReadingsUpperEndOutlivesWhatItsRegionMustOutlive(string form, string head, string premise, string body, string record)
    {
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", LowerReader + "func f" + head + body + Main, record);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", LowerReader + "func f" + head + premise + body + Main, string.Empty);
    }

    // SPEC 15.3.6, 15.6.5 (PLAN G1961): what the relations from z.s lead to asks nothing more of its upper end where the region outlives it
    // whatever its value is: a meet with a region they reach (rmeet), or with one that lies within an Origin hz.s outlives (rmeet2), and a
    // holder's region that q joins as one more source, whose own bounds do not bound q (fixedt, pusht, cellu: hz.s and u are unrelated).
    [Theory]
    [InlineData("rmeet", "(x: ref/i32, hz: C, t: ref/i32) -> i32\n    origin x outlives hz.s\n    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    var r = q\n    let m: ref/i32 during (r and t) = q\n    return 0\n")]
    [InlineData("rmeet2", "(x: ref/i32, hz: C, p: ref/i32, t: ref/i32) -> i32\n    origin x outlives hz.s\n    origin hz.s outlives p\n    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    var r = p\n    let m: ref/i32 during (r and t) = q\n    return 0\n")]
    [InlineData("fixedt", "(x: ref/i32, hz: C, u: ref/i32, t: ref/i32) -> Option<ref/i32 during t>\n    origin x outlives hz.s\n    origin u outlives t\n    origin hz.s outlives t\n    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    let v: Option<ref/i32> = .Some(u)\n    var w = v\n    w = .Some(q)\n    return w\n")]
    [InlineData("cellu", "(x: ref/i32, hz: C, u: ref/i32, t: ref/i32) -> ref/i32 during t\n    origin x outlives hz.s\n    origin u outlives t\n    origin hz.s outlives t\n    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    var h = Cell.init(v: u)\n    h.set(q)\n    return h.v\n")]
    [InlineData("pusht", "(x: ref/i32, hz: C, u: ref/i32, t: ref/i32) -> [2 of ref/i32 during t]\n    origin x outlives hz.s\n    origin u outlives t\n    origin hz.s outlives t\n    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    var v = [2 of u]\n    v[0] = q\n    return v\n")]
    public void ALowerReadingsUpperEndOwesNothingToAnOriginWithinWhatItReaches(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, LowerReader + "func f" + program + Main, string.Empty);

    // SPEC 23.1.2 (DECISIONS Q13 rule W; PLAN G1961): an end that rests on a failure asks nothing: k publishes g's parameter over the located
    // limit, so `g(q)` requires z.s to outlive that image, and the limit's own record stands alone.
    [Fact]
    public void ALowerReadingsUpperEndOwesNothingToAnEndThatRests()
    {
        const string Program = LowerReader + "func f<s/T>(x: ref/i32, hz: C, p: ref/i32, y: ref/i32, x0: s/T during static) -> i32\n    s is owner or ref\n    origin x outlives hz.s\n" +
            "    let k = func [p, y] (x2: s/T during static)\n        var b: ref/i32 = y\n        var a: ref/i32 = p\n        a = b\n        let w: Option<s/(ref/i32 during a) during b> = .None\n        return func [] (v: ref/i32 during b) -> i32 => 0\n    let g = k(x0@move)\n" +
            "    var zk: C{z} = hz@move\n    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    var q = d(x)\n    return g(q)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines("rest", Program, "Unsupported_Kd: var b: ref/i32 = y");
    }
}
