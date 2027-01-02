// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.6.2, 9.6.1, 12.7 (the owner's O-977 (A); PLAN G2608): a <c>uniq/Self</c> requirement that a function of the Type's base
/// implements lends that base's part of the receiver exclusively, in an index, a loop, a generic function and an accessor alike.</summary>
public class InheritedExclusiveWitnessTest
{
    private const string Indexed = """
            Self is UniqIndexable<isize>
            associate Indexable<isize>.Element is string

        """;

    private const string Slots = """
            public var first: string = "first"
            public var second: string = "second"
            public init() => ()
            public func index(self: ref/Self, key: ref/isize) -> ref{self}/string
                if key@follow == 0 => return self.first@ref
                return self.second@ref
            public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq{self}/string
                if key@follow == 0 => return self.first@uniq
                return self.second@uniq

        """;

    private const string Label = "    public var label: string = \"case\"\n";

    private const string Users = """
        func slot<T is UniqIndexable<isize>>(x: uniq/T, key: isize) -> uniq{x}/T.(Indexable<isize>).Element => x[key]@uniq
        func put(c: uniq/Case) => c[0] = "x"
        func both<s/T>(x: uniq/(s/T), n: isize)
            s is uniq or owner
            T is UniqIndexable<isize>
            T.(Indexable<isize>).Element is string
            x[n] = "x"
        func replace(c: uniq/Case) -> isize
            c@follow = Case.init()
            return 0

        """;

    private const string Steps = """
        open struct Countdown
            Self is Iterator
            associate Iterator.Item is i32
            public var left: i32
            public init(left: i32) => self.left = left
            public func next(self: uniq/Self) -> Option<i32>
                if self.left == 0 => return .None
                self.left -= 1
                return .Some(self.left + 1)
        struct Launch : Countdown
            public var title: string
            public init(title: string, left: i32) : base(left) => self.title = title@move
        func total<I is Iterator>(it: uniq/I) -> i32
            I.(Iterator).Item is i32
            var sum: i32 = 0
            loop
                match it.next()
                    .Some(let n) => sum += n
                    .None => return sum

        """;

    private const string Bumps = """
        contract Bumps
            func bump(self: uniq/Self)
        open struct Base
            Self is Bumps
            public var count: i32 = 0
            public init() => ()
            public func bump(self: uniq/Self) => self.count += 1
        open struct Leaf : Base
            public var extra: i32 = 7
            public init() : base() => ()
        struct Twig : Leaf
            public var more: i32 = 9
            public init() : base() => ()
        func twice<T is Bumps>(x: uniq/T)
            x.bump()
            x.bump()

        """;

    private const string Lamps = """
        contract Levelled
            property level: i32 has get, set
        open struct Lamp
            Self is Levelled
            var raw: i32 = 1
            public init() => ()
            public computed level: i32
                get() => self.raw
                set(value: i32) => self.raw = value
        struct Desk : Lamp
            public var tag: i32 = 6
            public init() : base() => ()
        func raise<T is Levelled>(x: uniq/T)
            x.level = 4
            x.level += 1

        """;

    private const string Stacks = """
        contract Sink<T>
            func put(self: uniq/Self, value: T)
            func take(self: uniq/Self) -> Option<T>
        open struct Stack<T>
            Self is Sink<T>
            var items: Array<T> = []
            public init() => ()
            public func put(self: uniq/Self, value: T) => self.items.append(value@move)
            public func take(self: uniq/Self) -> Option<T> => self.items.pop()
        struct Names : Stack<string>
            public init() : base() => ()
        struct Notes {origin a} : Stack<ref{a}/string>
            public init() : base() => ()
        func drain<S is Sink<string>>(s: uniq/S) -> string
            s.put("a")
            s.put("b")
            var text = ""
            loop
                match s.take()
                    .Some(let x) => text = "\(text)\(x) "
                    .None => return text@move
        func give<S is Sink<T>, T>(s: uniq/S, value: T) => s.put(value@move)

        """;

