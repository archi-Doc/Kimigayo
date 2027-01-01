// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 4.7.1, 8.4: a Contract declares Type parameters, and receiver[key] on a user Type resolves through its
/// Indexable&lt;Key&gt; conformance: index for reads and shared borrows, indexUniq for updates and exclusive borrows.</summary>
public class IndexableContractTest
{
    private const string Counting = "struct Two<T>\n    Self is UniqIndexable<isize>\n    associate Element is T\n    var first: T\n    public var uniqCalls: i32 = 0\n" +
        "    public init(first: T) => self.first = first@move\n    public func index(self, key: ref/isize) -> ref{self}/T => self.first@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T\n        self.uniqCalls += 1\n        return self.first@uniq\n";

    // Counting with a public `first`, which a nested selection's program reads (`w.first.uniqCalls`).
    private const string CountingFirst = "struct Two<T>\n    Self is UniqIndexable<isize>\n    associate Element is T\n    public var first: T\n" +
        "    public var uniqCalls: i32 = 0\n    public init(first: T) => self.first = first@move\n" +
        "    public func index(self, key: ref/isize) -> ref{self}/T => self.first@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T\n        self.uniqCalls += 1\n        return self.first@uniq\n";

    private const string SharedSubject = Counting + "func f(v: uniq/Two<(uniq{origin b}/ref{origin a}/Array<i32>, i32)>) -> i32\n    var total: i32 = 0\n    for x in v[0].0\n" +
        "        total += x\n    return total\nvar items: Array<i32> = [1, 2]\nvar r = items@ref\nvar t = (r@uniq, 1)\nvar two = Two.init(t@move)\nlet n = f(two@uniq)\n" +
        "require two.uniqCalls == 0 else => $abort(\"indexUniq ran\")\n";

    private const string CompoundRight = Counting + "struct Vec2\n    Self is Addable<Vec2>\n    associate Addable<Vec2>.Output is Vec2\n    public var x: i32 = 0\n    public init() => ()\n" +
        "    public func added(self: ref/Self, right: ref/Vec2) -> Vec2 => Vec2.init()\nfunc f(v: uniq/Two<uniq{origin a}/Vec2>) -> i32\n    var total = Vec2.init()\n    total += v[0]\n    return total.x\n" +
        "var a = Vec2.init()\nvar two = Two.init(a@uniq)\nlet n = f(two@uniq)\nrequire two.uniqCalls == 0 else => $abort(\"indexUniq ran\")\n";

    // SPEC 14.6.2, 15.1.6, 13.7.2: a read does not run indexUniq, a for's Subject Shared by a stored uniq over ref and a compound assignment's
    // right side its operator takes by `ref/Vec2`; base's overwritten bare take claimed the element (R7-Y1c).
    [Fact]
    public void ASharedSubjectDoesNotRunIndexUniq() => ScalarEmissionTest.EmitFixture("IndexUniqSharedSubject", SharedSubject, string.Empty);

    [Fact]
    public void ACompoundRightSideDoesNotRunIndexUniq() => ScalarEmissionTest.EmitFixture("IndexUniqCompoundRight", CompoundRight, string.Empty);

    private const string Pair =
        "struct Pair<T>\n    Self is UniqIndexable<isize>\n    associate Element is T\n    var first: T\n    var second: T\n" +
        "    public init(first: T, second: T)\n        self.first = first@move\n        self.second = second@move\n" +
        "    public func index(self, key: ref/isize) -> ref{self}/T\n        if key == 0 => return self.first@ref\n        return self.second@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T\n        if key == 0 => return self.first@uniq\n        return self.second@uniq\n";

    private const string Shared =
        "struct View\n    Self is Indexable<isize>\n    associate Element is i32\n    var value: i32\n    public init(value: i32) => self.value = value\n" +
        "    public func index(self, key: ref/isize) -> ref{self}/i32 => self.value@ref\n";

    // SPEC 8.6.1: a generic Type's conformance names its reference in the Type's own parameters; an instance dispatches
    // through the reference the generic call recorded, instantiated (`Indexable<isize>` for `Keyed<isize>`).
    private const string Keyed =
        "struct Keyed<K>\n    Self is Indexable<K>\n    associate Element is i32\n    var value: i32\n    public init(value: i32) => self.value = value\n" +
        "    public func index(self, key: ref/K) -> ref{self}/i32 => self.value@ref\n";

    // SPEC 8.4.3: a Constraint on a bound Contract reference indexes a Type parameter through the requirement.
    private const string FirstPlace =
        "func firstPlace<S>(items: ref/S) -> ref{items}/S.Element\n    S is Indexable<isize>\n    return items[0]@ref\n";

    // An Ix whose conformance maps the i32 key alone, beside an overload that returns a borrow it holds; one whose index is finer than Element.
    private const string Overloaded =
        "struct Ix {origin a}\n    Self is UniqIndexable<i32>\n    associate Indexable<i32>.Element is i32\n    public var n: i32 = 0\n    public var x: Option<ref{a}/i32> = .None\n" +
        "    public init() => ()\n    public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.n@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{self}/i32 => self.n@uniq\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/bool) -> uniq{self}/Option<ref{a}/i32> => self.x@uniq\n";

    private const string Finer =
        "struct Ix {origin a}\n    Self is UniqIndexable<i32>\n    associate Indexable<i32>.Element is Option<ref{a}/i32>\n    public var x: Option<ref{a}/i32> = .None\n" +
        "    public let y: Option<ref{static}/i32> = .None\n    public init() => ()\n" +
        "    public func index(self: ref/Self, key: ref/i32) -> ref{self}/Option<ref{static}/i32> => self.y@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{self}/Option<ref{a}/i32> => self.x@uniq\n";

    private const string Taken = "func take(e: uniq/Option<ref{origin x}/i32>) -> Option<ref{x}/i32> => e@follow\n";

    private const string Shown = "match o.x\n    .Some(let r) => Console.writeLine(\"\\(r@follow@follow)\")\n    .None => Console.writeLine(\"none\")\n";

    private const string Pick = "struct Pick\n    public init() => ()\n    Self is Indexable<ref{static}/ref{static}/i32>\n" +
        "    associate Indexable<ref{static}/ref{static}/i32>.Element is ref{static}/i32\n" +
        "    public func index(self: ref/Self, key: ref/ref{origin m}/ref{origin k}/i32) -> ref{m}/ref{k}/i32 => key@follow\n";

    private const string PickWhen = "struct Pick<T>\n    public init() => ()\n    Self is Indexable<ref{static}/ref{static}/i32> when T is Copy\n" +
        "        associate Indexable<ref{static}/ref{static}/i32>.Element is ref{static}/i32\n" +
        "        public func index(self: ref/Self, key: ref/ref{origin m}/ref{origin k}/i32) -> ref{m}/ref{k}/i32 => key@follow\n";

    private const string RefinedElement = "contract RI<T>: Indexable<i32>\n    Self.(Indexable<i32>).Element is (Option<ref{static}/T>, ref{static}/i32)\n";

    private const string Held = "contract K<R>\n    associate V\nstruct J {origin q}\n    Self is K<ref{q}/i32>\n    associate K<ref{q}/i32>.V is i32\n    Self is Copy\n" +
        "    public let z: ref{q}/i32\n    public init(z: ref{q}/i32) => self.z = z\nstruct W<T> {origin p}\n    T is K<ref{p}/i32>\n    T is Copy\n" +
        "    public let x: (Option<ref{p}/T>, ref{p}/i32)\n    public let t: T\n    public init(x: ref{p}/i32, t: T)\n        self.x = (.None, x)\n        self.t = t\n";

    private const string HeldIndex = "public func index(self: ref/Self, key: ref/i32) -> ref{self}/(Option<ref{p}/T>, ref{p}/i32) => self.x@ref\n";

    private const string WhenElement = "    Self is Indexable<i32> when T is Copy\n        associate Indexable<i32>.Element is (Option<ref{static}/T>, ref{static}/i32)\n        " + HeldIndex;

    private const string StaticKey = "    Self is Indexable<ref{static}/T>\n    associate Indexable<ref{static}/T>.Element is ref{static}/i32\n" +
        "    public func index(self: ref/Self, key: ref/ref{origin m}/T) -> ref{self}/ref{p}/i32 => self.x.1@ref\n";

    private const string Wide = "struct Ix\n    Self is UniqIndexable<ref{static}/i32>\n    associate Indexable<ref{static}/i32>.Element is i32\n    public var n: i32 = 7\n" +
        "    public init() => ()\n    public func index(self: ref/Self, key: ref/ref{origin k}/i32) -> ref{self}/i32 => self.n@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/ref{origin k}/i32) -> uniq{self}/i32 => self.n@uniq\n";

    private const string WidePair = "struct Px\n    Self is Indexable<(i32, ref{static}/i32)>\n    associate Indexable<(i32, ref{static}/i32)>.Element is i32\n    public let n: i32 = 7\n" +
        "    public init() => ()\n    public func index(self: ref/Self, key: ref/(i32, ref{origin k}/i32)) -> ref{self}/i32 => self.n@ref\n";

    private const string No = "func no<T>() -> T => $abort(\"no\")\nfunc yes() -> bool => true\n";

    private const string Lookup = "struct Names {origin a}\n    Self is Indexable<ref{a}/string>\n    associate Indexable<ref{a}/string>.Element is i32\n    public let first: ref{a}/string\n" +
        "    public let n: i32 = 7\n    public init(first: ref{a}/string) => self.first = first\n" +
        "    public func index(self: ref/Self, key: ref/ref{a}/string) -> ref{self}/i32 => self.n@ref\n";

    // The Types of AnIndexOpensItsReceiversOrigins.
    private const string Keeper = "struct Names {origin a}\n    Self is UniqIndexable<ref{a}/string>\n    associate Element is i32\n    public var first: ref{a}/string\n    public var n: i32 = 7\n" +
        "    public init(first: ref{a}/string) => self.first = first\n    public func index(self: ref/Self, key: ref/ref{a}/string) -> ref{self}/i32 => self.n@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/ref{a}/string) -> uniq{self}/i32\n        self.first = key@follow\n        return self.n@uniq\n";

    private const string WordTable = "struct Words {origin a}\n    Self is UniqIndexable<ref{a}/string>\n    associate Element is ref{a}/string\n    public var first: ref{a}/string\n" +
        "    public init(first: ref{a}/string) => self.first = first\n" +
        "    public func index(self: ref/Self, key: ref/ref{a}/string) -> ref{self}/ref{a}/string => self.first@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/ref/string) -> uniq{self}/ref{a}/string => self.first@uniq\n";

    private const string EchoTable = "struct Echo {origin a}\n    Self is Indexable<ref{a}/ref{a}/i32>\n    associate Element is ref{a}/i32\n    public let first: ref{a}/i32\n" +
        "    public init(first: ref{a}/i32) => self.first = first\n" +
        "    public func index(self: ref/Self, key: ref/ref{a}/ref{a}/i32) -> ref{a}/ref{a}/i32 => key@follow\n";

    private const string Heirs = "open struct Base {origin a}\n    Self is Indexable<ref{a}/i32>\n    associate Element is ref{a}/i32\n    public let first: ref{a}/i32\n" +
        "    public init(first: ref{a}/i32) => self.first = first\n    public func index(self: ref/Self, key: ref/ref{a}/i32) -> ref{self}/ref{a}/i32 => self.first@ref\n" +
        "struct Heir {origin b}: Base{b}\n    public init(first: ref{b}/i32): base(first) => ()\n";

    private const string CopyCache = "struct Cache<K, V>\n    public var key: K\n    public var value: V\n    public init(key: K, value: V)\n        self.key = key@move\n        self.value = value@move\n" +
        "    Self is UniqIndexable<K> when V is Copy, K is Copy\n        associate Element is V\n" +
        "        public func index(self: ref/Self, key: ref/K) -> ref{self}/V => self.value@ref\n        public func indexUniq(self: uniq/Self, key: ref/K) -> uniq{self}/V\n" +
        "            self.key = key@follow\n            return self.value@uniq\n";

    private const string Sheets = "struct Spot {origin n}\n    public let row: ref{n}/string\n    public let column: i32\n    public init(row: ref{n}/string, column: i32)\n        self.row = row\n" +
        "        self.column = column\nstruct Grid {origin a}\n    Self is Indexable<Spot{a}>\n    associate Element is Spot{a}\n    public let corner: Spot{a}\n" +
        "    public init(corner: Spot{a}) => self.corner = corner@move\n    public func index(self: ref/Self, key: ref/Spot{a}) -> ref{self}/Spot{a} => self.corner@ref\n" +
        "struct Sheet {origin a}\n    public let grid: Grid{a}\n    public init(grid: Grid{a}) => self.grid = grid@move\n";

    private const string Lasting = "group Words\n    public let one: i32 = 1\nfunc plain(x: ref/i32) -> ref{static}/i32 => Words.one@ref\nfunc same(x: ref{static}/i32) -> ref{static}/i32 => x\n";

    private const string Hooks = "struct Hooks {origin a}\n    Self is UniqIndexable<ref{a}/i32>\n    associate Element is (ref{a}/i32) -> ref{static}/i32\n" +
        "    public var f: (ref{a}/i32) -> ref{static}/i32\n    public init(f: (ref{a}/i32) -> ref{static}/i32) => self.f = f@move\n" +
        "    public func index(self: ref/Self, key: ref/ref{a}/i32) -> ref{self}/((ref{a}/i32) -> ref{static}/i32) => self.f@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/ref{a}/i32) -> uniq{self}/((ref{a}/i32) -> ref{static}/i32) => self.f@uniq\n";

    private const string Desk = "struct Desk<K, E>\n    Self is UniqIndexable<K>\n    associate Element is E\n    public let name: K\n    public var e: E\n    public init(name: K, e: E)\n" +
        "        self.name = name@move\n        self.e = e@move\n    public func index(self: ref/Self, key: ref/K) -> ref{self}/E => self.e@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/K) -> uniq{self}/E => self.e@uniq\n";

    private const string Visits = "struct Tally<K>\n    Self is UniqIndexable<K>\n    associate Element is i32\n    public var n: i32 = 0\n    public init() => ()\n" +
        "    public func index(self: ref/Self, key: ref/K) -> ref{self}/i32 => self.n@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/K) -> uniq{self}/i32 => self.n@uniq\nstruct Book {origin a}\n    public var last: ref{a}/i32\n" +
        "    public init(last: ref{a}/i32) => self.last = last\n    public func note(self: uniq/Self, k: ref{a}/i32) -> i32\n        self.last = k\n        return 0\n" +
        "func made<R>(b: uniq/Book, k: ref{b.a}/i32) -> Option<R>\n    b.last = k\n    return .None\n";

