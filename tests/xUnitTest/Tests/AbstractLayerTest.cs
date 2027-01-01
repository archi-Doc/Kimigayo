// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.1.2, 8.2.3 (DECISIONS R7-M841; PLAN G3363, G3364, G3374): a pair's layer over an abstract Type is a Type of its own, the
/// same for a Type parameter, a caller's pair target, an associated Type and an associated family.</summary>
public class AbstractLayerTest
{
    private const string Layered = "struct Box\n    public let v: i32\n    public init(v: i32) => self.v = v\n" +
        "struct Entry<s/W> {origin q}\n    public let item: s/W\n    public let home: Option<s{q}/Box>\n" +
        "    public init(item: s/W, near: ref{q}/i32)\n        self.item = item@move\n        self.home = .None\n" +
        "struct Cell<s/W> {origin q}\n    public let item: s/W\n    public let box: s{q}/Box\n" +
        "    public init(item: s/W, box: s{q}/Box)\n        self.item = item@move\n        self.box = box@move\n    public func give(self: Self) -> s{q}/Box => self.box@move\n" +
        "struct Desk<s/W> {origin q}\n    public let cell: Cell<s/W>{q}\n    public init(cell: Cell<s/W>{q}) => self.cell = cell@move\n" +
        "func use<E>(e: E) -> i32 => 1\nfunc fits<s/W>(m: s/W, home: Option<s{origin w}/Box>) -> i32 => 1\n";

    private const string Associated = "contract Holder\n    associate Element\ncontract Lender\n    associate Lent{origin o} for ref{o}/Self\n" +
        "    func lend(self: ref{origin o}/Self) -> Self.Lent{o}\nstruct Num\n    Self is Holder\n    associate Element is i32\n    public init() => ()\n" +
        "struct Look {origin a}\n    Self is Holder\n    associate Element is ref{a}/i32\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n" +
        "struct Seen\n    Self is Lender\n    associate Lent{origin o} is ref{o}/i32\n    public var n: i32\n    public init(n: i32) => self.n = n\n" +
        "    public func lend(self: ref{origin o}/Self) -> Self.Lent{o} => self.n@ref\n";

    private const string Turn = "func turnU<t/U>(m: Option<t/U>, x: Cell<U>{origin w}) -> Desk<U>{w}\n    t is owner or ref\n    return Desk.init(x@move)\n" +
        "func turnE<T>(k: ref/T, x: Cell<T.Element>{origin w}) -> Desk<T.Element>{w}\n    T is Holder\n    return Desk.init(x@move)\n" +
        "func turnL<T>(k: ref{origin a}/T, x: Cell<T.Lent{a}>{origin w}) -> Desk<T.Lent{a}>{w}\n    T is Lender\n    return Desk.init(x@move)\n";

    private const string Stored = "struct P<s/W> {origin q}\n    public let n: Option<s{q}/Box>\n    public init(k: ref{q}/i32) => self.n = .None\n" +
        "struct It<s/W> {origin q}\n    Self is Holder\n    associate Element is s{q}/Box\n    public init(k: ref{q}/i32) => ()\nfunc two<s/W>(m: s/W, o: Option<s{origin w}/Box>) -> i32 => 0\n";

    private const string Keep = "struct Keep<T> {origin j}\n    T is Holder\n    public let z: It<T.Element>{j}.Element\n    public init(z: It<T.Element>{j}.Element) => self.z = z@move\nfunc run(c: () -> i32) -> i32 => c()\n";

    private const string Calls = "func put<s/W>(m: s/W, n: (s/Box) -> i32, k: s/Box) -> i32 => n(k@move)\nfunc pair<T>(x: T, y: T) -> (T, T) => (x@move, y@move)\n" +
        "func two<s/W>(m: s/W, n: (s/Box, s/Box)) -> i32 => 2\n" +
        "func itemU<t/U>(m: Option<t/U>, u: U, k: Cell<U>{origin w}) -> i32\n    t is owner or ref\n    let f = put<U>\n    return f(u@move, func (x) => 3, k@move.give())\n" +
        "func callE<T>(k: ref/T, u: T.Element, x: Cell<T.Element>{origin w}, y: Cell<T.Element>{w}) -> i32\n    T is Holder\n    return put(u@move, func (x) => 4, x@move.give()) + 1\n" +
        "func twoU<t/U>(m: Option<t/U>, u: U, x: Cell<U>{origin w}, y: Cell<U>{w}) -> i32\n    t is owner or ref\n    return two(u@move, pair(x@move.give(), y@move.give()))\n" +
        "public func main()\n    let i = 5\n    let b = Box.init(8)\n    let p: Option<i32> = .None\n    let q: Option<ref/(ref/i32)> = .None\n    let num = Num.init()\n    let look = Look.init(i@ref)\n" +
        "    Console.writeLine(\"\\(itemU(p@move, 1, Cell.init(6, Box.init(7))))\")\n    Console.writeLine(\"\\(itemU(q@move, i@ref, Cell.init(i@ref, b@ref)))\")\n" +
        "    Console.writeLine(\"\\(callE(num@ref, 1, Cell.init(6, Box.init(1)), Cell.init(6, Box.init(2))))\")\n    Console.writeLine(\"\\(callE(look@ref, i@ref, Cell.init(i@ref, b@ref), Cell.init(i@ref, b@ref)))\")\n" +
        "    let r: Option<i32> = .None\n    Console.writeLine(\"\\(twoU(r@move, 1, Cell.init(6, Box.init(3)), Cell.init(6, Box.init(4))))\")\n    Console.writeLine(\"end\")\n";

