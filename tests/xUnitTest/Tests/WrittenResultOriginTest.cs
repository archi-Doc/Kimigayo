// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.4.3 rule 2, 15.2.2 (DECISIONS Q136, O-1409): a signature that names its inputs writes the Origin of its result where its borrowed inputs lend several. Where they lend
// one, and where a signature names no lender, the omission stands. Each row ends with its name: -v is VALID, -i INVALID.
public class WrittenResultOriginTest
{
    private const string Join = "struct Join {origin left, origin right}\n    public let l: ref{left}/i32\n    public let r: ref{right}/i32\n    public init(l: ref{left}/i32, r: ref{right}/i32)\n        self.l = l\n        self.r = r\n";

    private const string ReduceAtOne = "func reduce<F>(rows: ref/Array<Array<i32>>, choose: ref/F) -> ref{rows}/Array<i32>\n    F is Callable<(ref{rows}/Array<i32>, ref{rows}/Array<i32>) -> ref{rows}/Array<i32>>\n    var best = rows[0]@ref\n    for row in rows@follow => best = choose(best, row)\n    return best\n";

    private const string ReduceAtEach = "func reduce<F>(rows: ref/Array<Array<i32>>, choose: ref/F) -> ref{rows}/Array<i32>\n    F is Callable<(ref/Array<i32>, ref/Array<i32>) -> ref/Array<i32>>\n    var best = rows[0]@ref\n    for row in rows@follow => best = choose(best, row)\n    return best\n";

    private const string ReduceValues = "func reduce<T, F>(items: Array<T>, start: T, choose: ref/F) -> T\n    F is Callable<(T, T) -> T>\n    var best = start@move\n    for item in items@move => best = choose(best@move, item@move)\n    return best@move\n";

    private const string Chooser = "contract Chooser\n    func choose(x: ref/i32, y: ref/i32) -> ref{x and y}/i32\n";

    private const string Missing = nameof(DiagnosticCode.MissingOriginBinding_Kd);

    // One Origin by its name, or by what the premises prove equal: the declaration's clauses, those around it, the well-formedness of its inputs.
    [Theory]
    [InlineData("func first(x: ref{origin a}/i32, y: ref{a}/i32) -> ref/i32 => x")] // eq-name-v
    [InlineData("struct Page {origin s}\n    let row: ref{s}/Array<i32>\n    public init(row: ref{s}/Array<i32>) => self.row = row\n    public func choose(a: ref{s}/Array<i32>, b: ref{s}/Array<i32>) -> ref/Array<i32> => if a.length > b.length => a else => b")] // eq-slot-v
    [InlineData("func outer(p: ref/i32) -> ref/i32\n    func pick(a: ref{p}/i32, b: ref{p}/i32) -> ref/i32 => a\n    return pick(p, p)")] // eq-outer-v
    [InlineData("alias Note = ref{static}/string\nfunc first(a: Note, b: Note) -> ref/string => a")] // alias-v
    [InlineData("func first(x: ref{static}/i32, y: ref{static}/i32) -> ref/i32 => y")] // eq-statics-v
    [InlineData("func first(p: Option<ref{origin a}/i32>, q: Option<ref{origin b}/i32>, x: ref{a and b}/i32, y: ref{b and a}/i32) -> ref/i32 => y")] // eq-meet-v
    [InlineData("func first(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref/i32\n    a outlives b\n    b outlives a\n    return x")] // eq-clause-v
    [InlineData("func first(x: ref/i32, y: ref/i32) -> ref/i32\n    x outlives y\n    y outlives x\n    return y")] // eq-input-v
    [InlineData("func first(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> ref/i32\n    a outlives b\n    b outlives c\n    c outlives a\n    return z")] // eq-ring-v
    [InlineData("func first(x: ref{static}/i32, y: ref{origin b}/i32) -> ref/i32\n    b outlives static\n    return y")] // eq-static-v
    [InlineData("func first(p: Option<ref{origin a}/i32>, x: ref{a and b}/i32, y: ref{origin b}/i32) -> ref/i32\n    a outlives b\n    return y")] // eq-absorb-v
    [InlineData("func outer(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    p outlives q\n    q outlives p\n    func pick(a: ref{p}/i32, b: ref{q}/i32) -> ref/i32 => a\n    return pick(p, q)")] // eq-outer-clause-v
    [InlineData("func outer(p: ref{origin a}/i32, q: ref{origin b}/i32) -> i32\n    a outlives b\n    b outlives a\n    func pick(x: ref{a}/i32, y: ref{b}/i32) -> ref/i32 => y\n    return pick(p, q)@follow")] // eq-outer-inner-v
    [InlineData("struct Pair {origin s, origin t}\n    s outlives t\n    t outlives s\n    let left: ref{s}/i32\n    let right: ref{t}/i32\n    public init(left: ref{s}/i32, right: ref{t}/i32)\n        self.left = left\n        self.right = right\n    public func choose(a: ref{s}/i32, b: ref{t}/i32) -> ref/i32 => b")] // member-clause-v
    [InlineData("func first(x: ref{origin a}/ref{origin b}/i32, y: ref{b}/ref{a}/i32) -> ref/i32 => x@follow")] // eq-layers-v
    [InlineData("func longest(rows: ref/Array<Array<i32>>, best: ref{rows}/Array<i32>, at: isize) -> ref/Array<i32>\n    if at == rows.length => return best\n    return longest(rows, if rows[at].length > best.length => rows[at]@ref else => best, at + 1)")] // twin-self-v
    [InlineData("func zip<T, U>(a: T, b: U, f: (T, U) -> T) -> T => f(a@move, b@move)\nfunc use(p: ref/i32) -> ref{p}/i32\n    let best = p\n    return zip(best, p, func [] (x: ref/i32, y: ref/i32) -> ref/i32 => x)")] // zip-let-v
    [InlineData("func fold<T>(items: Array<T>, start: T, f: (T, T) -> T) -> T\n    var best = start@move\n    for item in items@move => best = f(best@move, item@move)\n    return best@move\npublic func main()\n    let a = \"ab\"\n    let b = \"abc\"\n    var best = a@ref\n    best = fold([b@ref, a@ref], best, func [] (x: ref/string, y: ref/string) -> ref/string => if x@follow < y@follow => x else => y)\n    Console.writeLine(best@follow)")] // fold-var-v
    public void AnOmissionOverOneOriginStands(string program) => AssertRecords(program, string.Empty);

