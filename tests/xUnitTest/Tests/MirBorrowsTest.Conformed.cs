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

    // run at a Self whose U the caller leaves abstract.
    private const string SlotsAbstract = SlotsPr + """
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
    private const string SlotsInner = SlotsPr + """
        contract Other<U>
            associate X
        struct Qr {a}
            Self is Other<ref/i32 during a>
            associate X is ref/i32 during a
            internal let y: ref/i32 during a
        func run<P, Q>(p: ref/P, q: ref/Q, y: ref/i32 during b)
            Q is Other<ref/i32 during b>
            P is Slots<Q.(Other<ref/i32 during b>).X>
            var text = "abc"
            let s = p.start(text@ref)
        func use(p: ref/(Pr during b), q: ref/(Qr during c), y: ref/i32 during b)
            origin b == c
            run(p, q, y)

        """;

    // take's result, at its own b, is read out of the cursor, on a Self with a second Origin: the conformance alone relates b and s.a.
    private const string SlotsTake = """
        contract Take<T>
            associate Cur(source) for ref/string during source
            func first(self: ref/Self, text: ref/string during source, c: Self.Cur(source)) -> T
        struct Pt {a, e}
            Self is Take<ref/i32 during a>
            associate Cur(source) is (ref/i32 during a, ref/string during source)
            internal let y: ref/i32 during a
            internal let z: ref/i32 during e
            public func first(self: ref/Self, text: ref/string during source, c: (ref/i32 during a, ref/string during source)) -> ref/i32 during a => c.0
        func take<P>(p: ref/P, c: P.(Take<ref/i32 during b>).Cur(t), w: ref/i32 during b, x: ref/string during t) -> ref/i32 during b
            P is Take<ref/i32 during b>
            return p.first(x, c@move)
        func use(p: ref/Pt{s}, w: ref/i32 during b, n: uniq/i32 during b, x: ref/string during t)
            origin s.a == b
            let k: (ref/i32 during b, ref/string during t) = (n@follow@ref, x)
            let r = take(p, k, w, x)

        """;

    // SPEC 8.6.1, 8.3.3, 8.2.3 (PLAN G2535): run's `Slots<ref/i32 during b>` names run's b where the instance's Pr holds the caller's
    // Origin. Valid: a cursor started and written (l01, g2495's x-crash2-start-v); two caller Origins that a premise makes one (zc-v); the
    // cursor as a Case payload, written through it (case-v), in a Closure (closure-v); the projection handed on by a second generic body
    // (nested-v); a pair's target (pair-v); a Self with a part that the caller leaves abstract (abstract-v); a reference whose argument is
    // itself a projection, on a Self whose Origin only a premise relates (inner-v). Invalid: text written while the cursor that borrows it
    // is used later (case-i), at the write as any other loan; two Origins that nothing relates (zc-i), at the call, where the Constraint
    // is judged. Fail-before on dcdda7961, CheckFaulted_Kd: l01, zc-v, case-v, case-i, closure-v, nested-v, pair-v; abstract-v and inner-v
    // ended in InternalInvariant_Kd on 566f2013d. take-i and take-v guard the Loan, n's, that the image names at the conformance's Origin
    // and no longer at take's b (the same before).
    [Theory]
    [InlineData(SlotsPr + SlotsPut + SlotsUse, "")] // l01
    [InlineData(SlotsPr + SlotsPut + "func use(y: ref/i32 during b, z: ref/i32 during c)\n    origin b == c\n    let p = Pr.init(y)\n    run(p@ref, z)\n", "")] // zc-v
    [InlineData(SlotsPr + SlotsPut + "func use(y: ref/i32 during b, z: ref/i32 during c)\n    let p = Pr.init(y)\n    run(p@ref, z)\n", "UnprovenConstraint_Kd run(p@ref, z)")] // zc-i
    [InlineData(SlotsPr + SlotsRun + "    var h = Option.Some(p.start(text@ref))\n    match h@uniq\n        .Some(let c) => p.put(text@ref, c, v)\n        .None => ()\n" + SlotsUse, "")] // case-v
    [InlineData(SlotsPr + SlotsRun + "    var h = Option.Some(p.start(text@ref))\n    text = \"d\"\n    match h@uniq\n        .Some(let c) => p.put(text@ref, c, v)\n        .None => ()\n" + SlotsUse, "ComparisonLoanConflict_Kd text = \"d\"")] // case-i
    [InlineData(SlotsPr + SlotsRun + "    let s = p.start(text@ref)\n    let f = func [s@move] () -> i32 => 3\n    let n = f()\n" + SlotsUse, "")] // closure-v
    [InlineData(SlotsPr + SlotsPut + "func outer<Q>(q: ref/Q, v: ref/i32 during c)\n    Q is Slots<ref/i32 during c>\n    run(q, v)\nfunc use(y: ref/i32 during b)\n    let p = Pr.init(y)\n    outer(p@ref, y)\n", "")] // nested-v
    [InlineData(SlotsPr + "func run<s/P>(p: s/P, v: ref/i32 during b)\n    P is Slots<ref/i32 during b>\n    s is ref\n    var text = \"abc\"\n    var s = p.start(text@ref)\n    p.put(text@ref, s@uniq, v)\n" + SlotsUse, "")] // pair-v
    [InlineData(SlotsAbstract, "")] // abstract-v
    [InlineData(SlotsInner, "")] // inner-v
    [InlineData(SlotsTake + "    n@follow = 2\n    let z = r@follow\n", "ComparisonLoanConflict_Kd n@follow = 2")] // take-i
    [InlineData(SlotsTake + "    let z = r@follow\n    n@follow = 2\n", "")] // take-v
    public void AnInstancesProjectionIsItsConformancesBinding(string source, string expected)
        => Assert.Equal(expected, Records(source + "public func main() => ()\n"));
}
