// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>SPEC 7.3.3, 9.6.1, 11.3.1, 12.6, 12.7 (the owner's O-977 (A)): a <c>uniq/Self</c> function or setter of an open struct,
/// called through an heir or on an open payload, takes that part of the object exclusively; its body keeps the limit, the call owes nothing.</summary>
public class InheritedExclusiveCallTest
{
    private const string Heirs = """
        open struct Base
            public var count: i32 = 0
            public var name: string = "b"
            public var read: i32 = 0
                get() => storage + 100
            public var written: i32 = 0
                set(value: i32) => storage = value * 2
            public computed level: i32
                get() => self.count
                set(value: i32) => self.count = value
            public init() => ()
            public func bump(self: uniq/Self) => self.count += 1
            public func add(self: uniq/Self, n: i32) => self.count += n
            public func plus(self: uniq/Self, n: i32 = self.count + 1) => self.count += n * 10
            public func rename(self: uniq/Self, s: string) => self.name = s@move
            public func slot(self: uniq/Self) -> uniq{self}/i32 => self.count@uniq
            public virtual func show(self: objref/Self) => Console.writeLine("base \(self.count)")
        struct Heir : Base
            public var own: i32 = 7
            public var tag: string = "t"
            public init() : base() => ()
            override func show(self: objref/Self) => Console.writeLine("heir \(self.count) \(self.own)")
            drop => Console.writeLine("drop \(self.count) \(self.tag)")
        struct Plain : Base
            public init() : base() => ()
        group Store
            public var plain: Plain = Plain.init()
        func raise(x: uniq/i32) -> i32
            x@follow += 1
            return x@follow
        func whole(x: uniq/Heir) -> i32 => x.count

        """;

    private const string Levels = """
        open struct Base
            public var count: i32 = 0
            public init() => ()
            public func add(self: uniq/Self, n: i32) => self.count += n
        open struct Middle : Base
            public var calls: i32 = 0
            public init() : base() => ()
            public func twice(self: uniq/Self, n: i32)
                self.add(n)
                base.add(n)
                self.calls += 1
        struct Heir : Middle
            public var own: i32 = 7
            public init() : base() => ()
            public func all(self: uniq/Self)
                base.twice(1)
                var later = func [self] () => self.add(self.own)
                later()
                later()

        """;

    private const string Cells = """
        open struct Cell<T>
            public var item: T
            public var small: u8 = 255
            public init(item: T) => self.item = item@move
            public func put(self: uniq/Self, item: T)
                self.small = 1
                self.item = item@move
            public func lend(self: uniq/Self) -> uniq{self}/T => self.item@uniq
        struct Named<U> : Cell<U>
            public var beside: u8 = 9
            public var name: string
            public init(item: U, name: string) : base(item@move) => self.name = name@move
            public func again(self: uniq/Self, item: U) => self.put(item@move)

        """;

    private const string Steps = """
        open struct Steps
            Self is Iterator
            associate Iterator.Item is i32
            public var left: i32 = 3
            public init() => ()
            public func next(self: uniq/Self) -> Option<i32>
                if self.left == 0 => return .None
                self.left -= 1
                return .Some(self.left)
        struct Named : Steps
            public var calls: i32 = 0
            public init() : base() => ()

        """;

    private const string Keepers = """
        open struct Base {origin a}
            public var kept: ref{a}/string
            public init(kept: ref{a}/string) => self.kept = kept
            public func keep(self: uniq/Self, x: ref{a}/string) => self.kept = x
        struct Keeper {origin b} : Base{b}
            public var own: i32 = 0
            public init(kept: ref{b}/string) : base(kept) => ()

        """;

    private const string Wipers = """
        open struct Base
            public var count: i32 = 0
            public init() => ()
            public func wipe(self: objuniq/Self)
                if self as heir: objuniq/Heir
                    heir.tag = "\(heir.count) replaced by the base"
        struct Heir : Base
            public var tag: string = ""
            public init(n: i32) : base() => self.tag = "\(n) the heir's own text"

        """;