    // SPEC 7.7.1, 10.5.1: the inputs of an anonymous function have the Origins of the signature that stands there, which the probes of its header do not know. A
    // query among them files nothing (k-query-v: Debug asserts it).
    [Theory]
    [InlineData(ReduceAtOne + "func longest(rows: ref/Array<Array<i32>>) -> ref/Array<i32>\n    return reduce(rows, func [] (a: ref/Array<i32>, b: ref/Array<i32>) -> ref/Array<i32> => if a.length > b.length => a else => b)")] // clo-ctx-v
    [InlineData(ReduceValues + "func longest(a: ref/Array<i32>, b: ref{a}/Array<i32>, c: ref{a}/Array<i32>) -> ref/Array<i32>\n    return reduce([b, c], a, func [] (x: ref/Array<i32>, y: ref/Array<i32>) -> ref/Array<i32> => if x.length > y.length => x else => y)")] // clo-ctx-t-v
    [InlineData(ReduceValues + "func show(a: ref/Array<i32>) -> i32 => 1\nfunc show(a: string) -> i32 => 2\nfunc use(a: ref/Array<i32>, b: ref{a}/Array<i32>, c: ref{a}/Array<i32>) -> i32\n    return show(reduce([b, c], a, func [] (x: ref/Array<i32>, y: ref/Array<i32>) -> ref/Array<i32> => if x.length > y.length => x else => y))")] // k-query-v
    [InlineData("func use(p: ref/i32) -> i32\n    let g: (ref{p}/i32, ref{p}/i32) -> ref{p}/i32 = func [] (x: ref/i32, y: ref/i32) -> ref/i32 => y\n    return g(p, p)@follow")] // clo-ctx-fix-v
    [InlineData("func use(p: ref/i32) -> i32\n    let g: (ref{p}/i32, ref{p}/i32) -> ref{p}/i32 = func [] (x: ref/i32, y: ref/i32) -> ref/i32\n        let z: ref{y}/i32 = x\n        return z\n    return g(p, p)@follow")] // clo-ctx-body-v
    [InlineData(ReduceAtOne + "func longest(rows: ref/Array<Array<i32>>) -> ref/Array<i32>\n    return reduce(rows, func [] (a: ref/Array<i32>, b: ref/Array<i32>) -> ref/Array<i32>\n        let other: ref{b}/Array<i32> = a\n        return if other.length > b.length => other else => b\n    )")] // clo-ctx-reduce-body-v
    [InlineData("func run(n: bool, choose: (ref/i32, ref/i32) -> ref/i32) -> i32 => 1\nfunc run(n: ref/i32, choose: (ref{n}/i32, ref{n}/i32) -> ref{n}/i32) -> i32 => choose(n, n)@follow\nfunc use(p: ref/i32) -> i32 => run(p, func [] (x: ref/i32, y: ref/i32) -> ref/i32 => y)")] // clo-over-v
    [InlineData("func use(p: ref/i32) -> i32\n    let g = func [] (x: ref{p}/i32, y: ref{p}/i32) -> ref/i32 => y\n    return g(p, p)@follow")] // clo-outer-v
    [InlineData("func use(p: ref{origin a}/i32, q: ref{origin b}/i32) -> i32\n    a outlives b\n    b outlives a\n    let g = func [] (x: ref{a}/i32, y: ref{b}/i32) -> ref/i32 => y\n    return g(p, q)@follow")] // clo-outer-clause-v
    [InlineData("func use(p: ref/i32) -> i32\n    let k: ref{origin o}/i32 = p\n    let g = func [] (x: ref{o}/i32, y: ref{p}/i32) -> ref/i32 => y\n    return g(k, p)@follow")] // clo-local-v
    public void AnAnonymousFunctionOmitsOverTheOneOriginOfItsContext(string program) => AssertRecords(program, string.Empty);

