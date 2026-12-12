// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 11.6, 15.2.3, 15:393 (R7-P7b-3; it removes DECISIONS BU-73's limit, PLAN G353): a stored Property whose inferred Type holds, at
// any depth, a Closure whose call signature names an enclosing container's Origin is read through the instance, and the container's
// requirements read that signature as a stored Function Type's (a variance position, no use): directly, in a Tuple, in a generic
// holder or Case (o1), as a Closure's result, inherited. Each was the located Unsupported_Kd at the first such literal. The valid
// programs are accepted: L2h, L2i, L2j, L2k, R2, R3, R3c, N1, N1b, N3, N3d, N3e, f4d, h2, o1, O5 and v1, and G1529's L2hr, R3r and
// j1r (an unread Field records nothing; R3r and j1r were UnresolvedBinding_Kd). The invalid ones get their record at the use: L2g, N3c
// and R1 (BU-222) UnprovenConstraint_Kd, a per-call instance's Closure being no Owned value nor that narrower signature; m1, m2, v2,
// f4m and f4m-mk UnprovenOriginRelation_Kd at the container's fit, the Closure's signature naming its slot as an input; h1
// TransferRequired_Kd at `view.h`, a bare Place of the Non-Copy Holder (SPEC 15:120; h2 moves the view); and j1rLocal, a join of a
// static and a per-call instance's Closures, UnprovenOriginRelation_Kd at the join (14.9.2 step 2; `x outlives static` unproven).
// The guards keep dev's verdicts:
// a Closure naming no container Origin (O1a, O1c; O3, O4 and a generic holder's N4 and N4b are judged at their use, O-560 (a), below)
// and an unresolved initializer (x1), whose Field has no stored Type (SPEC 23.1.2).
public partial class PropertyBindingTest
{
    private const string ViewHead = "struct View {source}\n    public let data: ref/i32 during source\n    public let ";
    private const string ViewInit = "\n    public init(data: ref/i32 during source) => self.data = data\n\n";
    private const string CbView = ViewHead + "cb = func (y: ref/i32 during source) => ()" + ViewInit;
    private const string TupleView = ViewHead + "cb = (func (y: ref/i32 during source) => (), 1)" + ViewInit;
    private const string MkView = ViewHead + "mk = func () => func (y: ref/i32 during source) => ()" + ViewInit;
    private const string CbOnlyView = "struct View {source}\n    public let cb = func (y: ref/i32 during source) => ()\n    public init(data: ref/i32 during source) => ()\n\n";
    private const string HolderView = "struct Holder<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\n\n" +
        ViewHead + "h = Holder.init(func (y: ref/i32 during source) => ())" + ViewInit;

    private const string OuterInner = "struct Outer {source}\n    public let data: ref/i32 during source\n" +
        "    public init(data: ref/i32 during source) => self.data = data\n" +
        "    public struct Inner\n        public let cb = func () -> i32 => 0\n        public init() => ()\n\n";

    private const string PkField = "p = func [] ()\n        func pk(x: ref/i32 during source) -> i32 => 0\n        return pk";
    private const string PkView = ViewHead + PkField + ViewInit;
    private const string AtPk = "Unsupported_Kd: pk(x: ref/i32 during source) -> i32";
    private const string GroupNeed = "group N\n    public func need<T>(x: T) -> i32\n        T is Owned\n        return 0\n";

    // `S<T>` and `Outer<T>.Inner` whose Field Closure names T, and a generic user.
    private const string SFieldT = GroupNeed + "struct S<T>\n    public let p = func (x: T) -> i32 => 0\n    public init() => ()\n";
    private const string InnerT = GroupNeed + "struct Outer<T>\n    public struct Inner\n        public let p = func (x: T) -> i32 => 0\n        public init() => ()\n";
    private const string UseT = "group U\n    public func use<T>(t: T) -> i32\n";

