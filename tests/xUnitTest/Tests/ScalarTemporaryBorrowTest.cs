// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class ScalarTemporaryBorrowTest
{
    private const string Read = "func read(n: ref/i32) -> bool\n    Console.writeLine(\"called\")\n    return true\nfunc one() -> i32 => 41\n";

    private const string Both = "func both(p: (ref{origin a}/i32, ref{a}/i32)) -> bool\n    Console.writeLine(\"called\")\n    return p.0@follow + p.1@follow == 3\nlet x: i32 = 2\n";

    private const string Invariant = "func fe(p: (ref{origin a}/i32, i32), q: uniq/ref{a}/i32) -> i32 => 0\nfunc fi(p: (ref{origin a}/(ref{a}/i32, i32), i32), q: uniq/ref{a}/i32) -> i32 => 0\nfunc t(c: bool, n: ref{origin b}/i32, w: uniq/ref{b}/i32, v: i32) -> i32\n";

    private const string Literals = "func kf(x: ref/[2 of i64]) -> i32 => 0\nfunc kg(x: ref/[2 of i32]) -> i32 => 0\nfunc km(x: ref/Range<i64, i32>) -> i32 => 0\nfunc kn(x: ref/Range<i64, i64>) -> i32 => 0\nfunc t(c: bool, s: string, b: u8, v: i32, w: i64) -> i32\n";

    private const string Composites = "func kfe(x: ref/Range<i32, FromEnd<i32>>) -> i32 => 0\nfunc kcf(x: ref/ClosedRange<i32, FromEnd<i32>>) -> i32 => 0\nfunc kfs(x: ref/Range<FromEnd<i32>, i32>) -> i32 => 0\nfunc kft(x: ref/[2 of (i64, i64)]) -> i32 => 0\nfunc kfu(x: ref/[2 of (i32, i32)]) -> i32 => 0\nfunc kff(x: ref/[2 of [2 of i64]]) -> i32 => 0\n";

    private const string Values = "func kv(p: ref{origin a}/[2 of i32], q: ref{a}/i32) -> ref{a}/i32 => q\nfunc kr(p: ref{origin a}/Range<i32, i32>, q: ref{a}/i32) -> ref{a}/i32 => q\nfunc kt(p: ref{origin a}/(i32, i32), q: ref{a}/i32) -> ref{a}/i32 => q\nfunc ke(p: (ref{origin a}/[2 of i32], i32), q: ref{a}/i32) -> ref{a}/i32 => q\nfunc t(n: ref/i32, v: i32) -> i32\n";

    private const string FillCallees = "func kf(x: ref/[2 of i64]) -> i32 => 0\nfunc kf32(x: ref/[2 of i32]) -> i32 => 0\nfunc kft(x: ref/[2 of (i64, i64)]) -> i32 => 0\nfunc kft32(x: ref/[2 of (i32, i32)]) -> i32 => 0\n" +
        "func kn(x: ref/[2 of [2 of i64]]) -> i32 => 0\nfunc kp(x: ref/(i64, [2 of i64])) -> i32 => 0\nfunc kg<V>(x: ref/[2 of V]) -> i32 => 0\nfunc idf<T>(value: T) -> T => value@move\n" +
        "func kr(x: ref/Range<i64, i64>) -> i32 => 0\nfunc kr32(x: ref/Range<i32, i32>) -> i32 => 0\nfunc ptr(x: ref/(i32, i32)) -> i32 => 0\n" +
        "struct K\n    public var z: i32 = 0\n    public init() => ()\n    public init(x: ref/[2 of i64]) => ()\n    public func kf(self: ref/Self, x: ref/[2 of i64]) -> i32 => 0\n";

    private const string FillCaller = "func t(c: bool, n: ref/i32, v: i32, w: i64, wr: ref/i64, s: ref/K, a: [2 of i64], a32: [2 of i32]) -> i32\n";

    private const string Fills = FillCallees + FillCaller;

    private const string OneValues = "struct Box\n    public let n: i64\n    public init(n: i64) => self.n = n\ngroup Global\n    public var count: i32 = 0\n" +
        "func makeBox() -> Box => Box.init(3)\nfunc five() -> i64 => 5\nfunc same<T>(value: T) -> T => value@move\nfunc view<T>() -> ref/T => $abort(\"view\")\n" +
        "func one(x: i32) -> i32 => x\nfunc two(x: i32) -> i32 => x\nfunc makeFunction() -> ((i32) -> i32) => one\n" +
        "func read(value: ref/i64) -> i32 => 0\nfunc t(c: bool, q: ref/i64) -> i32\n    let b = makeBox()\n";

    private const string Boxes = "struct Box\n    public let n: i64\n    public init(n: i64) => self.n = n\nstruct Hold {origin a}\n    public var r: ref{a}/Box\n" +
        "    public init(r: ref{a}/Box) => self.r = r\nfunc read(value: ref/Box) -> i32 => 0\nfunc count(value: ref/i64) -> i32 => 0\nfunc readObject(value: objref/Box) -> i32 => 0\n";

    private const string Handles = "struct Box\n    public let n: i64\n    public init(n: i64) => self.n = n\nstruct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\n" +
        "func make(n: i64) -> obj/Box => Box.init(n)@obj\nfunc cell<T>(v: T) -> obj/Cell<T> => Cell<T>.init(v@move)@obj\nfunc five() -> i64 => 5\n" +
        "func pick(x: i32) -> obj/Box => make(1)\nfunc pick(x: i64) -> i32 => 1\nfunc view(k: i32, x: objref/Box) -> objref/Box => x\nfunc view(k: i64, x: objref/Box) -> i32 => 1\n" +
        "func read(x: objref/Box) -> i32 => 1\nfunc readUnit(x: ref/()) -> i32 => 1\nfunc say() -> () => ()\nfunc t(c: bool) -> i32\n    let q = make(3)\n    let u = ()\n";

    private const string Shared = "func see(x: objref/Cell<i64>) -> i32 => 1\nfunc seeAny<T>(x: objref/Cell<T>) -> i32 => 1\nfunc seePart(x: (objref{origin a}/Cell<i64>, i32)) -> i32 => 1\n" +
        "func either(x: objref/Cell<i32>) -> i32 => 1\nfunc either(x: objref/Cell<i64>) -> () => ()\nfunc both(x: objref/Cell<i64>) -> i32 => 1\nfunc both(x: ref/(obj/Cell<i64>)) -> i32 => 1\n" +
        "func keep(x: objref/Cell<i64>) -> objref{x}/Cell<i64> => x\nfunc none<T>(v: Option<T>) -> obj/Cell<T> => $abort(\"n\")\nfunc count(x: i32) -> rc/Cell<i64> => Cell<i64>.init(5)@rc\nfunc count(x: i64) -> obj/Cell<i64> => cell(x)\n" +
        "func pair(x: ref/(obj/Cell<i64>), y: ref/i64) -> i32 => 1\nfunc pair(x: objref/Cell<i64>, y: i32) -> () => ()\nfunc made<T>(v: T) -> (T) -> T => $abort(\"n\")\nfunc same64(v: i64) -> i64 => v\n" +
        "func run(f: (i64) -> i64) -> i32 => 1\nfunc seen<T>(v: T, q: ref/i64) -> objref{q}/Cell<T> => $abort(\"n\")\n" + Handles;

    private const string Alone = "func same<T>(v: T) -> T => v@move\nfunc wide(x: i32) -> obj/Cell<i32> => cell(x)\nfunc wide(x: i64) -> rc/Cell<i32> => Cell<i32>.init(6)@rc\nfunc seeList(x: objref/Cell<Array<i32>>) -> i32 => 1\n" +
        "func two(x: objref/Cell<i32>) -> i32 => 1\nfunc two(x: ref/(obj/Cell<i32>)) -> i32 => 1\n" + Shared;

    private const string Pairs = "struct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc cell<T>(v: T) -> obj/Cell<T> => Cell<T>.init(v@move)@obj\nfunc five() -> i64 => 5\n" +
        "func pair(x: ref/(obj/Cell<i64>), y: ref/i64) -> string => \"handle\"\nfunc pair(x: objref/Cell<i64>, y: i32) -> string => \"object\"\n";

    private const string Assigns = Boxes + "func t(c: bool, n: i32, u: uniq/Box, q: ref/Box) -> i32\n    let d = Box.init(2)\n    let e = Box.init(3)\n";

    private const string FillElements = "func kq(x: (i64, ref{origin a}/[2 of i64])) -> i32 => 0\nfunc kq32(x: (i64, ref{origin a}/[2 of i32])) -> i32 => 0\n" +
        "func ka(x: [2 of ref{origin a}/[2 of i64]]) -> i32 => 0\nfunc ka32(x: [2 of ref{origin a}/[2 of i32]]) -> i32 => 0\n" +
        "enum E {origin s}\n    P(ref{s}/[2 of i64])\n    P32(ref{s}/[2 of i32])\n" + Fills;

    private const string Inspect = "func inspect<T>(value: ref/T) -> () => ()\nfunc makeValue() -> i64 => 1\n";

    private const string Groups = "func rr(v: ref/i64) -> i64 => 1\nfunc t<s/T>(a: bool, rq: ref/i64, p: s/i64, x: s/T, v: i64) -> i32\n    s is owner or uniq\n";

    private const string SourceCallees = "func rr(v: ref/i64) -> i64 => v\nfunc kf(v: ref{origin x}/i64) -> ref{x}/i64 => v\nfunc mk() -> i64 => 5\nfunc us(v: i64) -> () => ()\n";

    private const string SourceBody = "func t(a: bool, m: i64, sr: ref/i64) -> i32\n    var n: i64 = 1\n";

    private const string Sources = SourceCallees + SourceBody;

    private const string Holds = "func hold(x: ref/(obj/Res)) -> i32\n    Console.writeLine(\"hold\")\n    return 1\n";

    private const string OwnedHandles = "struct Box\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc same<T>(value: T) -> T => value@move\nfunc any<T>(x: ref/T) -> i32 => 0\nfunc use(x: ref/Box) -> i32 => 0\nfunc make() -> obj/Box => Box.init(1)@obj\nfunc hold(x: ref/(obj/Box)) -> i32 => 0\nfunc holdArc(x: ref/(arc/Box)) -> i32 => 0\nfunc own(x: obj/Box) -> i32 => 0\nfunc own(x: ref/(obj/Box)) -> i32 => 1\nfunc change(x: uniq/(obj/Box)) -> i32 => 0\nfunc pick(x: objref/Box) -> i32 => 0\nfunc pick(x: ref/(obj/Box)) -> i32 => 1\nfunc t(c: bool) -> i32\n    let h = make()\n";

    private const string OwnedPlaces = "struct Box\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc same<T>(value: T) -> T => value@move\nfunc any<T>(x: ref/T) -> i32 => 0\nfunc use(x: ref/Box) -> i32 => 0\nfunc write(x: uniq/Box) -> i32 => 0\nfunc keep(x: ref{origin a}/Box) -> ref{a}/Box => x\nfunc one(x: ref/Box) -> i32 => 0\nfunc one<T>(x: ref/T) -> i32 => 1\nfunc t(c: bool) -> i32\n    var a = Box.init(1)\n    let b = Box.init(2)\n    let u = a@uniq\n    let w = b@ref\n";

    // Each function stands twice: for every Type at `ref/T`, and for Box.
    private const string Twice = "func pick<T>(x: ref/T, k: i32) -> i32 => 1\nfunc pick(x: ref/Box, k: i64) -> i32 => 2\nfunc width<T, V>(x: ref/T, k: V) -> i64 => 100\nfunc width(x: ref/Box, k: i32) -> i32 => x.v * k\n" +
        "func area<T>(x: ref/T) -> i32 => 1\nfunc area(x: ref/Box) -> i32 => x.v\nfunc tell<V>(k: V) => ()\nfunc tell(k: i32) => ()\n" +
        "func visit<T, F>(x: ref/T, f: F) -> i32\n    F is Callable<(i32) -> i32>\n    return f(1)\nfunc visit(x: ref/Box, f: (i32) -> i32) -> i32 => f(x.v)\n" +
        "func tag<T, V>(x: ref{origin a}/T, k: V) -> ref{a}/T => x\nfunc tag(x: ref/Box, k: i32) -> i32 => x.v + k\nfunc eat(x: Box) => ()\n" +
        "func size<T>(x: ref/T) -> i64 => 1\nfunc size(x: ref/Box) -> i64 => x.v@i64\nfunc larger<T>(x: T, y: T) -> T\n    T is PrimitiveInteger\n    return if x > y => x else => y\n" +
        OwnedPlaces + "    let m = w.v@ref\n";

    private const string LentParts = "struct Box\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc eat(x: «own») => ()\nfunc read(x: «ref»/Box) -> i32 => x.v\n" +
        "func keep<T>(x: «ref»{origin a}/T) -> «ref»{a}/T«gives»x\nfunc first<T>(x: Array<«ref»{origin a}/T>) -> «ref»{a}/T«gives»x[0]\nfunc front<T>(x: («ref»{origin a}/T, «ref»{a}/T)) -> «ref»{a}/T«gives»x.0\n" +
        "func values<T>(x: Dictionary<string, «ref»{origin a}/T>) -> Dictionary<string, «ref»{a}/T>«gives»x@move\n";

    private const string Lent = LentParts + "func t(c: bool) -> i32\n    var h = «new»\n    let b = «new»\n    let v = b@«ref»\n";

    private const string Drops = "struct Res\n    public let name: string\n    public init(name: string) => self.name = name@move\n    drop => Console.writeLine(self.name)\n" +
        "func mk(name: string) -> Res\n    Console.writeLine(\"+\")\n    return Res.init(name@move)\nfunc from(x: ref/Res, name: string) -> Res => Res.init(name@move)\n" +
        "func use(x: ref/Res) -> i32\n    Console.writeLine(\"use\")\n    return 1\nfunc plus(x: i32, y: i32) -> i32\n    Console.writeLine(\"plus\")\n    return x + y\nfunc t(c: bool)\n";

    private const string LentPartsProgram = "contract Sized\n    func size(self: ref/Self) -> i32\nstruct Shape\n    Self is Sized\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func size(self: ref/Self) -> i32 => self.n\n    drop => Console.writeLine(\"drop \\(self.n)\")\n" +
        "func one<T>(x: ref/T) -> i32\n    T is Sized\n    return x.size()\nfunc list<T>(x: Array<ref/T>) -> i32\n    T is Sized\n    return x[0].size() * 10 + x[1].size()\nfunc table<T>(x: Dictionary<string, ref/T>) -> i32\n    T is Sized\n    var sum = 0\n    for (_, e) in x@move => sum += e.size()\n    return sum\n" +
        "func two<T>(x: (ref/T, ref/T)) -> i32\n    T is Sized\n    return x.0.size() * 10 + x.1.size()\nfunc larger(given: ref/Shape) -> i32\n    let plain = Shape.init(5)\n    return one(if given.size() > plain.size() => given else => plain)\n" +
        "func t(n: i32)\n    let own = Shape.init(n)\n    let other = Shape.init(1)\n    let lent = other@ref\n    Console.writeLine(\"\\(larger(own@ref)) \\(list([own, lent])) \\(table([\"a\": lent, \"b\": own])) \\(two(if n > 5 => (own, lent) else => (lent, own)))\")\nt(8)\nt(2)";

    private const string LentOverloadProgram = "struct Box\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc pick<T, V>(x: ref/T, k: V) => Console.writeLine(\"any\")\nfunc pick(x: ref/Box, k: i32) => Console.writeLine(\"number\")\n" +
        "struct Log\n    public init() => ()\n    public func put<T, V>(self: ref/Self, x: ref/T, k: V) => Console.writeLine(\"put any\")\n    public func put(self: ref/Self, x: ref/Box, k: i32) => Console.writeLine(\"put number\")\n" +
        "func list<T, V>(x: Array<ref/T>, k: V) => Console.writeLine(\"list any\")\nfunc list(x: Array<ref/Box>, k: i32) => Console.writeLine(\"list number\")\n" +
        "func area<T>(x: ref/T) -> i32 => 1\nfunc area(x: ref/Box) -> i64 => x.v@i64 * 100\nfunc larger<T>(x: T, y: T) -> T\n    T is PrimitiveInteger\n    return if x > y => x else => y\n" +
        "func t(c: bool)\n    let a = Box.init(1)\n    let b = Box.init(2)\n    let w = b@ref\n    let n = 5\n    let m = n@ref\n    let log = Log.init()\n" +
        "    pick(if c => a else => w, m)\n    pick(a, m)\n    pick(if c => a else => w, n)\n    log.put(if c => a else => w, m)\n    log.put(a, m)\n    log.put(if c => a else => w, n)\n    list([a, w], m)\n    list([a, b], m)\n    list([a, w], n)\n" +
        "    Console.writeLine(\"\\(larger(area(if c => a else => w), 3)) \\(larger(area(a), 3))\")\nt(true)\nt(false)";

    private const string LentLiteralsProgram = "struct Log\n    public let n: i32\n    public init(n: i32) => self.n = n\n    drop => Console.writeLine(\"drop \\(self.n)\")\n" +
        "func count<T>(x: Array<ref/T>) -> isize => x.length\nfunc same<s/T>(a: s/T, b: s/T) -> i32\n    s is owner or ref\n    return 1\nfunc look<s/T, V>(a: s/T, b: s/V) -> i32\n    s is owner or ref\n    return 1\n" +
        "func list<T, V>(x: Array<ref/T>, k: V) => Console.writeLine(\"any\")\nfunc list(x: Array<ref/Array<i32>>, k: i32) => Console.writeLine(\"number\")\n" +
        "func t()\n    let own = [Log.init(1)]\n    let lent = own@ref\n    Console.writeLine(\"\\(count([lent, [Log.init(2), Log.init(3)]]))\")\n    Console.writeLine(\"\\(same(lent, [Log.init(4)]))\")\n" +
        "    Console.writeLine(\"\\(look(lent, (Log.init(5), 1)))\")\n    let given = [7]\n    let row = [8]\n    let n = 5\n    let m = n@ref\n" +
        "    list([given@ref, [1, 2]], m)\n    list([given@ref, row], m)\n    list([given@ref, [1, 2]], n)\nt()";

    // SPEC 10.2: an owner scalar temporary is materialized once and shared-borrowed for a ref/T argument.
    [Theory]
    [InlineData("Call", Read + "require read(one()) else => $abort(\"value\")", "called\n")]
    [InlineData("Twice", Read + "require read(one()) and read(one()) else => $abort(\"value\")", "called\ncalled\n")]
    [InlineData("Binary", Read + "require read(one() + 1) else => $abort(\"value\")", "called\n")]
    [InlineData("Bool", "func check(b: ref/bool) -> bool\n    Console.writeLine(\"checked\")\n    return true\nfunc yes() -> bool => true\nrequire check(yes()) else => $abort(\"value\")", "checked\n")]
    [InlineData("Literal", Read + "require read(1) else => $abort(\"value\")", "called\n")]
    [InlineData("Float", "func check(x: ref/f64) -> bool\n    Console.writeLine(\"checked\")\n    return true\nrequire check(1.5) else => $abort(\"value\")", "checked\n")]
    [InlineData("Rank", "func pick(value: i64) -> i32 => 1\nfunc pick(value: ref/i32) -> i32 => 2\nrequire pick(1) == 1 else => $abort(\"rank\")", "")]
    [InlineData("Returned", Read + "func keep(n: ref/i32) -> ref{n}/i32 => n\nrequire read(keep(1)) and read(keep(one())) else => $abort(\"value\")", "called\ncalled\n")]
    [InlineData("Generic", Inspect + "inspect(1)\ninspect(1.5)\ninspect(makeValue())\nConsole.writeLine(\"done\")", "done\n")]

    // The result of a selection, `do`, loop exit or short circuit is stored in its result slot at the borrow, as an argument,
    // an explicit borrow or an interpolated value.
    [InlineData("Join", Read + "let c = true\nrequire read(if c => 1 else => 2) and read(do => 3) and read(loop => exit 4) else => $abort(\"join\")", "called\ncalled\ncalled\n")]
    [InlineData("ShortCircuit", "func check(b: ref/bool) -> bool => b@follow\nlet x: i32 = 4\nrequire check((x > 1 and x < 9)@ref) and not check(x > 9 or x < 0) else => $abort(\"bool\")", "")]
    [InlineData("Interpolated", "let c = true\nlet x: i32 = 4\nConsole.writeLine(\"\\(if c => 5 else => 6) \\(do => 7) \\(x > 1 and x < 9)\")", "5 7 true\n")]

    // PLAN G585: a literal at a ref/ element of a literal argument is the same temporary, its Place Origin an input of the call's
    // Origins: a scalar, a Tuple and an array element, and through a function value.
    [InlineData("Element", Both + "require both((x@ref, 1)) else => $abort(\"element\")", "called\n")]
    [InlineData("ValueElement", Both + "let f = both\nrequire f((x@ref, 1)) else => $abort(\"value\")", "called\n")]
    [InlineData("NestedElement", "func nested(p: (ref{origin a}/(i32, i32), i32)) -> bool\n    let inner: (i32, i32) = p.0@follow\n    return inner.0 + inner.1 + p.1 == 6\nrequire nested(((1, 2), 3)) else => $abort(\"nested\")", "")]
    [InlineData("ArrayElement", "func sum(p: (ref{origin a}/[2 of i32], i32)) -> bool\n    let items: [2 of i32] = p.0@follow\n    return items[0] + items[1] + p.1 == 6\nrequire sum(([1, 2], 3)) else => $abort(\"array\")", "")]
    [InlineData("StringElement", "func show(p: (ref{origin a}/(string, i32), i32)) -> bool\n    Console.writeLine(p.0.0)\n    return p.1 == 2\nlet s = \"text\"\nrequire show(((s@move, 1), 2)) else => $abort(\"string\")", "text\n")]
    [InlineData("LetJoin", "let c = true\nlet v: i32 = 2\nlet x: ref/i32 = if c => v@ref else => 1\nlet y: ref/i32 = if c => 1 else => 2\nConsole.writeLine(\"done\")", "done\n")]

    // SPEC 3.6, 10.2, 14.9.2, 16.2 (the plan Expected Types, 4.1): a join of owner values at a `ref/T` is one temporary of the call: only the
    // selected source is built, the source's own temporaries end with the source, and the temporary is destroyed after the call's statement
    // (two of them in reverse order), also where a source moves a Place into it.
    [InlineData("DropJoin", Drops + "    let r = use(if c => mk(\"a\") else => mk(\"b\"))\n    Console.writeLine(\"after\")\nt(true)", "+\nuse\na\nafter\n")]
    [InlineData("DropSource", Drops + "    let r = use(if c => from(mk(\"t\"), \"a\") else => mk(\"b\"))\n    Console.writeLine(\"after\")\nt(true)", "+\nt\nuse\na\nafter\n")]
    [InlineData("DropLoop", Drops + "    let r = use(loop => exit from(mk(\"t\"), \"a\"))\n    Console.writeLine(\"after\")\nt(true)", "+\nt\nuse\na\nafter\n")]
    [InlineData("DropNest", Drops + "    let r = plus(use(if c => mk(\"a\") else => mk(\"d\")), use(mk(\"b\")))\n    Console.writeLine(\"after\")\nt(true)", "+\nuse\n+\nuse\nplus\nb\na\nafter\n")]
    [InlineData("DropMoved", Drops + "    let x = mk(\"x\")\n    let r = use(if c => x@move else => mk(\"b\"))\n    Console.writeLine(\"after\")\nt(true)", "+\nuse\nx\nafter\n")]

    // SPEC 10.2 row 2, 14.9.2 step 3, 3.6 (Q-1684): the temporary that stores a handle is destroyed once, after the call's statement or on the
    // edge that leaves it, one of a join and a moved Place alike; a join of Places and borrow values makes none.
    [InlineData("DropHandle", Holds + Drops + "    let r = hold(mk(\"a\")@obj)\n    Console.writeLine(\"after\")\nt(true)", "+\nhold\na\nafter\n")]
    [InlineData("DropHandleJoin", Holds + Drops + "    let h = mk(\"h\")@obj\n    let r = hold(if c => h@move else => mk(\"b\")@obj)\n    Console.writeLine(\"after\")\nt(true)", "+\nhold\nh\nafter\n")]
    [InlineData("DropHandleEdge", Holds + Drops + "    var i = 0\n    while i < 2\n        i = i + 1\n        let r = plus(hold(mk(\"t\")@obj), if i == 1 => continue else => i)\n        Console.writeLine(\"body\")\n    Console.writeLine(\"after\")\nt(true)", "+\nhold\nt\n+\nhold\nplus\nt\nbody\nafter\n")]
    [InlineData("NoDropSources", Holds + Drops + "    var x = mk(\"x\")\n    let y = mk(\"y\")\n    let u = x@uniq\n    let r = plus(use(if c => y else => u), use(if c => u else => y@ref))\n    Console.writeLine(\"after\")\nt(true)", "+\n+\nuse\nuse\nplus\nafter\ny\nx\n")]
    // SPEC 10.5.1 paragraph 2, 10.2: at an open `ref/T` an owned value beside a borrow of its Type is lent for the call, in a choice, a list, a Dictionary and a Tuple; each value is
    // dropped once, after the borrow has ended.
    [InlineData("LentParts", LentPartsProgram, "drop 5\n8 81 9 81\ndrop 1\ndrop 8\ndrop 5\n5 21 3 12\ndrop 1\ndrop 2\n")]
    // SPEC 10.5.1 paragraph 2, 10.4 step 1 (DECISIONS Q153, Q156): the generic candidate applies as it does where the argument is one part, and a value that it takes as it is makes it the better one in both
    // calls, of a function, of a method and with a list; of the two `area` the one whose result fits `3` at i32 runs in both.
    [InlineData("LentOverload", LentOverloadProgram, "any\nany\nnumber\nput any\nput any\nput number\nlist any\nlist any\nlist number\n3 3\nany\nany\nnumber\nput any\nput any\nput number\nlist any\nlist any\nlist number\n3 3\n")]
    // SPEC 10.2 row 2, 3.6 (PLAN G2077): a list or Tuple literal beside a lent value, at `ref/T`, `s/T` and `s/V`, is one temporary, dropped once with its statement; the generic `list` applies beside it as beside
    // a stored row (DECISIONS Q156).
    [InlineData("LentLiterals", LentLiteralsProgram, "2\ndrop 3\ndrop 2\n1\ndrop 4\n1\ndrop 5\nany\nany\nnumber\ndrop 1\n")]
    // SPEC 10.4 step 1 (PLAN G3619): the call chooses among the overloads as with typed sources: `5` fits `i32` directly, `ref/i64` by a borrow.
    [InlineData("ChosenObject", Pairs + "func t(c: bool) -> ()\n    Console.writeLine(pair(if c => cell(5) else => cell(five()), 5))\nt(true)\nt(false)", "object\nobject\n")]
    public void ExecutesScalarTemporaryBorrows(string name, string source, string output)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        ScalarEmissionTest.EmitFixture("ScalarTemporaryBorrow" + name, source, output);
    }

    [Theory]
    [InlineData("func keep(n: ref/i32) -> ref{n}/i32 => n\nfunc one() -> i32 => 1\nlet r = keep(one())\nlet s = r")]
    [InlineData("func keep(n: ref/i32) -> ref{n}/i32 => n\nlet r = keep(1)\nlet s = r")]
    [InlineData("func keep(p: (ref{origin a}/i32, ref{a}/i32)) -> ref{a}/i32 => p.0\nlet x: i32 = 2\nlet r = keep((x@ref, 1))\nlet s = r")]
    [InlineData("func keep(p: (ref{origin a}/(ref{a}/i32, i32), i32)) -> ref{a}/i32 => p.0.0\nlet x: i32 = 2\nlet r = keep(((x@ref, 1), 2))\nlet s = r")]
    [InlineData("func keep(p: (ref{origin a}/i32, ref{a}/i32)) -> ref{a}/i32 => p.0\nlet x: i32 = 2\nlet f = keep\nlet r = f((x@ref, 1))\nlet s = r")]
    [InlineData("let a: ref/i32 = 1\nlet s = a")]
    [InlineData("let v: i32 = 2\nvar x: ref/i32 = v@ref\nx = 1\nlet s = x")]
    [InlineData("let c = true\nlet v: i32 = 2\nlet x: ref/i32 = if c => v@ref else => 1\nlet s = x")]
    [InlineData("let c = true\nlet x: ref/i32 = if c => 1 else => 2\nlet s = x")]
    [InlineData("let a: ref/(raw/i32) = null\nlet s = a")]
    public void RejectsReturnedBorrowOfTemporaryAfterStatement(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 10.2 row 2 at an annotated initializer, its elements and an assignment source (PLAN G585): a literal at ref/U is its owner
    // temporary at U, borrowed for the statement; U supplies the literal's Type (the owner's O-201 (1) (a): i64) and an aggregate's
    // positions; a join holding a literal source is one temporary, its value (O-201 (2) (a)).
    [Theory]
    [InlineData("let a: ref/i32 = 1")]
    [InlineData("let x: (ref/i32, i32) = (1, 2)")]
    [InlineData("let x: [2 of ref/i32] = [2 of 1]")]
    [InlineData("let a: ref/i64 = 1")]
    [InlineData("let x: (ref/i64, i32) = (1, 2)")]
    [InlineData("let x: (ref/(i64, i64), i32) = ((1, 2), 3)")]
    [InlineData("let x: (ref/[2 of i32], i32) = ([1, 2], 3)")]
    [InlineData("let v: i32 = 2\nvar x: ref/i32 = v@ref\nx = 1")]
    [InlineData("let c = true\nlet x: (ref/i32, i32) = (if c => 1 else => 2, 3)")]
    [InlineData("let a: ref/(raw/i32) = null")]
    [InlineData("let c = true\nlet p: raw/i32 = null\nlet a: ref/(raw/i32) = if c => p else => null")]
    public void AcceptsTemporaryBorrowsAtAnnotatedInitializers(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null));
    }

    // SPEC 15.3.5, 15.3.6 (PLAN G585): a call's Origin fixed by invariance to a parameter's Origin `b` is judged against each borrowed
    // temporary's Place Origin, nested or through a function value: the temporary cannot outlive `b`, and the relation that fails passes no
    // Loan (SPEC 15.6.5; DECISIONS Q34).
    [Theory]
    [InlineData("fe", Invariant + "    return fe((1, 2), w)\n", "UnsatisfiedOriginRelation_Kd: return fe((1, 2), w)")]
    [InlineData("fi", Invariant + "    return fi(((n, 1), 2), w)\n", "UnsatisfiedOriginRelation_Kd: return fi(((n, 1), 2), w)")]
    [InlineData("fe-value", Invariant + "    let g = fe\n    return g((1, 2), w)\n", "UnsatisfiedOriginRelation_Kd: return g((1, 2), w)")]
    [InlineData("fe-n", Invariant + "    return fe((n, 2), w)\n", "")]
    public void JudgesATemporaryAgainstAnInvariantOrigin(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // SPEC 12.3.1, 14.9.2 (PLAN G585; PLAN G924 rules A and B, the owner's direction of 11-15 and O-333 R2 (a)): at ref/U a literal
    // source, or a join holding one, is fitted to U, so each misfit is its own record at U (one at `s`, one at `1`; one at `300`, also
    // beside a resting join); a fill and a mixed range are owner temporaries of U like any literal (BU-187's K2 and K3 removed), at a
    // let and at a call alike: each Literal part of a fill takes U's element Type at any depth (a Tuple, a join, a nested fill), and a
    // literal-only boundary takes U's S or E, `T` for `FromEnd<T>` (the FromEnd rows are valid).
    [Theory]
    [InlineData("string", Literals + "    let x: ref/string = if c => s else => 1\n", "TransferRequired_Kd: let x: ref/string = if c => s else => 1 | TypeMismatch_Kd: let x: ref/string = if c => s else => 1")]
    [InlineData("u8", Literals + "    let x: ref/u8 = if c => b else => 300\n", "InvalidNumericLiteral_Kd: let x: ref/u8 = if c => b else => 300")]
    [InlineData("fill", Literals + "    let x: ref/[2 of i64] = [2 of 1]\n", "")]
    [InlineData("fill-call", Literals + "    let r = kf([2 of 1])\n", "")]
    [InlineData("range", Literals + "    let x: ref/Range<i64, i32> = 0..v\n", "")]
    [InlineData("range-call", Literals + "    let r = km(0..v)\n", "")]
    [InlineData("controls", Literals + "    let x: ref/[2 of i32] = [2 of 1]\n    let r = kg([2 of 1]) + kn(0..w)\n", "")]
    [InlineData("fill-tuple-call", Composites + Literals + "    let r = kft([2 of (1, 2)])\n", "")]
    [InlineData("fill-join-call", Composites + Literals + "    let r = kf([2 of if c => 1 else => 2])\n", "")]
    [InlineData("fill-nested-call", Composites + Literals + "    let r = kff([2 of [2 of 1]])\n", "")]
    [InlineData("fill-controls", Composites + Literals + "    let r = kfu([2 of (1, 2)]) + kf([2 of w]) + kg([2 of if c => 1 else => 2])\n", "")]
    [InlineData("fromend-call", Composites + Literals + "    let x: ref/Range<i32, FromEnd<i32>> = v..^1\n    let r = kfe(v..^1) + kcf(v..=^1) + kfs(^1..v)\n", "")]
    public void FitsALiteralSourceAtTheReferent(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 10.2 row 2, 10.2.1, 3.5.3, 4.3.3, 4.6.2, 12.3.1 (PLAN G924 rules A and B, the owner's direction of 11-15 and O-333 R2 (a);
    // BU-187's K2 and K3 removed): a fill or mixed range at `ref/U` is the owner temporary of U, at a call as at a let, so a waiting part
    // (`idf(1)`), a part needing a value read (`wr`) and a join formed part by part take U's parts: the argument of a function, a method,
    // a construction, a labelled or explicitly instantiated call, at any depth and in either declaration order (all valid now). A
    // waiting part is no evidence for a Type argument (10.8) and, at a slot no evidence binds, takes its own Type after selection (the
    // owner's O-341 (a): wait-geninf, arm-geninf), and a typed boundary keeps its own Type against E
    // (rread32-call); a fill inside a Tuple literal argument is at the Tuple's element Type; a fill at a `ref/U` element of a Tuple or
    // array literal argument, and a fill as a Case payload at `ref/U` (10.5.1), is completed at U by the enclosing literal's and the
    // payload's own completion.
    [Theory]
    [InlineData("wait-call", Fills + "    let r = kf([2 of idf(1)])\n", "")]
    [InlineData("wait-let", Fills + "    let x: ref/[2 of i64] = [2 of idf(1)]\n", "")]
    [InlineData("wait32-call", Fills + "    let r = kf32([2 of idf(1)])\n", "")]
    [InlineData("wait32-let", Fills + "    let x: ref/[2 of i32] = [2 of idf(1)]\n", "")]
    [InlineData("read-call", Fills + "    let r = kf([2 of wr])\n", "")]
    [InlineData("read-let", Fills + "    let x: ref/[2 of i64] = [2 of wr]\n", "")]
    [InlineData("join-call", Fills + "    let r = kft([2 of if c => (1, 2) else => (3, 4)])\n", "")]
    [InlineData("join-call-use", Fills + "    let r = kft([2 of if c => (1, 2) else => (3, 4)])\n    let u: i32 = r\n", "")]
    [InlineData("join-let", Fills + "    let x: ref/[2 of (i64, i64)] = [2 of if c => (1, 2) else => (3, 4)]\n", "")]
    [InlineData("join32-call", Fills + "    let r = kft32([2 of if c => (1, 2) else => (3, 4)])\n", "")]
    [InlineData("wait-meth", Fills + "    let r = s.kf([2 of idf(1)])\n", "")]
    [InlineData("wait-init", Fills + "    let k = K.init([2 of idf(1)])\n", "")]
    [InlineData("wait-named", Fills + "    let r = kf(x: [2 of idf(1)])\n", "")]
    [InlineData("wait-gen", Fills + "    let r = kg<i64>([2 of idf(1)])\n", "")]
    [InlineData("wait-geninf", Fills + "    let r = kg([2 of idf(1)])\n", "")]
    [InlineData("wait-nest", Fills + "    let r = kn([2 of [2 of idf(1)]])\n", "")]
    [InlineData("wait-order", FillCaller + "    let r = kf([2 of idf(1)])\n    return r\n" + FillCallees + "func u() -> i32\n", "")]
    [InlineData("wait-tup", Fills + "    let r = kp((1, [2 of idf(1)]))\n", "")]
    [InlineData("wait-val", Fills + "    let k = kf\n    let r = k([2 of idf(1)])\n", "")]
    [InlineData("range-call", Fills + "    let r = kr(idf(1)..3)\n", "")]
    [InlineData("range-let", Fills + "    let x: ref/Range<i64, i64> = idf(1)..3\n", "")]
    [InlineData("range32-call", Fills + "    let r = kr32(idf(1)..3)\n", "")]
    [InlineData("rread-call", Fills + "    let r = kr(wr..3)\n", "")]
    [InlineData("rread32-call", Fills + "    let r = kr32(wr..3)\n", "NoApplicableOverload_Kd: let r = kr32(wr..3)")]
    [InlineData("typed-gen", Fills + "    let r = kg([2 of w])\n", "")]
    [InlineData("typed-meth", Fills + "    let r = s.kf([2 of w])\n", "")]
    [InlineData("element-tuple-call", FillElements + "    let r = kq((1, [2 of idf(1)]))\n", "")]
    [InlineData("element-tuple-let", FillElements + "    let x: (i64, ref/[2 of i64]) = (1, [2 of idf(1)])\n", "")]
    [InlineData("element-tuple32-call", FillElements + "    let r = kq32((1, [2 of idf(1)]))\n", "")]
    [InlineData("element-array-call", FillElements + "    let r = ka([[2 of idf(1)], [2 of idf(2)]])\n", "")]
    [InlineData("element-array32-call", FillElements + "    let r = ka32([[2 of idf(1)], [2 of idf(2)]])\n", "")]
    [InlineData("element-typed-call", FillElements + "    let r = kq((1, [2 of w]))\n", "")]
    [InlineData("payload-call", FillElements + "    let e = E.P([2 of idf(1)])\n", "")]
    [InlineData("payload32-call", FillElements + "    let e = E.P32([2 of idf(1)])\n", "")]
    public void CompletesAFillAtTheReferentItself(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2, 10.5.1, 3.6 (PLAN G924 rule B, O-333 R2 (a) and R6 (b); BU-187's exception is now Materialization's join row): a
    // value join at `ref/U`, a call's argument or a let's initializer, is one temporary of U, each source checked against U and the
    // selected source's value moved into it, borrowed once: the valid joins are accepted (fills, Tuple literals, a mixed range, an
    // independently typable source beside a fill, waiting calls), and a let's temporary ends with its statement (used after the let:
    // the Loan record).
    [Theory]
    [InlineData("arm-let", Fills + "    let x: ref/[2 of i64] = if c => [2 of idf(1)] else => [2 of idf(2)]\n", "")]
    [InlineData("arm32-call", Fills + "    let r = kf32(if c => [2 of idf(1)] else => [2 of idf(2)])\n", "")]
    [InlineData("arm32-let", Fills + "    let x: ref/[2 of i32] = if c => [2 of idf(1)] else => [2 of idf(2)]\n", "")]
    [InlineData("arm32-let-use", Fills + "    let x: ref/[2 of i32] = if c => [2 of idf(1)] else => [2 of idf(2)]\n    let r = kf32(x)\n", "ComparisonLoanConflict_Kd: let x: ref/[2 of i32] = if c => [2 of idf(1)] else => [2 of idf(2)]")]
    [InlineData("arm-geninf", Fills + "    let r = kg(if c => [2 of idf(1)] else => [2 of idf(2)])\n", "")]
    [InlineData("mix-call", Fills + "    let r = kf(if c => [2 of idf(1)] else => a)\n", "")]
    [InlineData("mix-let", Fills + "    let x: ref/[2 of i64] = if c => [2 of idf(1)] else => a\n", "")]
    [InlineData("mix32-call", Fills + "    let r = kf32(if c => [2 of idf(1)] else => a32)\n", "")]
    [InlineData("range-call", Fills + "    let r = kr(if c => idf(1)..3 else => idf(2)..4)\n", "")]
    [InlineData("range-let", Fills + "    let x: ref/Range<i64, i64> = if c => idf(1)..3 else => idf(2)..4\n", "")]
    [InlineData("range32-call", Fills + "    let r = kr32(if c => idf(1)..3 else => idf(2)..4)\n", "")]
    [InlineData("call-let", Fills + "    let x: ref/[2 of i64] = if c => idf([2 of 1]) else => idf([2 of 2])\n", "")]
    [InlineData("tuple-call", Fills + "    let r = kp(if c => (1, [2 of idf(1)]) else => (2, [2 of idf(2)]))\n", "")]
    [InlineData("tuple-ref", Fills + "    let r = ptr(if c => (n, 1) else => (n, 2))\n", "")]
    [InlineData("typed-call", Fills + "    let r = kf(if c => a else => a)\n", "")]
    public void AJoinAtTheReferentKeepsItsOneBorrow(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2 step 3, 3.6, 3.4.1 (PLAN G3555): a join at a declared `ref/U` or `objref/U` with an owner value among its sources, at any
    // depth, a call's or a construction's as well, is one temporary, borrowed once: the borrow outlives the source that gives it and ends
    // with the statement (used after it: the Loan record). A bare Non-Copy Place or a borrow of a Non-Copy value beside an owner value is
    // an error at the source, and a call that gives only a borrow finds no Type at U; Places and borrow values alone are taken one by one.
    // A join that fails at one source borrows the others one by one, so a function value beside an item has a Loan record too (erased-mixed;
    // DECISIONS Q13: SPEC does not give it, as it does not where the local is read later).
    [Theory]
    [InlineData("loop", OneValues + "    let r: ref/i64 = loop => exit same(1)\n", "")]
    [InlineData("loop-use", OneValues + "    let r: ref/i64 = loop => exit same(1)\n    let u: i32 = read(r)\n", "ComparisonLoanConflict_Kd: let r: ref/i64 = loop => exit same(1)")]
    [InlineData("label", OneValues + "    let r: ref/Box = label q: do\n        if c => exit to q Box.init(1)\n        exit to q Box.init(2)\n", "")]
    [InlineData("tuple", OneValues + "    let p: (i32, ref/i64) = (1, if c => five() else => five())\n", "")]
    [InlineData("tuple-use", OneValues + "    let p: (i32, ref/i64) = (1, if c => five() else => five())\n    let u: i32 = read(p.1)\n", "ComparisonLoanConflict_Kd: let p: (i32, ref/i64) = (1, if c => five() else => five())")]
    [InlineData("array", OneValues + "    let a: [1 of ref/Box] = [if c => Box.init(1) else => makeBox()]\n", "")]
    [InlineData("payload", OneValues + "    let o: Option<objref/Box> = .Some(if c => Box.init(1)@obj else => Box.init(2)@obj)\n", "")]
    [InlineData("nested", OneValues + "    let p: (i32, ref/i64) = (1, if c => (do => five()) else => (loop => exit same(2)))\n", "")]
    [InlineData("place", OneValues + "    let r: ref/Box = if c => b else => makeBox()\n", "TransferRequired_Kd: let r: ref/Box = if c => b else => makeBox()")]
    [InlineData("place-nested", OneValues + "    let r: ref/Box = if c => (do => makeBox()) else => b\n", "TransferRequired_Kd: let r: ref/Box = if c => (do => makeBox()) else => b")]
    [InlineData("borrow", OneValues + "    let r: ref/Box = if c => b@ref else => makeBox()\n", "TypeMismatch_Kd: let r: ref/Box = if c => b@ref else => makeBox()")]
    [InlineData("borrow-copy", OneValues + "    let r: ref/i64 = loop\n        if c => exit q\n        exit five()\n", "")]
    [InlineData("borrow-call", OneValues + "    let r: ref/i64 = loop\n        if c => exit five()\n        exit view()\n", "NoApplicableOverload_Kd: exit view()")]
    [InlineData("places-use", OneValues + "    let r: ref/Box = loop\n        if c => exit b\n        exit b@ref\n    let u: ref/Box = r\n", "")]
    [InlineData("static", OneValues + "    let r: ref/i32 = if c => Global.count else => same(5)\n", "")]
    [InlineData("erased-items", OneValues + "    let r: ref/((i32) -> i32) = if c => one else => two\n", "TypeMismatch_Kd: let r: ref/((i32) -> i32) = if c => one else => two")]
    [InlineData("erased-mixed", OneValues + "    let r: ref/((i32) -> i32) = if c => makeFunction() else => one\n", "ComparisonLoanConflict_Kd: let r: ref/((i32) -> i32) = if c => makeFunction() else => one | TypeMismatch_Kd: let r: ref/((i32) -> i32) = if c => makeFunction() else => one")]
    [InlineData("functions", OneValues + "    let r: ref/((i32) -> i32) = if c => makeFunction() else => (loop => exit makeFunction())\n", "")]
    public void AJoinOfCallsAtADeclaredTypeIsOneTemporary(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 10.2 rows 1 and 2, 3.4.1 (PLAN G954): an owned handle that is an owner value is borrowed at `ref/U` as any owner temporary of its Type,
    // whatever expression forms it; a Place that stores one, a part of a temporary included, is a handle slot, which no position borrows
    // implicitly. Beside a view of its object the two borrows are of one class and of two Types, so neither candidate is better (10.4), a join's too;
    // a generic candidate whose Contract the handle does not conform to is not applicable (8.3.2), and the view is selected.
    [Theory]
    [InlineData("call", OwnedHandles + "    let r = hold(make())\n", "")]
    [InlineData("construction", OwnedHandles + "    let r = hold(Box.init(1)@obj)\n", "")]
    [InlineData("generic-call", OwnedHandles + "    let r = hold(same(make()))\n", "")]
    [InlineData("shared", OwnedHandles + "    let r = holdArc(Box.init(1)@arc)\n", "")]
    [InlineData("moved", OwnedHandles + "    let r = hold(h@move)\n", "")]
    [InlineData("join", OwnedHandles + "    let r = hold(if c => make() else => (do => h@move))\n", "")]
    [InlineData("payload", OwnedHandles + "    let r: Option<ref/(obj/Box)> = .Some(make())\n", "")]
    [InlineData("let", OwnedHandles + "    let r: ref/(obj/Box) = make()\n", "")]
    [InlineData("slot", OwnedHandles + "    let r = any(make())\n", "")]
    [InlineData("value-call", OwnedHandles + "    let g = hold\n    let r = g(make())\n", "")]
    [InlineData("by-value", OwnedHandles + "    let r = own(make())\n", "")]
    [InlineData("let-use", OwnedHandles + "    let r: ref/(obj/Box) = make()\n    let k = hold(r)\n", "ComparisonLoanConflict_Kd: let r: ref/(obj/Box) = make()")]
    [InlineData("place", OwnedHandles + "    let r = hold(h)\n", "NoApplicableOverload_Kd: let r = hold(h)")]
    [InlineData("place-slot", OwnedHandles + "    let r = any(h)\n", "NoApplicableOverload_Kd: let r = any(h)")]
    [InlineData("part", OwnedHandles + "    let r = hold((make(), 1).0)\n", "NoApplicableOverload_Kd: let r = hold((make(), 1).0)")]
    [InlineData("join-place", OwnedHandles + "    let r = hold(if c => h else => make())\n", "TransferRequired_Kd: let r = hold(if c => h else => make())")]
    [InlineData("exclusive", OwnedHandles + "    let r = change(make())\n", "NoApplicableOverload_Kd: let r = change(make())")]
    [InlineData("payload-type", OwnedHandles + "    let r = use(make())\n", "NoApplicableOverload_Kd: let r = use(make())")]
    [InlineData("beside-view", OwnedHandles + "    let r = pick(make())\n", "AmbiguousBinding_Kd: let r = pick(make())")]
    [InlineData("beside-view-join", "struct Cell<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc cell<T>(v: T) -> obj/Cell<T> => Cell.init(v@move)@obj\nfunc see(x: objref/Cell<i32>) -> i32 => 0\nfunc see(x: ref/(obj/Cell<i32>)) -> i32 => 1\n" + OwnedHandles + "    let r = see(if c => cell(5) else => cell(6))\n", "AmbiguousBinding_Kd: let r = see(if c => cell(5) else => cell(6))")]
    [InlineData("beside-view-refuted", "func show<T>(x: ref/T) -> i32\n    T is Utf8Format\n    return 1\nfunc show(x: objref/Box) -> i32 => 2\n" + OwnedHandles + "    let r = show(make()) + show(5)\n", "")]
    [InlineData("beside-view-place", OwnedHandles + "    let r = pick(h)\n", "")]
    public void AHandleTemporaryIsBorrowedAsAnyOwnerTemporary(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2 step 3, 10.4 step 1, 10.5.1 (PLAN G1967): a join argument without an owner value among its sources is no value: each source is
    // borrowed, read or passed at `ref/U` as it would be there, also at a slot that the candidate leaves open, where the sources meet as the
    // borrows that they are there; an owner value among them makes the join one value, which a borrow value beside it does not fit.
    [Theory]
    [InlineData("ref-uniq", OwnedPlaces + "    let r = use(if c => w else => u)\n    u.v = 3\n", "")]
    [InlineData("uniq-ref", OwnedPlaces + "    let r = use(if c => u else => w)\n", "")]
    [InlineData("place-ref", OwnedPlaces + "    let r = use(if c => b else => w)\n", "")]
    [InlineData("place-uniq", OwnedPlaces + "    let r = use(if c => b else => u)\n", "")]
    [InlineData("nested", OwnedPlaces + "    let r = use(if c => (do => w) else => (if c => b else => (loop => exit u)))\n", "")]
    [InlineData("never", OwnedPlaces + "    let r = use(if c => w else => (if c => u else => return 1))\n", "")]
    [InlineData("waiting", OwnedPlaces + "    let r = use(if c => w else => same(u))\n", "")]
    [InlineData("payload", OwnedPlaces + "    let r: Option<ref/Box> = .Some(if c => w else => u)\n", "")]
    [InlineData("value-call", OwnedPlaces + "    let g = use\n    let r = g(if c => w else => u)\n", "")]
    [InlineData("overload", OwnedPlaces + "    let r = one(if c => w else => u)\n", "")]
    [InlineData("kept-write", OwnedPlaces + "    let k = keep(if c => w else => u)\n    a.v = 3\n    let r = use(k)\n", "ComparisonLoanConflict_Kd: a.v = 3")]
    [InlineData("slot", OwnedPlaces + "    let r = any(if c => w else => b)\n", "")]
    // SPEC 10.5.1 paragraph 2, 10.4 (DECISIONS Q153, Q156): the generic candidate applies as it does where the argument is one part, so each call answers as its twin `-one` does. A literal
    // that fits both widths, a Closure and a call that fit both functions are ambiguous; the generic candidate takes `m` as it is, so its result Type and its Loan count; a call that waits
    // lets the literal beside it take i32 first. With the Type of the literal or of the Function value written, `m` read, or the inner call in a `let` (`-typed`), the function for Box is called.
    [InlineData("slot-overload", Twice + "    let r = pick(if c => a else => w, 5)\n", "AmbiguousBinding_Kd: let r = pick(if c => a else => w, 5)")]
    [InlineData("slot-overload-one", Twice + "    let r = pick(a, 5)\n", "AmbiguousBinding_Kd: let r = pick(a, 5)")]
    [InlineData("slot-overload-typed", Twice + "    let r = pick(if c => a else => w, 5@i64)\n", "")]
    [InlineData("slot-overload-closure", Twice + "    let r = visit(if c => a else => w, func [] (k: i32) -> i32 => k + 1)\n", "AmbiguousBinding_Kd: let r = visit(if c => a else => w, func [] (k: i32) -> i32 => k + 1)")]
    [InlineData("slot-overload-closure-one", Twice + "    let r = visit(a, func [] (k: i32) -> i32 => k + 1)\n", "AmbiguousBinding_Kd: let r = visit(a, func [] (k: i32) -> i32 => k + 1)")]
    [InlineData("slot-overload-closure-typed", Twice + "    let f: (i32) -> i32 = func [] (k: i32) -> i32 => k + 1\n    let r = visit(if c => a else => w, f@move)\n", "")]
    [InlineData("slot-overload-call", Twice + "    tell(area(if c => a else => w))\n", "AmbiguousBinding_Kd: tell(area(if c => a else => w))")]
    [InlineData("slot-overload-call-one", Twice + "    tell(area(a))\n", "AmbiguousBinding_Kd: tell(area(a))")]
    [InlineData("slot-overload-call-typed", Twice + "    let r = area(if c => a else => w)\n    tell(r)\n", "")]
    [InlineData("slot-overload-result", Twice + "    var sum = 0\n    let r = width(if c => a else => w, m)\n    sum += r\n", "TypeMismatch_Kd: sum += r")]
    [InlineData("slot-overload-result-one", Twice + "    var sum = 0\n    let r = width(a, m)\n    sum += r\n", "TypeMismatch_Kd: sum += r")]
    [InlineData("slot-overload-result-typed", Twice + "    var sum = 0\n    let r = width(if c => a else => w, m@follow)\n    sum += r\n", "")]
    [InlineData("slot-overload-loan", Twice + "    let r = tag(if c => a else => w, m)\n    eat(a@move)\n    _ = r\n", "ComparisonLoanConflict_Kd: eat(a@move)")]
    [InlineData("slot-overload-loan-one", Twice + "    let r = tag(a, m)\n    eat(a@move)\n    _ = r\n", "ComparisonLoanConflict_Kd: eat(a@move)")]
    [InlineData("slot-overload-loan-typed", Twice + "    let r = tag(if c => a else => w, m@follow)\n    eat(a@move)\n    _ = r\n", "")]
    [InlineData("slot-overload-waiting", Twice + "    let r = larger(size(if c => a else => w), 300)\n", "NoApplicableOverload_Kd: let r = larger(size(if c => a else => w), 300)")]
    [InlineData("slot-overload-waiting-one", Twice + "    let r = larger(size(a), 300)\n", "NoApplicableOverload_Kd: let r = larger(size(a), 300)")]
    [InlineData("slot-overload-waiting-typed", Twice + "    let r = larger(size(if c => a else => w), 300@i64)\n", "")]
    [InlineData("slot-owner", OwnedPlaces + "    let r = any(if c => w else => Box.init(3))\n", "NoApplicableOverload_Kd: let r = any(if c => w else => Box.init(3))")]
    [InlineData("slot-waiting", OwnedPlaces + "    let n: i64 = 1\n    let r = any(if c => same(1) else => n@ref)\n", "")]
    [InlineData("slot-given", OwnedPlaces + "    let r = any<Box>(if c => w else => b)\n", "")]
    [InlineData("owner", OwnedPlaces + "    let r = use(if c => w else => Box.init(3))\n", "NoApplicableOverload_Kd: let r = use(if c => w else => Box.init(3))")]
    [InlineData("owner-place", OwnedPlaces + "    let r = use(if c => b else => Box.init(3))\n", "TransferRequired_Kd: let r = use(if c => b else => Box.init(3))")]
    [InlineData("moved", OwnedPlaces + "    let r = use(if c => b@move else => u)\n", "NoApplicableOverload_Kd: let r = use(if c => b@move else => u)")]
    [InlineData("exclusive", OwnedPlaces + "    let r = write(if c => w else => u)\n", "NoApplicableOverload_Kd: let r = write(if c => w else => u)")]
    public void AJoinArgumentWithoutAnOwnerValueIsFittedSourceBySource(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 10.5.1 paragraph 2, 10.2: the parts at one position of an argument meet as the borrows that they are there, so an owned
    // value beside a borrow of its Type binds T, at `ref/T` as at `objref/T`. What the call gives back is a borrow of each part (15.6): it ends
    // before the owned one is moved, written or dropped, whatever form holds the parts or the result.
    [Theory]
    [InlineData("choice", Lent + "    let r = read(keep(if c => h else => v))\n", "")]
    [InlineData("nested", Lent + "    let r = read(keep(if c => (do => h) else => (if c => v else => h)))\n", "")]
    [InlineData("exclusive", Lent + "    let u = h@«uniq»\n    let r = read(keep(if c => u else => b))\n", "")]
    [InlineData("list", Lent + "    let r = read(first([h, v]))\n", "")]
    [InlineData("list-temporary", Lent + "    let r = read(first([«new», v]))\n", "")]
    [InlineData("dictionary", Lent + "    let r = values([\"h\": h, \"v\": v])\n", "")]
    [InlineData("tuple-choice", Lent + "    let r = read(front(if c => (h, v) else => (v, h)))\n", "")]
    [InlineData("read-moved", Lent + "    let k = keep(if c => h else => v)\n    let r = read(k)\n    eat(h@move)\n", "")]
    [InlineData("moved", Lent + "    let k = keep(if c => h else => v)\n    eat(h@move)\n    let r = read(k)\n", "ComparisonLoanConflict_Kd: eat(h@move)")]
    [InlineData("moved-list", Lent + "    let k = first([v, h])\n    eat(h@move)\n    let r = read(k)\n", "ComparisonLoanConflict_Kd: eat(h@move)")]
    [InlineData("moved-dictionary", Lent + "    let k = values([\"h\": h, \"v\": v])\n    eat(h@move)\n    let r = k@move\n", "ComparisonLoanConflict_Kd: eat(h@move)")]
    [InlineData("moved-closure", Lent + "    let k = keep(if c => h else => v)\n    let f = func [k] () -> i32 => read(k)\n    eat(h@move)\n    let r = f()\n", "ComparisonLoanConflict_Kd: eat(h@move)")]
    [InlineData("written", Lent + "    let k = keep(if c => h else => v)\n    h.v = 7\n    let r = read(k)\n", "ComparisonLoanConflict_Kd: h.v = 7")]
    [InlineData("dropped-block", Lent + "    var k = v\n    if c\n        let g = «new»\n        k = keep(if c => g else => v)\n    let r = read(k)\n", "ComparisonLoanConflict_Kd: let g = «new»")]
    [InlineData("dropped-temporary", Lent + "    let k = first([«new», v])\n    let r = read(k)\n", "ComparisonLoanConflict_Kd: let k = first([«new», v])")]
    [InlineData("dropped-return", LentParts + "func pass(c: bool, v: «ref»{origin a}/Box) -> «ref»{a}/Box\n    let h = «new»\n    return keep(if c => h else => v)\nfunc t() -> i32\n", "ComparisonLoanConflict_Kd: let h = «new» | UnsatisfiedOriginRelation_Kd: return keep(if c => h else => v)")]
    public void TheOwnedAndTheLentPartsOfOnePositionMeetAsBorrows(string form, string program, string records)
    {
        Check("ref", "uniq", "Box", "Box.init(3)", " => ");
        Check("objref", "objuniq", "obj/Box", "Box.init(3)@obj", "\n    T is ObjectPayload\n    return ");

        void Check(string shared, string exclusive, string owned, string made, string body)
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}, {shared}", Fill(program) + "    return 0\n()", Fill(records));

            string Fill(string text) => text.Replace("«ref»", shared, StringComparison.Ordinal).Replace("«uniq»", exclusive, StringComparison.Ordinal)
                .Replace("«own»", owned, StringComparison.Ordinal).Replace("«new»", made, StringComparison.Ordinal).Replace("«gives»", body, StringComparison.Ordinal);
        }
    }

    // SPEC 14.9.2 step 3, 3.6, 10.3, 14.9.1 (PLAN G3581, G3582): what a source of a join gives at `objref/U` as at `ref/U` is an owner value by its
    // result, also a call's that waits for its Type or whose candidates the position alone decides, and the Unit of an omitted operand or a
    // structural end: the join is one temporary, borrowed once, and a bare Place or a borrow of the object beside it is an error.
    [Theory]
    [InlineData("generic", Handles + "    let p: objref/Cell<i32> = loop => exit cell(5)\n", "")]
    [InlineData("generic-use", Handles + "    let p: objref/Cell<i32> = loop => exit cell(5)\n    let k = p.v\n", "ComparisonLoanConflict_Kd: let p: objref/Cell<i32> = loop => exit cell(5)")]
    [InlineData("generic-tuple", Handles + "    let p: (objref/Cell<i32>, i32) = (if c => cell(5) else => cell(6), 1)\n", "")]
    [InlineData("generic-typed", Handles + "    let p: objref/Cell<i64> = if c => cell(5) else => (loop => exit cell(five()))\n", "")]
    [InlineData("generic-default", Handles + "    let p: objref/Cell<i64> = if c => cell(5) else => cell(6)\n", "NoApplicableOverload_Kd: let p: objref/Cell<i64> = if c => cell(5) else => cell(6)")]
    [InlineData("overload", Handles + "    let p: objref/Box = if c => pick(1) else => pick(2)\n", "")]
    [InlineData("overload-nested", Handles + "    let p: (objref/Box, i32) = (if c => (do => pick(1)) else => (loop => exit pick(2)), 1)\n", "")]
    [InlineData("overload-payload", Handles + "    let p: Option<objref/Box> = .Some(if c => pick(1) else => make(2))\n", "")]
    [InlineData("overload-argument", Handles + "    let k = read(if c => pick(1) else => pick(2))\n", "")]
    [InlineData("overload-assigned", Handles + "    var p: objref/Box = q\n    p = loop => exit pick(1)\n", "")]
    [InlineData("overload-place", Handles + "    let p: objref/Box = if c => pick(1) else => q\n", "TransferRequired_Kd: let p: objref/Box = if c => pick(1) else => q")]
    [InlineData("generic-borrow", Handles + "    let k = cell(3@i32)\n    let p: objref/Cell<i32> = if c => k@objref else => cell(5)\n", "TypeMismatch_Kd: let p: objref/Cell<i32> = if c => k@objref else => cell(5)")]
    [InlineData("nested-borrow", Handles + "    let k = cell(3@i32)\n    let p: objref/Cell<i32> = do => (if c => k@objref else => cell(5))\n", "TypeMismatch_Kd: let p: objref/Cell<i32> = do => (if c => k@objref else => cell(5))")]
    [InlineData("found-borrow", Handles + "    let k = cell(3@i32)\n    let p = if c => k@objref else => (if c => k@objref else => cell(5))\n", "TypeMismatch_Kd: let p = if c => k@objref else => (if c => k@objref else => cell(5))")]
    [InlineData("borrows-use", Handles + "    let p: objref/Box = if c => view(1, q@objref) else => q\n    let k = read(p)\n", "")]
    [InlineData("exit", Handles + "    let p: ref/() = loop => exit\n", "")]
    [InlineData("exit-use", Handles + "    let p: ref/() = loop => exit\n    let k = readUnit(p)\n", "ComparisonLoanConflict_Kd: let p: ref/() = loop => exit")]
    [InlineData("exit-place", Handles + "    let p: ref/() = loop\n        if c => exit u\n        exit\n", "")]
    [InlineData("exit-argument", Handles + "    let k = readUnit(loop => exit)\n", "")]
    [InlineData("end", Handles + "    let p: ref/() = do\n        say()\n        say()\n", "")]
    public void ASourceThatWaitsOrHasNoOperandIsAnOwnerValueByItsResult(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2 steps 2 and 3, 10.5.1 (PLAN G3619): a source of a join at an `objref/U` argument that waits for its Type is checked at the common Type
    // of the typed ones, as at a declared `objref/U`; alone (`alone`), or in a literal that each source has for itself (`parts`), it has only the
    // position, which excludes candidates and gives no Type; at a Target Result Type (`target`) it is checked at that, not at the typed
    // source's own Type. The waiting source chooses no candidate; the call chooses as with typed sources (`chosen`, `ambiguous`).
    [Theory]
    [InlineData("if", Shared + "    let r = see(if c => cell(5) else => cell(five()))\n", "")]
    [InlineData("last", Shared + "    let r = see(if c => cell(five()) else => cell(5))\n", "")]
    [InlineData("nested", Shared + "    let r = see(if c => (if c => cell(5) else => cell(6)) else => (loop => exit cell(five())))\n", "")]
    [InlineData("moved", Shared + "    let h = cell(five())\n    let r = see(if c => cell(5) else => h@move)\n", "")]
    [InlineData("slot", Shared + "    let r = seeAny(if c => cell(5) else => cell(five()))\n", "")]
    [InlineData("tuple", Shared + "    let r = seePart((if c => cell(5) else => cell(five()), 1))\n", "")]
    [InlineData("case", Shared + "    let r = see(if c => none(.None) else => cell(five()))\n", "")]
    [InlineData("overload-source", Shared + "    let r = see(if c => count(5) else => cell(five()))\n", "")]
    [InlineData("overload-shared", Shared + "    let r = see(if c => count(5) else => Cell<i64>.init(6)@rc)\n", "")]
    [InlineData("overload", Shared + "    let r: () = either(if c => cell(5) else => cell(five()))\n", "")]
    [InlineData("ambiguous", Shared + "    let r = both(if c => cell(5) else => cell(five()))\n", "AmbiguousBinding_Kd: let r = both(if c => cell(5) else => cell(five()))")]
    [InlineData("kept", Shared + "    let r = keep(if c => cell(5) else => cell(five()))\n    let k = see(r)\n", "ComparisonLoanConflict_Kd: let r = keep(if c => cell(5) else => cell(five()))")]
    [InlineData("alone", Shared + "    let r = see(if c => cell(5) else => cell(6))\n", "NoApplicableOverload_Kd: let r = see(if c => cell(5) else => cell(6))")]
    [InlineData("misfit", Shared + "    let r = see(if c => cell(1.5) else => cell(five()))\n", "NoApplicableOverload_Kd: let r = see(if c => cell(1.5) else => cell(five()))")]
    [InlineData("other-type", Shared + "    let r = see(if c => cell(5) else => cell(3@i32))\n", "NoApplicableOverload_Kd: let r = see(if c => cell(5) else => cell(3@i32))")]
    [InlineData("beside-place", Shared + "    let h = cell(five())\n    let r = see(if c => cell(5) else => h)\n", "NoApplicableOverload_Kd: let r = see(if c => cell(5) else => h)")]
    [InlineData("beside-borrow", Shared + "    let h = cell(five())\n    let r = see(if c => cell(5) else => h@objref)\n", "NoApplicableOverload_Kd: let r = see(if c => cell(5) else => h@objref)")]
    [InlineData("parts", Shared + "    let r = seePart(if c => (cell(5), 1) else => (cell(five()), 2))\n", "NoApplicableOverload_Kd: let r = seePart(if c => (cell(5), 1) else => (cell(five()), 2))")]
    [InlineData("chosen", Shared + "    let r: () = pair(if c => cell(5) else => cell(five()), 5)\n", "")]
    [InlineData("target", Shared + "    let r = run(if c => made(5) else => same64)\n", "")]
    [InlineData("target-object", Shared + "    var h = cell(five())\n    let w = five()\n    let r = see(if c => seen(5, w) else => h@objuniq)\n", "")]
    public void AWaitingSourceOfAJoinArgumentTakesTheTypeOfTheTypedOnes(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2 step 3, 10.3, 10.2.1 (PLAN G3702): where no source of a join at an `objref/U` is typed, the join has the one Type that a source has by its
    // literals' defaults and at which every other one checks, at an argument (`r`, a candidate whose U that Type is not is excluded) as at a declared
    // Type (`s`); so has a waiting call by the sources of a join that is its own argument (`literals`, `calls`, `lists`).
    [Theory]
    [InlineData("call", Alone + "    let r: i32 = either(if c => cell(5) else => none(.None))\n    let s: objref/Cell<i32> = if c => cell(5) else => none(.None)\n", "")]
    [InlineData("last", Alone + "    let r: i32 = either(if c => none(.None) else => cell(5))\n    let s: objref/Cell<i32> = if c => none(.None) else => cell(5)\n", "")]
    [InlineData("nested", Alone + "    let r: i32 = either(if c => none(.None) else => (if c => cell(same(5)) else => none(.None)))\n    let s: objref/Cell<i32> = if c => none(.None) else => (if c => cell(same(5)) else => none(.None))\n", "")]
    [InlineData("overload", Alone + "    let r: i32 = either(if c => cell(5) else => wide(5))\n    let s: objref/Cell<i32> = if c => cell(5) else => wide(5)\n", "")]
    [InlineData("slot", Alone + "    let r = seeAny(if c => cell(5) else => none(.None))\n    let s: objref/Cell<i32> = if c => cell(5) else => none(.None)\n", "")]
    [InlineData("literals", Alone + "    let r: i32 = either(cell(if c => 5 else => 6))\n    let s: objref/Cell<i32> = cell(if c => 5 else => 6)\n", "")]
    [InlineData("calls", Alone + "    let r: i32 = either(cell(if c => same(5) else => 6))\n    let s: objref/Cell<i32> = cell(if c => same(5) else => 6)\n", "")]
    [InlineData("lists", Alone + "    let r = seeList(cell(if c => [5] else => [6, 7]))\n    let s: objref/Cell<Array<i32>> = cell(if c => [5] else => [6, 7])\n", "")]
    [InlineData("literals-source", Alone + "    let r: i32 = either(if c => cell(if c => 5 else => 6) else => none(.None))\n    let s: objref/Cell<i32> = if c => cell(if c => 5 else => 6) else => none(.None)\n", "")]
    [InlineData("ambiguous", Alone + "    let r = two(if c => cell(5) else => none(.None))\n    let s: objref/Cell<i32> = if c => cell(5) else => none(.None)\n", "AmbiguousBinding_Kd: let r = two(if c => cell(5) else => none(.None))")]
    [InlineData("two-types", Alone + "    let r: i32 = either(if c => cell(5) else => cell(1.5))\n    let s: objref/Cell<i32> = if c => cell(5) else => cell(1.5)\n", "NoApplicableOverload_Kd: let r: i32 = either(if c => cell(5) else => cell(1.5)) | NoApplicableOverload_Kd: let s: objref/Cell<i32> = if c => cell(5) else => cell(1.5)")]
    [InlineData("misfit", Alone + "    let r = see(if c => cell(5) else => none(.None))\n    let s: objref/Cell<i64> = if c => cell(5) else => none(.None)\n", "NoApplicableOverload_Kd: let r = see(if c => cell(5) else => none(.None)) | NoApplicableOverload_Kd: let s: objref/Cell<i64> = if c => cell(5) else => none(.None)")]
    [InlineData("failed", Alone + "    let r: i32 = either(if c => cell(5) else => none(5))\n    let s: objref/Cell<i32> = if c => cell(5) else => none(5)\n", "NoApplicableOverload_Kd: let r: i32 = either(if c => cell(5) else => none(5)) | NoApplicableOverload_Kd: let s: objref/Cell<i32> = if c => cell(5) else => none(5)")]
    [InlineData("literal-types", Alone + "    let r: i32 = either(cell(if c => 5 else => 1.5))\n    let s: objref/Cell<i32> = cell(if c => 5 else => 1.5)\n", "NoApplicableOverload_Kd: let r: i32 = either(cell(if c => 5 else => 1.5)) | NoApplicableOverload_Kd: let s: objref/Cell<i32> = cell(if c => 5 else => 1.5)")]
    [InlineData("no-type", Alone + "    let r: i32 = either(if c => none(.None) else => none(.None))\n    let s: objref/Cell<i32> = if c => none(.None) else => none(.None)\n", "NoApplicableOverload_Kd: let r: i32 = either(if c => none(.None) else => none(.None)) | NoApplicableOverload_Kd: let s: objref/Cell<i32> = if c => none(.None) else => none(.None)")]
    public void AJoinWithoutATypedSourceTakesTheOneTypeThatASourceHasAlone(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2 step 3, 3.6: a Target Result Type `ref/U` that a join finds itself is as a declared one where the position acquires the join: with
    // an owner value that waited among its sources the join is one temporary of U, which the binding borrows until the statement ends (read
    // after it: the Loan record), and a borrow whose referent is no read Type does not fit U.
    [Theory]
    [InlineData("if", OneValues + "    let r = if c => q else => same(1)\n", "")]
    [InlineData("match", OneValues + "    let r = match c\n        true => same(1)\n        false => q\n", "")]
    [InlineData("loop", OneValues + "    let r = loop\n        if c => exit q\n        exit same(1)\n", "")]
    [InlineData("label", OneValues + "    let r = label w: do\n        if c => exit to w same(1)\n        exit to w q\n", "")]
    [InlineData("nested", OneValues + "    let r = if c => (do => q) else => (if c => same(1) else => q)\n", "")]
    [InlineData("tuple", OneValues + "    let p = (1, if c => q else => same(1) + 1)\n", "")]
    [InlineData("discard", OneValues + "    _ = if c => q else => same(1)\n", "")]
    [InlineData("read", OneValues + "    let r = if c => q else => same(1)\n    let u: i32 = read(r)\n", "ComparisonLoanConflict_Kd: let r = if c => q else => same(1)")]
    [InlineData("case", OneValues + "    let o: Option<i32> = .Some(2)\n    let r = if c => o@ref else => .Some(1)\n", "TypeMismatch_Kd: let r = if c => o@ref else => .Some(1)")]
    public void AJoinThatFindsAReferenceBesideAWaitingValueIsOneTemporary(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2 steps 3 and 4, 3.8, 15.6.1 (PLAN G3555): a join of Places and borrow values assigned to a `ref/U` or `objref/U` Place, whose
    // region is fixed before the sources bind, is fitted source by source: each source's own Origin is a relation to that region, never a
    // Type mismatch.
    [Theory]
    [InlineData("if", Assigns + "    var r: ref/Box = d\n    r = if c => d else => e\n    let k: i32 = read(r)\n", "")]
    [InlineData("if-borrow", Assigns + "    var r: ref/Box = d\n    r = if c => d else => q\n    let k: i32 = read(r)\n", "")]
    [InlineData("if-uniq", Assigns + "    var r: ref/Box = d\n    r = if c => u else => d\n    let k: i32 = read(r)\n", "")]
    [InlineData("loop", Assigns + "    var r: ref/Box = d\n    r = loop\n        if c => exit d\n        exit e\n    let k: i32 = read(r)\n", "")]
    [InlineData("do", Assigns + "    var r: ref/Box = d\n    r = do => e\n    let k: i32 = read(r)\n", "")]
    [InlineData("match", Assigns + "    var r: ref/Box = d\n    r = match n\n        1 => d\n        _ => e\n    let k: i32 = read(r)\n", "")]
    [InlineData("nested", Assigns + "    var r: ref/Box = d\n    r = if c => (do => e) else => (if n == 1 => d else => e)\n    let k: i32 = read(r)\n", "")]
    [InlineData("never", Assigns + "    var r: ref/Box = d\n    r = if c => e else => return 1\n    let k: i32 = read(r)\n", "")]
    [InlineData("while", Assigns + "    var r: ref/Box = d\n    var i = 0\n    while i < 3\n        r = if i == 1 => d else => e\n        i += 1\n    let k: i32 = read(r)\n", "")]
    [InlineData("number", Assigns + "    let x: i64 = 1\n    let y: i64 = 2\n    var r: ref/i64 = x\n    r = if c => x else => y\n    let k: i32 = count(r)\n", "")]
    [InlineData("object", Assigns + "    let o = Box.init(4)@obj\n    let p = Box.init(5)@obj\n    var r: objref/Box = o\n    r = if c => o else => p\n    let k: i32 = readObject(r)\n", "")]
    [InlineData("field", Assigns + "    var h = Hold.init(d)\n    h.r = if c => d else => e\n    let k: i32 = read(h.r)\n", "")]
    [InlineData("tuple", Assigns + "    var r: (ref/Box, i32) = (d, 1)\n    r = (if c => d else => e, 2)\n    let k: i32 = read(r.0)\n", "")]
    [InlineData("element", Assigns + "    var r: [2 of ref/Box] = [d, e]\n    r[0] = if c => d else => e\n    let k: i32 = read(r[0])\n", "")]
    [InlineData("inferred", Assigns + "    var r = d@ref\n    r = if c => d else => e\n    let k: i32 = read(r)\n", "")]
    [InlineData("follow", Assigns + "    var r: ref/Box = d\n    let w = r@uniq\n    w@follow = if c => d else => e\n    let k: i32 = read(r)\n", "")]
    public void AssignsAJoinOfPlacesSourceBySource(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2 steps 3 and 4, 3.8, 23.1.2 (PLAN G3555): a source that is a Place of the body, at a result `ref/U` of a declared region, has
    // its two independent records, the Loan that its borrow leaves at the Place's end and the relation of its Origin, and no Type mismatch.
    [Theory]
    [InlineData("place", Boxes + "func rg(c: bool, x: ref{origin a}/Box) -> ref{a}/Box\n    let b = Box.init(1)\n    return if c => x else => b\n", "ComparisonLoanConflict_Kd: let b = Box.init(1) | UnsatisfiedOriginRelation_Kd: return if c => x else => b")]
    [InlineData("nested", Boxes + "func rg(c: bool, x: ref{origin a}/Box) -> ref{a}/Box\n    let b = Box.init(1)\n    return if c => x else => (do => b)\n", "ComparisonLoanConflict_Kd: let b = Box.init(1) | UnsatisfiedOriginRelation_Kd: return if c => x else => (do => b)")]
    [InlineData("parameter", Boxes + "func rg(c: bool, p: Box, x: ref{origin a}/Box) -> ref{a}/Box => if c => p else => x\n", "ComparisonLoanConflict_Kd: func rg(c: bool, p: Box, x: ref{origin a}/Box) -> ref{a}/Box => if c => p else => x | UnsatisfiedOriginRelation_Kd: func rg(c: bool, p: Box, x: ref{origin a}/Box) -> ref{a}/Box => if c => p else => x")]
    public void RecordsALocalPlaceInAReturnedJoinByItsOrigin(string form, string program, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);
        Assert.Equal(2, CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(program + "()")).Length); // One record per relation.
    }

    // SPEC 10.2 row 2, 14.4, 14.9.2: a group (a label, parentheses) delivers the temporary its operand is, so the group's Type is that
    // value, which the group's one borrow takes: a labelled `do` or `loop` whose join its call decides at `ref/U`, also in parentheses,
    // and a value in parentheses at an annotated `ref/U` are built at U. Kept past its statement, the temporary is the Loan record; a
    // missing source is its own record alone. A Place in parentheses is that Place, borrowed where it is, so its borrow outlives the let;
    // a stored `uniq` one takes the shared-reference row in its own place (paren-uniq: SPEC 3.4.1, 10.2; PLAN G2109).
    [Theory]
    [InlineData("do", Groups + "    let r = rr(label l9: do\n        if a => exit to l9 p\n        exit to l9 rq\n    )\n", "")]
    [InlineData("loop", Groups + "    let r = rr(label l9: loop\n        if a => exit to l9 p\n        exit to l9 rq\n    )\n", "")]
    [InlineData("paren-do", Groups + "    let r = rr((label l9: do\n        if a => exit to l9 p\n        exit to l9 rq\n    ))\n", "")]
    [InlineData("paren-let", Groups + "    let y: ref/i64 = (v + 1)\n", "")]
    [InlineData("paren-let-use", Groups + "    let y: ref/i64 = (v + 1)\n    let b: i64 = y\n", "ComparisonLoanConflict_Kd: let y: ref/i64 = (v + 1)")]
    [InlineData("paren-place", Groups + "    let y: ref/i64 = (v)\n    let b: i64 = y\n", "")]
    [InlineData("paren-uniq", "func t2(u: uniq/i64) -> i32\n    let y: ref/i64 = (u)\n    let b: i64 = y\n    return 0\n" + Groups, "")]
    [InlineData("do-missing", Groups + "    let r = rr(label l9: do\n        if a => exit to l9 p\n        exit to l9 missing\n    )\n", "UnresolvedBinding_Kd: exit to l9 missing")]
    public void AGroupDeliversItsOperandsTemporary(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 14.9.2 steps 1 and 3, 15.6.3 (PLAN G2058): a join argument whose sources are all Places or borrow values is no one value: at
    // `ref/i64` each source is borrowed or passed, so a cleanup's write meets the live borrow of `n`, a returned borrow keeps `n`'s Loan
    // and returned `{sr}` cannot (kept-escape, as `n@ref` would: SPEC 15.6.1). A join with an owner value source (`mk()`) is one
    // value, read before the cleanup. A stored `uniq` source takes the shared-reference row at `ref/i32` beside a borrow value or another
    // `uniq` (pu-ref, pu-ref2, pu-uu: SPEC 10.2; PLAN G814-L's twins), also in parentheses, which keep a Place expression's classification
    // (pu-uu-paren, pu-uu-paren2, pu-uu-fail-paren, value-pu-uu-paren: SPEC 3.4.1; PLAN G2109). A function value's call takes the verdict
    // of its named twin: a Closure, a Function Type value and a second input (value-*), a retaining Closure (value-kept*), and an input
    // Origin another argument bounds too is solved from the join's evidence as well (value-meet, SPEC 15.3.6, 10.5.1), also where the join
    // is an array's element beside another (value-arr, value-arr-tup, value-arr-kept-write; a Tuple's component, value-tup: SPEC 4.3.1,
    // 10.5.1).
    [Theory]
    [InlineData("loop", Sources + "    us(rr(loop\n        defer => n += 10\n        if a => exit n\n        exit m\n    ))\n", "PlacementActivationConflict_Kd: defer => n += 10")]
    [InlineData("loop-ref", Sources + "    us(rr(loop\n        defer => n += 10\n        if a => exit n\n        exit sr\n    ))\n", "PlacementActivationConflict_Kd: defer => n += 10")]
    [InlineData("loop-value", Sources + "    us(rr(loop\n        defer => n += 10\n        if a => exit n\n        exit mk()\n    ))\n", "")]
    [InlineData("kept", Sources + "    let k = kf(if a => n else => m)\n    us(k)\n", "")]
    [InlineData("kept-write", Sources + "    let k = kf(if a => n else => m)\n    n = 4\n    us(k)\n", "ComparisonLoanConflict_Kd: n = 4")]
    [InlineData("nested", Sources + "    us(rr(if a => (if a => n else => m) else => sr))\n", "")]
    [InlineData("kept-escape", SourceCallees + "func e(a: bool, sr: ref/i64) -> ref{sr}/i64\n    var n: i64 = 1\n    return kf(if a => n else => sr)\n" + SourceBody, "UnsatisfiedOriginRelation_Kd: return kf(if a => n else => sr)")]
    [InlineData("pu-ref", "func pk(p: ref{origin a}/i32) -> i32 => 0\nfunc k(c: bool, n: ref/i32, u: uniq/i32) -> i32\n    return pk(if c => n else => u)\n" + Sources, "")]
    [InlineData("pu-ref2", "func pk2(p: ref{origin a}/i32, q: ref{origin b}/i32) -> i32 => 0\nfunc k(c: bool, n: ref/i32, u: uniq/i32) -> i32\n    return pk2(if c => n else => u, u)\n" + Sources, "")]
    [InlineData("pu-uu", "func pk(p: ref{origin a}/i32) -> i32 => 0\nfunc k(c: bool, u: uniq/i32, w: uniq/i32) -> i32\n    return pk(if c => u else => w)\n" + Sources, "")]
    [InlineData("pu-uu-paren", "func pk(p: ref{origin a}/i32) -> i32 => 0\nfunc k(c: bool, u: uniq/i32, w: uniq/i32) -> i32\n    return pk(if c => (u) else => w)\n" + Sources, "")]
    [InlineData("pu-uu-paren2", "func pk(p: ref{origin a}/i32) -> i32 => 0\nfunc k(c: bool, u: uniq/i32, w: uniq/i32) -> i32\n    return pk(if c => ((u)) else => w)\n" + Sources, "")]
    [InlineData("pu-uu-fail-paren", "func fail() -> Never => $abort(\"x\")\nfunc pk(p: ref{origin a}/i32) -> i32 => 0\nfunc k(d: i32, u: uniq/i32, w: uniq/i32) -> i32\n    return pk(match d\n        0 => (u)\n        1 => w\n        _ => fail()\n    )\n" + Sources, "")]
    [InlineData("value-pu-uu-paren", "func pk(p: ref{origin a}/i32) -> i32 => 0\nfunc k(c: bool, u: uniq/i32, w: uniq/i32) -> i32\n    let g = pk\n    return g(if c => (u) else => w)\n" + Sources, "")]
    [InlineData("value-loop", Sources + "    let gr = func (x: ref/i64) -> i64 => x\n    us(gr(loop\n        defer => n += 10\n        if a => exit n\n        exit m\n    ))\n", "PlacementActivationConflict_Kd: defer => n += 10")]
    [InlineData("value-fn", Sources + "    let gg: (ref/i64) -> i64 = rr\n    us(gg(loop\n        defer => n += 10\n        if a => exit n\n        exit m\n    ))\n", "PlacementActivationConflict_Kd: defer => n += 10")]
    [InlineData("value-two", Sources + "    let gt = func (x: i64, y: ref/i64) -> i64 => y\n    us(gt(1, loop\n        defer => n += 10\n        if a => exit n\n        exit m\n    ))\n", "PlacementActivationConflict_Kd: defer => n += 10")]
    [InlineData("value-lit", Sources + "    let gr = func (x: ref/i64) -> i64 => x\n    us(gr(loop\n        defer => n += 10\n        if a => exit n\n        exit 5\n    ))\n", "")]
    [InlineData("value-read", Sources + "    let gr = func (x: ref/i64) -> i64 => x\n    us(gr(loop\n        defer => us(n)\n        if a => exit n\n        exit m\n    ))\n", "")]
    [InlineData("value-kept", Sources + "    let kc = func (x: ref/i64) -> ref/i64 => x\n    let k = kc(if a => n else => m)\n    us(k)\n", "")]
    [InlineData("value-kept-write", Sources + "    let kc = func (x: ref/i64) -> ref/i64 => x\n    let k = kc(if a => n else => m)\n    n = 4\n    us(k)\n", "ComparisonLoanConflict_Kd: n = 4")]
    [InlineData("value-meet", "func kc2(v: ref{origin x}/i64, w: ref{x}/i64) -> i64 => 0\n" + Sources + "    let g2 = kc2\n    us(g2(if a => n else => m, sr))\n", "")]
    [InlineData("value-arr", "func ka(v: [2 of ref{origin x}/i64]) -> i64 => 0\n" + Sources + "    let g = ka\n    us(g([(if a => n else => m), sr]))\n", "")]
    [InlineData("value-arr-tup", "func kq(v: [2 of (ref{origin x}/i64, ref{x}/i64)]) -> i64 => 0\n" + Sources + "    let g = kq\n    us(g([((if a => n else => m), sr), (sr, sr)]))\n", "")]
    [InlineData("value-arr-kept-write", "func kr(v: [2 of ref{origin x}/i64], w: ref{x}/i64) -> ref{x}/i64 => w\n" + Sources + "    let g = kr\n    let k = g([(if a => n else => m), sr], sr)\n    n = 4\n    us(k)\n", "ComparisonLoanConflict_Kd: n = 4")]
    [InlineData("value-tup", "func kt(v: (ref{origin x}/i64, ref{x}/i64)) -> i64 => 0\n" + Sources + "    let h = kt\n    us(h(((if a => n else => m), sr)))\n", "")]
    public void AJoinOfPlacesIsBorrowedSourceBySource(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    // SPEC 10.2, 14.9.2 (the plan Expected Types, the owner's R9 (a)): a join of handle values at an `objref/U` is one handle temporary whose
    // object is borrowed once, for each handle Semantics and form of join; beside such a value a Place is not acquired by value, but moved
    // where it says so, and Places alone are borrowed source by source. An owner value gives no `objuniq` borrow.
    [Theory]
    [InlineData("values", "let r = look(if c => Box.init(1)@obj else => Box.init(2)@obj)", "")]
    [InlineData("place-i", "let r = look(if c => Box.init(1)@obj else => first)", "TransferRequired_Kd: let r = look(if c => Box.init(1)@obj else => first)")]
    [InlineData("moved", "let r = look(if c => Box.init(1)@obj else => first@move)", "")]
    [InlineData("places", "let r = look(if c => first else => second)\n    let s = look(first)", "")]
    [InlineData("shared", "let r = look(match c\n        true => Box.init(1)@arc\n        false => Box.init(2)@arc\n    ) + look(do => Box.init(1)@rc) + look(loop => exit Box.init(1)@obj)", "")]
    [InlineData("uniq-i", "let r = change(Box.init(1)@obj)", "NoApplicableOverload_Kd: let r = change(Box.init(1)@obj)")]
    public void AJoinOfHandlesAtAnObjectReferenceIsOneTemporary(string form, string statement, string records)
    {
        var source = "struct Box\n    public var v: i32\n    public init(v: i32) => self.v = v\nfunc look(x: objref/Box) -> i32 => 0\n" +
            "func change(x: objuniq/Box) -> i32 => 0\nfunc t(c: bool) -> i32\n    let first = Box.init(3)@obj\n    let second = Box.init(4)@obj\n    " + statement + "\n    return 0\n()";
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // SPEC 10.2 row 2, 15.3.6 (PLAN G585): a function value's call takes the Place Origin of every borrowed temporary that waits for its
    // solve as an input of its Origins, as a direct call does: a fill, a mixed range or a Tuple literal at the root, a fill at an
    // element. Kept past its statement, the temporary is the Loan record.
    [Theory]
    [InlineData("fill", Values + "    let g = kv\n    let r = g([2 of 1], n)\n", "")]
    [InlineData("range", Values + "    let g = kr\n    let r = g(0..v, n)\n", "")]
    [InlineData("tuple", Values + "    let g = kt\n    let r = g((1, 2), n)\n", "")]
    [InlineData("element", Values + "    let g = ke\n    let r = g(([2 of 1], 3), n)\n", "")]
    [InlineData("fill-use", Values + "    let g = kv\n    let r = g([2 of 1], n)\n    let b: i32 = r\n", "ComparisonLoanConflict_Kd: let r = g([2 of 1], n)")]
    [InlineData("range-use", Values + "    let g = kr\n    let r = g(0..v, n)\n    let b: i32 = r\n", "ComparisonLoanConflict_Kd: let r = g(0..v, n)")]
    public void AFunctionValueCallBorrowsItsWaitingTemporaries(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "    return 0\n()", records);

    [Theory]
    [InlineData("func bump(n: uniq/i32)\n    ()\nbump(1)")]
    [InlineData("func chooseBorrow(value: ref/i32) -> () => ()\nfunc chooseBorrow(value: ref/i64) -> () => ()\nchooseBorrow(1)")]
    [InlineData("func read(n: ref/u8) -> i32 => 0\nlet r = read(-1)")]
    [InlineData("func modify<T>(value: uniq/T) -> () => ()\nmodify(1)")]
    public void RejectsInvalidLiteralBorrows(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Generate(TextWriter.Null));
    }
}