    // One input lends, a borrowed receiver lends alone (rule 1), the signature cannot name its inputs (a Function Type, Callable), or it states the original's
    // contract (a specialization, an override).
    [Theory]
    [InlineData("func pick(x: ref/i32, y: Option<ref/i32>) -> ref/i32 => x")] // nested-input-v
    [InlineData("struct Shelf\n    let books: Array<string>\n    public init(books: Array<string>) => self.books = books@move\n    public func find(self, title: ref/string) -> ref/string => self.books[0]@ref")] // self-v
    [InlineData("struct Shelf\n    let books: Array<string>\n    public init(books: Array<string>) => self.books = books@move\n    public func index(self: ref/Self, at: ref/i32) -> ref/string => self.books[0]@ref")] // index-v
    [InlineData("contract Source\n    associate Item\nfunc pick<T>(x: T.(Source).Item, y: ref/i32) -> ref/i32\n    T is Source\n    return y")] // proj-open-v
    [InlineData("func first<s/T>(a: s/T, b: ref/i32) -> s/T => a@move")] // pair-same-v
    [InlineData("public func main()\n    let g = func [] (x: ref/i32, y: ref/i32) => x\n    let a = 1\n    var b = 2\n    let r = g(a@ref, b@ref)\n    b = 3\n    Console.writeLine(\"\\(r@follow)\")")] // clo-none-v
    [InlineData("func use()\n    let g: (ref/i32, ref/i32) -> ref/i32 = func [] (x, y) => x\n    let h: (ref/i32, ref/i32) -> ref/i32 = func [] (x: ref/i32, y: ref/i32) => y")] // clo-ft-v
    [InlineData(ReduceAtEach + "func longest(rows: ref/Array<Array<i32>>) -> ref/Array<i32>\n    return reduce(rows, func [] (a: ref/Array<i32>, b: ref/Array<i32>) => if a.length > b.length => a else => b)")] // clo-ctx-call-v
    [InlineData("func longer(x: ref/Array<i32>, y: ref/Array<i32>) -> ref{x and y}/Array<i32> => if x.length > y.length => x else => y\nstruct Chooser\n    public let by: (ref/Array<i32>, ref/Array<i32>) -> ref/Array<i32>\n    public init(by: (ref/Array<i32>, ref/Array<i32>) -> ref/Array<i32>) => self.by = by@move\nfunc make() -> (ref/Array<i32>, ref/Array<i32>) -> ref/Array<i32> => longer\npublic func main()\n    let c = Chooser.init(make())\n    let a: Array<i32> = [1, 2]\n    let b: Array<i32> = [1, 2, 3]\n    let by = make()\n    Console.writeLine(\"\\(by(a, b).length)\")")] // ft-v
    [InlineData("func use(p: ref/i32, q: ref/i32, g: (ref{p}/i32, ref{q}/i32) -> ref/i32) -> ref{p and q}/i32 => g(p, q)")] // ft-fixed-v
    [InlineData("func pick(x: ref/i32, y: ref/i32) -> (ref{x}/i32, (ref/i32, ref/i32) -> ref/i32) => (x, func [] (a, b) => a)")] // mixed-ft-v
    [InlineData("func best<F>(a: ref/i32, b: ref/i32, pick: ref/F) -> ref{a and b}/i32\n    F is Callable<(ref/i32, ref/i32) -> ref/i32>\n    return pick(a, b)")] // callable-v
    [InlineData("func pick<T>(x: ref/T, y: ref/T) -> ref{x}/T => x\nspecialize func pick<i32>(x: ref/i32, y: ref/i32) -> ref/i32 => x")] // spec-v
    [InlineData("func pick<T>(x: T, y: T) -> T => x@move\nspecialize func pick<ref/i32>(x: ref/i32, y: ref/i32) -> ref/i32 => y")] // spec-t-v
    [InlineData("open struct Shape\n    public init() => ()\n    public virtual func label(self: objref/Self, short: ref/string, long: ref/string) -> ref{short}/string => short\nstruct Circle : Shape\n    override func label(self: objref/Self, short: ref/string, long: ref/string) -> ref/string => short")] // over-v
    public void AnOmissionThatChoosesNothingStands(string program) => AssertRecords(program, string.Empty);