    // One body for each abstract Type T. The layers of an Entry hold q, the Loan of `c`, which `s{q}/Box` names (15.6.5): the Entry is used
    // before the write of `c` or after it, and is returned with the caller's Loan or with a local's. Its slot fits `s/Box` beside a T, not
    // beside the Entry of another Type Y, and a written `Entry<T>` takes a T and no `ref/T`.
    [Theory]
    [InlineData("<X>(m: i32, x: X, y: X", "", "X")]
    [InlineData("<t/U>(m: Option<t/U>, x: U, y: U", "    t is owner or ref\n", "U")]
    [InlineData("<T>(m: ref/T, x: T.Element, y: T.Element", "    T is Holder\n", "T.Element")]
    [InlineData("<T>(m: ref{origin a}/T, x: T.Lent{a}, y: T.Lent{a}", "    T is Lender\n", "T.Lent{a}")]
    public void ALayerIsOneTypePerAbstractType(string header, string premise, string type)
    {
        const string Entry = "    var c = 2\n    let e = Entry.init(x@move, c@ref)\n";
        Check("inferred", ") -> i32", Entry + "    let r = use(e@move)\n    c = 3\n    return r + c\n", string.Empty);
        Check("written after", ") -> i32", Entry + "    c = 3\n    return use(e@move)\n", "ComparisonLoanConflict_Kd: c = 3");
        Check("fits", ") -> i32", Entry + "    return fits(y@move, e.home@move)\n", string.Empty);
        Check("another", ", other: Y) -> i32", Entry.Replace("x@move", "other@move", StringComparison.Ordinal) + "    return fits(y@move, e.home@move)\n", "NoApplicableOverload_Kd: return fits(y@move, e.home@move)");
        Check("explicit", ") -> i32", $"    let c = 2\n    let e = Entry<{type}>.init(x@move, c@ref)\n    return use(e@move)\n", string.Empty);
        Check("borrowed", ") -> i32", $"    let c = 2\n    let e = Entry<{type}>.init(x@ref@ref, c@ref)\n    return use(e@move)\n", $"NoApplicableOverload_Kd: let e = Entry<{type}>.init(x@ref@ref, c@ref)");
        Check("returned", $", c: ref{{origin w}}/i32) -> Entry<{type}>{{w}}", "    return Entry.init(x@move, c)\n", string.Empty);
        Check("local", $", c: ref{{origin w}}/i32) -> Entry<{type}>{{w}}", "    let d = 2\n    return Entry.init(x@move, d@ref)\n", "UnsatisfiedOriginRelation_Kd: return Entry.init(x@move, d@ref)");

        void Check(string form, string rest, string body, string records)
            => CompilationTestHelper.AssertRecordsAtLines($"{type} {form}", Layered + Associated + "func call" + (form == "another" ? header.Replace(">(", ", Y>(", StringComparison.Ordinal) : header) + rest + "\n" + premise + body + "()", records);
    }

