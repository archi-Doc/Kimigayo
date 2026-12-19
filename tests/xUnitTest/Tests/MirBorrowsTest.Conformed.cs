// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A projection in an instance (SPEC 8.6.1: calls through a Contract use "the bindings that the conformance fixes"; 8.3.3:
/// instantiation "never repeats lookup"; PLAN G2535): the binding of the conformance that proved its Constraint, whatever Origins the
/// body's Contract reference names (Binding.StorageInstance). Each row is labelled from SPEC (I invalid, V valid) before any run.</summary>
public sealed partial class MirBorrowsTest
{
    // A Contract whose argument carries an Origin and whose associated family names its own, and a conforming struct.
    private const string SlotsPr = """
        func eat<T>(t: T) => ()
        contract Slots<T>
            associate Cur(source) for ref/string during source
            func start(self: ref/Self, text: ref/string during source) -> Self.Cur(source)
            func put(self: ref/Self, text: ref/string during source, c: uniq/Self.Cur(source), v: T)
        struct Pr {a}
            Self is Slots<ref/i32 during a>
            associate Cur(source) is (ref/i32 during a, ref/string during source)
            internal let y: ref/i32 during a
            public init(y: ref/i32 during a) => self.y = y
            public func put(self: ref/Self, text: ref/string during source, c: uniq/(ref/i32 during a, ref/string during source), v: ref/i32 during a) => c.0 = v
            public func start(self: ref/Self, text: ref/string during source) -> (ref/i32 during a, ref/string during source) => (self.y, text)

        """;

    private const string SlotsRun = "func run<P>(p: ref/P, v: ref/i32 during b)\n    P is Slots<ref/i32 during b>\n    var text = \"abc\"\n";

    private const string SlotsPut = SlotsRun + "    var s = p.start(text@ref)\n    p.put(text@ref, s@uniq, v)\n";

    private const string SlotsUse = "func use(y: ref/i32 during b)\n    let p = Pr.init(y)\n    run(p@ref, y)\n";

    // A Contract that gives an iterator over its argument.
    private const string FeedIt = """
        func eat<T>(t: T) => ()
        contract Feed<T>
            associate Cur(source) is Iterator for ref/string during source
            func begin(self: ref/Self, text: ref/string during source, v: T) -> Self.Cur(source)
        struct It {a}
            Self is Iterator
            associate Iterator.Item is ref/i32 during a
            internal let y: ref/i32 during a
            public init(y: ref/i32 during a) => self.y = y
            public func next(self: uniq/Self) -> Option<ref/i32 during a> => .Some(self.y)
        struct Pr {a}
            Self is Feed<ref/i32 during a>
            associate Cur(source) is It during a
            internal let y: ref/i32 during a
            public init(y: ref/i32 during a) => self.y = y
            public func begin(self: ref/Self, text: ref/string during source, v: ref/i32 during a) -> It during a => It.init(v)

        """;

    private const string FeedRun = "func run<P>(p: ref/P, v: ref/i32 during b)\n    P is Feed<ref/i32 during b>\n    var text = \"abc\"\n    var it = p.begin(text@ref, v)\n";

    // run at a Self whose U the caller leaves abstract.
    private const string SlotsAbstract = """
        contract Slots<T>
            associate Cur(source) for ref/string during source
            func start(self: ref/Self, text: ref/string during source) -> Self.Cur(source)
            func put(self: ref/Self, text: ref/string during source, c: uniq/Self.Cur(source), v: T)
        struct Pg<U> {a}
            Self is Slots<ref/U during a>
            associate Cur(source) is (ref/U during a, ref/string during source)
            internal let y: ref/U during a
            public init(y: ref/U during a) => self.y = y
            public func put(self: ref/Self, text: ref/string during source, c: uniq/(ref/U during a, ref/string during source), v: ref/U during a) => c.0 = v
            public func start(self: ref/Self, text: ref/string during source) -> (ref/U during a, ref/string during source) => (self.y, text)
        func run<P, T>(p: ref/P, v: ref/T during b)
            P is Slots<ref/T during b>
            var text = "abc"
            var s = p.start(text@ref)
            p.put(text@ref, s@uniq, v)
        func use<U>(y: ref/U during b)
            let p = Pg<U>.init(y)
            run(p@ref, y)
        func user(y: ref/i32 during b) => use(y)

        """;

    // run's reference names Q's associated Type; b and c are one Origin by use's premise alone.
    private const string SlotsInner = """
        contract Slots<T>
            associate Cur(source) for ref/string during source
            func start(self: ref/Self, text: ref/string during source) -> Self.Cur(source)
            func put(self: ref/Self, text: ref/string during source, c: uniq/Self.Cur(source), v: T)
        contract Other<U>
            associate X
        struct Qr {a}
            Self is Other<ref/i32 during a>
            associate X is ref/i32 during a
            internal let y: ref/i32 during a
            public init(y: ref/i32 during a) => self.y = y
        struct Pr {a}
            Self is Slots<ref/i32 during a>
            associate Cur(source) is (ref/i32 during a, ref/string during source)
            internal let y: ref/i32 during a
            public init(y: ref/i32 during a) => self.y = y
            public func put(self: ref/Self, text: ref/string during source, c: uniq/(ref/i32 during a, ref/string during source), v: ref/i32 during a) => c.0 = v
            public func start(self: ref/Self, text: ref/string during source) -> (ref/i32 during a, ref/string during source) => (self.y, text)
        func run<P, Q>(p: ref/P, q: ref/Q, y: ref/i32 during b)
            Q is Other<ref/i32 during b>
            P is Slots<Q.(Other<ref/i32 during b>).X>
            var text = "abc"
            let s = p.start(text@ref)
        func use(p: ref/(Pr during b), q: ref/(Qr during c), y: ref/i32 during b)
            origin b == c
            run(p, q, y)

        """;

