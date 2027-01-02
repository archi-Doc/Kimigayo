// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.6.4 steps 1 and 3, 15.3.6 (PLAN G966, G2143; DECISIONS R7-M321): the Origins that a construction's arguments give are the meet
// of all their upper bounds, its Type's own clauses and its inputs' well-formedness among them, as a function's and an Enum Case's are.
// Labels from SPEC before the runs (artifacts/units/g966/coverage.md, artifacts/units/g2143/labels.md, artifacts/units/g269c/ca/own.md,
// c2fix/sweep.md, attack-c2/labels.md; the rows' names are their programs').
public partial class LocalOriginClauseTest
{
    // The Types that hold no value and only relate their Origins (SPEC 15.3.3, 15.6.1), for the rows of every class: `Option<Over{a: x, b: y}>` states
    // `x outlives y`, `Option<Eql{a: x, b: y}>` that both are equal, by two relations. In a local's own Tuple Over is an own relation: it joins the candidate
    // that the slot's other bounds give, and gives none itself, but over `static` the slot is `static`; Eql fixes the slot that it names (15.3.6). A later
    // local bounds a `var` region alone and fixes nothing (15.4.4). Without a Field their Origins are Phantom, so invariant (15.3.5): a slot's region that
    // one of them names in the slot's own Tuple is at an invariant position too.
    internal const string OverType = "struct Over {origin a, origin b}\n    a outlives b\n";

    internal const string EqlType = "struct Eql {origin a, origin b}\n    a outlives b\n    b outlives a\n";

    // A contravariant slot: a local of this Type declares the Name that a Function Type of a later one writes in an input (SPEC 15.3.4: no input of it declares one).
    internal const string InkType = "struct Ink {origin s}\n    public let call: (ref{s}/i32) -> ()\n    public init(call: (ref{s}/i32) -> ()) => self.call = call@move\n";

    private const string RelHeader = "    Self is Copy\n    a outlives b\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n";

    private const string RelMembers = "    public func conv(self: ref/Self, y: ref{a}/i32) -> ref{b}/i32 => y\n    public func pick(self: ref/Self, y: ref{b}/i32) -> ref{b}/i32 => y\n    public func n(self: ref/Self) -> i32 => 0\n";

    private const string Rel = "struct Rel {origin a, origin b}\n" + RelHeader + RelMembers;

    private const string Equal = "struct Eq {origin a, origin b}\n    Self is Copy\n    a outlives b\n    b outlives a\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n" + RelMembers;

    // `a` is given by no argument at `.None`.
    private const string Waiting = "struct Wa {origin a, origin b}\n    Self is Copy\n    a outlives b\n    public let v: Option<ref{a}/i32>\n    public let w: ref{b}/i32\n    public init(v: Option<ref{a}/i32>, w: ref{b}/i32)\n        self.v = v\n        self.w = w\n";

    private const string ChainOfThree = "struct Th {origin a, origin b, origin c}\n    a outlives b\n    b outlives c\n    public let v: ref{a}/i32\n    public let w: Option<ref{b}/i32>\n    public let u: ref{c}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32, u: ref{c}/i32)\n        self.v = v\n        self.w = .Some(w)\n        self.u = u\n" +
        "    public init(v: ref{a}/i32, o: Option<ref{b}/i32>, u: ref{c}/i32)\n        self.v = v\n        self.w = o\n        self.u = u\n    public func pick(self: ref/Self, y: ref{c}/i32) -> ref{c}/i32 => y\n";

    // `b` is invariant.
    private const string InvariantSlot = "struct Iv {origin a, origin b, origin c}\n    a outlives b\n    b outlives c\n    public let v: ref{a}/i32\n    public let w: Option<uniq{c}/ref{b}/i32>\n    public init(v: ref{a}/i32, w: uniq{c}/ref{b}/i32)\n        self.v = v\n        self.w = .Some(w@move)\n    public init(v: ref{a}/i32)\n        self.v = v\n        self.w = .None\n";

    private const string PairLayer = "struct Pr<s/T> {origin a, origin b}\n    s is ref or uniq\n    a outlives b\n    public let v: s{a}/T\n    public let w: ref{b}/i32\n    public init(v: s{a}/T, w: ref{b}/i32)\n        self.v = v@move\n        self.w = w\n    public func pick(self: ref/Self, y: ref{b}/i32) -> ref{b}/i32 => y\n";

    // `w` may hold the first argument: the contract states `a outlives b`.
    private const string HoldsFirst = "struct Sw {origin a, origin b}\n    a outlives b\n    public let w: ref{b}/i32\n    public init(v: ref{a}/i32, w: ref{b}/i32) => self.w = v\n";

    private const string Sourced = "contract Source\n    associate Item\nstruct Cur {origin at}\n    Self is Source\n    associate Item is ref{at}/i32\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n";

    // The owner's own Constraint reads `b` by identity.
    private const string Identity = Sourced + "struct As<T is Source> {origin a, origin b}\n    a outlives b\n    T.(Source).Item is ref{b}/i32\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public let c: T\n    public init(v: ref{a}/i32, w: ref{b}/i32, c: T)\n        self.v = v\n        self.w = w\n        self.c = c@move\n";

    private const string Low = "func low(r: Rel) -> ref{r.b}/i32 => r.w\n";

    private const string RawBorrow = "func f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref{t}/i32\n«o»    unsafe\n        let u = (*p)@ref\n";

    private const string Unproven = "UnprovenOriginRelation_Kd: ";

    // G2143: `q` takes `e` from x's argument and `o` from y's instantiated Type (`ref{q}/Bx{o}` needs `o outlives q`); a value
    // read at `o` is valid, one read at `e` needs `o outlives e`, unknown at the read.
    private const string Bx = "struct Bx {origin a}\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n";

    private const string Gn = Bx + "struct Gn<U> {origin q}\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, y: Option<ref{q}/U>) => self.x = x\n";

    private const string Gi = Bx + "struct Gi<U> {origin q}\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, d: U, y: Option<ref{q}/U>) => self.x = x\n";

    private const string Taker = "func k(p: ref/i32, o: ref/i32) -> i32\n";

    private const string Paged = "struct Page {origin t}\n    public let head: ref{t}/i32\n    public let foot: Option<ref{t}/i32>\n    public init(head: ref{t}/i32, foot: Option<ref{t}/i32>)\n        self.head = head\n        self.foot = foot\n" +
        "func make(head: ref/i32, foot: Option<ref{head}/i32>) -> Page{head} => Page{head}.init(head, foot)\n";

    private const string Loaned = "struct Ex {origin t}\n    public let a: uniq{t}/i32\n    public let b: Option<uniq{t}/i32>\n    public init(a: uniq{t}/i32, b: Option<uniq{t}/i32>)\n        self.a = a@move\n        self.b = b@move\n" +
        "func see<T>(t: ref/T) => ()\nfunc make(a: uniq/i32, b: Option<uniq{a}/i32>) -> Ex{a} => Ex{a}.init(a@move, b@move)\n";

    private const string Owned = "struct Oc {origin x}\n    public let r: ref{x}/i32\n    public let p: Option<ref{x}/i32>\n    public init(o: ref/i32, p: Option<ref{x}/i32>)\n        o outlives x\n        self.r = o\n        self.p = p\n" +
        "func make {origin x} (o: ref/i32, p: Option<ref{x}/i32>) -> Oc{x}\n    o outlives x\n    return Oc{x}.init(o, p)\n";

    private const string Shown = "struct Page {origin t}\n    public let head: ref{t}/i32\n    public init(head: ref{t}/i32, show: (ref{t}/i32) -> i32)\n        let n = show(head)\n        self.head = head\n" +
        "func make(head: ref/i32, show: (ref{head}/i32) -> i32) -> Page{head} => Page{head}.init(head, show@move)\n";

    private const string Turned = "struct Both {origin t}\n    public let next: Option<ref{t}/i32>\n    public let turn: Option<(ref{t}/i32) -> ref{t}/i32>\n    public init(next: Option<ref{t}/i32>, turn: Option<(ref{t}/i32) -> ref{t}/i32>)\n        self.next = next\n        self.turn = turn@move\n" +
        "func make {origin t} (next: Option<ref{t}/i32>, turn: Option<(ref{t}/i32) -> ref{t}/i32>) -> Both{t} => Both{t}.init(next, turn@move)\n";

    private const string Looked = "contract Viewed\n    associate View{origin o}\nstruct Look<T is Viewed> {origin o}\n    public var x: T.(Viewed).View{o}\n    public init(x: T.(Viewed).View{o}) => self.x = x@move\n" +
        "func make<T is Viewed> {origin o} (x: T.(Viewed).View{o}) -> Look<T>{o}\n    return Look<T>{o}.init(x@move)\n";

    private const string Sunk = "contract Sink<X>\n    func absorb(self: uniq/Self, x: X)\nstruct Keep<T is Sink<ref{q}/i32>> {origin q}\n    public let n: Option<ref{q}/i32>\n    public init() => self.n = .None\n" +
        "func make<T is Sink<ref{q}/i32>> {origin q} () -> Keep<T>{q}\n    return Keep<T>{q}.init()\n";

    private const string Copied = "struct Pair {origin a, origin b}\n    Self is Copy\n    a outlives b\n    public let p: Option<ref{a}/i32>\n    public let q: Option<ref{b}/i32>\n    public init(p: Option<ref{a}/i32>, q: Option<ref{b}/i32>)\n        self.p = p\n        self.q = q\n" +
        "func make {origin a, origin b} (p: Option<ref{a}/i32>, q: Option<ref{b}/i32>) -> Pair{a: a, b: b}\n    a outlives b\n    return Pair{a: a, b: b}.init(p, q)\n";

    private const string ConditionOfAPair = "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\n" +
        "struct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public let f: Option<Need<Host<s/T>{b}>>\n    public init(y: ref{b}/i32)\n        self.y = y\n        self.f = .None\n" +
        "func make<s/T>(y: ref/i32) -> Cond<s/T>{y}\n    s is ref or uniq\n    return Cond<s/T>{y}.init(y)\n";

    private const string InferredConditionOfAPair = "contract Src<X>\n    associate Jt\n    func get(v: X) -> Self.Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src<s/T>\n    public let z: ref{h}/i32\n    public func get(v: s/T) -> Option<ref/ref{h}/i32> => .None\nstruct Need<U is Src<X>, X>\n    public let n: i32\nfunc mk<s/T>(v: s/T, y: ref/i32, n: Option<Need<Host<s/T>{y}, s/T>>) -> s/T\n    s is ref or uniq\n    return v@move\n";

    private const string AtO = "    let t = g.x\n    let u: ref{t}/i32 = o\n    return 0\n";

    private const string AtE = "    let t = g.x\n    let w: ref{p}/i32 = t\n    return 0\n";

    // `s is owner or ref`: y's premise exists in the ref case only.
    private const string PairTarget = Bx + "struct Gt<s2/W, r/U> {origin q}\n    s2 is owner or ref\n    r is owner or ref\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, d: r/U, y: Option<s2{q}/U>) => self.x = x\n" +
        "func k<s/T>(e0: s/T, p: ref/i32, o: ref/i32) -> i32\n    s is owner or ref\n    let g = Gt<s/T, Bx{o}>.init(p, Bx.init(o), .None)\n";

    // `q` is invariant: it is `e`, and y needs `o outlives e`.
    private const string Gu = Bx + "struct Gu<U> {origin q, origin w}\n    q outlives w\n    public let x: uniq{w}/ref{q}/i32\n    public init(x: uniq{w}/ref{q}/i32, y: Option<ref{q}/U>) => self.x = x@move\n";

    private const string InvariantInput = Gu + "func k {origin e} (p: uniq/ref{e}/i32, o: ref/i32, named: ref{e}/i32) -> i32\n«o»    let g = Gu<Bx{o}>.init(p@move, .None)\n    return 0\n";

    // y's layer stores the constructor's own Origin b: callee terms, which the trial solves, so no bound of q.
    private const string OwnOrigin = "struct Gp {origin q}\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, y: Option<ref{q}/ref/i32>«d») => self.x = x\n";

    private const string OwnTaker = "func k {origin e, origin o} (p: ref{e}/i32, w: Option<ref{e}/ref{o}/i32>, named: ref{o}/i32) -> i32\n    let g = Gp.init(p, w)\n";