    // What a program writes: beside the reserved part the heir is read, and its own Fields are lent, exchanged and written; an element, a payload,
    // a static and a temporary; two levels, `base` and a Closure; a generic base; an Iterator's `next` by name; a list of open objects.
    [Theory]
    [InlineData("Value", Heirs + "var d = Heir.init()\nd.bump()\nd.add(d.count + d.own)\nd.add(raise(d.own@uniq))\nd.plus()\nd.rename(d.tag@exchange(\"u\"))\nlet p = d.slot()\nd.own = 9\np@follow += 3\nConsole.writeLine(\"\\(d.count) \\(d.name) \\(d.own)\")", "200 t 9\ndrop 200 u\n")]
    [InlineData("Places", Heirs + "Heir.init().add(5)\nStore.plain.bump()\nStore.plain.level += 1\nvar a: Array<Heir> = [Heir.init(), Heir.init()]\na[1].add(3)\na[1].level += 2\nvar o: Option<Heir> = .Some(Heir.init())\nmatch o@uniq\n    .Some(let d) => d.add(4)\n    .None => ()\nConsole.writeLine(\"\\(Store.plain.count) \\(a[0].count) \\(a[1].count)\")", "drop 5 t\n2 0 5\ndrop 4 t\ndrop 0 t\ndrop 5 t\n")]
    [InlineData("Objects", Heirs + "var all: Array<obj/Base> = [Heir.init()@obj@obj/Base, Base.init()@obj]\nall[0].bump()\nfor x in all@uniq\n    x.add(2)\n    x.level += 1\nfor x in all@ref => x.show()", "heir 4 7\nbase 3\ndrop 4 t\n")]
    [InlineData("Levels", Levels + "var d = Heir.init()\nd.add(1)\nd.twice(2)\nd.all()\nConsole.writeLine(\"\\(d.count) \\(d.calls) \\(d.own)\")", "21 2 7\n")]
    [InlineData("Generic", Cells + "var s = Named<string>.init(\"a\", \"n\")\ns.put(\"b\")\nvar i = Named<i32>.init(1, \"m\")\ni.again(2)\ni.lend()@follow += 3\nConsole.writeLine(\"\\(s.item) \\(s.beside) \\(s.name) \\(i.item) \\(i.small) \\(i.beside) \\(i.name)\")", "b 9 n 5 1 9 m\n")]
    [InlineData("Next", Steps + "var it = Named.init()\nvar sum: i32 = 0\nloop\n    match it.next()\n        .Some(let n)\n            sum += n\n            it.calls += 1\n        .None => exit\nConsole.writeLine(\"\\(sum) \\(it.calls)\")", "3 3\n")]
    [InlineData("Kept", Keepers + "let x: string = \"x\"\nlet y: string = \"y\"\nvar d = Keeper.init(x@ref)\nd.keep(y@ref)\nConsole.writeLine(d.kept)", "y\n")]
    public void AnHeirLendsItsBaseToTheCall(string name, string source, string stdout)
        => ScalarEmissionTest.EmitFixture("InheritedExclusive" + name, source, stdout);

    // Each receiver form (SPEC 3.4.3, 7.3.3): through value layers, of an object and its view, of an open payload whose object is an heir, and
    // through a pair layer; a call, a setter, and an update through a custom `get`, a custom `set` and both.
    [Fact]
    public void EveryReceiverFormReachesThePart()
    {
        (string Header, string Local, string Argument)[] forms =
        [
            ("(x: uniq/Heir)", "Heir.init()", "d@uniq"),
            ("(x: uniq/uniq/Heir)", "Heir.init()\n    var e = d@uniq", "e@uniq"),
            ("(x: uniq/(obj/Heir))", "Heir.init()@obj", "d@uniq"),
            ("(x: objuniq/Heir)", "Heir.init()@obj", "d@objuniq"),
            ("(x: uniq/(obj/Base))", "Heir.init()@obj@obj/Base", "d@uniq"),
            ("(x: objuniq/Base)", "Heir.init()@obj@obj/Base", "d@objuniq"),
            ("<s/T>(x: s/Heir, other: s/T)\n    s is uniq", "Heir.init()\n    var e = 0", "d@uniq, e@uniq"),
            ("<s/T>(x: s/Base, other: s/T)\n    s is objuniq", "Heir.init()@obj@obj/Base\n    var e = Plain.init()@obj", "d@objuniq, e@objuniq"),
        ];
        const string Body = "    x.bump()\n    x.level = 3\n    x.level += 1\n    x.slot()@follow += 1\n    x.read = 3\n    x.read += 1\n    x.written = 3\n    x.written += 1\n    Console.writeLine(\"\\(x.count) \\(x.read) \\(x.written)\")\n";
        var source = Heirs + string.Concat(forms.Select(static (x, i) => $"func via{i}{x.Header}\n{Body}")) +
            string.Concat(forms.Select(static (x, i) => $"do\n    var d = {x.Local}\n    via{i}({x.Argument})\n"));
        ScalarEmissionTest.EmitFixture("InheritedExclusiveForms", source, string.Concat(Enumerable.Repeat("5 204 14\ndrop 5 t\n", forms.Length)));
    }

