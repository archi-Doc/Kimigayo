// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>A5-F7's rule (SPEC 15.8.2, 7.7.2, 7.7.3, 15.6.4; docs/dev/DECISIONS.md R4-M126, R4-M148): a Closure call is a receiver call. Its
/// contract's input 0 is its call receiver, the callee operand, a store into which takes W as any argument's does; its result follows the
/// contract's rows; and a call whose receiver is by case acquires its callee in each view as the view's case admits (PLAN G13).</summary>
public sealed partial class MirBorrowsTest
{
    private const string LabelTypes =
        "contract Slot<V>|    func put(self: uniq/Self, value: V)|    func show(self: ref/Self)|struct Label {origin a}|    Self is Slot<ref{a}/string>|    public var text: Option<ref{a}/string>|" +
        "    public init() => self.text = .None|    public func put(self: uniq/Self, value: ref{a}/string) => self.text = .Some(value)|    public func show(self: ref/Self)|" +
        "        match self.text|            .Some(let t) => Console.writeLine(t)|            .None => ()|func one<X, F>(slot: uniq/X, fill: ref/F)|    F is Callable<(uniq/X) -> ()>|    fill(slot)|" +
        "func turn<X, F>(slot: uniq/X, fill: uniq/F)|    F is Callable<uniq, (uniq/X) -> ()>|    fill(slot)|" +
        "func each<X, F>(slots: uniq/Array<X>, fill: uniq/F)|    F is Callable<uniq, (uniq/X) -> ()>|    for slot in slots@follow@uniq => fill(slot)|" +
        "func every<X, F>(slots: uniq/Array<X>, fill: ref/F)|    F is Callable<(uniq/X) -> ()>|    for slot in slots@follow@uniq => fill(slot)|";

    private const string LabelJob =
        "struct Job<F>|    public var run: F|    public init(run: F) => self.run = run@move|" +
        "func runAll<X, F>(slots: uniq/Array<X>, job: uniq/Job<F>)|    F is Callable<uniq, (uniq/X) -> ()>|    for slot in slots@follow@uniq => job.run(slot)|";

    // SPEC 15.8.2, 15.6.4 (rule R, PLAN G3008): an argument that enters a Closure's call at an Origin of the environment is kept there, whatever
    // the body does with it, and a local's region is one with its candidate in a nested body. The four forms of the difference ledger
    // (exchangeBad, blockBad, holderBad, holderMovedBad), a captured parameter (slotBad, slotMovedBad), a captured local whose region is
    // the parameter's `x`, by a `let` binding (letBad), an unwritten `var` binding (varBad) and SPEC 15.8.2's `update` with `value` written
    // `{x}` (updateNamedBad) or with its commented line (updateBad), and a Closure called through a reference (refStoreBad,
    // refExchangeBad, refTwiceBad: the receiver read through one Semantics layer) keep the argument's Loan in the environment, as a direct
    // call storing a captured value through a captured exclusive referent keeps that value's Loan in the referent (directStoreBad,
    // directStoreTypedBad: PLAN G269's class B), where the dev MIR accepted them all. The capture's own exclusive Loan on holder or slot
    // stands at the Origin of the capture's layer, and the Closure is not used after, so the read of `holder` or `slot` after the call is
    // valid, and the i32 it gives carries no Loan. blockBad's captured `let start` is written `{r}`: unwritten, its slot is its
    // own region (PLAN G492-a (ii)), fixed in the Closure body, whose store is then Unknown before any Loan is followed
    // (InputDependentValueCallTest.AFixedInputIsNoPerCallInput).
    // A Closure captured into another Closure is read as its body sees it too (nestedVarStoreBad: the `var` local's own Type names the
    // Origins its initializer infers, so its store into `last` was lost on the dev MIR and at 5c5d47ff2; BU's review B1).
    // SPEC 15.8.2's `update` (updateOk: copyOut's `value` has an Origin of the call), a read before the write (exchangeOk), a referent no
    // later use reads (directStoreOk, directStoreTypedOk) and a Closure no later use reads (setOk, nestedVarStoreOk) are valid: an
    // environment's Origins are the Closure's own, and `{x}` only bounds them, so no Loan reaches x itself.
    [Fact]
    public void AClosureCallStoresIntoItsReceiver()
        => Assert.Equal(
            ["exchangeBad: z@follow = 42", "blockBad: let y: i32 = 5", "holderBad: z@follow = 42", "holderMovedBad: z@follow = 42",
                "slotBad: z@follow = 42", "slotMovedBad: z@follow = 42", "letBad: z@follow = 42", "varBad: z@follow = 42",
                "updateNamedBad: z@follow = 42", "updateBad: z@follow = 42", "updateBad: z@follow = 43", "refStoreBad: z@follow = 42",
                "refExchangeBad: z@follow = 42", "refTwiceBad: z@follow = 42", "directStoreBad: let short = 2",
                "directStoreTypedBad: let short = 2", "nestedVarStoreBad: z@follow = 42"],
            Problems("""
                func exchangeBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var state: ref{x}/i32 = x
                    var exchange = func [var state] (value: ref{x}/i32) -> ref{x}/i32
                        let old = state
                        state = value
                        return old
                    _ = exchange(z@follow@ref)
                    let result = exchange(x)
                    z@follow = 42
                    return result@follow
                func exchangeOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var state: ref{x}/i32 = x
                    var exchange = func [var state] (value: ref{x}/i32) -> ref{x}/i32
                        let old = state
                        state = value
                        return old
                    _ = exchange(z@follow@ref)
                    let result = exchange(x)
                    let n = result@follow
                    z@follow = 42
                    return n
                func blockBad() -> i32
                    let x: i32 = 4
                    let r = x@ref
                    let start: ref{r}/i32 = r
                    var c = func [var start] (n: ref{r}/i32) -> ref{r}/i32
                        let old = start
                        start = n
                        return old
                    if x > 0
                        let y: i32 = 5
                        c(y@ref)
                    let z = c(r)
                    return z@follow
                func holderBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var holder: ref{x}/i32 = x
                    var store = func [holder@uniq] (b: ref{x}/i32) -> i32
                        holder@follow = b
                        return 0
                    store(z@follow@ref)
                    z@follow = 42
                    return holder@follow
                func holderMovedBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var holder: ref{x}/i32 = x
                    var store = func [holder@uniq] (b: ref{x}/i32) -> i32
                        holder@follow = b
                        return 0
                    store@move(z@follow@ref)
                    z@follow = 42
                    return holder@follow
                func slotBad(z: uniq/i32, x: ref/i32, slot: uniq/ref{x}/i32) -> i32
                    z outlives x
                    var store = func [slot@move] (b: ref{x}/i32) -> i32
                        slot@follow = b
                        return 0
                    store(z@follow@ref)
                    z@follow = 42
                    return 0
                func slotMovedBad(z: uniq/i32, x: ref/i32, slot: uniq/ref{x}/i32) -> i32
                    z outlives x
                    var store = func [slot@move] (b: ref{x}/i32) -> i32
                        slot@follow = b
                        return 0
                    store@move(z@follow@ref)
                    z@follow = 42
                    return 0
                func letBad(z: uniq/i32, x: ref/i32, w: uniq/i32) -> i32
                    z outlives x
                    let r: ref{x}/i32 = x
                    var c = func [r, w] (v: ref{x}/i32) -> i32
                        w@follow = v@follow
                        return r@follow
                    _ = c(z@follow@ref)
                    z@follow = 42
                    return c(x)
                func varBad(z: uniq/i32, x: ref/i32, w: uniq/i32) -> i32
                    z outlives x
                    let r: ref{x}/i32 = x
                    var c = func [var r, w] (v: ref{x}/i32) -> i32
                        w@follow = v@follow
                        return r@follow
                    _ = c(z@follow@ref)
                    z@follow = 42
                    return c(x)
                func setOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var state: ref{x}/i32 = x
                    var set = func [var state] (value: ref{x}/i32) => state = value
                    set(z@follow@ref)
                    z@follow = 42
                    return 0
                func updateOk(z: uniq/i32, x: ref/i32, out: uniq/i32)
                    z outlives x
                    var copyOut = func [x, out] (value: ref/i32) => out@follow = value@follow + x@follow
                    copyOut(z@follow@ref)
                    z@follow = 42
                    copyOut(x)
                    var last: ref{x}/i32 = x
                    var remember = func [var last] (value: ref{x}/i32) => last = value
                    remember(z@follow@ref)
                    remember(x)
                func updateNamedBad(z: uniq/i32, x: ref/i32, out: uniq/i32)
                    z outlives x
                    let first: ref{x}/i32 = x
                    var copyOut = func [first, out] (value: ref{x}/i32) => out@follow = value@follow + first@follow
                    copyOut(z@follow@ref)
                    z@follow = 42
                    copyOut(x)
                    var last: ref{x}/i32 = x
                    var remember = func [var last] (value: ref{x}/i32) => last = value
                    remember(z@follow@ref)
                    remember(x)
                func updateBad(z: uniq/i32, x: ref/i32, out: uniq/i32)
                    z outlives x
                    let first: ref{x}/i32 = x
                    var copyOut = func [first, out] (value: ref{x}/i32) => out@follow = value@follow + first@follow
                    copyOut(z@follow@ref)
                    z@follow = 42
                    copyOut(x)
                    var last: ref{x}/i32 = x
                    var remember = func [var last] (value: ref{x}/i32) => last = value
                    remember(z@follow@ref)
                    z@follow = 43
                    remember(x)
                func refStoreBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var holder: ref{x}/i32 = x
                    var store = func [holder@uniq] (b: ref{x}/i32) -> i32
                        holder@follow = b
                        return 0
                    let u = store@uniq
                    u(z@follow@ref)
                    z@follow = 42
                    return holder@follow
                func refExchangeBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var state: ref{x}/i32 = x
                    var exchange = func [var state] (value: ref{x}/i32) -> ref{x}/i32
                        let old = state
                        state = value
                        return old
                    let u = exchange@uniq
                    _ = u(z@follow@ref)
                    let result = u(x)
                    z@follow = 42
                    return result@follow
                func refTwiceBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var holder: ref{x}/i32 = x
                    var store = func [holder@uniq] (b: ref{x}/i32) -> i32
                        holder@follow = b
                        return 0
                    let u = store@uniq
                    let v = u@follow@uniq
                    v(z@follow@ref)
                    z@follow = 42
                    return holder@follow
                func directStoreBad() -> i32
                    let long = 1
                    var slot = long@ref
                    if true
                        let short = 2
                        let sq = short@ref
                        var c = func [sq, slot@uniq] (p: Option<ref{slot}/ref{sq}/i32>) -> i32
                            slot@follow = sq
                            return 0
                        let n = c(Option.None)
                    return slot@follow
                func directStoreOk() -> i32
                    let long = 1
                    var slot = long@ref
                    if true
                        let short = 2
                        let sq = short@ref
                        var c = func [sq, slot@uniq] (p: Option<ref{slot}/ref{sq}/i32>) -> i32
                            slot@follow = sq
                            return 0
                        let n = c(Option.None)
                    return 0
                func directStoreTypedBad() -> i32
                    let long = 1
                    var slot = long@ref
                    if true
                        let short = 2
                        let sq = short@ref
                        var c = func [sq, slot@uniq] (p: Option<ref{slot}/ref{sq}/i32>) -> i32
                            slot@follow = sq
                            return 0
                        let none: Option<ref{slot}/ref{sq}/i32> = Option.None
                        let n = c(none)
                    return slot@follow
                func directStoreTypedOk() -> i32
                    let long = 1
                    var slot = long@ref
                    if true
                        let short = 2
                        let sq = short@ref
                        var c = func [sq, slot@uniq] (p: Option<ref{slot}/ref{sq}/i32>) -> i32
                            slot@follow = sq
                            return 0
                        let none: Option<ref{slot}/ref{sq}/i32> = Option.None
                        let n = c(none)
                    return 0
                func nestedVarStoreBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var last: ref{x}/i32 = x
                    var remember = func [var last] (value: ref{x}/i32) -> ref{x}/i32
                        let old = last
                        last = value
                        return old
                    var outer = func [var remember@move] (b: ref{x}/i32) -> ref{x}/i32 => remember(b)
                    _ = outer(z@follow@ref)
                    z@follow = 42
                    let r = outer(x)
                    return r@follow
                func nestedVarStoreOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var last: ref{x}/i32 = x
                    var remember = func [var last] (value: ref{x}/i32) -> ref{x}/i32
                        let old = last
                        last = value
                        return old
                    var outer = func [var remember@move] (b: ref{x}/i32) -> ref{x}/i32 => remember(b)
                    _ = outer(z@follow@ref)
                    z@follow = 42
                    return 0
                """));

    // SPEC 15.8.2, 15.6.4: a Closure call's result follows its contract's rows: a parameter's (resultArgumentOk, where the dev MIR's
    // temporary rule carried the whole environment into the result and erred at `n = 5`), the receiver's content for a capture's Origin
    // (localBad, byRefBad, fixedBad, which the temporary rule alone rejected), and a fixed signature Origin through the
    // argument (signatureResultBad) or a capture the Origin or a premise relates to it (signatureCaptureBad, signaturePremiseBad): the
    // receiver's atoms are its environment's parts, and a Loan a fixed signature Origin carries reaches the result through those rows
    // (DECISIONS R4-M148; the Closure Type's fixed signature Origins, SPEC 15.2.3, are F1's); a Closure captured into another, from a `var`
    // local whose Type names its initializer's inferred Origins, is read as its body sees it (nestedVarResultBad, which the dev MIR's
    // temporary rule rejected and 5c5d47ff2 accepted, BU's review B1), also through a Consuming receiver, by value (nestedConsumingBad,
    // likewise). A Function value keeps C8's contract, with no receiver input (functionBad, functionOk). V from B1a (S2-h2: a raw layer is
    // no borrow in what may retain it): rawBad's and rawTupleBad's results hold nothing through p's raw layer, so `y = 5` is valid.
    [Fact]
    public void AClosureCallsResultFollowsItsRows()
        => Assert.Equal(
            ["localBad: n = 5", "byRefBad: n = 5", "fixedBad: x@follow = 5", "signatureResultBad: z@follow = 42",
                "signatureCaptureBad: z@follow = 42", "signaturePremiseBad: z@follow = 42", "functionBad: n = 5",
                "nestedVarResultBad: z@follow = 42", "nestedConsumingBad: z@follow = 42"],
            Problems("""
                func usep2<T>(p: raw/T) => ()
                func resultArgumentOk() -> i32
                    var n: i32 = 1
                    let m: i32 = 2
                    let r = n@ref
                    let c = func [r] (b: ref/i32) -> ref{b}/i32 => b
                    let v = c(m@ref)
                    n = 5
                    return v@follow
                func localBad() -> i32
                    var n: i32 = 1
                    let rv = n@ref
                    let f = func [rv] () => rv
                    let r = f()
                    n = 5
                    return r@follow
                func localOk() -> i32
                    var n: i32 = 1
                    let rv = n@ref
                    let f = func [rv] () => rv
                    let r = f()
                    let k = r@follow
                    n = 5
                    return k
                func byRefBad() -> i32
                    var n: i32 = 1
                    let rv = n@ref
                    let f = func [rv] () => rv
                    let h = f@ref
                    let r = h()
                    n = 5
                    return r@follow
                func fixedBad(x: uniq/i32) -> i32
                    let rv: ref{x}/i32 = x@follow@ref
                    let f = func [rv] () => rv
                    let r = f()
                    x@follow = 5
                    return r@follow
                func rawBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let p = w@raw@raw/u8
                    let f = func [p] () => p
                    let q = f()
                    y = 5
                    usep2(q)
                func rawTupleBad()
                    var y: i32 = 1
                    var w: ref/i32 = y@ref
                    let p = w@raw@raw/u8
                    let f = func [p] () => (p, 1)
                    let q = f()
                    y = 5
                    usep2(q.0)
                func signatureResultBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let f = func (b: ref{x}/i32) -> ref{x}/i32 => b
                    let r = f(z@follow@ref)
                    z@follow = 42
                    return r@follow
                func signatureResultOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let f = func (b: ref{x}/i32) -> ref{x}/i32 => b
                    let r = f(z@follow@ref)
                    let n = r@follow
                    z@follow = 42
                    return n
                func signatureCaptureBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let r: ref{x}/i32 = z@follow@ref
                    let f = func [r] () -> ref{x}/i32 => r
                    let v = f()
                    z@follow = 42
                    return v@follow
                func signatureCaptureOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let r: ref{x}/i32 = z@follow@ref
                    let f = func [r] () -> ref{x}/i32 => r
                    let v = f()
                    let n = v@follow
                    z@follow = 42
                    return n
                func signaturePremiseBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let r: ref{z}/i32 = z@follow@ref
                    let f = func [r] () -> ref{x}/i32 => r
                    let v = f()
                    z@follow = 42
                    return v@follow
                func signaturePremiseOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let r: ref{z}/i32 = z@follow@ref
                    let f = func [r] () -> ref{x}/i32 => r
                    let v = f()
                    let n = v@follow
                    z@follow = 42
                    return n
                func functionBad(g: (ref/i32) -> ref/i32) -> i32
                    var n: i32 = 1
                    let r = g(n@ref)
                    n = 5
                    return r@follow
                func functionOk(g: (ref/i32) -> ref{a}/i32, a: ref/i32) -> i32
                    var n: i32 = 1
                    let r = g(n@ref)
                    n = 5
                    return r@follow
                func nestedVarResultBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let r: ref{x}/i32 = z@follow@ref
                    var get = func [r] () -> ref{x}/i32 => r
                    let outer = func [get@move] () -> ref{x}/i32 => get()
                    let v = outer()
                    z@follow = 42
                    return v@follow
                func nestedVarResultOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let r: ref{x}/i32 = z@follow@ref
                    var get = func [r] () -> ref{x}/i32 => r
                    let outer = func [get@move] () -> ref{x}/i32 => get()
                    let v = outer()
                    let n = v@follow
                    z@follow = 42
                    return n
                func nestedConsumingBad(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let r: ref{x}/i32 = z@follow@ref
                    var get = func [r] () -> ref{x}/i32 => r
                    let outer = func [get@move] () -> ref{x}/i32 => get@move()
                    let v = outer@move()
                    z@follow = 42
                    return v@follow
                func nestedConsumingOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    let r: ref{x}/i32 = z@follow@ref
                    var get = func [r] () -> ref{x}/i32 => r
                    let outer = func [get@move] () -> ref{x}/i32 => get@move()
                    let v = outer@move()
                    let n = v@follow
                    z@follow = 42
                    return n
                """));

