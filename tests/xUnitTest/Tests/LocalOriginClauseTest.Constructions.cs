// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.6.4 steps 1 and 3, 15.3.6 (PLAN G966, G2143; DECISIONS R7-M321): the Origins that a construction's arguments give are the meet
// of all their upper bounds, its Type's own clauses and its inputs' well-formedness among them, as a function's and an Enum Case's are.
// Labels from SPEC before the runs (artifacts/units/g966/coverage.md, artifacts/units/g2143/labels.md, artifacts/units/g269c/ca/own.md,
// c2fix/sweep.md, attack-c2/labels.md; the rows' names are their programs').
public partial class LocalOriginClauseTest
{
    private const string RelHeader = "    Self is Copy\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n";

    private const string RelMembers = "    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func pick(self: ref/Self, y: ref/i32 during b) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\n";

    private const string Rel = "struct Rel {a, b}\n" + RelHeader + RelMembers;

    private const string Equal = "struct Eq {a, b}\n    Self is Copy\n    origin a == b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n" + RelMembers;

    // `a` is given by no argument at `.None`.
    private const string Waiting = "struct Wa {a, b}\n    Self is Copy\n    origin a outlives b\n    public let v: Option<ref/i32 during a>\n    public let w: ref/i32 during b\n    public init(v: Option<ref/i32 during a>, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n";

    private const string ChainOfThree = "struct Th {a, b, c}\n    origin a outlives b\n    origin b outlives c\n    public let v: ref/i32 during a\n    public let w: Option<ref/i32 during b>\n    public let u: ref/i32 during c\n    public init(v: ref/i32 during a, w: ref/i32 during b, u: ref/i32 during c)\n        self.v = v\n        self.w = .Some(w)\n        self.u = u\n" +
        "    public init(v: ref/i32 during a, o: Option<ref/i32 during b>, u: ref/i32 during c)\n        self.v = v\n        self.w = o\n        self.u = u\n    public func pick(self: ref/Self, y: ref/i32 during c) -> ref/i32 during c => y\n";

    // `b` is invariant.
    private const string InvariantSlot = "struct Iv {a, b, c}\n    origin a outlives b\n    origin b outlives c\n    public let v: ref/i32 during a\n    public let w: Option<uniq/(ref/i32 during b) during c>\n    public init(v: ref/i32 during a, w: uniq/(ref/i32 during b) during c)\n        self.v = v\n        self.w = .Some(w@move)\n    public init(v: ref/i32 during a)\n        self.v = v\n        self.w = .None\n";

    private const string PairLayer = "struct Pr<s/T> {a, b}\n    s is ref or uniq\n    origin a outlives b\n    public let v: s/T during a\n    public let w: ref/i32 during b\n    public init(v: s/T during a, w: ref/i32 during b)\n        self.v = v@move\n        self.w = w\n    public func pick(self: ref/Self, y: ref/i32 during b) -> ref/i32 during b => y\n";

    // `w` may hold the first argument: the contract states `a outlives b`.
    private const string HoldsFirst = "struct Sw {a, b}\n    origin a outlives b\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b) => self.w = v\n";

    private const string Sourced = "contract Source\n    associate Item\nstruct Cur {at}\n    Self is Source\n    associate Item is ref/i32 during at\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\n";

    // The owner's own Constraint reads `b` by identity.
    private const string Identity = Sourced + "struct As<T> {a, b}\n    origin a outlives b\n    T is Source\n    T.(Source).Item is ref/i32 during b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public let c: T\n    public init(v: ref/i32 during a, w: ref/i32 during b, c: T)\n        self.v = v\n        self.w = w\n        self.c = c@move\n";

    private const string Low = "func low(r: Rel) -> ref/i32 during r.b => r.w\n";

    private const string RawBorrow = "func f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref/i32 during t\n{o}    unsafe\n        let u = (*p)@ref\n";

    private const string Unproven = "UnprovenOriginRelation_Kd: ";

    // G2143: `q` takes `e` from x's argument and `o` from y's instantiated Type (`ref/(Bx during o) during q` needs `o outlives q`); a value
    // read at `o` is valid, one read at `e` needs `o outlives e`, unknown at the read.
    private const string Bx = "struct Bx {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n";

    private const string Gn = Bx + "struct Gn<U> {q}\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, y: Option<ref/U during q>) => self.x = x\n";

    private const string Gi = Bx + "struct Gi<U> {q}\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, d: U, y: Option<ref/U during q>) => self.x = x\n";

    private const string Taker = "func k(p: ref/i32 during e, o: ref/i32) -> i32\n";

    private const string AtO = "    let t = g.x\n    let u: ref/i32 during t = o\n    return 0\n";

    private const string AtE = "    let t = g.x\n    let w: ref/i32 during e = t\n    return 0\n";

    // `s is owner or ref`: y's premise exists in the ref case only.
    private const string PairTarget = Bx + "struct Gt<s2/W, r/U> {q}\n    s2 is owner or ref\n    r is owner or ref\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, d: r/U, y: Option<s2/U during q>) => self.x = x\n" +
        "func k<s/T>(e0: s/T, p: ref/i32 during e, o: ref/i32) -> i32\n    s is owner or ref\n    let g = Gt<s/T, Bx during o>.init(p, Bx.init(o), .None)\n";

    // `q` is invariant: it is `e`, and y needs `o outlives e`.
    private const string Gu = Bx + "struct Gu<U> {q, w}\n    origin q outlives w\n    public let x: uniq/(ref/i32 during q) during w\n    public init(x: uniq/(ref/i32 during q) during w, y: Option<ref/U during q>) => self.x = x@move\n";

    private const string InvariantInput = Gu + "func k(p: uniq/(ref/i32 during e) during m, o: ref/i32) -> i32\n{o}    let g = Gu<Bx during o>.init(p@move, .None)\n    return 0\n";

    // y's layer stores the constructor's own Origin b: callee terms, which the trial solves, so no bound of q.
    private const string OwnOrigin = "struct Gp {q}\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, y: Option<ref/(ref/i32 during b) during q>{d}) => self.x = x\n";

    private const string OwnTaker = "func k(p: ref/i32 during e, w: Option<ref/(ref/i32 during o) during e>) -> i32\n    let g = Gp.init(p, w)\n";

    // G2143: `S` constructed in its own body with a Type argument that names its own Origin x, the caller's: a value there, not the new slot.
    private const string Own = "struct S<T> {x}\n    public let p: ref/i32 during x\n    public init(v: T, p: ref/i32 during x) => self.p = p\n    public func mk(self: ref/Self, r: ref/(ref/i32 during x) during x, q: ref/i32 during z) -> ref/i32 during ";

    private const string OwnTwo = "struct S<T> {x, y}\n{c}    public let p: ref/i32 during x\n    public let q: ref/i32 during y\n    public init(n: Option<ref/T during {s}>, v: T, p: ref/i32 during x, q: ref/i32 during y)\n        self.p = p\n        self.q = q\n    public func mk(self: ref/Self, a: ref/i32 during z, b: ref/i32 during w) -> ref/i32 during ";

    private const string OwnBase = "open struct B<T> {x}\n    public let p: ref/i32 during x\n    public init(v: T, p: ref/i32 during x) => self.p = p\nstruct D<T> {x}: B<T>{s}\n    origin s.x == x\n    public init(v: T, p: ref/i32 during x) : base(v@move, p) => ()\n    public func mk(self: ref/Self, q: ref/i32 during z) -> ref/i32 during z\n";

    // G2143: F is given by a callable that waits, so the slot is solved where that part is completed, after the selection: a default over F.
    private const string LateSlot = "struct S<F> {x}\n    public let p: ref/i32 during x\n    public init(f: F, p: ref/i32 during x, n: Option<{n} during x> = .None) => self.p = p\n";

    private const string LateCallable = "func idg<T>(v: T) -> T => v@move\nfunc ov(v: i32) -> i32 => v\nfunc ov(v: i64) -> i64 => v\nstruct S<F> {x}\n    F is Callable<(i32) -> i32>\n    public let p: ref/i32 during x\n    public init(f: F, p: ref/i32 during x, n: Option<ref/F during x> = .None) => self.p = p\n";