    private const string BoxOf = "struct Box<T>\n    public let v: T\n    public let cb = func (x: T) => ()\n    public init(v: T) => self.v = v@move\n\n";
    private const string Local = "func f(r: ref/i32) -> i32\n    let view = View.init(r)\n";
    private const string Static = "func f(r: ref/i32 during static) -> i32\n    let view = View.init(r)\n";
    private const string Widen = "func f(p: ref/i32, q: ref/i32, w: View during q) -> i32\n    origin p outlives q\n    let a: View during p = w@move\n    return 1";
    private const string Narrow = "func f(p: ref/i32, q: ref/i32, v: View during p) -> i32\n    origin p outlives q\n    let a: View during q = v@move\n    return 1";
    private const string RetView = ViewHead + "cb = func (y: ref/i32 during source) -> ref/i32 during source => y" + ViewInit;
    private const string AtNarrow = "UnprovenOriginRelation_Kd: v@move";

    private const string JoinView = ViewHead + "cb = func [] (y: ref/i32 during source) -> ref/i32 during source => y" + ViewInit +
        "func pick(c: bool, s: ref/i32 during static, ";

    private const string P2 = "struct P2\n    public let t: ((i32) -> i32, i32)\n    public init(t: ((i32) -> i32, i32)) => self.t = t@move\n";
    private const string E2 = "enum E2\n    A(((i32) -> i32, i32))\n    B\n";
    private const string Holder = "struct Holder\n    public let a: Array<(i32) -> i32>\n    public init(a: Array<(i32) -> i32>) => self.a = a@move\n";
    private const string P6 = "group Hs\n    public func both(a: uniq/i32, b: ref/i32) -> i32 => 0\nstruct P6\n    public let f: (uniq/i32) -> i32\n    public init(f: (uniq/i32) -> i32) => self.f = f@move\n";
    private const string P7 = "struct P7\n    public let f: (ref/i32) -> ref/i32 during static\n    public init(f: (ref/i32) -> ref/i32 during static) => self.f = f@move\n";
    private const string ItemSink = "group G\n    public func eat<T>(y: T) => ()\nstruct ISink {a}\n    public let put = G.eat<ref/i32 during a>\n    public init() => ()\nfunc f(r: ref/i32) -> isize\n";
    private const string ItemSource = "group G\n    public func mk<T>() -> Option<T> => .None\nstruct ISrc {a}\n    public let get = G.mk<ref/i32 during a>\n    public init() => ()\nfunc f(r: ref/i32) -> isize\n";
    private const string ItemPair = "group G\n    public func eat<T>(y: T) => ()\nfunc two<T>(x: T, y: T) => ()\nfunc f(r: ref/i32) -> isize\n";