    private const string StatedByCaller = "contract K<R>\n    associate V\nstruct J {origin q}\n    Self is K<ref{q}/i32>\n    Self is Copy\n    associate K<ref{q}/i32>.V is i32\n    public let z: ref{q}/i32\n" +
        "    public init(z: ref{q}/i32) => self.z = z\nstruct W<T> {origin p}\n    public let x: (Option<ref{p}/T>, ref{p}/i32)\n    public let t: T\n" +
        "    public init(x: ref{p}/i32, t: T)\n        self.x = (.None, x)\n        self.t = t@move\n    Self is Indexable<i32> when T is K<ref{p}/i32>\n" +
        "        associate Indexable<i32>.Element is (Option<ref{static}/T>, ref{static}/i32)\n" +
        "        public func index(self: ref/Self, key: ref/i32) -> ref{self}/(Option<ref{p}/T>, ref{p}/i32) => self.x@ref\n";

    // The Types of AnElementDependsOnTheMemberThatLendsIt: index gives a place that outlives the receiver and indexUniq one of it, the other way round, and the first with an element that stores layers.
    private const string Reader = "struct Tab {origin a}\n    Self is UniqIndexable<ref{a}/i32>\n    associate Element is i32\n    public let lead: ref{a}/i32\n" +
        "    public var items: Array<i32> = [5, 6, 7]\n    public init(lead: ref{a}/i32) => self.lead = lead\n" +
        "    public func index(self: ref/Self, key: ref/ref{a}/i32) -> ref{a}/i32 => self.lead\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/ref{a}/i32) -> uniq{self}/i32 => self.items[0]@uniq\n";

    private const string Lender = "struct Loan {origin a}\n    Self is UniqIndexable<i32>\n    associate Element is i32\n    public var slot: Option<uniq{a}/i32>\n    public let own: i32 = 3\n" +
        "    public init(place: uniq{a}/i32) => self.slot = .Some(place)\n    public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.own@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{a}/i32\n        match self.slot@exchange(.None)\n            .Some(let p) => return p\n            .None => $abort(\"lent already\")\n";

    private const string ShownLeaf = "struct Leaf\n    public var value: i32 = 1\n    public init() => ()\nstruct Node {origin b, origin c}\n    public var next: uniq{c}/uniq{b}/Leaf\n" +
        "    public init(next: uniq{c}/uniq{b}/Leaf) => self.next = next\nstruct Case {origin a, origin b, origin c}\n    Self is UniqIndexable<i32>\n    associate Element is Node{b: b, c: c}\n" +
        "    public let show: ref{a}/Node{b: b, c: c}\n    public var mine: Node{b: b, c: c}\n    public init(show: ref{a}/Node{b: b, c: c}, mine: Node{b: b, c: c})\n        self.show = show\n" +
        "        self.mine = mine@move\n    public func index(self: ref/Self, key: ref/i32) -> ref{a}/Node{b: b, c: c} => self.show\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{self}/Node{b: b, c: c} => self.mine@uniq\n";

    private const string Generic = "func f<X>(o: uniq/X, n: ref{origin q}/i32) -> ()\n    X is UniqIndexable<i32>\n    X.(Indexable<i32>).Element is i32\n    X is Other<Option<ref{q}/i32>>\n";

    // Two references of the premises that `k@ref` fits, two that a literal fits, and one that offers no indexUniq beside one that does.
    private const string Fits = "func f<X>(o: uniq/X, k: ref{origin q}/i32, n: ref{q}/i32) -> ()\n    X is Indexable<ref{q}/i32>\n    X is UniqIndexable<i32>\n" +
        "    X.(Indexable<ref{q}/i32>).Element is Option<ref{q}/i32>\n    X.(Indexable<i32>).Element is Option<ref{static}/i32>\n";

    private const string Numbers = "func f<X>(o: uniq/X) -> ()\n    X is UniqIndexable<i32>\n    X is UniqIndexable<i64>\n    X.(Indexable<i32>).Element is i32\n    X.(Indexable<i64>).Element is i32\n";

    private const string Beside = "func f<X>(o: uniq/X) -> ()\n    X is Indexable<i32>\n    X is UniqIndexable<bool>\n    X.(Indexable<i32>).Element is i32\n    X.(Indexable<bool>).Element is i32\n";

    // SPEC 4.7.1, 22.1 (PLAN G715, G2742): functions for whatever is indexed by position, here given fixed arrays.
    private const string LendAt =
        "func lend<T>(x: ref/T, i: isize) -> ref{x}/T.(Indexable<isize>).Element\n    T is Indexable<isize>\n    return x[i]@ref\n";

    private const string ReadAt =
        "func at<T>(x: ref/T, i: isize) -> i32\n    T is Indexable<isize>\n    T.(Indexable<isize>).Element is i32\n    return x[i]\n";

    private const string FirstUniq =
        "func firstUniq<S>(items: uniq/S) -> uniq{items}/S.Element\n    S is UniqIndexable<isize>\n    return items[0]@uniq\n";

    // SPEC 3.4.3, 4.7.1 (PLAN G179 (1)): an Array through two reference layers is a concrete sequence, indexed by position through both
    // layers for every key, never through Array's Indexable conformance (G715's review B1); below shared layers its element is read only.
    private const string ThroughTwoLayers = "var values: Array<i32> = [1, 2]\nlet r = values@ref\nlet rr = r@ref\n";

    // A Point whose part an element storing a reference to it reaches (SPEC 3.4.3, 10.2; PLAN G147 (2b)).
    private const string Stored = "struct Inner\n    public var x: i32 = 0\n    public init() => ()\nstruct Point\n    public var inner: Inner = Inner.init()\n    public init() => ()\n";

    // A user Addable, whose compound assignment takes the arithmetic route (SPEC 13.3.4).
    private const string Num = "struct Num\n    Self is Addable<Num>\n    associate Addable<Num>.Output is Num\n    public init() => ()\n" +
        "    public func added(self: ref/Self, right: ref/Num) -> Num => Num.init()\n";

    // A table read by an i32 where its rows are counted and by an i64 where they are named (PLAN G3665), its heir, and one whose two keys may be one.
    private const string Tables = "contract Counted\ncontract Named\nstruct Shelf\n    Self is Counted\nstruct Person\n    Self is Named\nstruct Both\n    Self is Counted\n    Self is Named\n" +
        "open struct Table<R>\n    Self is UniqIndexable<i32> when R is Counted\n        associate Indexable<i32>.Element is i32\n" +
        "        public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.count@ref\n        public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{self}/i32 => self.count@uniq\n" +
        "    Self is UniqIndexable<i64> when R is Named\n        associate Indexable<i64>.Element is string\n" +
        "        public func index(self: ref/Self, key: ref/i64) -> ref{self}/string => self.name@ref\n        public func indexUniq(self: uniq/Self, key: ref/i64) -> uniq{self}/string => self.name@uniq\n" +
        "    public var count: i32 = 12\n    public var name: string = \"ann\"\n    public init() => ()\nstruct Shelves: Table<Shelf>\n    public init(): base() => ()\n" +
        "contract First<K>: Indexable<K>\ncontract Last<K>: Indexable<K>\nstruct Keys<R, X, Y>\n    Self is First<X> when R is i32\n    Self is Last<Y> when R is string\n" +
        "    associate Indexable<X>.Element is i32\n    associate Indexable<Y>.Element is i32\n    let a: i32 = 1\n    let b: i32 = 2\n    public init() => ()\n" +
        "    public func index(self: ref/Self, key: ref/X) -> ref{self}/i32 => self.a@ref\n    public func index(self: ref/Self, key: ref/Y) -> ref{self}/i32 => self.b@ref\n";