    [Theory]
    [InlineData("func first(x: ref/i32, y: ref/i32) -> ref{x}/i32 => x\npublic func main()\n    let a = 4\n    var b = 2\n    let r = first(a, b)\n    b = 3\n    Console.writeLine(\"\\(r@follow) \\(b)\")")] // fn-one-v
    [InlineData("func smaller(x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => if x@follow < y@follow => x else => y\npublic func main()\n    let a = 4\n    let b = 2\n    Console.writeLine(\"\\(smaller(a, b)@follow)\")")] // fn-both-v
    [InlineData("func counter(counts: uniq/Array<i32>, names: ref/Array<string>) -> uniq{counts}/i32 => counts[0]@uniq")] // ex-key-v
    [InlineData("func row(cells: ref/Array<i32>, note: ref/string) -> Slice<i32>{cells} => cells[..]")] // slot-v
    [InlineData("func find(items: ref/Array<i32>, key: ref/i32) -> Option<ref{items}/i32>\n    for item in items@follow\n        if item == key@follow => return .Some(item)\n    return .None\npublic func main()\n    let items: Array<i32> = [1, 2, 3]\n    var key: i32 = 2\n    let found = find(items, key)\n    key = 3\n    match found\n        .Some(let n) => Console.writeLine(\"\\(n@follow)\")\n        .None => Console.writeLine(\"none\")")] // opt-caller-v
    [InlineData(Join + "func join(x: ref/i32, y: ref/i32) -> Join{left: x, right: y} => Join.init(x, y)")] // join-v
    [InlineData("func pair(x: ref/i32, y: ref/i32) -> (ref{x}/i32, ref{y}/i32) => (x, y)")] // two-places-v
    [InlineData("public func main()\n    let g = func [] (x: ref/i32, y: ref/i32) -> ref{x}/i32 => x\n    let a = 1\n    var b = 2\n    let r = g(a@ref, b@ref)\n    b = 3\n    Console.writeLine(\"\\(r@follow)\")")] // clo-one-v
    [InlineData("public func main()\n    let longer = func [] (a: ref/Array<i32>, b: ref/Array<i32>) -> ref{a and b}/Array<i32> => if a.length > b.length => a else => b\n    let x: Array<i32> = [1, 2]\n    let y: Array<i32> = [1, 2, 3]\n    Console.writeLine(\"\\(longer(x, y).length)\")")] // clo-named-v
    [InlineData(Chooser + "struct First\n    Self is Chooser\n    public init() => ()\n    public func choose(x: ref/i32, y: ref/i32) -> ref{x}/i32 => x")] // req-narrow-v
    [InlineData(Chooser + "open struct Base\n    public init() => ()\n    public func choose(x: ref/i32, y: ref/i32) -> ref{y}/i32 => y\nstruct Heir : Base\n    Self is Chooser\n    public init() : base() => ()")] // inherit-v
    [InlineData("contract Chooser\n    func choose(x: ref/i32, y: ref/i32) -> ref{x}/i32\nfunc use<T>(a: ref/i32) -> i32\n    T is Chooser\n    var b = 2\n    let r = T.choose(a, b)\n    b = 3\n    return r@follow")] // req-call-v
    [InlineData("func near<s/U>(a: s{origin q}/U, b: ref/i32) -> ref{q and b}/i32\n    s is owner or ref\n    return b")] // pair-named-v
    [InlineData("func near<s/U>(a: s/U, b: ref/i32) -> ref{b}/i32\n    s is owner or ref\n    return b")] // pair-one-v
    [InlineData("func second<s/T, U>(a: s/T, b: s{origin o}/U) -> s{o}/U\n    s is ref or uniq\n    return b@move")] // pair-rebuilt-v
    [InlineData("func pq<s2/U>(a: s2{origin q}/U, b: ref/i32) -> ref{q and b}/i32\n    s2 is owner or ref\n    return b\nfunc alone<s2/U>(a: s2{origin q}/U) -> ref/i32\n    s2 is owner or ref\n    return $abort(\"no value\")")] // spec-pq-v
    [InlineData("contract Picker\n    func pick<s/T>(value: s{origin q}/i32, other: ref/i32, note: Option<s/T>) -> ref{q and other}/i32\n        s is owner or ref\nstruct First\n    Self is Picker\n    public init() => ()\n    public func pick<s/T>(value: s{origin q}/i32, other: ref/i32, note: Option<s/T>) -> ref{q and other}/i32\n        s is owner or ref\n        return other")] // spec-picker-v
    [InlineData("func titleOr(title: ref/string, fallback: ref{static}/string, named: bool) -> ref{title}/string => if named => title else => fallback")] // static-text-v
    [InlineData("func pick<K, V>(key: ref/K, value: ref/V) -> ref{value}/V => value\nfunc twice<K>(a: ref/K, b: ref/K) -> ref{b}/K => pick<K, K>(a, b)\npublic func main()\n    var a = 1\n    let b = 2\n    let r = twice(a, b)\n    a = 5\n    Console.writeLine(\"\\(r@follow) \\(a)\")")] // twin-same-v
    [InlineData("func longest(rows: ref/Array<Array<i32>>, best: ref/Array<i32>, at: isize) -> ref{rows and best}/Array<i32>\n    if at == rows.length => return best\n    return longest(rows, if rows[at].length > best.length => rows[at]@ref else => best, at + 1)")] // twin-self-both-v
    public void AWrittenResultIsAccepted(string program) => AssertRecords(program, string.Empty);