    [Theory]
    [InlineData("L2g", CbView + Local + "    return need(view.cb)", "UnprovenConstraint_Kd: need(view.cb)")]
    [InlineData("L2h", CbView + Local + "    return 1", null)]
    [InlineData("L2i", CbView + Local + "    view.cb(r)\n    return 1", null)]
    [InlineData("L2j", CbView + Static + "    return need(view.cb)", null)]
    [InlineData("L2k", CbView + Static + "    let k = need(view.data)\n    return need(view@move)", null)]
    [InlineData("R1", CbView + Local + "    let g: (ref/i32 during r) -> () = view.cb\n    return 1", "UnprovenConstraint_Kd: view.cb")]
    [InlineData("R2", CbView + "func take(v: View) -> i32 => 1\n\n" + Local + "    return take(view@move)", null)]
    [InlineData("R3", CbView + Local + "    let c = view.cb\n    return 1", null)]
    [InlineData("R3c", CbView + Local + "    let c = view.cb\n    c(r)\n    return 1", null)]
    [InlineData("m1", CbView + Widen, "UnprovenOriginRelation_Kd: w@move")]
    [InlineData("m2", CbView + Narrow, AtNarrow)]
    [InlineData("v1", CbOnlyView + Widen, null)]
    [InlineData("v2", CbOnlyView + Narrow, AtNarrow)]
    [InlineData("N1", MkView + Static + "    return need(view.mk)", null)]
    [InlineData("N1b", MkView + Local + "    let c = view.mk()\n    c(r)\n    return 1", null)]
    [InlineData("f4m-mk", MkView + Narrow, AtNarrow)]
    [InlineData("N3", TupleView + Static + "    return need(view@move)", null)]
    [InlineData("N3c", TupleView + Local + "    return need(view.cb.0)", "UnprovenConstraint_Kd: need(view.cb.0)")]
    [InlineData("N3d", TupleView + Local + "    let c = view.cb.0\n    c(r)\n    return 1", null)]
    [InlineData("N3e", TupleView + Static + "    return need(view.cb.0)", null)]
    [InlineData("f4d", TupleView + Local + "    view.cb.0(r)\n    return 1", null)]
    [InlineData("f4m", TupleView + Narrow, AtNarrow)]
    [InlineData("h1", HolderView + Static + "    return need(view.h)", "TransferRequired_Kd: view.h")]
    [InlineData("h2", HolderView + Static + "    return need(view@move)", null)]
    [InlineData("o1", ViewHead + "cb = Option.Some(func (y: ref/i32 during source) => ())" + ViewInit + Static + "    return need(view.cb)", null)]
    [InlineData("O5", "struct Outer {source}\n    public let data: ref/i32 during source\n    public init(data: ref/i32 during source) => self.data = data\n    struct Inner\n        public let cb = func (y: ref/i32 during source) => ()\n", null)]
    [InlineData("L2hr", RetView + Local + "    return 1", null)]
    [InlineData("R3r", RetView + Static + "    let c = view.cb\n    return 1", null)]
    [InlineData("j1r", JoinView + "t: ref/i32 during static) -> i32\n    let vs: View during static = View.init(s)\n    let vt: View during static = View.init(t)\n    let g = if c => vs.cb else => vt.cb\n    return 1", null)]
    [InlineData("j1rLocal", JoinView + "x: ref/i32) -> i32\n    let vs: View during static = View.init(s)\n    let vx = View.init(x)\n    let g = if c => vs.cb else => vx.cb\n    return 1", "UnprovenOriginRelation_Kd: if c => vs.cb else => vx.cb")] // R7-I2 e1 (I2D2-51 item 2, class 2 under F3): one unproven direction.
    [InlineData("O1a", ViewHead + "t = (func () => 1, Option<ref/i32 during source>.None)" + ViewInit + Static + "    return need(view@move)", null)]
    [InlineData("O1c", ViewHead + "t = Option<ref/i32 during source>.None" + ViewInit + Static + "    return need(view@move)", null)]
    [InlineData("C16 s1bcloT", SFieldT + UseT + "        return N.need(S<T>.init())", "UnprovenConstraint_Kd: N.need(S<T>.init())")]
    [InlineData("C16 s1cowned", SFieldT + UseT + "        T is Owned\n        return N.need(S<T>.init())", null)]
    [InlineData("C16 s3holder", SFieldT + "struct H\n    public let s: S<i32>\n    public init() => self.s = S<i32>.init()\ngroup U\n    public func use() -> i32\n        return N.need(H.init())", null)]
    [InlineData("C16 s3bholderT", SFieldT + "struct H<T>\n    public let s: S<T>\n    public init() => self.s = S<T>.init()\n" + UseT + "        return N.need(H<T>.init())", "UnprovenConstraint_Kd: N.need(H<T>.init())")]
    [InlineData("C16 n1binnerT", InnerT + UseT + "        return N.need(Outer<T>.Inner.init())", "UnprovenConstraint_Kd: N.need(Outer<T>.Inner.init())")]
    [InlineData("C16 n1cinnerTowned", InnerT + UseT + "        T is Owned\n        return N.need(Outer<T>.Inner.init())", null)]
    [InlineData("C16 n1dinnerCloT", InnerT + UseT + "        let i = Outer<T>.Inner.init()\n        return N.need(i.p)", "UnprovenConstraint_Kd: N.need(i.p)")]
    [InlineData("C16 n1einnerUnusedT", GroupNeed + "struct Outer<T>\n    public struct Inner\n        public let p = func () -> i32 => 0\n        public init() => ()\n" + UseT + "        return N.need(Outer<T>.Inner.init())", "UnprovenConstraint_Kd: N.need(Outer<T>.Inner.init())")]
    [InlineData("x1", ViewHead + "cb = missingName" + ViewInit + Local + "    view.cb(r)\n    return 1", "UnresolvedBinding_Kd: missingName")]
    // The coverage table's rows (PLAN G846, G856; named by row): C16, a Container's summary, where its own Field Closure adds nothing
    // beyond the Container's arguments, also stored in a holder, and a nested Container's Closure inherits the outer T, used or not
    // (SPEC 15.2.3, 6.1.3; s1cloT and n1innerT, the concrete twins of s1cowned and n1cinnerTowned under the same summary, are merged
    // into them).
    public void AFieldClosureNamingItsContainersOriginIsReadThroughTheInstance(string id, string declarations, string? record)
        => Assert.Equal([id, .. new[] { record }.OfType<string>()], [id, .. RawPointerSyntaxTest.Records(ConcreteClosureTest.NeedOwned + declarations)]);