    public static TheoryData<string, string, string> Fixtures => new()
    {
        { "CopyRead", Pair + "var pair = Pair<i32>.init(1, 2)\nlet second = pair[1]\nlet key: isize = 0\nrequire second == 2 and pair[key] == 1 else => $abort(\"read\")\npair[key] = 5\nrequire pair[0] == 5 else => $abort(\"write\")\nConsole.writeLine(\"ok\")", "ok\n" },
        { "SharedBorrow", Pair + "var pair = Pair<string>.init(\"Pair first.\", \"Pair second.\")\nConsole.writeLine(pair[1])\nlet view = pair[0]@ref\nConsole.writeLine(view)\nlet annotated: ref/string = pair[1]\nConsole.writeLine(annotated)", "Pair second.\nPair first.\nPair second.\n" },
        { "ExclusiveWrite", Pair + "var counts = Pair<i32>.init(1, 2)\ncounts[1] += 40\nlet exclusive = counts[0]@uniq\nexclusive@follow = 7\nrequire counts[1] == 42 and counts[0] == 7 else => $abort(\"write\")\ncounts[0] = counts[1] + 1\nrequire counts[0] == 43 else => $abort(\"replace\")\nConsole.writeLine(\"Pair replaced.\")\nvar names = Pair<string>.init(\"Pair first.\", \"Pair second.\")\nlet lent = names[1]@uniq\nConsole.writeLine(lent)", "Pair replaced.\nPair second.\n" },
        { "ThroughReferences", Pair + "func show(pair: ref/Pair<string>) => Console.writeLine(pair[1])\nfunc bump(pair: uniq/Pair<i32>) => pair[0] += 1\nvar names = Pair<string>.init(\"a\", \"b\")\nshow(names)\nvar counts = Pair<i32>.init(41, 0)\nbump(counts@uniq)\nrequire counts[0] == 42 else => $abort(\"bump\")\nConsole.writeLine(\"ok\")", "b\nok\n" },
        { "SharedOnly", Shared + "let view = View.init(42)\nrequire view[0] == 42 else => $abort(\"shared\")\nConsole.writeLine(\"ok\")", "ok\n" },
        { "GenericShared", Pair + Shared + FirstPlace + "var pair = Pair<string>.init(\"Pair first.\", \"Pair second.\")\nConsole.writeLine(firstPlace(pair))\nlet counts = Pair<i32>.init(7, 8)\nlet view = View.init(9)\nrequire firstPlace(counts) == 7 and firstPlace(view) == 9 else => $abort(\"generic\")\nlet lent = firstPlace(pair)@follow@ref\nConsole.writeLine(lent)", "Pair first.\nPair first.\n" },
        { "GenericExclusive", Pair + FirstUniq + "var counts = Pair<i32>.init(1, 2)\nfirstUniq(counts@uniq)@follow = 40\nfirstUniq(counts@uniq)@follow += 2\nrequire counts[0] == 42 and counts[1] == 2 else => $abort(\"uniq\")\nConsole.writeLine(\"ok\")", "ok\n" },
        { "GenericConformanceReference", Keyed + FirstPlace + "let keyed = Keyed<isize>.init(7)\nrequire firstPlace(keyed) == 7 and keyed[1] == 7 else => $abort(\"keyed\")\nConsole.writeLine(\"ok\")", "ok\n" },
        { "GenericArray", FirstPlace + FirstUniq + "var values: Array<i32> = [1, 2]\nfirstUniq(values@uniq)@follow = 40\nrequire firstPlace(values) == 40 and values.index(1)@follow == 2 and values[0] == 40 else => $abort(\"array\")\nConsole.writeLine(\"ok\")", "ok\n" },
        { "GenericSlice", FirstPlace + "func pick(values: ref{origin a}/Array<string>) -> ref{a}/string\n    let view = values.slice()\n    return view.index(1)\nlet names: Array<string> = [\"a\", \"b\"]\nlet all = names.slice()\nConsole.writeLine(firstPlace(all))\nConsole.writeLine(pick(names))\nlet counts: Array<i32> = [7, 8]\nlet view = counts[1..]\nrequire firstPlace(view) == 8 and view.index(0)@follow == 8 and view[0] == 8 else => $abort(\"slice\")\nConsole.writeLine(\"ok\")", "a\nb\nok\n" },
        { "FixedArray", LendAt + ReadAt + "func put<T>(x: uniq/T, i: isize, v: i32)\n    T is UniqIndexable<isize>\n    T.(Indexable<isize>).Element is i32\n    x[i] = v\nfunc head<length N>(a: ref/[N of i32]) -> i32 => at(a, 0)\nfunc top<E>(a: ref/[3 of E]) -> ref{a}/E => lend(a, 0)\nfunc pick<T>(x: ref/T, i: isize) -> T.(Indexable<isize>).Element\n    T is Indexable<isize>\n    T.(Indexable<isize>).Element is Copy\n    return x[i]\nvar a: [3 of i32] = [5, 6, 7]\nput(a@uniq, 1, 9)\nlet names: [3 of string] = [\"al\", \"bo\", \"cy\"]\nlet grid: [2 of [2 of i32]] = [[1, 2], [3, 4]]\nlet m: i32 = 7\nlet n: i32 = 8\nlet lent: [2 of ref/i32] = [m@ref, n@ref]\nConsole.writeLine(\"\\(at(a@ref, 0)) \\(at(a@ref, 1)) \\(head(a@ref)) \\(lend(names@ref, 1)) \\(top(names@ref)) \\(top(a@ref)@follow)\")\nConsole.writeLine(\"\\(lend(lend(grid@ref, 1), 0)@follow) \\(pick(lent@ref, 1)@follow)\")", "5 9 5 bo al 5\n3 8\n" },
        { "FixedArraySort", "func sort<T>(items: uniq/T, count: isize)\n    T is UniqIndexable<isize>\n    T.(Indexable<isize>).Element is Comparable and Copy\n    for i in 1..count\n        let value = items[i]\n        var at = i\n        while at > 0 and value < items[at - 1]\n            items[at] = items[at - 1]\n            at -= 1\n        items[at] = value\nfunc find<T>(items: ref/T, count: isize, value: T.(Indexable<isize>).Element) -> isize\n    T is Indexable<isize>\n    T.(Indexable<isize>).Element is Comparable and Copy\n    var low: isize = 0\n    var high = count\n    while low < high\n        let middle = low + (high - low) / 2\n        if items[middle] < value => low = middle + 1\n        else => high = middle\n    return low\nvar numbers: [6 of i32] = [40, 10, 60, 20, 50, 30]\nsort(numbers@uniq, 6)\nvar words: Array<i64> = [3, 1, 2]\nsort(words@uniq, 3)\nConsole.writeLine(\"\\(numbers[0]) \\(numbers[1]) \\(numbers[2]) \\(numbers[3]) \\(numbers[4]) \\(numbers[5]) at \\(find(numbers@ref, 6, 50)); \\(words[0]) \\(words[1]) \\(words[2])\")", "10 20 30 40 50 60 at 4; 1 2 3\n" },
        { "FixedArrayVirtual", "open struct Probe<T>\n    public init() => ()\n    public virtual func pick(self: objref/Self, v: ref/T) -> i32\n        T is Indexable<isize>\n        T.(Indexable<isize>).Element is i32\n        return v[0]\n    public virtual func clear(self: objref/Self, v: uniq/T)\n        T is UniqIndexable<isize>\n        T.(Indexable<isize>).Element is i32\n        v[0] = 0\n    public virtual func find(self: objref/Self, v: ref/T, name: string) -> i32\n        T is Indexable<string>\n        T.(Indexable<string>).Element is i32\n        return v[name]\nstruct Last : Probe<[2 of i32]>\n    public init() : base() => ()\n    override func pick(self: objref/Self, v: ref/[2 of i32]) -> i32 => v[1]\nfunc show(p: objref/Probe<[2 of i32]>, v: ref/[2 of i32]) => Console.writeLine(\"\\(p.pick(v))\")\nvar v: [2 of i32] = [5, 6]\nlet plain = Probe<[2 of i32]>.init()@obj\nlet last = Last.init()@obj\nshow(plain@objref, v@ref)\nshow(last@objref/Probe<[2 of i32]>, v@ref)\nplain.clear(v@uniq)\nshow(plain@objref, v@ref)", "5\n6\n0\n" },
        { "FixedArrayConditional", "contract Shown\n    func show(self: ref/Self) -> i32\nstruct Holder<T>\n    let v: T\n    public init(v: T) => self.v = v@move\n    Self is Shown when T is Indexable<isize>, T.(Indexable<isize>).Element is i32\n        public func show(self: ref/Self) -> i32 => self.v[0]\nfunc print<S>(s: ref/S)\n    S is Shown\n    Console.writeLine(\"\\(s.show())\")\nfunc kind<T>(x: ref/T) -> string\n    T is Indexable<isize>\n    return \"indexed\"\nfunc kind(x: ref/i32) -> string => \"number\"\nlet held = Holder<[2 of i32]>.init([5, 6])\nprint(held@ref)\nlet a: [2 of i32] = [5, 6]\nlet one: i32 = 1\nlet element: [4 of u8].(Indexable<isize>).Element = 7\nConsole.writeLine(\"\\(kind(a@ref)) \\(kind(one@ref)) \\(element)\")", "5\nindexed number 7\n" },
        { "PlaceComparison", Pair + FirstPlace + "var names = Pair<string>.init(\"a\", \"b\")\nlet held = names[1]@ref\nrequire firstPlace(names) == \"a\" and names[1] == held and firstPlace(names) != held and held == names[1] else => $abort(\"compare\")\nConsole.writeLine(\"ok\")", "ok\n" },
        { "ConditionalKeys", Tables + "var shelves = Table<Shelf>.init()\nvar people = Table<Person>.init()\nConsole.writeLine(\"\\(shelves[0]) \\(people[0])\")\nshelves[0] += 30\npeople[0] = \"bob\"\nlet keys = Keys<string, isize, isize>.init()\nConsole.writeLine(\"\\(shelves[0]) \\(people[0]) \\(Shelves.init()[0]) \\(keys[0])\")", "12 ann\n42 bob 12 2\n" },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Executes(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("Indexable" + name, source, stdout);

    [Theory]
    [InlineData(Pair + "let pair = Pair<i32>.init(1, 2)\npair[0] = 3", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData(Pair + "func f(pair: ref/Pair<i32>) => pair[0] = 3", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Pair + "var pair = Pair<string>.init(\"a\", \"b\")\nlet taken = pair[0]@move", DiagnosticCode.ExclusivePathTake_Kd)]
    [InlineData(Shared + "var view = View.init(1)\nview[0] = 2", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Shared + "var view = View.init(1)\nlet exclusive = view[0]@uniq", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData("struct Box\n    var value: i32\n    public init(value: i32) => self.value = value\n    public func index(self, key: ref/isize) -> ref{self}/i32 => self.value@ref\nlet box = Box.init(1)\nlet read = box[0]", DiagnosticCode.NotIndexable_Kd)]
    [InlineData("struct Wrong\n    Self is Indexable<isize>\n    associate Element is string\n    var value: i32\n    public init(value: i32) => self.value = value\n    public func index(self, key: ref/isize) -> ref{self}/i32 => self.value@ref", DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("struct Missing\n    Self is UniqIndexable<isize>\n    associate Element is i32\n    var value: i32\n    public init(value: i32) => self.value = value\n    public func index(self, key: ref/isize) -> ref{self}/i32 => self.value@ref", DiagnosticCode.MissingContractImplementation_Kd)]
    [InlineData("struct Value\n    Self is Indexable<isize>\n    associate Element is i32\n    var value: i32\n    public init(value: i32) => self.value = value\n    public func index(self, key: ref/isize) -> i32 => self.value", DiagnosticCode.IncompatibleContractImplementation_Kd)]
    [InlineData("func f<S>(items: uniq/S) -> uniq{items}/S.Element\n    S is Indexable<isize>\n    return items[0]@uniq", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Shared + FirstUniq + "var view = View.init(1)\nfirstUniq(view@uniq)@follow = 2", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func firstKeyed<S>(items: ref/S) -> ref{items}/S.Element\n    S is Indexable<i32>\n    return items[0]@ref\nlet values: Array<i32> = [1, 2]\nlet first = firstKeyed(values)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func firstKeyed<S>(items: ref/S) -> ref{items}/S.Element\n    S is Indexable<i32>\n    return items[0]@ref\nlet values: [2 of i32] = [1, 2]\nlet first = firstKeyed(values)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData(LendAt + "var a: [2 of i32] = [5, 6]\nlet r = lend(a@ref, 0)\na[0] = 9\nlet n = r@follow", DiagnosticCode.ComparisonLoanConflict_Kd)]
    [InlineData(LendAt + "func bad() -> ref{static}/i32\n    let a: [2 of i32] = [5, 6]\n    return lend(a@ref, 0)", DiagnosticCode.UnsatisfiedOriginRelation_Kd)]
    [InlineData(FirstUniq + "let a: [2 of i32] = [5, 6]\nfirstUniq(a@uniq)@follow = 2", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData(FirstUniq + "let values: Array<i32> = [1, 2]\nvar view = values.slice()\nlet first = firstUniq(view@uniq)", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("func pick(values: ref{origin a}/Array<i32>) -> ref{static}/i32\n    return values.slice().index(0)", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData(FirstPlace + "func pick(values: ref{origin a}/Array<i32>) -> ref{a}/i32\n    let view = values.slice()\n    return firstPlace(view)", DiagnosticCode.UnsatisfiedOriginRelation_Kd)]
    [InlineData("struct Bare\n    Self is UniqIndexable<isize>\n    associate Element is i32\n    var value: i32 = 0\n    public init() => ()\n    public func index(self, key: ref/isize) -> ref{self}/i32 => self.value@ref\n    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/i32 => self.value", DiagnosticCode.ExclusiveBorrowRequired_Kd)]
    [InlineData("struct Two\n    Self is UniqIndexable<isize>\n    var value: i32 = 0\n    public init() => ()\n    public func index(self, key: ref/isize) -> ref{self}/i32 => self.value@ref\n    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/i64 => $abort(\"two\")", DiagnosticCode.AssociatedTypeInferenceFailed_Kd)]
    [InlineData(Pair + "var pair = Pair<i32>.init(1, 2)\nlet n: i32 = 7\npair.indexUniq(0) = n", DiagnosticCode.InvalidAssignment_Kd)]
    [InlineData(ThroughTwoLayers + "rr[0] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(ThroughTwoLayers + "let k: i32 = 1\nrr[k] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(ThroughTwoLayers + "rr[^1] = 5", DiagnosticCode.SharedPathAccess_Kd)]
    [InlineData(Stored + "func f(entries: ref/Dictionary<i32, uniq{origin a}/Point>) -> ref{a}/Inner\n    return entries[1].inner@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData(Stored + "func f(entries: ref/Dictionary<i32, uniq{origin a}/Point>) -> ref{a}/Inner\n    return entries[1]@follow.inner@ref", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData(Stored + "func f(entries: uniq/Dictionary<i32, uniq{origin a}/Point>) -> uniq{a}/Inner\n    return entries[1].inner@uniq", DiagnosticCode.UnprovenOriginRelation_Kd)]
    [InlineData(Stored + "func f(entries: uniq/Dictionary<i32, uniq{origin a}/Point>) -> uniq{a}/Inner\n    return entries[1]@follow.inner@uniq", DiagnosticCode.UnprovenOriginRelation_Kd)]
    public void RejectsAtBinding(string source, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c)); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
        Assert.Contains(CompilationTestHelper.PublishedErrors(c), x => x.Code == code.ToString());
    }

    // The valid twins of ThroughTwoLayers' writes: every key reads the element (Unsupported_Kd before R7-P9 U6: class 3).
    [Theory]
    [InlineData("let x: i32 = rr[0]")]
    [InlineData("let k: i32 = 1\nlet x: i32 = rr[k]")]
    [InlineData("let x: i32 = rr[^1]")]
    public void ASequenceThroughTwoLayersIsReadByEveryKey(string use)
    {
        var c = MinimalEmissionTest.Analyze(ThroughTwoLayers + use);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 4.7.1, 8.5.2 (PLAN G715): Array and a fixed array conform to UniqIndexable<isize> and Slice to Indexable<isize>, so a projection through it or its
    // parent names the element Type; another Key, or a Contract that the Type does not state, names none.
    [Theory]
    [InlineData("let byte: Array<u8>.(Indexable<isize>).Element = 7\nlet other: Array<u8>.(UniqIndexable<isize>).Element = 7\nlet bare: Array<u8>.Element = 7", null)]
    [InlineData("let byte: Array<u8>.(Indexable<i32>).Element = 7", DiagnosticCode.UnsatisfiedConstraint_Kd)]
    [InlineData("let byte: [4 of u8].(Indexable<isize>).Element = 7\nlet other: [4 of u8].(UniqIndexable<isize>).Element = 7", null)]
    [InlineData("let byte: [4 of u8].(Indexable<i32>).Element = 7", DiagnosticCode.UnsatisfiedConstraint_Kd)]
    [InlineData("let byte: Slice<u8>.(Indexable<isize>).Element = 7\nlet bare: Slice<u8>.Element = 7", null)]
    [InlineData("let byte: Slice<u8>.(UniqIndexable<isize>).Element = 7", DiagnosticCode.UnsatisfiedConstraint_Kd)]
    public void ABuiltinSequenceProjectionNamesItsElement(string source, DiagnosticCode? code)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(code is null, c.Binding.Result.IsComplete);
        Assert.True(code is null || c.Binding.Issues.Any(x => x.Code == code), MinimalEmissionTest.Describe(c));
    }

    // SPEC 8.2.3, 3.4.3, 8.3.2, 4.7.1: a Type parameter indexes through every Contract its premises supply for it, here through an identity
    // premise (`U is S` makes S one Type with U, whose Indexable row is S's): the indexer's gate, the synthesized call and the projection
    // S.Element read the same rows (c2r, r14: rejected before R7-C2c2 c2-3a). An index through a refinement whose
    // Contract has a failed clause has no record beside that of the clause's failed part (23.1.2; c1u).
    [Theory]
    [InlineData("func firstPlace<S, U>(items: ref/S) -> ref{items}/U.Element\n    U is Indexable<isize>\n    U is S\n    return items[0]@ref", "")]
    [InlineData("func firstPlace<S, U>(items: ref/S) -> ref{items}/S.Element\n    U is Indexable<isize>\n    U is S\n    return items[0]@ref", "")]
    [InlineData("contract Seq: Indexable<isize>\n    Self is Missing\nfunc firstPlace<S>(items: ref/S) -> ref{items}/S.Element\n    S is Seq\n    return items[0]@ref", "UnresolvedBinding_Kd")]
    // SPEC 4.7.1, 8.2.3 (PLAN G401): any abstract Type indexes through its premise: a pair target, under any restriction of `s`, through a
    // `ref` layer or the pair's original, and a projection; without the premise the index is rejected (and an unrestricted `s` keeps `ref/T`'s
    // role record, 8.1.1).
    [InlineData("func g<s/T>(value: s/T, r: ref/T) -> ()\n    s is ref or uniq\n    T is Indexable<isize>\n    let y = r[0]@ref\n    ()", "")]
    [InlineData("func g<s/T>(value: s/T, r: ref/T) -> ()\n    s is owner\n    T is Indexable<isize>\n    let y = r[0]@ref\n    ()", "")]
    [InlineData("func g<s/T>(value: s/T, r: ref/T) -> ()\n    s is ref or uniq\n    T is Indexable<isize>\n    let y = r.index(0)\n    ()", "")]
    [InlineData("func g<s/T>(value: s/T, r: ref/T) -> ()\n    s is ref or uniq\n    T is Indexable<isize>\n    let y = value[0]@ref\n    ()", "")]
    [InlineData("contract Src\n    associate Item\nfunc h<U>(r: ref/U.(Src).Item) -> ()\n    U is Src\n    U.(Src).Item is Indexable<isize>\n    let y = r[0]@ref\n    ()", "")]
    [InlineData("func k<T>(r: ref/T) -> ()\n    T is Indexable<isize>\n    let y = r[0]@ref\n    ()", "")]
    [InlineData("func g<s/T>(value: s/T, r: ref/T) -> ()\n    s is ref or uniq\n    let y = r[0]@ref\n    ()", "NotIndexable_Kd")]
    [InlineData("func g<s/T>(value: s/T, r: ref/T) -> ()\n    let y = r[0]@ref\n    ()", "NotIndexable_Kd UnprovenConstraint_Kd")]
    public void ATypeParameterIndexesThroughEveryRowItsPremisesSupply(string source, string codes)
    {
        var c = MinimalEmissionTest.Check(source + "\n()");
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code).Order()));
    }

    // SPEC 8.4.3, 4.7.1 (PLAN G2646): S is Keyed entails UniqIndexable<S>, so an update selects S's indexUniq; with Indexable alone it has none.
    // The conformance is asked by its reference at S (Binding.ReferenceAt), not by Keyed's `UniqIndexable<Self>`.
    [Theory]
    [InlineData("S", "Keyed", "")]
    [InlineData("S<T>", "Keyed", "")]
    [InlineData("S", "Shared", "SharedPathAccess_Kd")]
    [InlineData("S<T>", "Shared", "SharedPathAccess_Kd")]
    public void AnUpdateReadsTheRefinedIndexContractAtTheConformingType(string type, string contract, string codes)
    {
        var c = MinimalEmissionTest.Check(
            "contract Keyed: UniqIndexable<Self>\ncontract Shared: Indexable<Self>\nstruct " + type + "\n    Self is " + contract + "\n    associate Indexable<" + type + ">.Element is i32\n    public var n: i32\n    public init(n: i32) => self.n = n\n" +
            "    public func index(self: ref/Self, key: ref/Self) -> ref{self}/i32 => self.n@ref\n    public func indexUniq(self: uniq/Self, key: ref/Self) -> uniq{self}/i32 => self.n@uniq\n" +
            "func go(a: uniq/" + type.Replace("T", "i32", StringComparison.Ordinal) + ", k: ref/" + type.Replace("T", "i32", StringComparison.Ordinal) + ") => a[k] = 5\n()");
        Assert.Equal(codes, string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // SPEC 8.4.3, 4.7.1 (G1554): S is Spans entails Spans's Indexable ancestor at S, so a range literal selects it as a Range key: the
    // ancestor names no Self (rk-plain), or names a projection through the refined Contract's Self that S binds to a Range (rk-self,
    // read at S by ConformanceInstance; the ancestor's Self-carrying key was the refined Contract's own).
    [Theory]
    [InlineData("rk-plain", "contract Spans: Indexable<Range<isize, isize>>\n", "")]
    [InlineData("rk-self", "contract HasItem\n    associate Item\ncontract Spans: HasItem, Indexable<Self.(HasItem).Item>\n", "    associate HasItem.Item is Range<isize, isize>\n")]
    public void ARefinementImpliedRangeKeyIsReadAtTheConformingType(string form, string spans, string item)
    {
        var c = MinimalEmissionTest.Check(spans + "struct S\n    Self is Spans\n" + item + "    associate Element is i32\n    var small: i32 = 3\n    public init() => ()\n" +
            "    public func index(self, key: ref/Range<isize, isize>) -> ref{self}/i32 => self.small@ref\nfunc f(m: ref/S) -> i32\n    return m[0..2]\n()");
        Assert.Equal($"{form}: ", $"{form}: {string.Join(" ", TestDiagnostics.Of(c).Select(static x => x.Code).Order())}");
    }

    // SPEC 13.7.1, 4.7.1, 23.1.2 (PLAN G782): every assignment, plain or compound and whatever its route, has its destination checked
    // whatever its value: a call's result, a literal and a `let` path are no writable Place, each reported beside the value's own record.
    // A failed value, on the operator path or the arithmetic route, had skipped the check (the MIR validator's InternalInvariant_Kd or no
    // destination record). A writable destination adds no record (the twins); a user route completes at its destination.
    [Theory]
    [InlineData(Pair + "var pair = Pair<i32>.init(1, 2)\npair.indexUniq(0) += nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData(Pair + "var pair = Pair<i32>.init(1, 2)\npair.index(0) -= nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData(Pair + "var pair = Pair<i32>.init(1, 2)\npair.indexUniq(0) |= nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData(Pair + "var pair = Pair<i32>.init(1, 2)\npair.indexUniq(0) = nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData(Pair + "var pair = Pair<i32>.init(1, 2)\npair.indexUniq(0) = 5", "InvalidAssignment_Kd")]
    [InlineData("var values: Array<i32> = [1, 2]\nvar view = values.sliceUniq()\nview.indexUniq(0) = 5", "InvalidAssignment_Kd")]
    [InlineData("var values: Array<i32> = [1, 2]\nvalues.indexUniq(0) = 5", "InvalidAssignment_Kd")]
    [InlineData("var values: Array<i32> = [1, 2]\nvalues.indexUniq(0) += nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("var values: Array<i32> = [1, 2]\nvalues.index(0) += nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("var names: Dictionary<i64, i32> = [:]\nnames.indexUniq(1) *= nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("let names: Dictionary<i64, string> = [:]\nnames[1] = nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("func get() -> i32 => 1\nget() += nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("let x: i32 = 1\nx += nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("let a: [2 of i32] = [1, 2]\na[0] += nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("let a: [2 of i32] = [1, 2]\na[0] = nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData(Stored + "let p = Point.init()\np.inner.x += nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("var n: i32 = 1\nlet r = n@ref\nr@follow = nope", "SharedPathAccess_Kd,UnresolvedBinding_Kd")]
    [InlineData("1 += nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData("1 = nope", "InvalidAssignment_Kd,UnresolvedBinding_Kd")]
    [InlineData(Pair + Num + "var pair = Pair<Num>.init(Num.init(), Num.init())\nlet n = Num.init()\npair.indexUniq(0) += n", "InvalidAssignment_Kd")]
    [InlineData(Pair + "var pair = Pair<i32>.init(1, 2)\npair[0] += nope", "UnresolvedBinding_Kd")]
    [InlineData("var x: i32 = 1\nx %= nope", "UnresolvedBinding_Kd")]
    [InlineData(Pair + Num + "var pair = Pair<Num>.init(Num.init(), Num.init())\nlet n = Num.init()\npair[0] += n", "")]
    [InlineData("var names: Dictionary<i64, i32> = [:]\nnames[1] += 1", "")]
    public void AnAssignmentsDestinationIsCheckedWhateverItsValue(string source, string codes)
        => Assert.Equal(codes.Split(',', StringSplitOptions.RemoveEmptyEntries), CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(source)).Select(static x => x.Code).Order(StringComparer.Ordinal));

    // SPEC 3.4.3, 10.2 (PLAN G147 (2b)): a part below an element storing a shared reference is read through one shared reference, which
    // restarts the dependency at that stored reference, so it depends on the stored reference's Origin, not on the selection.
    [Theory]
    [InlineData("ref")]
    [InlineData("uniq")]
    public void APartBelowAStoredSharedReferenceKeepsItsOrigin(string receiver)
    {
        var c = MinimalEmissionTest.Analyze(Stored + $"func f(entries: {receiver}/Dictionary<i32, ref{{origin a}}/Point>) -> ref{{a}}/Inner\n    return entries[1].inner@ref");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData(Pair + "var pair = Pair<string>.init(\"a\", \"b\")\nlet bare = pair[0]")]
    [InlineData(Pair + "var pair = Pair<i32>.init(1, 2)\nlet view = pair[0]@ref\npair[0] = 3\nrequire view == 1 else => $abort(\"x\")")]
    public void RejectsAtOwnership(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        using var output = new StringWriter();
        Assert.False(c.Generate(output));
        Assert.Empty(output.ToString());
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
    }

    // SPEC 8.6.1, 4.7.1: Indexable<isize> and Indexable<Name> are distinct conformances with their own Element, specified
    // through the bound reference; `receiver[key]` selects the conformance whose Key is the key's own Type, for reads and,
    // through UniqIndexable, for updates.
    private const string TwoKeys = """
        struct Name
            Self is Copy
            public let id: isize
            public init(id: isize) => self.id = id

        struct Table
            Self is UniqIndexable<isize>
            Self is UniqIndexable<Name>
            associate Indexable<isize>.Element is i32
            associate Indexable<Name>.Element is i64
            var small: i32
            var large: i64
            public init(small: i32, large: i64)
                self.small = small
                self.large = large
            public func index(self, key: ref/isize) -> ref{self}/i32 => self.small@ref
            public func index(self, key: ref/Name) -> ref{self}/i64 => self.large@ref
            public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/i32 => self.small@uniq
            public func indexUniq(self: uniq/Self, key: ref/Name) -> uniq{self}/i64 => self.large@uniq

        """;

    [Fact]
    public void TheKeyTypeSelectsAmongSeveralConformances()
    {
        const string Use = "var table = Table.init(3, 4)\nlet k: isize = 0\nlet n = Name.init(1)\nlet a: i32 = table[k]\nlet b: i64 = table[n]\n" +
            "table[k] = 30\ntable[n] = 40\nlet c: i32 = table[k]\nlet d: i64 = table[n]\nrequire a == 3 and b == 4 and c == 30 and d == 40 else => $abort(\"index\")\nConsole.writeLine(\"two keys\")";
        ScalarEmissionTest.EmitFixture("IndexableContractTwoKeys", TwoKeys + Use, "two keys\n");
    }

    // SPEC 8.6.1, 4.7.1: inside a generic body, a parameter with two Indexable conformances selects the one whose Key is the
    // key's own Type, and `S.(Indexable<Name>).Element` names that conformance's Element, distinct from the other one.
    private const string GenericTwoKeys =
        "func pick<S>(table: ref/S, k: isize, n: Name) -> S.(Indexable<Name>).Element\n    S is Indexable<isize>\n    S is Indexable<Name>\n" +
        "    S.(Indexable<isize>).Element is Copy\n    S.(Indexable<Name>).Element is Copy\n    let small: S.(Indexable<isize>).Element = table[k]\n    return table[n]\n";

    [Fact]
    public void TheKeyTypeSelectsAmongSeveralGenericConformances()
    {
        const string Use = "let table = Table.init(3, 4)\nlet b: i64 = pick(table@ref, 0, Name.init(1))\nrequire b == 4 else => $abort(\"pick\")\nConsole.writeLine(\"generic keys\")";
        ScalarEmissionTest.EmitFixture("IndexableContractGenericTwoKeys", TwoKeys + GenericTwoKeys + Use, "generic keys\n");
    }

    // Qualified projections, per-reference requirement candidates and reference dispatch add no warm allocation: warm
    // Binding, ownership analysis and IR writing of the generic two-key program and its concrete counterpart allocate
    // nothing. Checking whether two conformances to one Contract declaration may collide reuses its scratch map.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmGenericTwoKeyCompilationAddsNoAllocation()
    {
        const string Generic = "let table = Table.init(3, 4)\nlet n = Name.init(1)\nlet b: i64 = pick(table@ref, 0, n)\nrequire b == 4 else => $abort(\"pick\")";
        const string Concrete = "let table = Table.init(3, 4)\nlet n = Name.init(1)\nlet b: i64 = table[n]\nrequire b == 4 else => $abort(\"pick\")";
        var generic = Measure(TwoKeys + GenericTwoKeys + Generic);
        var concrete = Measure(TwoKeys + Concrete);
        Assert.Equal((0L, 0L, 0L), generic);
        Assert.Equal((0L, 0L, 0L), concrete);

        static (long Binding, long Ownership, long Generation) Measure(string source)
        {
            var c = MinimalEmissionTest.Analyze(source);
            Assert.True(c.Bind().IsComplete);
            c.Binding.CheckStartup(OutputKind.Application);
            Assert.True(c.Analyze().IsVerified);
            Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
            var success = true;
            var binding = AllocationMeasurement.Measure(() => success &= c.Bind().IsComplete);
            c.Binding.CheckStartup(OutputKind.Application);
            var ownership = AllocationMeasurement.Measure(() => success &= c.Analyze().IsVerified);
            var generation = AllocationMeasurement.Measure(() => success &= c.Generate(TextWriter.Null));
            Assert.True(success);
            return (binding, ownership, generation);
        }
    }

    // Through UniqIndexable, updates select each conformance's indexUniq by the key Type in generic code.
    [Fact]
    public void GenericUpdatesSelectAmongSeveralUniqConformances()
    {
        const string Update = "func keySlot<S>(table: uniq/S, k: isize) -> uniq{table}/S.(Indexable<isize>).Element\n    S is UniqIndexable<isize>\n    S is UniqIndexable<Name>\n    return table[k]@uniq\n" +
            "func nameSlot<S>(table: uniq/S, n: Name) -> uniq{table}/S.(Indexable<Name>).Element\n    S is UniqIndexable<isize>\n    S is UniqIndexable<Name>\n    return table[n]@uniq\n";
        const string Use = "var table = Table.init(3, 4)\nkeySlot(table@uniq, 0)@follow = 30\nnameSlot(table@uniq, Name.init(1))@follow = 40\nnameSlot(table@uniq, Name.init(1))@follow += 2\nlet k: isize = 0\nlet n = Name.init(1)\n" +
            "let a: i32 = table[k]\nlet b: i64 = table[n]\nrequire a == 30 and b == 42 else => $abort(\"update\")\nConsole.writeLine(\"generic updates\")";
        ScalarEmissionTest.EmitFixture("IndexableContractGenericUpdates", TwoKeys + Update + Use, "generic updates\n");
    }

    // The two Element projections are distinct Types in the generic body.
    [Fact]
    public void GenericElementsOfDistinctReferencesDoNotMix()
    {
        const string Mixed = "func mix<S>(table: ref/S, n: Name) -> S.(Indexable<isize>).Element\n    S is Indexable<isize>\n    S is Indexable<Name>\n" +
            "    S.(Indexable<Name>).Element is Copy\n    return table[n]\n";
        var c = MinimalEmissionTest.Analyze(TwoKeys + Mixed);
        Assert.False(c.Binding.Result.IsComplete);
    }

    // SPEC 4.7.1: an unfitted literal key could fit both keys, and a string key fits neither: one AmbiguousBinding_Kd at the index
    // (Binding.Indexers TryBindIndexer). SPEC 23.1.2 (PLAN G1141): a failed key is the index's input, so the key's own record is the one
    // record (the index's AmbiguousBinding_Kd derives from it), whether the key fails itself or through its part.
    [Theory]
    [InlineData("let table = Table.init(3, 4)\nlet a: i32 = table[0]", nameof(DiagnosticCode.AmbiguousBinding_Kd), "table[0]")]
    [InlineData("let table = Table.init(3, 4)\nlet s: string = \"x\"\nlet a: i32 = table[s]", nameof(DiagnosticCode.AmbiguousBinding_Kd), "table[s]")]
    [InlineData("let table = Table.init(3, 4)\nlet a: i32 = table[missing]", nameof(DiagnosticCode.UnresolvedBinding_Kd), "missing")]
    [InlineData("let table = Table.init(3, 4)\nlet a: i32 = table[nope.id]", nameof(DiagnosticCode.UnresolvedBinding_Kd), "nope.id")]
    public void AKeyThatSelectsNoSingleConformanceIsRejected(string use, string code, string at)
    {
        var c = MinimalEmissionTest.Analyze(TwoKeys + use);
        Assert.False(c.Binding.Result.IsComplete);
        var record = Assert.Single(DiagnosticCorpus.Check(TwoKeys + use).Diagnostics);
        Assert.Equal((code, at), (record.Code, (TwoKeys + use).Substring(record.Span!.Value.Start, record.Span.Value.Length)));
    }

    [Fact]
    public void ARequirementCallKeepsItsReferenceAcrossAnArgumentBoundAfterSelection()
    {
        // The range literal argument is bound after selection through its own synthesized call; that call once cleared the
        // enclosing requirement reference, so the generic call had no implementation mapping and generation failed.
        const string Source = "struct Keyed<K>\n    Self is Indexable<K>\n    associate Element is i32\n    var value: i32\n    public init(value: i32) => self.value = value\n" +
            "    public func index(self, key: ref/K) -> ref{self}/i32 => self.value@ref\n" +
            "func pick<S>(items: ref/S) -> ref{items}/S.Element\n    S is Indexable<Range<i32, i32>>\n    return items.index(0..2)\n" +
            "let keyed = Keyed<Range<i32, i32>>.init(7)\nrequire pick(keyed) == 7 else => $abort(\"pick\")\nConsole.writeLine(\"ok\")";
        var c = MinimalEmissionTest.Analyze(Source);
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(x => x.ToString() == "items.index(0..2)");
        Assert.NotNull(call.CallOf()!.RequirementContract);
        ScalarEmissionTest.EmitFixture("IndexableRequirementRangeArgument", Source, "ok\n");
    }

    private const string ConditionalUniq =
        "struct Box<T>\n    Self is Indexable<isize>\n    associate Element is T\n    var value: T\n    public init(value: T) => self.value = value@move\n" +
        "    public func index(self, key: ref/isize) -> ref{self}/T => self.value@ref\n\n" +
        "    Self is UniqIndexable<isize> when T is Copy\n        public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T => self.value@uniq\n\n";

    [Fact]
    public void AReadDoesNotNeedAConditionalUniqConformance()
    {
        // SPEC 4.7.1, 8.3.3: a read selects index; the refuted UniqIndexable condition of Box<string> supplies nothing and
        // is not judged at the read, while Box<i32> keeps indexUniq for its update.
        const string Use = "var names = Box<string>.init(\"a\")\nConsole.writeLine(names[0])\nvar counts = Box<i32>.init(1)\ncounts[0] = 2\nrequire counts[0] == 2 else => $abort(\"update\")\nConsole.writeLine(\"done\")";
        ScalarEmissionTest.EmitFixture("IndexableConditionalUniqRead", ConditionalUniq + Use, "a\ndone\n");
    }

    [Theory]
    [InlineData(ConditionalUniq, "Box<string> conforms to UniqIndexable only under a condition that does not hold here")]
    [InlineData("struct Box<T>\n    Self is Indexable<isize>\n    associate Element is T\n    var value: T\n    public init(value: T) => self.value = value@move\n    public func index(self, key: ref/isize) -> ref{self}/T => self.value@ref\n", "Box<string> has no UniqIndexable conformance")]
    public void AnUpdateWithoutIndexUniqExplainsTheMissingConformance(string declarations, string note)
    {
        var result = DiagnosticCorpus.Check(declarations + "public func main()\n    var names = Box<string>.init(\"a\")\n    names[0] = \"b\"\n");
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.SharedPathAccess_Kd), record.Code);
        Assert.StartsWith(note, record.Note);
    }

    // SPEC 4.7.1, 8.6.1 (PLAN G290): among several Key conformances, the Note names the UniqIndexable conformance the check selected by
    // the key, also one whose argument is a projection over the parameter or the parameter, as the closed twin does (before: on dev
    // AmbiguousBinding_Kd for both, then a false "has no UniqIndexable conformance for this key").
    [Theory]
    [InlineData("    S is HasItem\n", "Option<S.(HasItem).Item>", "M<SrcI>", "Option<i32>")]
    [InlineData("", "Option<S>", "M<string>", "Option<string>")]
    [InlineData("", "Option<i32>", "M<string>", "Option<i32>")]
    public void AKeyedUpdateWithoutIndexUniqNamesTheSelectedConformance(string premise, string key, string instance, string local)
    {
        var result = DiagnosticCorpus.Check(
            "contract HasItem\n    associate Item\nstruct SrcI\n    Self is HasItem\n    associate HasItem.Item is i32\nstruct Name\n    Self is Copy\n" +
            $"    public let id: isize\n    public init(id: isize) => self.id = id\nstruct M<S>\n{premise}    Self is Indexable<{key}>\n" +
            $"    Self is UniqIndexable<Name>\n    associate Indexable<{key}>.Element is i32\n    associate Indexable<Name>.Element is i64\n" +
            "    var small: i32\n    var large: i64\n    public init(small: i32, large: i64)\n        self.small = small\n        self.large = large\n" +
            $"    public func index(self, key: ref/{key}) -> ref{{self}}/i32 => self.small@ref\n" +
            "    public func index(self, key: ref/Name) -> ref{self}/i64 => self.large@ref\n" +
            "    public func indexUniq(self: uniq/Self, key: ref/Name) -> uniq{self}/i64 => self.large@uniq\n\n" +
            $"    Self is UniqIndexable<{key}> when S is Copy\n" +
            $"        public func indexUniq(self: uniq/Self, key: ref/{key}) -> uniq{{self}}/i32 => self.small@uniq\n" +
            $"public func main()\n    var m = {instance}.init(3, 4)\n    let k: {local} = .None\n    m[k] = 5\n");
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.SharedPathAccess_Kd), record.Code);
        Assert.StartsWith($"{instance} conforms to UniqIndexable only under a condition that does not hold here", record.Note);
    }

    // SPEC 4.7.1 step 1, 8.3.3 (PLAN G2927): an index selects its Self's Indexable conformance, so the use proves that conformance at Final,
    // its condition included, as a written requirement call's does (DECISIONS R7-M557): refuted, unproven in a generic body, and decided
    // only by a later assignment (`late`: the condition is Owned, and `b` may hold a borrow of `n`). Each row's valid twin differs in the
    // use alone. On dev 7a1e66423 every invalid row was accepted, but the refuted write, whose one record was the path's.
    [Theory]
    [InlineData("refuted, a read", "    let o = Ix.init(Nc.init())\n    let r = o[0]\n", "UnsatisfiedConstraint_Kd: let r = o[0]")]
    [InlineData("a read", "    let o = Ix.init(1)\n    let r = o[0]\n", "")]
    [InlineData("refuted, a write", "    var o = Ix.init(Nc.init())\n    o[0] = 5\n", "SharedPathAccess_Kd: o[0] = 5 | UnsatisfiedConstraint_Kd: o[0] = 5")]
    [InlineData("a write", "    var o = Ix.init(1)\n    o[0] = 5\n", "")]
    [InlineData("unproven", "    ()\nfunc g<T>(o: ref/Ix<T>) -> i32\n    return o[0]\n", "UnprovenConstraint_Kd: return o[0]")]
    [InlineData("proven", "    ()\nfunc g<T>(o: ref/Ix<T>) -> i32\n    T is Copy\n    return o[0]\n", "")]
    public void AnIndexProvesTheConditionOfTheConformanceItSelects(string form, string use, string records)
    {
        var program = "struct Nc\n    public let z: i32\n    public init() => self.z = 1\nstruct Ix<T>\n    Self is UniqIndexable<i32> when T is Copy\n" +
            "        associate Indexable<i32>.Element is i32\n    public var n: i32\n    public let v: T\n" +
            "    public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.n@ref\n" +
            "    public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{self}/i32 => self.n@uniq\n" +
            "    public init(v: T)\n        self.n = 7\n        self.v = v@move\npublic func main()\n" + use;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    [Theory]
    [InlineData("n", "UnprovenConstraint_Kd: let r = o[0]")]
    [InlineData("p", "")]
    public void AnIndexProvesAConditionDecidedByALaterAssignment(string assigned, string records)
    {
        var program = "func pick(x: ref{origin q}/i32, y: Option<ref{q}/i32>) -> ref{q}/i32\n    return match y\n        .Some(let v) => v\n        .None => x\n" +
            "struct Ix<T>\n    Self is Indexable<i32> when T is Owned\n        associate Indexable<i32>.Element is i32\n    public let n: i32\n    public let v: T\n" +
            "    public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.n@ref\n    public init(v: T)\n        self.n = 7\n        self.v = v@move\n" +
            "func k(p: ref{static}/i32, n: ref/i32) -> i32\n    var b = p\n    let t = pick(p, .Some(b))\n    let o = Ix.init(t)\n    let r = o[0]\n" +
            $"    b = {assigned}\n    return r\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines($"b = {assigned}", program, records);
    }

    // SPEC 4.7.1 step 1, 8.8.2, 10.1 (PLAN G3665): of the conformances that a Type states, one whose condition is Refuted at the receiver is none, so
    // a literal key, which has no Type to choose by, takes the one left. One that is only unproven counts. Before, the index asked no condition, and
    // each row without a record was AmbiguousBinding_Kd.
    [Theory]
    [InlineData("a read", "func f(t: ref/Table<Shelf>) -> i32 => t[0]\n", "")]
    [InlineData("a read by the other key", "func f(t: ref/Table<Person>) -> ref{t}/string => t[0]@ref\n", "")]
    [InlineData("a write", "func f(t: uniq/Table<Shelf>) -> () => t[0] = 5\n", "")]
    [InlineData("an exclusive borrow", "func f(t: uniq/Table<Person>) -> uniq{t}/string => t[0]@uniq\n", "")]
    [InlineData("an heir", "func f(t: ref/Shelves) -> i32 => t[0]\n", "")]
    [InlineData("one key for two parameters", "func f(t: ref/Keys<string, isize, isize>) -> i32 => t[0]\n", "")]
    [InlineData("refuted by a premise", "func f<R>(t: ref/Table<R>) -> i32\n    R is Counted\n    R is not Named\n    return t[0]\n", "")]
    [InlineData("both hold", "func f(t: ref/Table<Both>) -> i32 => t[0]\n", "AmbiguousBinding_Kd: func f(t: ref/Table<Both>) -> i32 => t[0]")]
    [InlineData("both hold, a write", "func f(t: uniq/Table<Both>) -> () => t[0] = 5\n", "AmbiguousBinding_Kd: func f(t: uniq/Table<Both>) -> () => t[0] = 5")]
    [InlineData("one holds, one is unproven", "func f<R>(t: ref/Table<R>) -> i32\n    R is Counted\n    return t[0]\n", "AmbiguousBinding_Kd: return t[0]")]
    [InlineData("both are unproven", "func f<R>(t: ref/Table<R>) -> i32\n    return t[0]\n", "AmbiguousBinding_Kd: return t[0]")]
    [InlineData("one is refuted, one is unproven", "func f<R>(t: ref/Table<R>) -> i32\n    R is not Named\n    return t[0]\n", "UnprovenConstraint_Kd: return t[0]")]
    [InlineData("none holds", "func f(t: ref/Table<i32>) -> string\n    return t[0]@clone\n", "NoApplicableOverload_Kd: return t[0]@clone")]
    public void AnIndexLeavesOutAConformanceWhoseConditionIsRefuted(string form, string use, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Tables + use + "public func main() => ()\n", records);

    // SPEC 4.7.1 step 3 (PLAN G3032): the index calls the member that the selected conformance maps index or indexUniq to. An overload for
    // another key implements nothing: its indexUniq need not agree with its index (`Option<ref{static}/i32>` against `{a}`), so a
    // call of it stored a borrow of a local as one of static data and the program read freed memory. In a generic body the requirement of
    // another Contract is such an overload. On dev 7a1e66423 every invalid row was accepted.
    [Theory]
    [InlineData("a shared index", "func f(o: ref/Ix) -> ()\n    let e = o[true]@ref\n", "NoApplicableOverload_Kd: let e = o[true]@ref")]
    [InlineData("a shared index of its key", "func f(o: ref/Ix) -> ()\n    let e = o[1]@ref\n", "")]
    [InlineData("the overload called by name", "func f(o: ref/Ix) -> ()\n    let e = o.index(true)\n", "")]
    [InlineData("a write", "func f(o: uniq/Ix{origin b}, n: ref{b}/i32) -> ()\n    o[true] = .Some(n)\n", "NoApplicableOverload_Kd: o[true] = .Some(n)")]
    [InlineData("a write at its key", "func f(o: uniq/Ix{origin b}, n: ref{b}/i32) -> ()\n    o[1] = 4\n", "")]
    [InlineData("an exclusive borrow", "func f(o: uniq/Ix{origin b}, n: ref{b}/i32) -> ()\n    let e = o[true]@uniq\n    e@follow = .Some(n)\n", "NoApplicableOverload_Kd: let e = o[true]@uniq")]
    [InlineData("an exclusive borrow at its key", "func f(o: uniq/Ix{origin b}, n: ref{b}/i32) -> ()\n    let e = o[1]@uniq\n    e@follow = 3\n", "")]
    [InlineData("a generic body", Generic + "    o[true] = .Some(n)\n", "NoApplicableOverload_Kd: o[true] = .Some(n)")]
    [InlineData("a generic body at its key", Generic + "    o[1] = 4\n", "")]
    [InlineData("a generic body by name", Generic + "    let e = o.indexUniq(true)\n", "")]
    public void AnIndexCallsOnlyTheMemberItsConformanceNames(string form, string use, string records)
    {
        var program = "contract Other<E>\n    func index(self: ref/Self, key: ref/bool) -> ref{self}/E\n" +
            "    func indexUniq(self: uniq/Self, key: ref/bool) -> uniq{self}/Option<ref{static}/i32>\n" +
            "struct Ix {origin a}\n    Self is UniqIndexable<i32>\n    Self is Other<Option<ref{a}/i32>>\n    associate Indexable<i32>.Element is i32\n" +
            "    public var n: i32 = 0\n    public var x: Option<ref{a}/i32> = .None\n    public var y: Option<ref{static}/i32> = .None\n    public init() => ()\n" +
            "    public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.n@ref\n" +
            "    public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{self}/i32 => self.n@uniq\n" +
            "    public func index(self: ref/Self, key: ref/bool) -> ref{self}/Option<ref{a}/i32> => self.x@ref\n" +
            "    public func indexUniq(self: uniq/Self, key: ref/bool) -> uniq{self}/Option<ref{static}/i32> => self.y@uniq\n" +
            use + "public func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 4.7.1 steps 1 and 3 (PLAN G3032): the key fits exactly one conformance of an abstract Self too, several being an ambiguity, and
    // indexUniq is of that one. Ranked by SPEC 10.4, `k@ref` selected index of Indexable<ref/i32> and fitted indexUniq of UniqIndexable<i32>,
    // so one conformance typed the element that the other lent. On dev ba6f3a4d3 each row that two fit was accepted, but the literal's,
    // and the read that Indexable alone fits was refused, since no indexUniq fitted its key.
    [Theory]
    [InlineData("a write that two fit", Fits + "    o[k@ref] = .Some(n)\n", "AmbiguousBinding_Kd: o[k@ref] = .Some(n)")]
    [InlineData("an exclusive borrow that two fit", Fits + "    let e = o[k@ref]@uniq\n", "AmbiguousBinding_Kd: let e = o[k@ref]@uniq")]
    [InlineData("a read that two fit", Fits + "    let e = o[k@ref]@ref\n", "AmbiguousBinding_Kd: let e = o[k@ref]@ref")]
    [InlineData("a write that one fits", Fits + "    o[0] = .None\n", "")]
    [InlineData("a literal that two fit", Numbers + "    o[0] = 7\n", "AmbiguousBinding_Kd: o[0] = 7")]
    [InlineData("a typed literal", Numbers + "    o[0@i64] = 7\n", "")]
    [InlineData("a read that Indexable alone fits", Beside + "    let e = o[0]\n", "")]
    [InlineData("a write that Indexable alone fits", Beside + "    o[0] = 7\n", "SharedPathAccess_Kd: o[0] = 7")]
    [InlineData("a write that UniqIndexable fits", Beside + "    o[true] = 7\n", "")]
    public void AnAbstractSelfIndexesThroughOneConformance(string form, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, source + "public func main() => ()\n", records);

    // SPEC 4.7.1 (PLAN G3032): the element's stored Type is the conformance's Element, whichever call the use selects. `index` may return a
    // finer Type (8.6.3), here `{static}` for `{a}`, which indexUniq does not lend: read at index's own result, an element that
    // indexUniq lent left as static data. The written call keeps its own result. On dev 7a1e66423 every invalid row was accepted, and the
    // write refused.
    [Theory]
    [InlineData("an exclusive borrow", Finer + "func get(o: uniq/Ix) -> Option<ref{static}/i32>\n    let e = o[0]@uniq\n    return e@follow\n", "UnprovenOriginRelation_Kd: return e@follow")]
    [InlineData("an exclusive borrow, at Element", Finer + "func get(o: uniq/Ix{origin b}) -> Option<ref{b}/i32>\n    let e = o[0]@uniq\n    return e@follow\n", "")]
    [InlineData("a Subject", Finer + "func get(o: uniq/Ix) -> Option<ref{static}/i32>\n    match o[0]@uniq\n        .Some(let r) => return .Some(r@follow)\n        .None => return .None\n", "UnprovenOriginRelation_Kd: .Some(let r) => return .Some(r@follow)")]
    [InlineData("a Subject, at Element", Finer + "func get(o: uniq/Ix{origin b}) -> Option<ref{b}/i32>\n    match o[0]@uniq\n        .Some(let r) => return .Some(r@follow)\n        .None => return .None\n", "")]
    [InlineData("an argument", Finer + Taken + "func get(o: uniq/Ix) -> Option<ref{static}/i32>\n    return take(o[0]@uniq)\n", "UnprovenOriginRelation_Kd: return take(o[0]@uniq)")]
    [InlineData("an argument, at Element", Finer + Taken + "func get(o: uniq/Ix{origin b}) -> Option<ref{b}/i32>\n    return take(o[0]@uniq)\n", "")]
    [InlineData("a bare read", Finer + "func get(o: ref/Ix) -> Option<ref{static}/i32>\n    return o[0]\n", "UnprovenOriginRelation_Kd: return o[0]")]
    [InlineData("a bare read, at Element", Finer + "func get(o: ref/Ix{origin b}) -> Option<ref{b}/i32>\n    return o[0]\n", "")]
    [InlineData("the written call", Finer + "func get(o: ref/Ix) -> Option<ref{static}/i32>\n    return o.index(0)@follow\n", "")]
    [InlineData("a write", Finer + "func get(o: uniq/Ix{origin b}, n: ref{b}/i32) -> ()\n    o[0] = .Some(n)\n", "")]
    public void AnElementHasTheTypeTheConformanceBinds(string form, string source, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, source + "public func main() => ()\n", records);

    // SPEC 4.7.1 step 1, 8.6.1, 15.6.1 (PLAN G3032): the comparison of 8.6.3 proves that a member gives the element its conformance states only
    // for a key that fits Key and where Key and Element are well formed at this Self, so the index owes both, whatever the member's own
    // signature allows: a wider key, or a finer result. Each row is refused as it stands and valid with its premise. On 7ed66fb8c every row
    // was accepted without it, and an element that its member lends for less left as static data; 3ed9c136a asked nothing of a key that takes
    // its position's Type. Dev ba6f3a4d3 accepted the rows whose Element holds no Origin.
    [Theory]
    [InlineData("a wider key", Pick + "func get(s: ref/Pick, k: ref{origin y}/ref{origin z}/i32) -> ref{static}/i32", "y outlives static", "return s[k@ref]")]
    [InlineData("a wider key, in a `when` block", PickWhen + "func get(s: ref/Pick<i32>, k: ref{origin y}/ref{origin z}/i32) -> ref{static}/i32", "y outlives static", "return s[k@ref]")]
    [InlineData("a key that takes its position's Type", No + Pick + "func get(s: ref/Pick, k: ref{origin y}/ref{origin z}/i32) -> ref{static}/i32", "y outlives static", "return s[if yes() => k@ref else => no()]")]
    [InlineData("a write, by a key that takes its position's Type", No + Wide + "func get(s: uniq/Ix, k: ref{origin z}/i32) -> ()", "z outlives static", "s[if yes() => k@ref else => no()] = 1")]
    [InlineData("a literal key", WidePair + "func get(s: ref/Px, k: ref{origin z}/i32) -> i32", "z outlives static", "return s[(3, k)]")]
    [InlineData("an Element of a `when` block", Held + WhenElement + "func get(s: ref/W<J{origin j}>{origin w}) -> ref{static}/i32\n    j outlives w\n    w outlives j", "w outlives static", "return s[0].1")]
    [InlineData("an Element of a Contract", RefinedElement + Held + "    Self is RI<T>\n    " + HeldIndex + "func get(s: ref/W<J{origin j}>{origin w}) -> ref{static}/i32\n    j outlives w\n    w outlives j", "w outlives static", "return s[0].1")]
    [InlineData("an Element that a premise of the body states", StatedByCaller + "func get<S>(s: ref/S, r: ref{origin u}/i32) -> ref{static}/i32\n    S is W<J{u}>{u}", "S is Indexable<i32>", "return s[0].1")]
    [InlineData("a Key", Held + StaticKey + "func get(s: ref/W<J{origin j}>{origin w}, k: ref{static}/J) -> ref{static}/i32\n    j outlives w\n    w outlives j", "w outlives static", "return s[k@ref]")]
    [InlineData("a read", Wide + "func get(s: uniq/Ix, k: ref{origin z}/i32) -> i32", "z outlives static", "return s[k@ref]")]
    [InlineData("a match", Wide + "func get(s: uniq/Ix, k: ref{origin z}/i32) -> i32", "z outlives static", "return match s[k@ref]\n        0 => 0\n        _ => 1")]
    [InlineData("a write", Wide + "func get(s: uniq/Ix, k: ref{origin z}/i32) -> ()", "z outlives static", "s[k@ref] = 1")]
    [InlineData("a compound assignment", Wide + "func get(s: uniq/Ix, k: ref{origin z}/i32) -> ()", "z outlives static", "s[k@ref] += 1")]
    [InlineData("an exclusive borrow", Wide + "func get(s: uniq/Ix, k: ref{origin z}/i32) -> i32", "z outlives static", "return s[k@ref]@uniq@follow")]
    [InlineData("an inherited conformance", "open " + Wide + "struct Dx: Ix\n    public init(): base() => ()\nfunc get(s: ref/Dx, k: ref{origin z}/i32) -> i32", "z outlives static", "return s[k@ref]")]
    public void AnIndexOwesWhatItsConformanceStates(string form, string source, string premise, string use)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, $"{source}\n    {use}\npublic func main() => ()\n", $"UnprovenOriginRelation_Kd: {use.Split('\n')[0]}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}, proven", $"{source}\n    {premise}\n    {use}\npublic func main() => ()\n", string.Empty);
    }

    // The same where nothing is owed: the key's fit is one by variance, so a key of Key's own Origin and, in a body, one that lives shorter
    // than the value fit. A written call owes its member's signature alone (15.6.4).
    [Theory]
    [InlineData("a key at Key's Origin", Lookup + "func get(s: ref/Names{origin n}, k: ref{n}/string) -> i32 => s[k@ref]\npublic func main() => ()\n")]
    [InlineData("a shorter key in a body", Lookup + "public func main()\n    let t = \"x\"\n    let s = Names.init(t@ref)\n    do\n        let u = \"y\"\n        let k = u@ref\n        Console.writeLine(\"\\(s[k@ref])\")\n    Console.writeLine(\"\\(s.first@follow)\")\n")]
    [InlineData("a key that diverges", No + Pick + "func get(s: ref/Pick) -> ref{static}/i32 => s[no()]\npublic func main() => ()\n")]
    [InlineData("a literal key with an erased part", "struct Fx\n    Self is Indexable<(i32, () -> i32)>\n    associate Indexable<(i32, () -> i32)>.Element is i32\n    public let n: i32 = 7\n    public init() => ()\n    public func index(self: ref/Self, key: ref/(i32, () -> i32)) -> ref{self}/i32 => self.n@ref\nfunc three() -> i32 => 3\nfunc get(s: ref/Fx) -> i32 => s[(3, three)]\npublic func main() => ()\n")]
    [InlineData("the written call", Pick + "func get(s: ref/Pick, k: ref{origin y}/ref{origin z}/i32) -> ref{z}/i32 => s.index(k@ref)@follow\npublic func main() => ()\n")]
    public void AnIndexWhoseKeyFitsOwesNothing(string form, string source)
        => CompilationTestHelper.AssertRecordsAtLines(form, source, string.Empty);

    // SPEC 4.7.1, 13.3.4, 15.6.4 step 1 (PLAN G3060): an index is solved as the call that it is, so a key that lives shorter than the Origins of the
    // receiver's Type fits, and shortens the element's where that has them. The second program of each row still asks what no such call may give:
    // the longer Origin, a write for a key that the value keeps, or a value that the receiver's own Type does not take.
    [Theory]
    [InlineData("a read, and a write by a key that the value keeps", Keeper, "func use(s: ref/Names, k: ref/string) -> i32 => s[k@ref]", "func use(s: uniq/Names, k: ref/string) => s[k@ref] = 5", "UnprovenOriginRelation_Kd")]
    [InlineData("a read and a borrow of a value that may be written", Keeper, "func use(s: uniq/Names, k: ref/string) -> i32 => s[k@ref]", "func use(s: uniq/Names, k: ref/string) -> i32 => s[k@ref]@uniq@follow", "UnprovenOriginRelation_Kd")]
    [InlineData("the element has the Origin that the key shortens", WordTable, "func use(s: ref/Words, k: ref/string) -> ref{s.a and k}/string => s[k@ref]", "func use(s: ref/Words, k: ref/string) -> ref{s.a}/string => s[k@ref]", "UnprovenOriginRelation_Kd")]
    [InlineData("a value, written by a key that the writer takes wider", WordTable, "func use(s: uniq/Words, k: ref{s.a}/string, v: ref{s.a}/string) => s[k@ref] = v", "func use(s: uniq/Words, k: ref/string) => s[k@ref] = k", "UnprovenOriginRelation_Kd")]
    [InlineData("an index that gives its key back", EchoTable, "func use(s: ref/Echo, k: ref/ref/i32) -> ref{s.a and k}/i32 => s[k@ref]", "func use(s: ref/Echo, k: ref/ref/i32) -> ref{s.a}/i32 => s[k@ref]", "UnprovenOriginRelation_Kd")]
    [InlineData("an index that an heir inherits", Heirs, "func use(s: ref/Heir, k: ref/i32) -> ref{s.b and k}/i32 => s[k@ref]", "func use(s: ref/Heir, k: ref{static}/i32) -> ref{static}/i32 => s[k@ref]", "UnprovenOriginRelation_Kd")]
    [InlineData("a Dictionary", "", "func use(d: uniq/Dictionary<ref/string, i32>, k: ref/string) -> i32 => d[k@ref]", "func use(d: uniq/Dictionary<ref/string, i32>, k: ref/string) => d[k@ref] = 5", "UnprovenOriginRelation_Kd")]
    [InlineData("a Dictionary's own value", "", "func use {origin a} (d: ref/Dictionary<ref{a}/string, ref{a}/string>, k: ref/string) -> ref{a}/string => d[k@ref]", "func use {origin a} (d: uniq/Dictionary<ref{a}/string, ref{a}/string>, k: ref{a}/string, v: ref/string) => d[k@ref] = v", "UnprovenOriginRelation_Kd")]
    [InlineData("a conformance in a `when` block", CopyCache, "func use(s: ref/Cache<ref/string, i32>, k: ref/string) -> i32 => s[k@ref]", "func use(s: uniq/Cache<ref/string, i32>, k: ref/string) => s[k@ref] = 5", "UnprovenOriginRelation_Kd")]
    [InlineData("an index behind a path", Sheets, "func use(s: ref/Sheet, k: ref/string) -> i32 => s.grid[Spot.init(k, 2)@ref].column", "func use(s: ref/Sheet, k: ref/string) -> ref{s.a}/string => s.grid[Spot.init(k, 2)@ref].row", "UnprovenOriginRelation_Kd")]
    [InlineData("a contravariant Origin does not open", Lasting + Hooks, "func use(h: uniq/Hooks, k: ref{static}/i32) => h[k@ref] = plain", "func use(h: uniq/Hooks, k: ref{static}/i32) => h[k@ref] = same", "UnprovenOriginContract_Kd")]
    [InlineData("one Origin at a covariant and a contravariant position", Lasting + Desk, "func use {origin a} (d: ref/Desk<ref{a}/i32, (ref{a}/i32) -> ref{static}/i32>, k: ref/i32, x: ref{a}/i32) -> ref{static}/i32 => (d[k@ref])(x)", "func use {origin a} (d: uniq/Desk<ref{a}/i32, (ref{a}/i32) -> ref{static}/i32>, k: ref{static}/i32) => d[k@ref] = same", "UnprovenOriginContract_Kd")]
    [InlineData("what the key owes by itself, whatever the use selects", Visits, "func use(t: uniq/Tally<i32>, b: uniq/Book, k: ref{b.a}/i32) => t[b.note(k)] = 5", "func use(t: uniq/Tally<i32>, b: uniq/Book, k: ref/i32) => t[b.note(k)] = 5", "UnprovenOriginRelation_Kd")]
    [InlineData("the same of a key that waits for its parameter's Type", Visits, "func use(t: uniq/Tally<Option<i32>>, b: uniq/Book, k: ref{b.a}/i32) => t[made(b, k)] = 5", "func use(t: uniq/Tally<Option<i32>>, b: uniq/Book, k: ref/i32) => t[made(b, k)] = 5", "UnprovenOriginRelation_Kd")]
    public void AnIndexOpensItsReceiversOrigins(string form, string types, string valid, string invalid, string code)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, $"{types}{valid}\npublic func main() => ()\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{form}, refused", $"{types}{invalid}\npublic func main() => ()\n", $"{code}: {invalid}");
    }

    // SPEC 4.7.1, 15.6.3: the place that indexUniq lends depends on the receiver, also where index gives a place of a longer Origin.
    [Theory]
    [InlineData("while the receiver stands", "        p@follow = 9\n", "")]
    [InlineData("past the receiver", "    p@follow = 9\n", "ComparisonLoanConflict_Kd: var s = Tab.init(k)")]
    public void AnExclusiveElementDependsOnItsReceiver(string form, string use, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Reader + "func use(k: ref/i32)\n    var m = 4\n    var p = m@uniq\n    do\n        var s = Tab.init(k)\n        p = s[k@ref]@uniq\n" + use + "public func main() => ()\n", records);

    // The native twins of the rows that write, and of a read by a key of a moment ago.
    [Fact]
    public void AnIndexAtItsOpenedReceiverRuns()
    {
        const string Contravariant = """
            func set(h: uniq/Hooks, k: ref{static}/i32) => h[k@ref] = plain
            func ask {origin a} (h: ref/Hooks{a}, x: ref{a}/i32) -> ref{static}/i32 => h.f(x)
            var kept: ref{static}/i32 = Words.one@ref
            do
                let v: Array<i32> = [5, 6, 7]
                var h = Hooks.init(plain)
                set(h@uniq, Words.one@ref)
                kept = ask(h@ref, v[0]@ref)
            let w: Array<i32> = [8, 9, 10]
            Console.writeLine("\(kept@follow) \(w[0])")
            """;
        const string KeyCall = """
            func put(t: uniq/Tally<i32>, b: uniq/Book, k: ref{b.a}/i32) => t[b.note(k)] = 5
            let one = 1
            let two = 2
            var t = Tally<i32>.init()
            var b = Book.init(one@ref)
            put(t@uniq, b@uniq, two@ref)
            Console.writeLine("\(b.last@follow) \(t.n)")
            """;
        const string Mixed = """
            func use {origin a} (d: ref/Desk<ref{a}/i32, (ref{a}/i32) -> ref{static}/i32>, k: ref/i32, x: ref{a}/i32) -> ref{static}/i32 => (d[k@ref])(x)
            let f: (ref{static}/i32) -> ref{static}/i32 = same
            let d = Desk.init(Words.one@ref, f@move)
            do
                let v: Array<i32> = [5, 6, 7]
                Console.writeLine("\(use(d@ref, v[0]@ref, Words.one@ref)@follow)")
            """;
        const string OverDictionary = """
            func score(d: ref/Dictionary<ref/string, i32>, k: ref/string) -> i32 => d[k@ref]
            func note {origin a} (d: ref/Dictionary<ref{a}/string, ref{a}/string>, k: ref/string) -> ref{a}/string => d[k@ref]
            let t = "anna"
            let w = "likes tea"
            var scores: Dictionary<ref/string, i32> = [:]
            var notes: Dictionary<ref/string, ref/string> = [:]
            _ = scores.tryInsert(t@ref, 7)
            _ = notes.tryInsert(t@ref, w@ref)
            var kept = t@ref
            do
                let u = "anna"
                let k = u@ref
                Console.writeLine("\(score(scores@ref, k))")
                kept = note(notes@ref, k)
            Console.writeLine("\(kept@follow)")
            """;
        ScalarEmissionTest.EmitFixture("IndexOpenedContravariant", Lasting + Hooks + Contravariant, "1 8\n");
        ScalarEmissionTest.EmitFixture("IndexOpenedKeyCall", Visits + KeyCall, "2 5\n");
        ScalarEmissionTest.EmitFixture("IndexOpenedMixed", Lasting + Desk + Mixed, "1\n");
        ScalarEmissionTest.EmitFixture("IndexOpenedDictionary", OverDictionary, "7\nlikes tea\n");
    }

    // SPEC 4.7.1 step 3, 15.6.3 (PLAN G3041): an element's outer Origin is that of the reference which the member selected by its use returns, of both where
    // a use by case may select either. The second program of each row asks the other member's.
    [Theory]
    [InlineData("a borrow", Reader, "func use(s: uniq/Tab, k: ref{s.a}/i32) -> uniq{s}/i32 => s[k@ref]@uniq", "func use(s: uniq/Tab, k: ref{s.a}/i32) -> uniq{s.a}/i32 => s[k@ref]@uniq")]
    [InlineData("a shared borrow", Reader, "func use(s: uniq/Tab, k: ref{s.a}/i32) -> ref{s.a}/i32 => s[k@ref]@ref", "func use(s: uniq/Tab, k: ref{s.a}/i32) -> ref{static}/i32 => s[k@ref]@ref")]
    [InlineData("a call's argument", Reader + "func id(e: uniq/i32) -> uniq{e}/i32 => e\n", "func use(s: uniq/Tab, k: ref{s.a}/i32) -> uniq{s}/i32 => id(s[k@ref]@uniq)", "func use(s: uniq/Tab, k: ref{s.a}/i32) -> uniq{s.a}/i32 => id(s[k@ref]@uniq)")]
    [InlineData("a place that outlives the receiver", Lender, "func use(s: uniq/Loan) -> uniq{s.a}/i32 => s[0]@uniq", "func use(s: uniq/Loan) -> ref{s.a}/i32 => s[0]@ref")]
    [InlineData("read through layers that the element stores", ShownLeaf, "func use(s: uniq/Case) -> ref{s.a}/i32 => s[0].next.value@ref", "func use(s: uniq/Case) -> ref{static}/i32 => s[0].next.value@ref")]
    [InlineData("written through them", ShownLeaf, "func use(s: uniq/Case) -> uniq{s}/i32 => s[0].next.value@uniq", "func use(s: uniq/Case) -> uniq{s.a}/i32 => s[0].next.value@uniq")]
    public void AnElementDependsOnTheMemberThatLendsIt(string form, string types, string valid, string invalid)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, $"{types}{valid}\npublic func main() => ()\n", string.Empty);
        CompilationTestHelper.AssertRecordsAtLines($"{form}, refused", $"{types}{invalid}\npublic func main() => ()\n", $"UnprovenOriginRelation_Kd: {invalid}");
    }

    // The same by case, and by a key whose Origin the receiver's has to open for (PLAN G3060): the place is of the receiver in the exclusive case.
    [Theory]
    [InlineData("while the receiver stands", "        _ = p@move\n", "")]
    [InlineData("past the receiver", "    _ = p@move\n", "ComparisonLoanConflict_Kd: var s = Tab.init(k)")]
    public void AnElementLentByCaseDependsOnItsReceiver(string form, string use, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Reader + "func use<m/U>(k: ref/i32, w: m/U) -> ()\n    m is ref or uniq\n    var n = 4\n    var p = n@m\n    do\n        var s = Tab.init(k)\n        p = s[k@ref]@m\n" + use + "public func main() => ()\n", records);

    // SPEC 8.14, 15.6.3: a take by case of an element whose Origins index's call opened is, in the uniq case, a Reborrow within the table's own Loan.
    [Theory]
    [InlineData("for as long as the table is lent", "d", "")]
    [InlineData("for as long as the number lives", "v", "UnprovenOriginRelation_Kd: return d[1]")]
    public void ATakeByCaseOfAnOpenedElementDependsOnItsTable(string form, string origin, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, $"func give<s/U>(d: uniq/Dictionary<i32, s{{origin v}}/i32>, z: s/U) -> s{{{origin}}}/i32\n    s is ref or uniq\n    return d[1]\npublic func main() => ()\n", records);

    // The native twins: a place given out of a table made in the call, and one for as long as the table is lent.
    [Fact]
    public void AnElementIsLentAsLongAsItsMemberSays()
    {
        const string Source = """
            func take(place: uniq/i32) -> uniq{place}/i32
                var s = Loan.init(place)
                return s[0]@uniq
            func lend(s: uniq/Tab, k: ref{s.a}/i32) -> uniq{s}/i32 => s[k@ref]@uniq
            let one = 1
            let k = one@ref
            var n = 4
            take(n@uniq)@follow = 9
            var t = Tab.init(k)
            lend(t@uniq, k)@follow = 8
            Console.writeLine("\(n) \(t.items[0]) \(t[k@ref])")
            """;
        ScalarEmissionTest.EmitFixture("IndexExclusiveElementOrigin", Reader + Lender + Source, "9 8 1\n");
    }

    // The native twins of the two leaks: each member called at its own key, and an element that indexUniq lends read while its storage lives.
    [Fact]
    public void AnIndexReadsTheElementItsConformanceLends()
    {
        const string Member = Overloaded + "func fill(o: uniq/Ix{origin b}, n: ref{b}/i32)\n    o.indexUniq(true)@follow = .Some(n)\n    o[1] = 4\n" +
            "let v: Array<i32> = [5, 6]\nvar o = Ix.init()\nfill(o@uniq, v[0]@ref)\nrequire o[1] == 4 else => $abort(\"index\")\n" + Shown;
        const string Element = Finer + "func get(o: uniq/Ix) -> i32\n    let e = o[0]@uniq\n    return match e@follow\n        .Some(let r) => r@follow\n        .None => 0\n" +
            "let v: Array<i32> = [5, 6]\nvar o = Ix.init()\no.x = .Some(v[0]@ref)\nrequire get(o@uniq) == 5 else => $abort(\"element\")\n" + Shown;
        ScalarEmissionTest.EmitFixture("IndexConformanceMember", Member, "5\n");
        ScalarEmissionTest.EmitFixture("IndexConformanceElement", Element, "5\n");
    }

    // SPEC 8.5.5, 4.7.1: the reference results of index and indexUniq are evidence for Element like any function result; a written call
    // returns the reference itself, and only the index expression follows it.
    [Fact]
    public void IndexResultsInferTheElementAndWrittenCallsReturnTheReference()
    {
        const string Source = """
            struct Cells
                Self is UniqIndexable<isize>
                var first: i32
                var second: i32
                public init(first: i32, second: i32)
                    self.first = first
                    self.second = second
                public func index(self, key: ref/isize) -> ref{self}/i32
                    if key == 0 => return self.first@ref
                    return self.second@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/i32
                    if key == 0 => return self.first@uniq
                    return self.second@uniq
            func head<S>(items: ref/S) -> S.Element
                S is Indexable<isize>
                S.Element is Copy
                return items[0]
            var cells = Cells.init(1, 2)
            cells[1] += 40
            let lent: ref/i32 = cells.index(1)
            require lent == 42 else => $abort("lent")
            cells.indexUniq(0)@follow = 7
            require head(cells) == 7 else => $abort("head")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexableInferredElement", Source, "ok\n");
    }

    [Fact]
    public void BoundContractReferencesKeepDistinctIdentities()
    {
        var c = MinimalEmissionTest.Analyze(Pair + "var pair = Pair<i32>.init(1, 2)\nrequire pair[0] == 1 else => $abort(\"x\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var uniqIndexable = c.Library.GetSymbol(KimiDeclarationId.UniqIndexable)!;
        Assert.Contains(uniqIndexable.Contract!.Ancestors, x => ReferenceEquals(x.Declaration, c.Library.GetSymbol(KimiDeclarationId.Indexable)!.Declaration) && !ReferenceEquals(x, c.Library.GetSymbol(KimiDeclarationId.Indexable)));
    }

    // R7 plan Z23 (SPEC 8.14, 8.15.2, 4.7.1 step 3, 4.7.4, 7.2.3): a standing bare take of a pair-layer element selects index in the
    // views where it Copies and indexUniq where it Reborrows, through a case branch (MirTerminatorKind.CaseSwitch); each s=ref program
    // ran indexUniq on dev 5dd6543e6 (aborted or printed indexUniq), each control keeps its indexUniq calls.
    // a1: `let x = v[0]`, s=ref, index only.
    [Fact]
    public void ASelectionByCaseLetRef()
    {
        const string Source = """
            func f<s/T>(v: uniq/Two<s/T>) -> ()
                s is ref or uniq
                let x = v[0]
                _ = x
            var n: i32 = 1
            var two = Two.init(n@ref)
            f(two@uniq)
            require two.uniqCalls == 0 else => $abort("indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseLetRef", Counting + Source, "ok\n");
    }

    // a4: a1's s=uniq instance, indexUniq once.
    [Fact]
    public void ASelectionByCaseLetUniq()
    {
        const string Source = """
            func f<s/T>(v: uniq/Two<s/T>) -> ()
                s is ref or uniq
                let x = v[0]
                _ = x
            var n: i32 = 1
            var two = Two.init(n@uniq)
            f(two@uniq)
            require two.uniqCalls == 1 else => $abort("no indexUniq")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseLetUniq", Counting + Source, "ok\n");
    }

    // n5: `w[0][0]`, s=ref, index at both levels.
    [Fact]
    public void ASelectionByCaseNestedRef()
    {
        const string Source = """
            func f<s/T>(w: uniq/Two<Two<s/T>>) -> ()
                s is ref or uniq
                let x = w[0][0]
                _ = x
            var n: i32 = 1
            var two = Two.init(Two.init(n@ref))
            f(two@uniq)
            require two.uniqCalls == 0 else => $abort("outer indexUniq ran")
            require two.first.uniqCalls == 0 else => $abort("inner indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseNestedRef", CountingFirst + Source, "ok\n");
    }

    // m3: a Closure body's bare take through a capture, s=ref.
    [Fact]
    public void ASelectionByCaseCaptureRef()
    {
        const string Source = """
            func f<s/T>(v: uniq/Two<s/T>) -> ()
                s is ref or uniq
                var h = func [v] () -> ()
                    let x = v[0]
                    _ = x
                h()
            var n: i32 = 1
            var two = Two.init(n@ref)
            f(two@uniq)
            require two.uniqCalls == 0 else => $abort("indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseCaptureRef", Counting + Source, "ok\n");
    }

    // m6: two takes of two binders in one Tuple, (ref, ref).
    [Fact]
    public void ASelectionByCaseTwoDeciders()
    {
        const string Source = """
            func f<s/T, r/U>(v: uniq/Two<s/T>, w: uniq/Two<r/U>) -> ()
                s is ref or uniq
                r is ref or uniq
                let t = (v[0], w[0])
                _ = t@move
            var n: i32 = 1
            var m: i32 = 2
            var a = Two.init(n@ref)
            var b = Two.init(m@ref)
            f(a@uniq, b@uniq)
            require a.uniqCalls == 0 else => $abort("a indexUniq ran")
            require b.uniqCalls == 0 else => $abort("b indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseTwoDeciders", Counting + Source, "ok\n");
    }

    // r1: the key's take of another binder owns its frame, (ref, ref).
    [Fact]
    public void ASelectionByCaseKeyOtherDecider()
    {
        const string Source = """
            func pick<X>(value: X) -> isize => 0
            func f<s/T, r/U>(w: uniq/Two<Two<s/T>>, u: uniq/Two<r/U>) -> ()
                s is ref or uniq
                r is ref or uniq
                let x = w[0][pick(u[0])]
                _ = x
            var n: i32 = 1
            var m: i32 = 2
            var w = Two.init(Two.init(n@ref))
            var u = Two.init(m@ref)
            f(w@uniq, u@uniq)
            require w.uniqCalls == 0 else => $abort("outer")
            require w.first.uniqCalls == 0 else => $abort("inner")
            require u.uniqCalls == 0 else => $abort("key")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseKeyOtherDecider", CountingFirst + Source, "ok\n");
    }

    // r1m: r1 at (uniq, ref).
    [Fact]
    public void ASelectionByCaseKeyOtherDeciderMixed()
    {
        const string Source = """
            func pick<X>(value: X) -> isize => 0
            func f<s/T, r/U>(w: uniq/Two<Two<s/T>>, u: uniq/Two<r/U>) -> ()
                s is ref or uniq
                r is ref or uniq
                let x = w[0][pick(u[0])]
                _ = x
            var n: i32 = 1
            var m: i32 = 2
            var w = Two.init(Two.init(n@uniq))
            var u = Two.init(m@ref)
            f(w@uniq, u@uniq)
            require w.uniqCalls == 1 else => $abort("outer")
            require w.first.uniqCalls == 1 else => $abort("inner")
            require u.uniqCalls == 0 else => $abort("key")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseKeyOtherDeciderMixed", CountingFirst + Source, "ok\n");
    }

    // r2: the key's take of the same decision takes the side, s=ref.
    [Fact]
    public void ASelectionByCaseKeySameDecider()
    {
        const string Source = """
            func pick<X>(value: X) -> isize => 0
            func f<s/T>(w: uniq/Two<Two<s/T>>, u: uniq/Two<s/T>) -> ()
                s is ref or uniq
                let x = w[0][pick(u[0])]
                _ = x
            var n: i32 = 1
            var m: i32 = 2
            var w = Two.init(Two.init(n@ref))
            var u = Two.init(m@ref)
            f(w@uniq, u@uniq)
            require w.uniqCalls == 0 else => $abort("outer")
            require w.first.uniqCalls == 0 else => $abort("inner")
            require u.uniqCalls == 0 else => $abort("key")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseKeySameDecider", CountingFirst + Source, "ok\n");
    }

    // k1: a capture entry's take in the outer key opens nothing, s=ref.
    [Fact]
    public void ASelectionByCaseCaptureInKey()
    {
        const string Source = """
            func pick<X>(value: X) -> isize => 0
            func f<s/T>(w: uniq/Two<Two<s/T>>, p: s/T) -> ()
                s is ref or uniq
                let x = w[0][pick(func [p] () -> isize => pick(p))]
                _ = x
            var n: i32 = 1
            var m: i32 = 2
            var w = Two.init(Two.init(n@ref))
            f(w@uniq, m@ref)
            require w.uniqCalls == 0 else => $abort("outer")
            require w.first.uniqCalls == 0 else => $abort("inner")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseCaptureInKey", CountingFirst + Source, "ok\n");
    }

    // d2: a default's copy decided by its case-free decider, ref.
    [Fact]
    public void ASelectionByCaseDefaultRef()
    {
        const string Source = """
            struct Two<T>
                Self is UniqIndexable<isize>
                associate Element is T
                var first: T
                public init(first: T) => self.first = first@move
                public func index(self, key: ref/isize) -> ref{self}/T => self.first@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T
                    Console.writeLine("indexUniq")
                    return self.first@uniq
            func pick<X>(value: X) -> isize => 0
            func g<s/T>(v: s/T, k: isize = pick(Two.init(5@s)[0])) -> isize
                s is ref or uniq
                return k
            var n: i32 = 1
            _ = g(n@ref)
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseDefaultRef", Source, "ok\n");
    }

    // d2u: d2 at uniq.
    [Fact]
    public void ASelectionByCaseDefaultUniq()
    {
        const string Source = """
            struct Two<T>
                Self is UniqIndexable<isize>
                associate Element is T
                var first: T
                public init(first: T) => self.first = first@move
                public func index(self, key: ref/isize) -> ref{self}/T => self.first@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T
                    Console.writeLine("indexUniq")
                    return self.first@uniq
            func pick<X>(value: X) -> isize => 0
            func g<s/T>(v: s/T, k: isize = pick(Two.init(5@s)[0])) -> isize
                s is ref or uniq
                return k
            var n: i32 = 1
            _ = g(n@uniq)
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseDefaultUniq", Source, "indexUniq\nok\n");
    }

    // d2g: d2's copy in a generic caller, r=ref.
    [Fact]
    public void ASelectionByCaseDefaultGeneric()
    {
        const string Source = """
            struct Two<T>
                Self is UniqIndexable<isize>
                associate Element is T
                var first: T
                public init(first: T) => self.first = first@move
                public func index(self, key: ref/isize) -> ref{self}/T => self.first@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T
                    Console.writeLine("indexUniq")
                    return self.first@uniq
            func pick<X>(value: X) -> isize => 0
            func g<s/T>(v: s/T, k: isize = pick(Two.init(5@s)[0])) -> isize
                s is ref or uniq
                return k
            func h<r/U>(v: r/U) -> isize
                r is ref or uniq
                return g(v)
            var n: i32 = 1
            _ = h(n@ref)
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseDefaultGeneric", Source, "ok\n");
    }

    // d3: d2's copy on each side of an open frame, s=ref.
    [Fact]
    public void ASelectionByCaseDefaultOpenSide()
    {
        const string Source = """
            struct Loud<T>
                Self is UniqIndexable<isize>
                associate Element is T
                var first: T
                public init(first: T) => self.first = first@move
                public func index(self, key: ref/isize) -> ref{self}/T => self.first@ref
                public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/T
                    Console.writeLine("loudUniq")
                    return self.first@uniq
            func pick<X>(value: X) -> isize => 0
            func g<s/T>(v: s/T, k: isize = pick(Loud.init(5@s)[0])) -> isize
                s is ref or uniq
                return k
            func f<s/T>(w: uniq/Two<Two<s/T>>, q: s/T) -> ()
                s is ref or uniq
                let x = w[0][g(q)]
                _ = x
            var n: i32 = 1
            var m: i32 = 2
            var w = Two.init(Two.init(n@ref))
            f(w@uniq, m@ref)
            require w.uniqCalls == 0 else => $abort("outer")
            require w.first.uniqCalls == 0 else => $abort("inner")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseDefaultOpenSide", CountingFirst + Source, "ok\n");
    }

    // a2: `s is owner or uniq`, `T is Copy`, the s=owner instance runs index only.
    [Fact]
    public void ASelectionByCaseLetOwner()
    {
        const string Source = """
            func g<s/T>(v: uniq/Two<s/T>) -> ()
                s is owner or uniq
                T is Copy
                let x = v[0]
                _ = x
            let five: i32 = 5
            var two = Two.init(five)
            g(two@uniq)
            require two.uniqCalls == 0 else => $abort("indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseLetOwner", Counting + Source, "ok\n");
    }

    // a3: `_ = v[0]`, s=ref.
    [Fact]
    public void ASelectionByCaseDiscard()
    {
        const string Source = """
            func f<s/T>(v: uniq/Two<s/T>) -> ()
                s is ref or uniq
                _ = v[0]
            var n: i32 = 1
            var two = Two.init(n@ref)
            f(two@uniq)
            require two.uniqCalls == 0 else => $abort("indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseDiscard", Counting + Source, "ok\n");
    }

    // a7b: `(v[0], 1)`, s=ref.
    [Fact]
    public void ASelectionByCaseTupleElement()
    {
        const string Source = """
            func f<s/T>(v: uniq/Two<s/T>) -> ()
                s is ref or uniq
                let t = (v[0], 1)
                _ = t@move
            var n: i32 = 1
            var two = Two.init(n@ref)
            f(two@uniq)
            require two.uniqCalls == 0 else => $abort("indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseTupleElement", Counting + Source, "ok\n");
    }

    // a8b: `.Some(v[0])`, s=ref.
    [Fact]
    public void ASelectionByCasePayload()
    {
        const string Source = """
            func f<s/T>(v: uniq/Two<s/T>) -> ()
                s is ref or uniq
                let o = Option.Some(v[0])
                _ = o@move
            var n: i32 = 1
            var two = Two.init(n@ref)
            f(two@uniq)
            require two.uniqCalls == 0 else => $abort("indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCasePayload", Counting + Source, "ok\n");
    }

    // a12: `v[0].link`, the decider the Field below the index, s=ref.
    [Fact]
    public void ASelectionByCaseFieldDecider()
    {
        const string Source = """
            struct Holder<T>
                public var link: T
                public init(link: T) => self.link = link@move
            func f<s/T>(v: uniq/Two<Holder<s/T>>) -> ()
                s is ref or uniq
                let y = v[0].link
                _ = y
            var n: i32 = 1
            var two = Two.init(Holder.init(n@ref))
            f(two@uniq)
            require two.uniqCalls == 0 else => $abort("indexUniq ran")
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseFieldDecider", Counting + Source, "ok\n");
    }

    // SPEC 4.7.1, 8.8.2, 8.6.2 (PLAN G2658; `rp-inst/p/fo-{index,gidx,hidx}-*`): the index of the conformance that holds runs, at the Type, through a premise
    // and at an heir, whatever the order of the two that name Indexable<isize> there. The first alone was read, and the use refused.
    [Theory]
    [InlineData("    Self is A<X> when T is string\n    Self is B<Y> when T is i32\n")]
    [InlineData("    Self is B<Y> when T is i32\n    Self is A<X> when T is string\n")]
    public void TheIndexOfTheConformanceThatHoldsRuns(string clauses)
    {
        var source =
            $"contract A<K>: Indexable<K>\ncontract B<K>: Indexable<K>\nopen struct D<T, X, Y>\n{clauses}    associate Indexable<X>.Element is i32\n    associate Indexable<Y>.Element is i32\n" +
            "    var a: i32 = 1\n    var b: i32 = 2\n    public init() => ()\n    public func index(self: ref/Self, key: ref/X) -> ref{self}/i32 => self.a@ref\n" +
            "    public func index(self: ref/Self, key: ref/Y) -> ref{self}/i32 => self.b@ref\nstruct F<T, X, Y>: D<T, X, Y>\n    public init(): base() => ()\n" +
            "func rd<S>(s: ref/S, k: ref/isize) -> i32\n    S is Indexable<isize>\n    S.Element is i32\n    return s[k]\n" +
            "let d = D<i32, isize, isize>.init()\nlet f = F<i32, isize, isize>.init()\nlet k: isize = 0\nConsole.writeLine(\"\\(d[k]) \\(rd(d@ref, k@ref)) \\(f[k])\")\n";
        ScalarEmissionTest.EmitFixture("IndexOfTheConformanceThatHolds" + clauses[12], source, "2 2 2\n");
    }

    // m1, a guard row: a Dictionary element, s=ref. It ran ok on dev too, where its indexer was indexUniq's body: the code moves, not
    // the output, so this row guards the Dictionary path rather than reproducing the defect.
    [Fact]
    public void ASelectionByCaseDictionary()
    {
        const string Source = """
            func f<s/T>(d: uniq/Dictionary<i32, s/T>) -> ()
                s is ref or uniq
                let x = d[1]
                _ = x
            var n: i32 = 1
            var d: Dictionary<i32, ref/i32> = [1: n@ref]
            f(d@uniq)
            Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("IndexByCaseDictionary", Source, "ok\n");
    }

    // t1 (the code review's B3; SPEC 8.14, 4.7.4): the opened index's own key holds a take by case of another binder, `v[pick(u[0])]`:
    // the key is located before v's branch, its own frame closed first. Each binder's Copy case selects index: (ref, ref) runs no
    // indexUniq, (uniq, ref) runs v's once and none of u's.
    [Theory]
    [InlineData("RefRef", "ref", "ref", 0, 0)]
    [InlineData("UniqRef", "uniq", "ref", 1, 0)]
    public void ASelectionByCaseInTheOpenedIndexsKey(string name, string s, string r, int v, int u)
    {
        var source = Counting + "func pick<X>(value: X) -> isize => 0\nfunc f<s/T, r/U>(v: uniq/Two<s/T>, u: uniq/Two<r/U>) -> ()\n    s is ref or uniq\n" +
            "    r is ref or uniq\n    let x = v[pick(u[0])]\n    _ = x\nvar n: i32 = 1\nvar m: i32 = 2\n" +
            $"var v = Two.init(n@{s})\nvar u = Two.init(m@{r})\nf(v@uniq, u@uniq)\nrequire v.uniqCalls == {v} else => $abort(\"v\")\n" +
            $"require u.uniqCalls == {u} else => $abort(\"u\")\nConsole.writeLine(\"ok\")\n";
        ScalarEmissionTest.EmitFixture($"IndexByCaseLocatedKey{name}", source, "ok\n");
    }
}