    // SPEC 15.8.2, 15.6.4, 7.7.3 (DECISIONS R4-M152, R4-M126 P8, P9): a result over the environment is bound, R1's located Unsupported_Kd
    // gone from Binding (the old analysis's gate kept it until H5). A result naming the receiver ρ takes the acquisition's
    // Origin and carries the receiver's Loan, so the Closure's Move (envMoveBad), a second Exclusive call (envTwiceBad) and the end of a
    // temporary receiver (temporaryBad, movedTemporaryBad) conflict while it lives, as does a write of what a read through the receiver
    // reaches (envReadBad); a Reborrow through a captured `uniq` is contained in ρ too (reborrowBad, sharedThroughUniqBad), while one under a
    // Consuming receiver keeps the capture's Origin (consumingOk, consumingTypedOk) and its parent Loans (consumingBad); a moved-out capture
    // is the capture's value (movedOk), carrying the Loans of that capture (movedBad) and none of another's (movedApartOk; SPEC 15.6). Each valid twin uses the result first (envOk,
    // reborrowOk, sharedThroughUniqOk, movedTemporaryOk); a nested Closure called in its maker's body (nestedCallOk) and a returned Closure
    // left uncalled (returnedOk) are valid.
    [Fact]
    public void AClosureCallsResultOverItsEnvironmentFollowsItsReceiver()
        => Assert.Equal(
            ["envMoveBad: get", "envTwiceBad: bump", "envReadBad: y = 5", "reborrowBad: c", "sharedThroughUniqBad: c", "consumingBad: x = 5",
                "movedBad: x = 5", "temporaryBad: (", "movedTemporaryBad: c@move"],
            Problems("""
                func drop1(s: string) => ()
                func envOk()
                    let n: i32 = 4
                    let get = func [n] () => n@ref
                    let v = get()
                    inspect(v)
                func envMoveBad()
                    let n: i32 = 4
                    let get = func [n] () => n@ref
                    let v = get()
                    let moved = get@move
                    inspect(v)
                func envTwiceBad()
                    let n: i32 = 4
                    var bump = func [var n] ()
                        n += 1
                        return n@ref
                    let a = bump()
                    let b = bump()
                    inspect(a)
                func envReadBad()
                    let n: i32 = 4
                    var y: i32 = 2
                    let r = y@ref
                    let get = func [n, r] () => n@ref
                    let v = get()
                    y = 5
                    inspect(v)
                func reborrowBad()
                    var x: i32 = 1
                    let u = x@uniq
                    var c = func [u] () => u
                    let a = c()
                    let m = c@move
                    a@follow = 2
                func reborrowOk()
                    var x: i32 = 1
                    let u = x@uniq
                    var c = func [u] () => u
                    let a = c()
                    a@follow = 2
                    let m = c@move
                func sharedThroughUniqBad()
                    var x: i32 = 1
                    let u = x@uniq
                    let c = func [u] () => u@follow@ref
                    let a = c()
                    let m = c@move
                    inspect(a)
                func sharedThroughUniqOk()
                    var x: i32 = 1
                    let u = x@uniq
                    let c = func [u] () => u@follow@ref
                    let a = c()
                    inspect(a)
                    let m = c@move
                func consumingTypedOk()
                    var x: i32 = 1
                    let u = x@uniq
                    let t = "a"
                    let c = func [u, t@move] () -> uniq{u}/i32
                        drop1(t@move)
                        return u
                    let a = c@move()
                    a@follow = 3
                func consumingOk()
                    var x: i32 = 1
                    let u = x@uniq
                    let t = "a"
                    let c = func [u, t@move] ()
                        drop1(t@move)
                        return u
                    let a = c@move()
                    a@follow = 3
                func consumingBad()
                    var x: i32 = 1
                    let u = x@uniq
                    let t = "a"
                    let c = func [u, t@move] ()
                        drop1(t@move)
                        return u
                    let a = c@move()
                    x = 5
                    a@follow = 3
                func movedOk()
                    var x: i32 = 1
                    let u = x@uniq
                    let c = func [u] () => u@move
                    let a = c@move()
                    a@follow = 3
                func movedBad()
                    var x: i32 = 1
                    var y: i32 = 2
                    let u = x@uniq
                    let r = y@ref
                    let c = func [u, r] () => u@move
                    let a = c@move()
                    x = 5
                    a@follow = 3
                func movedApartOk()
                    var x: i32 = 1
                    var y: i32 = 2
                    let u = x@uniq
                    let r = y@ref
                    let c = func [u, r] () => u@move
                    let a = c@move()
                    y = 5
                    a@follow = 3
                func temporaryBad()
                    let n: i32 = 7
                    let r = (func [n] () => n@ref)()
                    let s = r@follow
                func movedTemporaryBad()
                    var x: i32 = 1
                    let u = x@uniq
                    var c = func [u] () => u
                    let a = c@move()
                    a@follow = 2
                func movedTemporaryOk()
                    var x: i32 = 1
                    let u = x@uniq
                    var c = func [u] () => u
                    c@move()@follow = 2
                func nestedCallOk() -> i32
                    var x: i32 = 1
                    let u = x@uniq
                    var outer = func [u] () -> i32
                        let i = func [u] () => u@move
                        let p = i@move()
                        p@follow = 2
                        return 0
                    return outer()
                func returnedOk()
                    let n = 7
                    let outer = func [n] () => func [n@ref] () => n
                    let inner = outer()
                """));

    // SPEC 15.8.2, 7.7.2 (DECISIONS R4-M152, R4-M123 F3; PLAN G273): the maker's calls of a returned Closure bind and carry its receiver's
    // Loan, and the returned Closures' own calls bind with the maker call's images (ClosureResultOriginTest's G273 rows), so the second
    // Exclusive `outer()` conflicts while the first one's Closure lives (n1).
    [Fact]
    public void AClosureReturnedFromAClosureCallKeepsItsMakersReceiverLoan()
        => Assert.Equal(["n1: outer"], Problems("""
            func n1()
                var x: i32 = 1
                let u = x@uniq
                var outer = func [u] () => func [u] () => u@move
                let a = outer()
                let b = outer()
                let pa = a@move()
                let pb = b@move()
                pa@follow = 1
                pb@follow = 2
            """));