    // A Type without Origins keeps the layer's own ones: at i32 the layer is Box, at `ref/i32` it is `ref/Box` and holds its Loan (8.1.2, 15.6.5).
    // A premise that equates the abstract Type with another, or that proves it owner, moves the layer with it (8.2.3, 8.4.4, 13.5.5).
    [Theory]
    [InlineData("u-loan", "public func main()\n    var b = Box.init(8)\n    let i = 5\n    let q: Option<ref/(ref/i32)> = .None\n    let e = turnU(q@move, Cell.init(i@ref, b@ref))\n    b = Box.init(9)\n    Console.writeLine(\"\\(e.cell.box.v)\")\n", "ComparisonLoanConflict_Kd: b = Box.init(9)")]
    [InlineData("e-loan", "public func main()\n    let n = 5\n    var b = Box.init(8)\n    let look = Look.init(n@ref)\n    let e = turnE(look@ref, Cell.init(n@ref, b@ref))\n    b = Box.init(9)\n    Console.writeLine(\"\\(e.cell.box.v)\")\n", "ComparisonLoanConflict_Kd: b = Box.init(9)")]
    [InlineData("l-loan", "public func main()\n    var b = Box.init(8)\n    let z = Seen.init(3)\n    let e = turnL(z@ref, Cell.init(z@ref.lend(), b@ref))\n    b = Box.init(9)\n    Console.writeLine(\"\\(e.cell.box.v)\")\n", "ComparisonLoanConflict_Kd: b = Box.init(9)")]
    [InlineData("l-item", "public func main()\n    let b = Box.init(8)\n    var z = Seen.init(3)\n    let e = turnL(z@ref, Cell.init(z@ref.lend(), b@ref))\n    z = Seen.init(4)\n    Console.writeLine(\"\\(e.cell.item@follow)\")\n", "ComparisonLoanConflict_Kd: z = Seen.init(4)")]
    [InlineData("u-owner", "func f(b: ref/Box)\n    let p: Option<i32> = .None\n    let e = turnU(p@move, Cell.init(6, b))\n", "NoApplicableOverload_Kd: let e = turnU(p@move, Cell.init(6, b))")]
    [InlineData("e-owner", "func f(b: ref/Box)\n    let k = Num.init()\n    let e = turnE(k@ref, Cell.init(6, b))\n", "NoApplicableOverload_Kd: let e = turnE(k@ref, Cell.init(6, b))")]
    [InlineData("e-ref", "func f(n: ref/i32)\n    let k = Look.init(n)\n    let e = turnE(k@ref, Cell.init(n, Box.init(7)))\n", "NoApplicableOverload_Kd: let e = turnE(k@ref, Cell.init(n, Box.init(7)))")]
    [InlineData("equal", "func f<T, V>(k: ref/T, x: T.Element, y: V, c: ref/i32) -> i32\n    T is Holder\n    T.Element is V\n    return fits(y@move, Entry.init(x@move, c).home@move)\n", "")]
    [InlineData("equal-i", "func f<T, V>(k: ref/T, x: T.Element, y: V, c: ref/i32) -> i32\n    T is Holder\n    return fits(y@move, Entry.init(x@move, c).home@move)\n", "NoApplicableOverload_Kd: return fits(y@move, Entry.init(x@move, c).home@move)")]
    [InlineData("closed", "func f<T>(k: ref/T, x: T.Element, c: ref/i32) -> Option<Box>\n    T is Holder\n    T.Element is i32\n    return Entry.init(x@move, c).home@move\n", "")]
    [InlineData("closed-i", "func f<T>(k: ref/T, x: T.Element, c: ref/i32) -> Option<Box>\n    T is Holder\n    return Entry.init(x@move, c).home@move\n", "TypeMismatch_Kd: return Entry.init(x@move, c).home@move")]
    [InlineData("payload", "func f<T>(k: ref/T, x: T.Element, c: ref/i32) -> Option<Box>\n    T is Holder\n    T.Element is ObjectPayload\n    return Entry.init(x@move, c).home@move\n", "")]
    [InlineData("owner", "func f<t/U>(m: Option<t/U>, x: U, c: ref/i32) -> Option<Box>\n    t is owner\n    return Entry.init(x@move, c).home@move\n", "")]
    [InlineData("owner-i", "func f<t/U>(m: Option<t/U>, x: U, c: ref/i32) -> Option<Box>\n    t is owner or ref\n    return Entry.init(x@move, c).home@move\n", "TypeMismatch_Kd: return Entry.init(x@move, c).home@move")]
    [InlineData("nested", "func hand<T>(k: ref/T, x: T.Element, h: Option<Entry<T.Element>{origin w}>) -> i32\n    T is Holder\n    return 1\nfunc f<T>(k: ref/T, x: T.Element, y: T.Element, c: ref/i32) -> i32\n    T is Holder\n    return hand(k, y@move, .Some(Entry.init(x@move, c)))\n", "")]
    [InlineData("nested-i", "func hand<T>(k: ref/T, x: T.Element, h: Option<Entry<T.Element>{origin w}>) -> i32\n    T is Holder\n    return 1\nfunc f<T, K>(k: ref/T, o: ref/K, x: T.Element, y: K.Element, c: ref/i32) -> i32\n    T is Holder\n    K is Holder\n    return hand(o, y@move, .Some(Entry.init(x@move, c)))\n", "NoApplicableOverload_Kd: return hand(o, y@move, .Some(Entry.init(x@move, c)))")]
    [InlineData("moved", "func f<T>(k: ref/T, x: T.Element, c: ref/i32) -> i32\n    T is Holder\n    let e = Entry.init(x@move, c)\n    let a = use(e@move)\n    return use(e@move)\n", "MovedPlace_Kd: return use(e@move)")]
    [InlineData("closure", "func f<T>(k: ref/T, x: T.Element, c: ref/i32) -> i32\n    T is Holder\n    let e = Entry.init(x@move, c)\n    let g = func [e@ref] () -> i32 => 1\n    return g()\n", "")]
    public void ALayerFollowsWhatItsAbstractTypeIs(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Layered + Associated + Turn + program + (program.Contains("func main", StringComparison.Ordinal) ? string.Empty : "()"), records);

    // PLAN G3363, G3364, G3374: a Struct's Fields, its associated Type and a signature that form a layer over a caller's pair target or an
    // associated Type; the first program is G3374's. Each had a CheckFaulted_Kd or a PrerequisiteUnavailable_Kd without a cause.
    [Theory]
    [InlineData("tgt", "func label<t/U>(like: t/U, x: U) -> i32\n    t is owner or ref\n    let c = 2\n    let e = Entry.init(x@move, c@ref)\n    return c\npublic func main() => Console.writeLine(\"\\(label(5, 6))\")\n", "")]
    [InlineData("2e-s3", "func call<T>(x: T.Element, c: ref/i32) -> i32\n    T is Holder\n    return two(x@move, P<T.Element>.init(c).n@move)\n()", "")]
    [InlineData("2e-s4", "func call<T, R>(x: T.Element, y: R.Element, c: ref/i32) -> i32\n    T is Holder\n    R is Holder\n    return two(x@move, P<R.Element>.init(c).n@move)\n()", "NoApplicableOverload_Kd: return two(x@move, P<R.Element>.init(c).n@move)")]
    [InlineData("2u-s3", "func call<t/U>(m: t/U, x: U, c: ref/i32) -> i32\n    t is owner or ref\n    return two(x@move, P<U>.init(c).n@move)\n()", "")]
    [InlineData("2u-s4", "func call<t/U, r/V>(m: t/U, x: U, n: r/V, y: V, c: ref/i32) -> i32\n    t is owner or ref\n    r is owner or ref\n    return two(x@move, P<V>.init(c).n@move)\n()", "NoApplicableOverload_Kd: return two(x@move, P<V>.init(c).n@move)")]
    [InlineData("4-e2", "func g<t/U>(m: t/U, x: U, f: Option<It<U>{origin j}.Element>) -> i32\n    t is owner or ref\n    return 0\nfunc call(a: i32) -> i32 => g(a@ref, 1, .None)\n()", "")]
    [InlineData("4-e2-i", "func g<t/U>(m: t/U, x: U, f: Option<It<U>{origin j}.Element>) -> i32\n    t is owner or ref\n    return 0\nfunc call(a: i32, b: Option<ref/Box>) -> i32 => g(a@ref, 1, b)\n()", "NoApplicableOverload_Kd: func call(a: i32, b: Option<ref/Box>) -> i32 => g(a@ref, 1, b)")]
    [InlineData("4-e3", "func g<T>(m: T, x: T.Element, f: Option<It<T.Element>{origin j}.Element>) -> i32\n    T is Holder\n    return 0\nfunc call() -> i32 => g(Num.init(), 1, .None)\n()", "")]
    [InlineData("4-h8", "func res<t/U>(m: t/U, k: ref{origin j}/i32) -> Option<It<U>{j}.Element>\n    t is owner or ref\n    return .None\nfunc call(a: i32) -> i32\n    let o: Option<Box> = res(a@ref, a@ref)\n    return 0\n()", "")]
    [InlineData("4-h8-i", "func res<t/U>(m: t/U, k: ref{origin j}/i32) -> Option<It<U>{j}.Element>\n    t is owner or ref\n    return .None\nfunc call(a: i32) -> i32\n    let o: Option<bool> = res(a@ref, a@ref)\n    return 0\n()", "NoApplicableOverload_Kd: let o: Option<bool> = res(a@ref, a@ref)")]
    public void ALayerOverAnAbstractTypeIsStoredAndNamed(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Layered + Associated + Stored + program, records);