    private const string LateClause = "struct S<F> {a, x}\n    origin a outlives x\n    public let p: ref/i32 during x\n    public let g: Option<ref/F during a>\n    public init(f: F, p: ref/i32 during x, g: Option<ref/F during a> = .None)\n        self.p = p\n        self.g = g\n";

    private const string LateTaker = "func k(p: ref/i32 during e, o: ref/i32 during b, c: ref/i32 during d) -> ref/i32 during ";

    private const string LateUse = "\n    return S.init(func [o] (v: i32) => v + o@follow, p).p\n";

    private const string LateResult = "struct S<s/T, F> {x}\n    s is ref\n    public let q: s/T during x\n    public init(v: s/T, f: F, p: ref/i32 during x, n: Option<ref/((F) -> s/T) during x> = .None) => self.q = v@move\nfunc k(p: ref/i32 during e, o: ref/i32 during b) -> ref/i32 during ";

    private const string LateOwn = "    public func mk(self: ref/Self, w: ref/i32 during z) -> ref/i32 during {r}\n        let c = self.p\n        return S.init(func [c] (v: i32) => v + c@follow, w).p\n";

    // g's context holds x, which F, given by a Closure that holds o, shortens after g was completed. r fixes R, so g's result is read at `{r}`.
    private const string LateContext = "func ovi(a: ref/i32) -> ref/i32 => a\nfunc ovi(a: ref/i32, b: i32) -> ref/i32 => a\nstruct S<F, R> {x}\n    public let p: ref/i32 during x\n    public init(f: F, g: (ref/i32 during x) -> R, r: uniq/Option<R> during m, p: ref/i32 during x, n: Option<ref/F during x> = .None) => self.p = p\nfunc k(p: ref/i32 during e, o: ref/i32 during b, r: uniq/Option<ref/i32 during {r}> during n) -> i32\n    let s = S.init({a}, p: p, r: r)\n    return 0\n";

    private const string Contract = "UnprovenOriginContract_Kd: ";

    // The constructor's own body: the Type argument holds the caller's b, which is the constructor's own Origin too.
    private const string OwnConstructor = "struct S<F> {x}\n    public let p: ref/i32 during x\n    public init(f: F, n: Option<ref/F during x>, p: ref/i32 during x, o: ref/i32 during b, k: i32)\n        self.p = p\n        if k > 0\n            let r: ref/i32 during {r} = {c}.init(o, .None, p, o, 0).p\n";

    private const string KeepsCallable = "struct Sf<F> {x}\n    F is Callable<(i32) -> i32>\n    public let f: F\n    public init(f: {t}, p: ref/i32 during x) => self.f = {v}@move\n";

    private const string KeepsOne = "func k(p: ref/i32 during e) -> i32\n    let g = Sf.init({f}, p)\n    return (g.f)(7)\n";

    private const string KeepsPair = "struct Sf<s/T, F> {x}\n    s is ref\n    F is Callable<(i32) -> i32>\n    public let f: F\n    public let q: s/T during x\n    public init(v: s/T, n: Option<ref/(s/T) during x>, f: F, p: ref/i32 during x)\n        self.f = f@move\n        self.q = v@move\nfunc k(p: ref/i32 during e) -> i32\n    let g = Sf.init(p, .None, {f}, p)\n    return (g.f)(7)\n";

    // G2143 with G269 (C): the owner's own body, the Type argument below a layer that holds a Function Type.
    private const string HeldOwn = "struct Ph<s/T> {x}\n    s is ref\n    public let q: s/T during x\n    public let p: ref/i32 during x\n    public init(v: s/T, f: {h}, p: ref/i32 during x)\n        self.q = v@move\n        self.p = p\n    public func mk(self: ref/Self, w: ref/i32 during z) -> ref/i32 during {r}\n";

    private const string HeldInput = "Option<ref/((s/T) -> i32) during x>";

    private const string HeldUse = "        return Ph<ref/i32 during x>.init(self.p, .None, w).q\n";

    private const string HeldBase = "open struct B<s/T> {x}\n    s is ref\n    public let q: s/T during x\n    public let p: ref/i32 during x\n    public init(v: s/T, f: Option<ref/((s/T) -> i32) during x>, p: ref/i32 during x)\n        self.q = v@move\n        self.p = p\nstruct D<s/T> {x}: B<s/T>{b}\n    s is ref\n    origin b.x == x\n    public init(v: s/T, f: Option<ref/((s/T) -> i32) during x>, p: ref/i32 during x) : base(v@move, .None, p) => ()\n    public func mk(self: ref/Self, w: ref/i32 during z) -> ref/i32 during {r}\n        return D<ref/i32 during x>.init(self.p, .None, w).q\n";

    private const string OwnClause = "struct Oc<T> {x}\n    public let r: ref/i32 during x\n    public let p: ref/i32 during x\n    public init(v: T, o: ref/i32 during b, p: ref/i32 during x)\n        origin b outlives x\n        self.r = o\n        self.p = p\n    public func mk(self: ref/Self, w: ref/i32 during z) -> ref/i32 during {r}\n        let q: ref/i32 during (x and z) = w\n        return Oc<ref/i32 during x>.init(self.p, self.p, q).r\n";

    // The pair's s is bound by the trial alone, after the Origins that the arguments give are formed.
    private const string PairSlot = "func keep<V>(v: V) -> () => ()\nstruct S<s/T, U> {h}\n    s is owner or ref\n    public init(b: s/U during h, r: s/T during h) => ()\nfunc k(c: bool, n: ref/i64) -> ()\n";

    // Each row: its program without `main`, and its records.
    private const string LetLow = "struct Hook {input}\n    public let call: Option<(ref/i32 during input) -> i32>\n    public init() => self.call = .None\n" +
        "func make(t: ref/i32 during a) -> Hook{k}\n    origin k.input outlives a\n    return Hook.init()\nfunc pick(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    origin y outlives x\n";

    private const string LetLowEnd = "    func inner(w: ref/i32 during i.input) -> ref/i32 during x => w\n    return inner(y)\n";

