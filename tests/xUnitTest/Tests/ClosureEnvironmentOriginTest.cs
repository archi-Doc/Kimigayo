// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Verification;
using Xunit;

namespace XunitTest;

// SPEC 7.7.2, 15.8.2: an environment binding is a Place of its closure, so a closure body checks the Loans on its environment as an
// ordinary body checks its locals, and a borrow of an environment binding's own slot depends on that binding.
public class ClosureEnvironmentOriginTest
{
    private const string Main = "public func main() -> ()\n";

    // BU's B3 family (PLAN G227): a Closure stores its own borrowed argument into its `[var arr@move]` capture and reads it in a later call.
    private const string StoreHead = "func leak() -> i32\n    ";

    private const string StoreTail = "\n    var f = func [var arr@move] (x: ref/i32) -> i32\n        if arr.length > 0\n            let old: i32 = arr[0]@follow\n" +
        "            return old\n        arr.append(x)\n        return 0\n    var first: i32 = 0\n    if true\n        let inner: i32 = 41\n" +
        "        first = f@uniq(inner@ref)\n    let other: i32 = 5\n    return first + f@uniq(other@ref)\npublic func main() => ()\n";

    private const string VarStore = StoreHead + "var arr: Array<ref/i32> = []" + StoreTail;

    private const string Generic = "func leak<T>(t: T) -> i32\n    var arr: Array<ref/i32> = []\n    var f = func [var arr@move] (x: ref/i32) -> i32\n" +
        "        arr.append(x)\n        return 0\n    let a: i32 = 1\n    return f@uniq(a@ref)\npublic func main()\n    let r = leak(1)\n";

    private const string Nested = "func leak() -> i32\n    var arr: Array<ref/i32> = []\n    var f = func [var arr@move] (x: ref/i32) -> i32\n" +
        "        var g = func [arr@uniq] (y: ref/i32) -> i32\n            arr@follow.append(y)\n            return 0\n        return g@uniq(x)\n" +
        "    let local: i32 = 1\n    return f@uniq(local@ref)\npublic func main() => ()\n";

    private const string LocalStore = "func leak() -> i32\n    var arr: Array<ref/i32> = []\n    var f = func [var arr@move] () -> i32\n" +
        "        let local: i32 = 1\n        arr.append(local@ref)\n        return 0\n    let first = f@uniq()\n    return first + f@uniq()\n" +
        "public func main() => ()\n";

    private const string CopyStore = "func leak() -> i32\n    let o: Option<ref/i32> = .None\n    var f = func [var o] (n: i32) -> i32\n" +
        "        let local: i32 = n\n        o = .Some(local@ref)\n        return 0\n    let first = f@uniq(41)\n    return first + f@uniq(7)\n" +
        "public func main() => ()\n";

    private const string MovedStore = "func leak() -> i32\n    var o: Option<Array<ref/i32>> = .None\n    var f = func [var o@move] () -> i32\n" +
        "        let local: i32 = 1\n        var inner: Array<ref/i32> = []\n        inner.append(local@ref)\n        o = .Some(inner@move)\n" +
        "        return 0\n    return f@uniq()\npublic func main() => ()\n";

    private const string TwoRegions = "func g(p: ref/i32) -> isize\n    var a1: Array<ref/i32> = []\n    a1.append(p)\n    var a2: Array<ref/i32> = []\n" +
        "    var f = func [var a1@move, var a2@move] () -> isize\n        a2.append(a1[0])\n        return a2.length\n    return f@uniq()\n" +
        "public func main() => ()\n";

    // A Type that publishes the equality of its two slots (SPEC 15.3.3), for the equality-fixed `var` slot's family (PLAN G2514).
    private const string TieType = "struct Tie {at, h}\n    origin at == h\n    public let item: ref/i32 during at\n    public let hold: ref/i32 during h\n" +
        "    public init(item: ref/i32 during at, hold: ref/i32 during h)\n        self.item = item\n        self.hold = hold\n";

    private const string InputDuringP = "func g(p: ref/i32) -> isize\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n" +
        "    var f = func [var arr@move] (x: ref/i32 during p) -> isize\n        arr.append(x)\n        return arr.length\n    return f@uniq(p)\n" +
        "public func main() => ()\n";

    private const string CapturedParameter = "func g(p: ref/i32) -> isize\n    var arr: Array<ref/i32> = []\n    var f = func [var arr@move, p] () -> isize\n" +
        "        arr.append(p)\n        return arr.length\n    return f@uniq()\npublic func main() => ()\n";

    private const string CopiedOption = "func ok(p: ref/i32) -> i32\n    let o: Option<ref/i32> = .None\n    var f = func [var o, p] (n: i32) -> i32\n" +
        "        o = .Some(p)\n        return n\n    return f@uniq(1)\npublic func main() => ()\n";

    private const string EntryBorrow = "func ok() -> isize\n    let outer: i32 = 3\n    let arr: Array<ref/i32> = []\n" +
        "    var f = func [var arr@move, outer@ref] () -> isize\n        arr.append(outer)\n        return arr.length\n    return f@uniq()\n" +
        "public func main() => ()\n";

    private const string CapturedBorrow = "func ok() -> isize\n    let a: i32 = 1\n    var arr: Array<ref/i32> = []\n    let r = a@ref\n" +
        "    var f = func [var arr@move, r] () -> isize\n        arr.append(r)\n        return arr.length\n    return f@uniq()\npublic func main() => ()\n";

    private const string StaticThroughLocal = "func leak() -> i32\n    var arr: Array<ref/i32> = []\n    let f = func [arr@move] () -> ref/i32\n" +
        "        var tmp: Array<ref/i32> = []\n        tmp.append(arr[0])\n        return tmp[0]\n    return f()@follow\npublic func main() => ()\n";

    private const string StaticDirect = "func leak() -> i32\n    var arr: Array<ref/i32> = []\n    let f = func [arr@move] () -> ref/i32 => arr[0]\n" +
        "    return f()@follow\npublic func main() => ()\n";

    private const string BodyError = "func ok() -> isize\n    let arr: Array<ref/i32> = []\n    var f = func [var arr@move] () -> isize\n" +
        "        let wrong: bool = 5\n        return arr.length\n    return f@uniq()\npublic func main() => ()\n";

    // A local clause in a Closure body relating the local's slot to a capture's Origin (the final review's k06, k07, k09).
    private const string Holder = "struct H {s}\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\n";

    private const string CallHolder = "    public func call(self: ref/Self, y: ref/i32 during s) -> ref/i32 during s => y\n";

    private const string ClauseOverParameter = Holder + "func g(p: ref/i32) -> i32\n    let a: i32 = 1\n    let r = a@ref\n    let f = func [r, p] () -> i32\n" +
        "        let h: H{x} = H.init(r)\n            origin x.s outlives p\n        return h.item@follow\n    return f()\npublic func main() => ()\n";

    private const string ClauseOverCapture = Holder + "func g(p: ref/i32) -> i32\n    let a: i32 = 1\n    let b: i32 = 2\n    let r = a@ref\n    let q = b@ref\n" +
        "    let f = func [r, q] () -> i32\n        let h: H{x} = H.init(r)\n            origin x.s outlives q\n        return h.item@follow\n    return f()\n" +
        "public func main() => ()\n";

    private const string ClauseOverCaptureFromInput = Holder + "func g(p: ref/i32) -> i32\n    let b: i32 = 2\n    let q = b@ref\n" +
        "    let f = func [q] (y: ref/i32) -> i32\n        let h: H{x} = H.init(y)\n            origin x.s outlives q\n        return h.item@follow\n" +
        "    let a: i32 = 1\n    return f(a@ref)\npublic func main() => ()\n";

    // PLAN G230's d6 family (G227's design B): `leak` and a `var w` whose Type names the set `x`; the nested functions name `x.s` or `w.s`.
    private const string WStruct = "struct W {s}\n    public var items: Array<ref/i32 during s>\n" +
        "    public init(items: Array<ref/i32 during s>) => self.items = items@move\n";

    private const string Leak = "func leak(a: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(a)\n";

    private const string NestedHead = WStruct + Leak + "    var w: W{x} = W.init(items: arr@move)\n";

    // d6's `put` stores its own input into `x.s`; d6c's input is `during x.s` too.
    private const string PutSignatureStore = "(slot: uniq/Array<ref/i32 during x.s>, v: ref/i32) => slot@follow.append(v)\n";

    private const string PutSignatureBoth = "(slot: uniq/Array<ref/i32 during x.s>, v: ref/i32 during x.s) => slot@follow.append(v)\n";

    private const string PutStore = "    func put" + PutSignatureStore;

    private const string PutBoth = "    func put" + PutSignatureBoth;

    // d6's store of a block's `inner` and the later read of it.
    private const string NestedStore = "    if true\n        let inner: i32 = 41\n        put(w.items@uniq, inner@ref)\n    let items = w.items@move\n" +
        "    let old: i32 = items[1]@follow\n    return old\npublic func main() => ()\n";

    private const string NestedValid = "    put(w.items@uniq, a)\n    let items = w.items@move\n    let old: i32 = items[1]@follow\n    return old\n" +
        "public func main() => ()\n";

    private const string OtherStore = "    var other: Array<ref/i32> = []\n    put(other@uniq, a)\n    return 0\npublic func main() => ()\n";

    // The root form's top-level local `r` (SPEC 6.1.1) and a getter's local `r` (SPEC 11.3), which the functions declared there name.
    private const string RootLocal = "var arr: Array<ref/i32> = []\nlet z: i32 = 0\narr.append(z@ref)\nlet r: ref/i32 = arr[0]\n";

    private const string GetterLocal = "struct M\n    var n: i32 = 0\n    public computed v: i32\n        get() -> i32\n            let y: i32 = 1\n" +
        "            let r = y@ref\n";

    // A Property initializer's Closure literal's local `r` (SPEC 7.7), which the functions declared there name.
    private const string PropertyLocal = "group K\n    public let v: i32 = run(func [] () -> i32\n        let y: i32 = 1\n        let r = y@ref\n";

    // T1's and T2's reborrow of a `during r` input passed to `read`.
    private const string Peek = "func peek(v: ref/i32 during r) -> i32 => read(v@follow@ref)\nlet k = peek(r)\n";

    private const string ReadInGetter = "            func h(x: ref/i32 during r) -> i32 => read(x@follow@ref)\n            return h(r)\npublic func main() => ()\n";

    private const string Read = "func read(x: ref/i32) -> i32 => x@follow\n";

    // PLAN G1369's rows: a `let` local whose clause equates its set's slot with f's input (the Cursor: LocalOriginClauseTest.CursorType).
    private const string CursorLocal = LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    let c: Cursor{k} = Cursor.init(p)\n        origin k.at == p\n";

    // PLAN G2514's chain rows (fix-eq): mid's `let h = r`, carried by g, whose `let h2 = h` a body nested in g names; with mid's clause
    // `q outlives r` (MidChain) or without it (MidChainNoClause), each closed by MidChainEnd.
    private const string MidChain = "func mid(q: ref/i32, r: ref/i32) -> ref/i32 during r\n    origin q outlives r\n" + MidBody;

    private const string MidChainNoClause = "func mid(q: ref/i32, r: ref/i32) -> ref/i32 during r\n" + MidBody;

    private const string MidBody = "    let h: ref/i32 = r\n    let g = func [h, q] () -> ref/i32 during r\n        let h2 = h\n";

    private const string MidChainEnd = "        return g2(q)\n    return g()\npublic func main() => ()\n";

    // PLAN G230-H's G1369 twins: a nested header naming c's slot before f's statements, beside the comparison of a Closure naming it.
    private const string HeaderLift = "    func lift(v: ref/i32 during k.at) -> i32 => 0\n    let h = func [] (v: ref/i32 during k.at) -> i32 => 0\n" +
        "    let g: (ref/i32 during q) -> i32 = h@move\n    return lift(c.item)\npublic func main() => ()\n";

    // C-537's t7 family: a nested `pass` naming the `let` local r, called in r's own body; the block's `inner` kept past its end.
    private const string LetPass = "func f(p: ref/i32) -> i32\n    let r = p\n    func pass(v: ref/i32 during r) -> ref/i32 during r => v\n";

    private const string PassBlock = "    if true\n        let inner: i32 = 41\n        keep = pass(inner@ref)\n    return keep@follow\npublic func main() => ()\n";

    // F's G230H-10 C1 twins: a Closure in a `for` body capturing the `for` binding, whose body's nested header the header loop binds first.
    private const string ForItems = "func f() -> i32\n    let xs: Array<i32> = [1, 2]\n    var total: i32 = 0\n    for item in xs\n        let c = func [item] () -> i32\n";

    private const string ForTotal = "        total = total + c()\n    return total\npublic func main() => ()\n";

    // F's G230H-12 C-c: a fixed expected call signature that erases nothing (SPEC 10.5.2, 8.10; 7.7.4: a Callable is no erasure), then f.
    private const string ApplyHead = "func apply<F>(g: F) -> i32\n    F is Callable<(i32) -> i32>\n    return g(1)\nfunc f(p: ref/i32) -> i32\n";

    // G6's two forms of a function whose Closure stores through a captured `q` into an Origin of the enclosing body (2c-D design B's g6).
    private const string G6Single = "func use(p: uniq/i32, q: uniq/(uniq/i32 during p)) -> i32\n";

    private const string G6Array = "func use(p: uniq/Array<i32>, q: uniq/(uniq/i32 during p)) -> i32\n";

    // A local exclusive reference a Closure captures bare (2x-P7's t4 and n2 forms).
    private const string LocalView = "func use() -> i32\n    var x: i32 = 1\n    let u = x@uniq\n";

    private const string Consume = "func consumeText(value: string) => ()\n";

    private const string Inspect = "func inspect(value: ref/i32) => ()\n";

    // An exclusive input whose clause is its own well-formedness, so a call judges `a outlives b` at its principal solution.
    private const string ExclusiveClause = "func fu(x: uniq/(ref/i32 during a) during b)\n    origin a outlives b\n    _ = x\n";

    private const string TwoCaptures = "func use(p: ref/i32) -> i32\n    let a = p\n    let b = p\n";

    private const string IndependentCaptures = "func use(p: ref/i32, q: ref/i32) -> i32\n    let a = p\n    let b = q\n";

    private const string CallF = "    f()\n    return 0\n";

    private const string Resource = "struct Resource\n    public var n: i32\n    public init(n: i32) => self.n = n\nfunc makeResource() -> Resource => Resource.init(1)\n" +
        "func consume(r: Resource) => ()\n";

    // g6a (2c-D design B's G6 probe): the first call stores `p[0]@uniq` into `*q`, the second appends to `p` and writes through `*q`.
    private const string G6a = G6Array + "    var first = true\n    var c = func [p@move, q@move, var first] () -> i32\n        if first\n" +
        "            q@follow = p[0]@uniq\n            first = false\n            return 0\n        p.append(7)\n        q@follow@follow = 5\n        return 1\n" +
        "    _ = c()\n    _ = c()\n    return 0\n";

    // g6c, G6's Consuming control: the same store under `owner/Self`, valid by SPEC.
    private const string G6c = Consume + G6Single + "    let t = \"a\"\n    var c = func [p@move, q@move, t@move] () -> i32\n        consumeText(t@move)\n" +
        "        q@follow = p\n        return 0\n    return c@move()\n";

    // D-13's third form under an Exclusive receiver: an `Option` of a reference stored through an exclusive Borrow of a `var` binding.
    private const string OptionStore = "func use(p: ref/i32) -> i32\n    let a: Option<ref/i32 during p> = .Some(p)\n    let r = p\n" +
        "    var c = func [var a, r] () -> ()\n        let q = a@uniq\n        q@follow = .Some(r)\n    c()\n    return 0\n";

    // G6's store in a Closure whose inferred result fails (its returns have no common Type), and a head whose pair-layer capture a bare
    // use marks (BoundCapture.BareReborrows).
    private const string FailedReturns = "        q@follow = p\n        if k\n            return 1\n        return \"a\"\n";

    private const string FailedResult = "    var c = func [p@move, q@move] (k: bool)\n" + FailedReturns;

    private const string MarkedHead = "func use<s/T>(value: s/T, p: uniq/i32, q: uniq/(uniq/i32 during p)) -> ()\n    s is owner or uniq\n    T is Copy\n";

    // G6's store in a closure argument bound under its call's consultation (the slot T is fixed before the body binds).
    private const string ConsultedStore = "func run<T, F>(value: T, action: F) -> T\n    F is Callable<uniq, (T) -> ()>\n    return value\n" + G6Single +
        "    let n = run(1, func [p@move, q@move] (y)\n        q@follow = p\n        let k = y\n    )\n    return n\n";

    // G254b's rows (APairLayerAcquiredByCaseIsReborrowedWithinTheLayersThatReachIt): a pair layer whose owner case is `uniq/U during b`,
    // reached through `h`'s exclusive layer `c`; the same layer as a Type; two binders over three layers; a struct with an exclusive receiver
    // (ConditionalCaptureTest's) and one with a getter.
    private const string NestedH = "h: uniq/(s/(uniq/U during b) during a) during c";

    private const string NestedR = "s/(uniq/U during b) during a";

    private const string NestedMix = "func f<s/T, t/V, U>(m: s/T, n: t/V, h: uniq/(s/(t/(uniq/U during d) during b) during a) during c)";

    private const string NodeMe = ConditionalCaptureTest.NodeMe;

    private const string NodeTwice = "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n" +
        "    public computed twice: i32\n        get() -> i32 => self.n * 2\n";

    private const string NodeVal = "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n" +
        "    public computed val: i32\n        get() -> i32 => self.n\n        set(value: i32) -> ()\n            self.n = value\n";

    private const string PrintMain = "public func main()\n    Console.writeLine(\"p\")\n";

    private const string Unproven = nameof(DiagnosticCode.UnprovenOriginRelation_Kd);

    private const string InvalidOrigin = nameof(DiagnosticCode.InvalidOriginBinding_Kd);

    // The forms whose records name the call receiver ρ or a Borrow resolved to it (ARecordNamingTheCallReceiverShowsTheClosure).
    private const string EnvBorrow = "func use(p: ref/i32) -> i32\n    let n: i32 = 1\n";
    private const string LocalAnnotated = EnvBorrow + "    let c = func [n] () -> i32\n        let r: ref/i32 during p = n@ref\n        return 0\n    return 0\n";
    private const string G6bStore = G6Single + "    var c = func [p@move, q@move] () -> i32\n        q@follow = p\n        return 0\n    return 0\n";
    private const string FailedClauseStore = G6Single + "    origin p outlives zz\n    var c = func [p@move, q@move] () -> i32\n        q@follow = p\n        return 0\n    return 0\n";
    private const string LocalReturned = EnvBorrow + "    let c = func [n] () -> ref/i32 during p\n        let r = n@ref\n        return r\n    return 0\n";

    // BU's re-check R1: a Borrow of an environment binding reaching the record through a call, a Tuple or a stored local.
    private const string CallReturned = "func pass(x: ref/i32) -> ref/i32 => x\n" + EnvBorrow +
        "    let c = func [n] () -> ref/i32 during p => pass(n@ref)\n    return 0\n";

    private const string TupleReturned = EnvBorrow + "    let c = func [n] () -> ref/i32 during p\n        let t = (n@ref, 1)\n" +
        "        return t.0\n    return 0\n";

    private const string LocalStored = "func use(p: uniq/i32, q: uniq/(ref/i32 during p)) -> i32\n    let n: i32 = 1\n" +
        "    var c = func [q@move, n] () -> i32\n        let r = n@ref\n        q@follow = r\n        return 0\n    return 0\n";

    private const string LocalAnnotatedConsuming = Consume + EnvBorrow + "    let t = \"a\"\n    let c = func [n, t@move] () -> i32\n        consumeText(t@move)\n" +
        "        let r: ref/i32 during p = n@ref\n        return 0\n    return 0\n";

    // AJoinOfCapturesIsBorrowedInTheCallReceiver's callees and the body whose Closure joins its captures n and m.
    private const string CapturedJoin = "func rr32(v: ref/i32) -> i32 => v\nfunc kst32(v: ref/i32 during static) -> ref/i32 during static => v\n" +
        "func kf32(v: ref/i32 during x) -> ref/i32 during x => v\nfunc use(b: bool) -> i32\n    let n: i32 = 1\n    let m: i32 = 2\n";

    private const string SpecInvalid = "func makeText() -> string => \"a\"\nfunc use() -> i32\n    let other = makeText()\n" +
        "    let invalid = func [other@move] () -> ref/string => other@ref\n    return 0\n";

    private const string N2bStore = LocalView + "    var outer = func [u] () -> i32\n        let inner = func [u] () -> uniq/i32 during u => u@move\n        return 0\n" +
        "    return 0\n";

