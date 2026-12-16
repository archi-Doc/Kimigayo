// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>What a callable that a contract hands its body keeps (SPEC 15.6.4: "for calls that the callee's body may make through a
/// callable the call hands it"; PLAN G2301): what a direct call of it by its instantiated signature keeps (the owner's O-840 (A)). Each
/// row is labelled from SPEC (I invalid, V valid) before any run.</summary>
public sealed partial class MirBorrowsTest
{
    // A requirement whose argument is an associated Type, and S, whose pick returns its argument's target (PLAN G2278 (c)'s held routes).
    private const string HeldPick = """
        contract Acc
            associate Arg
            func pick(self: ref/Self during q, e: Self.Arg) -> ref/i32 during q
        contract AccOf<E>: Acc
            Self.(Acc).Arg is E
        struct S {c}
            Self is AccOf<uniq/i32 during c>
            associate Acc.Arg is uniq/i32 during c
            public let v: ref/i32 during c
            public init(v: ref/i32 during c) => self.v = v
            public func pick(self: ref/Self during q, e: uniq/i32 during c) -> ref/i32 during q => e@follow@ref

        """;

    // H<V> stores a Closure that calls V's pick (SPEC 15.3.5, a Closure stored in a Field), and g holds H<U> under U's own premise.
    private const string StoredPick = """
        struct H<V> {z}
            V is AccOf<uniq/i32 during z>
            public let call = func [] (a: ref/V, x: (uniq/i32 during z, i32)) -> ref/i32 => a.pick(x.0@move)
            public init() => ()

        """;

    private const string HeldG = """
        func g<U>(h: ref/U, y: uniq/i32 during w) -> i32
            U is AccOf<uniq/i32 during w>
            let k: H<U> during w = H.init()

        """;

    // SPEC 15.6.4, 8.2.3, 15.3.5 (PLAN G2278 (c), G2301): the callable a held callee's contract hands its body is read at the instance that
    // holds it, in the calling definition's view (TyCtxt.InstanceScope): pick at V := U, whose U.(Acc).Arg g's premise makes uniq/i32
    // during w, so the result may hold x's target, and r may hold y's. `y@follow = 5` while r is used after is invalid; after r's last use
    // it is valid. The held rows (h-fldgen-i, which is m-heldgen4-i; h-fldord-i, h-nest-i, h-tup-i, h-tuph2-i, h-tfld-i and r5-g-i, whose
    // result names no Origin of x) were accepted on T2a 2f6467057, their natives reading freed memory; the own-frame rows (c-held-i, a
    // nested Item; h-loc-i, a local Closure; h-k-i, a requirement with no associated Type; c-clo-i, a Closure under its enclosing premises)
    // were accepted on T1 3b97be6ce.
    [Theory]
    [InlineData(HeldPick + StoredPick + HeldG + "    let r = k.call(h, (y@follow@uniq, 0))\n", "    ")] // h-fldgen-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let call = func [] (x: (uniq/i32 during z, i32), a: ref/V) -> ref/i32 => a.pick(x.0@move)\n    public init() => ()\n" + HeldG + "    let r = k.call((y@follow@uniq, 0), h)\n", "    ")] // h-fldord-i
    [InlineData(HeldPick + StoredPick + "struct O<U> {w}\n    U is AccOf<uniq/i32 during w>\n    public let k: H<U> during w\n    public init() => self.k = H.init()\n    public func go(self: ref/Self, h: ref/U, y: uniq/i32 during w) -> i32\n        let r = self.k.call(h, (y@follow@uniq, 0))\n", "        ")] // h-nest-i
    [InlineData(HeldPick + StoredPick + HeldG + "    let t = (k.call, 0)\n    let r = t.0(h, (y@follow@uniq, 0))\n", "    ")] // h-tup-i
    [InlineData(HeldPick + StoredPick + HeldG + "    let t = (k@move, 0)\n    let r = t.0.call(h, (y@follow@uniq, 0))\n", "    ")] // h-tuph2-i
    [InlineData(HeldPick + StoredPick + "struct Bx<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n" + HeldG + "    let b = Bx.init(f: k.call)\n    let r = b.f(h, (y@follow@uniq, 0))\n", "    ")] // h-tfld-i
    [InlineData(HeldPick + "struct One<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\nstruct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let call = func [] (a: ref/V, x: One<uniq/i32 during z>) -> ref/i32 => a.pick(x.t@move)\n    public init() => ()\n" + HeldG + "    let r = k.call(h, One.init(t: y@follow@uniq))\n", "    ")] // r5-g-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let k: i32\n    public init() => self.k = 1\n    public func run(self: ref/Self, h: ref/V, y: uniq/i32 during z) -> i32\n        func n(a: ref/V during p, x: uniq/i32 during z) -> ref/i32 during p => a.pick(x@move)\n        let f = n\n        let r = f(h, y@follow@uniq)\n", "        ")] // c-held-i
    [InlineData(HeldPick + "struct H<V> {z}\n    V is AccOf<uniq/i32 during z>\n    public let k: i32\n    public init() => self.k = 1\n    public func run(self: ref/Self, h: ref/V during d, y: uniq/i32 during z) -> i32\n        let f = func [h] (x: (uniq/i32 during z, i32)) -> ref/i32 during d => h.pick(x.0@move)\n        let r = f((y@follow@uniq, 0))\n", "        ")] // h-loc-i
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nstruct S {c}\n    Self is K<uniq/i32 during c>\n    public let v: ref/i32 during c\n    public init(v: ref/i32 during c) => self.v = v\n    public func pick(self: ref/Self during q, e: uniq/i32 during c) -> ref/i32 during q => e@follow@ref\nstruct H<V> {z}\n    V is K<uniq/i32 during z>\n    public let call = func [] (a: ref/V, x: (uniq/i32 during z, i32)) -> ref/i32 => a.pick(x.0@move)\n    public init() => ()\nfunc g<U>(h: ref/U, y: uniq/i32 during w) -> i32\n    U is K<uniq/i32 during w>\n    let k: H<U> during w = H.init()\n    let r = k.call(h, (y@follow@uniq, 0))\n", "    ")] // h-k-i
    [InlineData(HeldPick + "func k<V>(h: ref/V during d, y: uniq/i32 during w) -> i32\n    V is AccOf<uniq/i32 during w>\n    let f = func [h] (e: uniq/i32 during w) -> ref/i32 during d => h.pick(e@move)\n    let r = f(y@follow@uniq)\n", "    ")] // c-clo-i
    public void AHandedCallableKeepsWhatItsDirectCallKeeps(string head, string indent)
    {
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records($"{head}{indent}y@follow = 5\n{indent}return r@follow\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, Records($"{head}{indent}let t9 = r@follow\n{indent}y@follow = 5\n{indent}return t9\npublic func main() => ()\n"));
    }
}