    // G2143: `S` constructed in its own body with a Type argument that names its own Origin x, the caller's: a value there, not the new slot.
    private const string Own = "struct S<T> {origin x}\n    public let p: ref{x}/i32\n    public init(v: T, p: ref{x}/i32) => self.p = p\n    public func mk(self: ref/Self, r: ref{x}/ref{x}/i32, q: ref/i32) -> ref{";

    private const string OwnTwo = "struct S<T> {origin x, origin y}\n«c»    public let p: ref{x}/i32\n    public let q: ref{y}/i32\n    public init(n: Option<ref{«s»}/T>, v: T, p: ref{x}/i32, q: ref{y}/i32)\n        self.p = p\n        self.q = q\n    public func mk(self: ref/Self, a: ref/i32, b: ref/i32) -> ref{";

    private const string OwnBase = "open struct B<T> {origin x}\n    public let p: ref{x}/i32\n    public init(v: T, p: ref{x}/i32) => self.p = p\nstruct D<T> {origin x}: B<T>{x}\n    public init(v: T, p: ref{x}/i32) : base(v@move, p) => ()\n    public func mk(self: ref/Self, q: ref/i32) -> ref{q}/i32\n";

    // G2143: F is given by a callable that waits, so the slot is solved where that part is completed, after the selection: a default over F.
    private const string LateSlot = "struct S<F> {origin x}\n    public let p: ref{x}/i32\n    public init(f: F, p: ref{x}/i32, n: Option<«n»> = .None) => self.p = p\n";

    private const string LateCallable = "func idg<T>(v: T) -> T => v@move\nfunc ov(v: i32) -> i32 => v\nfunc ov(v: i64) -> i64 => v\nstruct S<F is Callable<(i32) -> i32>> {origin x}\n    public let p: ref{x}/i32\n    public init(f: F, p: ref{x}/i32, n: Option<ref{x}/F> = .None) => self.p = p\n";

    private const string LateClause = "struct S<F> {origin a, origin x}\n    a outlives x\n    public let p: ref{x}/i32\n    public let g: Option<ref{a}/F>\n    public init(f: F, p: ref{x}/i32, g: Option<ref{a}/F> = .None)\n        self.p = p\n        self.g = g\n";

    private const string LateTaker = "func k(p: ref/i32, o: ref/i32, c: ref/i32) -> ref{";

    private const string LateUse = "\n    return S.init(func [o] (v: i32) => v + o@follow, p).p\n";

    private const string LateResult = "struct S<s/T, F> {origin x}\n    s is ref\n    public let q: s{x}/T\n    public init(v: s/T, f: F, p: ref{x}/i32, n: Option<ref{x}/((F) -> s/T)> = .None) => self.q = v@move\nfunc k(p: ref/i32, o: ref/i32) -> ref{";

    private const string LateOwn = "    public func mk(self: ref/Self, w: ref/i32) -> ref{«r»}/i32\n        let c = self.p\n        return S.init(func [c] (v: i32) => v + c@follow, w).p\n";

    // g's context holds x, which F, given by a Closure that holds o, shortens after g was completed. r fixes R, so g's result is read at `«r»`.
    private const string LateContext = "func ovi(a: ref/i32) -> ref/i32 => a\nfunc ovi(a: ref/i32, b: i32) -> ref/i32 => a\nstruct S<F, R> {origin x}\n    public let p: ref{x}/i32\n    public init(f: F, g: (ref{x}/i32) -> R, r: uniq/Option<R>, p: ref{x}/i32, n: Option<ref{x}/F> = .None) => self.p = p\nfunc k(p: ref/i32, o: ref/i32, r: uniq/Option<ref{«r»}/i32>) -> i32\n    let s = S.init(«a», p: p, r: r)\n    return 0\n";

    private const string Contract = "UnprovenOriginContract_Kd: ";

    // The constructor's own body: the Type argument holds the caller's b, which is the constructor's own Origin too.
    private const string OwnConstructor = "struct S<F> {origin x}\n    public let p: ref{x}/i32\n    public init(f: F, n: Option<ref{x}/F>, p: ref{x}/i32, o: ref/i32, k: i32)\n        self.p = p\n        if k > 0\n            let r: ref{«r»}/i32 = «c».init(o, .None, p, o, 0).p\n";

    private const string KeepsCallable = "struct Sf<F is Callable<(i32) -> i32>> {origin x}\n    public let f: F\n    public init(f: «t», p: ref{x}/i32) => self.f = «v»@move\n";

    private const string KeepsOne = "func k(p: ref/i32) -> i32\n    let g = Sf.init(«f», p)\n    return (g.f)(7)\n";

    private const string KeepsPair = "struct Sf<s/T, F is Callable<(i32) -> i32>> {origin x}\n    s is ref\n    public let f: F\n    public let q: s{x}/T\n    public init(v: s/T, n: Option<ref{x}/(s/T)>, f: F, p: ref{x}/i32)\n        self.f = f@move\n        self.q = v@move\nfunc k(p: ref/i32) -> i32\n    let g = Sf.init(p, .None, «f», p)\n    return (g.f)(7)\n";

    // G2143 with G269 (C): the owner's own body, the Type argument below a layer that holds a Function Type.
    private const string HeldOwn = "struct Ph<s/T> {origin x}\n    s is ref\n    public let q: s{x}/T\n    public let p: ref{x}/i32\n    public init(v: s/T, f: «h», p: ref{x}/i32)\n        self.q = v@move\n        self.p = p\n    public func mk(self: ref/Self, w: ref/i32) -> ref{«r»}/i32\n";

    private const string HeldInput = "Option<ref{x}/((s/T) -> i32)>";

    private const string HeldUse = "        return Ph<ref{x}/i32>.init(self.p, .None, w).q\n";

    private const string HeldBase = "open struct B<s/T> {origin x}\n    s is ref\n    public let q: s{x}/T\n    public let p: ref{x}/i32\n    public init(v: s/T, f: Option<ref{x}/((s/T) -> i32)>, p: ref{x}/i32)\n        self.q = v@move\n        self.p = p\nstruct D<s/T> {origin x}: B<s/T>{x}\n    s is ref\n    public init(v: s/T, f: Option<ref{x}/((s/T) -> i32)>, p: ref{x}/i32) : base(v@move, .None, p) => ()\n    public func mk(self: ref/Self, w: ref/i32) -> ref{«r»}/i32\n        return D<ref{x}/i32>.init(self.p, .None, w).q\n";

    // The pair's s is bound by the trial alone, after the Origins that the arguments give are formed.
    private const string PairSlot = "func keep<V>(v: V) -> () => ()\nstruct S<s/T, U> {origin h}\n    s is owner or ref\n    public init(b: s{h}/U, r: s{h}/T) => ()\nfunc k(c: bool, n: ref/i64) -> ()\n";

    // Each row: its program without `main`, and its records.
    private const string LetLow = "struct Hook {origin input}\n    public let call: Option<(ref{input}/i32) -> i32>\n    public init() => self.call = .None\n" +
        "func make {origin k} (t: ref/i32) -> Hook{k}\n    k outlives t\n    return Hook.init()\nfunc pick(x: ref/i32, y: ref/i32) -> ref{x}/i32\n    y outlives x\n";

    private const string LetLowEnd = "    let inner = func [] (w: ref{i}/i32) -> ref{x}/i32 => w\n    return inner(y)\n";