    private const string Unsatisfied = nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd);

    // BU's re-check 2 (B1-B3, g3): two environment Borrows, an implicit Borrow argument, composite destinations and local regions.
    private const string Second = "func second(x: ref/i32, y: ref/i32) -> ref/i32 during y => y\n";

    private const string TwoEnv = Second + EnvBorrow + "    let m: i32 = 2\n";

    private const string Pass = "func pass(x: ref/i32) -> ref/i32 => x\n";

    private const string EnvStore = "func use(p: uniq/i32, q: uniq/(ref/i32 during p)) -> i32\n    let n: i32 = 1\n";

    private const string G6SecondStore = "func second(x: ref/i32, y: uniq/i32) -> uniq/i32 during y => y\n" + G6Single + "    let n: i32 = 1\n" +
        "    var c = func [p@move, q@move, n] () -> i32\n        q@follow = second(n@ref, p)\n        return 0\n    return 0\n";

    private const string OptionStoreInto = "func use(p: uniq/i32, q: uniq/Option<ref/i32 during p>) -> i32\n    let n: i32 = 1\n" +
        "    var c = func [q@move, n] () -> i32\n        let o: Option<ref/i32> = .Some(n@ref)\n        q@follow = o\n        return 0\n    return 0\n";

    private const string RegionStore = "func use(p: uniq/i32, q: uniq/(ref/i32 during p), s: ref/i32 during p) -> i32\n    let n: i32 = 1\n" +
        "    var c = func [q@move, n, s] () -> i32\n        var r = s\n        r = n@ref\n        q@follow = r\n        return 0\n    return 0\n";

    private const string ClauseHolder = "struct H {s}\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\n";

    private const string ClauseHolder2 = "struct H2 {s, t}\n    public let a: ref/i32 during s\n    public let b: ref/i32 during t\n" +
        "    public init(a: ref/i32 during s, b: ref/i32 during t)\n        self.a = a\n        self.b = b\n";

    private const string ClauseOverEnv = ClauseHolder + EnvBorrow + "    let c = func [n] () -> i32\n        let h: H{x} = H.init(n@ref)\n" +
        "            origin x.s outlives p\n        return h.item@follow\n    return c()\n";

    private const string ClauseOverMovedLocal = ClauseHolder + EnvBorrow + "    let c = func [n] () -> i32\n        let h0 = H.init(n@ref)\n" +
        "        let h: H{x} = h0@move\n            origin x.s outlives p\n        return h.item@follow\n    return c()\n";

    private const string ClauseOverSecondEnv = ClauseHolder2 + EnvBorrow + "    let m: i32 = 2\n    let c = func [n, m] () -> i32\n" +
        "        let h: H2{x} = H2.init(n@ref, m@ref)\n            origin x.t outlives p\n        return h.a@follow\n    return c()\n";

    private const string ClauseOverPlain = ClauseHolder + EnvBorrow + "    let h: H{x} = H.init(n@ref)\n        origin x.s outlives p\n" +
        "    return h.item@follow\n";

    private const string ClauseOverSecondPlain = ClauseHolder2 + EnvBorrow + "    let m: i32 = 2\n    let h: H2{x} = H2.init(n@ref, m@ref)\n" +
        "        origin x.t outlives p\n    return h.a@follow\n";

    private const string ClauseOverEnvConsuming = Consume + ClauseHolder + EnvBorrow + "    let t = \"a\"\n    let c = func [n, t@move] () -> i32\n" +
        "        consumeText(t@move)\n        let h: H{x} = H.init(n@ref)\n            origin x.s outlives p\n        return h.item@follow\n    return 0\n";

    private const string FieldHolder = "struct S\n    public var f: i32\n    public init(f: i32) => self.f = f\n" + "func pass(x: ref/i32) -> ref/i32 => x\n";

    private const string ImplicitFieldPlain = FieldHolder + "func use(p: ref/i32) -> ref/i32 during p\n    let s = S.init(1)\n    return pass(s.f)\n";

    private const string ImplicitFieldEnv = FieldHolder + "func use(p: ref/i32) -> i32\n    let s = S.init(1)\n" +
        "    let c = func [s@move] () -> ref/i32 during p => pass(s.f)\n    return 0\n";

    private const string RegionMeet = "func use(p: ref/i32, b: bool) -> i32\n    let n: i32 = 1\n    let c = func [n, p, b] () -> ref/i32 during p\n" +
        "        var r = if b => n@ref else => p\n        return r\n    return 0\n";

    // S1 (PLAN G65): these bodies were accepted, and the first aborted at run time with the write observed through `r`. Each row: the
    // one record's code and its exact span, `text` (its first occurrence in `context` where the text recurs). Since the MIR decides (R6-check
    // H5, H3b T44/T46), a write's conflict is at the writing statement (was its operand), and the Reborrow `bump(view)` while `keep(view)`'s
    // `d` lives is A5's ComparisonLoanConflict_Kd at its argument `view` (was CallActivationConflict_Kd at the call).
    [Theory]
    [InlineData("    let n = 7\n    var f = func [var n] () -> i32\n        let r = n@ref\n        n = 1\n        return r@follow\n    let v = f()\n", "n = 1")]
    [InlineData("    let n = 7\n    var f = func [var n] () -> i32\n        let r = id(n@ref)\n        n = 1\n        return r@follow\n    let v = f()\n", "n = 1")]
    [InlineData("    var n = 7\n    let view = n@uniq\n    var f = func [view] () -> i32\n        let c = view\n        view@follow = 1\n        c@follow = 2\n        return view@follow\n    let v = f()\n", "view@follow = 1")]
    [InlineData("    var n = 7\n    let view = n@uniq\n    var f = func [view] () -> i32\n        let c = view@follow@uniq\n        view@follow = 1\n        c@follow = 2\n        return 0\n    let v = f()\n", "view@follow = 1")]
    [InlineData("    var n = 7\n    var f = func [n@uniq] () -> i32\n        let q = n@follow@ref\n        let s = q@follow\n        n@follow = 3\n        return s * 10 + q@follow\n    let v = f()\n", "n@follow = 3")]
    [InlineData("    var n = 7\n    let view = n@uniq\n    var outer = func [view] () -> i32\n        var g = func [view] () => view@follow += 1\n        view@follow = 100\n        g()\n        return view@follow\n    let v = outer()\n", "view@follow = 100")]
    [InlineData("    var a: Array<i32> = [1, 2]\n    let view = a@uniq\n    var f = func [view] () -> i32\n        let r = view[0]@ref\n        view.append(3)\n        return r@follow\n    let v = f()\n", "view.append(3)", nameof(DiagnosticCode.CallActivationConflict_Kd))]
    [InlineData("    var n = 7\n    let view = n@uniq\n    var f = func [view] () -> i32\n        let d = keep(view)\n        bump(view)\n        d@follow += 4\n        return view@follow\n    let v = f()\n", "view", nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "bump(view)")]
    public void EnvironmentLoansAreCheckedInTheBody(string body, string text, string code = nameof(DiagnosticCode.ComparisonLoanConflict_Kd), string? context = null)
    {
        var source = "func id(x: ref/i32) -> ref/i32 during x => x\nfunc keep(x: uniq/i32) -> uniq/i32 during x => x\nfunc bump(x: uniq/i32) => x@follow += 50\n" + Main + body;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, (SourceSpan?)MirTargetSide.At(context ?? text, context is null ? null : text).Resolve(source)), (error.Code, error.Span));
    }

    private const string Bindings = "    let n = 7\n    let t = (1, 2)\n    var f = func [var n, var t] () -> i32\n";

    private const string View = "    var a: Array<i32> = [1, 2]\n    let view = a@uniq\n    var f = func [view] () -> isize\n";

    private const string OptionView = "    var o: Option<i32> = .Some(1)\n    let view = o@uniq\n    var f = func [view] () -> i32\n";

    // SPEC 7.7.3 (PLAN G147 (3), ledger row 13972.1438): an exclusive Borrow of a `var` environment binding or of a part of it, or an
    // Exclusive-mode `for` or `match` Subject that is a captured exclusive reference (SPEC 14.6.2, 15.1.6), makes the call Exclusive,
    // so the body is checked against `uniq/Self` by the MIR's analysis: using the binding while the child lives is a
    // Loan conflict, and the twin that uses it before or after the child is valid. The MIR accepted the conflicts, its body borrowing
    // the binding exclusively through a shared receiver.
    [Theory]
    [InlineData(Bindings + "        let r = n@uniq\n        let q = n\n        r@follow = 3\n        return q\n", "n\n        r@follow")]
    [InlineData(Bindings + "        let r = n@uniq\n        r@follow = 3\n        let q = n\n        return q\n", null)]
    [InlineData(Bindings + "        let r = (n)@uniq\n        let q = n\n        r@follow = 3\n        return q\n", "n\n        r@follow")]
    [InlineData(Bindings + "        let r = t.0@uniq\n        let q = t.0\n        r@follow = 3\n        return q\n", "t.0\n        r@follow")]
    [InlineData(View + "        var n: isize = 0\n        for x in view\n            n = view@follow.length\n            x@follow += 1\n        return n\n", "view@follow.length")]
    [InlineData(View + "        let n = view@follow.length\n        for x in view\n            x@follow += 1\n        return n\n", null)]
    [InlineData(OptionView + "        match view\n            .Some(let w) => w@follow = peek(view@follow@ref)\n            .None => return 1\n        return 0\n", "view@follow@ref")]
    [InlineData(OptionView + "        let k = peek(view@follow@ref)\n        match view\n            .Some(let w) => w@follow = k\n            .None => return 1\n        return 0\n", null)]
    public void AnExclusiveUseOfAnEnvironmentBindingIsCheckedAgainstTheExclusiveReceiver(string body, string? at)
    {
        var source = "func peek(o: ref/Option<i32>) -> i32 => 1\n" + Main + body + "    let v = f()\n";
        var c = VerifiedSpecExampleTest.Bind(source);
        var errors = MirTargetSide.MirSide(c).Where(static x => DiagnosticEntries.TryGet(x.Code, out var entry) && entry.Severity == DiagnosticSeverity.Error).ToArray();
        if (at is null)
        {
            Assert.Empty(errors);
            return;
        }

        var error = Assert.Single(errors);
        Assert.Equal(DiagnosticCode.ComparisonLoanConflict_Kd, error.Code);
        Assert.StartsWith(at, source[error.Node.Span.Start..], StringComparison.Ordinal);
    }

    // Loans on environment bindings end at their last use and stay per Field, as those of locals do.
    [Theory]
    [InlineData("LastUse", "let n = 7\nvar f = func [var n] () -> i32\n    let r = n@ref\n    let v = r@follow\n    n = 1\n    return v + n\nrequire f() == 8 else => $abort(\"last use\")")]
    [InlineData("Fields", "struct P\n    public var a: i32\n    public var b: i32\n    public init(a: i32, b: i32)\n        self.a = a\n        self.b = b\nlet p = P.init(a: 1, b: 2)\nvar f = func [var p@move] () -> i32\n    let r = p.a@ref\n    p.b = 5\n    return r@follow + p.b\nrequire f() == 6 else => $abort(\"fields\")")]
    [InlineData("ExclusiveAfterChild", "var n = 7\nlet view = n@uniq\nvar f = func [view] () -> i32\n    let c = view@follow@uniq\n    c@follow = 2\n    view@follow += 1\n    return view@follow\nrequire f() == 3 else => $abort(\"exclusive\")")]
    [InlineData("String", "let message = \"env\"\nlet f = func [message@move] () => Console.writeLine(message)\nf()")]
    [InlineData("ElementBorrow", "var a: Array<i32> = [1, 2]\nlet view = a@uniq\nlet f = func [view] () -> i32\n    let r = view@follow[0]@ref\n    let s = view[1]@ref\n    return r@follow + s@follow\nrequire f() == 3 else => $abort(\"element\")")]
    public void EnvironmentBorrowsKeepLocalPrecision(string name, string source)
        => ScalarEmissionTest.EmitFixture("ClosureEnvironment" + name, source, name == "String" ? "env\n" : string.Empty);

    // S2: the result borrows the environment binding's own slot, so it depends on the closure's receiver and is not a fixed external
    // result; it was accepted and outlived the Move of the closure (SPEC 15.8.2). Binding binds it with the receiver's Origin (DECISIONS
    // R4-M152), and since the MIR decides (R6-check H5; H3b T48, was the old analysis's located Unsupported_Kd at the call) the Move of
    // `f` while `r` lives is A5's ComparisonLoanConflict_Kd at `f@move`'s `f`.
    [Fact]
    public void ASlotBorrowOfAnEnvironmentBindingIsReceiverDependent()
    {
        var source = Main + "    let n = 7\n    let f = func [n@ref] () => n@ref\n    let r = f()\n    let g = f@move\n    require r@follow@follow == 7 else => $abort(\"r\")\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), (SourceSpan?)MirTargetSide.At("f@move", "f").Resolve(source)), (error.Code, error.Span));
    }

    // SPEC 15.8.2, 15.6.1, 23.1: a result inferred from the body that borrows the call's own storage, a parameter, a body local or
    // an environment binding that a Consuming call consumes, is Refuted at the returned value (an expression body, or a `return`'s
    // operand), with the borrow as the longer end and the closure's call result as the shorter, related at the Borrow and at the header.
    // The Closure keeps its Type and its calls bind (DECISIONS R4-M152, R4-M126 P8; OQ-F7-2 (a)): an indented body's record was at the
    // Closure, which failed with a `Never` result, NotCallable_Kd or UnresolvedBinding_Kd at its calls and two MIR validator findings.
    // Each row: the published records by code and text, then the one related at the header at `text`: A5's record of the returned
    // value's row, the only record since R7-O1 H (Binding judges no body relation; it was Binding's beside A5's twin at the value or at
    // its `return`). The Consuming row's MovedPlace_Kd at its `return` is gone: SPEC 7.7.2 makes each environment binding a local of the
    // call, so moving `other` out leaves `text` initialized; the record was false, read through the opaque node (Q13, a false record
    // removed).
    [Theory]
    [InlineData(
        "func keep(s: string, r: ref/string) -> ref/string during r => r\n" + Main + "    let a = \"x\"\n    let b = \"y\"\n    let take = func [a@move, b@move] () => keep(a@move, b@ref)\n",
        Unsatisfied + " keep(a@move, b@ref)",
        "keep(a@move, b@ref)",
        "b@ref")]
    [InlineData(
        "func keep(s: string, r: ref/i32) -> ref/i32 during r => r\n" + Main + "    let a = \"x\"\n    let n = 7\n    let take = func [a@move, n] () => keep(a@move, n@ref)\n",
        Unsatisfied + " keep(a@move, n@ref)",
        "keep(a@move, n@ref)",
        "n@ref")]
    [InlineData(
        Main + "    let s = \"x\"\n    let n = 7\n    let take = func [s@move, n] () => (s@move, n@ref)\n",
        nameof(DiagnosticCode.ComparisonLoanConflict_Kd) + " func [s@move, n] () => (s@move, n@ref); " + Unsatisfied + " (s@move, n@ref)", // F-H1-1: the Tuple keeps n's Loan.
        "(s@move, n@ref)",
        "n@ref")]
    [InlineData(Main + "    let f = func (x: i32) => x@ref\n    let r = f(1)\n", Unsatisfied + " x@ref", "x@ref", "x@ref")]
    [InlineData(Main + "    let f = func (x: i32)\n        return x@ref\n    let r = f(1)\n", Unsatisfied + " x@ref", "x@ref", "x@ref")]
    [InlineData(
        Inspect + Main + "    let c = func ()\n        let l: i32 = 1\n        return l@ref\n    inspect(c())\n",
        Unsatisfied + " l@ref",
        "l@ref",
        "l@ref")]
    [InlineData(
        Consume + "func inspectText(value: ref/string) => ()\n" + Main + "    let text = \"a\"\n    let other = \"b\"\n" +
            "    let c = func [text@move, other@move] ()\n        consumeText(other@move)\n        return text@ref\n    inspectText(c@move())\n",
        Unsatisfied + " text@ref",
        "text@ref",
        "text@ref")]
    public void AResultOverCallLocalStorageIsRefuted(string source, string records, string text, string borrow)
    {
        var diagnostics = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(records, string.Join("; ", diagnostics.Select(x => $"{x.Code} {Text(x.Span)}")));
        var error = Assert.Single(diagnostics, x => (x.Related ?? []).Any(r => Text(r.Span).StartsWith("func", StringComparison.Ordinal)));
        Assert.Equal((Unsatisfied, text), (error.Code, Text(error.Span)));
        var related = error.Related!.Select(x => Text(x.Span)).ToArray();
        Assert.Contains(borrow, related);
        Assert.Contains(related, static x => x.StartsWith("func", StringComparison.Ordinal) && x.EndsWith(')'));

        string Text(SourceSpan? span) => span is { } at ? source.Substring(at.Start, at.Length) : string.Empty;
    }

    // On the MIR the same record is one (DECISIONS R4-M152): the returned value's row, A5's only record since R7-O1 H, and no validator
    // finding. The returned value is no longer an opaque node, so its Loan is built and the end of the call-local storage it borrows is a
    // Loan conflict that rule W derives from the Refuted relation (SPEC 15.6.5's comment; R4-M132): the MIR side lists it (`end`, at a
    // parameter's written Type since its storage ends with the body, G1549) and the published records stay one. The MIR had the
    // conflict beside the Closure's record (t7d, e3) or two validator findings (an indented body).
    [Theory]
    [InlineData(Main + "    let f = func (x: i32)\n        return x@ref\n    let r = f(1)\n", "x@ref", "i32")]
    [InlineData(Inspect + Main + "    let c = func ()\n        let l: i32 = 1\n        return l@ref\n    inspect(c())\n", "l@ref", "let l: i32 = 1")]
    [InlineData(Inspect + Main + "    let n: i32 = 4\n    let c = func [n] () => (1 + n)@ref\n    inspect(c())\n", "(1 + n)@ref", "(1 + n)")]
    [InlineData(Main + "    let f = func (x: i32)\n        let y = x\n        return y@ref\n", "y@ref", "let y = x")]
    public void AResultOverCallLocalStorageIsOneRecordOnTheMir(string source, string text, string end)
    {
        var c = MirBuildTest.Compile(source);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var errors = MirTargetSide.MirSide(c).Where(static x => DiagnosticEntries.TryGet(x.Code, out var entry) && entry.Severity == DiagnosticSeverity.Error)
            .Select(static x => (x.Code, x.Node.ToString()!.Split('\n')[0].Trim())).ToArray();
        Assert.Equal([(DiagnosticCode.UnsatisfiedOriginRelation_Kd, text), (DiagnosticCode.ComparisonLoanConflict_Kd, end)], errors);
        Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
    }

    // DECISIONS R4-M126 P8, R4-M152: each published position is the meet of its admissible sources, so where one returned value is a
    // Borrow of an environment binding (ρ under the Shared receiver) and another a body local's, the position is ρ and only the local's
    // Borrow is Refuted, at its returned value; the call carries the receiver's Origin. A5's record of that value's row is the one record
    // (R7-O1 H: it was Binding's beside A5's twin at the `return`).
    [Fact]
    public void ACallLocalSourceBesideAnAdmissibleOneIsRefutedAgainstIt()
    {
        var source = Inspect + Main + "    let n: i32 = 4\n    let c = func [n] (flag: bool)\n        if flag\n            return n@ref\n        let l: i32 = 1\n" +
            "        return l@ref\n    inspect(c(true))\n";
        Assert.Equal(
            $"{Unsatisfied} l@ref",
            string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}")));
    }

    // A Reborrow or Copy of a captured reference keeps its external Origin, and a moved-out owned value is no borrow.
    [Theory]
    [InlineData("    let text = \"abc\"\n    let view = text@ref\n    let item = \"x\"\n    let take = func [view, item@move] () => view\n    let r = take@move()\n")]
    [InlineData("    let text = \"abc\"\n    let take = func [text@move] () => text@move\n    let r = take@move()\n")]
    [InlineData("    var n = 7\n    let view = n@uniq\n    let s = \"x\"\n    let take = func [view@move, s@move] () => keep2(s@move, view)\n")]
    public void AResultOverExternalOriginsOutlivesTheCall(string body)
        => Assert.Empty(DiagnosticCorpus.Check("func keep2(s: string, v: uniq/i32) -> uniq/i32 during v => v\n" + Main + body).Diagnostics);

    // PLAN G257's forms (SPEC 15.8.2, 15.6.5, 15.4.3): a Borrow of an environment binding through a Shared receiver lies in the receiver
    // Origin, so a branch meet returned `during p` needs it to outlive p (branch); an annotated result uses ordinary elision without the
    // hidden receiver, so it defaults to static (omitted, SPEC 15.8.2's own example; each Borrow its record); an omitted result's Origins are
    // per-call Origins of the call contract (omitted_ok), and the meet passed to a Closure's input is valid (arg).
    [Theory]
    [InlineData("branch", "func use(p: ref/i32, b: bool) -> i32\n    let n: i32 = 1\n    let c = func [n, p, b] () -> ref/i32 during p => if b => n@ref else => p\n    return 0\n", "UnprovenOriginRelation_Kd n@ref")]
    [InlineData("omitted", "func use(p: ref/i32, b: bool) -> i32\n    let n: i32 = 1\n    let c = func [n, b] () -> ref/i32 => if b => n@ref else => n@ref\n    return 0\n", "UnprovenOriginRelation_Kd n@ref; UnprovenOriginRelation_Kd n@ref")]
    [InlineData("omitted_ok", "func use(p: ref/i32, b: bool) -> i32\n    let n: i32 = 1\n    let c = func [n, b] () => if b => n@ref else => n@ref\n    return 0\n", "")]
    [InlineData("arg", "func use(p: ref/i32, b: bool) -> i32\n    let n: i32 = 1\n    let f = func (x: ref/i32) -> i32 => x@follow\n    let c = func [n, p, b, f] () -> i32 => f(if b => n@ref else => p)\n    return c()\n", "")]
    public void AnEnvironmentBorrowsMeetIsJudgedAtTheResult(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // SPEC 15.6.5, 15.3.4 (PLAN G227, DECISIONS BU-28): in a Closure body the Origins of its captures are fixed, so the body never bounds
    // them. Storing the call's own input or another capture's Origin into the environment is Unknown, and storing a borrow local to the call
    // is Refuted. dev accepted the first rows and read the dead argument natively (`leak 41`); the class S rows (TwoRegions
    // to StaticDirect) are memory-safe and rejected because SPEC 15.6.5 stays (the owner, 2026-10-23), their rewrites over a written Origin
    // are valid (the G229 rows of AnEnvironmentReadOrItsOwnOriginStaysValid), and a written element Origin alone does not admit an input
    // of another Origin. A local clause over a capture's Origin is Binding's record at the initializer, as one over an enclosing
    // parameter's (the final review's B1; ClauseOverCaptureFromInput); where the initializer's capture is a `let` local, its Origin is
    // that local's region, an enclosing region of the Closure, so the relation is A5's row and its one record is at the clause (PLAN
    // G492-a (ii), superseding BU-28 in part; BU-127: ClauseOverParameter and ClauseOverCapture, at the initializer before). The body is bound, so its own errors stay (BodyError, BU's N15). Since the MIR decides (R6-check
    // H5), CopyStore and MovedStore, whose borrow reaches the environment through the aggregate `.Some(...)`, also have A5's
    // ComparisonLoanConflict_Kd at the local's declaration (`conflict`): H3b family F-b, class 4, an independent record by SPEC 15.6.5
    // rule W's letter (R4's F-b verdict, h3b-round2.md; both programs were rejected on the base).
    [Theory]
    [InlineData(VarStore, Unproven, "x)")]
    [InlineData(StoreHead + "let arr: Array<ref/i32> = []" + StoreTail, Unproven, "x)")]
    [InlineData(StoreHead + "let a0: Array<ref/i32> = []\n    var arr = a0@move" + StoreTail, Unproven, "x)")]
    [InlineData(StoreHead + "let arr = Array<ref/i32>.init(capacity: 0)" + StoreTail, Unproven, "x)")]
    [InlineData(StoreHead + "var arr = Array<ref/i32>.init(capacity: 0)" + StoreTail, Unproven, "x)")]
    [InlineData(Generic, Unproven, "x)")]
    [InlineData(Nested, Unproven, "y)")]

    [InlineData(LocalStore, Unsatisfied, "local@ref")]
    [InlineData(CopyStore, Unsatisfied, "local@ref", "let local: i32 = n")]
    [InlineData(MovedStore, Unsatisfied, "inner@move", "let local: i32 = 1")]
    [InlineData(TwoRegions, Unproven, "a1[0]")]
    [InlineData(CapturedParameter, Unproven, "p)")]
    [InlineData("func g(p: ref/i32) -> isize\n    var arr: Array<ref/i32 during p> = []\n    var f = func [var arr@move] (x: ref/i32) -> isize\n        arr.append(x)\n        return arr.length\n    return f(p)\npublic func main() => ()\n", Unproven, "x)")]
    [InlineData("func g(p: ref/i32, q: ref/i32) -> isize\n    var arr: Array<ref/i32 during q> = []\n    var f = func [var arr@move, p] () -> isize\n        arr.append(p)\n        return arr.length\n    return f()\npublic func main() => ()\n", Unproven, "p)")]
    [InlineData(Holder + CallHolder + "func g(p: ref/i32) -> i32\n    var h: H{x} = H.init(p)\n    let f = func [var h@move] (y: ref/i32) -> ref/i32 during x.s => h.call(y)\n    return f(p)@follow\npublic func main() => ()\n", Unproven, "y)")]
    [InlineData(CopiedOption, Unproven, "p)")]
    [InlineData(EntryBorrow, Unproven, "outer)")]
    [InlineData(CapturedBorrow, Unproven, "r)")]
    [InlineData(StaticThroughLocal, Unproven, "tmp[0]\n")]
    [InlineData(StaticDirect, Unproven, "arr[0]\n")]
    // A local clause whose end `x.s` the initializer supplies is recorded at the initializer (R7-O1 H's D5, H11b T9), as
    // ClauseOverCaptureFromInput's; with PLAN G492-a (ii) the `let` local's slot is its region in the Closure body too, so the end is the
    // inferred one there (the merge of W-279).
    [InlineData(ClauseOverParameter, Unproven, "H.init(r)")]
    [InlineData(ClauseOverCapture, Unproven, "H.init(r)")]
    [InlineData(ClauseOverCaptureFromInput, Unproven, "H.init(y)")]
    [InlineData(BodyError, nameof(DiagnosticCode.TypeMismatch_Kd), "5\n")]
    public void AStoreIntoTheEnvironmentIsJudgedAgainstItsFixedOrigins(string source, string code, string at, string? conflict = null)
    {
        var records = ContextualCaptureTest.PublishedRecords(source);
        var conflictSpan = conflict is null ? (SourceSpan?)null : MirTargetSide.At(conflict).Resolve(source);
        if (conflictSpan is not null)
        {
            Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), Assert.Single(records, x => x.Span == conflictSpan).Code);
        }

        var error = Assert.Single(records, x => x.Span != conflictSpan);
        Assert.Equal(code, error.Code);
        Assert.StartsWith(at, source[error.Span.Start..], StringComparison.Ordinal);
    }

    // SPEC 15.6.5's Closure sentence (R7-O2 A1; the owner's O-440 (a), class S's split): p stored into a captured `var` array whose element
    // region's one bound is p, by the call's input during p (InputDuringP, c20), by a captured p (cs_u2) or through a `let` of p (cs_u3):
    // the body carries the region, read at its value p. Each was UnprovenOriginRelation_Kd before (BU-28's class S); CapturedParameter, the
    // array without a bound (cs_u1), keeps its record above.
    [Theory]
    [InlineData("c20", InputDuringP, "")]
    [InlineData("cs_u2", "public func main() => ()\nfunc g(p: ref/i32) -> isize\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n    var f = func [var arr@move, p] () -> isize\n        arr.append(p)\n        return arr.length\n    return f@uniq()\n", "")]
    [InlineData("cs_u3", "public func main() => ()\nfunc g(p: ref/i32) -> isize\n    let q = p\n    var arr: Array<ref/i32> = []\n    arr.append(q)\n    var f = func [var arr@move] (x: ref/i32 during p) -> isize\n        arr.append(x)\n        return arr.length\n    return f@uniq(p)\n", "")]
    public void AStoreIntoACarriedRegionReadsItsValue(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.6.5's Closure sentence, 15.2.3 ("a concrete Closure's fixed signature Origins"): c's region, which g names in its signature alone,
    // is one that g's Type names, so a body that captures g carries it and reads it at its value, g whole or a part (tup), in an input or a
    // result (res), one Closure deeper (two). A Closure in a named function states no Origin of that function at its Type (ClosureType), so the
    // walk entered no signature there and each -v was UnprovenOriginRelation_Kd. A body that only names the region carries nothing (not).
    [Theory]
    [InlineData("cm-v", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    let g = func [] (x: ref/i32 during c) -> i32 => x@follow\n    let k = func [g, w] () -> i32 => g(w)\n    return k()\npublic func main() => ()\n", "")]
    [InlineData("cm-i", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    let g = func [] (x: ref/i32 during c) -> i32 => x@follow\n    let k = func [g, one] () -> i32 => g(one)\n    return k()\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [g, one] () -> i32 => g(one)")]
    [InlineData("cm-item-v", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    func g(x: ref/i32 during c) -> i32 => x@follow\n    let h = g\n    let k = func [h, w] () -> i32 => h(w)\n    return k()\npublic func main() => ()\n", "")] // The value of a named nested function names its signature's regions as a Closure's does (SPEC 15.3.4).
    [InlineData("cm-item-i", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    func g(x: ref/i32 during c) -> i32 => x@follow\n    let h = g\n    let k = func [h, one] () -> i32 => h(one)\n    return k()\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [h, one] () -> i32 => h(one)")]
    [InlineData("cm-tup-v", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    let g = func [] (x: ref/i32 during c) -> i32 => x@follow\n    let h = (g, 1)\n    let k = func [h, w] () -> i32 => h.0(w)\n    return k()\npublic func main() => ()\n", "")]
    [InlineData("cm-tup-i", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    let g = func [] (x: ref/i32 during c) -> i32 => x@follow\n    let h = (g, 1)\n    let k = func [h, one] () -> i32 => h.0(one)\n    return k()\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [h, one] () -> i32 => h.0(one)")]
    [InlineData("cm-res-v", "func f(one: ref/i32, w: ref/i32) -> ref/i32 during w\n    var c: ref/i32 = w\n    let g = func [] (x: ref/i32 during c) -> ref/i32 during c => x\n    let k = func [g, w] () -> ref/i32 during w => g(w)\n    return k()\npublic func main() => ()\n", "")]
    [InlineData("cm-res-i", "func f(one: ref/i32, w: ref/i32) -> ref/i32 during w\n    var c: ref/i32 = w\n    c = one\n    let g = func [] (x: ref/i32 during c) -> ref/i32 during c => x\n    let k = func [g, w] () -> ref/i32 during w => g(w)\n    return k()\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [g, w] () -> ref/i32 during w => g(w)")]
    [InlineData("cm-two-v", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    let g = func [] (x: ref/i32 during c) -> i32 => x@follow\n    let e = func [g] (y: ref/i32 during w) -> i32\n        let h = func [g, y] () -> i32 => g(y)\n        return h()\n    return e(w)\npublic func main() => ()\n", "")]
    [InlineData("cm-two-i", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    let g = func [] (x: ref/i32 during c) -> i32 => x@follow\n    let e = func [g] (y: ref/i32 during one) -> i32\n        let h = func [g, y] () -> i32 => g(y)\n        return h()\n    return e(one)\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let h = func [g, y] () -> i32 => g(y)")]
    [InlineData("cm-not-i", "func f(one: ref/i32, w: ref/i32) -> i32\n    var c: ref/i32 = w\n    let k = func [w] () -> i32\n        let g = func [] (x: ref/i32 during c) -> i32 => x@follow\n        return g(w)\n    return k()\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: return g(w)")]
    public void ARegionThatACapturedClosuresSignatureNamesIsCarried(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.3.6, 15.6.5's Closure sentence (PLAN G2678): t, of `g4(.None)`, a call's region without a source, has the meet of what it records
    // and that region as its value, so a body that carries t reads it so, as recorded: z outlives t by its own bound (ft1), in turn through
    // u.s (ctd) or as t's assigned value (ft7); a1 does not (ctd-i, ft1-i). Each -v was UnprovenOriginRelation_Kd before.
    [Theory]
    [InlineData("ctd-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc put(dst: uniq/(Option<ref/i32 during a>), src: ref/i32 during b) -> ()\n    origin b outlives a\n    dst@follow = .Some(src)\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32, q0: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    var t = g4(.None)\n    var ku: Option<D{u}> = .None\n    let e0: Option<ref/(ref/i32 during z) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during u.s) during t> = .None\n    let e2: Option<ref/(ref/i32 during x.s) during (t and y)> = .None\n    let d = func [h@move] (w: ref/i32 during z) -> ref/i32 during t => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ctd-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc put(dst: uniq/(Option<ref/i32 during a>), src: ref/i32 during b) -> ()\n    origin b outlives a\n    dst@follow = .Some(src)\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32, q0: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    var t = g4(.None)\n    var ku: Option<D{u}> = .None\n    let e0: Option<ref/(ref/i32 during z) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during u.s) during t> = .None\n    let e2: Option<ref/(ref/i32 during x.s) during (t and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during t => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during t => w")]
    [InlineData("ft1-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc put(dst: uniq/(Option<ref/i32 during a>), src: ref/i32 during b) -> ()\n    origin b outlives a\n    dst@follow = .Some(src)\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32, q0: ref/i32) -> i32\n    var t = g4(.None)\n    let e1: Option<ref/(ref/i32 during z) during t> = .None\n    let d = func [t] (w: ref/i32 during z) -> ref/i32 during t => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ft1-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc put(dst: uniq/(Option<ref/i32 during a>), src: ref/i32 during b) -> ()\n    origin b outlives a\n    dst@follow = .Some(src)\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32, q0: ref/i32) -> i32\n    var t = g4(.None)\n    let e1: Option<ref/(ref/i32 during z) during t> = .None\n    let d = func [t] (w: ref/i32 during a1) -> ref/i32 during t => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let d = func [t] (w: ref/i32 during a1) -> ref/i32 during t => w")]
    [InlineData("ft7-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc put(dst: uniq/(Option<ref/i32 during a>), src: ref/i32 during b) -> ()\n    origin b outlives a\n    dst@follow = .Some(src)\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32, q0: ref/i32) -> i32\n    var t = g4(.None)\n    t = y\n    let d = func [t] (w: ref/i32 during y) -> ref/i32 during t => w\n    return 0\npublic func main() => ()\n", "")]
    public void ACarriedRegionOverACallWithoutASourceIsReadAsRecorded(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.6.5, 15.1.6 (PLAN G922 tms; labels from SPEC before the runs, probes\tms-rev1, review-tms-rev1 and tms-impl): each Borrow
    // anchored in a local or parameter root, a constructor's or destructor's `self` among them, has its own finite Origin, a match
    // Subject's implicit one too, so a Closure relating two such Borrows' carried regions relates two fixed Origins: Unknown at C's `x`
    // (class 1, accepted before) for two Borrows of one local, of its parts or of one part, either way round, exclusive ones, in a loop, of
    // a generic local or a parameter, of an owned receiver (in2, dr2, wrecv and the one-Field forms), two Subjects (tms) or one beside a
    // written Borrow (wmix), and a Borrow beside a capture entry of its Place (rent, wrentr). Valid: a construction over two such captured
    // Borrows, whose clause `a outlives b` bounds its own `b` to the meet of both, which leaves nowhere (cl2, SPEC 15.6.4 step 3; PLAN G966
    // supersedes ruling G922-37, which read the argument's Origin as the slot's), one Borrow reached twice (rloopv, rgenv, rparv, in2v, dr2v), the referent of a reference (rgenf) or of the receiver (sti), the environment
    // (om1s), `static` (stlv), one meet in either order (wmeet), `during self`, the receiver's one atom (win2d), and a comparison reading
    // a parameter or a local through beside, or as, a Borrow of it (rrp, rrl, rrs; ruling G922-19: the atoms stay apart). Pinned at their records:
    // inw, drw, the static rows (sfm, sfl) and a mutable static's `storage` (stv, stv32, stv1). Two environment bindings' Borrows under a
    // borrowed receiver are both its receiver Origin (om1sd, valid; PLAN G922 envr, class 2).
    [Theory]
    [InlineData("tml", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t@ref\n    let b = t@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("ml7", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t.0@ref\n    let b = t.1@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("tms", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    match t\n        (let a, _)\n            match t\n                (_, let b)\n                    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n                    return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("cl2", "struct S {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n\nfunc m() -> i32\n    let k = 1\n    let a = k@ref\n    let b = k@ref\n    let g = func [a, b] () -> i32\n        let p = S.init(a, b)\n        return 0\n    return g()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rparts", "func outer(p: ref/i64) -> i32\n    let t = (p, (p, p))\n    let a = t.1.0@ref\n    let b = t.1.1@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("runiq", "func outer(p: ref/i64) -> i32\n    var t = (p, p)\n    let a = t.0@uniq\n    let b = t.1@uniq\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("rloop", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t@ref\n    var i: i32 = 0\n    while i < 2\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        i += 1\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("rloopm", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var prev = t@ref\n    var i: i32 = 0\n    while i < 2\n        let cur = t@ref\n        let g = func [prev, cur] (x: ref/(ref/i64, ref/i64) during prev) -> ref/(ref/i64, ref/i64) during cur => x\n        prev = cur\n        i += 1\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [prev, cur] (x: ref/(ref/i64, ref/i64) during prev) -> ref/(ref/i64, ref/i64) during cur => x")]
    [InlineData("rgen", "func outer<T>(u: T) -> i32\n    let a = u@ref\n    let b = u@ref\n    let g = func [a, b] (x: ref/T during a) -> ref/T during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/T during a) -> ref/T during b => x")]
    [InlineData("rpar", "func outer(u: (ref/i64 during e, ref/i64 during e)) -> i32\n    let a = u@ref\n    let b = u@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("in2", "struct S\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n        let a = self.m@ref\n        let b = self.n@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("dr2", "struct D\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n    drop\n        let a = self.m@ref\n        let b = self.n@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("rent", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t@ref\n    let h = func [t@ref, a] () -> i32\n        let g = func [a, t] (x: ref/(ref/i64, ref/i64) during a) -> ref/(ref/i64, ref/i64) during t => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, t] (x: ref/(ref/i64, ref/i64) during a) -> ref/(ref/i64, ref/i64) during t => x")]
    [InlineData("wsame", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t.0@ref\n    let b = t.0@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wdeep", "func outer(p: ref/i64) -> i32\n    let t = ((p, p), (p, p))\n    let a = t.0.1@ref\n    let b = t.1.0@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wrev", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t.0@ref\n    let b = t.1@ref\n    let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during a => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during a => x")]
    [InlineData("wuniqr", "func outer(p: ref/i64) -> i32\n    var t = (p, p)\n    let a = t.0@uniq\n    let b = t.1@uniq\n    let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during a => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during a => x")]
    [InlineData("wuniqd", "func outer(p: ref/i64) -> i32\n    var t = ((p, p), (p, p))\n    let a = t.0.0@uniq\n    let b = t.1.1@uniq\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wloop2", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var i: i32 = 0\n    while i < 2\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/(ref/i64, ref/i64) during a) -> ref/(ref/i64, ref/i64) during b => x\n        i += 1\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/(ref/i64, ref/i64) during a) -> ref/(ref/i64, ref/i64) during b => x")]
    [InlineData("wmix", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t.0@ref\n    match t\n        (let b, _)\n            let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n            return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wpars", "func outer(p: ref/i64, q: i64) -> i32\n    let a = q@ref\n    let b = q@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wgenp", "func outer<T>(u: (T, T)) -> i32\n    let a = u.0@ref\n    let b = u.1@ref\n    let g = func [a, b] (x: ref/T during a) -> ref/T during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/T during a) -> ref/T during b => x")]
    [InlineData("wrecv", "struct S\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n    func take(self: Self) -> i32\n        let a = self.m@ref\n        let b = self.n@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("win2s", "struct S\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n        let a = self.m@ref\n        let b = self.m@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wdr2s", "struct S\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n    drop\n        let a = self.n@ref\n        let b = self.n@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wrentr", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let a = t@ref\n    let h = func [t@ref, a] () -> i32\n        let g = func [a, t] (x: ref/(ref/i64, ref/i64) during t) -> ref/(ref/i64, ref/i64) during a => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, t] (x: ref/(ref/i64, ref/i64) during t) -> ref/(ref/i64, ref/i64) during a => x")]
    [InlineData("rloopv", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var prev = t@ref\n    var i: i32 = 0\n    while i < 2\n        let cur = t@ref\n        let g = func [prev, cur] (x: ref/(ref/i64, ref/i64) during cur) -> ref/(ref/i64, ref/i64) during prev => x\n        prev = cur\n        i += 1\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rgenv", "func outer<T>(u: T) -> i32\n    let a = u@ref\n    let b = a\n    let g = func [a, b] (x: ref/T during a) -> ref/T during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rgenf", "func outer<T>(u: ref/(T, T)) -> i32\n    let a = u@follow@ref\n    let b = u@follow@ref\n    let g = func [a, b] (x: ref/(T, T) during a) -> ref/(T, T) during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rparv", "func outer(u: (ref/i64 during e, ref/i64 during e)) -> i32\n    let a = u@ref\n    let b = a\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("in2v", "struct S\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n        let a = self.m@ref\n        let b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("dr2v", "struct D\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n    drop\n        let a = self.m@ref\n        let b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("stlv", "group Api\n    public let item: i64 = 0\n        get() -> i64\n            let a: ref/i64 during static = storage@ref\n            let b: ref/i64 during static = storage@ref\n            let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n            return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("sti", "struct Box\n    public var item: i64 = 0\n        get() -> i64\n            let a = storage@ref\n            let b = storage@ref\n            let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n            return 0\n        set(value: i64) -> () => storage = value\n    public init() => ()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("om1s", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("wmeet", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let x = t@ref\n    let y = t@ref\n    var u = x\n    u = y\n    var v = y\n    v = x\n    let g = func [u, v] (z: ref/(ref/i64, ref/i64) during u) -> ref/(ref/i64, ref/i64) during v => z\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("win2d", "struct S\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n        let a: ref/i64 during self = self.m@ref\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rrp", "func f(r: ref/i64) -> bool => r == r@ref@follow\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rrl", "func f(p: ref/i64) -> bool\n    let r = p\n    return r == r@ref@follow\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rrs", "func f(r: ref/i64, s: i64) -> bool => r == s\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("om1sd", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let a = t@ref\n        let b = s@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("inw", "struct S\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n        let a = self@ref\n        let b = self@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\nConsole.writeLine(\"ok\")\n", "InvalidAssignment_Kd: let a = self@ref | InvalidAssignment_Kd: let b = self@ref")]
    [InlineData("drw", "struct D\n    var m: i64\n    var n: i64\n    init(v: i64)\n        self.m = v\n        self.n = v\n    drop\n        let a = self@ref\n        let b = self@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\nConsole.writeLine(\"ok\")\n", "InvalidCaptureBinding_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("sfm", "group G\n    public var m: i64 = 0\nfunc outer() -> i32\n    let a = G.m@ref\n    let b = G.m@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "Unsupported_Kd: public var m: i64 = 0 | Unsupported_Kd: let a = G.m@ref | Unsupported_Kd: let b = G.m@ref")]
    [InlineData("sfl", "group G\n    public let c: i64 = 0\nfunc outer() -> i32\n    let a = G.c@ref\n    let b = G.c@ref\n    let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "Unsupported_Kd: let a = G.c@ref | Unsupported_Kd: let b = G.c@ref")]
    [InlineData("stv", "group Api\n    public var item: i64 = 0\n        get() -> i64\n            let a = storage@ref\n            let b = storage@ref\n            let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n            return 0\n        set(value: i64) -> () => storage = value\nConsole.writeLine(\"ok\")\n", "Unsupported_Kd: public var item: i64 = 0")]
    [InlineData("stv32", "group Api\n    public var item: i32 = 0\n        get() -> i32\n            let a = storage@ref\n            let b = storage@ref\n            let g = func [a, b] (x: ref/i32 during a) -> ref/i32 during b => x\n            return 0\n        set(value: i32) -> () => storage = value\nConsole.writeLine(\"ok\")\n", "Unsupported_Kd: public var item: i32 = 0")]
    [InlineData("stv1", "group Api\n    public var item: i32 = 0\n        get() -> i32\n            let c = storage@ref\n            let f = func [c] () -> i32 => c@follow\n            return f()\n        set(value: i32) -> () => storage = value\nConsole.writeLine(\"ok\")\n", "Unsupported_Kd: public var item: i32 = 0")]
    public void EachBorrowOfALocalOrParameterRootHasItsOwnOrigin(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15:914, 05:96, 15:913 (PLAN G1526 P2a; labels from SPEC b3ed3d884 before the runs, temp\g1526): a raw Borrow's anchor
    // outlives every Origin only in the body that forms it. A Closure body that carries it reads it as a fixed Origin with no premise
    // (no pointer on its path states an Origin), so the carried relation is Unknown (class 1, accepted
    // before): the anchor beside a later `static` bound (pd2), alone (rws), and a `var` an assignment bounds by an anchor beside `a` (rwm),
    // beside `static` (rwm-s) or by `a` beside a parameter's Origin (rwm-q; G1526-20: an assignment's fit is the row). Valid: the anchor's
    // own body (ow1), no anchor (t5; t10 keeps the located Unsupported_Kd of a group Field's Borrow, on which the Closure header's
    // `during v` rests, PLAN G2165), and one atom at both ends (rw1, rwl, rwlb, rwlb-c, rwc, sv1, sv2). A pointer stating `static` (rw2s, carried
    // twice in rw2s2; rw2, one atom at both ends) or a parameter's Origin (rw2q) is I from raw C C1b-2b (S1-h44: a raw layer states no
    // Origin but the owning mark): one InvalidOriginBinding_Kd at the layer, the Closure's resting on it in rw2 dependent (SPEC 23.1.2).
    // A Borrow past a stored borrow lies within the borrow's Origin, with no Origin stated on the pointer, so `b` reads as `a` (SPEC
    // 15.6.3, 15.6.5; G1526-27, labels before the runs, temp\g1526-p2a-ra): a Tuple element's (rwsb-t) as a Member step's (rwsb), an
    // ordinary reborrow and no anchor (PLAN G672). Its region's candidate in f is that Origin y, so a value held during it must outlive y
    // at its own fit, once (PLAN G2167, class 1 with a native leak, accepted on dev d5a10082a and on 233ebbf2f): u1 (w-nann-i, through a
    // `var` w-nvar-i, beside an unrelated Origin w-nw-i), proven by a premise in the V twins; a raw anchor's region has no candidate, so
    // f owes nothing and the carrying body has no premise (w0-nann-i, rejected at k alone;
    // artifacts/units/g2163/ns-call-attack/labels.md). The head attack's routes, each accepted on
    // d5a10082a and I (artifacts/units/g2164/head-attack/labels.md; hr-late by M's ruling 3: `hold = u1` into `during U` needs `u1
    // outlives y` whatever the order): Closures nested twice (hd-cap, hd-cap-re, hd-k0), an alias (hl-alias), and a `during u` value
    // through a call, a `var`, a meet, a Field, a dereference and a later assignment (hr-*). The owner's O-770 (B2): the anchor takes no
    // candidate from its referent Type's well-formedness, a declaration-time bound included (wfraw, and with a later use's bound
    // wfraw-later, I); stating the outer Borrow's Origin carries it (wfraw-ow-v; artifacts/units/g2164/labels.md).
    [Theory]
    [InlineData("pd2", "func f(p: raw/i64, s: ref/i64 during static) -> i64\n    unsafe\n        let a = (*p)@ref\n        let h: ref/i64 during a = s\n        let g = func [a] () -> ref/i64 during static => a\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a] () -> ref/i64 during static => a")]
    [InlineData("rws", "func f(p: raw/i64) -> i64\n    unsafe\n        let a = (*p)@ref\n        let g = func [a] () -> ref/i64 during static => a\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a] () -> ref/i64 during static => a")]
    [InlineData("rwm", "func f(p: raw/i64) -> i64\n    unsafe\n        let a = (*p)@ref\n        var b = a\n        b = (*p)@ref\n        let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during a => x\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during a => x")]
    [InlineData("rwm-s", "func f(p: raw/i64, s: ref/i64 during static) -> i64\n    unsafe\n        let a = (*p)@ref\n        var b = s\n        b = (*p)@ref\n        let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during static => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rwm-q", "func f(p: raw/i64, q: ref/i64) -> i64\n    unsafe\n        let a = (*p)@ref\n        var b = q\n        b = a\n        let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during q => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rw2s", "func f(p: raw/i64 during static) -> i64\n    unsafe\n        let a = (*p)@ref\n        let g = func [a] () -> ref/i64 during static => a\n    return 0\nConsole.writeLine(\"ok\")\n", "InvalidOriginBinding_Kd: func f(p: raw/i64 during static) -> i64")]
    [InlineData("rw2s2", "func f(p: raw/i64 during static) -> i64\n    unsafe\n        let a = (*p)@ref\n        let g = func [a] () -> i64\n            let h = func [a] () -> ref/i64 during static => a\n            return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "InvalidOriginBinding_Kd: func f(p: raw/i64 during static) -> i64")]
    [InlineData("rw2q", "func f(x: ref/i64, p: raw/i64 during x) -> i64\n    unsafe\n        let a = (*p)@ref\n        let g = func [a] () -> ref/i64 during x => a\n    return 0\nConsole.writeLine(\"ok\")\n", "InvalidOriginBinding_Kd: func f(x: ref/i64, p: raw/i64 during x) -> i64")]
    [InlineData("rwsb", "struct Y\n    public let x: i64\n    public init(x: i64) => self.x = x\nstruct X {s}\n    public let r: ref/Y during s\n    public init(r: ref/Y during s) => self.r = r\nfunc f(p: raw/(X during a)) -> i64\n    unsafe\n        let b = (*p).r.x@ref\n        let g = func [b] () -> ref/i64 during a => b\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rwsb-t", "struct X {s}\n    public let r: ref/(i64, i64) during s\n    public init(r: ref/(i64, i64) during s) => self.r = r\nfunc f(p: raw/(X during a)) -> i64\n    unsafe\n        let b = (*p).r.0@ref\n        let g = func [b] () -> ref/i64 during a => b\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("ow1", "func f(p: raw/i64, x: ref/i64) -> ref/i64 during x\n    unsafe\n        var v = (*p)@ref\n        return v\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("t5", "group Api\n    public let item: i64 = 0\n        get() -> i64\n            let b = storage@ref\n            let a = b\n            let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n            return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("t10", "group Api\n    public let item: i64 = 0\nfunc f(p: ref/i64) -> i64\n    var v = Api.item@ref\n    let a = v\n    v = p\n    let g = func [a, v] (x: ref/i64 during v) -> ref/i64 during a => x\n    return 0\nConsole.writeLine(\"ok\")\n", "Unsupported_Kd: var v = Api.item@ref")]
    [InlineData("rw1", "func f(p: raw/i64) -> i64\n    unsafe\n        let a = (*p)@ref\n        let b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rw2", "func f(p: raw/i64 during static) -> i64\n    unsafe\n        let a = (*p)@ref\n        let b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "InvalidOriginBinding_Kd: func f(p: raw/i64 during static) -> i64")]
    [InlineData("rwl", "func f(p: raw/i64) -> i64\n    unsafe\n        let a = (*p)@ref\n        var b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rwlb", "func f(p: raw/i64) -> i64\n    unsafe\n        var v = (*p)@ref\n        let a = v\n        var b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rwlb-c", "func f(p: raw/i64, s: ref/i64 during static) -> i64\n    unsafe\n        var v = (*p)@ref\n        v = s\n        let a = v\n        var b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rwc", "func f(p: raw/i64) -> i64\n    unsafe\n        let a = (*p)@ref\n        let c: ref/i64 during a = a\n        let g = func [a, c] (x: ref/i64 during a) -> ref/i64 during c => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("sv1", "func f(p: raw/i64, s: ref/i64 during static) -> i64\n    unsafe\n        var v = (*p)@ref\n        let a = v\n        v = s\n        let g = func [a, v] (x: ref/i64 during v) -> ref/i64 during a => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("sv2", "func f(p: raw/i64) -> i64\n    unsafe\n        let r = (*p)@ref\n        let q = r@follow@raw\n        let a = (*q)@ref\n        let b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("w-nann-i", "struct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = u1\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = u1")]
    [InlineData("w-nann-v", "struct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    origin u1 outlives y\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = u1\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("w-nvar-i", "struct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        var r: ref/i32 during u = u1\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: var r: ref/i32 during u = u1")]
    [InlineData("w-nvar-v", "struct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    origin u1 outlives y\n    unsafe\n        let u = (*p).r.0@ref\n        var r: ref/i32 during u = u1\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("w-nw-i", "struct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, w: ref/i32, y: ref/i32, p: raw/(X during w)) -> ref/i32 during y\n    origin w outlives y\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = u1\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = u1")]
    [InlineData("w-nw-v", "struct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, w: ref/i32, y: ref/i32, p: raw/(X during w)) -> ref/i32 during y\n    origin w outlives y\n    origin u1 outlives w\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = u1\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("w0-nann-i", "func f(u1: ref/i32, y: ref/i32, p: raw/i32) -> ref/i32 during y\n    unsafe\n        let u = (*p)@ref\n        let r: ref/i32 during u = u1\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let k = func [r] () -> ref/i32 during y => r")]
    [InlineData("hd-cap-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = u1\n        let k1 = func [r] () -> ref/i32 during y\n            let k2 = func [r] () -> ref/i32 during y => r\n            return k2()\n        return k1()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = u1")]
    [InlineData("hd-cap-re-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = u1\n        let k1 = func [r] () -> ref/i32 during y\n            let k2 = func [r] () -> ref/i32 during y => r\n            return k2()\n        return k1()\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    var s: i32 = 7\n    let d1 = f(s@ref, one@ref, pp)\n    s = 3\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"reas7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = u1")]
    [InlineData("hd-k0-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = u1\n        let k0 = func [r] () -> ref/i32 during u => r\n        let k = func [k0] () -> ref/i32 during y => k0()\n        return k()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = u1")]
    [InlineData("hl-alias-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let r0: ref/i32 during u = u1\n        let r = r0\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r0: ref/i32 during u = u1")]
    [InlineData("hr-call-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc choose(a: ref/i32 during p, b: ref/i32 during p) -> ref/i32 during p => a\nstruct Bx {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\nfunc run(c: () -> ref/i32 during t) -> ref/i32 during t => c()\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = g4(.Some(u1))\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = g4(.Some(u1))")]
    [InlineData("hr-var-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc choose(a: ref/i32 during p, b: ref/i32 during p) -> ref/i32 during p => a\nstruct Bx {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\nfunc run(c: () -> ref/i32 during t) -> ref/i32 during t => c()\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        var t = u1\n        let r: ref/i32 during u = t\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = t")]
    [InlineData("hr-meet-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc choose(a: ref/i32 during p, b: ref/i32 during p) -> ref/i32 during p => a\nstruct Bx {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\nfunc run(c: () -> ref/i32 during t) -> ref/i32 during t => c()\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let r: ref/i32 during u = choose(u1, y)\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = choose(u1, y)")]
    [InlineData("hr-field-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc choose(a: ref/i32 during p, b: ref/i32 during p) -> ref/i32 during p => a\nstruct Bx {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\nfunc run(c: () -> ref/i32 during t) -> ref/i32 during t => c()\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let b = Bx.init(u1)\n        let r: ref/i32 during u = b.v\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = b.v")]
    [InlineData("hr-deref-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc choose(a: ref/i32 during p, b: ref/i32 during p) -> ref/i32 during p => a\nstruct Bx {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\nfunc run(c: () -> ref/i32 during t) -> ref/i32 during t => c()\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        let uu = u1@ref\n        let r: ref/i32 during u = uu@follow\n        let k = func [r] () -> ref/i32 during y => r\n        return k()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: let r: ref/i32 during u = uu@follow")]
    [InlineData("hr-late-i", "func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x\n        .Some(let r) => r\n        .None => $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc choose(a: ref/i32 during p, b: ref/i32 during p) -> ref/i32 during p => a\nstruct Bx {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\nfunc run(c: () -> ref/i32 during t) -> ref/i32 during t => c()\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> ref/i32 during y\n    unsafe\n        let u = (*p).r.0@ref\n        var hold: ref/i32 during u = u\n        let k = func [hold] () -> ref/i32 during y => hold\n        hold = u1\n        return k()\nfunc outer(w: ref/i32, pp: raw/(X during w)) -> ref/i32 during w\n    let short: i32 = 7\n    return f(short@ref, w, pp)\npublic func main()\n    let one: i32 = 1\n    let pair: (i32, i32) = (5, 6)\n    let xx = X.init(pair@ref)\n    let pp = xx@raw\n    let d1 = outer(one@ref, pp)\n    let x1: i32 = clobber(11)\n    Console.writeLine(\"local7 \\(d1@follow) \\(x1)\")\n", "UnprovenOriginRelation_Kd: hold = u1")]
    [InlineData("wfraw", "func declBound(w: ref/i32, u1: ref/i32, p: raw/(ref/i32 during u1)) -> i32\n    origin u1 outlives w\n    unsafe\n        let u = (*p)@ref\n        let g = func [u] () -> ref/(ref/i32 during u1) during w\n            return u\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: return u")]
    [InlineData("wfraw-later", "func declLater(w: ref/i32, u1: ref/i32, u2: ref/i32, p: raw/(ref/i32 during u1)) -> i32\n    origin u1 outlives w\n    unsafe\n        let u = (*p)@ref\n        let b: Option<ref/(ref/i32 during u2) during u> = .None\n        let g = func [u] () -> ref/(ref/i32 during u1) during w\n            return u\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: return u")]
    [InlineData("wfraw-ow-v", "func declBoundW(w: ref/i32, u1: ref/i32, p: raw/(ref/i32 during u1)) -> i32\n    origin u1 outlives w\n    unsafe\n        let u: ref/(ref/i32 during u1) during w = (*p)@ref\n        let g = func [u] () -> ref/(ref/i32 during u1) during w\n            return u\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    public void ACarriedRawBorrowIsAFixedAnchorOrAStoredBorrowsOrigin(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15:442, 15:913-914, 23.1 (PLAN G1526 P2a, ruling G1526-20; label from SPEC b3ed3d884 before the runs, temp\g1526\rwm-st):
    // rwm's `b` fitted to `static` is rejected either way, since neither anchor outlives `static`; an assignment's anchor bounds `b` as an
    // initializer's does, so `x` has a record for each raw Borrow, each relating its Borrow as the origin (before P2a's fit rule: the
    // first alone).
    [Fact]
    public void AnAssignedAnchorIsAnOriginOfTheCarriedVariablesRecord()
    {
        const string Source = "func f(p: raw/i64) -> i64\n    unsafe\n        let a = (*p)@ref\n        var b = a\n        b = (*p)@ref\n        let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during static => x\n    return 0\nConsole.writeLine(\"ok\")\n";
        var records = DiagnosticCorpus.Check(Source).Diagnostics.Select(static x => $"{x.Code} {At(x.Span)} <- {string.Join(", ", (x.Related ?? []).Select(static r => $"{r.Role} {At(r.Span)}"))}");
        Assert.Equal($"{Unproven} 6:79 <- origin 3:17 | {Unproven} 6:79 <- origin 5:13", string.Join(" | ", records));

        static string At(SourceSpan? span)
        {
            if (span is not { } at)
            {
                return "?";
            }

            var line = Source.AsSpan(0, at.Start).Count('\n') + 1;
            return $"{line}:{at.Start - Source.LastIndexOf('\n', at.Start - 1)}";
        }
    }

    // SPEC 3.6, 7.7.3, 15.6.5, 15.8.2 (PLAN G922 envr Revision 2; DECISIONS BU-17's pattern; labels from SPEC before the runs,
    // design-envr-r2 and review-envr-r2): a Closure literal's own temporary is a Place of the body that evaluates it, apart from its
    // call receiver ρ, so a Borrow of the literal, a literal argument's implicit Borrow and a Shared call's receiver Borrow are
    // body-local. Unsatisfied where such a Borrow reaches the returned value, directly, through a projection's result (rc3, rc4, rc3s;
    // a Tuple temporary alike, rc3t), from a named Closure (rcl), in a nested body (rcn, rcns, nt), through one shared Origin (ar1) or
    // into `during static` (st2, where the environment holds no Origin; st1 beside its `p`'s Unproven record, ruling G922-42's N2); a
    // Loan conflict where it outlives the statement (rck, and rcse and nt beside their Unsatisfied records; G922-42 as amended). Valid
    // when the result does not depend on it (rcc) or it ends within the statement (rcsw, rcsi, sh1, cs1).
    [Theory]
    [InlineData("rc3", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> ref/i64 during p\n    let s = (p, p)\n    return proj((func [s@move] () => s@move)@ref, p)\n\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: return proj((func [s@move] () => s@move)@ref, p)")]
    [InlineData("rc4", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> ref/i64 during p\n    let s = (p, p)\n    return proj(func [s@move] () => s@move, p)\n\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: return proj(func [s@move] () => s@move, p)")]
    [InlineData("rc3s", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> ref/i64 during p\n    let s = (p, p)\n    return proj((func [s@move] () => 0)@ref, p)\n\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: return proj((func [s@move] () => 0)@ref, p)")]
    [InlineData("rc3t", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> ref/i64 during p\n    let s = (p, p)\n    return proj((s, 0)@ref, p)\n\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: return proj((s, 0)@ref, p)")]
    [InlineData("rcc", "func outer(p: ref/i64) -> ref/i64 during p\n    let s = (p, p)\n    let t = (func [s@move] () => s@move)()\n    return t.0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rcl", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> ref/i64 during p\n    let s = (p, p)\n    let k = func [s@move] () => s@move\n    return proj(k@ref, p)\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: return proj(k@ref, p)")]
    [InlineData("rcsw", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc use(x: ref/i64) -> i32\n    return 0\n\nfunc outer(p: ref/i64) -> i32\n    let s = (p, p)\n    return use(proj((func [s] () => 0)@ref, p))\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rcn", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> i32\n    let s = (p, p)\n    let h = func [s@move, p] () => proj((func [s@move] () => s@move)@ref, p)\n    return 0\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: let h = func [s@move, p] () => proj((func [s@move] () => s@move)@ref, p)")]
    [InlineData("rcns", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> i32\n    let s = (p, p)\n    let h = func [s@move, p] () => proj((func [p] () => 0)@ref, p)\n    return 0\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: let h = func [s@move, p] () => proj((func [p] () => 0)@ref, p)")]
    [InlineData("rcse", "func outer(p: ref/i64) -> ref/i64 during p\n    let s: i64 = 1\n    return (func [s] () => s@ref)()\nConsole.writeLine(\"ok\")\n", "ComparisonLoanConflict_Kd: return (func [s] () => s@ref)() | UnsatisfiedOriginRelation_Kd: return (func [s] () => s@ref)()")]
    [InlineData("rcsi", "func use(x: ref/i64) -> i32\n    return 0\n\nfunc outer(p: ref/i64) -> i32\n    let s: i64 = 1\n    return use((func [s] () => s@ref)())\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("rck", "func outer(p: ref/i64) -> i32\n    let r = (func [p] () => 0)@ref\n    return r()\nConsole.writeLine(\"ok\")\n", "ComparisonLoanConflict_Kd: let r = (func [p] () => 0)@ref")]
    [InlineData("ar1", "func same<T>(x: ref/T during a, y: ref/i64 during a) -> ref/i64 during a\n    return y\n\nfunc outer(p: ref/i64) -> ref/i64 during p\n    let s = (p, p)\n    return same(func [s@move] () => s@move, p)\n\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: return same(func [s@move] () => s@move, p)")]
    [InlineData("st1", "func keep<T>(x: ref/T during static) -> i32\n    return 0\n\nfunc outer(p: ref/i64) -> i32\n    let s = (p, p)\n    return keep(func [s@move] () => s@move)\n\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: return keep(func [s@move] () => s@move) | UnsatisfiedOriginRelation_Kd: return keep(func [s@move] () => s@move)")]
    [InlineData("st2", "func keep<T>(x: ref/T during static) -> i32\n    return 0\n\nfunc outer() -> i32\n    let s = (1, 2)\n    return keep(func [s@move] () => s@move)\n\nConsole.writeLine(\"ok\")\n", "UnsatisfiedOriginRelation_Kd: return keep(func [s@move] () => s@move)")]
    [InlineData("nt", "func outer(p: ref/i64) -> i32\n    let s = (p, p)\n    let h = func [s@move] () => (func [s@move] () => s@move)@ref\n    return 0\n\nConsole.writeLine(\"ok\")\n", "ComparisonLoanConflict_Kd: let h = func [s@move] () => (func [s@move] () => s@move)@ref | UnsatisfiedOriginRelation_Kd: let h = func [s@move] () => (func [s@move] () => s@move)@ref")]
    [InlineData("sh1", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> i64\n    let s = (p, p)\n    return proj((func [s@ref] () => 0)@ref, p)@follow\n\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("cs1", "func proj<T>(x: ref/T, y: ref/i64) -> ref/i64 during x\n    origin y outlives x\n    return y\n\nfunc outer(p: ref/i64) -> i64\n    let s = (p, p)\n    return proj((func [s@move] () => s@move)@ref, p)@follow\n\nConsole.writeLine(\"ok\")\n", "")]
    public void AClosureLiteralsTemporaryIsAPlaceOfItsEvaluatingBody(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.8.2, 15.6.5 (PLAN G922 envr; DECISIONS R4-M126 P5; labels from SPEC before the runs, probes\envr, review-envr,
    // review-tms-rev1 and rhoc): a Borrow of an environment binding, a capture entry's of a Capture source among them, has its own
    // finite Origin, which reads as its Closure's receiver Origin ρ under a borrowed receiver and as itself under `owner/Self`, ρ there
    // static, wherever the classified Closure's atoms are read (the receiver resolution's Closure row, after SuppliedAtUse; DECISIONS
    // R4-M133), a body region's value or candidate included (RegionValue). Unproven at g's `x` (class 1, accepted before) where two
    // such Borrows stay apart (om1c, envn2, envf2, envm1, envm2, wcons, cidx, cvar, clate, cap2c, capmx, edsamec, wcw, wci, wcc), a
    // capture entry of a local source too (cap2l, capml); valid (class 2, Unproven before) where they meet at ρ (om1ed, envu2, sd3,
    // sdf, edu, edf, and om1sd above). The guards keep their records: invalid om1cd, envu3, sd3c, sdfc, educ, edfc, sdur, wcapl,
    // wcapl2; valid the others.
    [Theory]
    [InlineData("om1c", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("envn2", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let i = func [t@move, s@move] () -> i32\n            let a = t@ref\n            let b = t@ref\n            let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n            let z = s@move\n            return 0\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("envf2", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let a = t.0@ref\n        let b = t.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("envm1", "func outer(p: ref/i64, c: bool) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move, c] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        if c\n            let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("envm2", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let q = func [s@move] () -> i32 => 0\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("om1cd", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let w = (p, p)\n    let h = func [t@move, s@move, w@move] () -> i32\n        let a = t@ref\n        let b = s@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = w@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("envu3", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let w = (p, p)\n    let h = func [var t@move, var s@move, w@move] () -> i32\n        let a = t@uniq\n        let b = s@uniq\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = w@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("envn1", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let i = func [t@move] () -> i32\n            let a = t@ref\n            let b = t@ref\n            let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n            return 0\n        return i()\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("envu1", "func outer(p: ref/i64) -> i32\n    var v: i64 = 1\n    let u = v@uniq\n    let s = (p, p)\n    let h = func [u, s@move] () -> i32\n        let a = u@follow@ref\n        let b = u@follow@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("envf1", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let a = t.0@ref\n        let b = t.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("envf3", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let a = t.0@follow@ref\n        let b = t.1@follow@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("envm3", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let w: Array<i32> = [1, 2]\n        let y = w@move\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("om1ed", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let k: i32 = 0\n    let h = func [t@move, s@move, var k] () -> i32\n        let a = t@ref\n        let b = s@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        k += 1\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("envu2", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [var t@move, var s@move] () -> i32\n        let a = t@uniq\n        let b = s@uniq\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("cidx", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let a = t@ref\n        let b = t.0@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("cvar", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [var t@move, s@move] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("clate", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = t@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("cap2c", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let i1 = func [t@ref] () => t\n        let i2 = func [t@ref] () => t\n        let a = i1()\n        let b = i2()\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("capmx", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let i2 = func [t@ref] () => t\n        let a = t@ref\n        let b = i2()\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("edsamec", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let k: i32 = 0\n    let h = func [t@move, s@move, var k] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        k += 1\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wcw", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var x: i64 = 1\n    let u = x@uniq\n    let h = func [t, u@move] () -> i32\n        let a = t.0@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let w = u@move\n        return 0\n    return h@move()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wci", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var x: i64 = 1\n    let u = x@uniq\n    let h = func [t, u@move] () -> i32\n        let a = t.0@ref\n        let b = t.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let q = func [u@move] () -> i32 => 0\n        return 0\n    return h@move()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wcc", "func outer(p: ref/i64, c: bool) -> i32\n    let t = (p, p)\n    var x: i64 = 1\n    let u = x@uniq\n    let h = func [t, u@move, c] () -> i32\n        let a = t.0@ref\n        let b = t.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        if c\n            let w = u@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("sd3c", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let w = (p, p)\n    let r = (p, p)\n    let h = func [t@move, s@move, r@move, w@move] () -> i32\n        let a = t@ref\n        let b = s@ref\n        let d = r@ref\n        let g = func [a, b, d] (x: ref/i64 during a, y: ref/i64 during d) -> ref/i64 during b => x\n        let z = w@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b, d] (x: ref/i64 during a, y: ref/i64 during d) -> ref/i64 during b => x")]
    [InlineData("sdfc", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let w = (p, p)\n    let h = func [t@move, s@move, w@move] () -> i32\n        let a = t.0@ref\n        let b = s.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = w@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("educ", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let w = (p, p)\n    var v: i64 = 1\n    let r = v@uniq\n    let h = func [t@move, s@move, r, w@move] () -> i32\n        let a = t@ref\n        let b = s@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        r@follow += 1\n        let z = w@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("edfc", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let w = (p, p)\n    let k: i32 = 0\n    let h = func [t@move, s@move, w@move, var k] () -> i32\n        let a = t.0@ref\n        let b = s.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        k += 1\n        let z = w@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("sdur", "func outer(p: ref/i64) -> i32\n    let u = p\n    let t = (p, p)\n    let h = func [u, t@move] () -> i32\n        let a = u@follow@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during a => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during b) -> ref/i64 during a => x")]
    [InlineData("cidxv", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let a = t@ref\n        let b = t.0@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("cvarv", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let k: i32 = 0\n    let h = func [var t@move, var k] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        k += 1\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("clatev", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let a = t@ref\n        let b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = t@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("cap2s", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let i1 = func [t@ref] () => t\n        let i2 = func [t@ref] () => t\n        let a = i1()\n        let b = i2()\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("capmxv", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move] () -> i32\n        let i2 = func [t@ref] () => t\n        let a = t@ref\n        let b = i2()\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("sd3", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let r = (p, p)\n    let h = func [t@move, s@move, r@move] () -> i32\n        let a = t@ref\n        let b = s@ref\n        let d = r@ref\n        let g = func [a, b, d] (x: ref/i64 during a, y: ref/i64 during d) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("sdf", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let h = func [t@move, s@move] () -> i32\n        let a = t.0@ref\n        let b = s.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("sdu", "func outer(p: ref/i64) -> i32\n    let u = p\n    let t = (p, p)\n    let h = func [u, t@move] () -> i32\n        let a = u@follow@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("edu", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    var v: i64 = 1\n    let r = v@uniq\n    let h = func [t@move, s@move, r] () -> i32\n        let a = t@ref\n        let b = s@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        r@follow += 1\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("edsame", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let k: i32 = 0\n    let h = func [t@move, var k] () -> i32\n        let a = t@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        k += 1\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("edf", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let s = (p, p)\n    let k: i32 = 0\n    let h = func [t@move, s@move, var k] () -> i32\n        let a = t.0@ref\n        let b = s.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        k += 1\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("wcwv", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var x: i64 = 1\n    let u = x@uniq\n    let h = func [t, u@move] () -> i32\n        let a = t.0@ref\n        let b = t@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("wciv", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var x: i64 = 1\n    let u = x@uniq\n    let h = func [t, u@move] () -> i32\n        let a = t.0@ref\n        let b = t.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let q = func [u] () -> i32 => 0\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("wccv", "func outer(p: ref/i64, c: bool) -> i32\n    let t = (p, p)\n    var x: i64 = 1\n    let u = x@uniq\n    let h = func [t, u@move, c] () -> i32\n        let a = t.0@ref\n        let b = t.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        if c\n            let w = u@follow@ref\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("wcons", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var x: i64 = 1\n    let u = x@uniq\n    let h = func [t, u@move] () -> i32\n        let a = t.0@ref\n        let b = t.1@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let w = u@move\n        return 0\n    return h@move()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wconsv", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    var x: i64 = 1\n    let u = x@uniq\n    let h = func [t, u@move] () -> i32\n        let a = t.0@ref\n        let b = a\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let w = u@move\n        return 0\n    return h@move()\nConsole.writeLine(\"ok\")\n", "")]
    [InlineData("wcapl", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move, p] () -> i32\n        let s = (p, p)\n        let a = t.0@ref\n        let b = s.0@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("wcapl2", "func outer(p: ref/i64) -> i32\n    let t = (p, p)\n    let h = func [t@move, p] () -> i32\n        let s = (p, p)\n        let a = s.0@ref\n        let b = t.0@ref\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        return 0\n    return h()\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("cap2l", "func outer(p: ref/i64) -> i32\n    let s = (p, p)\n    let h = func [s@move] () -> i32\n        let t = (1, 2)\n        let i1 = func [t@ref] () => t\n        let i2 = func [t@ref] () => t\n        let a = i1()\n        let b = i2()\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    [InlineData("capml", "func outer(p: ref/i64) -> i32\n    let s = (p, p)\n    let h = func [s@move] () -> i32\n        let t = (1, 2)\n        let i2 = func [t@ref] () => t\n        let a = t@ref\n        let b = i2()\n        let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x\n        let z = s@move\n        return 0\n    return 0\nConsole.writeLine(\"ok\")\n", "UnprovenOriginRelation_Kd: let g = func [a, b] (x: ref/i64 during a) -> ref/i64 during b => x")]
    public void EachBorrowOfAnEnvironmentBindingReadsByTheReceiver(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 23.1 (DECISIONS BU-28): an enclosing local's region is shown as that local's omitted Origin, never by its atom's kind.
    [Fact]
    public void AnEnclosingRegionIsNamedByItsLocal()
    {
        var error = Assert.Single(ContextualCaptureTest.PublishedRecords(VarStore));
        Assert.Equal("requires x outlives the omitted Origin of arr, which is not proven", error.Label);
    }

    // The valid twins: reading the environment, also into an inferred result or a body local, storing the environment's own Origin back,
    // an outer store after a Copy capture, two levels of Closures, a raw pointer over a `var` region kept unused and an element written
    // `during static`, over a parameter (p3, p3d), a local (r4), a set slot (k5) or an enclosing premise (r6; PLAN G229) are accepted.
    [Theory]
    [InlineData("func ok() -> isize\n    let arr: Array<ref/i32> = []\n    var f = func [var arr@move] () -> isize => arr.length\n    return f@uniq()\n")]
    [InlineData("func ok() -> i32\n    let a: Option<ref/i32> = .None\n    var f = func [var a] (n: i32) -> i32 => n\n    return f@uniq(2)\n")]
    [InlineData("func ok(p: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n    var f = func [var arr@move] () -> i32\n        let first: i32 = arr[0]@follow\n        return first\n    return f@uniq()\n")]
    [InlineData("func ok(p: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n    let f = func [arr@ref] () => arr[0]\n    return f()@follow\n")]
    [InlineData("func ok(p: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n    let f = func [arr@move] () => arr[0]\n    let r = f()\n    return r@follow\n")]
    [InlineData("func ok(p: ref/i32) -> isize\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n    var f = func [var arr@move] () -> isize\n        let first = arr[0]\n        arr.append(first)\n        return arr.length\n    return f@uniq()\n")]
    [InlineData("func ok(p: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n    let f = func [arr@ref] () -> i32\n        var tmp: Array<ref/i32> = []\n        tmp.append(arr[0])\n        return tmp[0]@follow\n    return f()\n")]
    [InlineData("func ok(p: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n    let outer = func [arr@ref] () -> i32\n        let inner = func [arr] () -> i32 => arr[0]@follow\n        return inner()\n    return outer()\n")]
    [InlineData("func ok(p: ref/i32) -> isize\n    var arr: Array<ref/i32> = []\n    arr.append(p)\n    var f = func [var arr@move] () -> isize\n        var g = func [var arr@move] () -> isize => arr.length\n        return g@uniq()\n    return f@move()\n")]
    [InlineData("func ok(p: ref/i32) -> i32\n    let f = func [p] () => p\n    return f()@follow\n")]
    [InlineData("func ok(p: ref/i32) -> i32\n    var o: Option<ref/i32> = .None\n    var f = func [var o] (n: i32) -> i32\n        match o\n            .Some(let r) => return r@follow\n            _ => return n\n    o = .Some(p)\n    return f@uniq(1)\n")]
    [InlineData("func ok() -> i32\n    let n: i32 = 1\n    var v = n@ref\n    let q = v@follow@raw\n    var f = func [var q@move] () -> i32 => 0\n    return f@uniq()\n")]
    [InlineData("func ok() -> i32\n    var arr: Array<ref/i32 during static> = []\n    let f = func [arr@move] () -> ref/i32 => arr[0]\n    return f()@follow\n")]
    [InlineData("func ok(p: ref/i32) -> isize\n    var arr: Array<ref/i32 during p> = []\n    var f = func [var arr@move] (x: ref/i32 during p) -> isize\n        arr.append(x)\n        return arr.length\n    return f(p)\n")]
    [InlineData("func ok(p: ref/i32) -> isize\n    var arr: Array<ref/i32 during p> = []\n    var f = func [var arr@move, p] () -> isize\n        arr.append(p)\n        return arr.length\n    return f()\n")]
    [InlineData("func ok() -> isize\n    let y: i32 = 1\n    let r = y@ref\n    var arr: Array<ref/i32 during r> = []\n    var f = func [var arr@move] (x: ref/i32 during r) -> isize\n        arr.append(x)\n        return arr.length\n    return f(r)\n")]
    [InlineData(Holder + CallHolder + "func ok(p: ref/i32) -> i32\n    var h: H{x} = H.init(p)\n    let f = func [var h@move] (y: ref/i32 during x.s) -> ref/i32 during x.s => h.call(y)\n    return f(p)@follow\n")]
    [InlineData("func ok(p: ref/i32, q: ref/i32) -> isize\n    origin p outlives q\n    var arr: Array<ref/i32 during q> = []\n    var f = func [var arr@move, p] () -> isize\n        arr.append(p)\n        return arr.length\n    return f()\n")]
    [InlineData(TwoEnv + "    let c = func [n, m] () -> i32 => second(n@ref, m@ref)@follow\n    return c()\n")]
    [InlineData(Pass + EnvBorrow + "    let c = func [n] () -> i32 => pass(n)@follow\n    return c()\n")]
    [InlineData(EnvBorrow + "    let c = func [n] () -> i32\n        let o: Option<ref/i32> = .Some(n@ref)\n        return 0\n    return c()\n")]
    [InlineData(EnvBorrow + "    let c = func [n, p] () -> i32\n        var r = p\n        r = n@ref\n        return r@follow\n    return c()\n")]
    public void AnEnvironmentReadOrItsOwnOriginStaysValid(string function)
    {
        Assert.Empty(ContextualCaptureTest.PublishedRecords(function + "public func main() => ()\n"));
    }

    // SPEC 15.3.4, 15.6.5 (PLAN G230 (A), R7-O3 O3-A; BU-56's interim removed, Q13): a named nested function's signature that names an
    // enclosing body local's set or annotated value names that local's region, a fixed Origin of the nested function with no premise. d6
    // (put stores its own input into `x.s`), the `w.s` and `r` forms: the relation's record at `v` in put; d6c (`v` during `x.s`): the
    // call's store of the block's `inner` is the leak's Loan record; d6v and the reading `first` are valid. A function the walk declares in a
    // module's top-level statements or an accessor body has that body as its declaring body (SPEC 6.1.1, 11.3; PLAN G230-R), so the root
    // form (a top-level function naming a top-level statement's local: F's O3-16 (1)), a function nested in one (rf_nest) and one in a
    // getter naming the getter's local (acc_inv) are d6's: the relation's record at the input alone, the root form's call storing no
    // borrow of `inner` since put's signature relates `v` to nothing (SPEC 15.4, 15.6.4). A root function passing its own input to one
    // that needs it `during r` (rv2_relay_inv) and one returning its own input as `during r` of a top-level `var` r (rv8_var_bound: no
    // record in the module body, the relation bounding no top-level region there) are the relation's record at the input alone. Their
    // valid twins (rf_ok, acc_ok, pi_ok3, T2b_group, T3) read r at MIR sites, where a broken contract throws since Z9 c2; pi3 is
    // acc_inv's form in a Property initializer's literal, and x1 a meet with the enclosing body's r (SPEC 15.4.3 rule 1). A
    // Reborrow through such an input passed on is valid (T1, T2b; SPEC 15.6.3, 15.6.4) and an independent error beside it is its own
    // record alone (T1x; T2, whose getter sees no document-local `read`, SPEC 6.1.1). The default template's edge (SPEC 7.2.3; F's O3-21
    // (4)): g, declared in a capture-free Closure literal that is f's default for `action`, has the Closure as its declaring body, whose
    // evaluating body is (f, 1): g's `during r` and `during q` name the Closure's `let` local regions, in g fixed Origins equal to their
    // candidate, y's Borrow (SPEC 15.6.5; the owner's O-948 (3)), so returning x as `during q` (dt_lift4) is valid as the pass-through twin
    // is (dt_ok4); dev gave both the located limit. The counted moves pinned (F's O3-22 C5; labels from SPEC 15.3.4, 15.6.5 written before
    // their runs, o3\labels.tsv, z9r and the review's rv-impl\labels.tsv): a name of the enclosing f's `let` local reached through two named
    // levels (nest2) or a Closure (clo), an annotated local (ann, a_ann_res) and a function value (a_fval): r's region is a fixed Origin
    // equal to p there, so each `lift` twin returning it `during p` is valid (a_nf_lift_nest2, nest2_lift, clo_lift, ann_lift; PLAN G2514:
    // V by the blind label, each refused before), as each pass-through twin is; the borrowed local bl, whose candidate is y's Borrow, keeps
    // the relation's record at the returned value (z_bl). A member of a Type declared in a body (C6's form) is misplaced syntax, so the
    // declaring-body chain is the only answer RegionBounded reads. A call of such a function in r's own body reads `during r` there as r's
    // value (DECISIONS R8-M56; SPEC 15.4.4), so passing a block's borrow is Refuted for a `let` r (t7d_fn, t7e_blk,
    // t7_leak beside its Loan conflict, F's O3-25) and judged through the region for a `var` r (t7v_fn, t7v_leak), as for a root pass (t7c_top).
    [Theory]
    [InlineData("func f(a: i32, action: () -> i32 = func [] () -> i32\n    let y: i32 = 1\n    let q = y@ref\n    let r = q\n    func g(x: ref/i32 during r) -> ref/i32 during q => x\n    return 0\n) -> i32 => action()\npublic func main() => ()\n")] // dt_lift4: PLAN G2514, V by the blind label
    [InlineData("func f(a: i32, action: () -> i32 = func [] () -> i32\n    let y: i32 = 1\n    let q = y@ref\n    let r = q\n    func g(x: ref/i32 during r) -> ref/i32 during r => x\n    return 0\n) -> i32 => action()\npublic func main() => ()\n")]
    [InlineData(NestedHead + PutStore + NestedStore, "UnprovenOriginRelation_Kd v)")]
    [InlineData(NestedHead + PutBoth + NestedStore, "ComparisonLoanConflict_Kd let inner")]
    [InlineData(NestedHead + PutBoth + NestedValid)]
    [InlineData(
        WStruct + Leak + "    var w: W = W.init(items: arr@move)\n    func put(slot: uniq/Array<ref/i32 during w.s>, v: ref/i32) => slot@follow.append(v)\n" +
            NestedStore,
        "UnprovenOriginRelation_Kd v)")]
    [InlineData(
        Leak + "    let r: ref/i32 = arr[0]\n    func put(slot: uniq/Array<ref/i32 during r>, v: ref/i32) => slot@follow.append(v)\n" + OtherStore,
        "UnprovenOriginRelation_Kd v)")]
    [InlineData(
        NestedHead + "    func first(slot: ref/Array<ref/i32 during x.s>) -> i32 => slot[0]@follow\n    let got = first(w.items@ref)\n" +
            "    let items = w.items@move\n    return got + items[0]@follow\npublic func main() => ()\n")]
    [InlineData(
        RootLocal + "func put(slot: uniq/Array<ref/i32 during r>, v: ref/i32) => slot@follow.append(v)\nif true\n    let inner: i32 = 41\n" +
            "    put(arr@uniq, inner@ref)\nlet old: i32 = arr[1]@follow\nConsole.writeLine(\"leak \\(old)\")\n",
        "UnprovenOriginRelation_Kd v)")] // rf_d6
    [InlineData(
        RootLocal + "func put(n: i32) -> i32\n    func g(s: uniq/Array<ref/i32 during r>, w: ref/i32) => s@follow.append(w)\n    return n\nlet k = put(1)\n",
        "UnprovenOriginRelation_Kd w)")] // rf_nest
    [InlineData(
        GetterLocal + "            func h(x: ref/i32 during r, q: ref/i32) -> ref/i32 during q => x\n            return 0\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd x\n")] // acc_inv
    [InlineData(RootLocal + Read + Peek)] // T1_rf_reborrow
    [InlineData(RootLocal + Read + Peek + "let bad: bool = 1\n", "TypeMismatch_Kd 1\n")] // T1x
    [InlineData(GetterLocal + "            " + Read + ReadInGetter)] // T2b_acc_reborrow
    [InlineData(Read + GetterLocal + ReadInGetter, "UnresolvedBinding_Kd read(x@follow@ref)")] // T2_acc_reborrow
    [InlineData(
        RootLocal + "func peek(v: ref/i32 during r) -> i32 => v@follow\nfunc relay(w: ref/i32) -> i32 => peek(w)\nlet k = relay(r)\n",
        "UnprovenOriginRelation_Kd w)")] // rv2_relay_inv
    [InlineData(
        "let y: i32 = 1\nvar r = y@ref\nfunc f(v: ref/i32 during r, w: ref/i32) -> ref/i32 during r => w\nlet k = f(r, y@ref)@follow\nr = y@ref\n",
        "UnprovenOriginRelation_Kd w\n")] // rv8_var_bound
    [InlineData(RootLocal + "func put(slot: uniq/Array<ref/i32 during r>, v: ref/i32 during r) => slot@follow.append(v)\nput(arr@uniq, r)\nlet n = arr.length\n")] // rf_ok
    [InlineData(GetterLocal + "            func h(x: ref/i32 during r) -> ref/i32 during r => x\n            return h(r)@follow\npublic func main() => ()\n")] // acc_ok
    [InlineData(PropertyLocal + "        func h(x: ref/i32 during r) -> ref/i32 during r => x\n        return h(r)@follow\n    )\n    func run(f: () -> i32) -> i32 => f()\npublic func main()\n    let n = K.v\n")] // pi_ok3
    [InlineData(PropertyLocal + "        func h(x: ref/i32 during r, q: ref/i32) -> ref/i32 during q => x\n        return 0\n    )\n    func run(f: () -> i32) -> i32 => f()\npublic func main()\n    let n = K.v\n", "UnprovenOriginRelation_Kd x\n")] // pi_inv3
    [InlineData("group G\n    public func read(x: ref/i32) -> i32 => x@follow\n" + GetterLocal + "            func h(x: ref/i32 during r) -> i32 => G.read(x@follow@ref)\n            return h(r)\npublic func main() => ()\n")] // T2b_group
    [InlineData(RootLocal + "func keep(x: ref/i32) -> i32 => x@follow\nfunc peek(v: ref/i32 during r) -> i32\n    let w = v\n    return keep(w)\nlet k = peek(r)\n")] // T3
    [InlineData("func outer(p: ref/i32) -> i32\n    let y: i32 = 1\n    let r = y@ref\n    func h(a: ref/i32 during r, b: ref/i32) -> ref/i32 => b\n    return h(r, p)@follow\npublic func main() => ()\n")] // x1_meet
    [InlineData("func outer(p: ref/i32) -> i32\n    let y: i32 = 1\n    let r = y@ref\n    func h(a: ref/i32 during r, b: ref/i32) -> ref/i32 during a => b\n    return h(r, p)@follow\npublic func main() => ()\n", "UnprovenOriginRelation_Kd b\n")] // x1i_meet
    [InlineData("func f(p: ref/i32) -> i32\n    let r = p\n    func outer(v: ref/i32 during r) -> i32\n        func inner(w: ref/i32 during r) -> ref/i32 during r => w\n        return inner(v)@follow\n    return outer(r)\npublic func main() => ()\n")] // a_nf_nest2
    [InlineData("func f(p: ref/i32) -> i32\n    let r = p\n    func outer(v: ref/i32 during r) -> i32\n        func inner(w: ref/i32 during r) -> ref/i32 during p => w\n        return inner(v)@follow\n    return outer(r)\npublic func main() => ()\n")] // a_nf_lift_nest2: PLAN G2514, V by the blind label
    [InlineData("public func main() => ()\nfunc f(p: ref/i32) -> i32\n    let r: ref/i32 = p\n    func pick(v: ref/i32 during r) -> ref/i32 during r => v\n    let w = pick(r)\n    return w@follow\n")] // a_ann_res
    [InlineData("public func main() => ()\nfunc f(p: ref/i32) -> i32\n    let r = p\n    func pick(v: ref/i32 during r) -> ref/i32 during r => v\n    let g = pick\n    let w = g(r)\n    return w@follow\n")] // a_fval
    [InlineData("func outer(p: ref/i64, q: ref/i64) -> i32\n    let y: i64 = 1\n    let x = y@ref\n    let z = x@ref\n    func inner(w: ref/(ref/i64 during z) during q, v: ref/i64 during x) -> ref/i64 during q\n        return v\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd v\n")] // z_bl
    [InlineData("func outer(p: ref/i64, q: ref/i64) -> i32\n    let y: i64 = 1\n    let x = y@ref\n    let z = x@ref\n    func inner(w: ref/(ref/i64 during z) during q, v: ref/i64 during x) -> ref/i64 during x\n        return v\n    return 0\npublic func main() => ()\n")] // z_bl_ok
    [InlineData("func f(p: ref/i32) -> i32\n    let r = p\n    func g() -> i32\n        func h(v: ref/i32 during r) -> ref/i32 during p => v\n        return 0\n    return g()\npublic func main() => ()\n")] // nest2_lift: PLAN G2514, V by the blind label
    [InlineData("func f(p: ref/i32) -> i32\n    let r = p\n    func g() -> i32\n        func h(v: ref/i32 during r) -> ref/i32 during r => v\n        return 0\n    return g()\npublic func main() => ()\n")] // nest2_ok
    [InlineData("func f(p: ref/i32) -> i32\n    let r = p\n    let c = func [] () -> i32\n        func h(v: ref/i32 during r) -> ref/i32 during p => v\n        return 0\n    return c()\npublic func main() => ()\n")] // clo_lift: PLAN G2514, V by the blind label
    [InlineData("func f(p: ref/i32) -> i32\n    let r = p\n    let c = func [] () -> i32\n        func h(v: ref/i32 during r) -> ref/i32 during r => v\n        return 0\n    return c()\npublic func main() => ()\n")] // clo_ok
    // SPEC 15.6.5 (PLAN G2514; artifacts/units/g2514/d41/land5/fix-eq): an enclosing `let` whose value is another enclosing `let` region is
    // read in turn: in g2, h2 is a fixed Origin equal to h and h one equal to r, so mid's `q outlives r` gives g2's `q outlives h2`, in a
    // Closure carrying h2 (e2-cap-v, refused on the chain before EqualRaw read the chain to its end) and in a named function (e2-fn-v,
    // refused before), and Unknown without mid's clause (e2-cap-i).
    [InlineData(MidChain + "        let g2 = func [h2] (x: ref/i32 during q) -> ref/i32 during h2 => x\n" + MidChainEnd)] // e2-cap-v
    [InlineData(MidChain + "        func g2(x: ref/i32 during q) -> ref/i32 during h2 => x\n" + MidChainEnd)] // e2-fn-v
    [InlineData(MidChainNoClause + "        let g2 = func [h2] (x: ref/i32 during q) -> ref/i32 during h2 => x\n" + MidChainEnd, "UnprovenOriginRelation_Kd x\n")] // e2-cap-i
    [InlineData("func f(p: ref/i32) -> ref/i32 during p\n    let r: ref/i32 = p\n    func lift(v: ref/i32 during r) -> ref/i32 during p => v\n    return lift(r)\npublic func main() => ()\n")] // ann_lift: PLAN G2514, V by the blind label
    [InlineData("func f(p: ref/i32) -> ref/i32 during p\n    let r: ref/i32 = p\n    func pass(v: ref/i32 during r) -> ref/i32 during r => v\n    let w = pass(r)\n    return p\npublic func main() => ()\n")] // ann_ok
    [InlineData("func f(p: ref/i32) -> i32\n    let r = p\n    struct S\n        public func get(self: ref/Self, x: ref/i32 during r) -> i32 => x@follow\n    return 0\npublic func main() => ()\n", "MisplacedSyntax_Kd struct S\n")] // mt_member
    [InlineData(LetPass + "    let inner: i32 = 41\n    let k = pass(inner@ref)\n    return k@follow\npublic func main() => ()\n", "UnsatisfiedOriginRelation_Kd inner@ref")] // t7d_fn
    [InlineData(LetPass + "    if true\n        let inner: i32 = 41\n        let k = pass(inner@ref)\n        return k@follow\n    return 0\npublic func main() => ()\n", "UnsatisfiedOriginRelation_Kd inner@ref")] // t7e_blk
    [InlineData(LetPass + "    var keep = r\n" + PassBlock, "ComparisonLoanConflict_Kd let inner", "UnsatisfiedOriginRelation_Kd inner@ref")] // t7_leak
    [InlineData("func pass(v: ref/i32) -> ref/i32 during v => v\nfunc f(p: ref/i32) -> i32\n    var keep = p\n" + PassBlock, "ComparisonLoanConflict_Kd let inner")] // t7c_top
    [InlineData("func f(p: ref/i32) -> i32\n    var r = p\n    func pass(v: ref/i32 during r) -> ref/i32 during r => v\n    let inner: i32 = 41\n    let k = pass(inner@ref)\n    return k@follow\npublic func main() => ()\n")] // t7v_fn
    [InlineData("func f(p: ref/i32) -> i32\n    var r = p\n    func pass(v: ref/i32 during r) -> ref/i32 during r => v\n    var keep = r\n" + PassBlock, "ComparisonLoanConflict_Kd let inner")] // t7v_leak
    // PLAN G1369 (SPEC 15.3.3's Local row, 15.6.1) and PLAN G2514 (SPEC 15.3.6, 15.6.5; the owner's O-948 (3)): a local's clause
    // assumes nothing in a nested signature, but its equality fixes k.at to p, and a `let` local's region with a candidate is a fixed
    // Origin equal to it in a nested body, so lift's `k.at outlives p` holds (t4_clause: V by the blind label, refused from G1369 to
    // G2514). lift's own clause is its contract (15.3.3's function row): a premise of lift's body (t4_sig). A nested clause naming a local's omitted set slot demands the
    // local (PLAN G230-H's rule D), so k.at is c's region with the initializer's value: lift's requirement `k.at outlives p` holds at the
    // call for c of p (t4_fwd_ok, valid) and is Unknown there for c of q (t4_fwd, one record at the call; SPEC 15.3.3, 15.6.5).
    [InlineData(CursorLocal + "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n")] // t4_clause: PLAN G2514, V by the blind label
    [InlineData(CursorLocal + "    func lift(v: ref/i32 during k.at) -> ref/i32 during p\n        origin k.at outlives p\n        return v\n    return lift(c.item)\npublic func main() => ()\n")] // t4_sig
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    let c: Cursor{k} = Cursor.init(q)\n    let w = lift(c.item)\n" +
            "    func lift(v: ref/i32 during s) -> ref/i32 during p\n        origin s == k.at\n        origin k.at outlives p\n        return v\n    return w\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd c.item)")] // t4_fwd
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    let c: Cursor{k} = Cursor.init(p)\n    let w = lift(c.item)\n" +
            "    func lift(v: ref/i32 during s) -> ref/i32 during p\n        origin s == k.at\n        origin k.at outlives p\n        return v\n    return w\npublic func main() => ()\n")] // t4_fwd_ok
    // PLAN G1369 rule 4 (SPEC 15.3.6, 15.4.4; DECISIONS R8-M56 as amended) and the owner's O-1042 (A) (SPEC 15.6.5; PLAN G2514): a
    // `var` slot that an equality of its declaration fixes is read as a `let` slot is, in lift a fixed Origin equal to p, since every
    // later assignment must fit the equality: valid (t4_clause_var, refused before), in a Closure literal's signature (q-var-clo), after
    // such an assignment (q-var-run) and where the slot must outlive `static`, which makes it equal to `static` (q-var-static-v). It stays
    // an error without the equality (q-var-noeq), with an equality to a `var` local's region, which remains that region (q-var-eqvar), and
    // where an assignment does not fit the equality, Refuted beside the borrowed local's Loan conflict (q-var-asgn); labels in
    // artifacts/units/g2514/d41/owner-q/labels.md and land/labels.md. A clause equating the slot with a `let` local of the body
    // (t4_q) is valid: lift's header demands c, whose clause demands q (PLAN G230-H's rule D), so k.at's value is q's, p, in f's body.
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Cursor{k} = Cursor.init(p)\n        origin k.at == p\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n")] // t4_clause_var: PLAN G2514, V by O-1042 (A)
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> i32\n    var c: Cursor{k} = Cursor.init(p)\n        origin k.at == p\n" +
            "    let g = func [] (v: ref/i32 during k.at) -> ref/i32 during p => v\n    return g(c.item)@follow\npublic func main() => ()\n")] // q-var-clo
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Cursor{k} = Cursor.init(p)\n        origin k.at == p\n" +
            "    c = Cursor.init(p)\n    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main()\n" +
            "    let x: i32 = 42\n    let r = f(x@ref)\n    Console.writeLine(\"\\(r@follow)\")\n")] // q-var-run
    [InlineData(
        LocalOriginClauseTest.CursorType + "func make() -> ref/i32 during static => $abort(\"unused\")\nfunc f() -> ref/i32 during static\n" +
            "    var c: Cursor{k} = Cursor.init(make())\n        origin k.at outlives static\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during static => v\n    return lift(c.item)\npublic func main() => ()\n")] // q-var-static-v
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Cursor{k} = Cursor.init(p)\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n")] // q-var-noeq
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var b = p\n    var c: Cursor{k} = Cursor.init(b)\n        origin k.at == b\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n")] // q-var-eqvar
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Cursor{k} = Cursor.init(p)\n        origin k.at == p\n" +
            "    let one: i32 = 1\n    c = Cursor.init(one@ref)\n    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\n" +
            "public func main() => ()\n",
        "ComparisonLoanConflict_Kd let one: i32 = 1",
        "UnsatisfiedOriginRelation_Kd Cursor.init(one@ref)")] // q-var-asgn
    // The equality may follow from the declaration's relations and its declared Types' published conditions taken together (SPEC
    // 15.3.6, 15.2.2; O-1042 (A)), each refused before: Tie's `at == h` with `k.h == p` (q-var-pub-v), Tie nested in the written Type
    // (ns-var-opt-v), a Field's condition that its Type publishes (ns-var-field-v: Wrap's `a == b`), an attached pair of relations
    // (pr-var-pair-v), one published and one attached (pr-var-pubpair-v) and a pair with a meet end, read by the solver's meet laws as
    // its written equality is (att-cyc-meet-v; pub-review-m/labels.md); accepted before, a published `outlives static`
    // (st-var-pub-v). It stays an error where no fixed Origin closes the equality (pb-var-noeq-i), with one relation alone (pr-var-one-i)
    // and where an assignment does not fit it (pb-var-asgn-i: each slot's relation); labels in artifacts/units/g2514/d41/pub/labels.md.
    [InlineData(
        TieType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Tie{k} = Tie.init(p, p)\n        origin k.h == p\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n")] // q-var-pub-v
    [InlineData(
        TieType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Option<Tie{k}> = .Some(Tie.init(p, p))\n        origin k.h == p\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(p)\npublic func main() => ()\n")] // ns-var-opt-v
    [InlineData(
        TieType + "struct Wrap {a, b}\n    public let t: Tie{x}\n        origin x.at == a\n        origin x.h == b\n    public init(t: Tie{y})\n" +
            "        origin y.at == a\n        origin y.h == b\n        self.t = t@move\nfunc f(p: ref/i32) -> ref/i32 during p\n" +
            "    var c: Wrap{k} = Wrap.init(Tie.init(p, p))\n        origin k.b == p\n" +
            "    func lift(v: ref/i32 during k.a) -> ref/i32 during p => v\n    return lift(c.t.item)\npublic func main() => ()\n")] // ns-var-field-v
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Cursor{k} = Cursor.init(p)\n" +
            "        origin k.at outlives p\n        origin p outlives k.at\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n")] // pr-var-pair-v
    [InlineData(
        "struct Lo {at, h}\n    origin h outlives at\n    public let item: ref/i32 during at\n    public let hold: ref/i32 during h\n" +
            "    public init(item: ref/i32 during at, hold: ref/i32 during h)\n        self.item = item\n        self.hold = hold\n" +
            "func f(p: ref/i32) -> ref/i32 during p\n    var c: Lo{k} = Lo.init(p, p)\n        origin k.at outlives k.h\n        origin k.h == p\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n")] // pr-var-pubpair-v
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during (p and q)\n    var c: Cursor{k} = Cursor.init(p)\n" +
            "        origin k.at outlives (p and q)\n        origin (p and q) outlives k.at\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during (p and q) => v\n    return lift(c.item)\npublic func main() => ()\n")] // att-cyc-meet-v
    [InlineData(
        "struct Kept {s}\n    origin s outlives static\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\n" +
            "func make() -> ref/i32 during static => $abort(\"unused\")\nfunc f() -> ref/i32 during static\n    var c: Kept{k} = Kept.init(make())\n" +
            "    func lift(v: ref/i32 during k.s) -> ref/i32 during static => v\n    return lift(c.item)\npublic func main() => ()\n")] // st-var-pub-v
    [InlineData(
        TieType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Tie{k} = Tie.init(p, p)\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n")] // pb-var-noeq-i
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Cursor{k} = Cursor.init(p)\n        origin p outlives k.at\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n")] // pr-var-one-i
    [InlineData(
        TieType + "func f(p: ref/i32) -> ref/i32 during p\n    var c: Tie{k} = Tie.init(p, p)\n        origin k.h == p\n" +
            "    let one: i32 = 1\n    c = Tie.init(one@ref, one@ref)\n    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\n" +
            "public func main() => ()\n",
        "ComparisonLoanConflict_Kd let one: i32 = 1",
        "UnsatisfiedOriginRelation_Kd Tie.init(one@ref, one@ref)",
        "UnsatisfiedOriginRelation_Kd Tie.init(one@ref, one@ref)")] // pb-var-asgn-i
    // SPEC 15.3.3 (clauses are conjunctive, so their order changes nothing), 15.6.5 ("a region that the declaration makes equal to another
    // inferred region remains that region"; the Middle's ruling on the re-review's B3, 12-21): where the slot's set holds a fixed Origin and a `var`
    // local's region, the slot is that region in either order, so lift has no premise: written (ord-pb, ord-bp) and through Tie's published
    // `at == h` (ord-pub-pb, ord-pub-bp); labels in artifacts/units/g2514/d41/pub-review-m/labels.md.
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var b = p\n    var c: Cursor{k} = Cursor.init(p)\n" +
            "        origin k.at == p\n        origin k.at == b\n    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\n" +
            "public func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n")] // ord-pb
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var b = p\n    var c: Cursor{k} = Cursor.init(p)\n" +
            "        origin k.at == b\n        origin k.at == p\n    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\n" +
            "public func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n")] // ord-bp
    [InlineData(
        TieType + "func f(p: ref/i32) -> ref/i32 during p\n    var b = p\n    var c: Tie{k} = Tie.init(p, p)\n" +
            "        origin k.at == p\n        origin k.h == b\n    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\n" +
            "public func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n")] // ord-pub-pb
    [InlineData(
        TieType + "func f(p: ref/i32) -> ref/i32 during p\n    var b = p\n    var c: Tie{k} = Tie.init(p, p)\n" +
            "        origin k.h == b\n        origin k.at == p\n    func lift(v: ref/i32 during k.at) -> ref/i32 during p => v\n    return lift(c.item)\n" +
            "public func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n")] // ord-pub-bp
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    let q = p\n    let c: Cursor{k} = Cursor.init(q)\n        origin k.at == q\n" +
            "    func lift(v: ref/i32 during k.at) -> ref/i32 during k.at => v\n    return lift(c.item)\npublic func main() => ()\n")] // t4_q
    // Other forms of the same rule (SPEC 15.3.6, 15.6.5; PLAN G2514: V by the blind label, each refused before): a Closure literal's
    // signature (t4_clo_sig); an equality of two slots, solved as one variable whose candidate is p, so lift reads both as fixed Origins
    // equal to p (t4_two); an equality with another local's equality-fixed slot (rv_chain_x: m.at equal to k.at, equal to p); a top-level
    // `let` local fixed to `static` that a Closure literal's signature names, no environment binding carrying it (rv_root_clo; lift's own
    // `=> v` needs no relation). A Closure carrying a
    // slot an equality fixes to a `var` local's region reads it at its candidate (SPEC 15.6.5's Closure sentence; DECISIONS R8-M56 (ii)
    // fact (a): the value holds that `var` region, read through its bounds), so rvi_var_carry is valid and accepted.
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> i32\n    let c: Cursor{k} = Cursor.init(p)\n        origin k.at == p\n" +
            "    let g = func [] (v: ref/i32 during k.at) -> ref/i32 during p => v\n    return g(c.item)@follow\npublic func main() => ()\n")] // t4_clo_sig: PLAN G2514, V by the blind label
    [InlineData(
        LocalOriginClauseTest.TwoType + "func f(p: ref/i32) -> i32\n    let t: Two{s} = Two.init(p, p)\n        origin s.a == s.b\n" +
            "    func lift(v: ref/i32 during s.a) -> ref/i32 during s.b => v\n    return lift(t.x)@follow\npublic func main() => ()\n")] // t4_two: PLAN G2514, V by the blind label
    [InlineData(
        CursorLocal + "    let b: Cursor{m} = Cursor.init(c.item)\n        origin m.at == k.at\n" +
            "    func lift(v: ref/i32 during m.at) -> ref/i32 during p => v\n    return lift(b.item)\npublic func main() => ()\n")] // rv_chain_x: PLAN G2514, V by the blind label
    [InlineData(
        LocalOriginClauseTest.CursorType + "func make() -> ref/i32 during static => $abort(\"unused\")\nlet c: Cursor{k} = Cursor.init(make())\n    origin k.at == static\n" +
            "func lift(v: ref/i32 during k.at) -> ref/i32 during k.at => v\nlet g = func [] (v: ref/i32 during k.at) -> ref/i32 during static => v\n" +
            "Console.writeLine(\"\\(g(c.item)@follow)\")\n")] // rv_root_clo: PLAN G2514, V by the blind label
    [InlineData(
        LocalOriginClauseTest.CursorType + "func f(p: ref/i32) -> ref/i32 during p\n    var r = p\n    let c: Cursor{k} = Cursor.init(r)\n        origin k.at == r\n" +
            "    r = c.item\n    let h = func [c@move] () -> ref/i32 during p => c.item\n    return h()\npublic func main() => ()\n")] // rvi_var_carry
    // PLAN G230-H's rule D (SPEC 15.3.4 "Resolution does not depend on declaration order", 15.4.4, 9.3): a header bound before its
    // declaring body reaches a local its written Origins name demands the local, so it names the local's region as a header bound after
    // it does. A call before the declaration is valid (a_fwd_par, a_two_par, nest2_fwd; the root form rf_fwd, SPEC 6.1.1; a getter's
    // local, acc_fwd, and one borrowing the receiver, acc_self, SPEC 11.3), an unrelated argument is the relation's record (a_fwd_inv).
    // A function clause naming the local is its requirement at the call (a_clause; a_clause_inv, the call's record; SPEC 15.3.3); a
    // top-level `let` local's equality-fixed slot is, in a root function naming it, a fixed Origin equal to q (t4_root, SPEC 15.6.5, 22.4.1;
    // PLAN G2514: V by the blind label, refused before). Two equal overloads naming the
    // local are a duplicate (dup_let, SPEC 9.1). A named function in a Closure body naming a local that borrows a capture is valid
    // (clo_cap, SPEC 7.7.2; an omitted list's, clo_cap_om), as is one naming a local of a parameter the literal writes (clo_par,
    // SPEC 7.7.1): the local demands its literal's environment (PLAN G230-H (i)); a parameter the literal omits is given by its expected
    // Function Type (SPEC 7.7.1), so the demand rests and the local binds at its statement (clo_par_inf, F's G230H-6). An entry whose
    // source the pass has not bound (a `for` binding) is not ready either, so a header bound first waits for it (clo_for_own; its
    // control clo_for_ctrl names no Origin; F's G230H-10 C1); a name past the not-ready literal, an enclosing parameter, is selected
    // normally (clo_inf_outer_cl, SPEC 9.3; C2), as is a name of an enclosing named function between (clo_inf_mid_cl; G230H-11 C-2);
    // an entry's record and the early header's own are both reported (clo_bad_entry_hdr, SPEC 7.7.2, 15.3.4, 23.1.2). A written
    // entry's name in the literal's body selects its environment binding, with the Type its entry fixes, whether or not the literal
    // omits a parameter Type (clo_ref_inf_cal, a `@ref` entry, and its control clo_ref_ctrl_cal; a clause naming a value entry,
    // clo_val_cl_cal; C-1). Each literal is an argument under a Callable (SPEC 10.5.2, 8.10), which erases nothing, so no Owned
    // environment is asked (7.7.4; G230H-12 C-c). The literal's own header never selects an environment binding, in either order
    // (SPEC 15.8.2; G230H-12 C-a): a result Type naming the entry's source is the enclosing p's, so returning the binding is the
    // relation's record whether or not a body header formed the entries first (hdr_res_early, hdr_res_late), and a parameter Type
    // naming it is p's too (hdr_par_early; its control hdr_par_late); with p's storage end, each result carries the capture's Loan by
    // SPEC 15.6.4's per-argument retention (the receiver's referent names p's Origin), one record at p's end, as a local capture's is
    // at the local's end (loc_ret; G1549, DECISIONS Q13). That is a visibility row, not a scope (F's G230H-13): the
    // parameters share the body's one space, so a body local repeating one is a duplicate (hdr_dup_par, SPEC 9.3), and an inner
    // literal in the body captures the environment binding (env_inner, SPEC 7.7.2), and an inner literal's own header names it
    // (hdr_outer_env, SPEC 7.7.2, 15.8.2; F's G230H-14 (ii)): returning the inner parameter's own Origin against it is Unknown
    // (hdr_outer_env_inv, SPEC 15.6.5). An entry's record that a body header's demand
    // makes first and the literal's header mismatch are independent, so both are reported (thdr_inf, SPEC 23.1.2, 10.5, 7.7.2;
    // G230H-12 C-b). A nested header that completes c before f's statements
    // gives the comparison's located limit at h@move, as its header-free twins do (rvd_hdr_let, rvd_hdr_set; R7 O-400 (b)).
    [InlineData("public func main() => ()\nfunc f(p: ref/i32) -> i32\n    let r = p\n    let w = pick(r)\n    func pick(v: ref/i32 during r) -> i32 => v@follow\n    return w\n")] // a_fwd_par
    [InlineData("public func main() => ()\nfunc f(p: ref/i32, q: ref/i32) -> i32\n    let r = p\n    let w = pick(q)\n    func pick(v: ref/i32 during r) -> i32 => v@follow\n    return w\n", "UnprovenOriginRelation_Kd q)")] // a_fwd_inv
    [InlineData("public func main() => ()\nfunc f(p: ref/i32) -> i32\n    let r = p\n    func b(v: ref/i32 during r) -> i32 => a(v)\n    func a(v: ref/i32 during r) -> i32 => v@follow\n    return b(r)\n")] // a_two_par
    [InlineData("public func main() => ()\nfunc f(p: ref/i32) -> i32\n    let r = p\n    func pick(v: ref/i32 during p) -> i32\n        origin p outlives r\n        return v@follow\n    return pick(p)\n")] // a_clause
    [InlineData("public func main() => ()\nfunc f(p: ref/i32, q: ref/i32) -> i32\n    let r = q\n    func pick(v: ref/i32 during p) -> i32\n        origin p outlives r\n        return v@follow\n    return pick(p)\n", "UnprovenOriginRelation_Kd p)")] // a_clause_inv
    [InlineData("public func main() => ()\nfunc f(p: ref/i32) -> i32\n    func outer(q: ref/i32) -> i32\n        let s = q\n        let w = inner(s)\n        func inner(v: ref/i32 during s) -> i32 => v@follow\n        return w\n    return outer(p)\n")] // nest2_fwd
    [InlineData("let y: i32 = 1\nlet r = y@ref\nlet k = peek(r)\nfunc peek(v: ref/i32 during r) -> i32 => v@follow\nConsole.writeLine(\"\\(k)\")\n")] // rf_fwd
    [InlineData(GetterLocal + "            let k = h(r)\n            func h(x: ref/i32 during r) -> i32 => x@follow\n            return k\npublic func main() => ()\n")] // acc_fwd
    [InlineData("struct M\n    var n: i32 = 0\n    public computed v: i32\n        get() -> i32\n            let r = self.n@ref\n            let k = h(r)\n            func h(x: ref/i32 during r) -> i32 => x@follow\n            return k\npublic func main() => ()\n")] // acc_self
    [InlineData(
        LocalOriginClauseTest.CursorType + "let y: i32 = 1\nlet q = y@ref\nlet c: Cursor{k} = Cursor.init(q)\n    origin k.at == q\n" +
            "func lift(v: ref/i32 during k.at) -> ref/i32 during q => v\nConsole.writeLine(\"\\(lift(c.item)@follow)\")\n")] // t4_root: PLAN G2514, V by the blind label
    [InlineData("public func main() => ()\nfunc f(p: ref/i32) -> i32\n    let r = p\n    func pick(v: ref/i32 during r) -> i32 => v@follow\n    func pick(v: ref/i32 during r) -> i32 => v@follow\n    return pick(r)\n", "DuplicateBinding_Kd pick(v")] // dup_let
    [InlineData("func f(p: ref/i32) -> i32\n    let n: i32 = 1\n    let c = func [n] () -> i32\n        let r = n@ref\n        let w = h(r)\n        func h(v: ref/i32 during r) -> i32 => v@follow\n        return w\n    return c()\npublic func main() => ()\n")] // clo_cap
    [InlineData("func f(p: ref/i32) -> i32\n    let n: i32 = 1\n    let c = func () -> i32\n        let r = n@ref\n        let w = h(r)\n        func h(v: ref/i32 during r) -> i32 => v@follow\n        return w\n    return c()\npublic func main() => ()\n")] // clo_cap_om
    [InlineData("func f(p: ref/i32) -> i32\n    let c = func [] (x: ref/i32) -> i32\n        let r = x\n        let w = h(r)\n        func h(v: ref/i32 during r) -> i32 => v@follow\n        return w\n    return c(p)\npublic func main() => ()\n")] // clo_par
    [InlineData("func f(p: ref/i32) -> i32\n    let c: (ref/i32) -> i32 = func [] (x) -> i32\n        let r = x\n        func h(v: ref/i32 during r) -> i32 => v@follow\n        return h(r)\n    return c(p)\npublic func main() => ()\n")] // clo_par_inf
    [InlineData(ForItems + "            func h(v: ref/i32) -> ref/i32 during v => v\n            return h(item)@follow\n" + ForTotal)] // clo_for_own
    [InlineData(ForItems + "            func h(v: ref/i32) -> i32 => v@follow\n            return h(item)\n" + ForTotal)] // clo_for_ctrl
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let c: (ref/i32) -> i32 = func [] (x) -> i32\n        func h(v: ref/i32 during q) -> i32\n            origin p outlives q\n" +
            "            return v@follow\n        return x@follow\n    return c(p)\npublic func main() => ()\n")] // clo_inf_outer_cl
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let c = func [zz] () -> i32\n        func h(v: ref/i32) -> i32\n            origin qq outlives v\n            return v@follow\n" +
            "        return 0\n    return c()\npublic func main() => ()\n",
        "InvalidCaptureBinding_Kd zz]",
        "MissingOriginBinding_Kd qq outlives")] // clo_bad_entry_hdr
    [InlineData(
        ApplyHead + "    return apply(func [p@ref] (k) -> i32\n        func h(v: ref/(ref/i32 during p) during p) -> i32 => 0\n" +
            "        return h(p) + k\n    )\npublic func main() => ()\n")] // clo_ref_inf_cal
    [InlineData(
        ApplyHead + "    return apply(func [p@ref] (k: i32) -> i32\n        func h(v: ref/(ref/i32 during p) during p) -> i32 => 0\n" +
            "        return h(p) + k\n    )\npublic func main() => ()\n")] // clo_ref_ctrl_cal
    [InlineData(
        ApplyHead + "    return apply(func [p] (k) -> i32\n        func h(v: ref/i32 during q) -> i32\n            origin p outlives q\n" +
            "            return v@follow\n        return h(p) + k\n    )\npublic func main() => ()\n")] // clo_val_cl_cal
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let c = func [p@ref] () -> ref/(ref/i32 during p) during p\n        func h(v: ref/i32 during p) -> i32 => 0\n" +
            "        return p\n    return c()@follow@follow\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd p\n    return c()")] // hdr_res_early
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let c = func [p@ref] () -> ref/(ref/i32 during p) during p\n        func h(v: ref/i32) -> i32 => 0\n" +
            "        return p\n    return c()@follow@follow\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd p\n    return c()")] // hdr_res_late
    [InlineData(
        "func f(p: ref/i32) -> ref/i32 during p\n    let c = func [p@ref] (v: ref/i32 during p) -> ref/i32 during v\n" +
            "        func h(w: ref/i32 during p) -> i32 => 0\n        return v\n    return c(p)\npublic func main() => ()\n",
        "ComparisonLoanConflict_Kd ref/i32) -> ref/i32 during p")] // hdr_par_early
    [InlineData(
        "func f(p: ref/i32) -> ref/i32 during p\n    let c = func [p@ref] (v: ref/i32 during p) -> ref/i32 during v\n" +
            "        return v\n    return c(p)\npublic func main() => ()\n",
        "ComparisonLoanConflict_Kd ref/i32) -> ref/i32 during p")] // hdr_par_late
    [InlineData(
        "func f(p: ref/i32) -> ref/i32 during p\n    let y = p\n    let c = func [y@ref] (v: ref/i32 during p) -> ref/i32 during v\n" +
            "        return v\n    return c(p)\npublic func main() => ()\n",
        "ComparisonLoanConflict_Kd let y = p")] // loc_ret
    [InlineData(
        "func f() -> i32\n    let c = func (v: i32) -> i32\n        let v = 2\n        return v\n    return c(1)\npublic func main() => ()\n",
        "DuplicateBinding_Kd v = 2")] // hdr_dup_par
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let c = func [p] () -> i32\n        let d = func [p] () -> i32 => p@follow\n        return d()\n" +
            "    return c()\npublic func main() => ()\n")] // env_inner
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let c = func [p@ref] () -> i32\n" +
            "        let d = func (v: ref/(ref/i32 during p) during p) -> ref/(ref/i32 during p) during p\n" +
            "            return v\n        return d(p)@follow@follow\n    return c()\npublic func main() => ()\n")] // hdr_outer_env
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let c = func [p@ref] () -> i32\n" +
            "        let d = func (v: ref/(ref/i32 during p)) -> ref/(ref/i32 during p) during p\n" +
            "            return v\n        return d(p)@follow@follow\n    return c()\npublic func main() => ()\n",
        "UnprovenOriginRelation_Kd v\n        return d(p)")] // hdr_outer_env_inv
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let g: i32 = func [p, p] (k) -> i32\n        func h(v: ref/i32 during p) -> i32 => 0\n        return 0\n" +
            "    return g\npublic func main() => ()\n",
        "TypeMismatch_Kd func [p, p]",
        "DuplicateBinding_Kd p] (k)")] // thdr_inf
    [InlineData(
        "func f(p: ref/i32) -> i32\n    let c: (ref/i32) -> i32 = func [] (x) -> i32\n        func g(w: ref/i32) -> i32\n            func h(v: ref/i32 during q) -> i32\n" +
            "                origin w outlives q\n                return v@follow\n            return h(w)\n        return g(x)\n    return c(p)\npublic func main() => ()\n")] // clo_inf_mid_cl
    [InlineData(LocalOriginClauseTest.CursorType + "func f(p: ref/i32, q: ref/i32) -> i32\n    let r: ref/i32 = p\n    let c: Cursor{k} = Cursor.init(r)\n        origin k.at == r\n" + HeaderLift, "Unsupported_Kd h@move")] // rvd_hdr_let
    [InlineData(LocalOriginClauseTest.CursorType + "func f(p: ref/i32, q: ref/i32) -> i32\n    let a: Cursor{m} = Cursor.init(p)\n    let c: Cursor{k} = Cursor.init(a.item)\n        origin k.at == m.at\n" + HeaderLift, "Unsupported_Kd h@move")] // rvd_hdr_set
    public void ANestedSignatureNamingABodyLocalNamesItsRegion(string source, params string[] records)
    {
        var errors = ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error)
            .OrderBy(static x => x.Span.Start).ToArray();
        Assert.Equal(records.Length, errors.Length);
        for (var i = 0; i < records.Length; i++)
        {
            var (code, at) = (records[i][..records[i].IndexOf(' ')], records[i][(records[i].IndexOf(' ') + 1)..]);
            Assert.Equal(code, errors[i].Code);
            Assert.StartsWith(at, source[errors[i].Span.Start..], StringComparison.Ordinal);
        }
    }

    // A function clause naming a body local's set slot is its contract (SPEC 15.3.3, 15.3.4; PLAN G230-H's rule D demands w), so `put` is
    // checked: the store of the block's `inner` through it is the leak's own record, which the clause-free twin reports too.
    [Fact]
    public void AClauseNamingABodyLocalsSlotLeavesTheLeaksOwnRecord()
    {
        const string Clause = "        origin q == x.s\n";
        var source = NestedHead + "    func put(slot: uniq/Array<ref/i32 during q>, v: ref/i32 during q)\n" + Clause + "        slot@follow.append(v)\n" + NestedStore;
        var twin = source.Replace(Clause, string.Empty, StringComparison.Ordinal);
        Assert.Equal(
            [$"{nameof(DiagnosticCode.ComparisonLoanConflict_Kd)} let inner: i32 = 41"],
            ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error).OrderBy(static x => x.Span.Start)
                .Select(x => $"{x.Code} {source.Substring(x.Span.Start, x.Span.Length)}"));
        Assert.Equal(
            [$"{nameof(DiagnosticCode.ComparisonLoanConflict_Kd)} let inner: i32 = 41"],
            ContextualCaptureTest.PublishedRecords(twin).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(x => $"{x.Code} {twin.Substring(x.Span.Start, x.Span.Length)}"));
    }

    // The forms BU-56 leaves to their judges: an enclosing parameter's Origin, also through a local annotated with it (d6b's store of the
    // call's own input stays Unknown) or through a slot the local's Type completes from it (`during r.s` of `let r: ref/W during a`: the
    // omitted slot is the local's own region, PLAN G492-a (ii), and a nested signature naming it at a fixed end is the located
    // `Unsupported_Kd` its `var` twin has, a1p's limit; the store's relation reads `slot`'s Type from that signature, a resting input,
    // so its Unknown at `v`, d6b's, is not reported beside it), an enclosing contract's (SPEC 15.3.4's `pass`),
    // an unannotated local's value, whose declaration the header demands (d6u, PLAN G230-H's rule D; LocalRegionCompletionTest's
    // NestedNamedFinite; its input row is the signature's premise, DECISIONS BU-89, and a call that cannot prove it keeps the call's
    // record, `put(rr)`), a name that selects no Origin (a non-borrow local, an absent slot: InvalidOriginBinding_Kd, SPEC 15.2.1,
    // 15.3.1) and a Closure header naming the same local set, bound in its evaluating body (BU-28's EnclosingAtom: storing the call's own
    // input is Unknown, the valid twin is accepted).
    [Theory]
    [InlineData(
        Leak + "    func put(slot: uniq/Array<ref/i32 during a>, v: ref/i32) => slot@follow.append(v)\n    return 0\npublic func main() => ()\n",
        Unproven,
        "v)")]
    [InlineData(
        Leak + "    let r: ref/i32 during a = arr[0]\n    func put(slot: uniq/Array<ref/i32 during r>, v: ref/i32) => slot@follow.append(v)\n" +
            "    return 0\npublic func main() => ()\n",
        Unproven,
        "v)")]
    [InlineData(
        Leak + "    let r = arr[0]\n    func put(slot: uniq/Array<ref/i32 during r>, v: ref/i32 during r) => slot@follow.append(v)\n" +
            "    var other: Array<ref/i32> = []\n    other.append(a)\n    put(other@uniq, r)\n    return 0\npublic func main() => ()\n",
        null,
        null)]
    [InlineData(
        Leak + "    let r = arr[0]\n    func put(slot: ref/(ref/i32 during r) during a) -> i32 => 0\n    let rr = r@ref\n    _ = put(rr)\n" +
            "    return 0\npublic func main() => ()\n",
        Unsatisfied,
        "rr)")]
    [InlineData(
        "func use(source: uniq/i32, bound: ref/i32) -> i32\n    origin source outlives bound\n" +
            "    func pass(value: uniq/i32 during bound) -> uniq/i32 during bound => value\n    let child = pass(source)\n    child@follow = 42\n" +
            "    return source@follow\npublic func main() => ()\n",
        null,
        null)]
    [InlineData(
        WStruct + "func leak(a: ref/W) -> i32\n    let r: ref/W during a = a\n" +
            "    func keep(slot: uniq/Array<ref/i32 during r.s>, v: ref/i32) => slot@follow.append(v)\n    return 0\npublic func main() => ()\n",
        Unproven,
        "v)")] // R7-O3 O3-A (Q13: BU-56's located limit at r.s): r.s is r's region slot, fixed in keep with no premise for v (SPEC 15.3.4).
    [InlineData(NestedHead + "    func get(v: ref/i32 during w) -> i32 => v@follow\n    return 0\npublic func main() => ()\n", InvalidOrigin, "w)")]
    [InlineData(NestedHead + "    func get(v: ref/i32 during w.zz) -> i32 => v@follow\n    return 0\npublic func main() => ()\n", InvalidOrigin, "zz)")]
    [InlineData(NestedHead + "    func get(v: ref/i32 during x.zz) -> i32 => v@follow\n    return 0\npublic func main() => ()\n", InvalidOrigin, "zz)")]
    [InlineData(NestedHead + "    let put = func [] " + PutSignatureBoth + NestedValid, null, null)]
    [InlineData(NestedHead + "    let put = func [] " + PutSignatureStore + NestedStore, Unproven, "v)")]
    public void AnEnclosingContractOriginOrAClosureHeaderKeepsItsJudgment(string source, string? code, string? at)
    {
        var errors = ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.Equal(code is null ? Array.Empty<string>() : [code], errors.Select(static x => x.Code));
        if (at is not null)
        {
            Assert.StartsWith(at, source[errors[0].Span.Start..], StringComparison.Ordinal);
        }
    }

    // SPEC 15.8.2, 15.6.3, 7.7.2 (DECISIONS R4-M126 P3-P5; PLAN G65's G6 and n2b): an environment binding is a Field of the call receiver's
    // referent, so a Borrow through a layer stored in it is also contained in the receiver Origin ρ (a nested bare entry's binding too), and
    // a Borrow of the binding itself lies in ρ under a borrowed receiver; storing either into an Origin of the enclosing body, or returning
    // it `during` one, is Unknown once the Closure is classified, Binding's one record. Before G65 the MIR accepted G6's stores
    // (g6a's use-after-free: one call stores `p[0]@uniq` into `*q`, the next appends to `p`), both pipelines the uncalled forms, and the
    // Borrows of `n` were Refuted. Each record stays beside an unrelated Binding error (SPEC 23.1.2).
    [Theory]
    [InlineData(G6a, "p[0]@uniq")]
    [InlineData(G6Single + "    var c = func [p@move, q@move] () -> i32\n        q@follow = p\n        return 0\n    _ = c()\n    _ = c()\n    return 0\n", "p\n")]
    [InlineData(G6Single + "    var c = func [p@move, q@move] () -> i32\n        q@follow = p\n        return 0\n    return 0\n", "p\n")]
    // The array form also shows g6a's use-after-free at `p.append(7)`, which the opaque node hid (R7-O1 H; Q13 rule 3: independent of
    // the relation, an independent record added to a rejected program).
    [InlineData(G6Array + "    var c = func [p@move, q@move] () -> i32\n        q@follow = p[0]@uniq\n        p.append(7)\n        q@follow@follow = 5\n        return 1\n    return c()\n", "p[0]@uniq", "p")]
    [InlineData("func use(p: uniq/i32) -> i32\n    var c = func [p@move] () -> uniq/i32 during p => p\n    return 0\n", "p\n")]
    [InlineData("func use(p: uniq/i32) -> i32\n    let c = func [p@move] () -> ref/i32 during p => p@follow@ref\n    return 0\n", "p@follow@ref")]
    [InlineData(LocalView + "    let c = func [u] () -> ref/i32 during u => u@follow@ref\n    return 0\n", "u@follow@ref")]
    [InlineData("func id<V>(x: V) -> V => x@move\n" + LocalView + "    var c = func [u] () -> uniq/i32 during u => id(u)\n    return 0\n", "id(u)")]
    [InlineData(LocalView + "    var outer = func [u] () -> i32\n        let inner = func [u] () -> uniq/i32 during u => u@move\n        return 0\n    return 0\n", "u@move")]
    [InlineData("func use(p: ref/i32) -> i32\n    let n: i32 = 1\n    let c = func [n] () -> ref/i32 during p => n@ref\n    return c()@follow\n", "n@ref")]
    [InlineData("func use(p: ref/i32) -> i32\n    let n: i32 = 1\n    let c = func [n] () -> ref/i32 during p => n@ref\n    return 0\n", "n@ref")]
    public void ABorrowThroughTheEnvironmentIsContainedInTheCallReceiver(string function, string at, string? conflict = null)
    {
        foreach (var beside in new[] { false, true })
        {
            var source = function + (beside ? "func unrelated() -> i32\n    let wrong: Missing = 1\n    return 0\n" : string.Empty) + "public func main() => ()\n";
            var records = ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
            var conflicts = records.Where(static x => x.Code == nameof(DiagnosticCode.ComparisonLoanConflict_Kd)).Select(static x => x.Text);
            Assert.Equal(conflict is null ? [] : [conflict], conflicts);
            var error = Assert.Single(records, static x => x.Code is not (nameof(DiagnosticCode.UnresolvedBinding_Kd) or nameof(DiagnosticCode.ComparisonLoanConflict_Kd)));
            Assert.Equal(Unproven, error.Code);
            Assert.StartsWith(at, source[error.Span.Start..], StringComparison.Ordinal);
            Assert.Equal((beside ? 2 : 1) + (conflict is null ? 0 : 1), records.Length);
        }
    }

    // SPEC 14.9.2 step 3, 15.8.2, 15.6.1 (PLAN G2058): a join of captured Places at a call is no one value: each source is borrowed at
    // the parameter, a Borrow of an environment binding in the call receiver as `n@ref` above, so `during static` needs the receiver to
    // outlive static (a9c); a parameter `during x` is the call's own (a9cv).
    [Theory]
    [InlineData("a9c", "kst32", "UnprovenOriginRelation_Kd: let c = func [n, m, b] () -> i32 => rr32(kst32(if b => n else => m))")]
    [InlineData("a9cv", "kf32", "")]
    public void AJoinOfCapturesIsBorrowedInTheCallReceiver(string form, string callee, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, CapturedJoin + $"    let c = func [n, m, b] () -> i32 => rr32({callee}(if b => n else => m))\n    return 0\npublic func main() => ()\n", records);

    // SPEC 23.1 (DECISIONS R4-M126 §8; 2c-3B reviews B2, F1): a record's end ρ shows as the closure's call receiver, related at the
    // Closure literal; a Borrow of an environment binding, whose Origin resolves to ρ at its use, stays the shown and related borrow (g65a,
    // SPEC 15.8.2's `invalid`, a local annotation's fit at its initializer, d1); G6's store (g6b) and n2b name ρ. Each was the Closure
    // literal's text. n2b's shorter end, `during u` in the inner signature, is the `let` local `u`'s own region named in a nested body
    // (SPEC 15.3.4; PLAN G492-a (ii)), shown as its omitted Origin (its value, "the borrow x", before).
    [Theory]
    [InlineData(EnvBorrow + "    let c = func [n] () -> ref/i32 during p => n@ref\n    return 0\n", "n@ref", "the borrow n@ref outlives p", "n@ref")]
    [InlineData(SpecInvalid, "other@ref", "the borrow other@ref outlives static", "other@ref")]
    [InlineData(LocalAnnotated, "n@ref", "the borrow n@ref outlives p", "n@ref")]
    [InlineData(LocalReturned, "r\n", "the borrow n@ref outlives p", "n@ref")]
    [InlineData(CallReturned, "pass(n@ref)", "the borrow n@ref outlives p", "n@ref")]
    [InlineData(TupleReturned, "t.0", "the borrow n@ref outlives p", "n@ref")]
    [InlineData(LocalStored, "r\n", "the borrow n@ref outlives p", "n@ref")]
    [InlineData(G6bStore, "p\n", "the closure's call receiver outlives p", "func [p@move, q@move]")]
    [InlineData(N2bStore, "u@move", "the closure's call receiver outlives the omitted Origin of u", "func [u] () -> i32")]
    public void ARecordNamingTheCallReceiverShowsTheClosure(string function, string at, string relation, string related)
    {
        var source = function + "public func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((Unproven, $"requires {relation}, which is not proven"), (error.Code, error.Label));
        Assert.StartsWith(at, From(error.Span), StringComparison.Ordinal);
        Assert.StartsWith(related, From(Assert.Single(error.Related!).Span), StringComparison.Ordinal);

        string From(SourceSpan? span) => span is { } value ? source[value.Start..] : string.Empty;
    }

    // SPEC 23.1, 3.6 (PLAN G922 envr Revision 2, ruling G922-42 C1): a call's receiver Borrow of a Closure literal's own temporary is
    // shown by the literal's text and related at the call, since no Borrow node supplies it; it was the closure's call receiver,
    // related at the literal (class 4).
    [Fact]
    public void ACallOfALiteralShowsItsReceiverBorrowByTheLiteral()
    {
        var source = "func outer(p: ref/i64) -> ref/i64 during p\n    let s: i64 = 1\n    return (func [s] () => s@ref)()\npublic func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics, static x => x.Code == Unsatisfied);
        Assert.Equal("requires the borrow func [s]() => s@ref outlives p, which is false", error.Label);
        Assert.StartsWith("(func [s] () => s@ref)()", source[Assert.Single(error.Related!).Span!.Value.Start..], StringComparison.Ordinal);
    }

    // SPEC 23.1, 15.6.5 (DECISIONS R4-M133, the owner's revised rule): a record shows and relates the Borrow that supplied its end, found
    // by identity with the atom the failing check recorded before resolution: of two environment Borrows the one the failing position
    // reads (a Tuple's element, a call's result `during y`); an implicit Borrow argument, shown by its text (directly, through a local,
    // stored, beside a body-local argument); a region's later assignment, its store and a meet's operand; and none when a moved capture's
    // Reborrow supplies ρ (G6's store beside an unrelated Borrow argument). A fit's record names the failing position's Type as its
    // destination, as every A5 row does (R7-O1 H, the Middle's F-H-7 (a); Binding's pending record named the fit's whole destination).
    // Each is its function's one record, also beside an unrelated Binding error (SPEC 23.1.2).
    [Theory]
    [InlineData(TwoEnv + "    let c = func [n, m] () -> ref/i32 during p\n        let t = (n@ref, m@ref)\n        return t.1\n    return 0\n", "t.1", "the borrow m@ref", "m@ref", "ref/i32 during p")]
    [InlineData(TwoEnv + "    let c = func [n, m] () -> ref/i32 during p => second(n@ref, m@ref)\n    return 0\n", "second(n@ref, m@ref)", "the borrow m@ref", "m@ref", "ref/i32 during p")]
    [InlineData(G6SecondStore, "second(n@ref, p)", "the closure's call receiver", "func [p@move, q@move, n]", "uniq/i32 during p")]
    [InlineData(Pass + EnvBorrow + "    let c = func [n] () -> ref/i32 during p => pass(n)\n    return 0\n", "pass(n)", "the borrow n", "n", "ref/i32 during p")]
    [InlineData(Pass + EnvBorrow + "    let c = func [n] () -> ref/i32 during p\n        let r = pass(n)\n        return r\n    return 0\n", "r\n", "the borrow n", "n", "ref/i32 during p")]
    [InlineData(Pass + EnvStore + "    var c = func [q@move, n] () -> i32\n        q@follow = pass(n)\n        return 0\n    return 0\n", "pass(n)", "the borrow n", "n", "ref/i32 during p")]
    [InlineData(Second + EnvBorrow + "    let c = func [n] () -> ref/i32 during p\n        let k: i32 = 2\n        return second(k, n)\n    return 0\n", "second(k, n)", "the borrow n", "n", "ref/i32 during p")]
    [InlineData(EnvBorrow + "    let c = func [n] () -> Option<ref/i32 during p>\n        let o: Option<ref/i32> = .Some(n@ref)\n        return o\n    return 0\n", "o\n", "the borrow n@ref", "n@ref", "ref/i32 during p")]
    [InlineData(EnvBorrow + "    let c = func [n] () -> (ref/i32 during p, i32)\n        let t = (n@ref, 1)\n        return t\n    return 0\n", "t\n", "the borrow n@ref", "n@ref", "ref/i32 during p")]
    [InlineData(OptionStoreInto, "o\n", "the borrow n@ref", "n@ref", "ref/i32 during p")]
    public void ARecordShowsTheBorrowThatSuppliedItsEnd(string function, string at, string longer, string related, string destination)
    {
        foreach (var beside in new[] { false, true })
        {
            var source = function + (beside ? "func unrelated() -> i32\n    let wrong: bool = 3\n    return 0\n" : string.Empty) + "public func main() => ()\n";
            var records = DiagnosticCorpus.Check(source).Diagnostics;
            Assert.Equal(beside ? 2 : 1, records.Length);
            AssertSuppliedRecord(source, Assert.Single(records, static x => x.Code != nameof(DiagnosticCode.TypeMismatch_Kd)), at, longer, related, destination);
        }
    }

    // The same for a region's chain, which the MIR judges since it decides acceptance (R6-check H5, DECISIONS R5-M185): a region's later
    // assignment, its store and a meet's operand, each its function's one record.
    [Theory]
    [InlineData(EnvBorrow + "    let c = func [n, p] () -> ref/i32 during p\n        var r = p\n        r = n@ref\n        return r\n    return 0\n", "r\n", "the borrow n@ref", "n@ref", "ref/i32 during p")]
    [InlineData(RegionStore, "r\n", "the borrow n@ref", "n@ref", "ref/i32 during p")]
    [InlineData(RegionMeet, "r\n", "the borrow n@ref", "n@ref", "ref/i32 during p")]
    public void ARegionsRecordShowsTheBorrowThatSuppliedItsSource(string function, string at, string longer, string related, string destination)
    {
        var source = function + "public func main() => ()\n";
        AssertSuppliedRecord(source, Assert.Single(DiagnosticCorpus.Check(source).Diagnostics), at, longer, related, destination);
    }

    // SPEC 23.1, 15.3.3, IMPL A.4 (D-932): a returned Place k Tuple elements below a local names the Borrow the local's initializer
    // holds at every depth (RootLocal has no bound of its own: SyntaxNesting's), `the borrow n@ref`, with two related locations, both
    // at `n@ref`: the borrow that created the loan (R7-O1 H) and the origin; a 64-step bound named `the borrow n` at the Place itself
    // from k = 64. A generic body (Layout's 64-level window).
    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    public void ADeepPlaceOfALocalNamesTheBorrowItsInitializerHolds(int k)
    {
        var source = $"func use<T>(p: ref/i32) -> ref/i32 during p\n    let n: i32 = 1\n    let h0 = {new string('(', k)}n@ref{string.Concat(Enumerable.Repeat(", 0)", k))}\n" +
            $"    return h0{string.Concat(Enumerable.Repeat(".0", k))}\npublic func main() => ()\n";
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics, x => x.Span!.Value.Start == source.IndexOf("h0.", StringComparison.Ordinal));
        Assert.Equal((Unsatisfied, "requires the borrow n@ref outlives p, which is false"), (error.Code, error.Label));
        var borrow = source.IndexOf("n@ref", StringComparison.Ordinal);
        Assert.Equal([("borrow", borrow), ("origin", borrow)], error.Related!.Select(static x => (x.Role, x.Span!.Value.Start)));
    }

    // SPEC 23.1, 15.3.3 (DECISIONS R4-M133): a local clause over an environment Borrow names the Borrow its end resolves to through the
    // local's declaration, before the receiver (the Supplier): directly, through a moved local and at the clause's second slot; the
    // plain and Consuming twins name it too. An implicit Borrow of a Field shows by its Place, `s.f`, plain or through the environment.
    // Each is its function's one record, A5's since R7-O1 H (the twin A5 had beside Binding's record at the clause or the `return` is
    // gone with Binding's), also beside an unrelated Binding error (SPEC 23.1.2).
    [Theory]
    [InlineData(ClauseOverEnv, Unproven, "H.init(n@ref)", "the borrow n@ref", "n@ref", null)]
    [InlineData(ClauseOverMovedLocal, Unproven, "h0@move", "the borrow n@ref", "n@ref", null)]
    [InlineData(ClauseOverSecondEnv, Unproven, "H2.init(n@ref, m@ref)", "the borrow m@ref", "m@ref", null)]
    [InlineData(ClauseOverPlain, Unsatisfied, "H.init(n@ref)", "the borrow n@ref", "n@ref", null)]
    [InlineData(ClauseOverSecondPlain, Unsatisfied, "H2.init(n@ref, m@ref)", "the borrow m@ref", "m@ref", null)]
    [InlineData(ClauseOverEnvConsuming, Unsatisfied, "H.init(n@ref)", "the borrow n@ref", "n@ref", null)]
    [InlineData(ImplicitFieldPlain, Unsatisfied, "pass(s.f)", "the borrow s.f", "s.f", "ref/i32 during p")]
    [InlineData(ImplicitFieldEnv, Unproven, "pass(s.f)", "the borrow s.f", "s.f", "ref/i32 during p")]
    public void AClauseOrFieldRecordShowsTheBorrowThatSuppliedItsEnd(string function, string code, string at, string longer, string related, string? destination)
    {
        foreach (var beside in new[] { false, true })
        {
            var source = function + (beside ? "func unrelated() -> i32\n    let wrong: bool = 3\n    return 0\n" : string.Empty) + "public func main() => ()\n";
            var records = DiagnosticCorpus.Check(source).Diagnostics;
            Assert.Equal(beside ? 2 : 1, records.Length);
            var error = Assert.Single(records, x => x.Code != nameof(DiagnosticCode.TypeMismatch_Kd));
            var verdict = code == Unproven ? "not proven" : "false";
            Assert.Equal((code, $"requires {longer} outlives p, which is {verdict}"), (error.Code, error.Label));
            Assert.StartsWith(at, source[error.Span!.Value.Start..], StringComparison.Ordinal);
            Assert.StartsWith(related, source[error.Related![0].Span!.Value.Start..], StringComparison.Ordinal);
            Assert.Equal(destination ?? "declared", destination is null ? error.Reason![3].Value : error.Reason![4].Value);
        }
    }

    // SPEC 10.2, 23.1, DIAGNOSTICS "a call's implicit Borrow of an argument" (PLAN G265, R7-P1; BU's 2c-3B re-check 3, g7 00 and g6 13):
    // a value call borrows its argument as a named call does, so its record is the named call's, the implicit Borrow `m` or `n` related,
    // plainly and through the environment. Each row: the named call (a declared `f`) and the value call (a local Closure `f`). Both hold
    // on dev 43fc18f6c (G265's two symptoms no longer occur): guard rows for R7-P3 and P10.
    [Theory]
    [InlineData("guard", "g265-plain", "func f(x: ref/i32) -> ref/i32 during x => x\nfunc use(p: ref/i32) -> ref/i32 during p\n    let m: i32 = 1\n    return f(m)\n", "func use(p: ref/i32) -> ref/i32 during p\n    let m: i32 = 1\n    let f = func (x: ref/i32) -> ref/i32 during x => x\n    return f(m)\n")]
    [InlineData("guard", "g265-env", "func f(x: ref/i32) -> ref/i32 during x => x\nfunc use(p: ref/i32) -> i32\n    let n: i32 = 1\n    let c = func [n] () -> ref/i32 during p => f(n)\n    return 0\n", "func use(p: ref/i32) -> i32\n    let n: i32 = 1\n    let f = func (x: ref/i32) -> ref/i32 during x => x\n    let c = func [n, f] () -> ref/i32 during p => f(n)\n    return 0\n")]
    [InlineData("guard", "g265-explicit", "func f(x: ref/i32) -> ref/i32 during x => x\nfunc use(p: ref/i32) -> ref/i32 during p\n    let m: i32 = 1\n    return f(m@ref)\n", "func use(p: ref/i32) -> ref/i32 during p\n    let m: i32 = 1\n    let f = func (x: ref/i32) -> ref/i32 during x => x\n    return f(m@ref)\n")]
    public void AValueCallShowsItsImplicitBorrowAsANamedCallDoes(string unit, string form, string named, string value)
    {
        var (fromNamed, fromValue) = (Shown(named), Shown(value));
        Assert.True(fromNamed.Length != 0 && fromNamed == fromValue, $"{form} [{unit}]: named [{fromNamed}], value [{fromValue}]");

        static string Shown(string function)
        {
            var source = function + "public func main() => ()\n";
            return string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {Text(source, x.Span)} {x.Label} <- {string.Join(", ", (x.Related ?? []).Select(r => Text(source, r.Span)))}"));
        }

        static string Text(string source, SourceSpan? span) => span is { } at ? source.Substring(at.Start, at.Length) : string.Empty;
    }

    // SPEC 23.1.2, DIAGNOSTICS (DECISIONS R4-M133; reviews B1, F3): a pending relation is recorded as a binding-time fit is: a local
    // annotation's fit at its initializer, under a Consuming receiver too (d3, Refuted; and d1 above), and a failure that no chain refutes
    // in a failed Origin environment a dependent of that failure only when a repair of the failed clause could prove it (DECISIONS BU-69;
    // b1: `p outlives zz`'s repairs `p outlives static` and `p outlives q`, and the form with no clause, all report the Unknown at `p`).
    // They were at the whole declaration and an independent record. Since R7-O1 H the pending relation is a row A5 judges, its one record
    // at the initializer (H11b D5); d3's MovedPlace_Kd and A5's twin at the declaration are gone: SPEC 7.7.2 makes each environment
    // binding a local of the call, so moving `t` out leaves `n` initialized, and that record was false, read through the opaque node
    // (Q13, a false record removed; on dev Z16 removes it too: the declaration keeps its initializer's Borrow, G147 ruling 5).
    [Theory]
    [InlineData(LocalAnnotatedConsuming, Unsatisfied + " n@ref")]
    [InlineData(FailedClauseStore, "MissingOriginBinding_Kd zz; UnprovenOriginRelation_Kd p")]
    public void APendingRelationIsRecordedAsABindingTimeFit(string function, string records)
    {
        var source = function + "public func main() => ()\n";
        Assert.Equal(records, string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {Text(x.Span)}")));

        string Text(SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
    }

    // SPEC 15.6.3, 23.1.2 (the package's r1a–r1c; R4's 2c-3B review O2): a result `during p` through the environment is Unknown in the
    // body (its record at the returned value). Its calls bind (DECISIONS R4-M152), and in a program Binding rejects no gate runs, so the
    // body's record is the program's one; R1's located Unsupported_Kd at each call went with R1.
    [Theory]
    [InlineData("    var c = func [p@move] () -> uniq/i32 during p => p\n    let a = c()\n    let b = c()\n    a@follow = 1\n    b@follow = 2\n", "p\n")]
    [InlineData("    var c = func [p@move] () -> uniq/i32 during p => p\n    let a = c()\n    a@follow = 1\n", "p\n")]
    [InlineData("    let c = func [p@move] () -> ref/i32 during p => p@follow@ref\n    let a = c()\n    let m = c@move\n    return a@follow\n", "p@follow@ref")]
    public void AResultThroughTheEnvironmentKeepsTheBodysRecordAsItsOne(string body, string at)
    {
        var source = "func use(p: uniq/i32) -> i32\n" + body + (body.Contains("return", StringComparison.Ordinal) ? string.Empty : "    return 0\n") + "public func main() => ()\n";
        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(Unproven, record.Code);
        Assert.StartsWith(at, source[record.Span!.Value.Start..], StringComparison.Ordinal);
    }

    // The valid twins (DECISIONS R4-M126 §1): under `owner/Self` ρ is no borrow, so a Reborrow through a captured reference keeps its Origin
    // (t4e, t4f, the Consuming outer of n2b, a result over it, which ρ never makes call-local); a nested exclusive slot entry, a Consuming
    // body's nested entry and SPEC 7.7.3's example; D-13's three forms under Shared and Exclusive receivers (its `swap` and its store over
    // `let` locals: each capture's region is carried, read at its value p, SPEC 15.6.5's Closure sentence; R7-O2 A1, the owner's O-443 (a),
    // returning the rows Q-542 rejected under O-261 Q1 (a), PLAN G1105); a nested bare entry of a pair
    // capture, whose binding meets ρ on the pair layer's outer slot. A call whose relations need the receiver's well-formedness, `p outlives
    // ρ` (SPEC 15.6.1, 15.8.2; DECISIONS R4-M152, PLAN G270: a premise of the body, R2 of its receiver input): an exclusive input with its
    // clause (also in a nested Closure and through a local Reborrow), and the contextual parts over a captured Borrow that a call judging
    // every position of its inputs reaches (G216 (a)'s probes r03-r06, s04).
    [Theory]
    [InlineData(Consume + LocalView + "    let t = \"a\"\n    let c = func [u, t@move] () -> uniq/i32 during u\n        consumeText(t@move)\n        return u\n    return 0\n")]
    [InlineData(Consume + LocalView + "    let t = \"a\"\n    let c = func [u@move, t@move] () -> uniq/i32 during u\n        consumeText(t@move)\n        return u\n    return 0\n")]
    [InlineData(Consume + LocalView + "    let t = \"a\"\n    var outer = func [u, t@move] () -> i32\n        consumeText(t@move)\n" +
        "        let inner = func [u] () -> uniq/i32 during u => u@move\n        return 0\n    return 0\n")]
    [InlineData(Consume + LocalView + "    let t = \"a\"\n    let c = func [u, t@move] ()\n        consumeText(t@move)\n        return u@follow@ref\n    return 0\n")]
    [InlineData("func use() -> i32\n    var count: i32 = 0\n    var outer = func [var count] () -> i32\n        var inner = func [count@uniq] () => count@follow += 1\n" +
        "        inner()\n        return count\n    return outer()\n")]
    [InlineData(Resource + "func use() -> i32\n    let count: i32 = 0\n    let item = makeResource()\n    let outer = func [var count, item@move] () -> i32\n" +
        "        var inner = func [count@uniq] () => count@follow += 1\n        inner()\n        consume(item@move)\n        return count\n    return outer@move()\n")]
    [InlineData(Resource + "func use() -> i32\n    let count: i32 = 0\n    var next = func [var count] () -> i32\n        count += 1\n        return count\n" +
        "    let first = next()\n    let item = makeResource()\n    let take = func [item@move] () => item@move\n    let taken = take@move()\n    return first\n")]
    [InlineData("func swap<T>(x: uniq/T, y: uniq/T) => ()\nfunc use(p: ref/i32) -> i32\n    let a = p\n    let b = p\n    var c = func [var a, var b] () -> ()\n" +
        "        swap(a@uniq, b@uniq)\n    c()\n    return 0\n")]
    [InlineData("func same<T>(x: ref/T, y: ref/T) => ()\nfunc use(p: ref/i32) -> i32\n    let a = p\n    let b = p\n    let c = func [a, b] () -> ()\n" +
        "        same(a@ref, b@ref)\n    c()\n    return 0\n")]
    [InlineData("func use(p: ref/i32) -> i32\n    let a = p\n    let r = p\n    var c = func [var a, r] () -> ()\n        let q = a@uniq\n        q@follow = r\n    c()\n    return 0\n")]
    [InlineData("func use(p: ref/i32) -> i32\n    let a = p\n    let r = p\n    let c = func [a, r] () -> i32\n        let q = a@ref\n        let v = q@follow\n" +
        "        return v@follow + r@follow\n    return c()\n")]
    [InlineData("func use(p: ref/i32) -> i32\n    let a: Option<ref/i32 during p> = .Some(p)\n    let c = func [a] () -> i32\n        let q = a@ref\n        let w = q@follow\n" +
        "        return 0\n    return c()\n")]
    [InlineData("func use<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    var h = func [value] () -> ()\n        var g = func [value] () -> ()\n" +
        "            let local = value\n            _ = local\n        g()\n    h()\n")]
    [InlineData("func use<s/T>(value: s/T) -> ()\n    s is ref or uniq\n    T is Copy\n    var h = func [value] () -> ()\n        var g = func [value] () -> ()\n" +
        "            let local = value\n            _ = local\n        g()\n    h()\n")]
    [InlineData(ExclusiveClause + "func use(p: ref/i32) -> i32\n    let a = p\n    var c = func [var a] () -> ()\n        fu(a@uniq)\n    c()\n    return 0\n")]
    [InlineData(ExclusiveClause + "func use(p: ref/i32) -> i32\n    let a = p\n    var c = func [var a] () -> ()\n        var d = func [var a] () -> ()\n" +
        "            fu(a@uniq)\n        d()\n    c()\n    return 0\n")]
    [InlineData(ExclusiveClause + "func use(p: ref/i32) -> i32\n    let a = p\n    var c = func [var a] () -> ()\n        let r = a@uniq\n        fu(r)\n    c()\n    return 0\n")]
    [InlineData("func same3<T>(x: Option<ref/T during c>, y: ref/T during c) => ()\n" + TwoCaptures + "    let f = func [a, b] () -> ()\n        same3(.Some(a@ref), b@ref)\n" + CallF)]
    [InlineData("func swap3<T>(x: Option<uniq/T during c>, y: uniq/T during c) => ()\n" + TwoCaptures + "    var f = func [var a, var b] () -> ()\n" +
        "        swap3(.Some(a@uniq), b@uniq)\n" + CallF)]
    [InlineData("func same4<T>(x: (ref/T during c, Option<ref/T during c>), y: ref/T during c) => ()\n" + TwoCaptures + "    let f = func [a, b] () -> ()\n" +
        "        same4((a@ref, .None), b@ref)\n" + CallF)]
    [InlineData("func same5<T>(x: [2 of Option<ref/T during c>], y: ref/T during c) => ()\n" + TwoCaptures + "    let f = func [a, b] () -> ()\n" +
        "        same5([.Some(a@ref), .None], b@ref)\n" + CallF)]
    [InlineData("func same9<T>(x: [2 of (ref/T during c, Option<ref/i32 during c>)]) => ()\n" + TwoCaptures + "    let f = func [a, b] () -> ()\n" +
        "        same9([(a@ref, .None), (b@ref, .None)])\n" + CallF)]
    public void AReceiverContainmentTheBodyNeedsNotStaysValid(string function)
    {
        Assert.Empty(ContextualCaptureTest.PublishedRecords(function + "public func main() => ()\n"));
    }

    // The receiver's well-formedness (DECISIONS R4-M152, PLAN G270) gives only that each Origin stored in the environment outlives ρ: two
    // captured references of independent Origins are not equal (`swap` and `swap3` instantiate one `T`), and a Borrow of a Closure local
    // stored into an environment binding does not outlive that binding's Origin. Under `owner/Self` the receiver is the environment by
    // value, with no ρ, so a captured reference returned as a static one stays Unproven (BU's own3, the guard's twin). Each keeps its
    // record.
    [Theory]
    [InlineData(
        "func swap<T>(x: uniq/T, y: uniq/T) => ()\n" + IndependentCaptures + "    var c = func [var a, var b] () -> ()\n        swap(a@uniq, b@uniq)\n" +
            "    c()\n    return 0\n",
        "b@uniq")]
    [InlineData(
        "func swap3<T>(x: Option<uniq/T during c>, y: uniq/T during c) => ()\n" + IndependentCaptures + "    var c = func [var a, var b] () -> ()\n" +
            "        swap3(.Some(a@uniq), b@uniq)\n    c()\n    return 0\n",
        "a@uniq")]
    [InlineData(
        ExclusiveClause + "func use(p: ref/i32) -> i32\n    let a = p\n    var c = func [var a] () -> ()\n        let local: i32 = 1\n" +
            "        var l = local@ref\n        fu(l@uniq)\n        a = l\n    c()\n    return 0\n",
        "l\n")]
    [InlineData(
        Consume + "func use(p: ref/i32) -> i32\n    let a = p\n    let t = \"t\"\n    let c = func [a, t@move] () -> ref/i32\n        consumeText(t@move)\n" +
            "        return a\n    _ = c@move()\n    return 0\n",
        "a\n")]
    public void TheReceiversWellFormednessProvesOnlyItsStoredOrigins(string function, string at)
    {
        var source = function + "public func main() => ()\n";
        var records = ContextualCaptureTest.PublishedRecords(source);
        Assert.Contains(records, x => x.Code is nameof(DiagnosticCode.UnprovenOriginRelation_Kd) or nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) &&
            source[x.Span.Start..].StartsWith(at, StringComparison.Ordinal));
    }

    // D-13's Option form under an Exclusive receiver and g6c, G6's Consuming control, hold by SPEC: Binding and the MIR accept them.
    [Theory]
    [InlineData(OptionStore)]
    [InlineData(G6c)]
    public void AReceiverContainmentThatHoldsIsAccepted(string function)
    {
        var c = VerifiedSpecExampleTest.Bind(function + "public func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.DoesNotContain(MirTargetSide.MirSide(c), static x => DiagnosticEntries.TryGet(x.Code, out var entry) && entry.Severity == DiagnosticSeverity.Error);
    }

    // DECISIONS R4-M126 §2.5: a pending relation waits for its Closure's classification, which runs on every path that bound the body:
    // beside a failed parameter Type or a failed result (a), the two early returns after the body, also with a pair-layer capture its
    // bare use marks (the receiver from the mark, 2c-2's review N5), for a closure argument bound under a consultation (d), and again
    // after a warm rebind, its record is one, located at its value.
    [Theory]
    [InlineData(G6Single + "    var c = func [p@move, q@move] (z: Missing) -> i32\n        q@follow = p\n        return 0\n    return 0\n", 2)]
    [InlineData(G6Single + FailedResult + "    return 0\n", 2)]
    [InlineData(MarkedHead + "    var c = func [value, p@move, q@move] (z: Missing) -> ()\n        let local = value\n        _ = local\n        q@follow = p\n", 2)]
    [InlineData(MarkedHead + "    var c = func [value, p@move, q@move] (k: bool)\n        let local = value\n        _ = local\n" + FailedReturns, 2)]
    [InlineData(ConsultedStore, 2)] // With `return value`'s TransferRequired_Kd (R6-check H1; Q13, a record added on a rejected program).
    public void APendingRelationIsJudgedOnceOnEveryPathThatBindsTheBody(string function, int count)
    {
        var source = function + "public func main() => ()\n";
        var records = ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Equal(count, records.Length);
        var error = Assert.Single(records, static x => x.Code == Unproven);
        Assert.StartsWith("p\n", source[error.Span.Start..], StringComparison.Ordinal);

        var c = MinimalEmissionTest.Analyze(source);
        var first = c.Binding.Issues.Select(static x => $"{x.Code} {x.Node.Span.Start}").Order(StringComparer.Ordinal).ToArray();
        c.Bind();
        Assert.Equal(first, c.Binding.Issues.Select(static x => $"{x.Code} {x.Node.Span.Start}").Order(StringComparer.Ordinal).ToArray());
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPendingRelationsAllocateNothing()
    {
        var nested = LocalView.Replace("use", "nested", StringComparison.Ordinal) + "    let t = \"a\"\n    var outer = func [u, t@move] () -> i32\n" +
            "        consumeText(t@move)\n        let inner = func [u] () -> uniq/i32 during u => u@move\n        return 0\n    return 0\n";
        var c = MinimalEmissionTest.Analyze(G6c + nested + "public func main() => ()\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmEnvironmentBorrowsAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.EnvironmentBorrows);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // SPEC 3.5.1, 8.14, 7.7.2, 15.6.3, 15.8.2 (DECISIONS BU-27's amendment, PLAN G254 (G254a)): a bare Place storing a pair layer whose
    // per-case plan Reborrows the layer in an exclusive case is Reborrowed in its own Semantics, its outer-Origin slot met with the layers
    // that reach it (the call receiver for an environment binding, an exclusive layer for `h@follow`), so a store, a call argument, an
    // annotated or joined result and a generic call's result over it are `UnprovenOriginRelation_Kd` at the use, as their concrete twins
    // over `uniq/T` are (Q17 class 1; uaf-PU is the program whose second call read a freed element before). Their valid twins stay
    // accepted (a local use, an inferred result, a Consuming call, the parameter itself, a shared-only set, a Reborrow into an unannotated
    // local). Beside a `var` pair local, an independent relation keeps its record (e1, e2, w1: a write through the local; g2: a callee's
    // own Origin sharing the slot's atom; tl2; w1's record sits at its initializer, as its concrete twin's, since G758 opens the
    // referent's slot too). A `var` local's pair slot is a region of the local (PLAN G758, which removed G254a's
    // interim `Unsupported_Kd`), so a Reborrow assigned or passed into it from another Origin is valid (qb1, qb3, qb-cl, qbp-put, qb4: two
    // chains, tl1).
    // G254b (SPEC 8.1.1, 8.15.2, 15.3.5, 15.6.5): in the owner case `s/X` is `X`, so where the owner case's `X` Reborrows a nested
    // `uniq/U during b` reached through `h`'s `c`, that Reborrow is met with `c` under the owner case's own reach (o1-own: the owner case
    // selects a root), and a fit needing `c outlives b` is the use's `UnprovenOriginRelation_Kd`, as the concrete twin cu-rt's (o1-*,
    // e-pay-r, v-call-r). Beside an invariant admitted case (`owner or uniq`, `owner or raw`) no one Type carries it once the reach
    // shortens the target: G254c's located Unsupported_Kd at the selected input, its Place Resolved (SPEC 23.1.1, 23.1.2), so every
    // other case's record stands beside it (o1u-rt, u-arg2, mix-rt; e-pay-nc, two-pay-u). It closes the invalid forms (o1u-rt-ab, u-id,
    // rw-rt, rw-id, u-val, v-call-u, u-enum, e-pay-u, j-u-rt; an inferred payload, pay-inf-u-rt2; a fixed payload once, fix-pay-u; a
    // Closure literal's body, cl-par-u-rt; a Closure body through a captured concrete `uniq`, d-rw-clh-st, d-ur-clh-st; an unreachable
    // source, unr-u-rt) and reduces the valid ones (O-515 (a): o1u-loc, u-arg, rw-loc, rw-arg, o1u-dis, mix-loc, sb2-loc, j-u-v,
    // pay-inf-u2; a waiting Closure argument once, run-u-loc; a selected candidate's input, which no trial records, ov-sel2). A receiver (SPEC 7.3: rcv-o1v, pr-get, pr-set2) and a value read (vr-u, vr-val) are no such
    // Reborrow, and rcv-o1's record stays alone. Such a layer is not captured (BU-184's row (1), families
    // and the rule's limit): a located Unsupported_Kd at the entry (o1u-cl-loc, rw-cl-loc; n-o1u, n-o1u-i at the outer entry). Another
    // is captured and its body's uses named (o1-cl-st, n-o1: two chains; o1-cl-loc, n-o1-v; cap-let-r: a `let` Closure whose bare use
    // Reborrows in the owner case makes its call Exclusive, `InvalidAssignment_Kd` as its concrete twin's, SPEC 7.7.3). Each row: every
    // record.
    [Theory]
    [InlineData("st-PU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is uniq\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is uniq\n    var g = func [value, q@move] () -> i32\n        q@follow = value\n        return 0\n    return g()\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd value")]
    [InlineData("kp-PRU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is ref or uniq\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is ref or uniq\n    var g = func [value, q@move] () -> i32\n        keep(value, q)\n        return 0\n    return g()\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd value")]
    [InlineData("rt-POU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is owner or uniq\n    U is Copy\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is owner or uniq\n    T is Copy\n    var g = func [value] () -> s/T during a => value\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd value")]
    [InlineData("lrt-PRU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is ref or uniq\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is ref or uniq\n    var g = func [value] () -> s/T during a\n        let local = value\n        return local\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd local")]
    [InlineData("d-st-PU", "func f<s/T>(value: s/T during a, q: uniq/(s/T during a), h: uniq/(s/T during a) during c) -> i32\n    s is uniq\n    q@follow = h@follow\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("p-id-PRU", "func id<V>(x: V) -> V => x@move\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is ref or uniq\n    var g = func [value] () -> s/T during a => id(value)\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd id(value)")]
    [InlineData("j-rt-PRU", "func f<s/T>(value: s/T during a, h: uniq/(s/T during a) during c, b: bool) -> s/T during a\n    s is ref or uniq\n    let r = if b => h@follow else => h@follow\n    return r\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd r")]
    [InlineData("d-kp-PRU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is ref or uniq\n    y@follow = x\nfunc f<s/T>(q: uniq/(s/T during a), h: uniq/(s/T during a) during c) -> ()\n    s is ref or uniq\n    keep(h@follow, q)\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("uaf-PU", "// G254 use-after-free probe, label: INVALID (SPEC 15.6.3, 15.8.2, 15.6.5): the first call stores a Reborrow of the captured\n// `value` (uniq case) contained in the call receiver into `*q: s/T during a`, UnprovenOriginRelation_Kd as the concrete twin uaf-cu.\n// If accepted, the second call passes two aliasing exclusive references to `both`, which reallocates through one and reads through\n// an element borrow of the other.\nfunc both(x: uniq/Array<i32>, y: uniq/Array<i32>) -> i32\n    let e = x[0]@uniq\n    var i: i32 = 0\n    while i < 1000\n        y.append(i)\n        i += 1\n    var junk: Array<i32> = []\n    var j: i32 = 0\n    while j < 4\n        junk.append(5555)\n        j += 1\n    return e@follow\n\nfunc use<s/T, F>(value: s/T during a, q: uniq/(s/T during a), f: F) -> i32\n    s is uniq\n    F is Callable<(uniq/T, uniq/T) -> i32>\n    var first = true\n    var c = func [value, q@move, f@move, var first] () -> i32\n        if first\n            q@follow = value\n            first = false\n            return 0\n        return f(value@follow@uniq, q@follow@follow@uniq)\n    _ = c()\n    return c()\n\npublic func main()\n    var arr: Array<i32> = [1, 2, 3]\n    var other: Array<i32> = [9]\n    var slot = other@uniq\n    let r = use(arr@uniq, slot@uniq, both)\n    if r == 1\n        Console.writeLine(\"read 1: no use-after-free visible\")\n    else\n        Console.writeLine(\"read a freed element: use-after-free\")\n", "UnprovenOriginRelation_Kd value")]
    [InlineData("e1-PRU", "func f<s/T>(value: s/T during a, x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during a\n    s is ref or uniq\n    var local = value\n    _ = local\n    return y\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd y")]
    [InlineData("e2-PRU", "func f<s/T>(value: s/T, other: s/T during b, q: uniq/(s/T)) -> ()\n    s is ref or uniq\n    var local = value\n    _ = local\n    q@follow = other\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd other")]
    [InlineData("w1-PU", "func f<s/T>(x: s/(s/T during a) during b, other: s/T during c) -> ()\n    s is uniq\n    var local = x\n    local@follow = other\n    _ = local\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd x")]
    [InlineData("g2-PU", "func f<s/T>(value: s/T during a, z: ref/i32 during b) -> ()\n    s is uniq\n    func need<V>(p: ref/i32 during a, k: V) -> () => ()\n    var local = value\n    need(z, local)\npublic func main()\n    Console.writeLine(\"p\")\n", "UnprovenOriginRelation_Kd z")]
    [InlineData("tl2-PRU", "func f<s/T>(value: s/T during a, x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during a\n    s is ref or uniq\n    var l1 = value\n    var l2 = value\n    _ = l1\n    _ = l2\n    return y\npublic func main()\n    Console.writeLine(\"p\")\n", "ComparisonLoanConflict_Kd value; UnprovenOriginRelation_Kd y")]
    [InlineData("loc-PU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is uniq\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is uniq\n    var g = func [value] () -> ()\n        let local = value\n        _ = local\n    g()\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("inf-PRU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is ref or uniq\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is ref or uniq\n    var g = func [value] () => value\n    let r = g()\n    _ = r\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("cons-POU", "func consumeText(text: string) => ()\nfunc keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is owner or uniq\n    U is Copy\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is owner or uniq\n    T is Copy\n    let t = \"a\"\n    var g = func [value, q@move, t@move] () -> i32\n        consumeText(t@move)\n        q@follow = value\n        return 0\n    return g@move()\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("nst-PU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is uniq\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is uniq\n    q@follow = value\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("nkp-PRU", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is ref or uniq\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is ref or uniq\n    keep(value, q)\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("st-PR", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is ref\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is ref\n    var g = func [value, q@move] () -> i32\n        q@follow = value\n        return 0\n    return g()\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("rt-POR", "func keep<r/U>(x: r/U during b, y: uniq/(r/U during b)) -> ()\n    r is owner or ref\n    U is Copy\n    y@follow = x\nfunc f<s/T>(value: s/T during a, q: uniq/(s/T during a)) -> i32\n    s is owner or ref\n    T is Copy\n    var g = func [value] () -> s/T during a => value\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("d-loc-PRU", "func f<s/T>(value: s/T during a, q: uniq/(s/T during a), h: uniq/(s/T during a) during c) -> i32\n    s is ref or uniq\n    let x = h@follow\n    _ = x\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("j-loc-PRU", "func f<s/T>(value: s/T during a, h: uniq/(s/T during a) during c, b: bool)\n    s is ref or uniq\n    let r = if b => h@follow else => value\n    _ = r\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("qb1-PRU", "func f<s/T>(value: s/T, other: s/T during a) -> ()\n    s is ref or uniq\n    var local = value\n    local = other\n    _ = local\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("qb3-PU", "func f<s/T>(value: s/T during a, h: uniq/(s/T during a) during c) -> ()\n    s is uniq\n    var local = value\n    local = h@follow\n    _ = local\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("qb-cl-PRU", "func f<s/T>(value: s/T, other: s/T) -> ()\n    s is ref or uniq\n    var h = func [value] (q: s/T) -> ()\n        var local = q\n        local = value\n        _ = local\n    h(other)\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("qbp-put-PU", "func put<U>(slot: uniq/U, y: U) -> () => slot@follow = y@move\nfunc f<s/T>(value: s/T during a, h: uniq/(s/T during a) during c) -> i32\n    s is uniq\n    var local = value\n    put(local@uniq, h@follow)\n    _ = local\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("qb4-PRU", "func f<s/T>(value: s/T during a, g: uniq/(uniq/(s/T during a) during c) during d) -> ()\n    s is ref or uniq\n    var local = value\n    local = g@follow@follow\n    _ = local\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("tl1-PRU", "func f<s/T>(value: s/T during a, h: uniq/(s/T during a) during c) -> ()\n    s is ref or uniq\n    var l1 = value\n    var l2 = value\n    l1 = h@follow\n    _ = l1\n    l2 = h@follow\n    _ = l2\npublic func main()\n    Console.writeLine(\"p\")\n", "")]
    [InlineData("o1-rt-t", "func f<s/T, t/V, U>(m: s/T, n: t/V, h: uniq/(s/(t/U during b) during a) during c) -> s/(t/U during b) during a\n    s is owner or ref\n    t is uniq\n    return h@follow\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("o1-d-st-t", "func f<s/T, t/V, U>(m: s/T, n: t/V, q: uniq/(s/(t/U during b) during a), h: uniq/(s/(t/U during b) during a) during c) -> ()\n    s is owner or ref\n    t is uniq\n    q@follow = h@follow\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("o1-rt-c", "func f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or ref\n    return h@follow\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("cu-rt", "func f<U>(h: uniq/(uniq/U during b) during c) -> uniq/U during b\n    return h@follow\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("o1-id-c", "func id<V>(x: V) -> V => x@move\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or ref\n    return id(h@follow)\n" + PrintMain, "UnprovenOriginRelation_Kd id(h@follow)")]
    [InlineData("o1-kp-c", "func keep<r/W, U>(n: r/W, x: r/(uniq/U during b) during a, y: uniq/(r/(uniq/U during b) during a)) -> ()\n    r is owner or ref\n    W is Copy\n    y@follow = x\nfunc f<s/T, U>(m: s/T, q: uniq/(" + NestedR + "), " + NestedH + ") -> ()\n    s is owner or ref\n    T is Copy\n    keep(m, h@follow, q)\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("o1-j-rt", "func f<s/T, U>(m: s/T, " + NestedH + ", k: bool) -> " + NestedR + "\n    s is owner or ref\n    let r = if k => h@follow else => h@follow\n    return r\n" + PrintMain, "UnprovenOriginRelation_Kd r")]
    [InlineData("o1-deep", "func f<s/T, t/V, U>(m: s/T, n: t/V, h: uniq/(s/(t/(uniq/U during d) during b) during a) during c) -> s/(t/(uniq/U during d) during b) during a\n    s is owner or ref\n    t is owner or ref\n    return h@follow\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("o1-enum", "func f<s/T, U>(m: s/T, q: uniq/(Option<" + NestedR + ">), " + NestedH + ") -> ()\n    s is owner or ref\n    q@follow = .Some(h@follow)\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("e-pay-r", "func f<s/T, U>(m: s/T, " + NestedH + ") -> Option<" + NestedR + ">\n    s is owner or ref\n    return .Some(h@follow)\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("o1-val", "func f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or ref\n    let g = func (x: " + NestedR + ") -> " + NestedR + " => x@move\n    return g(h@follow)\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("v-call-r", "func f<s/T, U>(m: s/T, " + NestedH + ", t: (" + NestedR + ") -> " + NestedR + ") -> " + NestedR + "\n    s is owner or ref\n    return t(h@follow)\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow")]
    [InlineData("o1u-loc", "func f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    let x = h@follow\n    _ = x\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("u-arg", "func take<V>(x: V) -> () => ()\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    take(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("rw-loc", "func f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or raw\n    let x = h@follow\n    _ = x\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("rw-arg", "func take<V>(x: V) -> () => ()\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or raw\n    take(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("o1u-dis", "func f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    _ = h@follow\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("mix-loc", NestedMix + " -> ()\n    s is owner or ref\n    t is owner or uniq\n    let x = h@follow\n    _ = x\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("sb2-loc", "func f<s/T, U>(m: s/T, h: uniq/(s/(s/(uniq/U during d) during b) during a) during c) -> ()\n    s is owner or uniq\n    let x = h@follow\n    _ = x\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("o1u-rt", "func f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or uniq\n    return h@follow\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow; Unsupported_Kd h@follow")]
    [InlineData("u-arg2", "func two<V>(x: V, y: ref/i32 during e) -> ref/i32 during e => y\nfunc f<s/T, U>(m: s/T, " + NestedH + ", y: ref/i32 during e) -> ref/i32 during a\n    s is owner or uniq\n    return two(h@follow, y)\n" + PrintMain, "UnprovenOriginRelation_Kd two(h@follow, y); Unsupported_Kd h@follow")]
    [InlineData("mix-rt", NestedMix + " -> s/(t/(uniq/U during d) during b) during a\n    s is owner or ref\n    t is owner or uniq\n    return h@follow\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow; Unsupported_Kd h@follow")]
    [InlineData("o1u-rt-ab", "func f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or uniq\n    origin c outlives a\n    return h@follow\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("u-id", "func id<V>(x: V) -> V => x@move\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or uniq\n    origin c outlives a\n    return id(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("rw-rt", "func f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or raw\n    return h@follow\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("rw-id", "func id<V>(x: V) -> V => x@move\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or raw\n    return id(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("u-val", "func f<s/T, U>(m: s/T, " + NestedH + ") -> " + NestedR + "\n    s is owner or uniq\n    origin c outlives a\n    let g = func (x: " + NestedR + ") -> " + NestedR + " => x@move\n    return g(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("v-call-u", "func f<s/T, U>(m: s/T, " + NestedH + ", t: (" + NestedR + ") -> " + NestedR + ") -> " + NestedR + "\n    s is owner or uniq\n    origin c outlives a\n    return t(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("u-enum", "func f<s/T, U>(m: s/T, q: uniq/(Option<" + NestedR + ">), " + NestedH + ") -> ()\n    s is owner or uniq\n    origin c outlives a\n    q@follow = .Some(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("e-pay-u", "func f<s/T, U>(m: s/T, " + NestedH + ") -> Option<" + NestedR + ">\n    s is owner or uniq\n    origin c outlives a\n    return .Some(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("e-pay-nc", "func f<s/T, U>(m: s/T, " + NestedH + ") -> Option<" + NestedR + ">\n    s is owner or uniq\n    return .Some(h@follow)\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow; Unsupported_Kd h@follow")]
    [InlineData("two-pay-u", "enum Two<V>\n    Pair(V, i32)\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    let t: Two<" + NestedR + "> = .Pair(h@follow, true)\n    _ = t\n" + PrintMain, "TypeMismatch_Kd .Pair(h@follow, true); UnprovenOriginRelation_Kd h@follow; Unsupported_Kd h@follow; TransferRequired_Kd t")]
    [InlineData("j-u-rt", "func f<s/T, U>(m: s/T, " + NestedH + ", k: bool) -> " + NestedR + "\n    s is owner or uniq\n    origin c outlives a\n    let r = if k => h@follow else => h@follow\n    return r\n" + PrintMain, "Unsupported_Kd h@follow; Unsupported_Kd h@follow")]
    [InlineData("pay-inf-u-rt2", "func f<s/T, U>(m: s/T, " + NestedH + ") -> Option<" + NestedR + ">\n    s is owner or uniq\n    origin c outlives a\n    let o = Option.Some(h@follow)\n    return o@move\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("pay-inf-u2", "func f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    let o = Option.Some(h@follow)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("fix-pay-u", "func f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    origin c outlives a\n    let o: Option<" + NestedR + "> = .Some(h@follow)\n    _ = o@move\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("ov-sel2", "func g(x: i32, y: i32) -> () => ()\nfunc g<V>(x: V, y: bool) -> () => ()\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    g(h@follow, true)\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("cl-par-u-rt", "func f<s/T, U>(m: s/T, " + NestedH + ") -> i32\n    s is owner or uniq\n    origin c outlives a\n    let g = func (v: uniq/(" + NestedR + ") during c) -> " + NestedR + " => v@follow\n    return 0\n" + PrintMain, "Unsupported_Kd v@follow")]
    [InlineData("unr-u-rt", "func f<s/T, U>(m: s/T, " + NestedH + ", value: " + NestedR + ") -> " + NestedR + "\n    s is owner or uniq\n    origin c outlives a\n    return value\n    return h@follow\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("run-u-loc", "func run<G>(g: G) -> ()\n    G is Callable<uniq, () -> ()>\n    return\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    run(func [h] () -> ()\n        let x = h@follow\n        _ = x\n    )\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("d-rw-clh-st", "func f<s/T, U>(m: s/T, " + NestedH + ", q: uniq/(" + NestedR + ")) -> i32\n    s is owner or raw\n    var g = func [h@move, q@move] () -> i32\n        q@follow = h@follow\n        return 0\n    return g()\n" + PrintMain, "Unsupported_Kd h@follow")]
    [InlineData("d-ur-clh-st", "func f<s/T, U>(m: s/T, " + NestedH + ", q: uniq/(" + NestedR + ")) -> i32\n    s is owner or uniq\n    var g = func [h@move, q@move] () -> i32\n        q@follow = h@follow\n        return 0\n    return g()\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow; UnprovenOriginRelation_Kd h@follow; Unsupported_Kd h@follow")]
    [InlineData("o1-loc", "func f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or ref\n    let x = h@follow\n    _ = x\n" + PrintMain, "")]
    [InlineData("o1-rtc2", "func f<s/T, U>(m: s/T, " + NestedH + ") -> s/(uniq/U during c) during c\n    s is owner or ref\n    return h@follow\n" + PrintMain, "")]
    [InlineData("o1-own", "func own<s/T>(value: s/(s/(uniq/i32 during a) during b) during c) -> s/(uniq/i32 during a) during b\n    s is owner or ref\n    return value@follow\n" + PrintMain, "")]
    [InlineData("o1u-root", "func f<s/T, U>(m: s/T, value: " + NestedR + ") -> " + NestedR + "\n    s is owner or uniq\n    return value\n" + PrintMain, "")]
    [InlineData("o1-arg", "func take<V>(x: V) -> () => ()\nfunc f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or ref\n    take(h@follow)\n" + PrintMain, "")]
    [InlineData("o1-dis", "func f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or ref\n    _ = h@follow\n" + PrintMain, "")]
    [InlineData("rcv-o1v", NodeMe + "func f<s/T>(m: s/T, h: uniq/(s/(uniq/Node during b) during a) during c) -> ()\n    s is owner or uniq\n    let k = h@follow.me()\n    k@follow = 1\n" + PrintMain, "")]
    [InlineData("rcv-o1", NodeMe + "func f<s/T>(m: s/T, h: uniq/(s/(uniq/Node during b) during a) during c, q: uniq/(uniq/i32 during b)) -> ()\n    s is owner or uniq\n    q@follow = h@follow.me()\n" + PrintMain, "UnprovenOriginRelation_Kd h@follow.me()")]
    [InlineData("vr-u", "func use(x: i32) -> () => ()\nfunc f<s/T>(m: s/T, h: uniq/(s/(uniq/i32 during b) during a) during c) -> ()\n    s is owner or uniq\n    use(h@follow)\n" + PrintMain, "")]
    [InlineData("vr-val", "func f<s/T>(m: s/T, h: uniq/(s/(uniq/i32 during b) during a) during c) -> ()\n    s is owner or uniq\n    let g = func (x: i32) -> () => ()\n    g(h@follow)\n" + PrintMain, "")]
    [InlineData("o1-cl-st", "func f<s/T, U>(m: s/T, value: " + NestedR + ", q: uniq/(" + NestedR + ")) -> i32\n    s is owner or ref\n    var g = func [value, q@move] () -> i32\n        q@follow = value\n        return 0\n    return g()\n" + PrintMain, "UnprovenOriginRelation_Kd value")]
    [InlineData("n-o1", "func f<s/T, t/V, U>(m: s/T, n: t/V, x: s/(t/U during b) during a) -> i32\n    s is owner or ref\n    t is uniq\n    var g = func [x] () -> i32\n        let k = func [x] () -> s/(t/U during b) during a => x\n        return 0\n    return g()\n" + PrintMain, "UnprovenOriginRelation_Kd x; UnprovenOriginRelation_Kd x")]
    [InlineData("o1-cl-loc", "func f<s/T, U>(m: s/T, value: " + NestedR + ") -> i32\n    s is owner or ref\n    var g = func [value] () -> ()\n        let local = value\n        _ = local\n    g()\n    return 0\n" + PrintMain, "")]
    [InlineData("o1u-cl-loc", "func f<s/T, U>(m: s/T, value: " + NestedR + ") -> i32\n    s is owner or uniq\n    var g = func [value] () -> ()\n        let local = value\n        _ = local\n    g()\n    return 0\n" + PrintMain, "Unsupported_Kd value")]
    [InlineData("rw-cl-loc", "func f<s/T, U>(m: s/T, value: " + NestedR + ") -> i32\n    s is owner or raw\n    var g = func [value] () -> ()\n        let local = value\n        _ = local\n    g()\n    return 0\n" + PrintMain, "Unsupported_Kd value")]
    [InlineData("n-o1u", "func f<s/T, U>(m: s/T, x: " + NestedR + ") -> i32\n    s is owner or uniq\n    var g = func [x] () -> i32\n        var k = func [x] () -> i32 => 0\n        return k()\n    return g()\n" + PrintMain, "Unsupported_Kd x")]
    [InlineData("n-o1u-i", "func f<s/T, U>(m: s/T, x: " + NestedR + ") -> i32\n    s is owner or uniq\n    var g = func [x] () -> i32\n        let k = func [x] () -> " + NestedR + " => x\n        return 0\n    return g()\n" + PrintMain, "Unsupported_Kd x")]
    [InlineData("j-u-v", "func f<s/T, U>(m: s/T, " + NestedH + ", k: bool) -> ()\n    s is owner or uniq\n    let r = if k => h@follow else => h@follow\n    _ = r\n" + PrintMain, "Unsupported_Kd h@follow; Unsupported_Kd h@follow")]
    [InlineData("pr-get", NodeTwice + "func f<s/T>(m: s/T, h: uniq/(s/(uniq/Node during b) during a) during c) -> i32\n    s is owner or uniq\n    return h@follow.twice\n" + PrintMain, "")]
    [InlineData("pr-set2", NodeVal + "func f<s/T>(m: s/T, h: uniq/(s/(uniq/Node during b) during a) during c) -> ()\n    s is owner or uniq\n    h@follow.val = 3\n" + PrintMain, "")]
    [InlineData("cap-let-r", "func f<s/T, U>(m: s/T, value: " + NestedR + ") -> i32\n    s is owner or ref\n    let g = func [value] () -> ()\n        let local = value\n        _ = local\n    g()\n    return 0\n" + PrintMain, "InvalidAssignment_Kd g")]
    [InlineData("n-o1-v", "func f<s/T, U>(m: s/T, x: " + NestedR + ") -> i32\n    s is owner or ref\n    var g = func [x] () -> i32\n        var k = func [x] () -> i32\n            let y = x\n            _ = y\n            return 0\n        return k()\n    return g()\n" + PrintMain, "")]
    public void APairLayerAcquiredByCaseIsReborrowedWithinTheLayersThatReachIt(string name, string source, string records)
    {
        _ = name;
        Assert.Equal(records, string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}")));
    }

    // G254c (SPEC 23.1.1, 23.1.2; DIAGNOSTICS rule 8): a located limit sets no node state, so every node stays Resolved; the summary
    // publishes it once at its Place and counts that Place limited, so a Bind whose only record it is rejected a part and is not complete.
    [Fact]
    public void ALocatedLimitLeavesItsPlaceResolvedAndTheBindIncomplete()
    {
        var c = MinimalEmissionTest.Analyze("func f<s/T, U>(m: s/T, " + NestedH + ") -> ()\n    s is owner or uniq\n    let x = h@follow\n    _ = x\n" + PrintMain);
        Assert.Equal((0, 0, 1, false), (c.Binding.Result.UnresolvedCount, c.Binding.Result.InvalidCount, c.Binding.Result.LimitedCount, c.Binding.Result.IsComplete));
        var issue = Assert.Single(c.Binding.Issues);
        Assert.Equal((DiagnosticCode.Unsupported_Kd, "h@follow", BindingState.Resolved), (issue.Code, issue.Node.ToString(), issue.Node.StateOf(c)));
    }

    // SPEC 15.6.5 ("the region is carried in turn"), 15.3.6 (RS-6a c3-3; PLAN G2191): a Closure nested in the one that carries x.s reads x.s's ceiling, a meet, as that
    // case's read of it: v.s, which states no candidate of its own (foln: x.s is (k.s and y)), and an open call's region without a source (can: t outlives at most
    // z), each stand in it as a nested body can read them. Labels: `artifacts/units/rs-6a/c3-3r/labels.md`.
    [Theory]
    [InlineData("foln-v", "    var m: Option<D{v}> = .None\n    var k0: Option<C{k}> = .None\n    let e1: Option<ref/(ref/i32 during k.s) during v.s> = .None\n    let e2: Option<ref/(ref/i32 during k.s) during z> = .None\n    let e3: Option<ref/(ref/i32 during k.s) during a1> = .None\n    let e4: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n", "y", true)]
    [InlineData("foln-i", "    var m: Option<D{v}> = .None\n    var k0: Option<C{k}> = .None\n    let e1: Option<ref/(ref/i32 during k.s) during v.s> = .None\n    let e2: Option<ref/(ref/i32 during k.s) during z> = .None\n    let e3: Option<ref/(ref/i32 during k.s) during a1> = .None\n    let e4: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n", "z", false)]
    [InlineData("can-v", "    var t = g4(.None)\n    let e1: Option<ref/(ref/i32 during z) during t> = .None\n    let e2: Option<ref/(ref/i32 during x.s) during (t and y)> = .None\n", "z", true)]
    [InlineData("can-i", "    var t = g4(.None)\n    let e1: Option<ref/(ref/i32 during z) during t> = .None\n    let e2: Option<ref/(ref/i32 during x.s) during (t and y)> = .None\n", "a1", false)]
    public void ANestedBodyReadsAnEnclosingRegionsCeiling(string form, string relations, string reader, bool valid)
    {
        var read = $"let e = func [h@move] (w: ref/i32 during {reader}) -> ref/i32 during x.s => w";
        var program = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
            "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\n" +
            $"func f(y: ref/i32, z: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{{x}}> = .None\n{relations}    let d = func [h@move] (c0: i32) -> i32\n        {read}\n        return 0\n    return 0\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, valid ? string.Empty : $"UnprovenOriginRelation_Kd: {read}");
    }

    // SPEC 15.6.5 ("in a nested body it is a fixed Origin equal to that candidate", each region it names read in turn), 15.3.6 (RS-7f c2,
    // R-7 and D1-D3, landing L3): a nested body reads an enclosing `let` region with a value per Semantics case as equal to that value in
    // each case (AddRegionPairs at its interning; Table.Binders, which reads an enclosing paired row by its own row, is E's one owner), so a
    // failing chain at it is its own record, not the located limit: ir-turn and b5-up-i (LIM before), the 16 g-*-clo2-* (all I by the
    // Middle's labels, the six named -v included; LIM before, no RS-6b cover assert in Debug), and tw-nf-v, tw-nc-v accepted (UOR before).
    // tw-n-clo-out-i is c2-1's guard. tw-ex-two-i, tw-ord-two-i (blind .85): where s is ref u.s has two unordered lower bounds, so no candidate, and nothing
    // shows that it outlives x.s; tw-ord-v (.80): x.s outlives each of its lower bounds. Labels:
    // `artifacts/units/rs-7/c2/a1-m/labels.tsv`, `r5/labels.tsv`, `impl-read-b`, `review-b5`, `review-b/twins`.
    [Theory]
    [InlineData("ir-turn-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<t/U>(h1: C, r: ref/i32, wr: (t/U during r) -> i32, wiu: t/U during r) -> i32\n    t is owner or ref\n    let a: (C{x}, (t/U during x.s) -> i32) = (h1@move, wr@move)\n    let b: C{u} = a.0@move\n    func d(w: ref/i32 during h1.s, z: Option<t/(ref/i32 during h1.s) during u.s>) -> ref/i32 during u.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ir-turn-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<t/U>(h1: C, r: ref/i32, wr: (t/U during r) -> i32, wiu: t/U during r) -> i32\n    t is owner or ref\n    let a: (C{x}, (t/U during x.s) -> i32) = (h1@move, wr@move)\n    let b: C{u} = a.0@move\n    func d(w: ref/i32 during h1.s) -> ref/i32 during u.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 8:61")]
    [InlineData("b5-up-i", "struct S {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(h: S, q: ref/i32, x: s/T during q) -> i32\n    s is owner or ref\n    let b: (S{u}, s/T during u.s) = (h@move, x@move)\n    func d(w: ref/i32 during u.s) -> ref/i32 during h.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 7:60")]
    [InlineData("tw-nf-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(h1: C, q: ref/i32, wq: (s/T during q) -> i32, wit: s/T during q) -> i32\n    s is owner or ref\n    let b: (C{u}, (s/T during u.s) -> i32) = (h1@move, wq@move)\n    func d(w: ref/i32 during h1.s, z: Option<s/(ref/i32 during h1.s) during u.s>) -> ref/i32 during u.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("tw-nf-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(h1: C, q: ref/i32, wq: (s/T during q) -> i32, wit: s/T during q) -> i32\n    s is owner or ref\n    let b: (C{u}, (s/T during u.s) -> i32) = (h1@move, wq@move)\n    func d(w: ref/i32 during h1.s) -> ref/i32 during u.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 7:61")]
    [InlineData("tw-nc-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(h1: C, q: ref/i32, wq: (s/T during q) -> i32, wit: s/T during q) -> i32\n    s is owner or ref\n    let b: (C{u}, (s/T during u.s) -> i32) = (h1@move, wq@move)\n    let d = func [] (w: ref/i32 during h1.s, z: Option<s/(ref/i32 during h1.s) during u.s>) -> ref/i32 during u.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("tw-nc-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(h1: C, q: ref/i32, wq: (s/T during q) -> i32, wit: s/T during q) -> i32\n    s is owner or ref\n    let b: (C{u}, (s/T during u.s) -> i32) = (h1@move, wq@move)\n    let d = func [] (w: ref/i32 during h1.s) -> ref/i32 during u.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 7:71")]
    [InlineData("tw-ex-two-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(h1: C, q: ref/i32, wq: (s/T during q) -> i32, wit: s/T during q) -> i32\n    s is owner or ref\n    var h: Option<C{x}> = .None\n    let b: (C{u}, (s/T during u.s) -> i32) = (h1@move, wq@move)\n    let e1: Option<ref/(ref/i32 during x.s) during u.s> = .None\n    let d = func [h@move] (w: ref/i32 during u.s) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 9:76")]
    [InlineData("tw-ord-two-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(h1: C, q: ref/i32, wq: (s/T during q) -> i32, wit: s/T during q, z: ref/i32) -> i32\n    s is owner or ref\n    origin h1.s outlives z\n    var h: Option<C{x}> = .None\n    let b: (C{u}, (s/T during u.s) -> i32) = (h1@move, wq@move)\n    let g2: Option<ref/(ref/i32 during u.s) during z> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during u.s> = .None\n    let e2: Option<ref/(ref/i32 during x.s) during z> = .None\n    let d = func [h@move] (w: ref/i32 during u.s) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 12:76")]
    [InlineData("tw-ord-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(h1: C, q: ref/i32, wq: (s/T during q) -> i32, wit: s/T during q, z: ref/i32) -> i32\n    s is owner or ref\n    origin h1.s outlives z\n    var h: Option<C{x}> = .None\n    let b: (C{u}, (s/T during u.s) -> i32) = (h1@move, wq@move)\n    let g2: Option<ref/(ref/i32 during u.s) during z> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during u.s> = .None\n    let e2: Option<ref/(ref/i32 during x.s) during z> = .None\n    let d = func [h@move] (w: ref/i32 during x.s) -> ref/i32 during h1.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("tw-n-clo-out-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(p1: ref/i32, p2: ref/i32, z: ref/i32, g1: (ref/i32 during p1) -> i32, g2: (ref/i32 during p2) -> i32, wz: (s/T during z) -> i32, wit: s/T during z) -> i32\n    s is owner or ref\n    origin z outlives p1\n    origin z outlives p2\n    let b0: (Option<C{x0}>, (ref/i32 during x0.s) -> i32, (ref/i32 during x0.s) -> i32, (s/T during x0.s) -> i32) = (.None, g1@move, g2@move, wz@move)\n    let b: (Option<C{x}>, (ref/i32 during x.s) -> i32) = (.None, b0.1@move)\n    let d = func [b@move] (w: ref/i32 during x.s) -> ref/i32 during z => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 10:74")]
    [InlineData("g-m-0-clo2-x-aq-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin a outlives q\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 14:61")]
    [InlineData("g-m-up-clo2-x-cqca-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin c outlives q\n    origin c outlives a\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 15:61")]
    [InlineData("g-m-up-clo2-x-aq-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin a outlives q\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 14:61")]
    [InlineData("g-m-up+dn-clo2-x-aqcqcdca-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xd: ref/i32 during d, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin a outlives q\n    origin c outlives q\n    origin c outlives d\n    origin c outlives a\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 16:19 | UnprovenOriginRelation_Kd 18:61")]
    [InlineData("g-m-up+dn-clo2-x-cqadcdca-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xd: ref/i32 during d, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin c outlives q\n    origin a outlives d\n    origin c outlives d\n    origin c outlives a\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 18:61")]
    [InlineData("g-ub-0-clo2-x-aqbq-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T, t/U>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin a outlives q\n    origin b outlives q\n    var mu = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (.None, .Some(mu), .Some(wb))\n    let e: Option<ref/i32 during y.s> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 16:61")]
    [InlineData("g-ub-up-clo2-x-aqbqcqca-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T, t/U>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin a outlives q\n    origin b outlives q\n    origin c outlives q\n    origin c outlives a\n    var mu = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (.None, .Some(mu), .Some(wb))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 16:47 | UnprovenOriginRelation_Kd 18:61")]
    [InlineData("g-ub-up-clo2-x-aqcqcacb-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T, t/U>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin a outlives q\n    origin c outlives q\n    origin c outlives a\n    origin c outlives b\n    var mu = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (.None, .Some(mu), .Some(wb))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 18:61")]
    [InlineData("g-ub-up+dn-clo2-x-aqbqcqadcd-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T, t/U>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c, xd: ref/i32 during d, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin a outlives q\n    origin b outlives q\n    origin c outlives q\n    origin a outlives d\n    origin c outlives d\n    var mu = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (.None, .Some(mu), .Some(wb))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 17:47 | UnprovenOriginRelation_Kd 18:19 | UnprovenOriginRelation_Kd 20:61")]
    [InlineData("g-ub-up+dn-clo2-x-aqbqcqadca-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T, t/U>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c, xd: ref/i32 during d, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin a outlives q\n    origin b outlives q\n    origin c outlives q\n    origin a outlives d\n    origin c outlives a\n    var mu = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (.None, .Some(mu), .Some(wb))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 17:47 | UnprovenOriginRelation_Kd 18:19 | UnprovenOriginRelation_Kd 20:61")]
    [InlineData("g-m-up-clo2-x-aqcq-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin a outlives q\n    origin c outlives q\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 15:61")]
    [InlineData("g-m-up-clo2-x-aqca-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin a outlives q\n    origin c outlives a\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 15:61")]
    [InlineData("g-m-up+dn-clo2-x-aqadca-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xd: ref/i32 during d, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin a outlives q\n    origin a outlives d\n    origin c outlives a\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 17:61")]
    [InlineData("g-m-up+dn-clo2-x-aqcqadcd-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c, xd: ref/i32 during d, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin a outlives q\n    origin c outlives q\n    origin a outlives d\n    origin c outlives d\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 18:61")]
    [InlineData("g-ub-up-clo2-x-aqbqcb-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T, t/U>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin a outlives q\n    origin b outlives q\n    origin c outlives b\n    var mu = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (.None, .Some(mu), .Some(wb))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 17:61")]
    [InlineData("g-ub-up+dn-clo2-x-aqbqadbdcb-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T, t/U>(wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c, xd: ref/i32 during d, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin a outlives q\n    origin b outlives q\n    origin a outlives d\n    origin b outlives d\n    origin c outlives b\n    var mu = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (.None, .Some(mu), .Some(wb))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] () -> i32\n        let h2 = func [e] () -> Option<ref/i32 during q> => e\n        return 0\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd 20:61")]
    public void AnEnclosingLetRegionIsItsValueInEachCaseInANestedBody(string form, string program, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {CaseRecords(program)}");

    // SPEC 15.6.5, 15.3.6 (RS-7f c2, r5 §A.4 and D4, landing L4): an A5 class's binders (ValueBinders) hold Table.Binders of each
    // enclosing paired `let` region its view names, so every bit R-7's pairs are stamped on is fixed in each class and b5-up-v's pair is
    // followed (u.s == (h.s and q) where s is ref; LIM before, refused at L3). Labels: `artifacts/units/rs-7/c2/review-b5`.
    [Theory]
    [InlineData("b5-up-v", "struct S {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(h: S, q: ref/i32, x: s/T during q) -> i32\n    s is owner or ref\n    let b: (S{u}, s/T during u.s) = (h@move, x@move)\n    func d(w: ref/i32 during u.s, z: Option<s/(ref/i32 during q) during h.s>) -> ref/i32 during h.s => w\n    return 0\npublic func main() => ()\n", "")]
    public void AnA5ClassFixesEveryBinderAnEnclosingLetRegionsPairsAreStampedOn(string form, string program, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {CaseRecords(program)}");

    // SPEC 15.6.5, 8.15.2 (RS-7f c2, D5 and D7, landing L5): in a Closure body the carried walk reads each borrow pattern's value in that
    // pattern's own case, so an exact `let` row's value that differs above it carries the `var` region it names there: one V per (A) family
    // (ua, uab, um; up, up+dn; LIM before), and nx2-ua-0-arg-x-ca-i loses its false 15:69 limit and keeps its own records. Labels:
    // `artifacts/units/rs-7/c2/a1-m/labels.tsv`.
    [Theory]
    [InlineData("g-ua-up-arg-x-ca-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, nu, .Some(wa))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n\npublic func main() => ()\n", "")]
    [InlineData("g-uab-up-arg-x-cacb-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T, t/U>(wp: ref/i32 during p, wa: s/i32 during a, wb: t/i32 during b, x: ref/i32 during c) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin c outlives a\n    origin c outlives b\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>, Option<t/i32 during y.s>) = (.None, nu, .Some(wa), .Some(wb))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n\npublic func main() => ()\n", "")]
    [InlineData("g-um-up-arg-x-ca-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives a\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    var m = wa\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, nu, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n\npublic func main() => ()\n", "")]
    [InlineData("g-ua-up+dn-arg-x-pdadca-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c, xd: ref/i32 during d) -> i32\n    s is owner or ref\n    origin p outlives d\n    origin a outlives d\n    origin c outlives a\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, nu, .Some(wa))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n\npublic func main() => ()\n", "")]
    [InlineData("g-um-up+dn-arg-x-pdadca-v", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c, xd: ref/i32 during d) -> i32\n    s is owner or ref\n    origin p outlives d\n    origin a outlives d\n    origin c outlives a\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    var m = wa\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, nu, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let l: Option<ref/(ref/i32 during y.s) during d> = .None\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n\npublic func main() => ()\n", "")]
    [InlineData("nx2-ua-0-arg-x-ca-i", "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc need<V>(v: V) -> ()\n    V is Owned\n\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> ref/i32 during p\n    s is owner or ref\n    origin c outlives a\n    origin a outlives p\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, nu, .Some(wa))\n    let e: Option<ref/i32 during y.s> = .None\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return h(x)\n\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 13\n    return b\nfunc run(one: ref/i32 during k) -> ref/i32 during k\n    let dead: i32 = 7\n    return f<i32>(one, 5, dead@ref)\npublic func main()\n    let one: i32 = 1\n    let r = run(one@ref)\n    let n = clobber(7)\n    Console.writeLine(\"read \\(r@follow) \\(n)\")\n", "UnsatisfiedOriginRelation_Kd 23:12 | UnsatisfiedOriginRelation_Kd 23:24")]
    public void TheCarriedWalkReadsEachBorrowPatternInItsOwnCase(string form, string program, string records)
        => Assert.Equal($"{form}: {records}", $"{form}: {CaseRecords(program)}");

    // SPEC 15.3.6 ("Variables connected by a cycle of `outlives` relations are equal and solved as one"), 15.6.5: a body that carries one region
    // of a cycle carries that one variable, whichever of its regions the signature names (PathRegions). So the order of two arguments
    // whose regions a call makes equal does not show (rr12, rr21), nor which of two locals that later uses made equal is captured (cy-late).
    // Where no cycle is, or none in one Semantics case, a region that only lies below the captured one stays without a premise (cy-one-i, cy-pair-i).
    [Theory]
    [InlineData("rr12-cap1-v", "struct J {s}\n    public let n: i32\n    public init(a: uniq/Option<ref/i32 during s>, b: uniq/Option<ref/i32 during s>) => self.n = 1\nstruct Inv {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\nstruct K {s}\n    public let n: i32\nfunc un(o: Option<ref/i32 during q>) -> ref/i32 during q\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc tie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc lie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> J during q => J.init(a@move, b@move)\nfunc eil(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc one2(a: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> K during q => $abort(\"no\")\nfunc two1(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>) -> K during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32) -> ref/i32 during w\n    var c1: Option<ref/i32> = .None\n    var c2: Option<ref/i32> = .Some(w)\n    let b: J{j} = tie(c1@uniq, c2@uniq)\n    let k = func [c1] (x: ref/i32 during j.s) -> ref/i32 during w => x\n    return w\npublic func main() => ()\n", "")]
    [InlineData("rr21-cap1-v", "struct J {s}\n    public let n: i32\n    public init(a: uniq/Option<ref/i32 during s>, b: uniq/Option<ref/i32 during s>) => self.n = 1\nstruct Inv {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\nstruct K {s}\n    public let n: i32\nfunc un(o: Option<ref/i32 during q>) -> ref/i32 during q\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc tie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc lie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> J during q => J.init(a@move, b@move)\nfunc eil(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc one2(a: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> K during q => $abort(\"no\")\nfunc two1(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>) -> K during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32) -> ref/i32 during w\n    var c1: Option<ref/i32> = .None\n    var c2: Option<ref/i32> = .Some(w)\n    let b: J{j} = tie(c2@uniq, c1@uniq)\n    let k = func [c1] (x: ref/i32 during j.s) -> ref/i32 during w => x\n    return w\npublic func main() => ()\n", "")]
    [InlineData("rr12-cap2-v", "struct J {s}\n    public let n: i32\n    public init(a: uniq/Option<ref/i32 during s>, b: uniq/Option<ref/i32 during s>) => self.n = 1\nstruct Inv {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\nstruct K {s}\n    public let n: i32\nfunc un(o: Option<ref/i32 during q>) -> ref/i32 during q\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc tie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc lie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> J during q => J.init(a@move, b@move)\nfunc eil(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc one2(a: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> K during q => $abort(\"no\")\nfunc two1(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>) -> K during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32) -> ref/i32 during w\n    var c1: Option<ref/i32> = .None\n    var c2: Option<ref/i32> = .Some(w)\n    let b: J{j} = tie(c1@uniq, c2@uniq)\n    let k = func [c2] (x: ref/i32 during j.s) -> ref/i32 during w => x\n    return w\npublic func main() => ()\n", "")]
    [InlineData("rr21-cap2-v", "struct J {s}\n    public let n: i32\n    public init(a: uniq/Option<ref/i32 during s>, b: uniq/Option<ref/i32 during s>) => self.n = 1\nstruct Inv {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\nstruct K {s}\n    public let n: i32\nfunc un(o: Option<ref/i32 during q>) -> ref/i32 during q\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc tie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc lie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> J during q => J.init(a@move, b@move)\nfunc eil(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc one2(a: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> K during q => $abort(\"no\")\nfunc two1(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>) -> K during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32) -> ref/i32 during w\n    var c1: Option<ref/i32> = .None\n    var c2: Option<ref/i32> = .Some(w)\n    let b: J{j} = tie(c2@uniq, c1@uniq)\n    let k = func [c2] (x: ref/i32 during j.s) -> ref/i32 during w => x\n    return w\npublic func main() => ()\n", "")]
    [InlineData("cy-late-v", "struct J {s}\n    public let n: i32\n    public init(n: i32) => self.n = n\nstruct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc tie(a: uniq/Option<D during q>, b: uniq/Option<D during q>) -> J during q => $abort(\"no\")\nfunc f(p: ref/i32, q: ref/i32) -> i32\n    var a = p\n    var b = p\n    a = b\n    b = a\n    let k = func [a] () -> ref/i32 during b => a\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("cy-pair-v", "struct J {s}\n    public let n: i32\n    public init(n: i32) => self.n = n\nstruct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc tie(a: uniq/Option<D during q>, b: uniq/Option<D during q>) -> J during q => $abort(\"no\")\nfunc f<s/T>(p: ref/i32, q: ref/i32) -> i32\n    s is ref\n    var a = p\n    var b = p\n    let g1: Option<s/(ref/i32 during a) during b> = .None\n    let g2: Option<s/(ref/i32 during b) during a> = .None\n    let k = func [a] () -> ref/i32 during b => a\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("rr12-cap1-i", "struct J {s}\n    public let n: i32\n    public init(a: uniq/Option<ref/i32 during s>, b: uniq/Option<ref/i32 during s>) => self.n = 1\nstruct Inv {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\nstruct K {s}\n    public let n: i32\nfunc un(o: Option<ref/i32 during q>) -> ref/i32 during q\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc tie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc lie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> J during q => J.init(a@move, b@move)\nfunc eil(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc one2(a: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> K during q => $abort(\"no\")\nfunc two1(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>) -> K during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32) -> ref/i32 during w\n    var c1: Option<ref/i32> = .None\n    var c2: Option<ref/i32> = .Some(one)\n    let b: J{j} = tie(c1@uniq, c2@uniq)\n    let k = func [c1] (x: ref/i32 during j.s) -> ref/i32 during w => x\n    return w\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [c1] (x: ref/i32 during j.s) -> ref/i32 during w => x")]
    [InlineData("rr21-cap1-i", "struct J {s}\n    public let n: i32\n    public init(a: uniq/Option<ref/i32 during s>, b: uniq/Option<ref/i32 during s>) => self.n = 1\nstruct Inv {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\nstruct K {s}\n    public let n: i32\nfunc un(o: Option<ref/i32 during q>) -> ref/i32 during q\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc tie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc lie(a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> J during q => J.init(a@move, b@move)\nfunc eil(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>, b: uniq/Option<ref/i32 during q>) -> J during q => J.init(a@move, b@move)\nfunc one2(a: uniq/Option<ref/i32 during q>, x: ref/Option<Inv during q>) -> K during q => $abort(\"no\")\nfunc two1(x: ref/Option<Inv during q>, a: uniq/Option<ref/i32 during q>) -> K during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32) -> ref/i32 during w\n    var c1: Option<ref/i32> = .None\n    var c2: Option<ref/i32> = .Some(one)\n    let b: J{j} = tie(c2@uniq, c1@uniq)\n    let k = func [c1] (x: ref/i32 during j.s) -> ref/i32 during w => x\n    return w\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [c1] (x: ref/i32 during j.s) -> ref/i32 during w => x")]
    [InlineData("cy-one-i", "struct J {s}\n    public let n: i32\n    public init(n: i32) => self.n = n\nstruct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc tie(a: uniq/Option<D during q>, b: uniq/Option<D during q>) -> J during q => $abort(\"no\")\nfunc f(p: ref/i32, q: ref/i32) -> i32\n    var a = p\n    var b = p\n    a = b\n    let k = func [b] () -> ref/i32 during a => b\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [b] () -> ref/i32 during a => b")]
    [InlineData("cy-pair-i", "struct J {s}\n    public let n: i32\n    public init(n: i32) => self.n = n\nstruct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc tie(a: uniq/Option<D during q>, b: uniq/Option<D during q>) -> J during q => $abort(\"no\")\nfunc f<s/T>(p: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    var a = p\n    var b = p\n    let g1: Option<s/(ref/i32 during a) during b> = .None\n    let g2: Option<s/(ref/i32 during b) during a> = .None\n    let k = func [a] () -> ref/i32 during b => a\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [a] () -> ref/i32 during b => a")]
    public void ABodyThatCarriesOneRegionOfACycleCarriesTheOneVariable(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.3.6 (PLAN G3070): a `let` region that the asking body reads as its value stands in a variable's floor beside that value, and where a circle of relations
    // makes the value and the variable one in a case alone, the floor names the variable a second time through it. The region is no entry of its own there, so
    // the reads end (circ-m6-v ended dev's process with a stack overflow). The located limit of the last five is owed to Q-1471.
    [Theory]
    [InlineData("circ-m1-v", "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, q: ref/i32, m0: s/i32 during m) -> i32\n    s is owner or ref\n    origin q outlives p\n    var b = p\n    var c = q\n    let z1: Option<s/i32 during m> = .None\n    let w1: (Option<D{v1}>, Option<s/i32 during v1.s>) = (.Some(D.init(b)), z1@move)\n    let e1: Option<ref/(ref/i32 during v1.s) during c> = .None\n    let a2: Option<s/i32 during c> = .None\n    let w2: (Option<D{v2}>, Option<s/i32 during v2.s>) = (.None, a2@move)\n    let e2: Option<ref/(ref/i32 during v2.s) during b> = .None\n    let c9 = func [b, c] () -> ref/i32 during b => c\n    return use1(c9())\npublic func main() => ()", "")]
    [InlineData("circ-m2-v", "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, q: ref/i32, m0: s/i32 during m) -> i32\n    s is owner or ref\n    origin q outlives p\n    var b = p\n    var c = q\n    let e1: Option<ref/(ref/i32 during b) during c> = .None\n    let a2: Option<s/i32 during c> = .None\n    let w2: (Option<D{v2}>, Option<s/i32 during v2.s>) = (.None, a2@move)\n    let e2: Option<ref/(ref/i32 during v2.s) during b> = .None\n    let c9 = func [b, c] () -> ref/i32 during b => c\n    return use1(c9())\npublic func main() => ()", "")]
    [InlineData("circ-m2-i", "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, q: ref/i32, m0: s/i32 during m) -> i32\n    s is owner or ref\n    var b = p\n    var c = q\n    let e1: Option<ref/(ref/i32 during b) during c> = .None\n    let a2: Option<s/i32 during c> = .None\n    let w2: (Option<D{v2}>, Option<s/i32 during v2.s>) = (.None, a2@move)\n    let e2: Option<ref/(ref/i32 during v2.s) during b> = .None\n    let c9 = func [b, c] () -> ref/i32 during b => c\n    return use1(c9())\npublic func main() => ()", "Unsupported_Kd: let c9 = func [b, c] () -> ref/i32 during b => c")]
    [InlineData("circ-m6-v", "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T, u/V>(p: ref/i32, q: ref/i32, m0: s/i32 during m) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin q outlives p\n    var b = p\n    var c = q\n    let a1: Option<u/i32 during b> = .None\n    let w1: (Option<D{v1}>, Option<u/i32 during v1.s>) = (.None, a1@move)\n    let e1: Option<ref/(ref/i32 during v1.s) during c> = .None\n    let a2: Option<s/i32 during c> = .None\n    let w2: (Option<D{v2}>, Option<s/i32 during v2.s>) = (.None, a2@move)\n    let e2: Option<ref/(ref/i32 during v2.s) during b> = .None\n    let c9 = func [b, c] () -> ref/i32 during b => c\n    return use1(c9())\npublic func main() => ()", "Unsupported_Kd: let c9 = func [b, c] () -> ref/i32 during b => c")]
    [InlineData("circ-nestself-v", "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k<s/T>(p: ref/i32 during q, n: ref/i32 during nn, m0: s/i32 during m) -> ref/i32 during q\n    s is owner or ref\n    origin nn outlives q\n    origin m outlives q\n    origin nn outlives m\n    let z1: Option<s/i32 during m> = .None\n    let w1: (Option<D{v1}>, Option<s/i32 during v1.s>) = (.Some(D.init(n)), z1@move)\n    let x: ref/i32 during v1.s = n\n    var b = x\n    b = p\n    let a2: Option<s/i32 during b> = .None\n    let w2: (Option<D{v2}>, Option<s/i32 during v2.s>) = (.None, a2@move)\n    let e2: Option<ref/(ref/i32 during v2.s) during b> = .None\n    let g = func [b] () -> ref/i32 during q => b\n    return g()\npublic func main() => ()", "Unsupported_Kd: let g = func [b] () -> ref/i32 during q => b")]
    [InlineData("circ-nestself-i", "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k<s/T>(p: ref/i32 during q, n: ref/i32 during nn, m0: s/i32 during m) -> ref/i32 during q\n    s is owner or ref\n    origin nn outlives m\n    let z1: Option<s/i32 during m> = .None\n    let w1: (Option<D{v1}>, Option<s/i32 during v1.s>) = (.Some(D.init(n)), z1@move)\n    let x: ref/i32 during v1.s = n\n    var b = x\n    b = p\n    let a2: Option<s/i32 during b> = .None\n    let w2: (Option<D{v2}>, Option<s/i32 during v2.s>) = (.None, a2@move)\n    let e2: Option<ref/(ref/i32 during v2.s) during b> = .None\n    let g = func [b] () -> ref/i32 during q => b\n    return g()\npublic func main() => ()", "Unsupported_Kd: let g = func [b] () -> ref/i32 during q => b | UnprovenOriginRelation_Kd: let g = func [b] () -> ref/i32 during q => b")]
    [InlineData("circ-share-v", "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k<s/T, u/V>(p: ref/i32 during q, n: ref/i32 during nn, m0: s/i32 during m, d0: u/i32 during m2, pw0: Option<s/(ref/i32 during nn) during q>) -> ref/i32 during q\n    s is owner or ref\n    u is owner or ref\n    origin nn outlives q\n    origin q outlives m\n    origin nn outlives m\n    origin q outlives m2\n    origin nn outlives m2\n    var b = p\n    var c = n\n    var d = n\n    let e1: Option<ref/(ref/i32 during b) during c> = .None\n    let a2: Option<s/i32 during c> = .None\n    let w2: (Option<D{v2}>, Option<s/i32 during v2.s>) = (.None, a2@move)\n    let e2: Option<ref/(ref/i32 during v2.s) during b> = .None\n    let e3: Option<ref/(ref/i32 during c) during d> = .None\n    let a4: Option<u/i32 during d> = .None\n    let w4: (Option<D{v4}>, Option<u/i32 during v4.s>) = (.None, a4@move)\n    let e4: Option<ref/(ref/i32 during v4.s) during c> = .None\n    let c0 = func [b, d] () -> ref/i32 during b => d\n    let g: ref/i32 during b = c0()\n    let g2: ref/i32 during q = g\n    return g2\npublic func main() => ()", "Unsupported_Kd: let c0 = func [b, d] () -> ref/i32 during b => d")]
    public void AVariableThatItsOwnFloorNamesThroughARegionsValueIsReadOnce(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // `CasedSlot`: v1.s is n where s is owner, (n and m) where s is ref, in k's own body. {p}: the premises under which k is valid.
    private const string SlotHead = "func k<s/T>(p: ref/i32 during q, n: ref/i32 during nn, m0: s/i32 during m) -> ref/i32 during q\n    s is owner or ref\n    origin nn outlives m\n{p}    let z1: Option<s/i32 during m> = .None\n";

    private const string SlotW1 = "    let w1: (Option<D{v1}>, Option<s/i32 during v1.s>) = (.Some(D.init(n)), z1@move)\n";

    private const string CasedSlot = SlotHead + SlotW1 + "    let x: ref/i32 during v1.s = n\n";

    private const string BothOutliveQ = "    origin nn outlives q\n    origin m outlives q\n";

    // SPEC 15.6.5 ("In a nested body ... every inferred region of a body around it is a fixed Origin"), 15.3.6, 8.15.2 (PLAN G3078): a `let` region with a value per
    // Semantics case is a bound of its own in the regions of a nested body, which no value stands beside there, so a body nested once more reads both bounds of `b`.
    // Each row without its premises is refused at the inner Closure's result alone and is valid with them. Accepted before without them: min, mid (the slot is a
    // nested body's own), twoslots, pattern, refonly (a leak where s is ref alone), slslot, meet (an operand of a bound), thr (a bound handed on through a slot). let was
    // the located limit, slotfg had more records; only is a guard.
    [Theory]
    [InlineData("min", CasedSlot + "    let f = func [x, p] () -> ref/i32 during q\n        var b = p\n        b = x\n        let g = func [b] () -> ref/i32 during q => b\n        return g()\n    return f()\n", BothOutliveQ, "let g = func [b] () -> ref/i32 during q => b")]
    [InlineData("mid", SlotHead + "    let f = func [n, p] () -> ref/i32 during q\n        let z0: Option<s/i32 during m> = .None\n        let w1: (Option<D{v1}>, Option<s/i32 during v1.s>) = (.Some(D.init(n)), z0@move)\n        let x: ref/i32 during v1.s = n\n        let g = func [x, p] () -> ref/i32 during q\n            var b = p\n            b = x\n            let h = func [b] () -> ref/i32 during q => b\n            return h()\n        return g()\n    return f()\n", BothOutliveQ, "let h = func [b] () -> ref/i32 during q => b")]
    [InlineData("twoslots", "func k<s/T, u/V>(p: ref/i32 during q, n: ref/i32 during nn, m0: s/i32 during m, d0: u/i32 during m2) -> ref/i32 during q\n    s is owner or ref\n    u is owner or ref\n    origin nn outlives m\n    origin nn outlives m2\n{p}    let z1: Option<s/i32 during m> = .None\n" + SlotW1 + "    let x: ref/i32 during v1.s = n\n    let z2: Option<u/i32 during m2> = .None\n    let w2: (Option<D{v2}>, Option<u/i32 during v2.s>) = (.Some(D.init(n)), z2@move)\n    let x2: ref/i32 during v2.s = n\n    let f = func [x, x2, p] () -> ref/i32 during q\n        var b = p\n        b = x\n        b = x2\n        let g = func [b] () -> ref/i32 during q => b\n        return g()\n    return f()\n", BothOutliveQ + "    origin m2 outlives q\n", "let g = func [b] () -> ref/i32 during q => b")]
    [InlineData("pattern", "func k<s/T>(p: ref/i32 during q, n: ref/i32 during nn, m0: s/i32 during m) -> Option<D during q>\n    s is owner or ref\n    origin nn outlives m\n{p}    let z1: Option<s/i32 during m> = .None\n" + SlotW1 + "    match w1@move\n        (let e1, let e2)\n            let f = func [e1, p] () -> Option<D during q>\n                var b: Option<D> = .Some(D.init(p))\n                b = e1\n                let g = func [b] () -> Option<D during q> => b\n                return g()\n            return f()\n", BothOutliveQ, "let g = func [b] () -> Option<D during q> => b")]
    [InlineData("refonly", "func k<s/T>(p: ref/i32 during q, pn: Option<s/i32 during q>, m0: Option<s/i32 during m>) -> Option<s/i32 during q>\n    s is owner or ref\n{p}    let a1: Option<s/i32 during m> = .None\n    let w1: (Option<D{v1}>, Option<s/i32 during v1.s>) = (.Some(D.init(p)), a1@move)\n    let x: Option<s/i32 during v1.s> = m0@move\n    let f = func [x@move, pn@move] () -> Option<s/i32 during q>\n        var b: Option<s/i32> = pn@move\n        b = x@move\n        let g = func [b@move] () -> Option<s/i32 during q> => b@move\n        return g()\n    return f()\n", "    origin m outlives q\n", "let g = func [b@move] () -> Option<s/i32 during q> => b@move")]
    [InlineData("slslot", SlotHead + SlotW1 + "    let w2: (Option<D{v2}>, Option<s/i32 during v2.s>) = w1@move\n    let x: ref/i32 during v2.s = n\n    let f = func [x, p] () -> ref/i32 during q\n        var b = p\n        b = x\n        let g = func [b] () -> ref/i32 during q => b\n        return g()\n    return f()\n", BothOutliveQ, "let g = func [b] () -> ref/i32 during q => b")]
    [InlineData("only", CasedSlot + "    let f = func [x] () -> ref/i32 during q\n        var b = x\n        let g = func [b] () -> ref/i32 during q => b\n        return g()\n    return f()\n", BothOutliveQ, "let g = func [b] () -> ref/i32 during q => b")]
    [InlineData("let", CasedSlot + "    let f = func [x] () -> ref/i32 during q\n        let b = x\n        let g = func [b] () -> ref/i32 during q => b\n        return g()\n    return f()\n", BothOutliveQ, "let g = func [b] () -> ref/i32 during q => b")]
    [InlineData("slotfg", CasedSlot + "    let f = func [x] () -> ref/i32 during q\n        let z3: Option<s/i32 during q> = .None\n        let w3: (Option<D{v3}>, Option<s/i32 during v3.s>) = (.Some(D.init(x)), z3@move)\n        let y: ref/i32 during v3.s = x\n        let g = func [y] () -> ref/i32 during q => y\n        return g()\n    return f()\n", BothOutliveQ, "let g = func [y] () -> ref/i32 during q => y")]
    [InlineData("meet", SlotHead + SlotW1 + "    let xm: ref/i32 during (v1.s and q) = n\n    let f = func [xm, p] () -> ref/i32 during q\n        var b = p\n        b = xm\n        let g = func [b] () -> ref/i32 during q => b\n        return g()\n    return f()\n", BothOutliveQ, "let g = func [b] () -> ref/i32 during q => b")]
    [InlineData("thr", "func k<s/T>(p: ref/i32 during q, n: ref/i32 during nn, m0: s/i32 during m) -> Option<D during q>\n    s is owner or ref\n    origin nn outlives m\n{p}    let z1: Option<s/i32 during m> = .None\n" + SlotW1 + "    let x: ref/i32 during v1.s = n\n    let f = func [p] () -> Option<D during q>\n        var b: Option<D{bb}> = .Some(D.init(p))\n        let z3: Option<s/i32 during m> = .None\n        let w3: (Option<D{m3}>, Option<s/i32 during m3.s>) = (b, z3@move)\n        let e: Option<ref/(ref/i32 during v1.s) during m3.s> = .None\n        let g = func [b] () -> Option<D during q> => b\n        return g()\n    return f()\n", "    origin nn outlives q\n", "let g = func [b] () -> Option<D during q> => b")]
    public void AnEnclosingSlotWithAValuePerCaseIsAFixedBoundInANestedBody(string form, string function, string premises, string asked)
    {
        var program = "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" + function + "public func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", program.Replace("{p}", string.Empty), $"{Unproven}: {asked}");
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", program.Replace("{p}", premises), string.Empty);
    }

    // SPEC 15.3.6 ("No candidate"), 15.6.5: where s is owner, v3.s has no candidate and `e` gives it one lower bound, fixed in this body whichever it is: a region of
    // the body around it (with a value per case, with one value) or a universal Origin. Its row forms nothing, so the inner Closure has no premise about it: unproven
    // there, not the located limit of a reading cycle (StandsUnread; v2.s was that limit). Each is valid with a candidate for v3.s and q outlives nn.
    [Theory]
    [InlineData("v1.s")]
    [InlineData("v2.s")]
    [InlineData("nn")]
    public void AFixedLowerBoundOfARegionWithoutACandidateSharesNoReadingCycle(string bound)
    {
        const string AtE = "let e: Option<ref/(ref/i32 during v3.s) during ";
        const string AtG = "let g = func [z] () -> Option<ref/i32 during q> => z";
        var program = "struct D {s}\n    Self is Copy\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc k<s/T>(p: ref/i32 during q, n: ref/i32 during nn, m0: s/i32 during m) -> Option<ref/i32 during q>\n    s is owner or ref\n    origin nn outlives m\n{p}    let z1: Option<s/i32 during m> = .None\n" + SlotW1 + "    let x: ref/i32 during v1.s = n\n    let w2: Option<D{v2}> = .Some(D.init(n))\n    let f = func [x, p] () -> Option<ref/i32 during q>\n        let a3: Option<s/i32 during q> = .None\n        let w3: (Option<D{v3}>, Option<s/i32 during v3.s>) = ({c}, a3@move)\n        " + AtE + bound + "> = .None\n        let z: Option<ref/i32 during v3.s> = .None\n        " + AtG + "\n        return g()\n    return f()\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(bound + "-i", program.Replace("{p}", string.Empty).Replace("{c}", ".None"), $"{Unproven}: {AtE}{bound}> = .None | {Unproven}: {AtG}");
        CompilationTestHelper.AssertRecordsAtLines(bound + "-v", program.Replace("{p}", "    origin q outlives nn\n").Replace("{c}", ".Some(D.init(p))"), string.Empty);
    }

    // A program's records as `code line:column`, joined by " | " (MirOriginsTest's form).
    private static string CaseRecords(string program)
        => string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2))));

    // One record of ARecordShowsTheBorrowThatSuppliedItsEnd: its code, label, location, related Borrow and destination.
    private static void AssertSuppliedRecord(string source, CheckDiagnostic error, string at, string longer, string related, string destination)
    {
        Assert.Equal((Unproven, $"requires {longer} outlives p, which is not proven"), (error.Code, error.Label));
        Assert.StartsWith(at, source[error.Span!.Value.Start..], StringComparison.Ordinal);
        Assert.StartsWith(related, source[Assert.Single(error.Related!).Span!.Value.Start..], StringComparison.Ordinal);
        Assert.Equal(destination, error.Reason![4].Value);
    }
}
