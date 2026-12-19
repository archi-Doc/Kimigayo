// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// What a Closure's inferred result publishes for a region of its body without a value (SPEC 15.8.2, 15.3.6, 15.2.3; PLAN G1982;
// `artifacts/units/g1982/design-r4.md`, `design-r5.md`, `r5/p2/labels.txt`).
public partial class ClosureResultOriginTest
{
    // Slots for a region: Inv, invariant; C, contravariant; D, two covariant ones, a outliving b. hold asks Owned.
    private const string ValuelessSlots = "struct Inv {s}\n    public var f: Option<(ref/i32 during s) -> (ref/i32 during s)>\n    public init() => self.f = .None\n" +
        "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
        "struct D {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n" +
        "    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\n" +
        "func hold<T>(x: T)\n    T is Owned\n    return\nfunc peek<T>(x: ref/T) -> i32 => 1\n";

    // V, covariant, whose maker's result has a region without a source.
    private const string ValuelessMaker = "struct V {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mv() -> V during q => V.init()\n";

    // A covariant or invariant region is an Origin parameter of the signature, which each call solves (15.8.2: "each Origin in the inferred
    // result is a per-call Origin"), so a caller takes it at the Origin it needs, at a call, through another Closure, at an erasure and as a
    // Callable (fown: a returned Function Type's own per-call Origin is none of them), and it is never `static`, which Owned would prove
    // (none-i, inv-i). These were rejected by, or accepted through, the `static` published before.
    [Theory]
    [InlineData("one-v", "func g(x: ref/i32) -> Inv during x\n    let f = func [] () => Inv.init()\n    return f()\n", "")]
    [InlineData("two-v", "func g(x: ref/i32, y: ref/i32) -> (Inv during x, Inv during y)\n    let f = func [] () => (Inv.init(), Inv.init())\n    return f()\n", "")]
    [InlineData("eq-v", "func g(x: ref/i32, y: ref/i32) -> (Inv during x, Option<ref/i32 during y>)\n    let f = func [] ()\n        let o: Option<ref/i32> = .None\n        return (Inv.init(), o)\n    return f()\n", "")]
    [InlineData("ninv-v", "func g(x: ref/i32) -> Inv during x\n    let f = func [] () => Inv.init()\n    let k = func [f@move] () => f()\n    return k()\n", "")]
    [InlineData("mkx-v", "func make<T>(action: () -> T) -> T => action()\nfunc g(x: ref/i32) -> Inv during x\n    let f = func [] () => Inv.init()\n    return make(f)\n", "")]
    [InlineData("ersx-v", "func g(x: ref/i32)\n    let f = func [] () => Inv.init()\n    let h: () -> Inv during x = f\n", "")]
    [InlineData("ersr-v", "func g(p: raw/i32)\n    let f = func [p] ()\n        unsafe => return (*p)@ref\n    let h: () -> ref/i32 = f\n", "")]
    [InlineData("wn6-v", "func g(a: ref/i32, x: ref/i32) -> ref/i32 during x\n    origin a outlives x\n    let mk = func [x] ()\n        let n: Option<ref/i32> = .None\n        return D.init(p: n, q: .Some(x))\n    let t = mk()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "")]
    [InlineData("fown-v", "func g(a: ref/i32) -> ref/i32 during a\n    let mk = func [] ()\n        let h: (ref/i32) -> ref/i32 = func [] (x: ref/i32) -> ref/i32 => x\n        return h@move\n    let h = mk()\n    return h(a)\n", "")]
    [InlineData("fown-i", "func g(a: ref/i32) -> ref/i32 during static\n    let mk = func [] ()\n        let h: (ref/i32) -> ref/i32 = func [] (x: ref/i32) -> ref/i32 => x\n        return h@move\n    let h = mk()\n    return h(a)\n", "UnprovenOriginRelation_Kd: return h(a)")]
    [InlineData("none-i", "func g()\n    let f = func [] ()\n        let o: Option<ref/i32> = .None\n        return o\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("inv-i", "func g()\n    let f = func [] ()\n        return Inv.init()\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    public void ARegionWithoutAValueIsAnOriginParameterOfTheResult(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + program + "public func main() => ()\n", records);

    // SPEC 15.8.2 ("If it has no candidate, proving that an argument's Origin outlives each of those lower bounds does not establish that it
    // outlives the region itself"), 15.3.6 ("never replaced by `static`"), 15.2.3 (M's g1982 ruling 8): m.s, at contravariant positions
    // alone, is published as one fixed Origin with no premise. `static` outlives it (arg-st, ret, fn, era), it outlives a Borrow of the calling
    // body (peek), no other argument is proven to outlive it (arg, ret-i), and it never proves Owned, also through a second Closure (nest), in
    // a meet with an Origin equal to `static` (meet) and in an erased environment (env; 7.7.4): no-i, nest-i, meet-i and env-i were accepted
    // through the `static` published before. A lower bound of the region is no requirement on the value that the body returns (low: the
    // argument alone is asked). The signature's own Owned asks nothing of it, a per-call Origin of that signature (15.2.3, 15.8.2; own), while
    // a value that names it, held in an environment, is still asked (own-cap).
    [Theory]
    [InlineData("no-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("own-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    hold(f)\n", "")]
    [InlineData("own-cap-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let v = f()\n    let k = func [v@move] () => v@move\n    hold(k@move)\n", "UnprovenConstraint_Kd: hold(k@move)")]
    [InlineData("nest-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    hold(k())\n", "UnprovenConstraint_Kd: hold(k())")]
    [InlineData("nest-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    let v = k()\n", "")]
    [InlineData("peek-v", "func g() -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let v = f()\n    return peek(v@ref) + peek(f()@ref)\n", "")]
    [InlineData("ret-v", "func g() -> Option<C during static>\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    return f()\n", "")]
    [InlineData("ret-i", "func g(a: ref/i32) -> Option<C during a>\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    return f()\n", "UnprovenOriginRelation_Kd: return f()")]
    [InlineData("fn-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let h: () -> Option<C during static> = f@move\n", "")]
    [InlineData("arg-st-v", "func g(z: ref/i32 during static) -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] (x: ref/i32 during m.s) -> i32 => 0\n    let h = f()\n    return h(z)\n", "")]
    [InlineData("arg-i", "func g(a: ref/i32) -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] (x: ref/i32 during m.s) -> i32 => 0\n    let h = f()\n    return h(a)\n", "UnprovenOriginRelation_Kd: return h(a)")]
    [InlineData("env-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [mm@move] () -> i32 => 0\n    let h: () -> i32 = f()\n", "UnprovenConstraint_Kd: let h: () -> i32 = f()")]
    [InlineData("meet-i", "func g(q: ref/i32)\n    origin q outlives static\n    let f = func [q] ()\n        var mm: Option<C{m}> = .None\n        let r: Option<C during (m.s and q)> = .None\n        return r@move\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("low-v", "func g(z: ref/i32 during static, hy: C) -> i32\n    let f = func [hy@move] ()\n        let ll: Option<C{l}> = .None\n        let e: Option<ref/(ref/i32 during l.s) during hy.s> = .None\n        return func [] (x: ref/i32 during l.s) -> i32 => 0\n    let h = f@move()\n    return h(z)\n", "")]
    [InlineData("low-i", "func g(z: ref/i32, hy: C) -> i32\n    let f = func [hy@move] ()\n        let ll: Option<C{l}> = .None\n        let e: Option<ref/(ref/i32 during l.s) during hy.s> = .None\n        return func [] (x: ref/i32 during l.s) -> i32 => 0\n    let h = f@move()\n    return h(z)\n", "UnprovenOriginRelation_Kd: return h(z)")]
    [InlineData("era-v", "func g(z: ref/i32 during static) -> i32\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return func [] (x: ref/i32 during m.s) -> i32 => 0\n    let h: (ref/i32 during static) -> i32 = f()\n    return h(z)\n", "")]
    public void AContravariantRegionWithoutACandidateIsAFixedOriginWithNoPremise(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + program + "public func main() => ()\n", records);

    // SPEC 15.3.6 (the invariant row: "else its lower bounds for the contravariant candidate"), 15.8.2 (M's g1982 ruling 7): an invariant region
    // without an upper bound that gives it a value, which the body proves to outlive a fixed Origin, is published as its strongest fixed lower
    // end (fix, ord), which outlives a finite one (fin-fix); ends of which none outlives every other give it no candidate, so it is the
    // fixed Origin with no premise (two: nothing is asked of a value that stays; two-own: never `static`).
    [Theory]
    [InlineData("fix-v", "n: ref/i32", "n", "", "", "n", "")]
    [InlineData("fix-i", "n: ref/i32, q: ref/i32", "n", "", "", "q", "UnprovenOriginRelation_Kd: return h()")]
    [InlineData("ord-v", "n: ref/i32, m: ref/i32", "n, m", "    origin n outlives m\n", "        let e2: Option<ref/(ref/i32 during t.s) during m> = .None\n", "n", "")]
    [InlineData("ord-i", "n: ref/i32, m: ref/i32", "n, m", "    origin n outlives m\n", "        let e2: Option<ref/(ref/i32 during t.s) during m> = .None\n", "m", "UnprovenOriginRelation_Kd: return h()")]
    [InlineData("fin-fix-v", "n: ref/i32", "n", "", "        let w: i32 = 1\n        let p = w@ref\n        let e2: Option<ref/(ref/i32 during t.s) during p> = .None\n", "n", "")]
    [InlineData("two-v", "n: ref/i32, m: ref/i32", "n, m", "", "        let e2: Option<ref/(ref/i32 during t.s) during m> = .None\n", "", "")]
    [InlineData("two-i", "n: ref/i32, m: ref/i32", "n, m", "", "        let e2: Option<ref/(ref/i32 during t.s) during m> = .None\n", "n", "UnprovenOriginRelation_Kd: return h()")]
    [InlineData("two-own-i", "n: ref/i32, m: ref/i32", "n, m", "", "        let e2: Option<ref/(ref/i32 during t.s) during m> = .None\n", "Owned", "UnprovenConstraint_Kd: hold(h())")]
    public void AnInvariantRegionWithoutAValueIsItsStrongestFixedLowerEnd(string form, string inputs, string captures, string premise, string ends, string result, string records)
        => AssertLowerEnds(form, $"({inputs})", captures, premise, "        let e1: Option<ref/(ref/i32 during t.s) during n> = .None\n" + ends, result, records);

    // SPEC 15.3.6, 8.15.2, 15.6.1 (M's g1982 ruling 15): an end that a borrow layer gives only where s borrows is the strongest one in no case
    // without it, so the region is published at an end that is the strongest in every case (same), else at the fixed Origin with no premise
    // (end, two: nothing is asked of a value that stays), never at a parameter, which the case with the end asks to outlive it.
    [Theory]
    [InlineData("case-end-v", "x: s/T during o", "", "", "", "")]
    [InlineData("case-end-own-i", "x: s/T during o", "", "", "Owned", "UnprovenConstraint_Kd: hold(h())")]
    [InlineData("case-end-i", "x: s/T during o, q: ref/i32", "", "", "q", "UnprovenOriginRelation_Kd: return h()")]
    [InlineData("case-two-v", "x: s/T during o, n: ref/i32", "n", "n", "", "")]
    [InlineData("case-same-v", "x: s/T during o", "", "o", "o", "")]
    public void AnEndOfSomeSemanticsCasesAloneIsNoEndOfTheResult(string form, string inputs, string captures, string every, string result, string records)
        => AssertLowerEnds(
            form,
            $"<s/T>({inputs})",
            captures,
            "    s is owner or ref\n",
            (every.Length == 0 ? string.Empty : $"        let e1: Option<ref/(ref/i32 during t.s) during {every}> = .None\n") + "        let e2: Option<s/(ref/i32 during t.s) during o> = .None\n",
            result,
            records);

    // SPEC 15.3.6 (a finite Origin is reached, so it is the candidate), 15.8.2 (M's g1982 ruling 14): an invariant region with a finite lower
    // end alone is no Origin parameter that a caller takes at the Origin it needs (fin), but a `let` local's whose declaration fixed no
    // candidate keeps none whatever a later use names (15.4.4; M's g1982 ruling 17): its result is the parameter (let), never `static` (let-own).
    [Theory]
    [InlineData("fin-i", "Option<Inv during n>", "        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during p> = .None\n        return u@move\n", "return h()", "UnprovenOriginRelation_Kd: return h()")]
    [InlineData("let-v", "Inv during n", "        let i = Inv.init()\n        let e: Option<ref/(Inv during i.s) during p> = .None\n        return i@move\n", "return h()", "")]
    [InlineData("let-own-i", "()", "        let i = Inv.init()\n        let e: Option<ref/(Inv during i.s) during p> = .None\n        return i@move\n", "hold(h())", "UnprovenConstraint_Kd: hold(h())")]
    public void AFiniteLowerEndAloneGivesNoParameterUnlessTheRegionKeepsNoCandidate(string form, string result, string body, string use, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            form,
            ValuelessSlots + ValuelessMaker + $"func g(n: ref/i32) -> {result}\n    let h = func [] ()\n        let w: i32 = 1\n        let p = w@ref\n{body}    {use}\npublic func main() => ()\n",
            records);

    // h returns a value that names t.s at an invariant position and holds nothing; `ends` are the relations that put t.s above its lower ends.
    private static void AssertLowerEnds(string form, string inputs, string captures, string premise, string ends, string result, string records)
    {
        var (declared, use) = result switch { "" => ("()", "let v = h()"), "Owned" => ("()", "hold(h())"), _ => ($"Option<Inv during {result}>", "return h()") };
        var program = $"func g{inputs} -> {declared}\n{premise}    let h = func [{captures}] ()\n        var t = mv()\n        let u: Option<Inv during t.s> = .None\n" +
            $"{ends}        return u@move\n    {use}\n";
        CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);
    }
}