    // SPEC 15.3.5 (DECISIONS D-1507 New 1; B's rulings (z12), (z15) 5): a Function Item Type's instantiation Type arguments are
    // invariant: 15.3.5's fixed point never expands an instantiation (15:391), so the Item's signature does not give the argument its
    // parameter's or result's variance. A Field holding an Item instantiated at the container's Origin `a` makes `a` invariant, and the
    // container's fit to a shorter Origin is UnprovenOriginRelation_Kd at the moved value, whether the Item's parameter (w-fi-i) or its
    // result (w-fi-src) names `a`; an equal Origin fits (w-fi-eq). A generic call's one solution for two instantiations at different
    // Origins needs them equal (r1); equal ones fit (r2). w-fi-i, w-fi-src and r1 were accepted, the argument read covariant.
    [Theory]
    [InlineData("w-fi-i", ItemSink + "    let s: ISink during static = ISink.init()\n    let t: ISink during r = s@move\n    return 4", "UnprovenOriginRelation_Kd: s@move")]
    [InlineData("w-fi-src", ItemSource + "    let s: ISrc during static = ISrc.init()\n    let t: ISrc during r = s@move\n    return 4", "UnprovenOriginRelation_Kd: s@move")]
    [InlineData("w-fi-eq", ItemSink + "    let s: ISink during r = ISink.init()\n    let t: ISink during r = s@move\n    return 4", null)]
    [InlineData("r1", ItemPair + "    two(G.eat<ref/i32 during r>, G.eat<ref/i32 during static>)\n    return 4", "UnprovenOriginRelation_Kd: G.eat<ref/i32 during static>")]
    [InlineData("r2", ItemPair + "    two(G.eat<ref/i32 during r>, G.eat<ref/i32 during r>)\n    return 4", null)]
    public void AStoredFunctionItemsInstantiationIsInvariant(string id, string declarations, string? record)
        => Assert.Equal([id, .. new[] { record }.OfType<string>()], [id, .. RawPointerSyntaxTest.Records(declarations)]);

