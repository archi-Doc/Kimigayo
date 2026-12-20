// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a value a call retains reaches (SPEC 15.6 Holders, 15.6.4; PLAN G147 (8)): the guards of G147's false errors, the twins that
/// a fix must keep rejected, each labelled from the SPEC.</summary>
public sealed partial class MirBorrowsTest
{
    // Holders a call constructs over its argument, and `make`, which borrows past the argument's referent: all three have the row
    // `result {0 Value}`. `swapOut` returns the old value beside its argument, `passBoth` a Tuple of concrete Types, and `hold` its argument.
    private const string RetainedShapes = """
        struct HeldBox<E>
            public var item: E
            public init(item: E) => self.item = item@move
        struct HeldCell<E> {a}
            public var link: uniq/E during a
            public init(link: uniq/E during a) => self.link = link@move
        group Past
            public func make<E>(link: uniq/(uniq/E during b) during a) -> HeldCell<E> during a
                return HeldCell<E>.init(link: link@follow@follow@uniq)
            public func swapOut<E>(link: uniq/E during a, with: E) -> (E, uniq/E during a)
                let old = Kimi.Intrinsics.exchange(link, with: with@move)
                return (old@move, link)
        func passBoth(item: (uniq/(uniq/i32 during q) during l, uniq/(uniq/i32 during q) during p)) -> (uniq/(uniq/i32 during q) during l, uniq/(uniq/i32 during q) during p)
            return item@move
        func hold<F>(f: F) -> F => f@move

        """;

    // SPEC 15.6, 15.6.3: a write that reaches a parameter's referent stores into storage the body does not own, whose values may be used
    // after every point, so `v@follow = x` errs: a borrow the callee formed past the argument's referent (pastBad, whose row is that of a
    // holder over the argument itself, so no rule over the rows alone tells it from G147's false errors), a second follow (secondBad), a
    // Value that is the parameter's reference (movedBad), a Reborrow through it (reborrowBad), a Tuple holding one beside a local borrow
    // (tupleBad; its callee is concrete, since a generic one adds a false error at `local`'s storage end), the uniq case of a pair layer
    // (pairBad), a read kept beside the argument, the old value `exchange` returns (swapBad). A holder that keeps the written value errs by
    // liveness: Moved into a parameter's referent (escapedBad), used below (usedBad). A read through a Reborrow carries what it reaches, not
    // the Reborrow's Loan (readOk), and a Closure's result that holds nothing (concreteOk) or is unused below (unusedOk) conflicts with
    // nothing.
    [Fact]
    public void AWriteThroughARetainedValueErrsWhereItReachesTheContent()
        => Assert.Equal(
            [
                "pastBad: v@follow = x", "secondBad: v@follow = x", "movedBad: v@follow = x", "reborrowBad: v@follow = x",
                "tupleBad: v@follow = x", "pairBad: v@follow = x", "escapedBad: v@follow = x", "usedBad: v@follow = x",
                "swapBad: v@follow = x",
            ],
            Problems(RetainedShapes + """
                func pastBad<T>(value: uniq/T during q, other: uniq/(uniq/T during q) during p, x: T) -> ()
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    var cell = Past.make(slot@uniq)
                    let child = v
                    cell.link@follow = child@move
                    _ = slot@follow
                    v@follow = x
                func secondBad<T>(value: uniq/T during q, other: uniq/(uniq/T during q) during p, x: T) -> ()
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    var box = HeldBox<uniq/(uniq/(uniq/T during q) during p)>.init(item: slot@uniq)
                    let child = v
                    box.item@follow@follow = child@move
                    _ = slot@follow
                    v@follow = x
                func movedBad(value: uniq/i32 during q, other: uniq/(uniq/i32 during q) during p, x: i32) -> ()
                    var v = value@move
                    var slot = other@move
                    var box = HeldBox<uniq/(uniq/i32 during q) during p>.init(item: slot@move)
                    let child = v
                    box.item@follow = child@move
                    v@follow = x
                func reborrowBad(value: uniq/i32 during q, other: uniq/(uniq/i32 during q) during p, x: i32) -> ()
                    var v = value@move
                    var slot = other@move
                    var cell = HeldCell<uniq/i32 during q>.init(link: slot@follow@uniq)
                    let child = v
                    cell.link@follow = child@move
                    v@follow = x
                func tupleBad(value: uniq/i32 during q, w: uniq/i32 during q, w2: uniq/(uniq/i32 during q) during p, x: i32) -> ()
                    var v = value@move
                    var local = w@move
                    var t = (local@uniq, w2@move)
                    var kept = passBoth(t@move)
                    let child = v
                    kept.1@follow = child@move
                    v@follow = x
                func pairBad<s/T>(value: s/T during q, other: uniq/(s/T during q) during p, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    var cell = HeldCell<s/T during q>.init(link: slot@follow@uniq)
                    let child = v
                    cell.link@follow = child@move
                    _ = slot@follow
                    v@follow = x
                func escapedBad(value: uniq/i32 during q, other: uniq/i32 during q, out: uniq/(uniq/i32 during q) during p, x: i32) -> ()
                    var v = value@move
                    var slot = other@move
                    var cell = HeldCell<uniq/i32 during q>.init(link: slot@uniq)
                    let child = v
                    cell.link@follow = child@move
                    out@follow = slot@move
                    v@follow = x
                func usedBad(value: uniq/i32 during q, other: uniq/i32 during q, x: i32) -> uniq/i32 during q
                    var v = value@move
                    var slot = other@move
                    var cell = HeldCell<uniq/i32 during q>.init(link: slot@uniq)
                    let child = v
                    cell.link@follow = child@move
                    v@follow = x
                    return slot@move
                func swapBad(value: uniq/i32 during q, other: Option<uniq/(uniq/i32 during q) during p>, x: i32) -> ()
                    var v = value@move
                    var slot = other@move
                    var pair = Past.swapOut(slot@uniq, .None)
                    let child = v
                    match pair.0@move
                        .Some(let r) => r@follow = child@move
                        .None => ()
                    v@follow = x
                func readOk<s/T>(value: s/T, x: T) -> T
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    v@follow = x
                    let c = v
                    let r = c@follow
                    let kept = hold(v)
                    _ = kept@follow
                    return r
                func concreteOk(value: uniq/i32) -> i32
                    var v = value@move
                    var h = func [v] () -> i32
                        return v@follow
                    let r = h()
                    let kept = hold(v)
                    _ = kept@follow
                    return r
                func unusedOk<s/T>(value: s/T, x: T) -> T
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var h = func [v] () -> T
                        return v@follow
                    let r = h()
                    _ = r
                    let kept = hold(v)
                    _ = kept@follow
                    return x
                """));