    // The record stands at each omitted layer or Type name, and every caller rests on it. Each repair writes one Origin there: that record goes, and what is left
    // are the others and what the body or a caller does with the choice.
    [Theory]
    [InlineData("func first(x: ref/i32, y: ref/i32) -> ref/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // fn-omit-i
    [InlineData("func first(x: ref/i32, y: ref/i32) -> ref/i32 => x\npublic func main()\n    let a = 4\n    var b = 2\n    let r = first(a, b)\n    b = 3\n    Console.writeLine(\"\\(r@follow)\")", "MissingOriginBinding_Kd@ref/i32")] // fn-caller-i
    [InlineData("public func main()\n    func first(x: ref/i32, y: ref/i32) -> ref/i32 => x\n    let a = 4\n    var b = 2\n    let r = first(a, b)\n    b = 3\n    Console.writeLine(\"\\(r@follow)\")", "MissingOriginBinding_Kd@ref/i32")] // fn-local-i
    [InlineData("func middle(a: ref/i32, b: ref/i32, c: ref/i32) -> ref/i32 => b", "MissingOriginBinding_Kd@ref/i32")] // three-i
    [InlineData("func first(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // shadow-i
    [InlineData("group Texts\n    public func longer(a: ref/string, b: ref/string) -> ref/string => a", "MissingOriginBinding_Kd@ref/string")] // group-i
    [InlineData("func first(x: ref{origin a}/i32, y: ref{origin b}/i32, z: ref{origin c}/i32) -> ref/i32\n    a outlives b\n    b outlives a\n    return z", "MissingOriginBinding_Kd@ref/i32")] // eq-ring-i
    [InlineData("func first(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref/i32\n    a outlives b\n    return y", "MissingOriginBinding_Kd@ref/i32")] // eq-order-i
    [InlineData("func first(x: ref{static}/i32, y: ref/i32) -> ref/i32 => y", "MissingOriginBinding_Kd@ref/i32")] // eq-static-i
    [InlineData("func first(p: Option<ref{origin a}/i32>, x: ref{a and b}/i32, y: ref{origin b}/i32) -> ref/i32 => y", "MissingOriginBinding_Kd@ref/i32")] // eq-absorb-i
    [InlineData("func first(p: Option<ref{origin a}/i32>, y: ref{origin b}/i32, x: ref{a and b}/i32) -> ref/i32 => y", "MissingOriginBinding_Kd@ref/i32")] // absorb-rev-i
    [InlineData("func outer(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    func pick(a: ref{p}/i32, b: ref{q}/i32) -> ref/i32 => a\n    return pick(p, q)", "MissingOriginBinding_Kd@ref/i32")] // eq-outer-i
    [InlineData("struct Pair {origin s, origin t}\n    let left: ref{s}/string\n    let right: ref{t}/string\n    public init(left: ref{s}/string, right: ref{t}/string)\n        self.left = left\n        self.right = right\n    public func choose(a: ref{s}/string, b: ref{t}/string) -> ref/string => a", "MissingOriginBinding_Kd@ref/string")] // eq-slot-i
    [InlineData("func titleOr(title: ref/string, fallback: ref{static}/string, named: bool) -> ref/string => if named => title else => fallback", "MissingOriginBinding_Kd@ref/string")] // static-text-i
    [InlineData("func pick(x: uniq/i32, y: uniq/i32) -> uniq/i32 => x", "MissingOriginBinding_Kd@uniq/i32")] // ex-two-i
    [InlineData("func counter(counts: uniq/Array<i32>, names: ref/Array<string>) -> uniq/i32 => counts[0]@uniq", "MissingOriginBinding_Kd@uniq/i32")] // ex-key-i
    [InlineData("func row(cells: ref/Array<i32>, note: ref/string) -> Slice<i32> => cells[..]", "MissingOriginBinding_Kd@Slice<i32>")] // slot-i
    [InlineData("func find(items: ref/Array<i32>, key: ref/i32) -> Option<ref/i32>\n    for item in items@follow\n        if item == key@follow => return .Some(item)\n    return .None\npublic func main()\n    let items: Array<i32> = [1, 2, 3]\n    var key: i32 = 2\n    let found = find(items, key)\n    key = 3\n    match found\n        .Some(let n) => Console.writeLine(\"\\(n@follow)\")\n        .None => Console.writeLine(\"none\")", "MissingOriginBinding_Kd@ref/i32")] // opt-caller-i
    [InlineData("func pair(x: ref/i32, y: ref/i32) -> (ref/i32, ref/i32) => (x, y)", "MissingOriginBinding_Kd@ref/i32|MissingOriginBinding_Kd@ref/i32")] // two-places-i
    [InlineData("func pair(x: ref/i32, y: ref/i32) -> (ref{x}/i32, ref/i32) => (x, y)", "MissingOriginBinding_Kd@ref/i32")] // two-places-one-i
    [InlineData("func rows(cells: ref/Array<ref{static}/i32>, note: ref/string) -> Slice<ref/i32> => cells[..]", "MissingOriginBinding_Kd@Slice<ref/i32>|MissingOriginBinding_Kd@ref/i32")] // slice-of-ref-i
    [InlineData(Join + "func join(x: ref/i32, y: ref/i32) -> Join => Join.init(x, y)", "MissingOriginBinding_Kd@Join")] // join-none-i
    [InlineData(Join + "func join(x: ref/i32, y: ref/i32) -> Join{left: x} => Join.init(x, y)", "MissingOriginBinding_Kd@Join{left: x}")] // join-one-i
    [InlineData(Join + "func join(x: ref/i32, y: ref/i32) -> ref{x}/Join{left: x} => $abort(\"none\")", "MissingOriginBinding_Kd@Join{left: x}")] // slots-one-given-i
    [InlineData("struct Tag\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public func pick(self: Self, x: ref/i32, y: ref/i32) -> ref/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // self-owner-i
    [InlineData("func best<F>(a: ref/i32, b: ref/i32, pick: ref/F) -> ref/i32\n    F is Callable<(ref/i32, ref/i32) -> ref/i32>\n    return pick(a, b)", "MissingOriginBinding_Kd@ref/i32")] // callable-i
    [InlineData("contract Source\n    associate Item\nstruct Page {origin s}\n    Self is Source\n    associate Source.Item is ref{s}/i32\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc pick(x: Page{origin k}.(Source).Item, y: ref/i32) -> ref/i32 => y", "MissingOriginBinding_Kd@ref/i32")] // proj-i
    [InlineData("func pick<K, V>(key: ref/K, value: ref/V) -> ref/V => value\nfunc twice<K>(a: ref/K, b: ref/K) -> ref{b}/K => pick<K, K>(a, b)", "MissingOriginBinding_Kd@ref/V")] // twin-same-i
    [InlineData("func longest(rows: ref/Array<Array<i32>>, best: ref/Array<i32>, at: isize) -> ref/Array<i32>\n    if at == rows.length => return best\n    return longest(rows, if rows[at].length > best.length => rows[at]@ref else => best, at + 1)", "MissingOriginBinding_Kd@ref/Array<i32>")] // twin-self-i
    [InlineData("func near<s/U>(a: s/U, b: ref/i32) -> ref/i32\n    s is owner or ref\n    return b", "MissingOriginBinding_Kd@ref/i32")] // pair-i
    [InlineData("func pq<s2/U>(a: s2{origin q}/U, b: ref/i32) -> ref/i32\n    s2 is owner or ref\n    return b", "MissingOriginBinding_Kd@ref/i32")] // spec-pq-i
    [InlineData("func second<s/T, U>(a: s/T, b: s/U) -> s/U\n    s is ref or uniq\n    return b@move", "MissingOriginBinding_Kd@s/U")] // pair-rebuilt-i
    [InlineData("public func main()\n    let g = func [] (x: ref/i32, y: ref/i32) -> ref/i32 => x\n    let a = 1\n    let b = 2\n    Console.writeLine(\"\\(g(a, b)@follow)\")", "MissingOriginBinding_Kd@ref/i32")] // clo-i
    [InlineData("func use()\n    let g: (ref/i32, ref/i32) -> ref/i32 = func [] (x: ref/i32, y: ref/i32) -> ref/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // clo-ft-i
    [InlineData("func use()\n    let g: (ref/i32, ref/i32) -> ref/i32 = func [] (x, y) -> ref/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // clo-ft-open-i
    [InlineData("func use(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref{p}/i32, ref{q}/i32) -> ref{p and q}/i32 = func [] (x: ref/i32, y: ref/i32) -> ref/i32 => y\n    return g(p, q)@follow", "MissingOriginBinding_Kd@ref/i32")] // clo-ctx-two-i
    [InlineData(ReduceAtEach + "func longest(rows: ref/Array<Array<i32>>) -> ref/Array<i32>\n    return reduce(rows, func [] (a: ref/Array<i32>, b: ref/Array<i32>) -> ref/Array<i32> => if a.length > b.length => a else => b)", "MissingOriginBinding_Kd@ref/Array<i32>")] // clo-ctx-call-i
    [InlineData("public func main()\n    let run = func [] () -> i32\n        func first(x: ref/i32, y: ref/i32) -> ref/i32 => x\n        let a = 4\n        return first(a, a)@follow\n    Console.writeLine(\"\\(run())\")", "MissingOriginBinding_Kd@ref/i32")] // local-in-closure-i
    [InlineData("contract Chooser\n    func choose(x: ref/i32, y: ref/i32) -> ref/i32", "MissingOriginBinding_Kd@ref/i32")] // req-i
    [InlineData("contract Picker\n    func pick<s/T>(value: s{origin q}/i32, other: ref/i32, note: Option<s/T>) -> ref/i32\n        s is owner or ref", "MissingOriginBinding_Kd@ref/i32")] // spec-picker-i
    [InlineData(Chooser + "struct First\n    Self is Chooser\n    public init() => ()\n    public func choose(x: ref/i32, y: ref/i32) -> ref/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // impl-i
    [InlineData(Chooser + "open struct Base\n    public init() => ()\n    public func choose(x: ref/i32, y: ref/i32) -> ref/i32 => x\nstruct Heir : Base\n    Self is Chooser\n    public init() : base() => ()", "MissingOriginBinding_Kd@ref/i32")] // inherit-i
    [InlineData("contract Chooser\n    func choose(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref/i32\n        a outlives b\n        b outlives a\nstruct First\n    Self is Chooser\n    public init() => ()\n    public func choose(x: ref/i32, y: ref/i32) -> ref/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // requirement-clause-i
    [InlineData("contract Chooser<A, B>\n    associate Item\n    func choose(x: A, y: B) -> Self.Item\nstruct Pair {origin s, origin t}\n    Self is Chooser<ref{s}/i32, ref{t}/i32>\n    let left: ref{s}/i32\n    let right: ref{t}/i32\n    public init(left: ref{s}/i32, right: ref{t}/i32)\n        self.left = left\n        self.right = right\n    public func choose(x: ref{s}/i32, y: ref{t}/i32) -> ref/i32 => y", "MissingOriginBinding_Kd@ref/i32")] // b-assoc-two-i
    [InlineData("func pick<T>(x: ref/T, y: ref/T) -> ref/T => x\nspecialize func pick<i32>(x: ref/i32, y: ref/i32) -> ref/i32 => y", "MissingOriginBinding_Kd@ref/T")] // spec-orig-i
    [InlineData("contract Chooser\n    func choose(x: ref/i32, y: ref/i32) -> ref/i32\nfunc use<T>(a: ref/i32) -> i32\n    T is Chooser\n    var b = 2\n    let r = T.choose(a, b)\n    b = 3\n    return r@follow", "MissingOriginBinding_Kd@ref/i32")] // req-call-i
    [InlineData("group Seeds\n    public let one: i32 = 1\nfunc other(x: ref/i32, y: ref/i32) -> ref/i32 => y\nfunc pick(x: ref/i32, y: ref/i32, n: i32 = other(Seeds.one, Seeds.one)@follow) -> ref{x}/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // b-default-call-i
    [InlineData("group Seeds\n    public let one: i32 = 1\nfunc pick(x: ref/i32, y: ref/i32, n: i32 = pick(Seeds.one, Seeds.one, 1)@follow) -> ref/i32 => x", "MissingOriginBinding_Kd@ref/i32")] // b-default-self-i
    public void AnOmissionOverSeveralOriginsIsRefused(string program, string records)
    {
        AssertRecords(program, records);
        var source = Whole(program);
        foreach (var diagnostic in DiagnosticCorpus.Check(source).Diagnostics)
        {
            foreach (var repair in diagnostic.Repairs ?? [])
            {
                var left = DiagnosticCorpus.Check(UnnecessaryUnsafeBlockTest.Apply(source, repair.Edits)).Diagnostics.Select(static x => x.Code).ToArray();
                Assert.Equal(records.Split('|').Length - 1, left.Count(static x => x == Missing));
                Assert.All(left, static x => Assert.Contains(x, (string[])[Missing, nameof(DiagnosticCode.UnprovenOriginRelation_Kd), nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), nameof(DiagnosticCode.ComparisonLoanConflict_Kd)]));
            }
        }
    }

    // SPEC 15.4.1: the well-formedness of the result completes no slot of it: over `{a and b}`, which the omission itself would give, it would prove a and b one.
    [Theory]
    [InlineData("func both(x: ref{origin a}/i32, y: ref{origin b}/i32) -> (Option<ref{a}/ref/i32>, Option<ref{b}/ref/i32>) => (.None, .None)", "MissingOriginBinding_Kd@ref/i32|MissingOriginBinding_Kd@ref/i32")] // result-wf-i
    [InlineData("func one(x: ref{origin a}/i32, y: ref{origin b}/i32) -> Option<ref{b}/ref/i32>\n    b outlives a\n    let w: ref{b}/i32 = x\n    return .None", "MissingOriginBinding_Kd@ref/i32")] // result-wf-one-i
    [InlineData("func rows(x: ref{origin a}/Array<ref{static}/i32>, y: ref{origin b}/i32) -> Slice<ref/i32>{b}\n    b outlives a\n    let w: ref{b}/Array<ref{static}/i32> = x\n    return w[..]", "MissingOriginBinding_Kd@ref/i32")] // b-result-wf-names-i
    [InlineData("func one(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref{a and b}/i32\n    b outlives a\n    let w: ref{b}/i32 = x\n    return w", "UnprovenOriginRelation_Kd@x")] // result-wf-ctl-i
    public void TheResultsOwnWellFormednessProvesNothing(string program, string records) => AssertRecords(program, records);

    // SPEC 23.1.2: what does not rest on the omission is reported beside it; a failed input lends nothing, and a literal that no call selects has no verdict.
    [Theory]
    [InlineData("func first(x: ref/i32, y: ref/i32) -> ref/i32\n    let n: i32 = 1\n    return n@ref", "MissingOriginBinding_Kd@ref/i32|UnsatisfiedOriginRelation_Kd@n@ref")] // body-bad-i
    [InlineData("public func main()\n    let g = func [] (x: ref/i32, y: ref/i32) -> ref/i32 => x\n    let a = 1\n    var b = 2\n    let r = g(a@ref, b@ref)\n    b = 3\n    Console.writeLine(\"\\(r@follow)\")", "MissingOriginBinding_Kd@ref/i32|ComparisonLoanConflict_Kd@b = 3")] // clo-caller-i
    [InlineData("func smaller(x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => if x@follow < y@follow => x else => y\npublic func main()\n    let a = 4\n    var b = 2\n    let r = smaller(a, b)\n    b = 9\n    Console.writeLine(\"\\(r@follow)\")", "ComparisonLoanConflict_Kd@b = 9")] // fn-both-i
    [InlineData("func first(x: ref/Nope, y: ref/i32) -> ref/i32 => y", "UnresolvedBinding_Kd@Nope")] // fail-input-i
    [InlineData("specialize func pick<i32>(x: ref/i32, y: ref/i32) -> ref/i32 => x", "MissingSpecializationTarget_Kd@pick<i32>(x: ref/i32, y: ref/i32) -> ref/i32 => x")] // spec-lost-i
    [InlineData("contract Chooser\n    func choose(x: ref/i32, y: ref/i32) -> ref{x}/i32\nstruct First\n    Self is Chooser\n    public init() => ()\n    public func choose(x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => x", "IncompatibleContractImplementation_Kd@Self is Chooser")] // req-wide-i
    [InlineData("contract Chooser\n    func choose(x: ref/i32, y: ref/i32) -> ref{x}/i32\nstruct First\n    Self is Chooser\n    public init() => ()\n    public func choose(x: ref/i32, y: ref/i32) -> ref/i32 => x", "IncompatibleContractImplementation_Kd@Self is Chooser|MissingOriginBinding_Kd@ref/i32")] // impl-wide-i
    [InlineData("func run<T>(n: string, start: T, choose: (T, T) -> T) -> T => start@move\nfunc use(p: ref/i32) -> i32\n    let r = run(5, p, func [] (x: ref/i32, y: ref/i32) -> ref/i32 => y)\n    return 1", "NoApplicableOverload_Kd@run(5, p, func [] (x: ref/i32, y: ref/i32) -> ref/i32 => y)")] // b-unselected-i
    [InlineData("func pick<T>(x: ref/T, y: ref/T) -> ref{x}/T => x\nspecialize func pick<i32>(x: ref/i32, y: ref/i32) -> ref/i32 => y", "UnprovenOriginRelation_Kd@y")] // spec-i
    [InlineData("open struct Shape\n    public init() => ()\n    public virtual func label(self: objref/Self, short: ref/string, long: ref/string) -> ref{short}/string => short\nstruct Circle : Shape\n    override func label(self: objref/Self, short: ref/string, long: ref/string) -> ref/string => long", "UnprovenOriginRelation_Kd@long")] // over-i
    public void OtherFailuresKeepTheirRecords(string program, string records) => AssertRecords(program, records);

    // The record names the inputs that lend and offers each Origin that has a name, then the meet of all unless one of them is it already.
    [Theory]
    [InlineData("func first(x: ref/i32, y: ref/i32) -> ref/i32 => x", "x and y", "{x} promises a value that lives as long as x; {x and y} promises the shorter of the two", "ref{x}/i32|ref{y}/i32|ref{x and y}/i32")]
    [InlineData("func first(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref/i32 => x", "x and y", "{a} promises a value that lives as long as x; {a and b} promises the shorter of the two", "ref{a}/i32|ref{b}/i32|ref{a and b}/i32")]
    [InlineData("func first(x: ref{origin a}/i32, y: ref{origin b}/i32) -> ref/i32\n    a outlives b\n    return y", "x and y", "{a} promises a value that lives as long as x", "ref{a}/i32|ref{b}/i32")]
    [InlineData("func middle(a: ref/i32, b: ref/i32, c: ref/i32) -> ref/i32 => b", "a, b and c", "{a} promises a value that lives as long as a; {a and b and c} promises the shortest of them", "ref{a}/i32|ref{b}/i32|ref{c}/i32|ref{a and b and c}/i32")]
    [InlineData("func fourth(a: ref/i32, b: ref/i32, c: ref/i32, d: ref/i32) -> ref/i32 => d", "a, b, c and d", "{a} promises a value that lives as long as a; {a and b and c and d} promises the shortest of them", "ref{a}/i32|ref{b}/i32|ref{c}/i32|ref{d}/i32")]
    [InlineData("func title(t: ref/string, other: ref{static}/string) -> ref/string => t", "t and other", "{t} promises a value that lives as long as t", "ref{t}/string|ref{static}/string")]
    [InlineData("func pick(x: uniq/i32, y: ref{static}/i32) -> uniq/i32 => x", "x and y", "{x} promises a value that lives as long as x", "uniq{x}/i32")]
    [InlineData("func row(cells: ref/Array<i32>, note: ref/string) -> Slice<i32> => cells[..]", "cells and note", "{cells} promises a value that lives as long as cells; {cells and note} promises the shorter of the two", "Slice<i32>{cells}|Slice<i32>{note}|Slice<i32>{cells and note}")]
    [InlineData(Join + "func join(x: ref/i32, y: ref/i32) -> Join{left: x} => Join.init(x, y)", "x and y", "{x} promises a value that lives as long as x; {x and y} promises the shorter of the two", "")]
    [InlineData("func near<s/U>(a: s/U, b: ref/i32) -> ref/i32\n    s is owner or ref\n    return b", "a and b", "{b} promises a value that lives as long as b; a: s/U names no Origin; s{origin q}/U gives it one", "ref{b}/i32")]
    [InlineData("func larger<s/T>(a: s/T, b: ref/T) -> ref/T\n    s is ref\n    return b", "a and b", "{b} promises a value that lives as long as b; a: s/T names no Origin; s{origin q}/T gives it one", "ref{b}/T")] // The original has no name (SPEC 8.1.1);
    [InlineData("func larger<s/T, U>(a: s/U, b: ref/U) -> ref/U\n    s is ref\n    return b", "a and b", "{a} promises a value that lives as long as a; {a and b} promises the shorter of the two", "ref{a}/U|ref{b}/U|ref{a and b}/U")] // `s/U` is `ref/U` there (13.5.5, 15.3.4).
    [InlineData("func near<s/U>(a: s/U, b: ref/i32) -> ref/i32 => b", "a and b", "{b} promises a value that lives as long as b", "ref{b}/i32")]
    [InlineData("func use<s/T>(v: s/T, w: ref/i32) -> i32\n    s is owner or ref\n    let f = func [] (a: s/i32, b: ref/i32) -> ref/i32 => b\n    return 1", "a and b", "{b} promises a value that lives as long as b", "ref{b}/i32")] // An anonymous function declares no Origin (SPEC 15.3.4).
    [InlineData("func second<s/T, U>(a: s/T, b: s/U) -> s/U\n    s is ref or uniq\n    return b@move", "a and b", "a: s/T and b: s/U name no Origin; s{origin q}/T gives a one", "")]
    [InlineData("struct Outer {origin o}\n    public let r: ref{o}/i32\n    public struct E\n        public let q: ref{o}/i32\nfunc f(x: ref/i32, y: ref/i32) -> Outer.E => $abort(\"x\")", "x and y", "{x} promises a value that lives as long as x; {x and y} promises the shorter of the two", "Outer{x}.E|Outer{y}.E|Outer{x and y}.E")]
    [InlineData("struct Outer<T> {origin o}\n    public let r: ref{o}/T\n    public struct E<U>\n        public let q: ref{o}/U\nfunc f(x: ref/i32, y: ref/i32) -> Option<Outer<i32>.E<bool>> => .None", "x and y", "{x} promises a value that lives as long as x; {x and y} promises the shorter of the two", "Option<Outer<i32>{x}.E<bool>>|Option<Outer<i32>{y}.E<bool>>|Option<Outer<i32>{x and y}.E<bool>>")]
    [InlineData("struct Outer<T> {origin o}\n    public let r: ref{o}/T\n    public struct E<U> {origin e}\n        public let q: ref{e}/U\nfunc f(x: ref/i32, y: ref/i32) -> Option<Outer<i32>{x}.E<bool>> => .None", "x and y", "{x} promises a value that lives as long as x; {x and y} promises the shorter of the two", "")]
    [InlineData("struct View {origin s}\n    public let v: ref{s}/i32\nfunc f(x: ref/i32, y: ref/i32) -> obj/View => $abort(\"x\")", "x and y", "{x} promises a value that lives as long as x; {x and y} promises the shorter of the two", "obj/View{x}|obj/View{y}|obj/View{x and y}")]
    public void TheRecordOffersEachLentOrigin(string program, string lenders, string note, string repaired)
    {
        var source = Whole(program);
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((Missing, $"{lenders} can each lend to this result", note + " (SPEC 15.4.3)"), (error.Code, error.Label, error.Note));
        Assert.Equal(lenders.Replace(" and ", ", "), string.Join(", ", error.Related!.Select(x => source.Substring(x.Span!.Value.Start, x.Span.Value.Length).Split(':')[0])));
        Assert.All(error.Related!, static x => Assert.Equal("parameter", x.Role));
        Assert.Equal(repaired, string.Join("|", (error.Repairs ?? []).Select(x => Result(UnnecessaryUnsafeBlockTest.Apply(source, x.Edits)))));
        Assert.All(error.Repairs ?? [], static x => Assert.Equal(("Repair.InsertToken", 0, 0), (x.Kind, x.Verified.Length, x.Required.Length)));

        string Result(string text) => text[text.LastIndexOf("-> ", StringComparison.Ordinal)..][3..].Split(" => ")[0].Split('\n')[0];
    }

    private static string Whole(string program) => program.Contains("func main(", StringComparison.Ordinal) ? program : program + "\npublic func main() => ()";

    private static void AssertRecords(string program, string records) => ResultPremiseTest.AssertRecords(Whole(program), records);
}
