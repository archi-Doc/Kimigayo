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

    // Below and InvBelow: a contravariant slot that a clause of the Type puts above a covariant, or an invariant, one.
    private const string RelatedSlots = "struct Below {s, t}\n    origin s outlives t\n    public let a: Option<(ref/i32 during s) -> i32>\n    public let b: Option<ref/i32 during t>\n" +
        "    public init()\n        self.a = .None\n        self.b = .None\n" +
        "struct InvBelow {s, t}\n    origin s outlives t\n    public let a: Option<(ref/i32 during s) -> i32>\n    public let b: Option<Inv during t>\n" +
        "    public init()\n        self.a = .None\n        self.b = .None\n";

    // V, covariant, whose maker's result has a region without a source.
    private const string ValuelessMaker = "struct V {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mv() -> V during q => V.init()\n";

    // A covariant region is an Origin parameter of the signature, which each call solves (15.8.2: "each Origin in the inferred result is a
    // per-call Origin"), so a caller takes it at the Origin it needs, at a call, through another Closure, at an erasure and as a Callable
    // (fown: a returned Function Type's own per-call Origin is none of them), and it is never `static`, which Owned would prove (none-i,
    // rel-i). Two that a declared clause of the Type relates are one parameter (rel).
    [Theory]
    [InlineData("one-v", "func g(x: ref/i32) -> V during x\n    let f = func [] () => V.init()\n    return f()\n", "")]
    [InlineData("two-v", "func g(x: ref/i32, y: ref/i32) -> (V during x, V during y)\n    let f = func [] () => (V.init(), V.init())\n    return f()\n", "")]
    [InlineData("nest-v", "func g(x: ref/i32) -> V during x\n    let f = func [] () => V.init()\n    let k = func [f@move] () => f()\n    return k()\n", "")]
    [InlineData("make-v", "func make<T>(action: () -> T) -> T => action()\nfunc g(x: ref/i32) -> V during x\n    let f = func [] () => V.init()\n    let s = make(f)\n    let h: () -> V during x = f\n    return make(f)\n", "")]
    [InlineData("rel-v", "func g(x: ref/i32, y: ref/i32) -> (Option<ref/i32 during x>, Option<ref/i32 during y>)\n    let f = func [] () => D.init(p: .None, q: .None)\n    let d = f()\n    return (d.p, d.q)\n", "")]
    [InlineData("rel-i", "func g()\n    let f = func [] () => D.init(p: .None, q: .None)\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("ersr-v", "func g(p: raw/i32)\n    let f = func [p] ()\n        unsafe => return (*p)@ref\n    let h: () -> ref/i32 = f\n", "")]
    [InlineData("wn6-v", "func g(a: ref/i32, x: ref/i32) -> ref/i32 during x\n    origin a outlives x\n    let mk = func [x] ()\n        let n: Option<ref/i32> = .None\n        return D.init(p: n, q: .Some(x))\n    let t = mk()\n    let k = func [t] (z: ref/i32 during t.a) -> ref/i32 during t.b => z\n    return k(a)\n", "")]
    [InlineData("fown-v", "func g(a: ref/i32) -> ref/i32 during a\n    let mk = func [] ()\n        let h: (ref/i32) -> ref/i32 = func [] (x: ref/i32) -> ref/i32 => x\n        return h@move\n    let h = mk()\n    return h(a)\n", "")]
    [InlineData("fown-i", "func g(a: ref/i32) -> ref/i32 during static\n    let mk = func [] ()\n        let h: (ref/i32) -> ref/i32 = func [] (x: ref/i32) -> ref/i32 => x\n        return h@move\n    let h = mk()\n    return h(a)\n", "UnprovenOriginRelation_Kd: return h(a)")]
    [InlineData("none-i", "func g()\n    let f = func [] ()\n        let o: Option<ref/i32> = .None\n        return o\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    public void ACovariantRegionWithoutAValueIsAnOriginParameterOfTheResult(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

    // Temporary (M's g1982 ruling 22; removal: PLAN G1982, once PLAN G2664 lands): an invariant region without a lower end, a parameter too by
    // SPEC 15.8.2, is the fixed Origin with no premise. So the caller takes it at `static` alone (st, rel, stay) and never proves Owned of it
    // (own, rel-own); at the call's x (x, SPEC's emptySink) it is valid and refused, as before this publication.
    [Theory]
    [InlineData("st-v", "func g() -> Inv during static\n    let f = func [] () => Inv.init()\n    return f()\n", "")]
    [InlineData("own-i", "func g()\n    let f = func [] () => Inv.init()\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("x-v", "func g(x: ref/i32) -> Inv during x\n    let f = func [] () => Inv.init()\n    return f()\n", "UnprovenOriginRelation_Kd: return f()")]
    [InlineData("stay-v", "func g()\n    let f = func [] () => InvBelow.init()\n    let v = f()\n", "")]
    [InlineData("stay-own-i", "func g()\n    let f = func [] () => InvBelow.init()\n    hold(f())\n", "UnprovenConstraint_Kd: hold(f())")]
    [InlineData("body-v", "func run<R, F>(f: F) -> R\n    F is Callable<() -> R>\n    return f()\nfunc g()\n    let f = func [] ()\n        var t = mv()\n        var w = mv()\n        let a: Option<Inv during t.s> = .None\n        let b: Option<Inv during w.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during w.s> = .None\n        return (a@move, b@move)\n    let v = run(f)\n", "")]
    [InlineData("body-own-i", "func run<R, F>(f: F) -> R\n    F is Callable<() -> R>\n    return f()\nfunc g()\n    let f = func [] ()\n        var t = mv()\n        var w = mv()\n        let a: Option<Inv during t.s> = .None\n        let b: Option<Inv during w.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during w.s> = .None\n        return (a@move, b@move)\n    hold(run(f))\n", "UnprovenConstraint_Kd: hold(run(f))")]
    public void AnInvariantRegionWithoutALowerEndIsTakenAtStaticAloneForNow(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + RelatedSlots + program + "public func main() => ()\n", records);

    // SPEC 15.8.2, 15.3.5 (M's g1982 rulings 19, 20): the body holds with the fixed Origin at `static`, so it outlives every Origin: a clause
    // of the Type whose longer slot is published so holds wherever its shorter one is taken (clause, at x; clause-st), while the argument that
    // the longer slot takes is still asked, where it is given (clause-arg). Each is accepted before and after the publication.
    [Theory]
    [InlineData("clause-v", "func g(x: ref/i32) -> Option<ref/i32 during x>\n    let f = func [] () => Below.init()\n    let v = f()\n    return v.b\n", "")]
    [InlineData("clause-st-v", "func g() -> Option<ref/i32 during static>\n    let f = func [] () => Below.init()\n    return f().b\n", "")]
    [InlineData("clause-arg-i", "func ap(c: ref/Below{k}, r: ref/i32 during k.s) -> i32 => 1\nfunc g(x: ref/i32) -> i32\n    let f = func [] () => Below.init()\n    let v = f()\n    return ap(v@ref, x)\n", "UnprovenOriginRelation_Kd: return ap(v@ref, x)")]
    public void TheFixedOriginOfAResultOutlivesWhatItsTypeRelatesItTo(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + RelatedSlots + program + "public func main() => ()\n", records);

    // SPEC 15.2.3, 15.8.2 (M's g1982 ruling 19): a Closure's own signature is Owned with each of its per-call Origins at `static`, those that
    // its inferred result declares, or names from another Closure's, with those of its inputs (in, in-raw, fwd, fwd2), while what it captures
    // (in-cap) and what its call gives (fwd2-res) are still asked. A group's Field that holds such a Closure keeps its located limits (field).
    [Theory]
    [InlineData("in-v", "func g()\n    let f = func [] (x: ref/i32) => (Inv.init(), V.init())\n    hold(f)\n", "")]
    [InlineData("in-raw-v", "func g()\n    let f = func [] (p: raw/i32, x: ref/i32)\n        unsafe => return (*p)@ref\n    hold(f)\n", "")]
    [InlineData("in-cap-i", "func g(n: ref/i32)\n    let f = func [n] (x: ref/i32)\n        let z = n\n        return Inv.init()\n    hold(f)\n", "UnprovenConstraint_Kd: hold(f)")]
    [InlineData("fwd-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    hold(k)\n", "")]
    [InlineData("fwd2-v", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    let j = func [k@move] () => k()\n    hold(j)\n", "")]
    [InlineData("fwd2-res-i", "func g()\n    let f = func [] ()\n        var mm: Option<C{m}> = .None\n        return mm@move\n    let k = func [f@move] () => f()\n    let j = func [k@move] () => k()\n    hold(j())\n", "UnprovenConstraint_Kd: hold(j())")]
    [InlineData("field-lim", "group S\n    public let z: raw/i32 = null\n    public let mk = func [] (p: raw/i32)\n        unsafe => return (*p)@ref\nfunc g()\n    let t = S.mk\n", "Unsupported_Kd: public let z: raw/i32 = null | Unsupported_Kd: public let mk = func [] (p: raw/i32)")]
    public void AClosuresOwnSignatureIsOwnedWhateverItsResultDeclares(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, ValuelessSlots + ValuelessMaker + program + "public func main() => ()\n", records);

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
    // end alone is the fixed Origin with no premise, which no caller takes at the Origin it needs (fin) and Owned never proves (fin-own). A `let`
    // local's whose declaration fixed no candidate keeps none whatever a later use names (15.4.4; M's g1982 ruling 17): its result is valid at
    // `static` (let-st) and, once PLAN G2664 lands, at n (let).
    [Theory]
    [InlineData("fin-i", "Option<Inv during n>", "        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during p> = .None\n        return u@move\n", "return h()", "UnprovenOriginRelation_Kd: return h()")]
    [InlineData("fin-own-i", "()", "        var t = mv()\n        let u: Option<Inv during t.s> = .None\n        let e: Option<ref/(ref/i32 during t.s) during p> = .None\n        return u@move\n", "hold(h())", "UnprovenConstraint_Kd: hold(h())")]
    [InlineData("let-v", "Inv during n", "        let i = Inv.init()\n        let e: Option<ref/(Inv during i.s) during p> = .None\n        return i@move\n", "return h()", "UnprovenOriginRelation_Kd: return h()")]
    [InlineData("let-st-v", "Inv during static", "        let i = Inv.init()\n        let e: Option<ref/(Inv during i.s) during p> = .None\n        return i@move\n", "return h()", "")]
    public void AFiniteLowerEndAloneIsNoOriginThatACallerChooses(string form, string result, string body, string use, string records)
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