    // The owner's O-560 (a) (R7-P7b-2 commit 2; it removes O-262 (a)'s limit, PLAN G300): a held instance with an Origin position is no
    // longer withheld, so a Field Closure read through an instance holds that instance's Origins and T (SPEC 3.2.1, 6.1.3, 15.2.3), and
    // its Owned premise or erasure is judged at the use (SPEC 7.7.4), not at the definition. The invalid programs, whose instance holds
    // a per-call Origin, get UnprovenConstraint_Kd there: O3 and O4 (`View {source}` read through a local view), n2 (`Outer.Inner
    // during r` inherits Outer's slot), N4b (`Box<ref/i32>`'s T), and x1pk, x3pk, x5pk and x9pk (pk's Item inherits `source`; the
    // owner's O-277 (a): the records at the use). Their valid twins, a `static` instance, are accepted: O3static, O4static, n2b,
    // n1static, N4 and x3bpkstatic (design-b2a §4). C17 w13fieldItemRaw (`S<raw/u8>`; pk's signature names no Origin) is accepted, by
    // run (design-b2a §4); it was the limit at `func pk` beside the gap at `s.p()`.
    [Theory]
    [InlineData("O3", ViewHead + "cb = func (y: ref/i32 during static) => ()" + ViewInit + Local + "    return need(view.cb)", "UnprovenConstraint_Kd: need(view.cb)")]
    [InlineData("O3static", ViewHead + "cb = func (y: ref/i32 during static) => ()" + ViewInit + Static + "    return need(view.cb)", null)]
    [InlineData("O4", ViewHead + "cb = func (y: ref/i32) => ()" + ViewInit + Local + "    view.cb(r)\n    return need(view.cb)", "UnprovenConstraint_Kd: need(view.cb)")]
    [InlineData("O4static", ViewHead + "cb = func (y: ref/i32) => ()" + ViewInit + Static + "    view.cb(r)\n    return need(view.cb)", null)]
    [InlineData("n2", OuterInner + "func f(r: ref/i32, i: Outer.Inner during r) -> i32\n    return need(i.cb)", "UnprovenConstraint_Kd: need(i.cb)")]
    [InlineData("n2b", OuterInner + "func f(i: Outer.Inner during static) -> i32\n    return need(i.cb)", null)]
    [InlineData("n1static", OuterInner + "func f(i: ref/(Outer during static).Inner) -> i32 => need(i.cb)", null)]
    [InlineData("N4", BoxOf + "func f(r: ref/i32 during static) -> i32\n    let b = Box.init(r)\n    return need(b.cb)", null)]
    [InlineData("N4b", BoxOf + "func f(r: ref/i32) -> i32\n    let b = Box.init(r)\n    return need(b.cb)", "UnprovenConstraint_Kd: need(b.cb)")]
    [InlineData("x1pk", PkView + "func f() -> i32\n    let x: i32 = 1\n    let view = View.init(x@ref)\n    return need(view.p())", "UnprovenConstraint_Kd: need(view.p())")]
    [InlineData("x3pk", PkView + "func f(v: ref/(View during a)) -> i32 => need(v.p())", "UnprovenConstraint_Kd: need(v.p())")]
    [InlineData("x3bpkstatic", PkView + "func f(v: ref/(View during static)) -> i32 => need(v.p())", null)]
    [InlineData("x5pk", GroupNeed + ViewHead + PkField + "\n    public func m(self: ref/Self) -> i32 => N.need(self.p())" + ViewInit, "UnprovenConstraint_Kd: N.need(self.p())")]
    [InlineData("x9pk", PkView + "func f(v: ref/(View during a)) -> i32\n    let e: (ref/i32 during a) -> i32 = v.p()\n    return 0", "UnprovenConstraint_Kd: v.p()")]
    [InlineData("C17 w13fieldItemRaw", GroupNeed + "struct S<T>\n    public let p = func ()\n        func pk() -> i32 => 0\n        return pk\n    public init() => ()\ngroup U\n    public func use(s: ref/S<raw/u8>) -> i32\n        let f = s.p()\n        return N.need(f)", null)]
    public void AFieldClosureReadThroughAnInstanceIsJudgedAtItsUse(string id, string declarations, string? record)
        => Assert.Equal([id, .. new[] { record }.OfType<string>()], [id, .. RawPointerSyntaxTest.Records(ConcreteClosureTest.NeedOwned + declarations)]);