    private const string Cursors = """
        open struct Cursor
            Self is LendingIterator
            associate LendingIterator.LentItem{origin step} is uniq{step}/string
            public var text: string = "one"
            public var left: i32 = 2
            public init() => ()
            public func next(self: uniq/Self) -> Option<uniq{self}/string>
                if self.left == 0 => return .None
                self.left -= 1
                self.text = "text \(self.left)"
                return .Some(self.text@uniq)
        struct Marked : Cursor
            public var mark: i32 = 0
            public init() : base() => ()

        """;

    private const string Stores = """
        group Store
            public var text: string = "first"
        contract Writes
            func step(self: uniq/Self)
        open struct Base
            Self is Writes
            public init() => ()
            public func step(self: uniq/Self) => Store.text = "a second and longer text"
        struct Leaf : Base
            public init() : base() => ()
        func run<T is Writes>(x: uniq/T) => x.step()

        """;

    // The base lends through its own associated family.
    private const string Purses = """
        contract Slotted
            associate Slot{origin a} for uniq{a}/Self
            func slot(self: uniq/Self) -> Self.Slot{self}
        open struct Shelf {origin s}
            Self is Slotted
            associate Slotted.Slot{origin a} is uniq{a}/ref{s}/string
            public var at: ref{s}/string
            public init(at: ref{s}/string) => self.at = at
            public func slot(self: uniq/Self) -> uniq{self}/ref{s}/string => self.at@uniq
        struct Purse {origin q} : Shelf{q}
            public init(at: ref{q}/string) : base(at) => ()
        func slotOf<T is Slotted>(x: uniq/T) -> T.(Slotted).Slot{x} => x.slot()
        let long: string = "long"
        let second: string = "second"
        var purse = Purse.init(long@ref)

        """;

    private const string Turned = """
        contract Pull
            associate Item
            func take(self: uniq/Self) -> Self.Item
        open struct Pair {origin a, origin b}
            Self is Pull
            associate Pull.Item is ref{a}/string
            public var x: ref{a}/string
            public var y: ref{b}/string
            public init(x: ref{a}/string, y: ref{b}/string)
                self.x = x
                self.y = y
            public func take(self: uniq/Self) -> ref{a}/string => self.x
        struct Turn {origin c, origin d} : Pair{a: d, b: c}
            public init(one: ref{c}/string, two: ref{d}/string) : base(two, one) => ()
        func one<T is Pull>(x: uniq/T) -> T.(Pull).Item => x.take()

        """;