    public static TheoryData<string, string, string> ConstructionRows => new()
    {
        // `b` is `(t and x)`: a temporary, a local beside a `var`, a payload, a Closure's body, a result, an argument, one equal slot, a
        // generic owner and the owner's own body.
        { "tmp-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32 => Rel.init(v: x, w: t).n()\n", string.Empty },
        { "conv-i", Rel + "func f(x: ref/i32, t: ref/i32) -> ref{t}/i32 => Rel.init(v: x, w: t).conv(x)\n", Unproven + "func f(x: ref/i32, t: ref/i32) -> ref{t}/i32 => Rel.init(v: x, w: t).conv(x)" },
        { "varw-v", Rel + "func f(x: ref/i32, t: ref/i32) -> ref{t}/i32\n    var b1 = t\n    let r = Rel.init(v: x, w: b1)\n    return b1\n", string.Empty },
        { "leakvar-i", Rel + "func f(t: ref/i32) -> ref{t}/i32\n    let n: i32 = 1\n    var a1 = n@ref\n    var b1 = t\n    return Rel.init(v: a1, w: b1).conv(a1)\n", "UnsatisfiedOriginRelation_Kd: return Rel.init(v: a1, w: b1).conv(a1)" },
        { "opt-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let o: Option<Rel> = .Some(Rel.init(v: x, w: t))\n    return 0\n", string.Empty },
        { "capin-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let c = func [x, t] () -> i32 => Rel.init(v: x, w: t).n()\n    return c()\n", string.Empty },
        { "retn-v", Rel + "func f(x: ref/i32, t: ref/i32) -> Rel{a: x, b: x and t}\n    return Rel.init(v: x, w: t)\n", string.Empty },
        { "ht-v", Rel + "func take(r: Rel) -> i32 => 0\nfunc f(x: ref/i32, t: ref/i32) -> i32 => take(Rel.init(v: x, w: t))\n", string.Empty },
        { "eq-v", Equal + "func f(x: ref/i32, t: ref/i32) -> i32 => Eq.init(v: x, w: t).n()\n", string.Empty },
        { "eq-i", Equal + "func f(x: ref/i32, t: ref/i32) -> ref{t}/i32 => Eq.init(v: x, w: t).pick(t)\n", Unproven + "func f(x: ref/i32, t: ref/i32) -> ref{t}/i32 => Eq.init(v: x, w: t).pick(t)" },
        { "gen-v", "struct Gr<T> {origin a, origin b}\n    a outlives b\n    public let v: ref{a}/T\n    public let w: ref{b}/T\n    public init(v: ref{a}/T, w: ref{b}/T)\n        self.v = v\n        self.w = w\n    public func n(self: ref/Self) -> i32 => 0\nfunc f(x: ref/i32, t: ref/i32) -> i32 => Gr.init(v: x, w: t).n()\n", string.Empty },
        { "selfin-v", Rel + "    public func again(self: ref/Self, y: ref/i32) -> i32 => Rel.init(v: y, w: self.w).n()\n", string.Empty },
        { "c3s-v", Ordered + "func m() -> i32\n    let k = 1\n    let p = S.init(k@ref, k@ref)\n    return 0\n", string.Empty }, // two finite Origins (PLAN G1459)

        // A chain, also through a slot that no argument gives, a container's slot and a derived Type's own clause.
        { "ch-v", ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref{x and t and z}/i32 => Th.init(v: x, w: t, u: z).pick(z)\n", string.Empty },
        { "ch-i", ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref{t and z}/i32 => Th.init(v: x, w: t, u: z).pick(z)\n", Unproven + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref{t and z}/i32 => Th.init(v: x, w: t, u: z).pick(z)" },
        { "chm-v", ChainOfThree + "func f(x: ref/i32, z: ref/i32) -> ref{x and z}/i32 => Th.init(v: x, o: .None, u: z).pick(z)\n", string.Empty },
        { "chm-i", ChainOfThree + "func f(x: ref/i32, z: ref/i32) -> ref{z}/i32 => Th.init(v: x, o: .None, u: z).pick(z)\n", Unproven + "func f(x: ref/i32, z: ref/i32) -> ref{z}/i32 => Th.init(v: x, o: .None, u: z).pick(z)" },
        { "ctown-v", "struct Ct {origin a, origin b}\n    public let z: (ref{a}/i32, ref{b}/i32)\n    public struct In {origin c}\n        b outlives c\n        public let w: ref{b}/i32\n        public let u: ref{c}/i32\n        public init(w: ref{b}/i32, u: ref{c}/i32)\n            self.w = w\n            self.u = u\n        public func n(self: ref/Self) -> i32 => 0\nfunc f(t: ref/i32, z: ref/i32) -> i32 => Ct.In.init(w: t, u: z).n()\n", string.Empty },
        { "bs-v", "open struct Ba {origin a, origin b}\n" + RelHeader + "struct De {origin d, origin e}: Ba{a: d, b: e}\n    d outlives e\n    public init(v: ref{d}/i32, w: ref{e}/i32): base(v: v, w: w) => ()\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    let o = De.init(v: x, w: t)\n    return 0\n", string.Empty },

        // A slot's value is judged where it goes: a fixed invariant slot, a pair's layer, a Loan.
        { "iwfix-v", InvariantSlot + "func f {origin k} (x: ref/i32, w: uniq/ref{k}/i32)\n    x outlives k\n    let r = Iv.init(v: x, w: w@move)\n", string.Empty },
        { "iwfix-i", InvariantSlot + "func f(x: ref/i32, w: uniq/ref/i32)\n    let r = Iv.init(v: x, w: w@move)\n", "UnprovenConstraint_Kd: let r = Iv.init(v: x, w: w@move)" },
        { "prgen-v", PairLayer + "func f<s/T> {origin k} (v: s{k}/T, t: ref/i32) -> ref{k and t}/i32\n    s is ref or uniq\n    return Pr.init(v: v@move, w: t).pick(t)\n", string.Empty },
        { "prgen-i", PairLayer + "func f<s/T> {origin k} (v: s{k}/T, t: ref/i32) -> ref{t}/i32\n    s is ref or uniq\n    return Pr.init(v: v@move, w: t).pick(t)\n", Unproven + "return Pr.init(v: v@move, w: t).pick(t)" },
        { "loanloc-v", HoldsFirst + "func f(t: ref/i32) -> i32\n    var n: i32 = 1\n    let w = Sw.init(v: n@ref, w: t).w\n    let k = w@follow\n    n = 5\n    return k\n", string.Empty },
        { "loanloc-i", HoldsFirst + "func f(t: ref/i32) -> i32\n    var n: i32 = 1\n    let w = Sw.init(v: n@ref, w: t).w\n    n = 5\n    return w@follow\n", "ComparisonLoanConflict_Kd: n = 5" },

        // A raw Borrow has no bound, so its clause always holds, but what enters at `a` leaves at `b`: the chain x -> a -> b -> t is the
        // result's (each -i accepted before; ancl and relopt with PLAN G1997's source of a raw Borrow). The holder alone stays valid; a held
        // one is refused at the result.
        { "anct-i", Rel + RawBorrow.Replace("«o»", string.Empty) + "        var b1 = t\n        return Rel.init(v: u@follow@ref, w: b1).conv(x)\n", Unproven + "return Rel.init(v: u@follow@ref, w: b1).conv(x)" },
        { "anct-v", Rel + RawBorrow.Replace("«o»", "    x outlives t\n") + "        var b1 = t\n        return Rel.init(v: u@follow@ref, w: b1).conv(x)\n", string.Empty },
        { "ancb-i", Rel + RawBorrow.Replace("«o»", string.Empty) + "        var b1 = t\n        let r = Rel.init(v: u@follow@ref, w: b1)\n        return r.conv(x)\n", Unproven + "return r.conv(x)" },

        // The slots of the receiver's Type are regions of the method call (15.6.4 step 1; refused until PLAN G834), so x leaves in the call's result alone, as from
        // the same call of a free function (LocalRegionInferenceTest, conv-free-v): ancb returns another value, and ancl-i, relopt-i and ancclo-in-i are refused
        // where that result is used, not at the construction.
        { "ancb", Rel + RawBorrow.Replace("«o»", string.Empty) + "        var b1 = t\n        let r = Rel.init(v: u@follow@ref, w: b1)\n        let z = r.conv(x)\n        return b1\n", string.Empty },
        { "ancl-i", Rel + RawBorrow.Replace("«o»", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        return r.conv(x)\n", Unproven + "return r.conv(x)" },
        { "relopt-i", Rel + RawBorrow.Replace("«o»", string.Empty) + "        let o = Option.Some(Rel.init(v: u@follow@ref, w: t))\n        match o\n            .Some(let r) => return r.conv(x)\n            .None => return t\n", Unproven + ".Some(let r) => return r.conv(x)" },

        // Kept: a slot that the expected result or a written Type fixes, and one beside a slot that no argument gives.
        { "wi-v", InvariantSlot + "func f(x: ref/i32, k: ref/i32) -> Iv{a: x, b: k, c: k}\n    x outlives k\n    return Iv.init(v: x)\n", string.Empty },
        { "gbt-i", EqlType + Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let o: (Rel{b: origin s}, Option<Eql{a: s, b: t}>) = (Rel.init(v: x, w: t), .None)\n    return 0\n", Unproven + "let o: (Rel{b: origin s}, Option<Eql{a: s, b: t}>) = (Rel.init(v: x, w: t), .None)" }, // The relation over the `let`'s region is the construction's row (R7-M318).
        { "noneret-v", Waiting + "func f(t: ref/i32) -> ref{t}/i32\n    let o = Wa.init(v: .None, w: t)\n    return o.w\n", string.Empty },
        { "nonecp-v", Waiting + "func f(t: ref/i32) -> i32\n    let o = Wa.init(v: .None, w: t)\n    let c = func [o] () -> ref{t}/i32 => o.w\n    return c()@follow\n", string.Empty },

        // A longer end that the premises prove is no operand (SPEC 15.2.2): `b` stays `t` for an identity, the owner's own Constraint's, a
        // later call's and a conditional conformance's. `asraw-v`: a raw Borrow's region has no candidate and gives `b` nothing (SPEC 15.3.6;
        // the owner's O-1106 no. 2), so `b` is `t` there too (unproven before, DECISIONS R7-M321).
        { "asret-v", Rel + "func f(x: ref/i32, t: ref/i32) -> ref{t}/i32\n    x outlives t\n    var r = Rel.init(v: x, w: t)\n    return r.w\n", string.Empty },
        { "as-v", Identity + "func f(x: ref/i32, t: ref/i32) -> i32\n    x outlives t\n    let r = As.init(v: x, w: t, c: Cur.init(item: t))\n    return r.w@follow\n", string.Empty },
        { "aswf-v", Identity + "func f {origin t} (z: ref{t}/ref/i32, y: ref{t}/i32) -> i32\n    let r = As.init(v: z@follow, w: y, c: Cur.init(item: y))\n    return r.w@follow\n", string.Empty },
        { "asfn-v", Rel + Sourced + "func pair<T is Source>(r: Rel, c: T) -> i32\n    T.(Source).Item is ref{r.b}/i32\n    return 0\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    x outlives t\n    return pair(Rel.init(v: x, w: t), Cur.init(item: t))\n", string.Empty },
        { "when-v", Rel + "contract Shown\nstruct Cur<T> {origin at}\n    Self is Shown when T is ref{at}/i32\n    public let item: T\n    public let o: ref{at}/i32\n    public init(item: T, o: ref{at}/i32)\n        self.item = item@move\n        self.o = o\nfunc show<S is Shown>(s: S) -> i32\n    return 0\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    x outlives t\n    let r = Rel.init(v: x, w: t)\n    return show(Cur.init(item: r.w, o: t))\n", string.Empty },
        { "asraw-v", Identity + "func f(t: ref/i32, p: raw/i32) -> i32\n    unsafe\n        let q = (*p)@ref\n        let r = As.init(v: q, w: t, c: Cur.init(item: t))\n        return r.w@follow\n", string.Empty },

        // A Closure that carries the value: what entered a `var` of the Type at `a` does not leave at `b` (clo, clow; PLAN G1995 judges the
        // holder). A raw Borrow's region has no candidate and gives `b` nothing (SPEC 15.3.6), so `b` is `t` and the written result holds
        // (ancclo-v, unproven before), while x, given at `a`, does not leave at `t` (ancclo-conv-i, ancclo-in-i). A call's that no input gives
        // is no bound in the construction's other slot (SPEC 15.3.6's exclusion, PLAN G2267; unproven before), so `b` is `t` and constclo's
        // result holds.
        { "clo-i", Rel.Replace("public let v", "public var v") + "func mix(r: Rel) -> ref{r.b}/i32 => r.v\nfunc f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref{t and x}/i32\n    var r = Rel.init(v: x, w: t)\n    r.v = z\n    let c = func [r] () => mix(r)\n    return c()\n", Unproven + "return c()" },
        { "clow-i", Rel.Replace("public let v", "public var v") + "func mix(r: Rel) -> ref{r.b}/i32 => r.v\nfunc f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref{t and x}/i32\n    var r = Rel.init(v: x, w: t)\n    r.v = z\n    let c = func [r] () -> ref{t and x}/i32 => mix(r)\n    return c()\n", Unproven + "let c = func [r] () -> ref{t and x}/i32 => mix(r)" },
        { "ancclo-v", Rel + Low + RawBorrow.Replace("«o»", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        let c = func [r] () -> ref{t}/i32 => low(r)\n        return c()\n", string.Empty },
        { "ancclo-conv-i", Rel + Low + RawBorrow.Replace("«o»", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        let c = func [r, x] () -> ref{t}/i32 => r.conv(x)\n        return c()\n", Unproven + "let c = func [r, x] () -> ref{t}/i32 => r.conv(x)" },
        { "ancclo-in-i", Rel + Low + RawBorrow.Replace("«o»", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        let z = r.conv(x)\n        let c = func [z] () -> ref{t}/i32 => z\n        return c()\n", Unproven + "let c = func [z] () -> ref{t}/i32 => z" },
        { "constclo", Rel + Low + "func mkc {origin s} () -> ref{s}/i32 => $abort(\"n\")\nfunc f(t: ref/i32) -> ref{t}/i32\n    let r = Rel.init(v: mkc(), w: t)\n    let c = func [r] () -> ref{t}/i32 => low(r)\n    return c()\n", string.Empty },

        // G2143: an input's well-formedness bounds the slot too, through another slot (two), a default (def), an Array layer (arr), and a nested read (n-ret); the longer read is judged where it reads. Kept: an invariant slot, whose
        // premise is judged at the call (inv3), also valued by a `var`'s region (rf-invl), a slot that no argument gives (n-reg), and the
        // constructor's own Origin, no bound (rf-own).
        { "nz-ctor-low-v", Gn + Taker + "    let g = Gn<Bx{o}>.init(p, .None)\n" + AtO, string.Empty },
        { "nz-ctor-i", Gn + Taker + "    let g = Gn<Bx{o}>.init(p, .None)\n" + AtE, Unproven + "let w: ref{p}/i32 = t" },
        { "two-v", "struct Gs {origin q, origin r}\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, z: ref{r}/i32, y: Option<ref{q}/ref{r}/i32>) => self.x = x\n" + Taker + "    let g = Gs.init(p, o, .None)\n" + AtO, string.Empty },
        { "two-i", "struct Gs {origin q, origin r}\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, z: ref{r}/i32, y: Option<ref{q}/ref{r}/i32>) => self.x = x\n" + Taker + "    let g = Gs.init(p, o, .None)\n" + AtE, Unproven + "let w: ref{p}/i32 = t" },
        { "def-v", Bx + "struct Gf<U> {origin q}\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, y: Option<ref{q}/U> = .None) => self.x = x\n" + Taker + "    let g = Gf<Bx{o}>.init(p)\n" + AtO, string.Empty },
        { "def-i", Bx + "struct Gf<U> {origin q}\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, y: Option<ref{q}/U> = .None) => self.x = x\n" + Taker + "    let g = Gf<Bx{o}>.init(p)\n" + AtE, Unproven + "let w: ref{p}/i32 = t" },
        { "arr-v", Bx + "struct Ga<U> {origin q}\n    public let x: ref{q}/i32\n    public init(x: ref{q}/i32, y: Array<ref{q}/U>) => self.x = x\n" + Taker + "    let g = Ga<Bx{o}>.init(p, [])\n" + AtO, string.Empty },

        // A premise of one Semantics case bounds the slot in that case alone (SPEC 8.15.2): at an owner s2 it is `e`, which `o` does not outlive (own).
        { "aptc-own-i", PairTarget + AtO, Unproven + "let u: ref{t}/i32 = o" },
        { "aptc-i", PairTarget + AtE, Unproven + "let w: ref{p}/i32 = t" },
        { "n-ret-v", Gn + "func k(p: ref/i32, o: ref/i32) -> ref{p and o}/i32\n    return Gn<Bx{o}>.init(p, .None).x\n", string.Empty },
        { "inv3-v", InvariantInput.Replace("«o»", "    o outlives e\n"), string.Empty },
        { "inv3-i", InvariantInput.Replace("«o»", string.Empty), Unproven + "let g = Gu<Bx{o}>.init(p@move, .None)" },
        { "n-reg-v", Bx + "struct Gr<U> {origin q}\n    public let y: Option<ref{q}/U>\n    public init(y: Option<ref{q}/U>) => self.y = y\n" + Taker + "    let g = Gr<Bx{o}>.init(.None)\n    let h: Option<ref{o}/Bx{o}> = g.y\n    return 0\n", string.Empty },
        { "rf-invl-v", Gu + "func k(o: ref/i32) -> i32\n    var r: ref/i32 = o\n    let g = Gu<Bx{o}>.init(r@uniq, .None)\n    return 0\n", string.Empty },
        { "rf-ownn-v", OwnOrigin.Replace("«d»", string.Empty) + OwnTaker + "    let u: ref{e}/i32 = g.x\n    return 0\n", string.Empty },
        { "rf-ownd-v", OwnOrigin.Replace("«d»", " = .None") + "func k(p: ref/i32) -> i32\n    let g = Gp.init(p)\n    let u: ref{p}/i32 = g.x\n    return 0\n", string.Empty },
        { "rf-ownn-i", OwnOrigin.Replace("«d»", string.Empty) + OwnTaker + "    let u: ref{o}/i32 = g.x\n    return 0\n", Unproven + "let u: ref{o}/i32 = g.x" },

        // G2143: the same with the Type argument inferred, in its every form (rf-inf; dir: T is the meet of two arguments'; cls: through a
        // clause; two Type parameters; tupd: from a Tuple literal; wait: beside a waiting Case and an anonymous function; owno: beside the
        // constructor's own Origin; pair: a Semantics pair's; nest: a construction's Type), read at `(e and b)`. At `e` it needs `b outlives e`.
        { "rf-inf-v", Gi + Taker + "    let g = Gi.init(p, Bx.init(o), .None)\n" + AtO, string.Empty },
        { "rf-inf-i", Gi + Taker + "    let g = Gi.init(p, Bx.init(o), .None)\n" + AtE, Unproven + "let w: ref{p}/i32 = t" },
        { "rf-infx-v", Gi + Taker + "    let g: Gi<Bx{o}> = Gi.init(p, Bx.init(o), .None)\n" + AtO, string.Empty },
        { "inf-dir-v", "struct D<T> {origin x}\n    public let p: ref{x}/i32\n    public init(g: ref{x}/T, v: T, p: ref{x}/i32) => self.p = p\nfunc k {origin e} (hh: ref{e}/ref{e}/i32, o: ref/i32, p: ref{e}/i32) -> ref{e and o}/i32\n    return D.init(hh, o, p).p\n", string.Empty },
        { "inf-dir-i", "struct D<T> {origin x}\n    public let p: ref{x}/i32\n    public init(g: ref{x}/T, v: T, p: ref{x}/i32) => self.p = p\nfunc k {origin e} (hh: ref{e}/ref{e}/i32, o: ref/i32, p: ref{e}/i32) -> ref{e}/i32\n    return D.init(hh, o, p).p\n", Unproven + "return D.init(hh, o, p).p" },
        { "inf-cls-v", "struct C<T> {origin a, origin x}\n    a outlives x\n    public let p: ref{x}/i32\n    public init(g: ref{a}/T, v: T, p: ref{x}/i32) => self.p = p\nfunc k {origin e} (hh: ref{e}/ref{e}/i32, o: ref/i32, p: ref{e}/i32) -> ref{e and o}/i32\n    return C.init(hh, o, p).p\n", string.Empty },
        { "inf-two-v", "struct W<T, U> {origin x}\n    public let p: ref{x}/i32\n    public init(f: ref{x}/((T) -> i32), g: ref{x}/U, v: T, u: U, p: ref{x}/i32) => self.p = p\nfunc k {origin e} (h: ref{e}/((ref/i32) -> i32), hh: ref{e}/ref{e}/i32, o: ref/i32, q: ref/i32, p: ref{e}/i32) -> ref{e and o and q}/i32\n    return W.init(h, hh, o, q, p).p\n", string.Empty },
        { "inf-tupd-v", "struct D<T> {origin x}\n    public let p: ref{x}/i32\n    public init(g: ref{x}/T, v: T, p: ref{x}/i32) => self.p = p\nfunc k {origin e} (hh: ref{e}/(ref{e}/i32, i32), o: ref/i32, p: ref{e}/i32) -> ref{e and o}/i32\n    return D.init(hh, (o, 1), p).p\n", string.Empty },
        { "inf-wait-v", "struct Wt<T> {origin x}\n    public let p: ref{x}/i32\n    public init(f: ref{x}/((T) -> i32), v: T, n: Option<ref{x}/T>, c: (ref{x}/T) -> i32, p: ref{x}/i32) => self.p = p\nfunc k {origin e} (h: ref{e}/((ref/i32) -> i32), o: ref/i32, p: ref{e}/i32) -> ref{e and o}/i32\n    return Wt.init(h, o, .None, func [] (z) => 0, p).p\n", string.Empty },
        { "inf-owno-v", "struct Ow<T> {origin x}\n    public let p: ref{x}/i32\n    public init(g: ref{x}/T, v: T, y: Option<ref{x}/ref/i32>, p: ref{x}/i32) => self.p = p\nfunc k {origin e} (hh: ref{e}/ref{e}/i32, o: ref/i32, p: ref{e}/i32, w: Option<ref{e}/ref/i32>) -> ref{e and o}/i32\n    return Ow.init(hh, o, w, p).p\n", string.Empty },
        { "inf-pair-v", "struct Pr<s/T> {origin x}\n    s is ref\n    public let p: ref{x}/i32\n    public init(g: ref{x}/(s/T), v: s/T, p: ref{x}/i32) => self.p = p\nfunc k {origin e} (hh: ref{e}/ref{e}/i32, o: ref/i32, p: ref{e}/i32) -> ref{e and o}/i32\n    return Pr.init(hh, o, p).p\n", string.Empty },
        { "inf-nest-v", "struct Ne<T> {origin x}\n    public let p: ref{x}/i32\n    public init(v: T, n: Option<ref{x}/T>, p: ref{x}/i32) => self.p = p\nfunc k(o: ref/i32, p: ref/i32) -> ref{p and o}/i32\n    return Ne.init(Ne.init(o, .None, p), .None, p).p\n", string.Empty },
        { "inf-invl-v", "struct Iv<T> {origin x, origin w}\n    x outlives w\n    public let q: uniq{w}/ref{x}/i32\n    public init(q: uniq{w}/ref{x}/i32, v: T, n: Option<ref{x}/T>) => self.q = q@move\nfunc k(o: ref/i32) -> i32\n    var r: ref/i32 = o\n    let g = Iv.init(r@uniq, o, .None)\n    return 0\n", string.Empty },

        // G2143: the owner's own body, where T names its own Origin: the new x is z alone (own, as the Type of a deeper layer too: refl), or met
        // with the caller's x or y by a premise over T (prem, premt, the first through the same name); beside a clause (clau), through an
        // inherited slot (inh); the Type argument inferred or written (-e). An argument's temporary at a slot that the trial alone forms
        // stays within the call's region (tmpp).
        { "own-v", Own + "q}/i32\n        return S.init(self.p, q).p\n", string.Empty },
        { "own-e-v", Own + "q}/i32\n        return S<ref{x}/i32>.init(self.p, q).p\n", string.Empty },
        { "own-i", Own + "x}/i32\n        return S.init(self.p, q).p\n", Unproven + "return S.init(self.p, q).p" },
        { "own-e-i", Own + "x}/i32\n        return S<ref{x}/i32>.init(self.p, q).p\n", Unproven + "return S<ref{x}/i32>.init(self.p, q).p" },
        { "own-refl-e-v", Own + "q}/i32\n        return S<ref{x}/ref{x}/i32>.init(r, q).p\n", string.Empty },
        { "own-prem-e-v", OwnTwo.Replace("«c»", string.Empty).Replace("«s»", "x") + "x and a}/i32\n        return S<ref{x}/i32>.init(.None, self.p, a, b).p\n", string.Empty },
        { "own-prem-e-i", OwnTwo.Replace("«c»", string.Empty).Replace("«s»", "x") + "a}/i32\n        return S<ref{x}/i32>.init(.None, self.p, a, b).p\n", Unproven + "return S<ref{x}/i32>.init(.None, self.p, a, b).p" },
        { "own-premt-v", OwnTwo.Replace("«c»", string.Empty).Replace("«s»", "x") + "y and a}/i32\n        return S.init(.None, self.q, a, b).p\n", string.Empty },
        { "own-premt-i", OwnTwo.Replace("«c»", string.Empty).Replace("«s»", "x") + "a}/i32\n        return S.init(.None, self.q, a, b).p\n", Unproven + "return S.init(.None, self.q, a, b).p" },
        { "own-clau-v", OwnTwo.Replace("«c»", "    x outlives y\n").Replace("«s»", "x") + "y and b and a}/i32\n        return S.init(.None, self.q, a, b).q\n", string.Empty },
        { "own-inh-v", OwnBase + "        return D.init(self.p, q).p\n", string.Empty },
        { "own-inh-e-v", OwnBase + "        return D<ref{x}/i32>.init(self.p, q).p\n", string.Empty },
        { "tmpp-v", PairSlot + "    keep(S.init(n, 3))\n", string.Empty },
        { "tmpp-if-v", PairSlot + "    keep(S.init(n, (if c => 1 + 2 else => 3)))\n", string.Empty },

        // G2143, SPEC 10.5.4, 10.8.1: F given by a waiting callable is solved where that part is completed, and what F holds bounds x as an
        // explicit Type argument does: an anonymous function, a generic function and an overload set (each a check fault before), through a
        // clause, a held Function Type's input and result, beside another slot, a Case part that shortens a Closure's context, in the
        // owner's own body; a typed giver beside a completed `.None` as a guard. An Origin that only a later slot shortened is a relation of
        // the argument's fit.
        { "late-cap-v", LateSlot.Replace("«n»", "ref{x}/F") + LateTaker + "p and o}/i32" + LateUse, string.Empty },
        { "late-cap-i", LateSlot.Replace("«n»", "ref{x}/F") + LateTaker + "p}/i32" + LateUse, Unproven + "return S.init(func [o] (v: i32) => v + o@follow, p).p" },
        { "late-cls-v", LateClause + LateTaker + "p and o}/i32" + LateUse, string.Empty },
        { "late-cls-i", LateClause + LateTaker + "p}/i32" + LateUse, Unproven + "return S.init(func [o] (v: i32) => v + o@follow, p).p" },
        { "late-fn-v", LateSlot.Replace("«n»", "ref{x}/((F) -> i32)") + LateTaker + "p and o}/i32" + LateUse, string.Empty },
        { "late-fn-i", LateSlot.Replace("«n»", "ref{x}/((F) -> i32)") + LateTaker + "p}/i32" + LateUse, Unproven + "return S.init(func [o] (v: i32) => v + o@follow, p).p" },
        { "late-gfnw-v", LateCallable + LateTaker + "p}/i32\n    return S.init(idg, p).p\n", string.Empty },
        { "late-gfnw-i", LateCallable + LateTaker + "o}/i32\n    return S.init(idg, p).p\n", Unproven + "return S.init(idg, p).p" },
        { "late-ovl-v", LateCallable + LateTaker + "p}/i32\n    return S.init(ov, p).p\n", string.Empty },
        { "late-ovl-i", LateCallable + LateTaker + "o}/i32\n    return S.init(ov, p).p\n", Unproven + "return S.init(ov, p).p" },
        { "late-res-v", LateResult + "p and o}/i32\n    return S.init(o, func [p] (v: i32) => v + p@follow, p).q\n", string.Empty },
        { "late-res-i", LateResult + "p}/i32\n    return S.init(o, func [p] (v: i32) => v + p@follow, p).q\n", Unproven + "return S.init(o, func [p] (v: i32) => v + p@follow, p).q" },
        { "late-bes-v", "struct S<T, F> {origin x}\n    public let p: ref{x}/i32\n    public init(v: T, f: F, p: ref{x}/i32, n: Option<ref{x}/T> = .None) => self.p = p\n" + LateTaker + "p and c}/i32\n    return S.init(c, func [o] (v: i32) => v + o@follow, p).p\n", string.Empty },
        { "late-bes-i", "struct S<T, F> {origin x}\n    public let p: ref{x}/i32\n    public init(v: T, f: F, p: ref{x}/i32, n: Option<ref{x}/T> = .None) => self.p = p\n" + LateTaker + "p}/i32\n    return S.init(c, func [o] (v: i32) => v + o@follow, p).p\n", Unproven + "return S.init(c, func [o] (v: i32) => v + o@follow, p).p" },
        { "late-ctx-v", "struct S<F> {origin x}\n    public let p: ref{x}/i32\n    public init(f: F, g: Option<ref{x}/i32>, p: ref{x}/i32, n: Option<ref{x}/F> = .None) => self.p = p\n" + LateTaker + "p and o}/i32\n    return S.init(func [o] (v: i32) => v + o@follow, .Some(p), p).p\n", string.Empty },
        { "late-ctx-i", "struct S<F> {origin x}\n    public let p: ref{x}/i32\n    public init(f: F, g: Option<ref{x}/i32>, p: ref{x}/i32, n: Option<ref{x}/F> = .None) => self.p = p\n" + LateTaker + "p}/i32\n    return S.init(func [o] (v: i32) => v + o@follow, .Some(p), p).p\n", Unproven + "return S.init(func [o] (v: i32) => v + o@follow, .Some(p), p).p" },
        { "late-own-v", LateSlot.Replace("«n»", "ref{x}/F") + LateOwn.Replace("«r»", "x and w"), string.Empty },
        { "late-own-i", LateSlot.Replace("«n»", "ref{x}/F") + LateOwn.Replace("«r»", "w"), Unproven + "return S.init(func [c] (v: i32) => v + c@follow, w).p" },
        { "late-val-v", LateClause.Replace("p: ref{x}/i32, g: Option<ref{a}/F> = .None", "g: Option<ref{a}/F>, p: ref{x}/i32") + LateTaker + "p and o}/i32\n    return S.init(o, .None, p).p\n", string.Empty },
        { "late-val-i", LateClause.Replace("p: ref{x}/i32, g: Option<ref{a}/F> = .None", "g: Option<ref{a}/F>, p: ref{x}/i32") + LateTaker + "p}/i32\n    return S.init(o, .None, p).p\n", Unproven + "return S.init(o, .None, p).p" },

        // The same without a premise over F, each a check fault before: typed or not, capturing, in parentheses, in a Tuple, a generic
        // function, as an argument, beside another slot, a pair and a held `.None`, in the owner's own body, without a clause and without
        // any use of x.
        { "keeps-inf-v", KeepsCallable.Replace("«t»", "F").Replace("«v»", "f") + KeepsOne.Replace("«f»", "func (v) => v"), string.Empty },
        { "keeps-typ-v", KeepsCallable.Replace("«t»", "F").Replace("«v»", "f") + KeepsOne.Replace("«f»", "func (v: i32) => v"), string.Empty },
        { "keeps-cap-v", KeepsCallable.Replace("«t»", "F").Replace("«v»", "f") + KeepsOne.Replace("«f»", "func [p] (v) => v + p@follow"), string.Empty },
        { "keeps-par-v", KeepsCallable.Replace("«t»", "F").Replace("«v»", "f") + KeepsOne.Replace("«f»", "(func (v) => v)"), string.Empty },
        { "keeps-gfn-v", "func idf<T>(v: T) -> T => v@move\n" + KeepsCallable.Replace("«t»", "F").Replace("«v»", "f") + KeepsOne.Replace("«f»", "idf"), string.Empty },
        { "keeps-tup-v", KeepsCallable.Replace("«t»", "(F, i32)").Replace("«v»", "f.0") + KeepsOne.Replace("«f»", "(func (v: i32) => v, 1)"), string.Empty },
        { "keeps-arg-v", KeepsCallable.Replace("«t»", "F").Replace("«v»", "f") + "func rd<F is Callable<(i32) -> i32>>(g: ref/Sf<F>) -> i32\n    return (g.f)(7)\nfunc k(p: ref/i32) -> i32 => rd(Sf.init(func (v) => v, p))\n", string.Empty },
        { "keeps-two-v", "struct St<T is Copy, F is Callable<(T) -> T>> {origin x}\n    public let f: F\n    public let v: T\n    public init(v: T, f: F, p: ref{x}/i32)\n        self.f = f@move\n        self.v = v\nfunc k(p: ref/i32) -> i32\n    let g = St.init(7, func (v: i32) => v, p)\n    return (g.f)(g.v)\n", string.Empty },
        { "keeps-pair-v", KeepsPair.Replace("«f»", "func (v) => v"), string.Empty },
        { "keeps-pairc-v", KeepsPair.Replace("«f»", "func [p] (v) => v + p@follow"), string.Empty },
        { "keeps-own-v", KeepsCallable.Replace("«t»", "F").Replace("«v»", "f") + "    public func mk(self: ref/Self, w: ref/i32) -> i32\n        let g = Sf.init(func (v: i32) => v, w)\n        return (g.f)(7)\n", string.Empty },
        { "keeps-bare-v", "struct Sf<F> {origin x}\n    public let f: F\n    public init(f: F, p: ref{x}/i32) => self.f = f@move\n" + KeepsOne.Replace("«f»", "func (v: i32) => v"), string.Empty },
        { "keeps-none-v", "struct M<F> {origin x}\n    public init(f: F) => ()\nfunc k() -> i32\n    let g = M.init(func (v: i32) => v)\n    return 0\n", string.Empty },
        { "keeps-min-v", "struct M<F> {origin x}\n    public init(f: F, p: ref{x}/i32) => ()\nfunc k() -> i32\n    let n: i32 = 1\n    let g = M.init(func (v: i32) => v, n@ref)\n    return 0\n", string.Empty },

        // G2271: in the constructor's own body, a Type argument's value is the caller's, also where it is the constructor's own Origin b;
        // the Type argument inferred or written (-e).
        { "ctor-own-v", OwnConstructor.Replace("«r»", "x and o").Replace("«c»", "S"), string.Empty },
        { "ctor-own-i", OwnConstructor.Replace("«r»", "x").Replace("«c»", "S"), Unproven + "let r: ref{x}/i32 = S.init(o, .None, p, o, 0).p" },
        { "ctor-own-e-v", OwnConstructor.Replace("«r»", "x and o").Replace("«c»", "S<ref{o}/i32>"), string.Empty },
        { "ctor-own-e-i", OwnConstructor.Replace("«r»", "x").Replace("«c»", "S<ref{o}/i32>"), Unproven + "let r: ref{x}/i32 = S<ref{o}/i32>.init(o, .None, p, o, 0).p" },

        // G269 (C): a waiting `.None` whose parameter holds T below a layer, through a Function Type's input and result, an Array, a Tuple,
        // a `let`, a static function and a base's Type: at w each was accepted once the Type argument read as the caller's (held dead on
        // native), until a call proves what a held Function Type stores. cp-con: an Origin that a later slot shortened, at the completion's
        // context; a Function value fitted at a written required input whose result names a Type parameter bounds the construction's Origins
        // by rows of the body (CollectFitBounds; the located limit until Q-1589, PLAN G2388).
        { "held-in-v", HeldOwn.Replace("«h»", HeldInput).Replace("«r»", "x and w") + HeldUse, string.Empty },
        { "held-in-i", HeldOwn.Replace("«h»", HeldInput).Replace("«r»", "w") + HeldUse, Unproven + "return Ph<ref{x}/i32>.init(self.p, .None, w).q" },
        { "held-res-v", HeldOwn.Replace("«h»", "Option<ref{x}/(() -> s/T)>").Replace("«r»", "x and w") + HeldUse, string.Empty },
        { "held-res-i", HeldOwn.Replace("«h»", "Option<ref{x}/(() -> s/T)>").Replace("«r»", "w") + HeldUse, Unproven + "return Ph<ref{x}/i32>.init(self.p, .None, w).q" },
        { "held-arr-v", HeldOwn.Replace("«h»", "Array<ref{x}/((s/T) -> i32)>").Replace("«r»", "x and w") + "        return Ph<ref{x}/i32>.init(self.p, [], w).q\n", string.Empty },
        { "held-arr-i", HeldOwn.Replace("«h»", "Array<ref{x}/((s/T) -> i32)>").Replace("«r»", "w") + "        return Ph<ref{x}/i32>.init(self.p, [], w).q\n", Unproven + "return Ph<ref{x}/i32>.init(self.p, [], w).q" },
        { "held-tup-v", HeldOwn.Replace("«h»", "Option<(ref{x}/((s/T) -> i32), i32)>").Replace("«r»", "x and w") + HeldUse, string.Empty },
        { "held-tup-i", HeldOwn.Replace("«h»", "Option<(ref{x}/((s/T) -> i32), i32)>").Replace("«r»", "w") + HeldUse, Unproven + "return Ph<ref{x}/i32>.init(self.p, .None, w).q" },
        { "held-let-v", HeldOwn.Replace("«h»", HeldInput).Replace("«r»", "x and w") + "        let t = Ph<ref{x}/i32>.init(self.p, .None, w)\n        return t.q\n", string.Empty },
        { "held-let-i", HeldOwn.Replace("«h»", HeldInput).Replace("«r»", "w") + "        let t = Ph<ref{x}/i32>.init(self.p, .None, w)\n        return t.q\n", Unproven + "return t.q" },
        { "held-stat-v", HeldOwn.Replace("«h»", HeldInput).Replace("mk(self: ref/Self", "mks(a: ref{x}/i32").Replace("«r»", "x and w") + "        return Ph<ref{x}/i32>.init(a, .None, w).q\n", string.Empty },
        { "held-stat-i", HeldOwn.Replace("«h»", HeldInput).Replace("mk(self: ref/Self", "mks(a: ref{x}/i32").Replace("«r»", "w") + "        return Ph<ref{x}/i32>.init(a, .None, w).q\n", Unproven + "return Ph<ref{x}/i32>.init(a, .None, w).q" },
        { "held-base-v", HeldBase.Replace("«r»", "x and w"), string.Empty },
        { "held-base-i", HeldBase.Replace("«r»", "w"), Unproven + "return D<ref{x}/i32>.init(self.p, .None, w).q" },
        { "cp-con-v", "struct Cn<s/T> {origin x, origin w}\n    s is ref\n    public let q: s{w}/T\n    public let p: ref{x}/i32\n    public init(f: (s{x}/T) -> s{w}/T, v: s/T, n: Option<ref{x}/(s/T)>, p: ref{x}/i32)\n        self.q = f(v@move)\n        self.p = p\nfunc k {origin e} (hh: ref{e}/ref{e}/i32, p: ref{e}/i32, ge: (ref{e}/i32) -> ref{e}/i32, o: ref/i32) -> ref{e}/i32\n    o outlives e\n    let reg = Cn.init(ge@move, o, .None, p)\n    return reg.q\n", string.Empty },
        { "cp-con-i", "struct Cn<s/T> {origin x, origin w}\n    s is ref\n    public let q: s{w}/T\n    public let p: ref{x}/i32\n    public init(f: (s{x}/T) -> s{w}/T, v: s/T, n: Option<ref{x}/(s/T)>, p: ref{x}/i32)\n        self.q = f(v@move)\n        self.p = p\nfunc k {origin e} (hh: ref{e}/ref{e}/i32, p: ref{e}/i32, ge: (ref{e}/i32) -> ref{e}/i32, o: ref/i32) -> ref{e}/i32\n    let reg = Cn.init(ge@move, o, .None, p)\n    return reg.q\n", Unproven + "let reg = Cn.init(ge@move, o, .None, p)" },

        // The same shortening of a callable's context at a common Function Type: the call erases the argument at the construction's final
        // Type, whatever its spelling, in parentheses too, where it was accepted and read a dead value on native. The construction's slot is open while
        // its arguments are completed, so a header that takes it fits wherever the slot ends (bar, par, pat: refused until G2017 in the forms -m and -v).
        { "ctx-bar-m", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, func (w) => w").Replace("«r»", "p and o"), string.Empty },
        { "ctx-par-m", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, (func (w) => w)").Replace("«r»", "p and o"), string.Empty },
        { "ctx-par-i", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, (func (w) => w)").Replace("«r»", "p"), Unproven + "let s = S.init(func [o] (v: i32) => v + o@follow, (func (w) => w), p: p, r: r)" },
        { "ctx-pat-v", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, (func (w: ref/i32) -> ref/i32 => w)").Replace("«r»", "p and o"), string.Empty },
        { "ctx-pat-i", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, (func (w: ref/i32) -> ref/i32 => w)").Replace("«r»", "p"), Unproven + "let s = S.init(func [o] (v: i32) => v + o@follow, (func (w: ref/i32) -> ref/i32 => w), p: p, r: r)" },
        { "ctx-ovp-v", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, (ovi)").Replace("«r»", "p and o"), string.Empty },
        { "ctx-ovp-i", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, (ovi)").Replace("«r»", "p"), Unproven + "let s = S.init(func [o] (v: i32) => v + o@follow, (ovi), p: p, r: r)" },
        { "ctx-nest-v", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, (((ovi)))").Replace("«r»", "p and o"), string.Empty },
        { "ctx-nest-i", LateContext.Replace("«a»", "func [o] (v: i32) => v + o@follow, (((func (w) => w)))").Replace("«r»", "p"), Unproven + "let s = S.init(func [o] (v: i32) => v + o@follow, (((func (w) => w))), p: p, r: r)" },
        { "ctx-named-v", LateContext.Replace("«a»", "g: (ovi), f: func [o] (v: i32) => v + o@follow").Replace("«r»", "p and o"), string.Empty },
        { "ctx-named-i", LateContext.Replace("«a»", "g: (ovi), f: func [o] (v: i32) => v + o@follow").Replace("«r»", "p"), Unproven + "let s = S.init(g: (ovi), f: func [o] (v: i32) => v + o@follow, p: p, r: r)" },
        { "ctx-both-i", LateContext.Replace("«a»", "(func [o] (v: i32) => v + o@follow), (func (w) => w)").Replace("«r»", "p"), Unproven + "let s = S.init((func [o] (v: i32) => v + o@follow), (func (w) => w), p: p, r: r)" },
        { "ctx-do-v", LateContext.Replace("    let s", "    let c = func (w: ref/i32) -> ref/i32 => w\n    let s").Replace("«a»", "func [o] (v: i32) => v + o@follow, (do => c)").Replace("«r»", "p and o"), string.Empty }, // Erased at its source, not at the argument.
        { "ctx-do-i", LateContext.Replace("    let s", "    let c = func (w: ref/i32) -> ref/i32 => w\n    let s").Replace("«a»", "func [o] (v: i32) => v + o@follow, (do => c)").Replace("«r»", "p"), Contract + "let s = S.init(func [o] (v: i32) => v + o@follow, (do => c), p: p, r: r)" },
        // A `.None` completed at T as the first consumer gives it; the header then gives T its Origins, which the clause relates.
        // ctx-none-i's one record is the closure's: its header needs b outlives e, and T's Origins are regions of the call while its part waits (DECISIONS R7-M846),
        // so the required signature gives no such premise and no chain through a region proves one (SPEC 15.6.1, `layerFromPremises`). T without that part is
        // `Option<ref{e}/ref{b}/i32>`, and the call has the same one failure, there as T's well-formedness (15.6.4 step 3).
        { "ctx-none-v", "func eat(w: Option<ref/ref/i32>) -> i32 => 0\nstruct N<T>\n    public let n: i32\n    public init(h: Option<T>, f: (T) -> i32, g: (T) -> i32) => self.n = 1\nfunc k(x: ref/i32, o: ref/i32) -> i32\n    x outlives o\n    return N.init(.None, eat, func [] (w: Option<ref{o}/ref{x}/i32>) -> i32 => 0).n\n", string.Empty },
        { "ctx-none-i", "func eat(w: Option<ref/ref/i32>) -> i32 => 0\nstruct N<T>\n    public let n: i32\n    public init(h: Option<T>, f: (T) -> i32, g: (T) -> i32) => self.n = 1\nfunc k(x: ref/i32, o: ref/i32) -> i32\n    return N.init(.None, eat, func [] (w: Option<ref{o}/ref{x}/i32>) -> i32 => 0).n\n", Contract + "return N.init(.None, eat, func [] (w: Option<ref{o}/ref{x}/i32>) -> i32 => 0).n" },

        // A premise that only some Semantics cases state is no operand where those cases prove it (`s/T`'s own Origin outlives a and b, by f's
        // inputs), the Type argument written (pwr) or inferred (pin). `reg-i`: a call of a common Function value, whose body is not visible,
        // may hand out x's Borrow (SPEC 15.6.4), whatever regions the holder's two slots without a candidate have; `reg-lit-v`: a Closure
        // that gives nothing hands out none, although the constructor's clause makes the two slots one region for its body (SPEC 15.3.6, 15.6.4; the owner's O-1137 (A), O-1429).
        { "pwr-v", "struct Two<T> {origin a, origin b}\n    public var x: ref{a}/T\n    public var y: ref{b}/T\n    public init(x: ref{a}/T, y: ref{b}/T)\n        self.x = x\n        self.y = y\nfunc f<s/T>(p: ref/(s/T), q: ref/(s/T)) -> ref{p}/(s/T)\n    var t = Two<s/T>.init(x: p, y: q)\n    return t.x\n", string.Empty },
        { "pin-v", "struct Two<T> {origin a, origin b}\n    public var x: ref{a}/T\n    public var y: ref{b}/T\n    public init(x: ref{a}/T, y: ref{b}/T)\n        self.x = x\n        self.y = y\nfunc f<s/T>(p: ref/(s/T), q: ref/(s/T)) -> ref{p}/(s/T)\n    var t = Two.init(x: p, y: q)\n    return t.x\n", string.Empty },
        { "reg-i", "struct S {origin a, origin b}\n    b outlives a\n    public let p: Option<ref{a}/i32>\n    public let q: Option<ref{b}/i32>\n    public let f: (ref{a}/i32) -> Option<ref{b}/i32>\n    public init(p: Option<ref{a}/i32>, q: Option<ref{b}/i32>, f: (ref{a}/i32) -> Option<ref{b}/i32>)\n        self.p = p\n        self.f = f@move\n        self.q = q\nfunc f() -> i32\n    var x: i32 = 3\n    let s: S = S.init(.None, .None, func [] (z) => .None)\n    let r = (s.f)(x@ref)\n    x = 5\n    match r\n        .Some(let e) => return e@follow\n        .None => return 0\n", "ComparisonLoanConflict_Kd: x = 5" },
        { "reg-lit-v", "struct S<T> {origin a, origin b}\n    b outlives a\n    public let p: Option<ref{a}/T>\n    public let q: Option<ref{b}/T>\n    public init(p: Option<ref{a}/T>, q: Option<ref{b}/T>)\n        self.p = p\n        self.q = q\nfunc f() -> i32\n    var x: i32 = 3\n    let s: S<i32>{a: origin wA, b: origin wB} = S.init(.None, .None)\n    let h = func [] (z: ref{wA}/i32) -> Option<ref{wB}/i32> => .None\n    let r = h(x@ref)\n    x = 5\n    match r\n        .Some(let e) => return e@follow\n        .None => return 0\n", string.Empty },

        // The Type's own clause at a local is no bound of its regions: with none, wB has no candidate and the Closure's result none of x's Borrow (15.3.6, "No candidate";
        // 15.6.5). At a call's fresh regions the same clause is one (15.6.4 step 3), beside y's Borrow, so the result may hold x's.
        { "reg-own-v", "struct S<T> {origin a, origin b}\n    b outlives a\n    public let p: Option<ref{a}/T>\n    public let q: Option<ref{b}/T>\n    public init(p: Option<ref{a}/T>, q: Option<ref{b}/T>)\n        self.p = p\n        self.q = q\nfunc f() -> i32\n    var x: i32 = 3\n    let s: S<i32>{a: origin wA, b: origin wB} = $abort(\"no\")\n    let h = func [] (z: ref{wA}/i32) -> Option<ref{wB}/i32> => .None\n    let r = h(x@ref)\n    x = 5\n    match r\n        .Some(let e) => return e@follow\n        .None => return 0\n", string.Empty },
        { "reg-call-v", "struct S<T> {origin a, origin b}\n    b outlives a\n    public let p: Option<ref{a}/T>\n    public let q: Option<ref{b}/T>\n    public init(p: Option<ref{a}/T>, q: Option<ref{b}/T>)\n        self.p = p\n        self.q = q\nfunc f() -> i32\n    let y: i32 = 4\n    var x: i32 = 3\n    let s: S<i32>{a: origin wA, b: origin wB} = S.init(.None, .Some(y@ref))\n    let h = func [] (z: ref{wA}/i32) -> Option<ref{wB}/i32> => .None\n    let r = h(x@ref)\n    x = 5\n    match r\n        .Some(let e) => return e@follow\n        .None => return 0\n", string.Empty },

        // A `let` region with a fixed lower bound and no candidate outlives that bound in a nested body (the owner's O-1135 (A)); not one that a later statement gives it.
        { "low-let-v", LetLow + "    let h: Hook{origin i} = make(x)\n" + LetLowEnd, string.Empty },
        { "low-late-i", LetLow + "    let h: Hook{origin i} = Hook.init()\n    let g: Hook{x} = h@move\n" + LetLowEnd, Unproven + "let inner = func [] (w: ref{i}/i32) -> ref{x}/i32 => w" },
    };

    [Theory]
    [MemberData(nameof(ConstructionRows))]
    public void AConstructionsOriginsAreTheMeetOfItsUpperBounds(string name, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, body + Main, records);

    // A warm rebind of a construction whose Type's clauses or inputs' well-formedness bound its Origins, a chain of three slots too, or an
    // inferred Type argument beside a waiting part, allocates nothing.
    [Theory]
    [InlineData(Rel + "func f(x: ref/i32, t: ref/i32) -> i32 => Rel.init(v: x, w: t).n()\n")]
    [InlineData(ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref{x and t and z}/i32 => Th.init(v: x, w: t, u: z).pick(z)\n")]
    [InlineData(Gn + Taker + "    let g = Gn<Bx{o}>.init(p, .None)\n" + AtO)]
    [InlineData(Gi + Taker + "    let g = Gi.init(p, Bx.init(o), .None)\n" + AtO)]
    [Trait("Purpose", "Allocation")]
    public void WarmConstructionBoundBindingAllocatesNothing(string body)
    {
        var c = CompilationTestHelper.Parse(body + Main);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }

    // SPEC 8.1.1, 15.3.2, 15.3.6 (PLAN G4060): a construction reads a pair's `o` in the clauses of its Type, and in the conditions that the Type rests on, as what the
    // Type argument gives, as `OwnedOrigins(T)` over a Type parameter. Each program stands beside its twin over a Type parameter, with one verdict and one record.
    // Fail first on 3b585eaba: each program but `argument-i`, `condition-i` and the two of `member`; `given back`, `receiver` and `condition` ended there in
    // CheckFaulted_Kd. `own body`, `input` and `open slot` were accepted there over the pair alone, by an accident of the declaration's own body, where the
    // caller's `o` is the declaration's: they guard that an end which the construction has given is not taken for one that it left open.
    [Theory]
    [InlineData("given back", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public func nearer(self: Self, like: ref/s/T) -> Self => self\nfunc back {origin b} (one: ref/ref{b}/i32) -> ref{one}/ref{b}/i32\n    let w = Window<ref/i32>.init(one)\n    return w.first\n", "")]
    [InlineData("given back-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public func nearer(self: Self, like: ref/s/T) -> Self => self\nfunc back {origin b} (one: ref/ref{b}/i32) -> ref{one}/ref{b}/i32\n    let mine = one@follow\n    let w = Window<ref/i32>.init(mine@ref)\n    return w.first\n", "UnsatisfiedOriginRelation_Kd: return w.first")]
    [InlineData("argument", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public func nearer(self: Self, like: ref/s/T) -> Self => self\nfunc first {origin b} (w: Window<ref{b}/i32>) -> ref{w.o}/ref{b}/i32 => w.first\nfunc back {origin b} (one: ref/ref{b}/i32) -> ref{one}/ref{b}/i32 => first(Window.init(one))\n", "")]
    [InlineData("argument-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public func nearer(self: Self, like: ref/s/T) -> Self => self\nfunc first {origin b} (w: Window<ref{b}/i32>) -> ref{w.o}/ref{b}/i32 => w.first\nfunc back(one: ref/ref/i32, z: ref/i32) -> ref{one}/ref{z}/i32 => first(Window.init(one))\n", "UnprovenOriginRelation_Kd: func back(one: ref/ref/i32, z: ref/i32) -> ref{one}/ref{z}/i32 => first(Window.init(one))")]
    [InlineData("receiver", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public func nearer(self: Self, like: ref/s/T) -> Self => self\nfunc keep() -> i32\n    let a: i32 = 1\n    let all = [a@ref]\n    var best = Window<ref/i32>.init(all[0]@ref)\n    do\n        let c: i32 = 2\n        let mine = c@ref\n        best = best.nearer(mine@ref)\n        return best.first@follow@follow\n", "")]
    [InlineData("receiver-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public func nearer(self: Self, like: ref/s/T) -> Self => self\nfunc keep() -> i32\n    let a: i32 = 1\n    let all = [a@ref]\n    var best = Window<ref/i32>.init(all[0]@ref)\n    do\n        let c: i32 = 2\n        let mine = c@ref\n        best = best.nearer(mine@ref)\n    return best.first@follow@follow\n", "ComparisonLoanConflict_Kd: let c: i32 = 2")]
    [InlineData("getter", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public func nearer(self: Self, like: ref/s/T) -> Self => self\nstruct Keep<s/T> {origin o}\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public computed win: Window<s/T>{o}\n        get() => Window<s/T>.init(self.first)\nfunc back {origin b} (k: Keep<ref{b}/i32>) -> ref{k.o}/ref{b}/i32 => k.win.first\n", "")]
    [InlineData("condition", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public let f: Option<Need<Host<s/T>{b}>>\n    public init(y: ref{b}/i32)\n        self.y = y\n        self.f = .None\nfunc back(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    q outlives p\n    let d = Cond<ref{q}/i32>.init(p)\n    return d.y\n", "")]
    [InlineData("condition-i", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public let f: Option<Need<Host<s/T>{b}>>\n    public init(y: ref{b}/i32)\n        self.y = y\n        self.f = .None\nfunc back(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    let d = Cond<ref{q}/i32>{p}.init(p)\n    return d.y\n", "UnprovenOriginRelation_Kd: let d = Cond<ref{q}/i32>{p}.init(p)")]
    [InlineData("getter-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public func nearer(self: Self, like: ref/s/T) -> Self => self\nstruct Keep<s/T> {origin o}\n    s is ref or uniq\n    public let first: ref{o}/s/T\n    public init(first: ref{o}/s/T) => self.first = first\n    public computed win: Window<s/T>{o}\n        get() => Window<s/T>.init(self.first)\nfunc back {origin b} (one: ref/ref{b}/i32) -> ref{one}/ref{b}/i32\n    let mine = one@follow\n    let k = Keep<ref{b}/i32>.init(mine@ref)\n    return k.win.first\n", "UnsatisfiedOriginRelation_Kd: return k.win.first")]
    [InlineData("own body", "struct Tagged<s/T> {origin o}\n    s is ref or uniq\n    public let tag: ref{o}/i32\n    public let first: Option<ref{o}/s/T>\n    public init(tag: ref{o}/i32)\n        self.tag = tag\n        self.first = .None\n    public func number(self: ref/Self, tag: ref/i32) -> i32\n        let w = Tagged<s/T>.init(tag)\n        return w.tag@follow\n", "")]
    [InlineData("own body-i", "struct Tagged<s/T> {origin o}\n    s is ref or uniq\n    public let tag: ref{o}/i32\n    public let first: Option<ref{o}/s/T>\n    public init(tag: ref{o}/i32)\n        self.tag = tag\n        self.first = .None\n    public func number(self: ref/Self, tag: ref/i32) -> ref{o}/i32\n        let w = Tagged<s/T>.init(tag)\n        return w.tag\n", "UnprovenOriginRelation_Kd: return w.tag")]
    [InlineData("own Origin", "struct Tagged<s/T> {origin o}\n    s is ref or uniq\n    public let tag: ref{o}/i32\n    public let first: Option<ref{o}/s/T>\n    public init(tag: ref{o}/i32)\n        self.tag = tag\n        self.first = .None\n    public func number(self: ref/Self, tag: ref/i32) -> i32\n        let w = Tagged<ref{o}/i32>.init(tag)\n        return w.tag@follow\n", "")]
    [InlineData("own Origin-i", "struct Tagged<s/T> {origin o}\n    s is ref or uniq\n    public let tag: ref{o}/i32\n    public let first: Option<ref{o}/s/T>\n    public init(tag: ref{o}/i32)\n        self.tag = tag\n        self.first = .None\n    public func number(self: ref/Self, tag: ref/i32) -> ref{o}/i32\n        let w = Tagged<ref{o}/i32>.init(tag)\n        return w.tag\n", "UnprovenOriginRelation_Kd: return w.tag")]
    [InlineData("input", "struct Tagged<s/T> {origin o}\n    s is ref or uniq\n    public let tag: ref{o}/i32\n    public let kept: Option<s/T>\n    public init(tag: ref{o}/i32, first: Option<ref{o}/s/T>)\n        self.tag = tag\n        self.kept = .None\n    public func number(self: ref/Self, tag: ref/i32) -> i32\n        let w = Tagged<s/T>.init(tag, .None)\n        return w.tag@follow\n", "")]
    [InlineData("input-i", "struct Tagged<s/T> {origin o}\n    s is ref or uniq\n    public let tag: ref{o}/i32\n    public let kept: Option<s/T>\n    public init(tag: ref{o}/i32, first: Option<ref{o}/s/T>)\n        self.tag = tag\n        self.kept = .None\n    public func number(self: ref/Self, tag: ref/i32) -> ref{o}/i32\n        let w = Tagged<s/T>.init(tag, .None)\n        return w.tag\n", "UnprovenOriginRelation_Kd: return w.tag")]
    [InlineData("mixed input", "struct Hold<T> {origin y}\n    public let v: Option<ref{y}/T>\nstruct Look<s/T> {origin p, origin y}\n    s is ref or uniq\n    public let tag: ref{p}/i32\n    public let mark: ref{y}/i32\n    public let kept: Option<s/T>\n    public init(tag: ref{p}/i32, mark: ref{y}/i32, held: Option<Hold<(ref{p}/i32, s/T)>{y}>)\n        self.tag = tag\n        self.mark = mark\n        self.kept = .None\nfunc number(tag: ref/i32, mark: ref/i32, n: ref/i32) -> i32\n    let w = Look<ref{n}/i32>.init(tag, mark, .None)\n    return w.mark@follow\n", "")]
    [InlineData("mixed input-i", "struct Hold<T> {origin y}\n    public let v: Option<ref{y}/T>\nstruct Look<s/T> {origin p, origin y}\n    s is ref or uniq\n    public let tag: ref{p}/i32\n    public let mark: ref{y}/i32\n    public let kept: Option<s/T>\n    public init(tag: ref{p}/i32, mark: ref{y}/i32, held: Option<Hold<(ref{p}/i32, s/T)>{y}>)\n        self.tag = tag\n        self.mark = mark\n        self.kept = .None\nfunc number(tag: ref/i32, mark: ref/i32, n: ref/i32) -> ref{mark}/i32\n    let w = Look<ref{n}/i32>.init(tag, mark, .None)\n    return w.mark\n", "UnprovenOriginRelation_Kd: return w.mark")]
    [InlineData("open slot", "struct Made<s/T, R> {origin o}\n    s is ref or uniq\n    public let tag: ref{o}/i32\n    public let first: Option<ref{o}/s/T>\n    public init(v: s/T, g: (ref{o}/i32) -> R, r: uniq/Option<R>, tag: ref{o}/i32)\n        self.tag = tag\n        self.first = .None\n    public func number(self: ref/Self, v: s/T, r: uniq/Option<i32>, tag: ref/i32) -> i32\n        let w = Made.init(v@move, (func (x) => x@follow), r: r, tag: tag)\n        return w.tag@follow\n", "")]
    [InlineData("open slot-i", "struct Made<s/T, R> {origin o}\n    s is ref or uniq\n    public let tag: ref{o}/i32\n    public let first: Option<ref{o}/s/T>\n    public init(v: s/T, g: (ref{o}/i32) -> R, r: uniq/Option<R>, tag: ref{o}/i32)\n        self.tag = tag\n        self.first = .None\nfunc number {origin a} (p: ref{a}/i32, o: ref/i32, r: uniq/Option<ref{a}/i32>) -> i32\n    let w = Made.init(o, (func (x) => x), r: r, tag: p)\n    return w.tag@follow\n", "UnprovenOriginRelation_Kd: let w = Made.init(o, (func (x) => x), r: r, tag: p)")]
    [InlineData("member", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\nstruct Shelf<s/T>\n    s is ref or uniq\n    public let v: s/T\n    public init(v: s/T) => self.v = v@move\n    public func near(self: ref/Self, w: Option<Window<s/T>{y}>, y: ref/i32) -> ref{y}/i32 => y\nfunc number(p: ref/i32, shelf: ref/Shelf<ref/i32>) -> i32 => shelf.near(.None, p)@follow\n", "")]
    [InlineData("member-i", "struct Window<s/T> {origin o}\n    Self is Copy\n    s is ref or uniq\n    public let first: ref{o}/s/T\nstruct Shelf<s/T>\n    s is ref or uniq\n    public let v: s/T\n    public init(v: s/T) => self.v = v@move\n    public func near(self: ref/Self, w: Option<Window<s/T>{y}>, y: ref/i32) -> ref{y}/i32 => y\nfunc number(p: ref/i32, shelf: ref/Shelf<ref/i32>) -> ref{p}/i32 => shelf.near(.None, p)\n", "UnprovenOriginRelation_Kd: func number(p: ref/i32, shelf: ref/Shelf<ref/i32>) -> ref{p}/i32 => shelf.near(.None, p)")]
    public void AConstructionOverAPairReadsItsArgumentsOrigins(string form, string program, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);
        CompilationTestHelper.AssertRecordsAtLines(form + " over T", program.Replace("    s is ref or uniq\n", string.Empty, StringComparison.Ordinal).Replace("s/T", "T", StringComparison.Ordinal) + Main, records);
    }

    // SPEC 15.6.4 step 3, 15.3.6 (PLAN G4060, G2242; the owner's O-831 (B)): a conformance's condition over a pair's `o` bounds a construction's slot and a member's own
    // Origin once the construction's arguments or the receiver have given that `o`. Pairs alone: over a Type parameter a condition bounds nothing yet
    // (BoundsNone), so the twins of `member`, `own body`, `construction` and `input` are refused. Fail first on 3b585eaba: `construction` and the place of
    // `construction-i`, and on d883725b0 `input` and the place of `input-i` (PLAN G2396); the others guard what it accepted and refused. `inferred`: an omitted
    // result takes the pair's `o` (SPEC 15.4.3 rule 2) and the associated Type inferred from it keeps it, so `h outlives o` is the condition, which bounds no `o`.
    [Theory]
    [InlineData("member", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Shelf<s/T>\n    s is ref or uniq\n    public let v: s/T\n    public init(v: s/T) => self.v = v@move\n    public func walk(self: ref/Self, y: ref/i32) -> (ref{y}/i32, Option<Need<Host<s/T>{y}>>) => (y, .None)\nfunc number(shelf: ref/Shelf<ref/i32>, p: ref/i32) -> i32\n    let r = shelf.walk(p)\n    return r.0@follow\n", "")]
    [InlineData("member-i", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Shelf<s/T>\n    s is ref or uniq\n    public let v: s/T\n    public init(v: s/T) => self.v = v@move\n    public func walk(self: ref/Self, y: ref/i32) -> (ref{y}/i32, Option<Need<Host<s/T>{y}>>) => (y, .None)\nfunc number(shelf: ref/Shelf<ref/i32>, p: ref/i32) -> ref{p}/i32\n    let r = shelf.walk(p)\n    return r.0\n", "UnprovenOriginRelation_Kd: return r.0")]
    [InlineData("own body", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public let f: Option<Need<Host<s/T>{b}>>\n    public init(y: ref{b}/i32)\n        self.y = y\n        self.f = .None\n    public func number(self: ref/Self, y: ref/i32) -> i32\n        let d = Cond<s/T>.init(y)\n        return d.y@follow\n", "")]
    [InlineData("own body-i", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public let f: Option<Need<Host<s/T>{b}>>\n    public init(y: ref{b}/i32)\n        self.y = y\n        self.f = .None\n    public func number(self: ref/Self, y: ref/i32) -> ref{b}/i32\n        let d = Cond<s/T>.init(y)\n        return d.y\n", "UnprovenOriginRelation_Kd: return d.y")]
    [InlineData("construction", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public let f: Option<Need<Host<s/T>{b}>>\n    public init(y: ref{b}/i32)\n        self.y = y\n        self.f = .None\nfunc number(p: ref/i32, q: ref/i32) -> i32\n    let d = Cond<ref{q}/i32>.init(p)\n    return d.y@follow\n", "")]
    [InlineData("construction-i", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public let f: Option<Need<Host<s/T>{b}>>\n    public init(y: ref{b}/i32)\n        self.y = y\n        self.f = .None\nfunc number(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    let d = Cond<ref{q}/i32>.init(p)\n    return d.y\n", "UnprovenOriginRelation_Kd: return d.y")]
    [InlineData("input", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public init(y: ref{b}/i32, f: Option<Need<Host<s/T>{b}>>) => self.y = y\nfunc number(p: ref/i32, q: ref/i32) -> ref{p and q}/i32\n    let d = Cond<ref{q}/i32>.init(p, .None)\n    return d.y\n", "")]
    [InlineData("input-i", "contract Src\n    associate It\n    associate Jt\nstruct Host<s/T> {origin h}\n    s is ref or uniq\n    Self is Src\n    associate Src.It is i32\n    associate Src.Jt is ref{h}/s/T\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\nstruct Cond<s/T> {origin b}\n    s is ref or uniq\n    public let y: ref{b}/i32\n    public init(y: ref{b}/i32, f: Option<Need<Host<s/T>{b}>>) => self.y = y\nfunc number(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    let d = Cond<ref{q}/i32>.init(p, .None)\n    return d.y\n", "UnprovenOriginRelation_Kd: return d.y")]
    [InlineData("function", ConditionOfAPair + "func number<s/T>(y: ref/i32) -> i32\n    s is ref or uniq\n    let d = make<s/T>(y)\n    return d.y@follow\n", "")]
    [InlineData("function-i", ConditionOfAPair + "func number<s/T>(y: ref/i32) -> ref{y}/i32\n    s is ref or uniq\n    let d = make<s/T>(y)\n    return d.y\n", "UnprovenOriginRelation_Kd: return d.y")]
    [InlineData("inferred", InferredConditionOfAPair + "func use(v: ref/i32, y: ref/i32) -> ref{v}/i32\n    y outlives v\n    return mk(v, y, .None)\n", "")]
    [InlineData("inferred-i", InferredConditionOfAPair + "func use(v: ref/i32, y: ref/i32) -> ref{v and y}/i32 => mk(v, y, .None)\n", "UnprovenOriginRelation_Kd: func use(v: ref/i32, y: ref/i32) -> ref{v and y}/i32 => mk(v, y, .None)")]
    public void AConditionOverAPairsOriginBoundsWhatTheUseGave(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 8.2.3, 10.8, 15.3.6 (PLAN G4060): an Origin that a constructor declares and a projection of its input names is the constructor's own, so it bounds no slot of
    // the construction, as in a call, while what the projection's binding stores beside it does; the call relates it. The first two are accepted on 3b585eaba, and with
    // the projection resolved alone (f670969672) they ended in CheckFaulted_Kd; the third is refused there. Without `c outlives d` the slot is the meet with `c`, so the
    // construction stands and the read at `d` does not.
    [Theory]
    [InlineData("ref{y}/T.(Viewed).View{p}", "z", "    z outlives a\n", "")]
    [InlineData("Hold<T.(Viewed).View{p}>{y}", "z", "    z outlives a\n", "")]
    [InlineData("ref{y}/T.(Viewed).View{p}", "a", "", "")]
    [InlineData("ref{y}/T.(Viewed).View{p}", "z", "", "UnprovenOriginRelation_Kd: return look.mark")]
    [InlineData("Hold<T.(Viewed).View{p}>{y}", "z", "", "UnprovenOriginRelation_Kd: return look.mark")]
    public void AConstructorsOriginInAProjectionIsItsOwn(string held, string tag, string premise, string records)
    {
        var program =
            "struct Hold<U> {origin o}\n    public let first: ref{o}/U\n    public init(first: ref{o}/U) => self.first = first\ncontract Viewed\n    associate View{origin v}\n" +
            "struct Zi {origin t}\n    Self is Viewed\n    associate Viewed.View{origin v} is (ref{v}/i32, ref{t}/i32)\n    public let x: ref{t}/i32\n" +
            "struct Look<T is Viewed> {origin y}\n    public let mark: ref{y}/i32\n    public init {origin p} (tag: ref{p}/i32, mark: ref{y}/i32, held: Option<" + held + ">) => self.mark = mark\n" +
            "func keep(z: ref/i32, a: ref/i32, k: ref/i32) -> ref{a}/i32\n" + premise + "    k outlives a\n    let look = Look<Zi{k}>.init(" + tag + ", a, .None)\n    return look.mark\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(held + " " + tag, program, records);
    }

    // SPEC 15.6.4 step 1, 15.3.6, 10.8.1 (PLAN G2017, G2294, G2808; DECISIONS R7-M946): an open Origin of the Type that a call constructs is a variable of the call's one solve, as an
    // Origin of a function is: an argument that is completed after the others bounds it (some, excl, own), the expected result does beside them (back, rel, inv), and an identity
    // and a Constraint read its value (look, sink). A conformance that the Type states is no Constraint of the call (copy). Each program stands beside the same call
    // of a function that constructs, with one verdict and one record. On 16ec20a002 `some`, `excl` and `look` are refused; the others guard what it accepted and refused.
    [Theory]
    [InlineData("some", Paged, "Page", "", "func use(h: ref/i32, f: ref/i32) -> ref{h and f}/i32\n    let p = Page.init(h, .Some(f))\n    return p.head\n", "")]
    [InlineData("some-i", Paged, "Page", "", "func use(h: ref/i32, f: ref/i32) -> ref{h}/i32\n    let p = Page.init(h, .Some(f))\n    return p.head\n", "UnprovenOriginRelation_Kd: return p.head")]
    [InlineData("excl", Loaned, "Ex", "", "func use(h: uniq/i32) -> i32\n    var n: i32 = 1\n    let e = Ex.init(h@move, .Some(n@uniq))\n    see(e@ref)\n    n = 2\n    return n\n", "")]
    [InlineData("excl-i", Loaned, "Ex", "", "func use(h: uniq/i32) -> i32\n    var n: i32 = 1\n    let e = Ex.init(h@move, .Some(n@uniq))\n    n = 2\n    see(e@ref)\n    return n\n", "ComparisonLoanConflict_Kd: n = 2")]
    [InlineData("own", Owned, "Oc", "", "func use(h: ref/i32, f: ref/i32) -> ref{h and f}/i32\n    let c = Oc.init(f, .Some(h))\n    return c.r\n", "")]
    [InlineData("own-i", Owned, "Oc", "", "func use(h: ref/i32, f: ref/i32) -> ref{f}/i32\n    let c = Oc.init(f, .Some(h))\n    return c.r\n", "UnprovenOriginRelation_Kd: return c.r")]
    [InlineData("back", Shown, "Page", "", "func use(h: ref/i32, f: ref/i32, g: (ref{f}/i32) -> i32) -> Page{h}\n    f outlives h\n    return Page.init(f, g@move)\n", "")]
    [InlineData("back-i", Shown, "Page", "", "func use(h: ref/i32, f: ref/i32, g: (ref{f}/i32) -> i32) -> Page{h}\n    return Page.init(f, g@move)\n", "UnprovenOriginRelation_Kd: return Page.init(f, g@move)")]
    [InlineData("inv", Turned, "Both", "", "func use(h: ref/i32, f: ref/i32) -> Both{h}\n    f outlives h\n    return Both.init(.Some(f), .None)\n", "")]
    [InlineData("inv-i", Turned, "Both", "", "func use(h: ref/i32, f: ref/i32) -> Both{h}\n    return Both.init(.Some(f), .None)\n", "UnprovenOriginRelation_Kd: return Both.init(.Some(f), .None)")]
    [InlineData("look", Looked, "Look", "<W>", "func use<W is Viewed>(s: ref/i32, d: ref/i32) -> ref{s}/i32\n    W.(Viewed).View{s} is ref{s}/i32\n    let k = Look<W>.init(s)\n    return k.x\n", "")]
    [InlineData("look-i", Looked, "Look", "<W>", "func use<W is Viewed>(s: ref/i32, d: ref/i32) -> ref{d}/i32\n    W.(Viewed).View{s} is ref{s}/i32\n    let k = Look<W>.init(s)\n    return k.x\n", "UnprovenOriginRelation_Kd: return k.x")]
    [InlineData("sink", Sunk, "Keep", "", "func use<B is Sink<ref{e}/i32>>(v: B, e: ref/i32)\n    let h: Keep<B>{e} = Keep.init()\n", "")]
    [InlineData("sink-i", Sunk, "Keep", "", "func use<B is Sink<ref{o}/i32>>(v: B, e: ref/i32, o: ref/i32)\n    let h: Keep<B>{e} = Keep.init()\n", "UnprovenConstraint_Kd: let h: Keep<B>{e} = Keep.init()")]
    [InlineData("copy", Copied, "Pair", "", "func use(a: ref/i32, x: ref/i32) -> ref{x}/i32\n    a outlives x\n    let t = Pair.init(.Some(a), .Some(x))\n    let k = func [t] (z: ref{t.a}/i32) -> ref{t.b}/i32 => z\n    return k(a)\n", "")]
    [InlineData("copy-i", Copied, "Pair", "", "func use(a: ref/i32, x: ref/i32) -> ref{a}/i32\n    a outlives x\n    let t = Pair.init(.Some(a), .Some(x))\n    let k = func [t] (z: ref{t.a}/i32) -> ref{t.b}/i32 => z\n    return k(a)\n", "UnprovenOriginRelation_Kd: return k(a)")]
    public void AnOpenOriginOfAConstructionIsAVariableOfItsCall(string form, string types, string name, string arguments, string use, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, types + use + Main, records);
        var written = name + arguments + ".init(";
        CompilationTestHelper.AssertRecordsAtLines(form + " by a function", types + use.Replace(written, "make" + arguments + "(", StringComparison.Ordinal) + Main, records.Replace(written, "make" + arguments + "(", StringComparison.Ordinal));
    }

    // SPEC 15.6.4 step 1, 15.3.6, 8.3 (the owner's O-862 (A); PLAN G1957, G2017): a constructor that needs `o outlives x`, by a clause of its own or by a
    // layer of an input, takes `w` itself where the Type argument, a local or the written Type holds `x`: the construction's own Origin is the meet. On
    // 16ec20a002 `base`, `let` and `meet` are refused with the result at the meet, and only `written`, an argument at the meet, holds.
    [Theory]
    [InlineData("base", "", "ref{x}/i32", "self.p, «n»w")]
    [InlineData("let", "        let q: ref{x and w}/i32 = self.p\n", "ref{x}/i32", "q, «n»w")]
    [InlineData("meet", "", "ref{x and w}/i32", "self.p, «n»w")]
    [InlineData("written", "        let q: ref{x and w}/i32 = w\n", "ref{x}/i32", "self.p, «n»q")]
    public void AConstructionsOriginIsTheMeetThatItsConstructorNeeds(string form, string local, string argument, string rest)
    {
        foreach (var (premise, input, clause, none) in new[] { ("clause", string.Empty, "        o outlives x\n", string.Empty), ("layer", "n: Option<ref{x}/ref{o}/i32>, ", string.Empty, ".None, ") })
        {
            var construction = $"return Oc<{argument}>.init(self.p, {rest.Replace("«n»", none)}).r";
            foreach (var (result, records) in new[] { ("x and w", string.Empty), ("w", Unproven + construction) })
            {
                var program = $"struct Oc<T> {{origin x}}\n    public let r: ref{{x}}/i32\n    public let p: ref{{x}}/i32\n    public init(v: T, o: ref/i32, {input}p: ref{{x}}/i32)\n{clause}        self.r = o\n        self.p = p\n" +
                    $"    public func mk(self: ref/Self, w: ref/i32) -> ref{{{result}}}/i32\n{local}        {construction}\n";
                CompilationTestHelper.AssertRecordsAtLines($"{form} {premise} {result}", program + Main, records);
            }
        }
    }
}