    // SPEC 8.1.2, 8.2.3, 8.6.1 (DECISIONS R7-M841): where a substitution gives the projection a Self that declares the conformance, or a built-in one, the layer
    // is formed from the Type stated there, in a Field, a payload, a parameter and a result, whatever Origin or quantification its reference or a
    // condition names; so its Loan is known (15.6.5). A slot is judged by the Type that a premise of its declaration gives (15.3.5: `j` is Phantom where
    // the Field is a Box). A specification that names itself through a layer, or grows, names no Type (8.3.3).
    [Theory]
    [InlineData("field", "public func main()\n    let k = Keep<Num>{static}.init(Box.init(3))\n    Console.writeLine(\"\\(k.z.v)\")\n", "")]
    [InlineData("field-i", "public func main()\n    let b = Box.init(3)\n    let k = Keep<Num>.init(b@ref)\n    Console.writeLine(\"\\(k.z.v)\")\n", "NoApplicableOverload_Kd: let k = Keep<Num>.init(b@ref)")]
    [InlineData("borrow", "public func main()\n    var b = Box.init(3)\n    let k = Keep<Look>.init(b@ref)\n    Console.writeLine(\"\\(k.z.v)\")\n    b = Box.init(4)\n", "")]
    [InlineData("borrow-i", "public func main()\n    var b = Box.init(3)\n    let k = Keep<Look>.init(b@ref)\n    b = Box.init(4)\n    Console.writeLine(\"\\(k.z.v)\")\n", "ComparisonLoanConflict_Kd: b = Box.init(4)")]
    [InlineData("captured", "public func main()\n    let k = Keep<Num>{static}.init(Box.init(3))\n    let c = func [k@move] () -> i32 => k.z.v\n    Console.writeLine(\"\\(run(c@move))\")\n", "")]
    [InlineData("captured-i", "public func main()\n    let b = Box.init(3)\n    let k = Keep<Look>.init(b@ref)\n    let c = func [k@move] () -> i32 => k.z.v\n    Console.writeLine(\"\\(run(c@move))\")\n", "UnsatisfiedConstraint_Kd: Console.writeLine(\"\\(run(c@move))\")")]
    [InlineData("payload", "enum Maybe<T> {origin j}\n    T is Holder\n    Full(It<T.Element>{j}.Element)\n    Empty\npublic func main()\n    let m: Maybe<Num>{static} = .Full(Box.init(3))\n    match m@ref\n        .Full(let z) => Console.writeLine(\"\\(z.v)\")\n        .Empty => ()\n", "")]
    [InlineData("inherited", "open struct Low\n    Self is Holder\n    associate Element is i32\n    public init() => ()\nstruct Sub: Low\n    public init() : base() => ()\npublic func main()\n    let k = Keep<Sub>{static}.init(Box.init(3))\n    Console.writeLine(\"\\(k.z.v)\")\n", "")]
    [InlineData("one way", "contract H1: Holder\ncontract H2: Holder\ncontract Tag\n    associate K\nstruct Ti\n    Self is Tag\n    associate K is i32\nstruct Way<T>\n    Self is H1 when T is Tag, T.(Tag).K is i32\n        associate Holder.Element is i32\n    Self is H2 when T is Tag, T.(Tag).K is bool\n        associate Holder.Element is ref{static}/i32\npublic func main()\n    let k = Keep<Way<Ti>>{static}.init(Box.init(3))\n    Console.writeLine(\"\\(k.z.v)\")\n", "")]
    [InlineData("one way-i", "contract H1: Holder\ncontract H2: Holder\ncontract Tag\n    associate K\nstruct Ti\n    Self is Tag\n    associate K is i32\nstruct Way<T>\n    Self is H1 when T is Tag, T.(Tag).K is i32\n        associate Holder.Element is i32\n    Self is H2 when T is Tag, T.(Tag).K is bool\n        associate Holder.Element is ref{static}/i32\npublic func main()\n    let b = Box.init(3)\n    let k = Keep<Way<Ti>>.init(b@ref)\n    Console.writeLine(\"\\(k.z.v)\")\n", "NoApplicableOverload_Kd: let k = Keep<Way<Ti>>.init(b@ref)")]
    [InlineData("built-in", "struct Turn<T>\n    T is IntoIterable\n    public let z: It<T.(IntoIterable).IteratorType>{static}.Element\n    public init(z: It<T.(IntoIterable).IteratorType>{static}.Element) => self.z = z@move\npublic func main()\n    let k = Turn<[3 of i32]>.init(Box.init(3))\n    Console.writeLine(\"\\(k.z.v)\")\n", "")]
    [InlineData("sum", "struct Sum<T>\n    T is Addable<T>\n    public let z: It<T.(Addable<T>).Output>{static}.Element\n    public init(z: It<T.(Addable<T>).Output>{static}.Element) => self.z = z@move\npublic func main()\n    let k = Sum<i32>.init(Box.init(3))\n    Console.writeLine(\"\\(k.z.v)\")\n", "")]
    [InlineData("quantified", "contract Sel<T>\n    associate Item\nstruct Seer\n    Self is Sel<(ref/i32) -> i32>\n    associate Sel<(ref/i32) -> i32>.Item is ref{static}/i32\n    public init() => ()\nfunc show<T>(t: ref/T, b: It<T.(Sel<(ref/i32) -> i32>).Item>{origin j}.Element) -> It<T.(Sel<(ref/i32) -> i32>).Item>{j}.Element\n    T is Sel<(ref/i32) -> i32>\n    return b@move\npublic func main()\n    var b = Box.init(3)\n    let r = show(Seer.init()@ref, b@ref)\n    Console.writeLine(\"\\(r.v)\")\n    b = Box.init(4)\n", "")]
    [InlineData("quantified-i", "contract Sel<T>\n    associate Item\nstruct Seer\n    Self is Sel<(ref/i32) -> i32>\n    associate Sel<(ref/i32) -> i32>.Item is ref{static}/i32\n    public init() => ()\nfunc show<T>(t: ref/T, b: It<T.(Sel<(ref/i32) -> i32>).Item>{origin j}.Element) -> It<T.(Sel<(ref/i32) -> i32>).Item>{j}.Element\n    T is Sel<(ref/i32) -> i32>\n    return b@move\npublic func main()\n    var b = Box.init(3)\n    let r = show(Seer.init()@ref, b@ref)\n    b = Box.init(4)\n    Console.writeLine(\"\\(r.v)\")\n", "ComparisonLoanConflict_Kd: b = Box.init(4)")]
    [InlineData("reference", "contract Find<K>\n    associate Item\nstruct Table {origin c}\n    Self is Find<ref{c}/i32>\n    associate Find<ref{c}/i32>.Item is ref{c}/i32\n    public let k: ref{c}/i32\n    public init(k: ref{c}/i32) => self.k = k\nfunc at<T>(t: ref/T, near: ref{origin a}/i32, z: It<T.(Find<ref{a}/i32>).Item>{origin j}.Element) -> It<T.(Find<ref{a}/i32>).Item>{j}.Element\n    T is Find<ref{a}/i32>\n    return z@move\npublic func main()\n    let one: i32 = 1\n    var b = Box.init(3)\n    let o = one@ref\n    let t = Table.init(o)\n    let r = at(t@ref, o, b@ref)\n    Console.writeLine(\"\\(r.v)\")\n    b = Box.init(4)\n", "")]
    [InlineData("reference-i", "contract Find<K>\n    associate Item\nstruct Table {origin c}\n    Self is Find<ref{c}/i32>\n    associate Find<ref{c}/i32>.Item is ref{c}/i32\n    public let k: ref{c}/i32\n    public init(k: ref{c}/i32) => self.k = k\nfunc at<T>(t: ref/T, near: ref{origin a}/i32, z: It<T.(Find<ref{a}/i32>).Item>{origin j}.Element) -> It<T.(Find<ref{a}/i32>).Item>{j}.Element\n    T is Find<ref{a}/i32>\n    return z@move\npublic func main()\n    let one: i32 = 1\n    var b = Box.init(3)\n    let o = one@ref\n    let t = Table.init(o)\n    let r = at(t@ref, o, b@ref)\n    b = Box.init(4)\n    Console.writeLine(\"\\(r.v)\")\n", "ComparisonLoanConflict_Kd: b = Box.init(4)")]
    [InlineData("condition", "contract Tag\n    associate K\nstruct Im<T> {origin a}\n    T is Tag\n    T.(Tag).K is ref{a}/i32\n    Self is Holder\n    associate Element is ref{a}/i32\n    public let u: ref{a}/i32\n    public init(u: ref{a}/i32) => self.u = u\nfunc res<F>(f: ref/F, g: It<F.Element>{origin q}.Element) -> Option<It<F.Element>{q}.Element>\n    F is Holder\n    return .Some(g@move)\nfunc see(x: ref/Option<ref/Box>) -> i32\n    match x\n        .Some(let b) => return b.v\n        .None => return 0\nfunc k<X>(c: uniq/Box, z: ref{origin o}/i32) -> i32\n    X is Tag\n    X.(Tag).K is ref{o}/i32\n    let f = Im<X>{o}.init(z)\n    let x = res(f@ref, c@follow@ref)\n    let n = see(x@ref)\n    c@follow = Box.init(9)\n    return n\npublic func main() => ()\n", "")]
    [InlineData("condition-i", "contract Tag\n    associate K\nstruct Im<T> {origin a}\n    T is Tag\n    T.(Tag).K is ref{a}/i32\n    Self is Holder\n    associate Element is ref{a}/i32\n    public let u: ref{a}/i32\n    public init(u: ref{a}/i32) => self.u = u\nfunc res<F>(f: ref/F, g: It<F.Element>{origin q}.Element) -> Option<It<F.Element>{q}.Element>\n    F is Holder\n    return .Some(g@move)\nfunc see(x: ref/Option<ref/Box>) -> i32\n    match x\n        .Some(let b) => return b.v\n        .None => return 0\nfunc k<X>(c: uniq/Box, z: ref{origin o}/i32) -> i32\n    X is Tag\n    X.(Tag).K is ref{o}/i32\n    let f = Im<X>{o}.init(z)\n    let x = res(f@ref, c@follow@ref)\n    c@follow = Box.init(9)\n    return see(x@ref)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd: c@follow = Box.init(9)")]
    [InlineData("slot", "struct S<T> {origin j}\n    T is Holder\n    T.Element is ref{static}/i32\n    public let z: It<T.Element>{j}.Element\n    public init(z: It<T.Element>{j}.Element) => self.z = z@move\nfunc f(s: S<Look{static}>{static}, x: ref{origin w}/i32) -> S<Look{static}>{w} => s@move\npublic func main() => ()\n", "")]
    [InlineData("slot-i", "struct S<T> {origin j}\n    T is Holder\n    T.Element is i32\n    public let z: It<T.Element>{j}.Element\n    public init(z: It<T.Element>{j}.Element) => self.z = z@move\nfunc f(s: S<Num>{static}, x: ref{origin w}/i32) -> S<Num>{w} => s@move\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: func f(s: S<Num>{static}, x: ref{origin w}/i32) -> S<Num>{w} => s@move")]
    [InlineData("self", "struct Up<T> {origin q}\n    Self is Holder\n    associate Element is It<Up<T>{q}.Element>{q}.Element\n    public init(k: ref{q}/i32) => ()\nfunc use2<X>(x: ref/X) -> i32\n    X is Holder\n    let o: Option<X.Element> = .None\n    return 0\npublic func main()\n    let n: i32 = 1\n    let r = use2(Up<i32>.init(n@ref)@ref)\n", "InvalidAssociatedType_Kd: Self is Holder")]
    [InlineData("growing", "struct Up<T> {origin q}\n    Self is Holder\n    associate Element is It<Up<Option<T>>{q}.Element>{q}.Element\n    public init(k: ref{q}/i32) => ()\nfunc use2<X>(x: ref/X) -> i32\n    X is Holder\n    let o: Option<X.Element> = .None\n    return 0\npublic func main()\n    let n: i32 = 1\n    let r = use2(Up<i32>.init(n@ref)@ref)\n", "InvalidAssociatedType_Kd: Self is Holder")]
    [InlineData("growing twice", "struct Up<T> {origin q}\n    Self is Holder\n    associate Element is (It<Up<Option<T>>{q}.Element>{q}.Element, It<Up<(T, T)>{q}.Element>{q}.Element)\n    public init(k: ref{q}/i32) => ()\nfunc use2<X>(x: ref/X) -> i32\n    X is Holder\n    let o: Option<X.Element> = .None\n    return 0\npublic func main()\n    let n: i32 = 1\n    let r = use2(Up<i32>.init(n@ref)@ref)\n", "InvalidAssociatedType_Kd: Self is Holder")]
    public void ALayerIsFormedFromWhatAKnownSubjectStates(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Layered + Associated + Stored + Keep + program, records);