    public static TheoryData<string, string, string> ConstructionRows => new()
    {
        // `b` is `(t and x)`: a temporary, a local beside a `var`, a payload, a Closure's body, a result, an argument, one equal slot, a
        // generic owner and the owner's own body.
        { "tmp-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32 => Rel.init(v: x, w: t).n()\n", string.Empty },
        { "conv-i", Rel + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t => Rel.init(v: x, w: t).conv(x)\n", Unproven + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t => Rel.init(v: x, w: t).conv(x)" },
        { "varw-v", Rel + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t\n    var b1 = t\n    let r = Rel.init(v: x, w: b1)\n    return b1\n", string.Empty },
        { "leakvar-i", Rel + "func f(t: ref/i32) -> ref/i32 during t\n    let n: i32 = 1\n    var a1 = n@ref\n    var b1 = t\n    return Rel.init(v: a1, w: b1).conv(a1)\n", "UnsatisfiedOriginRelation_Kd: return Rel.init(v: a1, w: b1).conv(a1)" },
        { "opt-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let o: Option<Rel> = .Some(Rel.init(v: x, w: t))\n    return 0\n", string.Empty },
        { "capin-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let c = func [x, t] () -> i32 => Rel.init(v: x, w: t).n()\n    return c()\n", string.Empty },
        { "retn-v", Rel + "func f(x: ref/i32, t: ref/i32) -> Rel{r}\n    origin r.a == x\n    origin r.b == (x and t)\n    return Rel.init(v: x, w: t)\n", string.Empty },
        { "ht-v", Rel + "func take(r: Rel) -> i32 => 0\nfunc f(x: ref/i32, t: ref/i32) -> i32 => take(Rel.init(v: x, w: t))\n", string.Empty },
        { "eq-v", Equal + "func f(x: ref/i32, t: ref/i32) -> i32 => Eq.init(v: x, w: t).n()\n", string.Empty },
        { "eq-i", Equal + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t => Eq.init(v: x, w: t).pick(t)\n", Unproven + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t => Eq.init(v: x, w: t).pick(t)" },
        { "gen-v", "struct Gr<T> {a, b}\n    origin a outlives b\n    public let v: ref/T during a\n    public let w: ref/T during b\n    public init(v: ref/T during a, w: ref/T during b)\n        self.v = v\n        self.w = w\n    public func n(self: ref/Self) -> i32 => 0\nfunc f(x: ref/i32, t: ref/i32) -> i32 => Gr.init(v: x, w: t).n()\n", string.Empty },
        { "selfin-v", Rel + "    public func again(self: ref/Self, y: ref/i32) -> i32 => Rel.init(v: y, w: self.w).n()\n", string.Empty },
        { "c3s-v", Ordered + "func m() -> i32\n    let k = 1\n    let p = S.init(k@ref, k@ref)\n    return 0\n", string.Empty }, // two finite Origins (PLAN G1459)

        // A chain, also through a slot that no argument gives, a container's slot and a derived Type's own clause.
        { "ch-v", ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (x and t and z) => Th.init(v: x, w: t, u: z).pick(z)\n", string.Empty },
        { "ch-i", ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (t and z) => Th.init(v: x, w: t, u: z).pick(z)\n", Unproven + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (t and z) => Th.init(v: x, w: t, u: z).pick(z)" },
        { "chm-v", ChainOfThree + "func f(x: ref/i32, z: ref/i32) -> ref/i32 during (x and z) => Th.init(v: x, o: .None, u: z).pick(z)\n", string.Empty },
        { "chm-i", ChainOfThree + "func f(x: ref/i32, z: ref/i32) -> ref/i32 during z => Th.init(v: x, o: .None, u: z).pick(z)\n", Unproven + "func f(x: ref/i32, z: ref/i32) -> ref/i32 during z => Th.init(v: x, o: .None, u: z).pick(z)" },
        { "ctown-v", "struct Ct {a, b}\n    public let z: (ref/i32 during a, ref/i32 during b)\n    public struct In {c}\n        origin b outlives c\n        public let w: ref/i32 during b\n        public let u: ref/i32 during c\n        public init(w: ref/i32 during b, u: ref/i32 during c)\n            self.w = w\n            self.u = u\n        public func n(self: ref/Self) -> i32 => 0\nfunc f(t: ref/i32, z: ref/i32) -> i32 => Ct.In.init(w: t, u: z).n()\n", string.Empty },
        { "bs-v", "open struct Ba {a, b}\n" + RelHeader + "struct De {d, e}: Ba{s}\n    origin s.a == d\n    origin s.b == e\n    origin d outlives e\n    public init(v: ref/i32 during d, w: ref/i32 during e): base(v: v, w: w) => ()\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    let o = De.init(v: x, w: t)\n    return 0\n", string.Empty },

        // A slot's value is judged where it goes: a fixed invariant slot, a pair's layer, a Loan.
        { "iwfix-v", InvariantSlot + "func f(x: ref/i32, w: uniq/(ref/i32 during k))\n    origin x outlives k\n    let r = Iv.init(v: x, w: w@move)\n", string.Empty },
        { "iwfix-i", InvariantSlot + "func f(x: ref/i32, w: uniq/(ref/i32 during k))\n    let r = Iv.init(v: x, w: w@move)\n", Unproven + "let r = Iv.init(v: x, w: w@move)" },
        { "prgen-v", PairLayer + "func f<s/T>(v: s/T during k, t: ref/i32) -> ref/i32 during (k and t)\n    s is ref or uniq\n    return Pr.init(v: v@move, w: t).pick(t)\n", string.Empty },
        { "prgen-i", PairLayer + "func f<s/T>(v: s/T during k, t: ref/i32) -> ref/i32 during t\n    s is ref or uniq\n    return Pr.init(v: v@move, w: t).pick(t)\n", Unproven + "return Pr.init(v: v@move, w: t).pick(t)" },
        { "loanloc-v", HoldsFirst + "func f(t: ref/i32) -> i32\n    var n: i32 = 1\n    let w = Sw.init(v: n@ref, w: t).w\n    let k = w@follow\n    n = 5\n    return k\n", string.Empty },
        { "loanloc-i", HoldsFirst + "func f(t: ref/i32) -> i32\n    var n: i32 = 1\n    let w = Sw.init(v: n@ref, w: t).w\n    n = 5\n    return w@follow\n", "ComparisonLoanConflict_Kd: n = 5" },

        // A raw Borrow has no bound, so its clause always holds, but what enters at `a` leaves at `b`: the chain x -> a -> b -> t is the
        // result's (each -i accepted before; ancl and relopt with PLAN G1997's source of a raw Borrow). The holder alone stays valid; a held
        // one is refused at the result.
        { "anct-i", Rel + RawBorrow.Replace("{o}", string.Empty) + "        var b1 = t\n        return Rel.init(v: u@follow@ref, w: b1).conv(x)\n", Unproven + "return Rel.init(v: u@follow@ref, w: b1).conv(x)" },
        { "anct-v", Rel + RawBorrow.Replace("{o}", "    origin x outlives t\n") + "        var b1 = t\n        return Rel.init(v: u@follow@ref, w: b1).conv(x)\n", string.Empty },
        { "ancb-i", Rel + RawBorrow.Replace("{o}", string.Empty) + "        var b1 = t\n        let r = Rel.init(v: u@follow@ref, w: b1)\n        return r.conv(x)\n", Unproven + "return r.conv(x)" },

        // Valid, and refused until PLAN G834's a3-4 gives a method call its own slots (O-1109 A (B); the owner's O-1110 question 3 (A)): the receiver's exact
        // slot makes x outlive the raw Borrow's region, which the clause relates to t. The same call of a free function is accepted (LocalRegionInferenceTest,
        // conv-free-v).
        { "ancb", Rel + RawBorrow.Replace("{o}", string.Empty) + "        var b1 = t\n        let r = Rel.init(v: u@follow@ref, w: b1)\n        let z = r.conv(x)\n        return b1\n", Unproven + "return b1" },
        { "ancl-i", Rel + RawBorrow.Replace("{o}", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        return r.conv(x)\n", Unproven + "let r = Rel.init(v: u@follow@ref, w: t)" },
        { "relopt-i", Rel + RawBorrow.Replace("{o}", string.Empty) + "        let o = Option.Some(Rel.init(v: u@follow@ref, w: t))\n        match o\n            .Some(let r) => return r.conv(x)\n            .None => return t\n", Unproven + "let o = Option.Some(Rel.init(v: u@follow@ref, w: t))" },

        // Kept: a slot that the expected result or a written Type fixes, and one beside a slot that no argument gives.
        { "wi-v", InvariantSlot + "func f(x: ref/i32, k: ref/i32) -> Iv{r}\n    origin x outlives k\n    origin r.a == x\n    origin r.b == k\n    origin r.c == k\n    return Iv.init(v: x)\n", string.Empty },
        { "gbt-i", Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let o = (Rel{s}).init(v: x, w: t)\n        origin s.b == t\n    return 0\n", Unproven + "let o = (Rel{s}).init(v: x, w: t)" }, // The clause over the `let`'s region is the construction's row (R7-M318).
        { "noneret-v", Waiting + "func f(t: ref/i32) -> ref/i32 during t\n    let o = Wa.init(v: .None, w: t)\n    return o.w\n", string.Empty },
        { "nonecp-v", Waiting + "func f(t: ref/i32) -> i32\n    let o = Wa.init(v: .None, w: t)\n    let c = func [o] () -> ref/i32 during t => o.w\n    return c()@follow\n", string.Empty },

        // A longer end that the premises prove is no operand (SPEC 15.2.2): `b` stays `t` for an identity, the owner's own Constraint's, a
        // later call's and a conditional conformance's. `asraw-v`: a raw Borrow's region has no candidate and gives `b` nothing (SPEC 15.3.6;
        // the owner's O-1106 no. 2), so `b` is `t` there too (unproven before, DECISIONS R7-M321).
        { "asret-v", Rel + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t\n    origin x outlives t\n    var r = Rel.init(v: x, w: t)\n    return r.w\n", string.Empty },
        { "as-v", Identity + "func f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    let r = As.init(v: x, w: t, c: Cur.init(item: t))\n    return r.w@follow\n", string.Empty },
        { "aswf-v", Identity + "func f(z: ref/(ref/i32 during x) during t, y: ref/i32 during t) -> i32\n    let r = As.init(v: z@follow, w: y, c: Cur.init(item: y))\n    return r.w@follow\n", string.Empty },
        { "asfn-v", Rel + Sourced + "func pair<T>(r: Rel{s}, c: T) -> i32\n    T is Source\n    T.(Source).Item is ref/i32 during s.b\n    return 0\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    return pair(Rel.init(v: x, w: t), Cur.init(item: t))\n", string.Empty },
        { "when-v", Rel + "contract Shown\nstruct Cur<T> {at}\n    Self is Shown when T is ref/i32 during at\n    public let item: T\n    public let o: ref/i32 during at\n    public init(item: T, o: ref/i32 during at)\n        self.item = item@move\n        self.o = o\nfunc show<S>(s: S) -> i32\n    S is Shown\n    return 0\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    let r = Rel.init(v: x, w: t)\n    return show(Cur.init(item: r.w, o: t))\n", string.Empty },
        { "asraw-v", Identity + "func f(t: ref/i32, p: raw/i32) -> i32\n    unsafe\n        let q = (*p)@ref\n        let r = As.init(v: q, w: t, c: Cur.init(item: t))\n        return r.w@follow\n", string.Empty },

        // A Closure that carries the value: what entered a `var` of the Type at `a` does not leave at `b` (clo, clow; PLAN G1995 judges the
        // holder). A raw Borrow's region has no candidate and gives `b` nothing (SPEC 15.3.6), so `b` is `t` and the written result holds
        // (ancclo-v, unproven before), while x, given at `a`, does not leave at `t` (ancclo-conv-i, ancclo-in-i). A call's that no input gives
        // is no bound in the construction's other slot (SPEC 15.3.6's exclusion, PLAN G2267; unproven before), so `b` is `t` and constclo's
        // result holds.
        { "clo-i", Rel.Replace("public let v", "public var v") + "func mix(r: Rel{s}) -> ref/i32 during s.b => r.v\nfunc f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (t and x)\n    var r = Rel.init(v: x, w: t)\n    r.v = z\n    let c = func [r] () => mix(r)\n    return c()\n", Unproven + "return c()" },
        { "clow-i", Rel.Replace("public let v", "public var v") + "func mix(r: Rel{s}) -> ref/i32 during s.b => r.v\nfunc f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (t and x)\n    var r = Rel.init(v: x, w: t)\n    r.v = z\n    let c = func [r] () -> ref/i32 during (t and x) => mix(r)\n    return c()\n", Unproven + "let c = func [r] () -> ref/i32 during (t and x) => mix(r)" },
        { "ancclo-v", Rel + Low + RawBorrow.Replace("{o}", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        let c = func [r] () -> ref/i32 during t => low(r)\n        return c()\n", string.Empty },
        { "ancclo-conv-i", Rel + Low + RawBorrow.Replace("{o}", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        let c = func [r, x] () -> ref/i32 during t => r.conv(x)\n        return c()\n", Unproven + "let c = func [r, x] () -> ref/i32 during t => r.conv(x)" },
        { "ancclo-in-i", Rel + Low + RawBorrow.Replace("{o}", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        let z = r.conv(x)\n        let c = func [z] () -> ref/i32 during t => z\n        return c()\n", Unproven + "let r = Rel.init(v: u@follow@ref, w: t)" },
        { "constclo", Rel + Low + "func mkc() -> ref/i32 during s => $abort(\"n\")\nfunc f(t: ref/i32) -> ref/i32 during t\n    let r = Rel.init(v: mkc(), w: t)\n    let c = func [r] () -> ref/i32 during t => low(r)\n    return c()\n", string.Empty },

        // G2143: an input's well-formedness bounds the slot too, through another slot (two), a default (def), an Array layer (arr), a premise
        // of one Semantics case (aptc) and a nested read (n-ret); the longer read is judged where it reads. Kept: an invariant slot, whose
        // premise is judged at the call (inv3), also valued by a `var`'s region (rf-invl), a slot that no argument gives (n-reg), and the
        // constructor's own Origin, no bound (rf-own).
        { "nz-ctor-low-v", Gn + Taker + "    let g = Gn<Bx during o>.init(p, .None)\n" + AtO, string.Empty },
        { "nz-ctor-i", Gn + Taker + "    let g = Gn<Bx during o>.init(p, .None)\n" + AtE, Unproven + "let w: ref/i32 during e = t" },
        { "two-v", "struct Gs {q, r}\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, z: ref/i32 during r, y: Option<ref/(ref/i32 during r) during q>) => self.x = x\n" + Taker + "    let g = Gs.init(p, o, .None)\n" + AtO, string.Empty },
        { "two-i", "struct Gs {q, r}\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, z: ref/i32 during r, y: Option<ref/(ref/i32 during r) during q>) => self.x = x\n" + Taker + "    let g = Gs.init(p, o, .None)\n" + AtE, Unproven + "let w: ref/i32 during e = t" },
        { "def-v", Bx + "struct Gf<U> {q}\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, y: Option<ref/U during q> = .None) => self.x = x\n" + Taker + "    let g = Gf<Bx during o>.init(p)\n" + AtO, string.Empty },
        { "def-i", Bx + "struct Gf<U> {q}\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, y: Option<ref/U during q> = .None) => self.x = x\n" + Taker + "    let g = Gf<Bx during o>.init(p)\n" + AtE, Unproven + "let w: ref/i32 during e = t" },
        { "arr-v", Bx + "struct Ga<U> {q}\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, y: Array<ref/U during q>) => self.x = x\n" + Taker + "    let g = Ga<Bx during o>.init(p, [])\n" + AtO, string.Empty },
        { "aptc-v", PairTarget + AtO, string.Empty },
        { "aptc-i", PairTarget + AtE, Unproven + "let w: ref/i32 during e = t" },
        { "n-ret-v", Gn + "func k(p: ref/i32 during e, o: ref/i32) -> ref/i32 during (e and o)\n    return Gn<Bx during o>.init(p, .None).x\n", string.Empty },
        { "inv3-v", InvariantInput.Replace("{o}", "    origin o outlives e\n"), string.Empty },
        { "inv3-i", InvariantInput.Replace("{o}", string.Empty), Unproven + "let g = Gu<Bx during o>.init(p@move, .None)" },
        { "n-reg-v", Bx + "struct Gr<U> {q}\n    public let y: Option<ref/U during q>\n    public init(y: Option<ref/U during q>) => self.y = y\n" + Taker + "    let g = Gr<Bx during o>.init(.None)\n    let h: Option<ref/(Bx during o) during o> = g.y\n    return 0\n", string.Empty },
        { "rf-invl-v", Gu + "func k(o: ref/i32) -> i32\n    var r: ref/i32 = o\n    let g = Gu<Bx during o>.init(r@uniq, .None)\n    return 0\n", string.Empty },
        { "rf-ownn-v", OwnOrigin.Replace("{d}", string.Empty) + OwnTaker + "    let u: ref/i32 during e = g.x\n    return 0\n", string.Empty },
        { "rf-ownd-v", OwnOrigin.Replace("{d}", " = .None") + "func k(p: ref/i32 during e) -> i32\n    let g = Gp.init(p)\n    let u: ref/i32 during e = g.x\n    return 0\n", string.Empty },
        { "rf-ownn-i", OwnOrigin.Replace("{d}", string.Empty) + OwnTaker + "    let u: ref/i32 during o = g.x\n    return 0\n", Unproven + "let u: ref/i32 during o = g.x" },

        // G2143: the same with the Type argument inferred, in its every form (rf-inf; dir: T is the meet of two arguments'; cls: through a
        // clause; two Type parameters; tupd: from a Tuple literal; wait: beside a waiting Case and an anonymous function; owno: beside the
        // constructor's own Origin; pair: a Semantics pair's; nest: a construction's Type), read at `(e and b)`. At `e` it needs `b outlives e`.
        { "rf-inf-v", Gi + Taker + "    let g = Gi.init(p, Bx.init(o), .None)\n" + AtO, string.Empty },
        { "rf-inf-i", Gi + Taker + "    let g = Gi.init(p, Bx.init(o), .None)\n" + AtE, Unproven + "let w: ref/i32 during e = t" },
        { "rf-infx-v", Gi + Taker + "    let g: Gi<Bx during o> = Gi.init(p, Bx.init(o), .None)\n" + AtO, string.Empty },
        { "inf-dir-v", "struct D<T> {x}\n    public let p: ref/i32 during x\n    public init(g: ref/T during x, v: T, p: ref/i32 during x) => self.p = p\nfunc k(hh: ref/(ref/i32 during e) during e, o: ref/i32 during b, p: ref/i32 during e) -> ref/i32 during (e and b)\n    return D.init(hh, o, p).p\n", string.Empty },
        { "inf-dir-i", "struct D<T> {x}\n    public let p: ref/i32 during x\n    public init(g: ref/T during x, v: T, p: ref/i32 during x) => self.p = p\nfunc k(hh: ref/(ref/i32 during e) during e, o: ref/i32 during b, p: ref/i32 during e) -> ref/i32 during e\n    return D.init(hh, o, p).p\n", Unproven + "return D.init(hh, o, p).p" },
        { "inf-cls-v", "struct C<T> {a, x}\n    origin a outlives x\n    public let p: ref/i32 during x\n    public init(g: ref/T during a, v: T, p: ref/i32 during x) => self.p = p\nfunc k(hh: ref/(ref/i32 during e) during e, o: ref/i32 during b, p: ref/i32 during e) -> ref/i32 during (e and b)\n    return C.init(hh, o, p).p\n", string.Empty },
        { "inf-two-v", "struct W<T, U> {x}\n    public let p: ref/i32 during x\n    public init(f: ref/((T) -> i32) during x, g: ref/U during x, v: T, u: U, p: ref/i32 during x) => self.p = p\nfunc k(h: ref/((ref/i32) -> i32) during e, hh: ref/(ref/i32 during e) during e, o: ref/i32 during b, q: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during (e and b and c)\n    return W.init(h, hh, o, q, p).p\n", string.Empty },
        { "inf-tupd-v", "struct D<T> {x}\n    public let p: ref/i32 during x\n    public init(g: ref/T during x, v: T, p: ref/i32 during x) => self.p = p\nfunc k(hh: ref/(ref/i32 during e, i32) during e, o: ref/i32 during b, p: ref/i32 during e) -> ref/i32 during (e and b)\n    return D.init(hh, (o, 1), p).p\n", string.Empty },
        { "inf-wait-v", "struct Wt<T> {x}\n    public let p: ref/i32 during x\n    public init(f: ref/((T) -> i32) during x, v: T, n: Option<ref/T during x>, c: (ref/T during x) -> i32, p: ref/i32 during x) => self.p = p\nfunc k(h: ref/((ref/i32) -> i32) during e, o: ref/i32 during b, p: ref/i32 during e) -> ref/i32 during (e and b)\n    return Wt.init(h, o, .None, func [] (z) => 0, p).p\n", string.Empty },
        { "inf-owno-v", "struct Ow<T> {x}\n    public let p: ref/i32 during x\n    public init(g: ref/T during x, v: T, y: Option<ref/(ref/i32 during c) during x>, p: ref/i32 during x) => self.p = p\nfunc k(hh: ref/(ref/i32 during e) during e, o: ref/i32 during b, p: ref/i32 during e, w: Option<ref/(ref/i32 during u) during e>) -> ref/i32 during (e and b)\n    return Ow.init(hh, o, w, p).p\n", string.Empty },
        { "inf-pair-v", "struct Pr<s/T> {x}\n    s is ref\n    public let p: ref/i32 during x\n    public init(g: ref/(s/T) during x, v: s/T, p: ref/i32 during x) => self.p = p\nfunc k(hh: ref/(ref/i32 during e) during e, o: ref/i32 during b, p: ref/i32 during e) -> ref/i32 during (e and b)\n    return Pr.init(hh, o, p).p\n", string.Empty },
        { "inf-nest-v", "struct Ne<T> {x}\n    public let p: ref/i32 during x\n    public init(v: T, n: Option<ref/T during x>, p: ref/i32 during x) => self.p = p\nfunc k(o: ref/i32 during b, p: ref/i32 during e) -> ref/i32 during (e and b)\n    return Ne.init(Ne.init(o, .None, p), .None, p).p\n", string.Empty },
        { "inf-invl-v", "struct Iv<T> {x, w}\n    origin x outlives w\n    public let q: uniq/(ref/i32 during x) during w\n    public init(q: uniq/(ref/i32 during x) during w, v: T, n: Option<ref/T during x>) => self.q = q@move\nfunc k(o: ref/i32) -> i32\n    var r: ref/i32 = o\n    let g = Iv.init(r@uniq, o, .None)\n    return 0\n", string.Empty },

        // G2143: the owner's own body, where T names its own Origin: the new x is z alone (own, as the Type of a deeper layer too: refl), or met
        // with the caller's x or y by a premise over T (prem, premt, the first through the same name); beside a clause (clau), through an
        // inherited slot (inh); the Type argument inferred or written (-e). An argument's temporary at a slot that the trial alone forms
        // stays within the call's region (tmpp).
        { "own-v", Own + "z\n        return S.init(self.p, q).p\n", string.Empty },
        { "own-e-v", Own + "z\n        return S<ref/i32 during x>.init(self.p, q).p\n", string.Empty },
        { "own-i", Own + "x\n        return S.init(self.p, q).p\n", Unproven + "return S.init(self.p, q).p" },
        { "own-e-i", Own + "x\n        return S<ref/i32 during x>.init(self.p, q).p\n", Unproven + "return S<ref/i32 during x>.init(self.p, q).p" },
        { "own-refl-e-v", Own + "z\n        return S<ref/(ref/i32 during x) during x>.init(r, q).p\n", string.Empty },
        { "own-prem-e-v", OwnTwo.Replace("{c}", string.Empty).Replace("{s}", "x") + "(x and z)\n        return S<ref/i32 during x>.init(.None, self.p, a, b).p\n", string.Empty },
        { "own-prem-e-i", OwnTwo.Replace("{c}", string.Empty).Replace("{s}", "x") + "z\n        return S<ref/i32 during x>.init(.None, self.p, a, b).p\n", Unproven + "return S<ref/i32 during x>.init(.None, self.p, a, b).p" },
        { "own-premt-v", OwnTwo.Replace("{c}", string.Empty).Replace("{s}", "x") + "(y and z)\n        return S.init(.None, self.q, a, b).p\n", string.Empty },
        { "own-premt-i", OwnTwo.Replace("{c}", string.Empty).Replace("{s}", "x") + "z\n        return S.init(.None, self.q, a, b).p\n", Unproven + "return S.init(.None, self.q, a, b).p" },
        { "own-clau-v", OwnTwo.Replace("{c}", "    origin x outlives y\n").Replace("{s}", "x") + "(y and w and z)\n        return S.init(.None, self.q, a, b).q\n", string.Empty },
        { "own-inh-v", OwnBase + "        return D.init(self.p, q).p\n", string.Empty },
        { "own-inh-e-v", OwnBase + "        return D<ref/i32 during x>.init(self.p, q).p\n", string.Empty },
        { "tmpp-v", PairSlot + "    keep(S.init(n, 3))\n", string.Empty },
        { "tmpp-if-v", PairSlot + "    keep(S.init(n, (if c => 1 + 2 else => 3)))\n", string.Empty },

        // G2143, SPEC 10.5.4, 10.8.1: F given by a waiting callable is solved where that part is completed, and what F holds bounds x as an
        // explicit Type argument does: an anonymous function, a generic function and an overload set (each a check fault before), through a
        // clause, a held Function Type's input and result, beside another slot, a Case part that shortens a Closure's context, in the
        // owner's own body; a typed giver beside a completed `.None` as a guard. An Origin that only a later slot shortened is a relation of
        // the argument's fit.
        { "late-cap-v", LateSlot.Replace("{n}", "ref/F") + LateTaker + "(e and b)" + LateUse, string.Empty },
        { "late-cap-i", LateSlot.Replace("{n}", "ref/F") + LateTaker + "e" + LateUse, Unproven + "return S.init(func [o] (v: i32) => v + o@follow, p).p" },
        { "late-cls-v", LateClause + LateTaker + "(e and b)" + LateUse, string.Empty },
        { "late-cls-i", LateClause + LateTaker + "e" + LateUse, Unproven + "return S.init(func [o] (v: i32) => v + o@follow, p).p" },
        { "late-fn-v", LateSlot.Replace("{n}", "ref/((F) -> i32)") + LateTaker + "(e and b)" + LateUse, string.Empty },
        { "late-fn-i", LateSlot.Replace("{n}", "ref/((F) -> i32)") + LateTaker + "e" + LateUse, Unproven + "return S.init(func [o] (v: i32) => v + o@follow, p).p" },
        { "late-gfnw-v", LateCallable + LateTaker + "e\n    return S.init(idg, p).p\n", string.Empty },
        { "late-gfnw-i", LateCallable + LateTaker + "b\n    return S.init(idg, p).p\n", Unproven + "return S.init(idg, p).p" },
        { "late-ovl-v", LateCallable + LateTaker + "e\n    return S.init(ov, p).p\n", string.Empty },
        { "late-ovl-i", LateCallable + LateTaker + "b\n    return S.init(ov, p).p\n", Unproven + "return S.init(ov, p).p" },
        { "late-res-v", LateResult + "(e and b)\n    return S.init(o, func [p] (v: i32) => v + p@follow, p).q\n", string.Empty },
        { "late-res-i", LateResult + "e\n    return S.init(o, func [p] (v: i32) => v + p@follow, p).q\n", Unproven + "return S.init(o, func [p] (v: i32) => v + p@follow, p).q" },
        { "late-bes-v", "struct S<T, F> {x}\n    public let p: ref/i32 during x\n    public init(v: T, f: F, p: ref/i32 during x, n: Option<ref/T during x> = .None) => self.p = p\n" + LateTaker + "(e and d)\n    return S.init(c, func [o] (v: i32) => v + o@follow, p).p\n", string.Empty },
        { "late-bes-i", "struct S<T, F> {x}\n    public let p: ref/i32 during x\n    public init(v: T, f: F, p: ref/i32 during x, n: Option<ref/T during x> = .None) => self.p = p\n" + LateTaker + "e\n    return S.init(c, func [o] (v: i32) => v + o@follow, p).p\n", Unproven + "return S.init(c, func [o] (v: i32) => v + o@follow, p).p" },
        { "late-ctx-v", "struct S<F> {x}\n    public let p: ref/i32 during x\n    public init(f: F, g: Option<ref/i32 during x>, p: ref/i32 during x, n: Option<ref/F during x> = .None) => self.p = p\n" + LateTaker + "(e and b)\n    return S.init(func [o] (v: i32) => v + o@follow, .Some(p), p).p\n", string.Empty },
        { "late-ctx-i", "struct S<F> {x}\n    public let p: ref/i32 during x\n    public init(f: F, g: Option<ref/i32 during x>, p: ref/i32 during x, n: Option<ref/F during x> = .None) => self.p = p\n" + LateTaker + "e\n    return S.init(func [o] (v: i32) => v + o@follow, .Some(p), p).p\n", Unproven + "return S.init(func [o] (v: i32) => v + o@follow, .Some(p), p).p" },
        { "late-own-v", LateSlot.Replace("{n}", "ref/F") + LateOwn.Replace("{r}", "(x and z)"), string.Empty },
        { "late-own-i", LateSlot.Replace("{n}", "ref/F") + LateOwn.Replace("{r}", "z"), Unproven + "return S.init(func [c] (v: i32) => v + c@follow, w).p" },
        { "late-val-v", LateClause.Replace("p: ref/i32 during x, g: Option<ref/F during a> = .None", "g: Option<ref/F during a>, p: ref/i32 during x") + LateTaker + "(e and b)\n    return S.init(o, .None, p).p\n", string.Empty },
        { "late-val-i", LateClause.Replace("p: ref/i32 during x, g: Option<ref/F during a> = .None", "g: Option<ref/F during a>, p: ref/i32 during x") + LateTaker + "e\n    return S.init(o, .None, p).p\n", Unproven + "return S.init(o, .None, p).p" },

        // The same without a premise over F, each a check fault before: typed or not, capturing, in parentheses, in a Tuple, a generic
        // function, as an argument, beside another slot, a pair and a held `.None`, in the owner's own body, without a clause and without
        // any use of x.
        { "keeps-inf-v", KeepsCallable.Replace("{t}", "F").Replace("{v}", "f") + KeepsOne.Replace("{f}", "func (v) => v"), string.Empty },
        { "keeps-typ-v", KeepsCallable.Replace("{t}", "F").Replace("{v}", "f") + KeepsOne.Replace("{f}", "func (v: i32) => v"), string.Empty },
        { "keeps-cap-v", KeepsCallable.Replace("{t}", "F").Replace("{v}", "f") + KeepsOne.Replace("{f}", "func [p] (v) => v + p@follow"), string.Empty },
        { "keeps-par-v", KeepsCallable.Replace("{t}", "F").Replace("{v}", "f") + KeepsOne.Replace("{f}", "(func (v) => v)"), string.Empty },
        { "keeps-gfn-v", "func idf<T>(v: T) -> T => v@move\n" + KeepsCallable.Replace("{t}", "F").Replace("{v}", "f") + KeepsOne.Replace("{f}", "idf"), string.Empty },
        { "keeps-tup-v", KeepsCallable.Replace("{t}", "(F, i32)").Replace("{v}", "f.0") + KeepsOne.Replace("{f}", "(func (v: i32) => v, 1)"), string.Empty },
        { "keeps-arg-v", KeepsCallable.Replace("{t}", "F").Replace("{v}", "f") + "func rd<F>(g: ref/Sf<F>{t}) -> i32\n    F is Callable<(i32) -> i32>\n    return (g.f)(7)\nfunc k(p: ref/i32 during e) -> i32 => rd(Sf.init(func (v) => v, p))\n", string.Empty },
        { "keeps-two-v", "struct St<T, F> {x}\n    F is Callable<(T) -> T>\n    T is Copy\n    public let f: F\n    public let v: T\n    public init(v: T, f: F, p: ref/i32 during x)\n        self.f = f@move\n        self.v = v\nfunc k(p: ref/i32 during e) -> i32\n    let g = St.init(7, func (v: i32) => v, p)\n    return (g.f)(g.v)\n", string.Empty },
        { "keeps-pair-v", KeepsPair.Replace("{f}", "func (v) => v"), string.Empty },
        { "keeps-pairc-v", KeepsPair.Replace("{f}", "func [p] (v) => v + p@follow"), string.Empty },
        { "keeps-own-v", KeepsCallable.Replace("{t}", "F").Replace("{v}", "f") + "    public func mk(self: ref/Self, w: ref/i32 during z) -> i32\n        let g = Sf.init(func (v: i32) => v, w)\n        return (g.f)(7)\n", string.Empty },
        { "keeps-bare-v", "struct Sf<F> {x}\n    public let f: F\n    public init(f: F, p: ref/i32 during x) => self.f = f@move\n" + KeepsOne.Replace("{f}", "func (v: i32) => v"), string.Empty },
        { "keeps-none-v", "struct M<F> {x}\n    public init(f: F) => ()\nfunc k() -> i32\n    let g = M.init(func (v: i32) => v)\n    return 0\n", string.Empty },
        { "keeps-min-v", "struct M<F> {x}\n    public init(f: F, p: ref/i32 during x) => ()\nfunc k() -> i32\n    let n: i32 = 1\n    let g = M.init(func (v: i32) => v, n@ref)\n    return 0\n", string.Empty },

        // G2271: in the constructor's own body, a Type argument's value is the caller's, also where it is the constructor's own Origin b;
        // the Type argument inferred or written (-e).
        { "ctor-own-v", OwnConstructor.Replace("{r}", "(x and b)").Replace("{c}", "S"), string.Empty },
        { "ctor-own-i", OwnConstructor.Replace("{r}", "x").Replace("{c}", "S"), Unproven + "let r: ref/i32 during x = S.init(o, .None, p, o, 0).p" },
        { "ctor-own-e-v", OwnConstructor.Replace("{r}", "(x and b)").Replace("{c}", "S<ref/i32 during b>"), string.Empty },
        { "ctor-own-e-i", OwnConstructor.Replace("{r}", "x").Replace("{c}", "S<ref/i32 during b>"), Unproven + "let r: ref/i32 during x = S<ref/i32 during b>.init(o, .None, p, o, 0).p" },

        // G269 (C): a waiting `.None` whose parameter holds T below a layer, through a Function Type's input and result, an Array, a Tuple,
        // a `let`, a static function and a base's Type: at z each was accepted once the Type argument read as the caller's (held dead on
        // native), until a call proves what a held Function Type stores. cp-con: an Origin that a later slot shortened, at the completion's
        // context. cp-con-v is valid, yet a located limit at `ge@move`: a Function value fitted at a written required input whose result
        // names a Type parameter (PLAN G2388, widened to this constructor form; named to the owner, O-678). G2388's fix accepts it.
        { "held-in-v", HeldOwn.Replace("{h}", HeldInput).Replace("{r}", "(x and z)") + HeldUse, string.Empty },
        { "held-in-i", HeldOwn.Replace("{h}", HeldInput).Replace("{r}", "z") + HeldUse, Unproven + "return Ph<ref/i32 during x>.init(self.p, .None, w).q" },
        { "held-res-v", HeldOwn.Replace("{h}", "Option<ref/(() -> s/T) during x>").Replace("{r}", "(x and z)") + HeldUse, string.Empty },
        { "held-res-i", HeldOwn.Replace("{h}", "Option<ref/(() -> s/T) during x>").Replace("{r}", "z") + HeldUse, Unproven + "return Ph<ref/i32 during x>.init(self.p, .None, w).q" },
        { "held-arr-v", HeldOwn.Replace("{h}", "Array<ref/((s/T) -> i32) during x>").Replace("{r}", "(x and z)") + "        return Ph<ref/i32 during x>.init(self.p, [], w).q\n", string.Empty },
        { "held-arr-i", HeldOwn.Replace("{h}", "Array<ref/((s/T) -> i32) during x>").Replace("{r}", "z") + "        return Ph<ref/i32 during x>.init(self.p, [], w).q\n", Unproven + "return Ph<ref/i32 during x>.init(self.p, [], w).q" },
        { "held-tup-v", HeldOwn.Replace("{h}", "Option<(ref/((s/T) -> i32) during x, i32)>").Replace("{r}", "(x and z)") + HeldUse, string.Empty },
        { "held-tup-i", HeldOwn.Replace("{h}", "Option<(ref/((s/T) -> i32) during x, i32)>").Replace("{r}", "z") + HeldUse, Unproven + "return Ph<ref/i32 during x>.init(self.p, .None, w).q" },
        { "held-let-v", HeldOwn.Replace("{h}", HeldInput).Replace("{r}", "(x and z)") + "        let t = Ph<ref/i32 during x>.init(self.p, .None, w)\n        return t.q\n", string.Empty },
        { "held-let-i", HeldOwn.Replace("{h}", HeldInput).Replace("{r}", "z") + "        let t = Ph<ref/i32 during x>.init(self.p, .None, w)\n        return t.q\n", Unproven + "return t.q" },
        { "held-stat-v", HeldOwn.Replace("{h}", HeldInput).Replace("mk(self: ref/Self", "mks(a: ref/i32 during x").Replace("{r}", "(x and z)") + "        return Ph<ref/i32 during x>.init(a, .None, w).q\n", string.Empty },
        { "held-stat-i", HeldOwn.Replace("{h}", HeldInput).Replace("mk(self: ref/Self", "mks(a: ref/i32 during x").Replace("{r}", "z") + "        return Ph<ref/i32 during x>.init(a, .None, w).q\n", Unproven + "return Ph<ref/i32 during x>.init(a, .None, w).q" },
        { "held-base-v", HeldBase.Replace("{r}", "(x and z)"), string.Empty },
        { "held-base-i", HeldBase.Replace("{r}", "z"), Unproven + "return D<ref/i32 during x>.init(self.p, .None, w).q" },
        { "cp-con-v", "struct Cn<s/T> {x, w}\n    s is ref\n    public let q: s/T during w\n    public let p: ref/i32 during x\n    public init(f: (s/T during x) -> s/T during w, v: s/T, n: Option<ref/(s/T) during x>, p: ref/i32 during x)\n        self.q = f(v@move)\n        self.p = p\nfunc k(hh: ref/(ref/i32 during e) during e, p: ref/i32 during e, ge: (ref/i32 during e) -> ref/i32 during e, o: ref/i32 during b) -> ref/i32 during e\n    origin b outlives e\n    let reg = Cn.init(ge@move, o, .None, p)\n    return reg.q\n", "Unsupported_Kd: let reg = Cn.init(ge@move, o, .None, p)" },
        { "cp-con-i", "struct Cn<s/T> {x, w}\n    s is ref\n    public let q: s/T during w\n    public let p: ref/i32 during x\n    public init(f: (s/T during x) -> s/T during w, v: s/T, n: Option<ref/(s/T) during x>, p: ref/i32 during x)\n        self.q = f(v@move)\n        self.p = p\nfunc k(hh: ref/(ref/i32 during e) during e, p: ref/i32 during e, ge: (ref/i32 during e) -> ref/i32 during e, o: ref/i32 during b) -> ref/i32 during e\n    let reg = Cn.init(ge@move, o, .None, p)\n    return reg.q\n", "UnprovenOriginContract_Kd: let reg = Cn.init(ge@move, o, .None, p)" },

        // The same shortening of a callable's context at a common Function Type: the call erases the argument at the construction's final
        // Type, whatever its spelling, in parentheses too, where it was accepted and read a dead value on native. A header that the old
        // context fixed does not fit the new one (bar, par: an error at both reads; SPEC 10.8.1, "another context"); a written header and an
        // overload set do.
        { "ctx-bar-m", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, func (w) => w").Replace("{r}", "(e and b)"), Contract + "let s = S.init(func [o] (v: i32) => v + o@follow, func (w) => w, p: p, r: r)" },
        { "ctx-par-m", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, (func (w) => w)").Replace("{r}", "(e and b)"), Contract + "let s = S.init(func [o] (v: i32) => v + o@follow, (func (w) => w), p: p, r: r)" },
        { "ctx-par-i", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, (func (w) => w)").Replace("{r}", "e"), Contract + "let s = S.init(func [o] (v: i32) => v + o@follow, (func (w) => w), p: p, r: r)" },
        { "ctx-pat-v", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, (func (w: ref/i32) -> ref/i32 => w)").Replace("{r}", "(e and b)"), string.Empty },
        { "ctx-pat-i", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, (func (w: ref/i32) -> ref/i32 => w)").Replace("{r}", "e"), Contract + "let s = S.init(func [o] (v: i32) => v + o@follow, (func (w: ref/i32) -> ref/i32 => w), p: p, r: r)" },
        { "ctx-ovp-v", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, (ovi)").Replace("{r}", "(e and b)"), string.Empty },
        { "ctx-ovp-i", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, (ovi)").Replace("{r}", "e"), Contract + "let s = S.init(func [o] (v: i32) => v + o@follow, (ovi), p: p, r: r)" },
        { "ctx-nest-v", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, (((ovi)))").Replace("{r}", "(e and b)"), string.Empty },
        { "ctx-nest-i", LateContext.Replace("{a}", "func [o] (v: i32) => v + o@follow, (((func (w) => w)))").Replace("{r}", "e"), Contract + "let s = S.init(func [o] (v: i32) => v + o@follow, (((func (w) => w))), p: p, r: r)" },
        { "ctx-named-v", LateContext.Replace("{a}", "g: (ovi), f: func [o] (v: i32) => v + o@follow").Replace("{r}", "(e and b)"), string.Empty },
        { "ctx-named-i", LateContext.Replace("{a}", "g: (ovi), f: func [o] (v: i32) => v + o@follow").Replace("{r}", "e"), Contract + "let s = S.init(g: (ovi), f: func [o] (v: i32) => v + o@follow, p: p, r: r)" },
        { "ctx-both-i", LateContext.Replace("{a}", "(func [o] (v: i32) => v + o@follow), (func (w) => w)").Replace("{r}", "e"), Contract + "let s = S.init((func [o] (v: i32) => v + o@follow), (func (w) => w), p: p, r: r)" },
        { "ctx-do-v", LateContext.Replace("    let s", "    let c = func (w: ref/i32) -> ref/i32 => w\n    let s").Replace("{a}", "func [o] (v: i32) => v + o@follow, (do => c)").Replace("{r}", "(e and b)"), string.Empty }, // Erased at its source, not at the argument.
        { "ctx-do-i", LateContext.Replace("    let s", "    let c = func (w: ref/i32) -> ref/i32 => w\n    let s").Replace("{a}", "func [o] (v: i32) => v + o@follow, (do => c)").Replace("{r}", "e"), Contract + "let s = S.init(func [o] (v: i32) => v + o@follow, (do => c), p: p, r: r)" },
        // A `.None` completed at T as the first consumer gives it; the header then gives T its Origins, which the clause relates.
        // ctx-none-i's one record is the call's: its instantiated T (`Option<ref/(ref/i32 during b) during e>`) must be well formed, and
        // b outlives e is unproven (SPEC 15.6.4 step 3, 15.6.1); eat's comparison takes that as the required signature's premise (15.3.4).
        { "ctx-none-v", "func eat(w: Option<ref/(ref/i32 during p) during q>) -> i32 => 0\nstruct N<T>\n    public let n: i32\n    public init(h: Option<T>, f: (T) -> i32, g: (T) -> i32) => self.n = 1\nfunc k(x: ref/i32 during b, o: ref/i32 during e) -> i32\n    origin b outlives e\n    return N.init(.None, eat, func [] (w: Option<ref/(ref/i32 during b) during e>) -> i32 => 0).n\n", string.Empty },
        { "ctx-none-i", "func eat(w: Option<ref/(ref/i32 during p) during q>) -> i32 => 0\nstruct N<T>\n    public let n: i32\n    public init(h: Option<T>, f: (T) -> i32, g: (T) -> i32) => self.n = 1\nfunc k(x: ref/i32 during b, o: ref/i32 during e) -> i32\n    return N.init(.None, eat, func [] (w: Option<ref/(ref/i32 during b) during e>) -> i32 => 0).n\n", Unproven + "return N.init(.None, eat, func [] (w: Option<ref/(ref/i32 during b) during e>) -> i32 => 0).n" },

        // PLAN G1957, G2017: an explicit construction whose constructor states `b outlives x`, given w at the meet (the written way; w
        // itself as the argument is valid and rejected, since b has no value before the trial).
        { "own-way-v", OwnClause.Replace("{r}", "(x and z)"), string.Empty },
        { "own-way-i", OwnClause.Replace("{r}", "z"), Unproven + "return Oc<ref/i32 during x>.init(self.p, self.p, q).r" },

        // A premise that only some Semantics cases state is no operand where those cases prove it (`s/T`'s own Origin outlives a and b, by f's
        // inputs), the Type argument written (pwr) or inferred (pin). `reg-i`: a call of a common Function value, whose body is not visible,
        // may hand out x's Borrow (SPEC 15.6.4), whatever regions the holder's two slots without a candidate have; `reg-lit-i`: a Closure's
        // result holds it too, as the constructor's clause makes the two slots one region (SPEC 15.3.6; the owner's O-1137 (A)).
        { "pwr-v", "struct Two<T> {a, b}\n    public var x: ref/T during a\n    public var y: ref/T during b\n    public init(x: ref/T during a, y: ref/T during b)\n        self.x = x\n        self.y = y\nfunc f<s/T>(p: ref/(s/T), q: ref/(s/T)) -> ref/(s/T) during p\n    var t = Two<s/T>.init(x: p, y: q)\n    return t.x\n", string.Empty },
        { "pin-v", "struct Two<T> {a, b}\n    public var x: ref/T during a\n    public var y: ref/T during b\n    public init(x: ref/T during a, y: ref/T during b)\n        self.x = x\n        self.y = y\nfunc f<s/T>(p: ref/(s/T), q: ref/(s/T)) -> ref/(s/T) during p\n    var t = Two.init(x: p, y: q)\n    return t.x\n", string.Empty },
        { "reg-i", "struct S {a, b}\n    origin b outlives a\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public let f: (ref/i32 during a) -> Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>, f: (ref/i32 during a) -> Option<ref/i32 during b>)\n        self.p = p\n        self.f = f@move\n        self.q = q\nfunc f() -> i32\n    var x: i32 = 3\n    let s: S = S.init(.None, .None, func [] (z) => .None)\n    let r = (s.f)(x@ref)\n    x = 5\n    match r\n        .Some(let e) => return e@follow\n        .None => return 0\n", "ComparisonLoanConflict_Kd: x = 5" },
        { "reg-lit-i", "struct S<T> {a, b}\n    origin b outlives a\n    public let p: Option<ref/T during a>\n    public let q: Option<ref/T during b>\n    public init(p: Option<ref/T during a>, q: Option<ref/T during b>)\n        self.p = p\n        self.q = q\nfunc f() -> i32\n    var x: i32 = 3\n    let s: S<i32>{w} = S.init(.None, .None)\n    let h = func [] (z: ref/i32 during w.a) -> Option<ref/i32 during w.b> => .None\n    let r = h(x@ref)\n    x = 5\n    match r\n        .Some(let e) => return e@follow\n        .None => return 0\n", "ComparisonLoanConflict_Kd: x = 5" },

        // The Type's own clause at a local is no bound of its regions: with none, w.b has no candidate and the Closure's result none of x's Borrow (15.3.6, "No candidate";
        // 15.6.5). At a call's fresh regions the same clause is one (15.6.4 step 3), beside y's Borrow, so the result may hold x's.
        { "reg-own-v", "struct S<T> {a, b}\n    origin b outlives a\n    public let p: Option<ref/T during a>\n    public let q: Option<ref/T during b>\n    public init(p: Option<ref/T during a>, q: Option<ref/T during b>)\n        self.p = p\n        self.q = q\nfunc f() -> i32\n    var x: i32 = 3\n    let s: S<i32>{w} = $abort(\"no\")\n    let h = func [] (z: ref/i32 during w.a) -> Option<ref/i32 during w.b> => .None\n    let r = h(x@ref)\n    x = 5\n    match r\n        .Some(let e) => return e@follow\n        .None => return 0\n", string.Empty },
        { "reg-call-i", "struct S<T> {a, b}\n    origin b outlives a\n    public let p: Option<ref/T during a>\n    public let q: Option<ref/T during b>\n    public init(p: Option<ref/T during a>, q: Option<ref/T during b>)\n        self.p = p\n        self.q = q\nfunc f() -> i32\n    let y: i32 = 4\n    var x: i32 = 3\n    let s: S<i32>{w} = S.init(.None, .Some(y@ref))\n    let h = func [] (z: ref/i32 during w.a) -> Option<ref/i32 during w.b> => .None\n    let r = h(x@ref)\n    x = 5\n    match r\n        .Some(let e) => return e@follow\n        .None => return 0\n", "ComparisonLoanConflict_Kd: x = 5" },

        // A `let` region with a fixed lower bound and no candidate outlives that bound in a nested body (the owner's O-1135 (A)); not one that a later statement gives it.
        { "low-let-v", LetLow + "    let h: Hook{i} = make(x)\n" + LetLowEnd, string.Empty },
        { "low-late-i", LetLow + "    let h: Hook{i} = Hook.init()\n    let g: Hook during x = h@move\n" + LetLowEnd, Unproven + "func inner(w: ref/i32 during i.input) -> ref/i32 during x => w" },
    };

    [Theory]
    [MemberData(nameof(ConstructionRows))]
    public void AConstructionsOriginsAreTheMeetOfItsUpperBounds(string name, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, body + Main, records);

    // A warm rebind of a construction whose Type's clauses or inputs' well-formedness bound its Origins, a chain of three slots too, or an
    // inferred Type argument beside a waiting part, allocates nothing.
    [Theory]
    [InlineData(Rel + "func f(x: ref/i32, t: ref/i32) -> i32 => Rel.init(v: x, w: t).n()\n")]
    [InlineData(ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (x and t and z) => Th.init(v: x, w: t, u: z).pick(z)\n")]
    [InlineData(Gn + Taker + "    let g = Gn<Bx during o>.init(p, .None)\n" + AtO)]
    [InlineData(Gi + Taker + "    let g = Gi.init(p, Bx.init(o), .None)\n" + AtO)]
    [Trait("Purpose", "Allocation")]
    public void WarmConstructionBoundBindingAllocatesNothing(string body)
    {
        var c = CompilationTestHelper.Parse(body + Main);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }
}