    // SPEC 15.6.4 (PLAN G2411): a call keeps the Loans that an abstract part of its argument carries where the premises relate that part's
    // Origins to the result's. Safe code read freed memory on 58e8f2c98 (77 for 5, native): `gc` hands out the borrow of `values` that the
    // Box in `z` holds, as the well-formed `w` lets it; `z` by value, behind a borrow and behind one that a Field alone writes. The twins
    // write after the last use of the result.
    [Theory]
    [InlineData("U", "z", "v@move", false, "values@follow[0] = 77")]
    [InlineData("U", "z", "v@move", true, "")]
    [InlineData("ref/U", "z@follow", "v@ref", false, "values@follow[0] = 77")]
    [InlineData("ref/U", "z@follow", "v@ref", true, "")]
    [InlineData("R<U> during l", "z.d@follow", "R<V>.init(v@ref)", false, "values@follow[0] = 77")]
    [InlineData("R<U> during l", "z.d@follow", "R<V>.init(v@ref)", true, "")]
    public void ACallKeepsWhatAnAbstractArgumentCarries(string input, string part, string argument, bool late, string subject)
    {
        var (gone, write, use) = (argument == "v@move" ? string.Empty : "    eat(v@move)\n", "    values@follow[0] = 77\n", "    eat(k)\n");
        Assert.Equal(
            subject.Length == 0 ? string.Empty : $"ComparisonLoanConflict_Kd {subject}",
            Records(
                "func eat<T>(t: T) => ()\nstruct R<T> {b}\n    public let d: ref/T during b\n    public init(d: ref/T during b) => self.d = d\n" +
                "contract Into\n    func into(self: ref/Self, w: Option<ref/Self during x>, x: ref/i32) -> ref/i32 during x\ncontract Mk<T>\n    func mk(v: T) -> Self\n" +
                $"func gc<U>(x: ref/i32 during q, w: Option<R<U> during q>, z: {input}) -> ref/i32 during q\n    U is Into\n    return {part}.into(.None, x)\n" +
                "func use<V>(values: uniq/Array<i32> during b, x: ref/i32 during b)\n    V is Into\n    V is Mk<ref/i32 during b>\n" +
                $"    let v = V.mk(values@follow[0]@ref)\n    let k = gc<V>(x, .None, {argument})\n{gone}{(late ? use + write : write + use)}public func main() => ()\n"));
    }