    // SPEC 8.1.2, 15.6 (PLAN G886, G4072): what a declaration stores at the target `W` of a projection stands where the projection does: its Origin argument is an occurrence of the slot, and what it lends is
    // lent by the value. `W` alone is no Type to store (8.1.1), the one record of each; the family's was an internal error, the walk of the storage having no row for a target with Origins.
    [Theory]
    [InlineData("a family's", "associate View{origin o} for ref{o}/Self", "{origin a}", "    public let kind: ref{a}/C\n    public let item: Tv<C.(Work).View{a}>.Element\n", "")]
    [InlineData("written while it is lent", "associate Item", "", "    public let item: Tv<C.Item>.Element\n", "n = 2\n    use(d@move)")]
    [InlineData("written after", "associate Item", "", "    public let item: Tv<C.Item>.Element\n", "use(d@move)\n    n = 2")]
    public void WhatStandsAtATargetStandsAtItsProjection(string form, string item, string slots, string storage, string body)
    {
        var fill = body.Length == 0 ? string.Empty : "struct Fill {origin w}\n    Self is Work\n    associate Work.Item is Option<ref{w}/i32>\nfunc keep(x: ref{origin w}/i32) -> Desk<Fill{w}> => $abort(\"no\")\nfunc use<T>(t: T) => ()\nfunc f()\n    var n = 1\n    let d = keep(n@ref)\n    " + body + "\n";
        var program = $"contract Work\n    {item}\ncontract Has\n    associate Element\nstruct Tv<s/W>\n    Self is Has\n    associate Element is W\nstruct Desk<C> {slots}\n    C is Work\n{storage}{fill}()";
        var records = "UnprovenConstraint_Kd: associate Element is W" + (body.StartsWith("n = 2", StringComparison.Ordinal) ? " | ComparisonLoanConflict_Kd: n = 2" : string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 8.1.2, 15.6 (PLAN G886, G4072): a struct that keeps an element, or another item of the same subject, and beside it a layer over an element. The layer lends at its own Origin where the element is a borrow there,
    // and the kept part at its own; an internal error where the instance's list looked for the element among the struct's arguments.
    [Theory]
    [InlineData("the same element", "T.Element", "Look", "b = Box.init(4)\n    n = 2", "")]
    [InlineData("another item", "T.(Shelf).Item", "Look", "b = Box.init(4)\n    n = 2", "")]
    [InlineData("the layer's Loan", "T.Element", "Look", "b = Box.init(4)\n    see(k@ref)", "ComparisonLoanConflict_Kd: b = Box.init(4)")]
    [InlineData("the item's Loan", "T.(Shelf).Item", "Look", "n = 2\n    see(k@ref)", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("an owned layer", "T.Element", "Num", "b = Box.init(4)\n    n = 2\n    see(k@ref)", "")]
    public void AnElementAndALayerOverItAreKeptTogether(string form, string item, string subject, string body, string records)
    {
        var shelved = (Layered + Associated + Stored).Replace("struct Num\n", "contract Shelf\n    associate Item\nstruct Num\n    Self is Shelf\n    associate Item is i32\n", StringComparison.Ordinal)
            .Replace("struct Look {origin a}\n", "struct Look {origin a}\n    Self is Shelf\n    associate Item is ref{a}/i32\n", StringComparison.Ordinal);
        var both = $"struct Both<T> {{origin j}}\n    T is Holder\n    T is Shelf\n    public let item: {item}\n    public let z: It<T.Element>{{j}}.Element\n    public init(item: {item}, z: It<T.Element>{{j}}.Element)\n        self.item = item@move\n        self.z = z@move\n";
        var made = subject == "Look" ? "Both<Look>.init(n@ref, b@ref)" : "Both<Num>.init(n, Box.init(5))";
        CompilationTestHelper.AssertRecordsAtLines(form, $"{shelved}{both}func see<X>(x: ref/X) => ()\npublic func main()\n    var n = 1\n    var b = Box.init(3)\n    let k = {made}\n    see(k@ref)\n    {body}\n", records);
    }

    // SPEC 8.1.2, 15.3.5 (DECISIONS R7-M826): where the element is a raw pointer, the layer over it is a raw one, and what the target names behind it counts as behind any raw layer of a Field.
    [Theory]
    [InlineData("written while it is lent", "n = 2\n    see(k@ref)", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("written after", "see(k@ref)\n    n = 2", "")]
    public void ARawLayerOverAnElementKeepsWhatItsTargetNames(string form, string body, string records)
    {
        const string Kept = "struct Eye<s/W> {origin q}\n    Self is Holder\n    associate Element is s{q}/Look{q}\nstruct Ptr\n    Self is Holder\n    associate Element is raw/i32\n" +
            "struct Both<T> {origin j}\n    T is Holder\n    public let item: T.Element\n    public let z: Eye<T.Element>{j}.Element\n    public init(item: T.Element, z: Eye<T.Element>{j}.Element, near: ref{j}/i32)\n" +
            "        self.item = item@move\n        self.z = z@move\n";
        var program = $"{Layered}{Associated}{Kept}func see<X>(x: ref/X) => ()\npublic func main()\n    var n = 1\n    let v = Look.init(n@ref)\n    let k = Both<Ptr>.init(null, v@raw, n@ref)\n    see(k@ref)\n    {body}\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // A message names the layer by the Type that its caller wrote, without the Origins that no use of it can write.
    [Theory]
    [InlineData("func f<T>(k: ref{origin a}/T, c: ref/i32) -> i32\n    T is Lender\n    let e = Entry.init(k.lend(), c)", "T.Lent/Box")]
    [InlineData("func f<T>(k: ref{origin a}/(T.Element), c: ref/i32) -> i32\n    T is Holder\n    T.Element is Lender\n    let e = Entry.init(k.lend(), c)", "T.Element.Lent/Box")]
    [InlineData("func f<t/U>(m: Option<t/U>, x: U, c: ref/i32) -> i32\n    t is owner or ref\n    let e = Entry.init(x@move, c)", "U/Box")]
    [InlineData("func f<X>(x: X, c: ref/i32) -> i32\n    let e = Entry.init(x@move, c)", "X/Box")]
    public void AMessageNamesTheLayerByItsAbstractType(string program, string layer)
    {
        var error = Assert.Single(CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(Layered + Associated + program + "\n    let b: Option<bool> = e.home@move\n    return 0\n()")));
        Assert.Equal((nameof(Kimi.DiagnosticCode.TypeMismatch_Kd), $"expected Option<bool>, found Option<{layer}>"), (error.Code, error.Label));
    }

    // Each instance forms its layer from what the abstract Type is there: Box at i32, `ref/Box` at `ref/i32`; the writes after the last use are valid.
    [Fact]
    public void ALayerOverAnAbstractTypeExecutes()
    {
        const string Program = Layered + Associated + Turn +
            "func label<t/U>(like: t/U, x: U) -> i32\n    t is owner or ref\n    var c = 2\n    let e = Entry.init(x@move, c@ref)\n    let r = use(e@move)\n    c = 3\n    return r + c\n" +
            "func item<T>(k: ref/T, x: T.Element, c: ref/i32) -> T.Element\n    T is Holder\n    return Entry.init(x@move, c).item@move\n" +
            "public func main()\n    let i = 5\n    var b = Box.init(8)\n    let p: Option<i32> = .None\n    let q: Option<ref/(ref/i32)> = .None\n    let num = Num.init()\n    let look = Look.init(i@ref)\n    let seen = Seen.init(3)\n" +
            "    let d = turnU(p@move, Cell.init(6, Box.init(7)))\n    let e = turnU(q@move, Cell.init(i@ref, b@ref))\n    let f = turnE(num@ref, Cell.init(6, Box.init(10)))\n    let g = turnE(look@ref, Cell.init(i@ref, b@ref))\n    let h = turnL(seen@ref, Cell.init(seen@ref.lend(), b@ref))\n" +
            "    Console.writeLine(\"\\(d.cell.box.v) \\(d.cell.item) \\(e.cell.box.v) \\(e.cell.item@follow) \\(f.cell.box.v) \\(g.cell.box.v) \\(h.cell.box.v) \\(h.cell.item@follow)\")\n" +
            "    b = Box.init(9)\n    Console.writeLine(\"\\(b.v) \\(label(5, 6)) \\(label(i@ref, 6)) \\(item(num@ref, 11, i@ref)) \\(item(look@ref, i@ref, i@ref)@follow)\")\n";
        ScalarEmissionTest.EmitFixture("AbstractLayer", Program, "7 6 8 5 10 8 8 3\n9 4 4 11 5\n");
    }

    // SPEC 10.5, 16.2: the calls that an unformed layer once refused: a Function Item's and a function's with a Closure at `(s/Box) -> i32`, and
    // two layers of one inferred Type. An owned Box has its one drop where the instance is i32, the caller's own at `ref/i32`.
    [Fact]
    public void ACallAtALayerOverAnAbstractTypeExecutes()
    {
        var program = (Layered + Associated + Calls).Replace("=> self.v = v\n", "=> self.v = v\n    drop => Console.writeLine(\"drop \\(self.v)\")\n", StringComparison.Ordinal);
        ScalarEmissionTest.EmitFixture("AbstractLayerCalls", program, "drop 7\n3\n3\ndrop 1\ndrop 2\n5\n5\ndrop 4\ndrop 3\n2\nend\ndrop 8\n");
    }

    // SPEC 16.2, 22.4: the same where it runs: a Field, a payload and a result that hold an owned Box drop it once, a borrow drops nothing, and
    // the Box of a static, 6, is not destroyed (SPEC 22.4.3).
    [Fact]
    public void ALayerOverAKnownSubjectExecutes()
    {
        var program = (Layered + Associated + Stored + Keep).Replace("=> self.v = v\n", "=> self.v = v\n    drop => Console.writeLine(\"drop \\(self.v)\")\n", StringComparison.Ordinal) +
            "enum Maybe<T> {origin j}\n    T is Holder\n    Full(It<T.Element>{j}.Element)\n    Empty\nstruct Turn<T>\n    T is IntoIterable\n    public let z: It<T.(IntoIterable).IteratorType>{static}.Element\n    public init(z: It<T.(IntoIterable).IteratorType>{static}.Element) => self.z = z@move\ncontract Feed<F>\n" +
            "    associate Item\n    func first(self: ref/Self, by: F) -> Option<Self.Item>\nstruct Log\n    Self is Feed<(ref/i32) -> bool>\n    associate Feed<(ref/i32) -> bool>.Item is i64\n    public init() => ()\n    public func first(self: ref/Self, by: (ref/i32) -> bool) -> Option<i64>\n        let k: i32 = 5\n        return if by(k@ref) => .Some(70) else => .None\n" +
            "contract Sel<T>\n    associate Item\nstruct Seer\n    Self is Sel<(ref/i32) -> i32>\n    associate Sel<(ref/i32) -> i32>.Item is ref{static}/i32\n    public init() => ()\nfunc none<E>(e: ref/Option<E>) -> i32\n    match e\n        .Some(let x) => return 1\n" +
            "        .None => return 0\nfunc ask<T, F>(t: ref/T, by: F) -> i32\n    T is Feed<F>\n    let n = 1\n    match t.first(by@move)\n        .None => return 9\n        .Some(let i)\n            let e = Entry.init(i@move, n@ref)\n            return none(e.home@ref)\n" +
            "func pass<T, F>(t: ref/T, by: F, b: It<T.(Feed<F>).Item>{origin j}.Element) -> It<T.(Feed<F>).Item>{j}.Element\n    T is Feed<F>\n    return b@move\nfunc show<T>(t: ref/T, b: It<T.(Sel<(ref/i32) -> i32>).Item>{origin j}.Element) -> It<T.(Sel<(ref/i32) -> i32>).Item>{j}.Element\n    T is Sel<(ref/i32) -> i32>\n    return b@move\ngroup Fixed\n    public let b: Box = Box.init(6)\npublic func main()\n" +
            "    var b = Box.init(1)\n    let k = Keep<Num>{static}.init(Box.init(2))\n    let l = Keep<Look{static}>{static}.init(Fixed.b@ref)\n    let c = func [k@move, l@move] () -> i32 => k.z.v * 10 + l.z.v\n    Console.writeLine(\"\\(run(c@move))\")\n    let m: Maybe<Num>{static} = .Full(Box.init(3))\n    match m@ref\n        .Full(let z) => Console.writeLine(\"\\(z.v)\")\n        .Empty => ()\n" +
            "    let t = Turn<[3 of i32]>.init(Box.init(4))\n    let log = Log.init()\n    let by: (ref/i32) -> bool = func (x) => x@follow == 5\n    let by2: (ref/i32) -> bool = func (x) => x@follow == 5\n    let r = pass(log@ref, by@move, Box.init(5))\n    let seer = Seer.init()\n    let s = show(seer@ref, b@ref)\n    Console.writeLine(\"\\(t.z.v) \\(r.v) \\(s.v) \\(ask(log@ref, by2@move))\")\n    b = Box.init(7)\n" +
            "    Console.writeLine(\"end\")\n";
        ScalarEmissionTest.EmitFixture("AbstractLayerKnownSubjects", program, "drop 2\n26\n3\n4 5 1 0\ndrop 1\nend\ndrop 5\ndrop 4\ndrop 3\ndrop 7\n");
    }
}