    // What a body writes through the slots of an index, in the order of Uses: the whole and a part as key and value, the slot held, swapped and
    // exchanged, in a Closure, an element, an object, a parameter, a pair layer, a temporary and loops.
    private static readonly (string Body, string Output)[] Uses =
    [
        ("c[0] = \"x\"\nc[1] = \"y\"\nConsole.writeLine(\"\\(c.first) \\(c.second) \\(c.label)\")", "x y case"),
        ("c[if c.first == \"first\" => 1 else => 0] = \"x\"\nConsole.writeLine(\"\\(c.first) \\(c.second)\")", "first x"),
        ("c[1] = \"\\(c[0])!\"\nConsole.writeLine(\"\\(c.first) \\(c.second)\")", "first first!"),
        ("var t = \"other\"\nc[0]@swap(t@uniq)\nlet old = c[1]@exchange(\"new\")\nConsole.writeLine(\"\\(c.first) \\(c.second) \\(t) \\(old)\")", "other new first second"),
        ("let a = c[0]@ref\nlet b = c[1]@ref\nConsole.writeLine(\"\\(a) \\(b)\")", "first second"),
        ("slot(c@uniq, 1)@follow = \"y\"\nput(c@uniq)\nConsole.writeLine(\"\\(c.first) \\(c.second)\")", "x y"),
        ("both(c@uniq, 1)\nConsole.writeLine(\"\\(c.first) \\(c.second)\")", "first x"),
        ("var add = func [c@uniq] () -> () => c[0] = \"xx\"\nadd()\nConsole.writeLine(c.first)", "xx"),
        ("var all: Array<Case> = [Case.init(), c@move]\nall[0][0] = \"x\"\nConsole.writeLine(\"\\(all[0].first) \\(all[1].first)\")", "x first"),
        ("var o = c@move@obj\no@follow[0] = \"x\"\nConsole.writeLine(\"\\(o.first) \\(o.label)\")", "x case"),
        ("let n = if Case.init()[0] == \"first\" => 5 else => 0\nConsole.writeLine(\"\\(n)\")", "5"),
        ("var t = \"t\"\nvar kept = t@uniq\nfor n in 0..3\n    kept@follow = \"\\(n)\"\n    kept = c[0]@uniq\nConsole.writeLine(\"\\(c.first) \\(t)\")", "2 0"),
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnHeirIsIndexedAsTheStructWithoutABase(bool heir)
        => ScalarEmissionTest.EmitFixture(
            "InheritedWitnessIndex" + (heir ? "Heir" : "Flat"),
            Case(heir) + string.Concat(Uses.Select(static x => "do\n    var c = Case.init()\n    " + x.Body.Replace("\n", "\n    ", StringComparison.Ordinal) + "\n")),
            string.Concat(Uses.Select(static x => x.Output + "\n")));

    // SPEC 9.6.1, 15.6.2, 15.6.7: one contract, one verdict, with a base and without.
    [Theory]
    [InlineData("c[replace(c@uniq)] = \"x\"", "CallReservationConflict_Kd replace(c@uniq)")]
    [InlineData("let a = c[0]@uniq\nlet b = c[1]@uniq\na@follow = \"x\"\nb@follow = \"y\"", "ComparisonLoanConflict_Kd c")]
    [InlineData("let a = c[0]@uniq\nConsole.writeLine(c[0])\na@follow = \"x\"", "ComparisonLoanConflict_Kd c")]
    [InlineData("let a = c[0]@ref\nc[0] = \"another and longer text\"\nConsole.writeLine(a)", "CallActivationConflict_Kd c[0]")]
    [InlineData("let a = c[0]@uniq\nc = Case.init()\na@follow = \"x\"", "ComparisonLoanConflict_Kd c = Case.init()")]
    [InlineData("let d = c@move\nc[0] = \"x\"\nConsole.writeLine(d.first)", "MovedPlace_Kd c")]
    [InlineData("let l = c.label@ref\nlet a = slot(c@uniq, 0)\nConsole.writeLine(l)\na@follow = \"x\"", "CallActivationConflict_Kd slot(c@uniq, 0)")]
    [InlineData("var t = \"t\"\nvar kept = t@uniq\nif true\n    var d = Case.init()\n    kept = slot(d@uniq, 0)\nkept@follow = \"x\"", "ComparisonLoanConflict_Kd var d = Case.init()")]
    [InlineData("var all: Array<Case> = [Case.init()]\nlet a = all[0][0]@uniq\nall.append(Case.init())\na@follow = \"x\"", "ComparisonLoanConflict_Kd all")]
    [InlineData("var o = Case.init()@obj\nlet a = o@follow[0]@uniq\no = Case.init()@obj\na@follow = \"x\"", "ComparisonLoanConflict_Kd o = Case.init()@obj")]
    [InlineData("var o = Case.init()@rc\no@follow[0] = \"x\"", "SharedPathAccess_Kd o@follow[0]")]
    public void ASlotOfAnHeirIsLentAsTheStructsWithoutABase(string body, string expected)
    {
        foreach (var heir in (bool[])[true, false])
        {
            Assert.Equal(expected, Records(Case(heir) + "var c = Case.init()\n" + body + "\n"));
        }
    }

    // SPEC 9.6.1: the one difference: the index of an heir lends the base's part alone, so the heir's own Field may be lent or moved beside it.
    [Theory]
    [InlineData("Lent", "let l = c.label@ref\nc[0] = \"x\"\nConsole.writeLine(\"\\(l) \\(c.first)\")", "case x\n", "CallActivationConflict_Kd c[0]")]
    [InlineData("Exclusive", "let l = c.label@uniq\nlet n = if c[0] == \"first\" => 5 else => 0\nl@follow = \"x\"\nConsole.writeLine(\"\\(n) \\(c.label)\")", "5 x\n", "ComparisonLoanConflict_Kd c")]
    [InlineData("Moved", "let l = c.label@move\nc[0] = \"x\"\nConsole.writeLine(\"\\(l) \\(c.first)\")", "case x\n", "MovedPlace_Kd c")]
    public void AnHeirsOwnFieldIsFreeBesideTheIndex(string name, string body, string stdout, string flat)
    {
        ScalarEmissionTest.EmitFixture("InheritedWitnessOwn" + name, Case(true) + "var c = Case.init()\n" + body, stdout);
        Assert.Equal(flat, Records(Case(false) + "var c = Case.init()\n" + body + "\n"));
    }

    // A generic function, a loop over the heir, one that owns it, two levels, an object's payload, a setter, a generic base, an iterator that lends and a static.
    [Theory]
    [InlineData("Steps", Steps + "var a = Launch.init(\"moon\", 3)\nConsole.writeLine(\"\\(total(a@uniq)) \\(a.title)\")\nvar b = Launch.init(\"sun\", 3)\nfor n in Kimi.Iteration.borrowing(b@uniq) => Console.writeLine(\"\\(n)\")\nvar all: i32 = 0\nfor n in Kimi.Iteration.owning(Launch.init(\"star\", 4)) => all += n\nConsole.writeLine(\"\\(b.left) \\(all)\")", "6 moon\n3\n2\n1\n0 10\n")]
    [InlineData("Levels", Bumps + "var t = Twig.init()\ntwice(t@uniq)\nvar o = Twig.init()@obj\ntwice(o@follow@uniq)\nlet f: (uniq/Twig) -> () = twice\nf(o@follow@uniq)\nConsole.writeLine(\"\\(t.count) \\(t.extra) \\(t.more) \\(o.count)\")", "2 7 9 4\n")]
    [InlineData("Setter", Lamps + "var d = Desk.init()\nraise(d@uniq)\nConsole.writeLine(\"\\(d.level) \\(d.tag)\")", "5 6\n")]
    [InlineData("Generic", Stacks + "var n = Names.init()\nlet long = \"long\"\nvar k = Notes.init()\ngive(k@uniq, long@ref)\nConsole.writeLine(\"\\(drain(n@uniq))done\")\nmatch k.take()\n    .Some(let t) => Console.writeLine(t)\n    .None => ()", "b a done\nlong\n")]
    [InlineData("Lending", Cursors + "var c = Marked.init()\nfor t in Kimi.Iteration.borrowing(c@uniq)\n    t@follow = \"\\(t)!\"\n    Console.writeLine(t)\nConsole.writeLine(\"\\(c.text) \\(c.mark)\")", "text 1!\ntext 0!\ntext 0! 0\n")]
    [InlineData("Static", Stores + "var l = Leaf.init()\nrun(l@uniq)\nConsole.writeLine(Store.text)", "a second and longer text\n")]
    [InlineData("Projected", Purses + "slotOf(purse@uniq)@follow = second@ref\nConsole.writeLine(purse.at)", "second\n")]
    [InlineData("Turned", Turned + "let c: string = \"c\"\nlet d: string = \"d\"\nvar t = Turn.init(c@ref, d@ref)\nConsole.writeLine(one(t@uniq))", "d\n")]
    public void AnExclusiveRequirementReachesTheBasesPart(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("InheritedWitness" + name, source, stdout);

    // SPEC 15.6.2, 15.6.4, 8.11.3: what the call lends, keeps or writes is judged as a call of the base's own function.
    [Theory]
    [InlineData(Stacks + "var k = Notes.init()\nif true\n    let short = \"short\"\n    give(k@uniq, short@ref)\n_ = k.take()", "ComparisonLoanConflict_Kd let short = \"short\"")]
    [InlineData(Stores + "var l = Leaf.init()\nlet held = Store.text@ref\nrun(l@uniq)\nConsole.writeLine(held)", "ComparisonLoanConflict_Kd run(l@uniq)")]
    [InlineData(Turned + "let c: string = \"c\"\nvar got: ref/string = c@ref\nif true\n    let d: string = \"d\"\n    var t = Turn.init(c@ref, d@ref)\n    got = one(t@uniq)\nConsole.writeLine(got)", "ComparisonLoanConflict_Kd let d: string = \"d\"")]
    [InlineData(Steps + "var a = Launch.init(\"moon\", 3)\nfor n in Kimi.Iteration.borrowing(a@uniq) => a = Launch.init(\"sun\", n)\n", "ComparisonLoanConflict_Kd a = Launch.init(\"sun\", n)")]
    [InlineData(Purses + "if true\n    let t: string = \"t\"\n    slotOf(purse@uniq)@follow = t@ref\nConsole.writeLine(purse.at)", "ComparisonLoanConflict_Kd let t: string = \"t\"")]
    [InlineData(Steps + "let a = Launch.init(\"moon\", 3)\n_ = total(a@uniq)", "InvalidAssignment_Kd a")]
    [InlineData("contract Step\n    func step(self: uniq/Self)\n        effect confined\nopen struct Base\n    public init() => ()\n    public func step(self: uniq/Self) => Console.writeLine(\"step\")\nstruct Leaf : Base\n    Self is Step\n    public init() : base() => ()\n_ = 0", "IncompatibleContractImplementation_Kd Self is Step")]
    [InlineData("contract Ends\n    func finish(self: Self) -> i32\nopen struct Base\n    Self is Ends\n    public init() => ()\n    public func finish(self: Self) -> i32 => 3\nstruct Leaf : Base\n    public init() : base() => ()\nfunc end<T is Ends>(x: T) -> i32 => x@move.finish()\n_ = end(Leaf.init())", "NoApplicableOverload_Kd end(Leaf.init())")]
    public void WhatTheCallLendsIsJudgedAsTheBasesOwn(string source, string expected) => Assert.Equal(expected, Records(source));

    // SPEC 8.9.2: `Op<T>` is a `PA` by each of its ways that holds. The second holds by the exclusive member that Leaf inherits, so its Origin condition
    // is owed beside the first's: both relations, as with a shared member.
    [Theory]
    [InlineData("uniq", "    p outlives q\n", "UnprovenOriginRelation_Kd useHas(h)")]
    [InlineData("ref", "    p outlives q\n", "UnprovenOriginRelation_Kd useHas(h)")]
    [InlineData("uniq", "    p outlives q\n    q outlives p\n", "")]
    [InlineData("ref", "    p outlives q\n    q outlives p\n", "")]
    public void EachWayThatHoldsOwesItsCondition(string receiver, string premises, string expected)
        => Assert.Equal(
            expected,
            Records(
                $"contract Maker\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\ncontract Pull\n    associate Thing\n    func pull(self: {receiver}/Self) -> Self.Thing\n" +
                "open struct Two {origin a, origin b}\n    Self is Maker\n    Self is Pull\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
                $"    public func mk(self: ref/Self) -> Option<ref{{b}}/ref{{a}}/i32> => .None\n    public func pull(self: {receiver}/Self) -> Option<ref{{a}}/ref{{b}}/i32> => .None\n" +
                "struct Leaf {origin c, origin d} : Two{a: c, b: d}\n    public init(one: ref{c}/i32, two: ref{d}/i32) : base(one, two) => ()\n" +
                "contract PA\ncontract CA : PA\ncontract CB : PA\nstruct Op<T>\n    Self is CA when T is Maker\n    Self is CB when T is Pull\n    public var v: Option<T> = .None\n    public init() => ()\ncontract Has\n    associate X is PA\n" +
                "struct Holder {origin a, origin b}\n    Self is Has\n    associate Has.X is Op<Leaf{c: a, d: b}>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
                "func useHas<H is Has>(h: ref/H) -> i32 => 1\nfunc held(p: ref/i32, q: ref/i32, h: ref/Holder{a: p, b: q}) -> i32\n" + premises + "    return useHas(h)\n_ = 0\n"));

    // `Case`, an heir of `Shelf` or the same struct without a base, and its users.
    private static string Case(bool heir)
        => (heir ? "open struct Shelf\n" + Indexed + Slots + "struct Case : Shelf\n" + Label + "    public init() : base() => ()\n" : "struct Case\n" + Indexed + Label + Slots) + Users;

    private static string Records(string source)
        => string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}"));
}