    // The same for `Owned`, SPEC 15.6.4's ownedCapture: a result at any Origin may keep what it borrows of an Owned part, so `t`, whose Type
    // holds one beside the Loan of `m`, is kept where the callee's clause, the caller's alone, or the caller's at a call of itself states it,
    // and where a Closure captures the part by `ref` or `uniq`. Without a premise and by value (O-907) nothing is kept. Fail-before on
    // 58e8f2c98: each row with a record had none.
    [Theory]
    [InlineData("func g<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is Owned\n    let c = func [z@ref] (y: ref/i32 during q) -> ref/i32 during q => y\n    return c(x)\n", "ComparisonLoanConflict_Kd U")]
    [InlineData("func g<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    let c = func [z@ref] (y: ref/i32 during q) -> ref/i32 during q => y\n    return c(x)\n", "")]
    [InlineData("func g<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is Owned\n    let c = func [z@move] (y: ref/i32 during q) -> ref/i32 during q => y\n    return c(x)\n", "")]
    [InlineData("func g<U>(x: ref/i32 during q, z: U) -> ref/i32 during q\n    U is Owned\n    var a = z@move\n    let c = func [a@uniq] (y: ref/i32 during q) -> ref/i32 during q => y\n    return c(x)\n", "ComparisonLoanConflict_Kd var a = z@move")]
    [InlineData("func rd<U>(b: ref/(Two<U> during c), x: ref/i32 during q) -> ref/i32 during q\n    U is Owned\n    return x\nfunc g<U>(u: U, m: uniq/i32, x: ref/i32)\n    U is Owned\nBODY", "ComparisonLoanConflict_Kd m@follow = 2")]
    [InlineData("func rd<U>(b: ref/(Two<U> during c), x: ref/i32 during q) -> ref/i32 during q => x\nfunc g<U>(u: U, m: uniq/i32, x: ref/i32)\n    U is Owned\nBODY", "ComparisonLoanConflict_Kd m@follow = 2")]
    [InlineData("func rd<U>(b: ref/(Two<U> during c), x: ref/i32 during q) -> ref/i32 during q => x\nfunc g<U>(u: U, m: uniq/i32, x: ref/i32)\nBODY", "")]
    [InlineData("func rd<W, U>(b: ref/(Two<W> during c), x: ref/i32 during q, u: U, m: uniq/i32) -> ref/i32 during q\n    U is Owned\n    var w = 3\n    let t = Two<U>.init(u@move, m@follow@ref)\n    let k = rd<U, i32>(t@ref, x, 0, w@uniq)\n    eat(t@move)\n    m@follow = 2\n    eat(k)\n    return x\n", "ComparisonLoanConflict_Kd m@follow = 2")]
    [InlineData("func rd<W, U>(b: ref/(Two<W> during c), x: ref/i32 during q, u: U, m: uniq/i32) -> ref/i32 during q\n    var w = 3\n    let t = Two<U>.init(u@move, m@follow@ref)\n    let k = rd<U, i32>(t@ref, x, 0, w@uniq)\n    eat(t@move)\n    m@follow = 2\n    eat(k)\n    return x\n", "")]
    public void ACallKeepsWhatAnOwnedPartCarries(string program, string records)
        => Assert.Equal(records, Records(
            "func eat<T>(t: T) => ()\nstruct Two<U> {c}\n    public var u: U\n    public var r: ref/i32 during c\n    public init(u: U, r: ref/i32 during c)\n        self.u = u@move\n        self.r = r\n" +
            program.Replace("BODY", "    let t = Two<U>.init(u@move, m@follow@ref)\n    let k = rd(t@ref, x)\n    eat(t@move)\n    m@follow = 2\n    eat(k)\n", StringComparison.Ordinal) +
            "public func main() => ()\n"));
}