    // SPEC 9.6.1, 15.6.2, 15.6.7: the call reserves the whole part and its result keeps it lent: no other use of the part, of the whole heir or of
    // the object meets it, and no Loan of the part lives over the call.
    [Theory]
    [InlineData(Heirs + "var d = Heir.init()\nd.add(raise(d.count@uniq))", "CallReservationConflict_Kd raise(d.count@uniq)")]
    [InlineData(Heirs + "var d = Heir.init()\nd.add(whole(d@uniq))", "CallReservationConflict_Kd whole(d@uniq)")]
    [InlineData(Heirs + "var d = Heir.init()\nd.rename(d.name@exchange(\"u\"))", "CallReservationConflict_Kd d.name@exchange(\"u\")")]
    [InlineData(Heirs + "var d = Heir.init()\nlet p = d.slot()\nlet n = d.name@ref\np@follow = 1\n_ = n", "ComparisonLoanConflict_Kd d.name@ref")]
    [InlineData(Heirs + "var d = Heir.init()\nlet p = d.slot()\nlet r = d@ref\np@follow = 1\n_ = r", "ComparisonLoanConflict_Kd d@ref")]
    [InlineData(Heirs + "var d = Heir.init()\nlet p = d.slot()\nd.bump()\np@follow = 1", "ComparisonLoanConflict_Kd d")]
    [InlineData(Heirs + "var d = Heir.init()\nlet p = d.slot()\nd.level += 1\np@follow = 1", "ComparisonLoanConflict_Kd d")]
    [InlineData(Heirs + "var d = Heir.init()\nlet p = d.slot()\nd = Heir.init()\np@follow = 1", "ComparisonLoanConflict_Kd d = Heir.init()")]
    [InlineData(Heirs + "var d = Heir.init()\nlet r = d.count@ref\nd.level = 4\n_ = r@follow", "CallActivationConflict_Kd d.level = 4")]
    [InlineData(Heirs + "var d = Heir.init()@obj\nlet p = d.slot()\nd = Heir.init()@obj\np@follow = 1", "ComparisonLoanConflict_Kd d = Heir.init()@obj")]
    [InlineData(Heirs + "var d = Heir.init()@obj\nlet p = d.slot()\nlet v = d@objref\np@follow = 1\nv.show()", "ComparisonLoanConflict_Kd d@objref")]
    [InlineData(Heirs + "var d = Heir.init()@obj@obj/Base\nlet p = d.slot()\nd = Base.init()@obj\np@follow = 1", "ComparisonLoanConflict_Kd d = Base.init()@obj")]
    [InlineData(Heirs + "let p = Heir.init().slot()\np@follow = 1", "ComparisonLoanConflict_Kd Heir.init()")]
    [InlineData(Keepers + "let x: string = \"x\"\nvar d = Keeper.init(x@ref)\ndo\n    let y: string = \"y\"\n    d.keep(y@ref)\nConsole.writeLine(d.kept)", "ComparisonLoanConflict_Kd let y: string = \"y\"")]
    public void TheReservedPartIsNotUsedBesideTheCall(string source, string expected) => Assert.Equal(expected, Records(source));

    // What the call never lent, with its record as before: no lending point, a shared path, and no projection of an argument (SPEC 15.1.5, 9.6.1, 12.7).
    [Theory]
    [InlineData(Heirs + "let d = Heir.init()\nd.bump()", "InvalidAssignment_Kd d")]
    [InlineData(Heirs + "let d = Heir.init()@obj\nd.level += 1", "InvalidAssignment_Kd d")]
    [InlineData(Heirs + "func f(x: ref/Heir) => x.bump()\n_ = 0", "SharedPathAccess_Kd x")]
    [InlineData(Heirs + "func f(x: objref/Base) => x.level += 1\n_ = 0", "SharedPathAccess_Kd x")]
    [InlineData(Heirs + "let d = Heir.init()@rc\nd.bump()", "SharedPathAccess_Kd d")]
    [InlineData(Heirs + "var d = Heir.init()\nBase.bump(d@uniq)", "NoApplicableOverload_Kd Base.bump(d@uniq)")]
    [InlineData(Heirs + "func f(x: uniq/Base) => x.bump()\nvar d = Heir.init()@obj@obj/Base\nf(d@uniq)", "NoApplicableOverload_Kd f(d@uniq)")]
    public void WhatTheCallNeverLentStaysRefused(string source, string expected) => Assert.Equal(expected, Records(source));

    // PLAN G156: a limit before valid calls, which must not go before the borrow check keeps a reservation over the view's upcast: without it the
    // first row, an invalid program, is accepted and reads freed text through `r` (an `objuniq/Self` body reaches the heir's Fields, a `uniq/Self`
    // body never does). An open payload has no upcast, so its own function is called (the last row).
    [Theory]
    [InlineData(Wipers + "var d = Heir.init(7)@obj\nlet r = d.tag@ref\nd.wipe()\nConsole.writeLine(r)", "Unsupported_Kd d.wipe()")]
    [InlineData(Wipers + "func f(x: uniq/(obj/Heir)) => x.wipe()\n_ = 0", "Unsupported_Kd x.wipe()")]
    [InlineData(Wipers + "func f(x: objuniq/Heir) => x.wipe()\n_ = 0", "Unsupported_Kd x.wipe()")]
    [InlineData(Wipers + "func f<s/T>(x: s/Heir, other: s/T)\n    s is objuniq\n    x.wipe()\n_ = 0", "Unsupported_Kd x.wipe()")]
    [InlineData(Wipers + "(Heir.init(7)@obj).wipe()", "Unsupported_Kd (Heir.init(7)@obj).wipe()")]
    [InlineData(Wipers + "var d = Heir.init(7)@obj@obj/Base\nd.wipe()", "")]
    public void AnObjectReceiverOfABaseKeepsItsLimit(string source, string expected) => Assert.Equal(expected, Records(source));

    private static string Records(string source)
        => string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}"));
}