    // SPEC 11.6, 7.7.4 (DECISIONS BU-107, PLAN G381, G826): an inferred Field's initializer is bound with its header, before the capability
    // engine judges. An erasure there (a call argument, a Tuple element of a call argument or payload, an array element; a Case payload
    // in EnumBindingTest) whose environment is empty is decided: a Closure there captures nothing (SPEC 7.7.2, 6.1.3), so its environment
    // is Unit (q3, h1, h2 and h3, and the class's other forms f10use to f23use: an explicit empty list, a generic Container, a signature
    // naming its T, a nested Closure, per-call or static Origins, the Field read and called, were the located Unsupported_Kd before
    // G826). One whose environment has parts, an Item's bound Type arguments (q4), is one located Unsupported_Kd at the converted value
    // until Owned is judged during header binding (R7); it was InternalInvariant_Kd, or a TypeMismatch_Kd of the enclosing literal. Its
    // typed and local twins are valid. A group's static `let` keeps only its Closure storage limit at the `let` (f9group; it was beside
    // PLAN G381's false UnprovenConstraint_Kd). An invalid erasure there gets its local twin's Language or A5 record (k1fitbad,
    // k2a5bad; each was the located Unsupported_Kd).
    [Theory]
    [InlineData("q3", "struct S\n    public let p = P.init(func (x: i32) -> i32 => x)\n", null)]
    [InlineData("q3t", "struct S\n    public let p: P = P.init(func (x: i32) -> i32 => x)\n", null)]
    [InlineData("q3l", "func g() -> i32\n    let p = P.init(func (x: i32) -> i32 => x)\n    return 1\n", null)]
    [InlineData("q4", "group K\n    public func idg<T>(x: i32) -> i32 => x\nstruct S\n    public let p = P.init(K.idg<i32>)\n", "Unsupported_Kd: K.idg<i32>")]
    [InlineData("q4t", "group K\n    public func idg<T>(x: i32) -> i32 => x\nstruct S\n    public let p: P = P.init(K.idg<i32>)\n", null)]
    [InlineData("h1", P2 + "struct S\n    public let p = P2.init((func (x: i32) -> i32 => x, 1))\n", null)]
    [InlineData("h1t", P2 + "struct S\n    public let p: P2 = P2.init((func (x: i32) -> i32 => x, 1))\n", null)]
    [InlineData("h2", E2 + "struct S\n    public let e = E2.A((func (x: i32) -> i32 => x, 1))\n", null)]
    [InlineData("h2t", E2 + "struct S\n    public let e: E2 = E2.A((func (x: i32) -> i32 => x, 1))\n", null)]
    [InlineData("h3", Holder + "struct S\n    public let h = Holder.init([func (x: i32) -> i32 => x])\n", null)]
    [InlineData("h3t", Holder + "struct S\n    public let h: Holder = Holder.init([func (x: i32) -> i32 => x])\n", null)]
    [InlineData("f10use", "struct S\n    public let p = P.init(func (x: i32) -> i32 => x)\nfunc use(s: ref/S) -> i32 => s.p.f(1)\n", null)]
    [InlineData("f11empty", "struct S\n    public let p = P.init(func [] (x: i32) -> i32 => x)\n", null)]
    [InlineData("f14gen", "struct S<T>\n    var v: T\n    public let p = P.init(func (x: i32) -> i32 => x)\n", "Unsupported_Kd: (x: i32) -> i32")]
    [InlineData("f14genOwned", "struct S<T>\n    T is Owned\n    var v: T\n    public let p = P.init(func (x: i32) -> i32 => x)\n", "Unsupported_Kd: (x: i32) -> i32")]
    [InlineData("f15genT", "struct Q<T>\n    public let f: (T) -> i32\n    public init(f: (T) -> i32) => self.f = f@move\nstruct S<T>\n    var v: T\n    public let q = Q<T>.init(func (x: T) -> i32 => 0)\n", "Unsupported_Kd: (x: T) -> i32")]
    [InlineData("f15genTOwned", "struct Q<T>\n    public let f: (T) -> i32\n    public init(f: (T) -> i32) => self.f = f@move\nstruct S<T>\n    T is Owned\n    var v: T\n    public let q = Q<T>.init(func (x: T) -> i32 => 0)\n", "Unsupported_Kd: (x: T) -> i32")]
    [InlineData("f16nest", "struct S\n    public let p = P.init(func (x: i32) -> i32 => (func () -> i32 => x)())\n", null)]
    [InlineData("f18refpar", "struct P3\n    public let f: (ref/u8) -> i32\n    public init(f: (ref/u8) -> i32) => self.f = f@move\nstruct S\n    public let p = P3.init(func (x: ref/u8) -> i32 => 0)\n", null)]
    [InlineData("f19static", "struct P4\n    public let f: (ref/u8 during static) -> i32\n    public init(f: (ref/u8 during static) -> i32) => self.f = f@move\nstruct S\n    public let p = P4.init(func (x: ref/u8 during static) -> i32 => 0)\n", null)]
    [InlineData("f23use", "struct S<T>\n    var v: T\n    public let p = P.init(func (x: i32) -> i32 => x)\nfunc use(s: ref/S<i32>) -> i32 => s.p.f(1)\n", "Unsupported_Kd: (x: i32) -> i32")]
    [InlineData("f23useOwned", "struct S<T>\n    T is Owned\n    var v: T\n    public let p = P.init(func (x: i32) -> i32 => x)\nfunc use(s: ref/S<i32>) -> i32 => s.p.f(1)\n", "Unsupported_Kd: (x: i32) -> i32")]
    [InlineData("f9group", "group G\n    public let p = P.init(func (x: i32) -> i32 => x)\n", "Unsupported_Kd: let p = P.init(func (x: i32) -> i32 => x)")]
    [InlineData("k1fitbad", P7 + "struct S\n    public let p = P7.init(func (x: ref/i32) -> ref/i32 => x)\n", "UnprovenOriginContract_Kd: func (x: ref/i32) -> ref/i32 => x")]
    [InlineData("k1fitlocal", P7 + "func h() -> i32\n    let p = P7.init(func (x: ref/i32) -> ref/i32 => x)\n    return 0\n", "UnprovenOriginContract_Kd: func (x: ref/i32) -> ref/i32 => x")]
    [InlineData("k2a5bad", P6 + "struct S\n    public let p = P6.init(func (x: uniq/i32) -> i32 => Hs.both(x@follow@uniq, x@follow@ref))\n", "CallActivationConflict_Kd: Hs.both(x@follow@uniq, x@follow@ref)")]
    [InlineData("k2a5local", P6 + "func h() -> i32\n    let p = P6.init(func (x: uniq/i32) -> i32 => Hs.both(x@follow@uniq, x@follow@ref))\n    return 0\n", "CallActivationConflict_Kd: Hs.both(x@follow@uniq, x@follow@ref)")]
    // The owner's O-262 (a) (2026-11-14; PLAN G846, G856, removed by G300 and R7-D2 d): in a generic struct the Closure holds the
    // struct's T (SPEC 3.2.1, 6.1.3), so its environment is not empty before the engine judges and the erasure is BU-107's located
    // Unsupported_Kd: f14gen, f15genT and f23use, invalid without `T is Owned` (accepted on dev), and their valid twins with it
    // (accepted on dev: the support boundary STATUS records).
    public void AnErasureInAFieldHeaderIsDecidedForAnEmptyEnvironment(string id, string declarations, string? record)
        => Assert.Equal(
            [id, .. new[] { record }.OfType<string>()],
            [id, .. RawPointerSyntaxTest.Records("struct P\n    public let f: (i32) -> i32\n    public init(f: (i32) -> i32) => self.f = f@move\n\n" + declarations)]);
}