    // SPEC 8.6.1, 8.3.3, 8.2.3 (PLAN G2535): run's `Slots<ref/i32 during b>` names run's b where the instance's Pr holds the caller's
    // Origin. Valid: a cursor started and written (l01, g2495's x-crash2-start-v); two caller Origins that a premise makes one (zc-v); the
    // cursor as a Case payload, written through it (case-v), in a Tuple in an Option given to another generic function (option-v), in a
    // Closure (closure-v); the projection handed on by a second generic body (nested-v); an iterator (iter-v); a Self with a part that the
    // caller leaves abstract (abstract-v); a reference whose argument is itself a projection, on a Self whose Origin only a premise relates
    // (inner-v). Invalid: text written while the cursor that borrows it is used later (case-i, iter-i), at the write as any other loan; two
    // Origins that nothing relates (zc-i), at the call, where the Constraint is judged. Fail-before on 566f2013d: every row but zc-i,
    // CheckFaulted_Kd or InternalInvariant_Kd.
    [Theory]
    [InlineData(SlotsPr + SlotsPut + SlotsUse, "")] // l01
    [InlineData(SlotsPr + SlotsPut + "func use(y: ref/i32 during b, z: ref/i32 during c)\n    origin b == c\n    let p = Pr.init(y)\n    run(p@ref, z)\n", "")] // zc-v
    [InlineData(SlotsPr + SlotsPut + "func use(y: ref/i32 during b, z: ref/i32 during c)\n    let p = Pr.init(y)\n    run(p@ref, z)\n", "UnprovenConstraint_Kd run(p@ref, z)")] // zc-i
    [InlineData(SlotsPr + SlotsRun + "    var h = Option.Some(p.start(text@ref))\n    match h@uniq\n        .Some(let c) => p.put(text@ref, c, v)\n        .None => ()\n" + SlotsUse, "")] // case-v
    [InlineData(SlotsPr + SlotsRun + "    var h = Option.Some(p.start(text@ref))\n    text = \"d\"\n    match h@uniq\n        .Some(let c) => p.put(text@ref, c, v)\n        .None => ()\n" + SlotsUse, "ComparisonLoanConflict_Kd text = \"d\"")] // case-i
    [InlineData(SlotsPr + SlotsRun + "    let s = Option.Some((p.start(text@ref), 3))\n    eat(s@move)\n" + SlotsUse, "")] // option-v
    [InlineData(SlotsPr + SlotsRun + "    let s = p.start(text@ref)\n    let f = func [s@move] () -> i32 => 3\n    let n = f()\n" + SlotsUse, "")] // closure-v
    [InlineData(SlotsPr + SlotsPut + "func outer<Q>(q: ref/Q, v: ref/i32 during c)\n    Q is Slots<ref/i32 during c>\n    run(q, v)\nfunc use(y: ref/i32 during b)\n    let p = Pr.init(y)\n    outer(p@ref, y)\n", "")] // nested-v
    [InlineData(FeedIt + FeedRun + "    eat(it@move)\n" + SlotsUse, "")] // iter-v
    [InlineData(FeedIt + FeedRun + "    text = \"d\"\n    eat(it@move)\n" + SlotsUse, "ComparisonLoanConflict_Kd text = \"d\"")] // iter-i
    [InlineData(SlotsAbstract, "")] // abstract-v
    [InlineData(SlotsInner, "")] // inner-v
    public void AnInstancesProjectionIsItsConformancesBinding(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));

    // SPEC 8.2.3, 10.8 (PLAN G2535): a projection that only a Type argument holds is the caller's own Type, read as the caller has it: mk's
    // result at Origins that its Constraint does not prove equal is refused at that call, and eat's T, that result's Type, adds no record
    // (before: the prototype read it as the conformance's binding, InternalInvariant_Kd at eat).
    [Fact]
    public void AProjectionThatATypeArgumentHoldsStaysTheCallers()
        => Assert.Equal(
            "UnprovenConstraint_Kd mk(p@ref, q@ref, n@ref)",
            Records(SlotsPr + "func mk<P>(p: ref/P, x: ref/string during t, v: ref/i32 during b) -> P.(Slots<ref/i32 during b>).Cur(t)\n    P is Slots<ref/i32 during b>\n    return p.start(x)\n" +
                "func use()\n    var q = \"q\"\n    var n: i32 = 1\n    let p = Pr.init(n@ref)\n    let d = mk(p@ref, q@ref, n@ref)\n    eat(d@move)\npublic func main() => ()\n"));
}