    // SPEC 7.7.3 (PLAN G13): a call whose Closure receiver is by case acquires its callee in each view as the view's case admits (a
    // case branch, MirBuilder.Calls): exclusively where `value` Reborrows (the uniq case), shared where it Copies (the owner, ref and raw
    // cases), so each view keeps its own Language error and no other: the call's own conflict in the uniq view (heldBad, heldNested,
    // heldRowRaw, and the moved captures heldMove, heldMoveRef, exclusiveMoveRaw, whose case branch makes the body's views decide,
    // MirMoveData), an independent conflict in every view (heldIndependent, heldBefore), a conflict with a live exclusive Loan in every
    // view (ad1), and, with nested case branches on two binders, the inner call's conflict exactly where its binder is uniq (ad3: views
    // 2 and 3). Two calls with nothing live are accepted (caseOk, ad3v), and a Shared Closure called through `u: uniq/Env` is acquired
    // by a shared reference to its referent (sharedThroughUniqOk, sharedThroughUniqLiveOk).
    [Fact]
    public void EachViewAcquiresAClosureAsItsCaseAdmits()
    {
        var source = """
            func heldBad<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var h = func [value] () -> ()
                    let local = value
                    _ = local
                let r = h@ref
                h()
                inspect(r)
            func heldIndependent<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var h = func [value] () -> ()
                    let local = value
                    _ = local
                h()
                var n: i32 = 1
                let p = n@ref
                n = 2
                inspect(p)
            func heldBefore<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var n: i32 = 1
                let p = n@ref
                n = 2
                inspect(p)
                var h = func [value] () -> ()
                    let local = value
                    _ = local
                h()
            func heldNested<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var outer = func [value] () -> ()
                    var inner = func [value] () -> ()
                        let local = value
                        _ = local
                    inner()
                let r = outer@ref
                outer()
                inspect(r)
            func heldMove<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var h = func [value@move] () -> ()
                    let local = value
                    _ = local
                let r = h@ref
                h()
                inspect(r)
            func heldMoveRef<s/T>(value: s/T) -> ()
                s is ref or uniq
                T is Copy
                var h = func [value@move] () -> ()
                    let local = value
                    _ = local
                let r = h@ref
                h()
                inspect(r)
            func exclusiveMoveRaw<s/T>(value: s/T) -> ()
                s is uniq or raw
                T is Copy
                var h = func [value@move] () -> ()
                    let local = value
                    _ = local
                let r = h@ref
                h()
                inspect(r)
            func heldRowRaw<s/T>(value: s/T) -> ()
                s is uniq or raw
                T is Copy
                var h = func [value] () -> ()
                    let local = value
                    _ = local
                let r = h@ref
                h()
                inspect(r)
            func caseOk<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var h = func [value] () -> ()
                    let local = value
                    _ = local
                h()
                h()
            func ad1<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var h = func [value] () -> ()
                    let local = value
                    _ = local
                let m = h@uniq
                h()
                inspect(m)
            func ad3<s/T, r/U>(a: s/T, b: r/U) -> ()
                s is owner or uniq
                r is owner or uniq
                T is Copy
                U is Copy
                var h1 = func [a] () -> ()
                    let la = a
                    _ = la
                var h2 = func [b] (x: ()) -> ()
                    let lb = b
                    _ = lb
                let r1 = h1@ref
                h2(h1())
                inspect(r1)
            func ad3v<s/T, r/U>(a: s/T, b: r/U) -> ()
                s is owner or uniq
                r is owner or uniq
                T is Copy
                U is Copy
                var h1 = func [a] () -> ()
                    let la = a
                    _ = la
                var h2 = func [b] (x: ()) -> ()
                    let lb = b
                    _ = lb
                h2(h1())
                h2(h1())
            func sharedThroughUniqOk() -> i32
                var n: i32 = 1
                var c = func [n] () -> i32 => n
                let u = c@uniq
                let a = u()
                return a
            func sharedThroughUniqLiveOk() -> i32
                var n: i32 = 1
                var c = func [n] () -> i32 => n
                let u = c@uniq
                let s = u@follow@ref
                let a = u()
                inspect(s)
                return a
            """;
        Assert.Equal(
            ["ad1: h ComparisonLoanConflict_Kd views 3", "ad3: h1() CallActivationConflict_Kd views 12",
                "exclusiveMoveRaw: h() CallActivationConflict_Kd views 1", "heldBad: h() CallActivationConflict_Kd views 2",
                "heldBefore: n = 2 ComparisonLoanConflict_Kd views 3", "heldIndependent: n = 2 ComparisonLoanConflict_Kd views 3",
                "heldMove: h() CallActivationConflict_Kd views 2", "heldMoveRef: h() CallActivationConflict_Kd views 2",
                "heldNested: outer() CallActivationConflict_Kd views 2", "heldRowRaw: h() CallActivationConflict_Kd views 1"],
            ViewProblems(source));
        var program = MirBuildTest.Compile(Prelude + source).BuildMir();
        var shared = Body(program, "sharedThroughUniqOk");
        var call = shared.Blocks.ToArray().Single(static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value }).Terminator;
        Assert.Equal(Kimi.Compiler.Parsing.SemanticsKind.Ref, shared.TypeOf(call.Operand.Place)!.Semantics);
    }

    // SPEC 15.6, 15.6.4, 15.8.2 (rule R, PLAN G3008; superseding rule G's self-store, OQ-F7-3 (a), DECISIONS R4-M148): a call through a receiver
    // whose content is exclusively borrowed storage brings nothing past it but what an argument brings. The capture's own Loan stands at the
    // Origin of the capture's layer, which the captured local's Type does not name, so a read of that local once the Closure is dead is
    // valid: a concrete referent (holderReadOk, whose call stores only x's own borrow), an abstract one in every case view (selfPair,
    // selfPairChild, pairCellOk, pairCellKeep) and the method analog (methodAbstract); selfScalarOk and selfAbstractOk read `slot` itself.
    // The argument `child`, a Reborrow of v's referent, enters at the pair Origin s, which slot's region has as its candidate, so the local
    // that the Closure writes keeps its Loan, and `v@follow = x` errs in the uniq view (2) where that local is used after it (pairStoreBad,
    // pairCellBad, t3letrefBad over a `let` holder of `slot@uniq`), and in t6, whose Closure writes into the caller's storage: there s is
    // a fixed Origin of the body, live to its end. In the *Read twins (pairStoreRead is the corpus's A3-closure-ok) and t3letref the local's
    // last use comes before the write, so they are valid. A Closure Type's key holds the view's cases of every binder (PLAN G1514), so
    // `set`'s write Types are read in each view, as pairCellBad's `v@follow = x` needs.
    [Fact]
    public void RuleGsSelfStoreReachesAClosureReceiver()
        => Assert.Equal(
            ["pairCellBad: v@follow = x 2", "pairStoreBad: v@follow = x 2", "t3letrefBad: v@follow = x 2", "t6: v@follow = x 2"],
            ViewProblems("""
                struct Cell2c3<T>
                    public var item: T
                    public init(item: T) => self.item = item@move
                struct Keep2c3<T> {origin a}
                    var slot: uniq{a}/T
                    public init(slot: uniq{a}/T) => self.slot = slot
                    public func set(self: uniq/Self) => ()
                func holderReadOk(z: uniq/i32, x: ref/i32) -> i32
                    z outlives x
                    var holder: ref{x}/i32 = x
                    var store = func [holder@uniq] (b: ref{x}/i32) -> i32
                        holder@follow = b
                        return 0
                    store(x)
                    return holder@follow
                func pairStoreBad<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    var set = func [slot@uniq] (y: s/T) -> ()
                        slot@follow = y@move
                    let child = v
                    set(child@move)
                    v@follow = x
                    _ = slot@follow
                func pairStoreRead<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    var set = func [slot@uniq] (y: s/T) -> ()
                        slot@follow = y@move
                    let child = v
                    set(child@move)
                    _ = slot@follow
                    v@follow = x
                func pairCellBad<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var cell = Cell2c3.init(item: other@move)
                    var set = func [cell@uniq] (y: s/T) -> ()
                        cell@follow.item = y@move
                    let child = v
                    set(child@move)
                    v@follow = x
                    _ = cell.item@follow
                func pairCellRead<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var cell = Cell2c3.init(item: other@move)
                    var set = func [cell@uniq] (y: s/T) -> ()
                        cell@follow.item = y@move
                    let child = v
                    set(child@move)
                    _ = cell.item@follow
                    v@follow = x
                func pairCellOk<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var cell = Cell2c3.init(item: other@move)
                    var set = func [cell@uniq] (y: s/T) -> ()
                        cell@follow.item = y@move
                    let child = v
                    set(child@move)
                func pairCellKeep<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var cell = Cell2c3.init(item: other@move)
                    var set = func [cell@uniq] (y: s/T) -> ()
                        cell@follow.item = y@move
                    let child = v
                    set(child@move)
                    _ = cell.item@follow
                func selfPair<s/T>(other: s/T) -> ()
                    s is owner or uniq
                    T is Copy
                    var slot = other@move
                    var set = func [slot@uniq] () -> ()
                        _ = slot@follow
                    set()
                    _ = slot@follow
                func selfPairChild<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    var set = func [slot@uniq] () -> ()
                        _ = slot@follow
                    let child = v
                    set()
                    _ = slot@follow
                    v@follow = x
                func selfAbstractOk<T>(other: T) -> ()
                    T is Copy
                    var slot = other
                    var set = func [slot@uniq] () -> ()
                        _ = slot@follow
                    set()
                    _ = slot
                func selfScalarOk(other: i32) -> ()
                    var slot = other
                    var set = func [slot@uniq] () -> ()
                        _ = slot@follow
                    set()
                    _ = slot
                func methodAbstract<T>(other: T) -> ()
                    T is Copy
                    var slot = other
                    var h = Keep2c3.init(slot@uniq)
                    h.set()
                    _ = slot
                func t3letref<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    let sref = slot@uniq
                    var set = func [sref] (y: s/T) -> ()
                        sref@follow = y@move
                    let child = v
                    set(child@move)
                    _ = slot@follow
                    v@follow = x
                func t3letrefBad<s/T>(value: s/T, other: s/T, x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var slot = other@move
                    let sref = slot@uniq
                    var set = func [sref] (y: s/T) -> ()
                        sref@follow = y@move
                    let child = v
                    set(child@move)
                    v@follow = x
                    _ = slot@follow
                func t6<s/T>(value: s/T, other: uniq/(s/T), x: T) -> ()
                    s is owner or uniq
                    T is Copy
                    var v = value@move
                    var slot = other
                    var set = func [slot@uniq] (y: s/T) -> ()
                        slot@follow@follow = y@move
                    let child = v
                    set(child@move)
                    _ = slot@follow
                    v@follow = x
                """).Select(static x => x.Replace(" ComparisonLoanConflict_Kd views", string.Empty, StringComparison.Ordinal)).ToArray());

    // SPEC 15.6.4, 8.1.2 (PLAN G147 (8i); A5 step 2 plan 2c-4, unit 0c; DECISIONS BU-49): a by-value owner-or-uniq pair carrier has no
    // Value self-store row, only the borrow case's Content one, so a call moving the child `let child = v` of a pair binding into a result
    // (A6-keep-ok, B7-second), as the bare capture of a by-value Closure (A9-keep-ok) or twice by value (takeTwice,
    // ClosureReceiverClassificationTest's body) stores no Loan on `v` into the parameter's referent: `v@follow = x` and the second
    // `take0c` are valid in the owner and the uniq view, as the corpus
    // (tests/diagnostics/pair-cases.json) and the old path accept. A call storing the child through `put0c` (A2-put-ok, B4-chained,
    // B5-result-put) is valid too: only the written local `slot` (its root, Own) can hold the child's own value, and the storage past
    // it keeps what a read through the child carries (the owner's WK decision, DECISIONS R4-M154; on dev W carried `1 Value store 0`
    // past `slot` into E). A3-closure, which reads the capture `slot` after the write, stays rejected (pairStoreBad above).
    [Fact]
    public void AByValuePairCarrierIsNotStoredIntoItsOwnReferent()
        => Assert.Equal(
            [],
            ViewProblems("""
            func put0c<U>(slot: uniq/U, y: U) -> () => slot@follow = y@move
            func keep0c<F>(f: F) -> F => f@move
            func second0c<A, B>(a: A, b: B) -> B => b@move
            func take0c<t/U>(y: t/U) -> ()
                t is owner or uniq
                U is Copy
                return
            func takeTwice<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var h = func [value] () -> ()
                    take0c(value)
                    take0c((value))
                h()
            func a2PutOk<s/T>(value: s/T, other: s/T, x: T) -> ()
                s is owner or uniq
                T is Copy
                var v = value@move
                var slot = other@move
                let child = v
                put0c(slot@uniq, child@move)
                _ = slot@follow
                v@follow = x
            func a6KeepOk<s/T>(value: s/T, x: T) -> ()
                s is owner or uniq
                T is Copy
                var v = value@move
                let child = v
                let kept = keep0c(child@move)
                _ = kept@follow
                v@follow = x
            func a9KeepOk<s/T>(value: s/T, x: T) -> ()
                s is owner or uniq
                T is Copy
                var v = value@move
                let h = func [v] () -> ()
                    _ = v@follow
                let kept = keep0c(h@move)
                kept()
                v@follow = x
            func b4Chained<s/T>(value: s/T, other: s/T, third: s/T, x: T) -> ()
                s is owner or uniq
                T is Copy
                var v = value@move
                var a = other@move
                var b = third@move
                let child = v
                put0c(a@uniq, child@move)
                put0c(b@uniq, a@move)
                _ = b@follow
                v@follow = x
            func b5ResultPut<s/T>(value: s/T, other: s/T, x: T) -> ()
                s is owner or uniq
                T is Copy
                var v = value@move
                var slot = other@move
                let child = v
                put0c(slot@uniq, keep0c(child@move))
                _ = slot@follow
                v@follow = x
            func b7Second<s/T, t/U>(value: s/T, other: t/U, x: T) -> ()
                s is owner or uniq
                t is owner or uniq
                T is Copy
                U is Copy
                var v = value@move
                let child = v
                let r = second0c(child@move, other@move)
                v@follow = x
                _ = r@follow
            """).Select(static x => x.Replace(" ComparisonLoanConflict_Kd views", string.Empty, StringComparison.Ordinal)).ToArray());

    // SPEC 15.6.4 (DECISIONS BU-49, superseded in part by R4-M154): a call given `.Some(x@uniq)` by value stores into x what a read
    // through the borrow carries, never the borrow's own Loan: x's referent `ref{q}/i32` can hold neither the borrow nor a borrow
    // formed through it, whatever its Origins (the owner's WK decision; BU-49's own-Origin row kept it with `o` the referent's `q`), so
    // reading x after the call is valid in use1 and use2.
    [Fact]
    public void AnExclusiveLayerHeldByValueKeepsItsOwnOriginsLoan()
        => Assert.Equal(
            [],
            ViewProblems("""
            func tie0c1(a: ref{origin q}/i32, c: ref{origin o}/i32, b: Option<uniq{o}/ref{q}/i32>) -> ()
                return
            func tie0c2(a: ref{origin q}/i32, b: Option<uniq{q}/ref{q}/i32>) -> ()
                return
            func use1()
                let y = 5
                let z = 6
                var x = y@ref
                tie0c1(z@ref, z@ref, .Some(x@uniq))
                let w = x@follow
            func use2()
                let y = 5
                let z = 6
                var x = y@ref
                tie0c2(z@ref, .Some(x@uniq))
                let w = x@follow
            """).Select(static x => x.Replace(" ComparisonLoanConflict_Kd views", string.Empty, StringComparison.Ordinal)).ToArray());

    // SPEC 5.7 Calls, 15.8.2 (DECISIONS R4-M148; PLAN G148 (1), R7 plan Z6): a Closure holds its environment's parts, so a stored raw layer
    // over w's exclusive borrow (Wrap2c3<raw/u8>, then stating an Origin O, O's member `ref/i32`, exclusive) let a call writing the Closure
    // store z's borrow into w, as its Tuple twin did (limitTuple and limitClosure: `z = 5`, `inspect(w)`), until raw C A3a: the stored
    // pointer `r@follow@raw@raw/u8` carries no Loan and reaches no holder, and a write through it makes no storage retain anything (SPEC 5,
    // S1-h18; S2-h5), so both are valid (FIRST A3a), as sharedClosure (over a shared borrow) is. FAIL-FIRST: each was the located
    // Unsupported_Kd at the call before Z6. Labels: Z6's design (p06, p06b).
    [Fact]
    public void AStoreThroughARawLayerPastAClosureReadsItsOriginsBorrows()
        => Assert.Empty(
            ViewProblems("""
                struct Wrap2c3<E>
                    var value: E
                    public init(value: E) => self.value = value@move
                func putAny2c3<U, V>(t: uniq/U, v: V) => ()
                func limitClosure()
                    var x = 1
                    var z = 3
                    var w: ref/i32 = x@ref
                    var r = w@uniq
                    var h = Wrap2c3.init(r@follow@raw@raw/u8)
                    var c = func [h@move] () => ()
                    putAny2c3(c@uniq, z@ref)
                    z = 5
                    inspect(w)
                func limitTuple()
                    var x = 1
                    var z = 3
                    var w: ref/i32 = x@ref
                    var r = w@uniq
                    var t = (Wrap2c3.init(r@follow@raw@raw/u8), 1)
                    putAny2c3(t@uniq, z@ref)
                    z = 5
                    inspect(w)
                func sharedClosure()
                    var x = 1
                    var z = 3
                    var w: ref/i32 = x@ref
                    let s = w@ref
                    var h = Wrap2c3.init(s@follow@raw@raw/u8)
                    var c = func [h@move] () => ()
                    putAny2c3(c@uniq, z@ref)
                    z = 5
                    inspect(w)
                """).Select(static x => x[..x.LastIndexOf(" views ", StringComparison.Ordinal)]));

    // SPEC 23.1.2: a Closure Binding rejected before its environment holds nothing, so a rejected program keeps its independent Loan
    // problems, at a call of it too.
    [Fact]
    public void ARejectedClosureKeepsItsProgramsIndependentProblems()
        => Assert.Equal(
            ["failedClosure: n = 2", "failedCall: n = 2"],
            RejectedProblems("""
                func failedClosure() -> i32
                    var n: i32 = 1
                    let p = n@ref
                    let c = func [missing] () -> i32 => 1
                    n = 2
                    inspect(p)
                    return 0
                func failedCall() -> i32
                    var n: i32 = 1
                    let p = n@ref
                    var c = func [missing] (v: ref/i32) -> i32 => 1
                    let a = c(p)
                    n = 2
                    inspect(p)
                    return a
                """));

    // G136 (DECISIONS R4-M148): a Value call whose declared signature numbers inputs other than its operands is a broken contract: A5 maps
    // no row of it and records InternalInvariant_Kd at the call (a constructed body: the builder and validator never give one).
    [Fact]
    public void AValueCallWhoseSignatureDoesNotNumberItsOperandsIsABrokenContract()
    {
        var c = MirBuildTest.Compile(Prelude + "func callIt(g: (ref/i32) -> ref/i32, x: ref/i32) -> ref/i32 => g(x)\n");
        var program = c.BuildMir();
        var body = Body(program, "callIt");
        var block = Array.FindIndex(body.Blocks.ToArray(), static x => x.Terminator is { Kind: MirTerminatorKind.Call, Callee.Kind: MirCalleeKind.Value });
        var call = body.Blocks[block].Terminator;
        var declared = body.Consts[call.Callee.Arg].Type;
        var input = declared.Components[0].Components[0];
        var inputs = c.Types.Tuple([input, input]);
        var two = c.Types.Intern(BoundTypeKind.Function, null, Kimi.Compiler.Parsing.SemanticsKind.Owner, [inputs, declared.Components[1]]);
        body.Terminate(block, call with { Callee = call.Callee with { Arg = body.Const(new(MirConstKind.TypeToken, two)) } });
        new Stratum(c.Types).Run(program, body);
        Assert.Equal(["callIt: g(x) InternalInvariant_Kd"], Problems(c, program, [DiagnosticCode.InternalInvariant_Kd]));
    }

    // V16 "F7 captures" (A3 6.2; DECISIONS R4-M148): K calls of an Exclusive Closure with N + 1 `var` captures storing their argument into
    // one. A call reads its receiver's rows over the memoized contract and walks the Closure's environment once per program version (the
    // holding memo), so the work in N at K = 8 and in K at N = 8 stays within the bound of the other shapes.
    [Fact]
    public void AClosureCallsWorkStaysLinearInItsCapturesAndCalls()
    {
        const string Shape = "func shape(z: uniq/i32, x: ref/i32)\n    z outlives x\n    var last: ref{x}/i32 = x\n" +
            "«N:    var r{0}: ref{{x}}/i32 = x\n»    var c = func [var last«N:, var r{0}»] (v: ref{x}/i32) => last = v\n«K:    c(x)\n»";
        long[] inN = [.. new[] { 8, 16, 32 }.Select(n => Measured(Prelude + Expand(Shape, n, 8)).Work)];
        long[] inK = [.. new[] { 8, 16, 32 }.Select(k => Measured(Prelude + Expand(Shape, 8, k)).Work)];
        output.WriteLine($"N 8, 16, 32 at K 8: work {string.Join(", ", inN)}; K 8, 16, 32 at N 8: work {string.Join(", ", inK)}");
        Assert.True(Grows(inN, 5), $"work in N {string.Join(", ", inN)}");
        Assert.True(Grows(inK, 5), $"work in K {string.Join(", ", inK)}");
    }

    // V16 (PLAN G273; R4 notes g273\problem-draft.md §4.3, the scaling row): a chain of D + 1 makers, the innermost result naming the
    // outermost maker's receiver, called D + 1 times (N = D - 1 = 8, 16 and 32). The chain's N call temporaries live to the statement's
    // end (DECISIONS R4-M129), so A5 carries N values at N points, and the Loan-free chain already grows faster than linear on dev's path.
    // The bound is the class's precedent for values whose Loans are live together, the capture row's 5 above (R4's G273 decision K6): the
    // work may grow with the live values at each point, but no faster.
    [Fact]
    public void AMakerChainsWorkStaysLinearInItsDepth()
    {
        const string Shape = "func shape()\n    let n: i32 = 4\n    let mk = func [n] () => func [n@ref] () => «N:func [n] () => »n\n" +
            "    let r = mk()()«N:()»\n    inspect(r)\n";
        long[] work = [.. new[] { 8, 16, 32 }.Select(n => Measured(Prelude + Expand(Shape, n, 0)).Work)];
        output.WriteLine($"N 8, 16, 32: work {string.Join(", ", work)}");
        Assert.True(Grows(work, 5), $"work {string.Join(", ", work)}");
    }

    // V16 (DECISIONS R4-M148): A5 on a program version it checked before allocates nothing at Closure calls: the receiver's rows over the
    // memoized contract (its key the instance's environment; no A5 callee carries a closure context, R4-M148, R4-M152), a store into
    // the receiver, a by-case call's case branch and a Limit Closure.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmClosureCallAllocatesNothing()
    {
        var c = MirBuildTest.Compile(Prelude + """
            struct Wrap2c3<E>
                var value: E
                public init(value: E) => self.value = value@move
            func putAny2c3<U, V>(t: uniq/U, v: V) => ()
            func stores(z: uniq/i32, x: ref/i32) -> i32
                z outlives x
                var holder: ref{x}/i32 = x
                var store = func [holder@uniq] (b: ref{x}/i32) -> i32
                    holder@follow = b
                    return 0
                let u = store@uniq
                u(z@follow@ref)
                z@follow = 42
                return holder@follow
            func held<s/T>(value: s/T) -> ()
                s is owner or uniq
                T is Copy
                var h = func [value] () -> ()
                    let local = value
                    _ = local
                let r = h@ref
                h()
                inspect(r)
            func limited()
                var x = 1
                var z = 3
                var w: ref/i32 = x@ref
                var r = w@uniq
                var h = Wrap2c3.init(r@follow@raw@raw/u8)
                var c = func [h@move] () => ()
                putAny2c3(c@uniq, z@ref)
            """);
        var program = c.BuildMir();
        var stratum = new Stratum(c.Types);
        Assert.Equal(0, AllocationMeasurement.Measure(() => stratum.Run(program)));
        // stores: the Closure's own `x` leads z's Loan into holder alone (SPEC 15.6: the x that its header names only bounds that one), so neither the
        // returned read nor holder's end meets the Closure's exclusive Loan. held: its uniq view. Its owner view and limited record located
        // Unsupported_Kd.
        Assert.Equal(["stores: z@follow = 42", "held: h() CallActivationConflict_Kd"], Problems(c, program, LoanCodes));
    }

    // SPEC 15.6.5, 15.6.4: a callback writes a title into each label of a list, by a requirement that gives what it takes to the labels' Contract, whose argument is at the titles' Origin.
    // That relation of what the callback captured belongs to each Type of the Closure, so to a `var` local's, whose region is its own, to a Field's, an element's, a result's and
    // another Closure's capture (PLAN G3982): the names may not change while a label is used. The titles are taken by a `let` and by a `var`, which gives its own region no bound.
    [Theory]
    [InlineData("", "var fill = @W|    each(slots, fill@uniq)")]
    [InlineData("", "var fill = @W|    every(slots, fill@ref)")]
    [InlineData("", "let one = @W|    var two = one@move|    var three = two@move|    each(slots, three@uniq)")]
    [InlineData("", "let one = @W|    let other = one|    var fill = if names@follow.length > 1 => one else => other|    each(slots, fill@uniq)")]
    [InlineData("", "let one = @W|    var fill = one|    fill = one|    each(slots, fill@uniq)")]
    [InlineData(LabelJob, "var job = Job.init(@W)|    each(slots, job.run@uniq)")]
    [InlineData(LabelJob, "var job = Job.init(@W)|    runAll(slots, job@uniq)")]
    [InlineData(LabelJob, "let job = Job.init(@W)|    var step = func [job@move] (slot: uniq/X) => job.run(slot)|    each(slots, step@uniq)")]
    [InlineData("", "var named = (@W, 1)|    each(slots, named.0@uniq)")]
    [InlineData("", "let fill = @W|    var steps = [fill]|    for step in steps@ref => every(slots, step)")]
    [InlineData("func given<F>(f: F) -> Option<F> => .Some(f@move)|", "var maybe = given(@W)|    match maybe@uniq|        .Some(let step) => each(slots, step)|        .None => ()")]
    [InlineData("func noted<F>(f: F) -> F => f@move|", "var fill = noted(@W)|    each(slots, fill@uniq)")]
    [InlineData("", "var fill = @W|    var noting = func [fill] (slot: uniq/X) => fill(slot)|    each(slots, noting@uniq)")]
    [InlineData("", "var fill = @W|    var noting = func [fill] (slot: uniq/X)|        var mine = fill|        one(slot, mine@ref)|    each(slots, noting@uniq)")]
    [InlineData("", "var fill = func (slot: uniq/X) => slot.put(title)|    each(slots, fill@uniq)")]
    [InlineData("", "var fill = func [var title] (slot: uniq/X)|        var own = title|        slot.put(own)|    each(slots, fill@uniq)")]
    [InlineData("", "let other = names@follow[0]@ref|    var fill = func [var title, var other] (slot: uniq/X)|        let shown = title|        title = other|        other = shown|        slot.put(title)|    each(slots, fill@uniq)")]
    [InlineData("", "func note(slot: uniq/X, value: ref{a}/string) => slot.put(value)|    var fill = func [title] (slot: uniq/X) => note(slot, title)|    each(slots, fill@uniq)")]
    [InlineData("func putIn<X, V>(slot: uniq/X, value: V)|    X is Slot<V>|    slot.put(value@move)|", "var fill = func [title] (slot: uniq/X)|        let write: (uniq/X, ref{a}/string) -> () = putIn<X, ref{a}/string>|        write(slot, title)|    each(slots, fill@uniq)")]
    [InlineData("", "var fill = func [title] (slot: uniq/X)|        func write(own: uniq/X, value: ref{a}/string) => own.put(value)|        write(slot, title)|    each(slots, fill@uniq)")]
    [InlineData("func apply<S, T, G>(s: S, t: T, g: G)|    G is Callable<(S, T) -> ()>|    g(s@move, t@move)|", "var fill = func [title] (slot: uniq/X) => apply(slot, title, func [] (s: uniq/X, t: ref{a}/string) => s.put(t))|    each(slots, fill@uniq)")]
    [InlineData("func two<Y, G>(slot: uniq/Y, value: ref{origin o}/string, g: ref/G)|    G is Callable<(uniq/Y, ref{o}/string) -> ()>|    g(slot, value)|", "var fill = func [title] (slot: uniq/X)|        let g = func [] (s: uniq/X, t: ref{a}/string) => s.put(t)|        two(slot, title, g@ref)|    every(slots, fill@ref)")]
    [InlineData("", "var fill = func [title] (slot: uniq/X)|        let write: (uniq/X, ref{a}/string) -> () = func [] (s: uniq/X, t: ref{a}/string) => s.put(t)|        write(slot, title)|    each(slots, fill@uniq)")]
    [InlineData("func run<F>(f: uniq/F)|    F is Callable<uniq, () -> ()>|    f()|", "var into = slots@follow[0]@uniq|    var fill = func [into, title] () => into.put(title)|    run(fill@uniq)")]
    public void WhatAClosureFormsBelongsToEachOfItsTypes(string declarations, string use)
    {
        string[] titles = ["let title = names@follow[0]@ref", "var title = names@follow[0]@ref|    if names@follow.length > 1 => title = names@follow[1]@ref"];
        Assert.All(titles, title =>
        {
            Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Records(Labels(declarations, $"{title}|    {use}", "    names@follow = [\"second\"]|")));
            Assert.Equal(string.Empty, Records(Labels(declarations, $"{title}|    {use}", string.Empty)));
        });
    }

    // The same with two captures at two Origins of the function's own, of which the one alone changes: it stays in a label only where the callback puts it there, itself or by the other capture. One that
    // prints a title and then takes the note for the next label relates the two with each other alone. Where the title's Type names the labels' Origin, the title comes to a label only as the function relates that name with the labels.
    [Theory]
    [InlineData("let title", "title, note", "slot.put(title)|        slot.put(note)", true)]
    [InlineData("let title", "title, note", "slot.put(title)|        Console.writeLine(note)", false)]
    [InlineData("let title: ref{a}/string", "title, note", "slot.put(title)|        slot.put(note)", true)]
    [InlineData("let title: ref{a}/string", "title, note", "slot.put(title)|        Console.writeLine(note)", false)]
    [InlineData("let title: ref{a}/string", "var title, note", "title = note|        slot.put(title)", true)]
    [InlineData("let title: ref{a}/string", "var title, note", "Console.writeLine(title)|        title = note", false)]
    [InlineData("let title", "title, note", "var step = func [var title, note] (own: uniq/X)|            own.put(title)|            title = note|        turn(slot, step@uniq)|        turn(slot, step@uniq)", true)]
    [InlineData("let title", "title, note", "var step = func [var title, note] (own: uniq/X)|            Console.writeLine(title)|            title = note|        turn(slot, step@uniq)|        turn(slot, step@uniq)", false)]
    public void OnlyWhatAClosureFormsBelongsToItsType(string title, string captures, string body, bool keeps)
        => Assert.Equal(
            keeps ? "ComparisonLoanConflict_Kd notes@follow = [\"second\"]" : string.Empty,
            Records(Labels(string.Empty, $"{title} = names@follow[0]@ref|    var note = notes@follow[0]@ref|    var fill = func [{captures}] (slot: uniq/X)|        {body}|    each(slots, fill@uniq)", "    notes@follow = [\"second\"]|")
                .Replace("/Array<string>)\n    X is", "/Array<string>, notes: uniq{origin b}/Array<string>)\n    b outlives a\n    X is", StringComparison.Ordinal)
                .Replace("relabel(slots@uniq, names@uniq)", "var notes: Array<string> = [\"a note\"]\n    relabel(slots@uniq, names@uniq, notes@uniq)", StringComparison.Ordinal)));

    // A callback that prints the title for each label and keeps it nowhere, alone and inside another callback, or changes places with another title after it: its body relates the title with no label,
    // so the names may change after the call.
    [Theory]
    [InlineData("var fill = @P")]
    [InlineData("var print = @P|    var fill = func [print] (slot: uniq/X) => one(slot, print@ref)")]
    [InlineData("var fill = func [title] (slot: uniq/X)|        var print = @P|        one(slot, print@ref)")]
    [InlineData("let other = names@follow[0]@ref|    var fill = func [var title, var other] (slot: uniq/X)|        Console.writeLine(title)|        let shown = title|        title = other|        other = shown")]
    public void WhatAClosureOnlyReadsIsNotRelatedByItsType(string callback)
        => Assert.Equal(
            string.Empty,
            Records(Labels(string.Empty, $"let title = names@follow[0]@ref|    {callback.Replace("@P", "func [title] (slot: uniq/X) => Console.writeLine(title)", StringComparison.Ordinal)}|    each(slots, fill@uniq)", "    names@follow = [\"second\"]|")));

    // SPEC 15.6.4 (DECISIONS R7-M815): what the declarations around a nested body state, here `X is Slot<ref{a}/string>`, is a premise of that body and no part of its contract. So a call of it, a Closure's or a named
    // one's, direct or handed on, keeps the title where its body puts it into the label (`@B`), and does not where it prints it; also where the Contract has an associated Type, by which it relates `a` with X itself.
    [Theory]
    [InlineData("var fill = func [text] (slot: uniq/X) => @B(text)|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("func fill(@S) => @B(title)|    for slot in slots@follow@uniq => fill(slot, text)")]
    [InlineData("func fill(@S) => @B(title)|    var step = func [text] (slot: uniq/X) => fill(slot, text)|    each(slots, step@uniq)")]
    [InlineData("var step = func [text] (slot: uniq/X)|        func fill(@S) => @B(title)|        fill(slot, text)|    each(slots, step@uniq)")]
    [InlineData("func fill<Y>(it: Y, @S) => @B(title)|    for slot in slots@follow@uniq => fill(1, slot, text)")]
    [InlineData("func fill(@S, n: i32)|        if n == 0|            @B(title)|            return|        fill(slot, title, n - 1)|    for slot in slots@follow@uniq => fill(slot, text, 2)")]
    [InlineData("func fill(@S) => later(slot, title)|    func later(@S) => @B(title)|    for slot in slots@follow@uniq => fill(slot, text)")]
    [InlineData("func fill(@S)|        func inner(@S) => @B(title)|        inner(slot, title)|    for slot in slots@follow@uniq => fill(slot, text)")]
    [InlineData("let fill = func [text] (slot: uniq/X) => @B(text)|    var step = func [fill] (slot: uniq/X) => fill(slot)|    each(slots, step@uniq)")]
    [InlineData("let fill = func [text] (slot: uniq/X) => @B(text)|    var step = func [fill] (slot: uniq/X) => one(slot, fill@ref)|    each(slots, step@uniq)")]
    public void WhatIsStatedAroundANestedBodyIsNoPartOfItsContract(string use)
    {
        string Of(string body)
            => Labels(string.Empty, "let text = names@follow[0]@ref|    " + use.Replace("@S", "slot: uniq/X, title: ref{a}/string", StringComparison.Ordinal).Replace("@B", body, StringComparison.Ordinal), "    names@follow = [\"second\"]|");
        Assert.All(new[] { Of("Console.writeLine"), Associated(Of("Console.writeLine")) }, program => Assert.Equal(string.Empty, Records(program)));
        Assert.All(new[] { Of("slot.put"), Associated(Of("slot.put")) }, program => Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Records(program)));
    }

    // SPEC 15.6.5 (DECISIONS R7-M815): a callable of a nested body that names an Origin around, here `a`, keeps that name where it is handed on: what a helper gives it there comes to `a`, as at a call of the callable itself,
    // so the body that owns `a` decides whether it stays in the label; also where `a` stands in a clause of a nested function's own alone. A nested
    // function that is given a callable of its own Type parameter does with it what that callable does, not what any other could. `@B` puts the title there or prints it. The title is taken by a `let` and by a `var`, whose own region tells nothing of `a`.
    [Theory]
    [InlineData("var fill = func [text] (slot: uniq/X) => apply(slot, text, func [] (@S) => @B)|    each(slots, fill@uniq)")]
    [InlineData("var fill = func [text] (slot: uniq/X) => apply(slot, text, func [] (@S) => @B)|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("var fill = func [text] (slot: uniq/X)|        let g = func [] (@S) => @B|        two(slot, text, g@ref)|    each(slots, fill@uniq)")]
    [InlineData("var fill = func [text] (slot: uniq/X) => again(slot, text, func [] (@S) => @B)|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("var fill = func [text] (slot: uniq/X)|        var own = text|        apply(slot, own, func [] (@S) => @B)|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("var fill = func [text] (slot: uniq/X)|        func inner(@S) => @B|        apply(slot, text, inner)|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("var fill = func [text] (slot: uniq/X)|        let g = func [] (@S) => @B|        apply(slot, text, func [g] (@S) => g(s, t))|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("func fill(slot: uniq/X, title: ref{a}/string) => apply(slot, title, func [] (@S) => @B)|    for slot in slots@follow@uniq => fill(slot, text)")]
    [InlineData("apply(slots@follow[0]@uniq, text, func [] (@S) => @B)")]
    [InlineData("func note(s: uniq/X, t: ref{origin v}/string)|        v outlives a|        @B|    let fill = func [text] (slot: uniq/X) => note(slot, text)|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("func note(s: uniq/X, t: ref{origin v}/string)|        v outlives a|        @B|    var fill = func [text] (slot: uniq/X) => note(slot, text)|    each(slots, fill@uniq)")]
    [InlineData("func walk(slot: uniq/X, title: ref{origin v}/string, n: i32)|        v outlives a|        if n > 0|            walk(slot, title, n - 1)|            return|        apply(slot, title, func [] (s: uniq/X, t: ref{v}/string) => @B)|    let fill = func [text] (slot: uniq/X) => walk(slot, text, 2)|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("func note<T>(s: uniq/X, t: T)|        T is ref{a}/string|        @B|    let fill = func [text] (slot: uniq/X) => note<ref{a}/string>(slot, text)|    for slot in slots@follow@uniq => fill(slot)")]
    [InlineData("func note<F>(slot: uniq/X, title: ref{origin v}/string, f: ref/F)|        F is Callable<(uniq/X, ref{a}/string) -> ()>|        v outlives a|        f(slot, title)|    let g = func [] (@S) => @B|    var fill = func [text, g] (slot: uniq/X) => note(slot, text, g@ref)|    each(slots, fill@uniq)")]
    [InlineData("func note<F>(slot: uniq/X, title: ref{origin v}/string, f: ref/F, n: i32)|        F is Callable<(uniq/X, ref{a}/string) -> ()>|        v outlives a|        if n > 0|            note(slot, title, f, n - 1)|            return|        f(slot, title)|    let g = func [] (@S) => @B|    for slot in slots@follow@uniq => note(slot, text, g@ref, 2)")]
    [InlineData("func note<Y, F>(slot: uniq/Y, title: ref{origin o}/string, f: ref/F)|        F is Callable<(uniq/Y, ref{o}/string) -> ()>|        let low = func [title, f] (own: uniq/Y) => f(own, title)|        low(slot)|    let g = func [] (@S) => @B|    var fill = func [text, g] (slot: uniq/X) => note(slot, text, g@ref)|    each(slots, fill@uniq)")]
    public void ANameOfTheBodiesAroundStaysWithACallableThatIsHandedOn(string use)
    {
        const string Helpers = "func apply<S, T, G>(s: S, t: T, g: G)|    G is Callable<(S, T) -> ()>|    g(s@move, t@move)|func again<S, T, G>(s: S, t: T, g: G)|    G is Callable<(S, T) -> ()>|    apply(s@move, t@move, g@move)|" +
            "func two<Y, G>(slot: uniq/Y, value: ref{origin o}/string, g: ref/G)|    G is Callable<(uniq/Y, ref{o}/string) -> ()>|    g(slot, value)|";
        string[] titles = ["let text = names@follow[0]@ref", "var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref"];
        string Of(string title, string body)
            => Labels(Helpers, $"{title}|    " + use.Replace("@S", "s: uniq/X, t: ref{a}/string", StringComparison.Ordinal).Replace("@B", body, StringComparison.Ordinal), "    names@follow = [\"second\"]|");
        Assert.All(titles, title =>
        {
            Assert.All(new[] { Of(title, "Console.writeLine(t)"), Associated(Of(title, "Console.writeLine(t)")) }, program => Assert.Equal(string.Empty, Records(program)));
            Assert.All(new[] { Of(title, "s.put(t)"), Associated(Of(title, "s.put(t)")) }, program => Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Records(program)));
        });
    }

    // SPEC 15.6, 15.6.4, 15.6.5 (PLAN G4118, G4160): a nested body tells what it brings from one value to another, asked by the names at both ends. So a label keeps the title where a callback puts it (`put`), at any depth, and not
    // where one prints it and puts the text that stays, `safe` (`read`), whether the callback is called or handed on: that the title's region is read as `a` there is a premise of the callback alone. A value that the callback alone
    // has, as a copy of the label or a view of it, is another than the label, although their Types name one Origin. `@B` is what the innermost body does.
    [Theory]
    [InlineData("let go = func [text, safe] (s: uniq/X)|        @B|    for slot in slots@follow@uniq => go(slot)", "s.put(text)", "Console.writeLine(text)|@Is.put(safe)")]
    [InlineData("var go = func [text, safe] (s: uniq/X)|        @B|    each(slots, go@uniq)", "s.put(text)", "Console.writeLine(text)|@Is.put(safe)")]
    [InlineData("let go = func [text, safe] (slot: uniq/X)|        var step = func [text, safe] (s: uniq/X)|            @B|        turn(slot, step@uniq)|    for slot in slots@follow@uniq => go(slot)", "s.put(text)", "Console.writeLine(text)|@Is.put(safe)")]
    [InlineData("var go = func [text, safe] (slot: uniq/X)|        var step = func [text, safe] (s: uniq/X)|            @B|        turn(slot, step@uniq)|    each(slots, go@uniq)", "s.put(text)", "Console.writeLine(text)|@Is.put(safe)")]
    [InlineData("var go = func [text, safe] (slot: uniq/X)|        var note = safe|        var step = func [text, var note] (s: uniq/X)|            @B|        turn(slot, step@uniq)|        turn(slot, step@uniq)|    each(slots, go@uniq)", "s.put(note)|@Inote = text", "s.put(note)|@IConsole.writeLine(text)")]
    [InlineData("let set = func [] (s: uniq/X, t: ref{a}/string) => s.put(t)|    let log = func [] (t: ref{a}/string) => Console.writeLine(t)|    let go = func [text, safe, set, log] (s: uniq/X)|        @B|    for slot in slots@follow@uniq => go(slot)", "set(s, text)", "log(text)|@Iset(s, safe)")]
    [InlineData("let set = func [] (s: uniq/X, t: ref{a}/string) => s.put(t)|    let log = func [] (t: ref{a}/string) => Console.writeLine(t)|    var go = func [text, safe, set, log] (s: uniq/X)|        @B|    each(slots, go@uniq)", "set(s, text)", "log(text)|@Iset(s, safe)")]
    [InlineData("var go = func [text] (slot: uniq/X)|        var mine = slot@follow|        mine.put(text)|        @B|    each(slots, go@uniq)", "slot@follow = mine", "mine.show()")]
    [InlineData("var go = func [text] (slot: uniq/X)|        let row = Row<X, ref{a}/string>.init(slot@follow@ref, text)|        @B|    each(slots, go@uniq)", "slot.put(row.value)", "row.slot.show()")]
    [InlineData("var go = func [text] (slot: uniq/X)|        match find<X, ref{a}/string>(slot@follow@ref, text)|            .Some(let view) => view.show()|            .None => ()|        @B|    each(slots, go@uniq)", "slot.put(text)", "slot.show()")]
    public void ACallbackKeepsTheTitleThatItPutsAndNotTheOneThatItReads(string use, string put, string read)
    {
        const string Write = "    names@follow = [\"second\"]|";
        const string Helpers = "struct Row<Y, V> {origin s}|    Y is Slot<V>|    V is Copy|    public let slot: ref{s}/Y|    public let value: V|    public init(slot: ref{s}/Y, value: V)|        self.slot = slot|        self.value = value|" +
            "func find<Y, V>(slot: ref{origin k}/Y, value: V) -> Option<ref{k}/Y>|    Y is Slot<V>|    return .Some(slot)|";
        var line = use[..use.IndexOf("@B", StringComparison.Ordinal)];
        string Of(string title, string body, string end)
            => Records((LabelTypes.Replace("struct Label {origin a}|", "struct Label {origin a}|    Self is Copy|", StringComparison.Ordinal) + Helpers +
                $"func relabel<X>(slots: uniq/Array<X>, names: uniq{{origin a}}/Array<string>, safe: ref{{a}}/string)|    X is Slot<ref{{a}}/string>|    X is Copy|    {title}|    " +
                use.Replace("@B", body, StringComparison.Ordinal).Replace("@I", line[(line.LastIndexOf('|') + 1)..], StringComparison.Ordinal) + $"|{end}    slots@follow[0].show()|public func main() => ()|").Replace('|', '\n'));
        Assert.All(new[] { "let text = names@follow[0]@ref", "var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref" }, title =>
        {
            Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of(title, put, Write));
            Assert.Equal(string.Empty, Of(title, put, string.Empty));
            Assert.Equal(string.Empty, Of(title, read, Write));
        });
    }

    // The same where a clause of a local function alone, and no Type in its signature, names the Origin that the labels take their texts at, also a meet of two.
    [Theory]
    [InlineData("ref{a}/string")]
    [InlineData("ref{a and b}/string")]
    public void AClauseOfANestedFunctionAloneNamesWhereTheTitleGoes(string line)
    {
        string Of(string body)
            => Records((LabelTypes + $"func relabel<X>(slots: uniq/Array<X>, names: uniq{{origin a}}/Array<string>, notes: uniq{{origin b}}/Array<string>)|    X is Slot<{line}>|    let text = names@follow[0]@ref|" +
                $"    func note<O>(slot: uniq/X, value: O)|        O is Option<{line}>|        match value|            .Some(let t) => {body}|            .None => ()|    let go = func [text] (slot: uniq/X) => note<Option<{line}>>(slot, .Some(text))|" +
                "    for slot in slots@follow@uniq => go(slot)|    names@follow = [\"second\"]|    slots@follow[0].show()|public func main() => ()|").Replace('|', '\n'));
        Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of("slot.put(t)"));
        Assert.Equal(string.Empty, Of("Console.writeLine(t)"));
    }

    // SPEC 15.6, 15.6.5 (DECISIONS R7-M815): a call in a nested body passes no Loan into an argument at an Origin that stands there only behind a shared layer, as a call of the body around it: a helper that has the label by
    // `ref/Y` may read it beside the title, whatever its clause relates, and the titles may change afterwards. Given the label by `uniq/Y` it keeps the title there.
    [Theory]
    [InlineData("func tells<Y, V>(slot: @P, value: V) -> bool|    Y is Slot<V>|    @D|    return true|", "var count = 0|    var go = func [text, count@uniq] (slot: uniq/X)|        if tells<X, ref{a}/string>(@A, text) => count@follow += 1|    each(slots, go@uniq)")]
    [InlineData("func report<Y, V>(slot: @P, value: V)|    Y is Slot<V>|    @D|", "var go = func [text] (slot: uniq/X) => report<X, ref{a}/string>(@A, text)|    each(slots, go@uniq)")]
    [InlineData("func report<Y, V>(slot: @P, value: V)|    Y is Slot<V>|    @D|", "let go = func [text] (slot: uniq/X) => report<X, ref{a}/string>(@A, text)|    every(slots, go@ref)")]
    [InlineData("", "func report<Y, V>(slot: @P, value: V)|        Y is Slot<V>|        @D|    var go = func [text] (slot: uniq/X) => report<X, ref{a}/string>(@A, text)|    each(slots, go@uniq)")]
    public void AHelperThatHasALabelBehindASharedLayerKeepsNothingThere(string helper, string use)
    {
        string Of(string title, string parameter, string argument, string body)
            => Records(Labels(helper, $"{title}|    {use}", "    names@follow = [\"second\"]|").Replace("@P", parameter, StringComparison.Ordinal).Replace("@A", argument, StringComparison.Ordinal).Replace("@D", body, StringComparison.Ordinal));
        Assert.All(new[] { "let text = names@follow[0]@ref", "var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref" }, title =>
        {
            Assert.Equal(string.Empty, Of(title, "ref/Y", "slot@follow@ref", "slot.show()"));
            Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of(title, "uniq/Y", "slot", "slot.put(value@move)"));
        });
    }

    // SPEC 15.6.4 (PLAN G4243): a value that holds a callback, called behind a shared layer in a nested body, has the title that it is given by the comparison of the callback's signature with the one asked for, as in the body
    // around: the label keeps the title, and the titles may not change while it is used. That a callback only prints is not seen: its Type names `a`, for which the label has a place.
    [Theory]
    [InlineData("let run = Runner.init(g@move)|        run.go(slot, text)")]
    [InlineData("let run = Runner.init(g@move)|        let two = run@ref|        two.go(slot, text)")]
    [InlineData("let run = Runner.init(g@move)|        start(run@ref, slot, text)")]
    [InlineData("let o = Option.Some(Runner.init(g@move))|        match o@ref|            .Some(let r) => r.go(slot, text)|            .None => ()")]
    [InlineData("let d = Derived.init(g@move)|        d.go(slot, text)")]
    public void AHeldCallbackBehindASharedLayerTakesTheTitle(string use)
    {
        const string Runner = "open struct Runner<X> {origin s}|    public let g: (uniq/X, ref{s}/string) -> ()|    public init(g: (uniq/X, ref{s}/string) -> ()) => self.g = g@move|" +
            "    public func go(self: ref/Self, x: uniq/X, t: ref{s}/string) => self.g(x, t)|struct Derived<X> {origin s} : Runner<X>{s}|    public init(g: (uniq/X, ref{s}/string) -> ()) : base(g@move) => ()|" +
            "func start<X>(r: ref/Runner<X>{origin s}, x: uniq/X, t: ref{s}/string) => r.go(x, t)|";
        string Of(string body, string after)
            => Records(Labels(Runner, $"var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref|    var fill = func [text] (slot: uniq/X)|        let g: (uniq/X, ref{{a}}/string) -> () = func [] (s: uniq/X, t: ref{{a}}/string) => {body}|        {use}|    each(slots, fill@uniq)", after));
        Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of("s.put(t)", "    names@follow = [\"second\"]|"));
        Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of("Console.writeLine(t)", "    names@follow = [\"second\"]|"));
        Assert.Equal(string.Empty, Of("s.put(t)", string.Empty));
    }

    // SPEC 15.6.4, 15.6.5 (PLAN G4252): what proves a Constraint of a call in a nested body is a relation of that body, which no operand shows: `Runner<X>` goes over texts of its own Origin, so the title that a helper gives it by
    // the contract is one of the callback's, as in the body around. The same where a struct states the Constraint, where an identity leads to it, through a local of the callback, and in a callback inside it.
    [Theory]
    [InlineData("ref", "func start<R, X, V>(r: ref/R, x: uniq/X, t: V)|    R is Goer<X, V>|    r.go(x, t@move)|", "start(run@ref, slot, text)")]
    [InlineData("ref", "func start<R, X, V>(r: ref/R, x: uniq/X, t: V)|    R is Goer<X, V>|    r.go(x, t@move)|", "var own = text|        start(run@ref, slot, own)")]
    [InlineData("ref", "func start<R, X, V>(r: ref/R, x: uniq/X, t: V)|    R is Goer<X, V>|    r.go(x, t@move)|", "var step = func [text] (own: uniq/X)|            let h: (uniq/X, ref{a}/string) -> () = func [] (s: uniq/X, t: ref{a}/string) => s.put(t)|            let inner = Runner.init(h@move)|            start(inner@ref, own, text)|        turn(slot, step@uniq)")]
    [InlineData("uniq", "func start<R, X, V>(r: uniq/R, x: uniq/X, t: V)|    R is Goer<X, V>|    r.go(x, t@move)|", "start(run@uniq, slot, text)")]
    [InlineData("ref", "func start<R, X, V, W>(r: ref/R, x: uniq/X, t: W, sample: V)|    R is Goer<X, V>|    W is V|    r.go(x, t@move)|", "start(run@ref, slot, text, text)")]
    [InlineData("ref", "struct Desk<R, X, V>|    R is Goer<X, V>|    let run: R|    let first: V|    public init(run: R, first: V, none: Option<X>)|        self.run = run@move|        self.first = first@move|    public func start(self: ref/Self, x: uniq/X, t: V) => self.run.go(x, t@move)|", "let desk = Desk.init(run@move, text, Option<X>.None)|        desk.start(slot, text)")]
    public void WhatProvesAConstraintLeadsTheTitle(string layer, string helper, string use)
    {
        var runner = $"contract Goer<X, V>|    func go(self: {layer}/Self, x: uniq/X, t: V)|struct Runner<X> {{origin s}}|    Self is Goer<X, ref{{s}}/string>|    public let g: (uniq/X, ref{{s}}/string) -> ()|" +
            $"    public init(g: (uniq/X, ref{{s}}/string) -> ()) => self.g = g@move|    public func go(self: {layer}/Self, x: uniq/X, t: ref{{s}}/string) => self.g(x, t)|";
        string Of(string after)
            => Records(Labels(runner + helper, $"var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref|    var fill = func [text] (slot: uniq/X)|        let g: (uniq/X, ref{{a}}/string) -> () = func [] (s: uniq/X, t: ref{{a}}/string) => s.put(t)|        var run = Runner.init(g@move)|        {use}|    each(slots, fill@uniq)", after));
        Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of("    names@follow = [\"second\"]|"));
        Assert.Equal(string.Empty, Of(string.Empty));
    }

    // SPEC 15.6, 15.6.4 (PLAN G4252): such a relation passes nothing by itself, as in the body around: the title is compared with a lasting text by a contract of that text's Origin, or printed by a function that names `a`, and the
    // callback puts the lasting text.
    [Theory]
    [InlineData("let text = names@follow[0]@ref", "", " => both(slot, text, safe, func [] (t: ref{a}/string) => Console.writeLine(t), func [] (s: uniq/X, t: ref{a}/string) => s.put(t))")]
    [InlineData("var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref", "", " => both(slot, text, safe, func [] (t: ref{a}/string) => Console.writeLine(t), func [] (s: uniq/X, t: ref{a}/string) => s.put(t))")]
    [InlineData("var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref", "contract Filter<V>|    func wants(self: ref/Self, value: V) -> bool|", "|        let words = Words.init(safe)|        if wanted(words@ref, text) => slot.put(safe)")]
    [InlineData("var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref", "", "|        var step = func [text, safe] (own: uniq/X)|            let say = func [] (s: uniq/X, t: ref{a}/string) => Console.writeLine(t)|            let set = func [] (s: uniq/X, t: ref{a}/string) => s.put(t)|            say(own, text)|            set(own, safe)|        turn(slot, step@uniq)")]
    public void WhatACallbackOnlyComparesComesToNoLabel(string title, string filter, string callback)
    {
        var words = filter.Length == 0 ? string.Empty : "struct Words {origin w}|    Self is Filter<ref{w}/string>|    public let first: ref{w}/string|    public init(first: ref{w}/string) => self.first = first|" +
            "    public func wants(self: ref/Self, value: ref{w}/string) -> bool => value != self.first|func wanted<C, V>(filter: ref/C, value: V) -> bool|    C is Filter<V>|    return filter.wants(value@move)|";
        const string Both = "func both<S, T, U, L, G>(s: S, t: T, u: U, log: L, g: G)|    L is Callable<(T) -> ()>|    G is Callable<(S, U) -> ()>|    log(t@move)|    g(s@move, u@move)|";
        Assert.Equal(string.Empty, Records(Labels(Both + filter + words, $"{title}|    var fill = func [text, safe] (slot: uniq/X){callback}|    each(slots, fill@uniq)", "    names@follow = [\"second\"]|")
            .Replace("names: uniq{origin a}/Array<string>)", "names: uniq{origin a}/Array<string>, safe: ref{a}/string)", StringComparison.Ordinal)
            .Replace("    relabel(slots@uniq, names@uniq)", "    let safe = \"a lasting text\"\n    relabel(slots@uniq, names@uniq, safe@ref)", StringComparison.Ordinal)));
    }

    // SPEC 15.6: a value that holds no callback gets nothing behind a shared layer, at an exclusive place of its Fields either: it may be asked beside the title, and the titles may change afterwards.
    [Theory]
    [InlineData("struct Shelf {origin s}|    public let texts: Array<ref{s}/string>|    public init(texts: Array<ref{s}/string>) => self.texts = texts@move|", "let shelf = Shelf.init([text])")]
    [InlineData("struct Shelf {origin s, origin u}|    public let texts: uniq{u}/Array<ref{s}/string>|    public init(texts: uniq{u}/Array<ref{s}/string>) => self.texts = texts|", "var texts: Array<ref{a}/string> = []|        let shelf = Shelf.init(texts@uniq)")]
    public void AValueWithoutACallbackBehindASharedLayerTakesNothing(string shelf, string make)
        => Assert.Equal(string.Empty, Records(Labels(
            shelf + "    public func has(self: ref/Self, t: ref{s}/string) -> bool => self.texts.length > 3|",
            $"var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref|    var fill = func [text] (slot: uniq/X)|        {make}|        if shelf.has(text) => slot@follow.show()|    each(slots, fill@uniq)",
            "    names@follow = [\"second\"]|")));

    // SPEC 15.6.5, 15.6.4 (PLAN G4171, DECISIONS R7-M815): a nested body locks a cell and puts a line into the guard, so the cell keeps the line, whether the guard writes it at once or when it is dropped. The lock leads from
    // the guard to the cell and the put from the line to the guard, which no body around has a place for: what the one leaves there the other passes on. A body that prints the line beside the guard relates it to nothing. `@B` is what the body does with `@Y`.
    [Theory]
    [InlineData("var f = func [] (m: uniq/M, y: ref{q}/i32) -> ()|        @B|    f(m, line)", "y")]
    [InlineData("let f = func [] (m: uniq/M, y: ref{q}/i32) -> ()|        @B|    f(m, line)", "y")]
    [InlineData("var f = func [line] (m: uniq/M) -> ()|        @B|    f(m)", "line")]
    [InlineData("var f = func [line] (m: uniq/M) -> ()|        @B|    each(m, f@uniq)", "line")]
    [InlineData("var f = func [line] (m: uniq/M) -> ()|        let inner = func [line] (m: uniq/M) -> ()|            @B|        inner(m)|    f(m)", "line")]
    [InlineData("func f(m: uniq/M, y: ref{q}/i32) -> ()|        @B|    f(m, line)", "y")]
    public void ANestedBodyKeepsWhatItPutsIntoAGuardInWhatItLocks(string use, string line)
    {
        const string AtOnce = "    public init(t: uniq{a}/T) => self.t = t|    public func put(self: uniq/Self, x: T) -> () => self.t@follow = x@move|";
        const string WhenDropped = "    var x: Option<T>|    public init(t: uniq{a}/T)|        self.t = t|        self.x = .None|    public func put(self: uniq/Self, x: T) -> () => self.x = .Some(x@move)|" +
            "    drop|        match self.x@exchange(.None)|            .Some(let v) => self.t@follow = v@move|            .None => ()|";
        string[] own = ["var g = m.lock()|@Ig.put(@Y)", "var g = Option.Some(m.lock())|@Imatch g@uniq|@I    .Some(let s) => s.put(@Y)|@I    .None => ()|@Ig = .None"];
        string[] puts = line == "y" ? [.. own, "let g = fill(m.lock(), @Y)", "_ = fill(m.lock(), @Y)"] : own; // `fill` takes a line of the Contract's own Type.
        string[] prints = ["var g = m.lock()|@IConsole.writeLine(\"\\(@Y@follow)\")", "let g = m.lock()|@IConsole.writeLine(\"\\(@Y@follow)\")"];
        var inside = use[(use[..use.IndexOf("@B", StringComparison.Ordinal)].LastIndexOf('|') + 1)..use.IndexOf("@B", StringComparison.Ordinal)];
        string Of(string guard, string body, string end)
            => Records(("contract Put<E>|    func put(self: uniq/Self, x: E) -> ()|contract Lock<E>|    associate G{origin a} is Put<E> for uniq{a}/Self|    func lock(self: uniq{origin a}/Self) -> Self.G{a}|" +
                $"struct Guard<T> {{origin a}}|    Self is Put<T>|    let t: uniq{{a}}/T|{guard}struct Cell<T>|    Self is Lock<T>|    associate Lock<T>.G{{origin a}} is Guard<T>{{a}}|    public var r: T|    public init(r: T) => self.r = r@move|" +
                "    public func lock(self: uniq{origin a}/Self) -> Guard<T>{a} => Guard.init(self.r@uniq)|func fill<G, E>(g: G, y: E) -> G|    G is Put<E>|    var k = g@move|    k.put(y@move)|    return k@move|" +
                "func each<M, F>(m: uniq/M, f: uniq/F) -> ()|    F is Callable<uniq, (uniq/M) -> ()>|    f(m)|func run<M>(m: uniq/M, h: uniq{origin q}/Array<i32>) -> ()|    M is Lock<ref{q}/i32>|    let line = h@follow[0]@ref|    " +
                use.Replace("@B", body, StringComparison.Ordinal).Replace("@I", inside, StringComparison.Ordinal).Replace("@Y", line, StringComparison.Ordinal) +
                $"|{end}public func main()|    var h: Array<i32> = [41, 42]|    let d: i32 = 7|    var c = Cell.init(d@ref)|    run(c@uniq, h@uniq)|    Console.writeLine(\"\\(c.r@follow)\")|").Replace('|', '\n'));
        const string Write = "    h@follow = [1001, 1002, 1003]|";
        Assert.All(new[] { AtOnce, WhenDropped }, guard =>
        {
            Assert.All(puts, body => Assert.Equal("ComparisonLoanConflict_Kd h@follow = [1001, 1002, 1003]", Of(guard, body, Write)));
            Assert.All(puts, body => Assert.Equal(string.Empty, Of(guard, body, string.Empty)));
            Assert.All(prints, body => Assert.Equal(string.Empty, Of(guard, body, Write)));
        });
    }

    // SPEC 15.6.4: what such a body hands on by a guard is the line that it is given there, not its own borrow of the cell: nothing unseen names that Origin, so whatever the body calls was written for every choice of it. So a closure that holds
    // the cell may be called again, and the lines may change where it only prints them. `@B(x)` puts `x` into the guard `g` or prints it.
    [Theory]
    [InlineData("Lock", "uniq/M", "do|        let k = m@follow@uniq|        var f = func [line, k@move] () -> ()|            var g = k.lock()|            @B(line)|        f()")]
    [InlineData("Lock", "uniq/M", "do|        let k = m@follow@uniq|        var f = func [k@move] (y: ref{q}/i32) -> ()|            var g = k.lock()|            @B(y)|        f(line)")]
    [InlineData("Lock", "uniq/M", "do|        var job = Job.init(m, line)|        var f = func [job@move] () -> ()|            var g = job.m.lock()|            @B(job.line)|        f()")]
    [InlineData("Lock", "uniq/M", "let f = func [] (m: uniq/M, y: ref{q}/i32) -> ()|        func open(m: uniq/M, y: ref{q}/i32) -> M.G{m}|            var g = m.lock()|            @B(y)|            return g@move|        let g = open(m, y)|    f(m, line)")]
    [InlineData("Room", "uniq/M", "let f = func [line] (m: uniq/M) -> ()|        let d = m.enter()|        var g = d@move.open()|        @B(line)|    f(m)")]
    [InlineData("Lock", "uniq/M", "func f<F>(m: uniq/M, y: ref{q}/i32, w: F) -> ()|        F is Callable<(uniq/M.G{m}, ref{q}/i32) -> ()>|        var g = m.lock()|        w(g@uniq, y)|    f(m, line, func [] (g, y) => @B(y))")]
    [InlineData("Lock", "uniq/M", "func open<F>(m: uniq/M, w: F) -> ()|        F is Callable<(uniq/M.G{m}) -> ()>|        var g = m.lock()|        w(g@uniq)|    let f = func [line] (m: uniq/M) -> () => open(m, func [line] (g) => @B(line))|    f(m)")]
    public void ANestedBodyHandsOnTheLineAndNotTheBorrowOfWhatItLocks(string contract, string cell, string use)
    {
        const string Write = "    h@follow = []|";
        Assert.Equal("ComparisonLoanConflict_Kd h@follow = []", Of("g.put(", ")", Write));
        Assert.Equal(string.Empty, Of("g.put(", ")", string.Empty));
        Assert.Equal(string.Empty, Of("Console.writeLine(\"\\(", "@follow)\")", Write));

        string Of(string before, string after, string end)
            => Records(Locking(contract, cell, Regex.Replace(use, @"@B\((.*?)\)", $"{before}$1{after}"), end));
    }

    // The same where the closure is called twice, also where it puts the line each time or takes the cell at a declared Origin, and where the cell is locked once more afterwards (`end`).
    [Theory]
    [InlineData("uniq/M", "let k = m@follow@uniq|        var f = func [k@move] () -> ()|            var g = k.lock()|        f()|        f()", "")]
    [InlineData("uniq/M", "let k = m@follow@uniq|        var f = func [line, k@move] () -> ()|            var g = k.lock()|            Console.writeLine(\"\\(line@follow)\")|        f()|        f()", "")]
    [InlineData("uniq/M", "let k = m@follow@uniq|        var f = func [k@move] (y: ref/i32) -> ()|            var g = k.lock()|            Console.writeLine(\"\\(y@follow)\")|        f(line)", "    h@follow = []|")]
    [InlineData("uniq/M", "let k = m@follow@uniq|        var f = func [line, k@move] (y: ref{q}/i32) -> ()|            var g = k.lock()|            g.put(line)|        f(line)|        f(line)", "")]
    [InlineData("uniq/M", "let k = m@follow@uniq|        var f = func [k@move] (y: ref{q}/i32) -> ()|            var g = k.lock()|            g.put(y)|        f(line)", "    var last = m.lock()|")]
    [InlineData("uniq{origin o}/M", "var f = func [] (m: uniq{o}/M, y: ref{q}/i32) -> ()|            var g = m.lock()|            g.put(y)|        f(m, line)|        f(m, line)", "")]
    public void AClosureThatLocksWhatItHoldsKeepsNoBorrowOfItself(string cell, string use, string end)
        => Assert.Equal(string.Empty, Records(Locking("Lock", cell, $"do|        {use}", end)));

    // SPEC 15.6.4, 8.5.4: the borrow of the cell goes on with the guard that is made of it, wherever a nested body lets the guard go: a store that takes the guard keeps the cell locked, also where the guard has a line, has been in another
    // place, and has been through another callable. `@B` is what the body does with the cell, the line and the store.
    [Theory]
    [InlineData("out.take(m.lock())")]
    [InlineData("var g = m.lock()|        g.put(y)|        out.take(g@move)")]
    [InlineData("var g = m.lock()|        g.put(y)|        var k: Option<M.G{o}> = .None|        k = .Some(g@move)|        match k@move|            .Some(let v) => out.take(v@move)|            .None => ()")]
    [InlineData("var g = m.lock()|        g.put(y)|        let give = func [] (g: M.G{o}, out: uniq/H) -> () => out.take(g@move)|        give(g@move, out)")]
    [InlineData("var g = m.lock()|        var put = func [g@uniq] (y: ref{q}/i32) -> () => g.put(y)|        put(y)|        out.take(g@move)")]
    public void AStoreThatANestedBodyGivesAGuardKeepsWhatTheGuardLocks(string body)
    {
        Assert.Equal("ComparisonLoanConflict_Kd m", Of("    let again = m.lock()|    Console.writeLine(\"\\(out.count())\")|"));
        Assert.Equal(string.Empty, Of("    Console.writeLine(\"\\(out.count())\")|"));

        string Of(string end)
            => Records("contract Hold<E>\n    func take(self: uniq/Self, x: E)\n    func count(self: ref/Self) -> i32\n" +
                Locking("Lock", "uniq{origin o}/M", $"let go = func [] (m: uniq{{o}}/M, y: ref{{q}}/i32, out: uniq/H) -> ()|        {body}|    go(m, line, out)", end)
                    .Replace("func run<M>(", "func run<M, H>(out: uniq/H, ", StringComparison.Ordinal).Replace("    M is Lock<ref{q}/i32>\n", "    M is Lock<ref{q}/i32>\n    H is Hold<M.G{o}>\n", StringComparison.Ordinal));
    }

    // SPEC 15.6.4, 15.3.5 (PLAN G4243, harm): a callback gives its title to a callable that a struct holds, whose signature alone says that the title stands at `a` there, by the Type that a call gave the struct (`G`) or by the Origin
    // of the struct (`s`). A flow of the struct relates the Origins of its signatures by their variance, so the label keeps the title wherever the struct has been, and none does where the callable has no label. `@R` makes the struct.
    [Theory]
    [InlineData("let run = @R", "run")]
    [InlineData("let run = @R|        var two = run@move", "two")]
    [InlineData("let run = @R|        let two = (run@move, 1)", "two.0")]
    [InlineData("let run = @R|        let two = hand(run@move)", "two")]
    [InlineData("let run = @R|        let two = run@ref", "two")]
    [InlineData("let runs = [@R]|        for run in runs@ref => @C", "run")]
    [InlineData("let run = Option.Some(@R)|        match run@ref|            .Some(let two) => @C|            .None => ()", "two")]
    public void ACallbackKeepsTheTitleThatItGivesACallableInAStruct(string use, string name)
    {
        const string Given = "struct Run<S, T, G>|    G is Callable<(S, T) -> ()>|    public let g: G|    public init(g: G) => self.g = g@move|    public func go(self: ref/Self, s: S, t: T) => self.g(s@move, t@move)|";
        const string Named = "struct Run<Y> {origin s}|    public let g: (uniq/Y, ref{s}/string) -> ()|    public init(g: (uniq/Y, ref{s}/string) -> ()) => self.g = g@move|    public func go(self: ref/Self, y: uniq/Y, t: ref{s}/string) => self.g(y, t)|";
        const string Write = "    names@follow = [\"second\"]|";
        Assert.All(new[] { Given, Named }, run =>
        {
            Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of(run, "uniq/X", "s.put(t)", "slot", Write));
            Assert.Equal(string.Empty, Of(run, "uniq/X", "s.put(t)", "slot", string.Empty));
            Assert.Equal(string.Empty, Of(run, "uniq/i32", "Console.writeLine(t)", "n@uniq", Write));
        });

        string Of(string run, string first, string body, string slot, string end)
        {
            var called = use.Contains("@C", StringComparison.Ordinal) ? use : use + "|        @C";
            return Records((LabelTypes + run + "func hand<T>(x: T) -> T => x@move|func relabel<X>(slots: uniq/Array<X>, names: uniq{origin a}/Array<string>)|    X is Slot<ref{a}/string>|    var title = names@follow[0]@ref|" +
                $"    let fill = func [title] (slot: uniq/X)|        var n = 1|        let g: ({first}, ref{{a}}/string) -> () = func [] (s: {first}, t: ref{{a}}/string) => {body}|        " +
                called.Replace("@R", "Run.init(g@move)", StringComparison.Ordinal).Replace("@C", $"{name}.go({slot}, title)", StringComparison.Ordinal) +
                $"|    for slot in slots@follow@uniq => fill(slot)|{end}    slots@follow[0].show()|public func main() => ()|").Replace('|', '\n'));
        }
    }

    // A runner that puts a text at `s` into a label, one that keeps a text of its own, and what makes, sets and starts one.
    private const string Runners =
        "contract Goer<X, V>|    func go(self: ref/Self, x: uniq/X, t: V)|struct Runner<X> {origin s}|    Self is Goer<X, ref{s}/string>|    public var g: (uniq/X, ref{s}/string) -> ()|" +
        "    public init(g: (uniq/X, ref{s}/string) -> ()) => self.g = g@move|    public func go(self: ref/Self, x: uniq/X, t: ref{s}/string) => self.g(x, t)|" +
        "    public func set(self: uniq/Self, g: (uniq/X, ref{s}/string) -> ()) => self.g = g@move|" +
        "    public func give(self: uniq/Self) -> ((uniq/X, ref{s}/string) -> ()) => self.g@exchange(func [] (x: uniq/X, t: ref/string) => ())|" +
        "struct Kept<X> {origin s}|    public let g: (uniq/X, ref{s}/string) -> ()|    public let keep: ref{s}/string|    public init(g: (uniq/X, ref{s}/string) -> (), keep: ref{s}/string)|        self.g = g@move|" +
        "        self.keep = keep|    public func go(self: ref/Self, x: uniq/X, t: ref{s}/string) => self.g(x, t)|struct Sayer {origin s}|    public let g: (ref{s}/string) -> ()|" +
        "    public init(g: (ref{s}/string) -> ()) => self.g = g@move|    public func go(self: ref/Self, t: ref{s}/string) => self.g(t)|func start<R, X, V>(r: ref/R, x: uniq/X, t: V)|    R is Goer<X, V>|    r.go(x, t@move)|" +
        "func fit<X>(r: uniq/Runner<X>{origin s}, g: (uniq/X, ref{s}/string) -> ()) => r@follow.g = g@move|func setter<X>(p: ref{origin a}/string) -> (uniq/X, ref{a}/string) -> ()|    X is Slot<ref{a}/string>|" +
        "    return func [] (s: uniq/X, t: ref{a}/string) => s.put(t)|";

    private const string LentQueue = "contract Shelf<V>|    func put(self: uniq/Self, value: V)|contract Queue|    associate Item|    func drain<F>(self: uniq/Self, use: uniq/F)|        F is Callable<uniq, (Self.Item) -> ()>|" +
        "    func each<F>(self: uniq/Self, use: uniq/F)|        F is Callable<uniq, (uniq/Self) -> ()>|";

    // SPEC 15.6.5, 15.6.4 (PLAN G4160, harm): what one body of a nest relates answers what a callable whose body is not seen may do in another: the title stands at the Origin of the runner, the runner's function takes it at `a`, and the
    // two are related in one body, in the other, or a half in each. `@P` is the text that is put, the other one is printed; `@G` makes the function that puts a text at `a`.
    [Theory]
    [InlineData("@G|        let run = Runner.init(g@move)|        run.g(slot, @P)")]
    [InlineData("@G|        var run = Runner<X>.init(func [] (s: uniq/X, t: ref/string) => s.show())|        run.set(g@move)|        run.go(slot, @P)")]
    [InlineData("@G|        var run = Runner<X>.init(func [] (s: uniq/X, t: ref/string) => s.show())|        fit(run@uniq, g@move)|        run.go(slot, @P)")]
    [InlineData("let run = Kept.init(setter<X>(safe), safe)|        run.go(slot, @P)")]
    [InlineData("let run = Kept.init(setter<X>(safe), @P)|        run.g(slot, run.keep)")]
    [InlineData("let put = @P|        var step = func [put] (own: uniq/X)|            @G|            let run = Runner.init(g@move)|            start(run@ref, own, put)|        turn(slot, step@uniq)")]
    [InlineData("var put = safe|        if title@follow == safe@follow => put = @P|        var step = func [put] (own: uniq/X)|            @G|            let run = Runner.init(g@move)|            start(run@ref, own, put)|        turn(slot, step@uniq)")]
    [InlineData("@G|        let run = Runner.init(g@move)|        let put = @P|        var step = func [put, run@ref] (own: uniq/X) => start(run, own, put)|        turn(slot, step@uniq)")]
    [InlineData("let put = @P|        var step = func [put, given] (own: uniq/X) => start(given, own, put)|        turn(slot, step@uniq)")]
    [InlineData("let put = @P|        var step = func [put] (own: uniq/X)|            let last = put|            var more = func [last] (mine: uniq/X)|                @G|                let run = Runner.init(g@move)|                start(run@ref, mine, last)|            turn(own, more@uniq)|        turn(slot, step@uniq)")]
    public void ACallbackKeepsTheTitleWhicheverBodyRelatesIt(string body)
    {
        const string Write = "    names@follow = [\"second\"]|";
        Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of("title", "safe", Write));
        Assert.Equal(string.Empty, Of("title", "safe", string.Empty));
        Assert.Equal(string.Empty, Of("safe", "title", Write));

        string Of(string put, string print, string end)
            => Records((LabelTypes + Runners + "func relabel<X, R>(slots: uniq/Array<X>, names: uniq{origin a}/Array<string>, safe: ref{a}/string, given: ref/R)|    X is Slot<ref{a}/string>|    R is Goer<X, ref{a}/string>|" +
                $"    let title = names@follow[0]@ref|    let fill = func [title, safe, given] (slot: uniq/X)|        Console.writeLine({print})|        " +
                body.Replace("@P", put, StringComparison.Ordinal).Replace("@G", "let g: (uniq/X, ref{a}/string) -> () = func [] (s: uniq/X, t: ref{a}/string) => s.put(t)", StringComparison.Ordinal) +
                $"|    for slot in slots@follow@uniq => fill(slot)|{end}    slots@follow[0].show()|public func main() => ()|").Replace('|', '\n'));
    }

    // The same where the callable that is not seen only prints the title, and another text is put: a relation alone moves nothing, in one body and in two.
    [Theory]
    [InlineData("@S|        say.go(title)|        slot.put(safe)")]
    [InlineData("var step = func [title, safe] (own: uniq/X)|            @S|            say.go(title)|            own.put(safe)|        turn(slot, step@uniq)")]
    public void ACallbackThatPrintsTheTitleByACallableKeepsItNot(string body)
        => Assert.Equal(string.Empty, Records((LabelTypes + Runners + "func relabel<X>(slots: uniq/Array<X>, names: uniq{origin a}/Array<string>, safe: ref{a}/string)|    X is Slot<ref{a}/string>|    let title = names@follow[0]@ref|" +
            "    let fill = func [title, safe] (slot: uniq/X)|        " + body.Replace("@S", "let say = Sayer.init(func [] (t: ref{a}/string) => Console.writeLine(t))", StringComparison.Ordinal) +
            "|    for slot in slots@follow@uniq => fill(slot)|    names@follow = [\"second\"]|    slots@follow[0].show()|public func main() => ()|").Replace('|', '\n')));

    // SPEC 15.6.4, 15.6.5: a callback fills what the caller lent, a requirement runs it, and the function has the lent thing again. That the callback reads the region of its capture as the lender's Origin is a premise of its body and
    // relates the two for nobody else. Fail-before on b93db8cb58, which stands on no dev: every row had `ComparisonLoanConflict_Kd` at `@U`.
    [Theory]
    [InlineData("Array<Q.Item>", "into.append(item@move)", "into.reverse()")]
    [InlineData("Array<i32>", "into.append(1)", "into.reverse()")]
    [InlineData("Array<i32>", "fill(into, 1)", "into.reverse()")]
    [InlineData("Array<i32>", "for n in into@follow@uniq => n@follow *= 2", "into.reverse()")]
    [InlineData("Basket", "into.items.append(1)", "into.items.reverse()")]
    [InlineData("i32", "bump(into)", "bump(into)")]
    public void WhatTheCallerLentIsFreeAgainBehindACallbackThatFillsIt(string lent, string fill, string use)
        => Assert.Equal(string.Empty, Records((LentQueue + "struct Basket|    public var items: Array<i32>|func fill(list: uniq/Array<i32>, n: i32) => list.append(n)|func bump(n: uniq/i32) => n@follow += 1|" +
            $"func move<Q>(queue: uniq/Q, into: uniq/{lent})|    Q is Queue|    do|        var add = func [into] (item: Q.Item)|            {fill}|        queue.drain(add@uniq)|    {use}|public func main() => ()|").Replace('|', '\n')));

    // What such a callback keeps stays: a title of the names in the lent list, a borrow of the lent list in the shelf that the requirement gives it.
    [Theory]
    [InlineData("Array<ref{a}/string>, names: uniq{origin a}/Array<string>", "let kept = names@follow[0]@ref", "(item: Q.Item) => into.append(kept)", "into, kept", "names@follow = [\"second\"]", "ComparisonLoanConflict_Kd names@follow = [\"second\"]")]
    [InlineData("Array<i32>", "let kept = into@follow@ref", "(item: uniq/Q) => item.put(kept)", "kept", "into.append(2)", "CallActivationConflict_Kd into.append(2)")]
    public void WhatACallbackKeepsOfALentListStays(string lent, string title, string add, string captures, string write, string records)
    {
        Assert.Equal(records, Of(write));
        Assert.Equal(string.Empty, Of("()"));

        string Of(string end)
            => Records((LentQueue + $"func move<Q>(queue: uniq/Q, into: uniq{{origin i}}/{lent})|    Q is Queue|    Q is Shelf<ref{{i}}/Array<i32>>|    {title}|    do|        var add = func [{captures}] {add}|" +
                $"        queue.{(add.StartsWith("(item: uniq", StringComparison.Ordinal) ? "each" : "drain")}(add@uniq)|    {end}|public func main() => ()|").Replace('|', '\n'));
    }

    // SPEC 15.6.5, 15.6.4: two callbacks side by side: `make` relates the region of `best` with `a`, which the function itself need not (a nested body reads the region of a `var` as its candidate), `fill` has the callable that is not
    // seen. Whoever has both has the relations of both, however it comes to them. `@U` uses the two.
    [Theory]
    [InlineData("for one in slots@follow@uniq => fill(one, make(), best)")]
    [InlineData("let run = make()|    for one in slots@follow@uniq => run.go(one, best)")]
    [InlineData("let both = func [make@ref, fill@ref] (slot: uniq/X, t: ref{best}/string) => fill(slot, make(), t)|    for one in slots@follow@uniq => both(one, best)")]
    [InlineData("let makes = [make@move]|    for one in slots@follow@uniq|        for make in makes@ref => fill(one, make(), best)")]
    [InlineData("work(slots, make@ref, fill@ref, best)")]
    [InlineData("var next = best|    let hand = func [] (e: Runner<X>{best}) -> Runner<X>{next}|        var from = e@move|        return Runner<X>.init(from.give())|    for one in slots@follow@uniq|        let run = hand(make())|        run.go(one, next)")]
    public void TwoCallbacksKeepTheTitleThatOneRelatesAndTheOtherPuts(string use)
    {
        const string Write = "    names@follow = [\"second\"]|";
        Assert.All(new[] { "let best = names@follow[0]@ref|", "var best = names@follow[0]@ref|    if names@follow.length > 1 => best = names@follow[1]@ref|" }, best =>
        {
            Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Of(best, string.Empty, Write));
            Assert.Equal(string.Empty, Of(best, Write, string.Empty));
        });

        string Of(string best, string before, string after)
            => Records((LabelTypes + Runners + "func work<X, D, T, S, F>(slots: uniq/Array<X>, make: ref/S, fill: ref/F, t: T)|    S is Callable<() -> D>|    F is Callable<(uniq/X, D, T) -> ()>|    T is Copy|" +
                "    for slot in slots@follow@uniq => fill(slot, make(), t)|func relabel<X>(slots: uniq/Array<X>, names: uniq{origin a}/Array<string>)|    X is Slot<ref{a}/string>|" +
                $"{before}    {best}    let make = func [] () -> Runner<X>{{best}} => Runner<X>.init(func [] (x: uniq/X, t: ref{{a}}/string) => x.put(t))|" +
                $"    let fill = func [] (slot: uniq/X, d: Runner<X>{{best}}, t: ref{{best}}/string) => d.go(slot, t)|    {use}|{after}    slots@follow[0].show()|public func main() => ()|").Replace('|', '\n'));
    }

    // SPEC 15.6.4: a premise names the borrow of the cell where the guard takes lines at this one choice alone, `M.G{o} is Put<ref{q}/i32>`: the cell keeps the line. (That it keeps the borrow too, where the closure is called
    // again, the compiler does not say: artifacts/units/nest/p/prem-twice-x, docs/UNSETTLED_CODE.md.)
    [Theory]
    [InlineData("g.put(y)|        f(m, line)", "    h@follow = []|", "ComparisonLoanConflict_Kd h@follow = []")]
    [InlineData("g.put(y)|        f(m, line)", "", "")]
    [InlineData("Console.writeLine(\"\\(y@follow)\")|        f(m, line)", "    h@follow = []|", "")]
    public void AGuardThatTakesLinesAtOneChoiceAloneRelatesAll(string body, string end, string records)
        => Assert.Equal(records, Records(Locking("Lock", "uniq{origin o}/M", $"do|        var f = func [] (m: uniq{{o}}/M, y: ref{{q}}/i32) -> ()|            var g = m.lock()|            {body}", end)
            .Replace("is Put<E> for uniq{a}/Self\n    func lock(", "for uniq{a}/Self\n    func lock(", StringComparison.Ordinal).Replace("    M is Lock<ref{q}/i32>\n", "    M is Lock<ref{q}/i32>\n    M.G{o} is Put<ref{q}/i32>\n", StringComparison.Ordinal)));

    // Such a name is each callable's own: what comes to `a` in the hands of one that prints it comes to no other's that puts a text of `a` into the label, and to no value beside them that has `a` in its Type.
    // An Origin that a use gives in a Type argument is no name of the callable's (`note<ref{a}/string>`).
    [Theory]
    [InlineData("func both<S, T, U, L, G>(s: S, t: T, u: U, log: L, g: G)|    U is Copy|    L is Callable<(T, U) -> ()>|    G is Callable<(S, U) -> ()>|    log(t@move, u)|    g(s@move, u)|", "both(slots@follow[0]@uniq, text, safe, @L, func [] (s: uniq/X, t: ref{a}/string) => s.put(t))")]
    [InlineData("func apply<S, T, G>(s: S, t: T, g: G)|    G is Callable<(S, T) -> ()>|    g(s@move, t@move)|", "var fill = func [text] (slot: uniq/X)|        func note<T>(s: uniq/X, t: T) => Console.writeLine(\"noted\")|        apply(slot, text, note<ref{a}/string>)|    each(slots, fill@uniq)")]
    [InlineData("func beside<T, U, V, L>(t: T, u: U, v: V, log: L)|    L is Callable<(T, V) -> ()>|    log(t@move, v@move)|", "beside(text, held, safe, @L)")]
    public void ANameOfTheBodiesAroundIsOneCallablesOwn(string helper, string use)
        => Assert.All(new[] { "let text = names@follow[0]@ref", "var text = names@follow[0]@ref|    if names@follow.length > 1 => text = names@follow[1]@ref" }, title => Assert.Equal(
            string.Empty,
            Records((LabelTypes + helper + "func relabel<X>(slots: uniq/Array<X>, names: uniq{origin a}/Array<string>, safe: ref{a}/string, held: uniq/Option<ref{a}/string>)|    X is Slot<ref{a}/string>|    " + title + "|    " +
                use.Replace("@L", "func [] (t: ref{a}/string, u: ref{a}/string) => Console.writeLine(t)", StringComparison.Ordinal) +
                "|    names@follow = [\"second\"]|    slots@follow[0].show()|    match held@follow|        .Some(let shown) => Console.writeLine(shown)|        .None => ()|public func main() => ()|").Replace('|', '\n'))));

    // SPEC 15.6.5, 15.6.4 (PLAN G3545, DECISIONS R7-M815): what a Closure stores from one capture into another belongs to each of its Types, so to a `var` local's that is moved into a requirement with a Type parameter of
    // its own, whose body no one sees: the source may change while the other capture's referent is not read again, and not before it is.
    [Theory]
    [InlineData("contract Sink<T>|    func put(self: uniq/Self, v: T)|struct Kept<T>|    T is Copy|    Self is Sink<T>|    public var v: T|    public init(v: T) => self.v = v|    public func put(self: uniq/Self, v: T) => self.v = v|", "m: uniq{origin a}/Array<i32>, k: ref{origin b}/i32", "a outlives b|    let e: ref{a}/Array<i32> = m@follow@ref|    var s: Kept<ref{b}/i32> = Kept<ref{b}/i32>.init(k)", "e, s@uniq", "s.put(e@follow[0]@ref)", "s.v@follow")]
    [InlineData("", "m: uniq{origin b}/Array<i32>, k: ref{b}/i32", "let e: ref{b}/Array<i32> = m@follow@ref|    var s: ref{b}/i32 = k", "e, s@uniq", "s@follow = e@follow[0]@ref", "s@follow")]
    [InlineData("", "h: (ref{b}/Array<i32>, uniq/ref{b}/i32) -> (), m: uniq{origin b}/Array<i32>, k: ref{b}/i32", "let e: ref{b}/Array<i32> = m@follow@ref|    var s: ref{b}/i32 = k", "e, s@uniq, h@ref", "h(e, s)", "s@follow")]
    public void WhatAClosureOfAVarStoresOutlastsARequirementThatRunsIt(string declarations, string inputs, string locals, string captures, string store, string read)
    {
        string Of(string early, string late)
            => Records(("func see(n: i32) => ()|contract Runs|    func go<F>(self: ref/Self, f: F)|        F is Callable<uniq, () -> ()>|" + declarations + $"func mid<X>(x: X, {inputs})|    X is Runs|    {locals}|    do|        var f = func [{captures}] () => {store}|" +
                $"        x.go(f@move)|{early}    m@follow = [91, 91]|{late}public func main() => ()|").Replace('|', '\n'));
        Assert.Equal(string.Empty, Of($"    see({read})|", string.Empty));
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = [91, 91]", Of(string.Empty, $"    see({read})|"));
    }

    // The same for a clause around, of a function and of a Type whose member the body stands in, and for the well-formedness of an input's Type around. `@R` is what the body does: with the first text it
    // relates nothing, with the second it does what the declarations around let it do.
    [Theory]
    [InlineData("func f(value: uniq{origin p}/i32, other: uniq{origin q}/i32)|    p outlives q|    var v = value@move|    var h = func [v] (x: uniq{q}/i32) -> uniq{q}/i32 => @R|    let a = h(other)|    v@follow = 3|    a@follow = 1|", "x", "v", "UnprovenOriginRelation_Kd v; ComparisonLoanConflict_Kd v@follow = 3")]
    [InlineData("func f(value: uniq{origin p}/i32, other: ref{origin q}/i32, both: Option<ref{q}/ref{p}/i32>)|    let v: ref{p}/i32 = value@follow@ref|    let h = func [v] (x: ref{q}/i32) -> ref{q}/i32 => @R|    let a = h(other)|    value@follow = 3|    see(a)|", "x", "v", "ComparisonLoanConflict_Kd value@follow = 3")]
    [InlineData("func f(names: uniq{origin p}/Array<string>, held: uniq/Option<ref{origin q}/string>)|    p outlives q|    func pass(text: ref{p}/string, into: uniq/Option<ref{q}/string>) => @R|    pass(names@follow[0]@ref, held)|    names@follow = [\"second\"]|    see(held)|", "Console.writeLine(text)", "into@follow = .Some(text)", "ComparisonLoanConflict_Kd names@follow = [\"second\"]")]
    [InlineData("struct Desk {origin p, origin q}|    p outlives q|    let first: ref{p}/i32|    let second: ref{q}/i32|    public init(first: ref{p}/i32, second: ref{q}/i32)|        self.first = first|        self.second = second|    public func work(self: ref/Self, names: uniq{p}/Array<string>, held: uniq/Option<ref{q}/string>)|        func pass(text: ref{p}/string, into: uniq/Option<ref{q}/string>) => @R|        pass(names@follow[0]@ref, held)|        names@follow = [\"second\"]|        let last = held@follow|", "Console.writeLine(text)", "into@follow = .Some(text)", "ComparisonLoanConflict_Kd names@follow = [\"second\"]")]
    public void AClauseAroundANestedBodyIsNoPartOfItsContract(string declaration, string alone, string related, string records)
    {
        string Of(string body) => Records($"func see<T>(value: T) => ()|{declaration.Replace("@R", body, StringComparison.Ordinal)}public func main() => ()|".Replace('|', '\n'));
        Assert.Equal(string.Empty, Of(alone));
        Assert.Equal(records, Of(related));
    }

    // What the signature of a nested body states itself stays its contract, whatever the body does: a clause of its own, a Function value that it takes, and one Type for two that an identity around it makes one.
    [Theory]
    [InlineData("func relabel<X>(slots: uniq/Array<X>, names: uniq{origin a}/Array<string>)|    X is Slot<ref{a}/string>|    func fill<Y>(slot: uniq/Y, value: ref{origin o}/string)|        Y is Slot<ref{o}/string>|        Console.writeLine(value)|    fill(slots@follow[0]@uniq, names@follow[0]@ref)|    names@follow = [\"second\"]|    slots@follow[0].show()|")]
    [InlineData("func relabel<X>(slots: uniq/Array<X>, names: uniq{origin a}/Array<string>)|    X is Slot<ref{a}/string>|    let fill = func [] (slot: uniq/X, value: ref{a}/string, how: (uniq/X, ref{a}/string) -> ()) => Console.writeLine(value)|    fill(slots@follow[0]@uniq, names@follow[0]@ref, func (s: uniq/X, t: ref{a}/string) => s.put(t))|    names@follow = [\"second\"]|    slots@follow[0].show()|")]
    [InlineData("contract It|    associate Item|func f<X>(x: ref/X, names: uniq{origin a}/Array<string>, slot: uniq/X.Item)|    X is It|    X.Item is ref{a}/string|    var fill = func [] (s: uniq/X.Item, t: ref{a}/string) => Console.writeLine(t)|    fill(slot, names@follow[0]@ref)|    names@follow = [\"second\"]|    Console.writeLine(slot@follow)|")]
    public void WhatANestedBodysOwnSignatureStatesIsItsContract(string declaration)
        => Assert.Equal("ComparisonLoanConflict_Kd names@follow = [\"second\"]", Records((LabelTypes + declaration + "public func main() => ()|").Replace('|', '\n')));

    // A nested body that makes a callable from what it was given and calls it gives back the title alone, so the key may change while the title is read: the group of that callable decides nothing against its own signature.
    [Theory]
    [InlineData("func label(key: ref/string, title: ref{origin o}/string) -> ref{o}/string|        let copy = key|        let form = made(copy, title)|        return form(copy, title)")]
    [InlineData("let label = func (key: ref{k}/string, title: ref{t}/string) -> ref{t}/string|        let copy = key|        let form = made(copy, title)|        return form(copy, title)")]
    [InlineData("let label = func (key: ref{k}/string, title: ref{t}/string) -> ref{t}/string|        var copy = key|        let form = made(copy, title)|        return form(copy, title)")]
    [InlineData("let label = func (key: ref{k}/string, title: ref{t}/string) -> ref{t}/string|        ()|        let form = made(key, title)|        return form(key, title)")]
    [InlineData("let label = func (key: ref{k}/string, title: ref{t}/string) -> ref{t}/string|        var copy = key|        let form: (ref{copy}/string, ref{t}/string) -> ref{t}/string = func (a: ref{copy}/string, b: ref{t}/string) -> ref{t}/string => b|        return form(copy, title)")]
    [InlineData("let label = func (key: ref{k}/string, title: ref{t}/string) -> ref{t}/string|        let copy = key|        let form: (ref{copy}/string, ref{t}/string) -> ref{t}/string = func (a: ref{copy}/string, b: ref{t}/string) -> ref{t}/string => b|        return form(copy, title)")]
    public void ANestedBodyThatUsesACallableOfItsOwnKeepsToItsSignature(string label)
        => Assert.Equal(
            string.Empty,
            Records(("func made(key: ref{origin k}/string, title: ref{origin t}/string) -> (ref{k}/string, ref{t}/string) -> ref{t}/string|    return func (a: ref{k}/string, b: ref{t}/string) -> ref{t}/string => b|" +
                "public func main()|    var keyText = \"the key\"|    var titleText = \"the title\"|    let k = keyText@ref|    let t = titleText@ref|    " + label +
                "|    let shown = label(k, t)|    keyText = \"another\"|    Console.writeLine(shown)|").Replace('|', '\n')));

    // A callback over a title and a longer note, of which it changes its own title by a helper that it does not see, or by itself: only a label that gets the note keeps it.
    [Theory]
    [InlineData("ref{b}/string", "Console.writeLine(title)|        pick(title@uniq, note)", false)]
    [InlineData("ref{b}/string", "pick(title@uniq, note)|        slot.put(title)", true)]
    [InlineData("ref{b}/string", "slot.put(title)|        pick(title@uniq, note)", true)]
    [InlineData("ref/string", "slot.put(title)|        pick(title@uniq, note)", false)]
    [InlineData("ref/string", "slot.put(title)|        Console.writeLine(note)|        title = other", false)]
    [InlineData("ref/string", "slot.put(title)|        title = note", true)]
    public void ACallbackThatChangesItsTitleKeepsWhatItPuts(string second, string body, bool keeps)
        => Assert.Equal(
            keeps ? "ComparisonLoanConflict_Kd notes@follow = [\"second\"]" : string.Empty,
            Records((LabelTypes + "func relabel<X, K>(slots: uniq/Array<X>, title: ref{origin a}/string, notes: uniq{origin b}/Array<string>, pick: ref/K)|    b outlives a|    X is Slot<ref{a}/string>|" +
                $"    K is Callable<(uniq/ref{{a}}/string, {second}) -> ()>|    let note = notes@follow[0]@ref|    let other = title|    var fill = func [var title, note, pick, other] (slot: uniq/X)|        {body}|" +
                "    each(slots, fill@uniq)|    notes@follow = [\"second\"]|    slots@follow[0].show()|public func main() => ()|").Replace('|', '\n')));

    [Fact]
    public void LabelsWrittenByACallbackShowTheirTitle()
        => ScalarEmissionTest.EmitFixture(
            "ClosureLabels",
            Labels(string.Empty, "let title = names@follow[0]@ref|    var fill = @W|    each(slots, fill@uniq)", string.Empty),
            "first of the names, long enough for the heap\n");

    // SPEC 15.6.5: the line goes on also where it only outlives what the cell takes, `r`: by a clause or by the formation of a Type (`z`), over a local function in between, and from a region that the body infers.
    [Theory]
    [InlineData("i32", "    q outlives r|", "let f = func [] (m: uniq/M, y: ref{q}/i32) -> ()|        var g = m.lock()|        @B(y)|    f(m, line)")]
    [InlineData("i32", "    q outlives r|", "let f = func [line] (m: uniq/M) -> ()|        var g = m.lock()|        @B(line)|    f(m)")]
    [InlineData("i32", "    q outlives r|", "func f(m: uniq/M, y: ref{origin e}/i32) -> ()|        e outlives r|        var g = m.lock()|        @B(y)|    f(m, line)")]
    [InlineData("i32", "    q outlives r|", "func put(m: uniq/M, y: ref{origin e}/i32) -> ()|        e outlives q|        var g = m.lock()|        @B(y)|    let f = func [line] (m: uniq/M) -> () => put(m, line)|    f(m)")]
    [InlineData("ref{q}/i32", "", "let f = func [line] (m: uniq/M) -> ()|        var g = m.lock()|        @B(line)|    f(m)")]
    [InlineData("i32", "    q outlives r|", "for x in h@follow@ref|        let f = func [x] (m: uniq/M) -> ()|            var g = m.lock()|            @B(x)|        f(m)")]
    [InlineData("i32", "    q outlives r|", "var x = z|    if h@follow.length > 0 => x = line|    let f = func [x] (m: uniq/M) -> ()|        var g = m.lock()|        @B(x)|    f(m)")]
    public void ANestedBodyHandsOnALineThatOutlivesWhatTheCellTakes(string behind, string clause, string use)
    {
        Assert.Equal("ComparisonLoanConflict_Kd h@follow = []", Of("g.put(", ")", "    h@follow = []|"));
        Assert.Equal(string.Empty, Of("g.put(", ")", string.Empty));
        Assert.Equal(string.Empty, Of("Console.writeLine(\"\\(", "@follow)\")", "    h@follow = []|"));

        string Of(string before, string after, string end)
            => Records(Locking("Lock", "uniq/M", Regex.Replace(use, @"@B\((.*?)\)", $"{before}$1{after}"), end)
                .Replace("h: uniq{origin q}/Array<i32>)", $"h: uniq{{origin q}}/Array<i32>, z: ref{{origin r}}/{behind})", StringComparison.Ordinal)
                .Replace("    M is Lock<ref{q}/i32>\n", "    M is Lock<ref{r}/i32>\n" + clause.Replace('|', '\n'), StringComparison.Ordinal));
    }

    // SPEC 15.6.4, 15.6.5: a nested body asks what something unseen may do as the body around it does, the last row. A callable that a struct holds, and a rule of an abstract Type, given, held, or at an Origin that each call
    // chooses, may give back what it was given, so the list stays borrowed by its key. That a rule gives back no line is owed by its implementation (8.6.3); who calls it may count on that when each implementation is asked.
    [Theory]
    [InlineData("let f = func [c] (e: ref{a}/Array<i32>) -> ref{b}/i32 => c@follow.key(e)|    let r = f(e)")]
    [InlineData("func f(c: ref/Keys{x: origin v, z: b}, e: ref{v}/Array<i32>) -> ref{b}/i32 => c@follow.key(e)|    let r = f(c, e)")]
    [InlineData("let f = func [] (t: ref/T, p: ref/T.(Rules<ref{b}/i32>).R{a}, e: ref{a}/Array<i32>) -> ref{b}/i32 => p.apply(t.wrap(e))|    let r = f(t, p, e)")]
    [InlineData("let f = func [p] (t: ref/T, e: ref{a}/Array<i32>) -> ref{b}/i32 => p.apply(t.wrap(e))|    let r = f(t, e)")]
    [InlineData("func f(t: ref/T, e: ref{origin v}/Array<i32>, p: ref/T.(Rules<ref{b}/i32>).R{v}) -> ref{b}/i32 => p.apply(t.wrap(e))|    let r = f(t, e, p)")]
    [InlineData("func f(t: ref/T, e: ref{origin v}/Array<i32>) -> T.(Rules<ref{b}/i32>).R{v}.In => t.wrap(e)|    let r = p.apply(f(t, e))")]
    [InlineData("let r = p.apply(t.wrap(e))")]
    public void ANestedBodyHandsOnWhatSomethingUnseenRelates(string use)
    {
        Assert.Equal("ComparisonLoanConflict_Kd m@follow = []", Of("m@follow = []|    return r@follow"));
        Assert.Equal(string.Empty, Of("let n = r@follow|    m@follow = []|    return n"));

        string Of(string end)
            => Records(("contract Rule<B>|    associate In|    func apply(self: ref/Self, e: Self.In) -> B|contract Rules<B>|    associate R{origin a} is Rule<B>|    func wrap(self: ref/Self, e: ref{origin a}/Array<i32>) -> Self.R{a}.In|" +
                "struct Keys {origin x, origin z}|    public let key: (ref{x}/Array<i32>) -> ref{z}/i32|    public init(key: (ref{x}/Array<i32>) -> ref{z}/i32) => self.key = key@move|" +
                "func mid<T>(t: ref/T, m: uniq{origin a}/Array<i32>, k: ref{origin b}/i32, p: ref/T.(Rules<ref{b}/i32>).R{a}, c: ref/Keys{x: a, z: b}) -> i32|    T is Rules<ref{b}/i32>|" +
                $"    let e: ref{{a}}/Array<i32> = m@follow@ref|    {use}|    {end}|public func main() => ()|").Replace('|', '\n'));
    }

    // A program's Loan problems and located Unsupported_Kd in its own bodies, each with its function, subject, code and views (bit i for view
    // i), in ordinal order.
    private static string[] ViewProblems(string source)
    {
        var c = MirBuildTest.Compile(Prelude + source);
        DiagnosticCode[] codes = [.. LoanCodes, DiagnosticCode.Unsupported_Kd];
        return [.. Analyze(c).Problems.All.ToArray().Where(x => codes.Contains(x.Code) && x.Subject.Module == 0)
            .Select(x => $"{Function(c.SyntaxOf(x.Subject))}: {Line(c, x.Subject)} {x.Code} views {x.Views}").Order(StringComparer.Ordinal)];
    }

    // The same program with an associated Type in the labels' Contract, by which the Contract relates its argument with the Type itself.
    private static string Associated(string program)
        => program.Replace("contract Slot<V>\n", "contract Slot<V>\n    associate Mark\n    func mark(self: ref/Self) -> Self.Mark\n", StringComparison.Ordinal)
            .Replace("=> self.text = .None\n", "=> self.text = .None\n    public func mark(self: ref/Self) -> i32 => 1\n", StringComparison.Ordinal);

    // A cell, or a room with a desk in it, whose guard takes lines, and a function that has it with a list of lines, `h`, the first of which is `line`.
    private static string Locking(string contract, string cell, string use, string end)
        => ("contract Put<E>|    func put(self: uniq/Self, x: E) -> ()|contract Lock<E>|    associate G{origin a} is Put<E> for uniq{a}/Self|    func lock(self: uniq{origin a}/Self) -> Self.G{a}|" +
            "contract Key<E>|    associate W is Put<E>|    func open(self: Self) -> Self.W|contract Room<E>|    associate D{origin a} is Key<E> for uniq{a}/Self|    func enter(self: uniq{origin a}/Self) -> Self.D{a}|" +
            "struct Job<M> {origin s, origin t}|    public var m: uniq{s}/M|    public let line: ref{t}/i32|    public init(m: uniq{s}/M, line: ref{t}/i32)|        self.m = m|        self.line = line|" +
            $"func run<M>(m: {cell}, h: uniq{{origin q}}/Array<i32>) -> ()|    M is {contract}<ref{{q}}/i32>|    let line = h@follow[0]@ref|    {use}|{end}public func main() => ()|").Replace('|', '\n');

    // A program that writes a title into each label of a list by `body` (`@W` the callback), then does `after`, and shows the first label.
    private static string Labels(string declarations, string body, string after)
        => (LabelTypes + declarations +
            "func relabel<X>(slots: uniq/Array<X>, names: uniq{origin a}/Array<string>)|    X is Slot<ref{a}/string>|    " + body.Replace("@W", "func [title] (slot: uniq/X) => slot.put(title)", StringComparison.Ordinal) +
            $"|{after}    slots@follow[0].show()|public func main()|    var names: Array<string> = [\"first of the names, long enough for the heap\"]|    var slots: Array<Label> = [Label.init()]|" +
            "    relabel(slots@uniq, names@uniq)|").Replace('|', '\n');
}
