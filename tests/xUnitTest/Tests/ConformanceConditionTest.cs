// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1 (the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN G2242; Binding.ConformanceConditions): the Origin
// conditions that a conformance's associated-Type bindings need belong to the conformance, and each use of it as evidence owes them.
public class ConformanceConditionTest
{
    // Q<P<X> during z> is Copy where P<X> is K, so where `X outlives z`, and Wc needs the Copy of its argument.
    private const string CopyOwners = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct P<X> {z}\n    Self is K\n    public let v: Option<X>\n    public let y: ref/i32 during z\n    public func mk(self: ref/Self) -> Option<ref/X during z>\n        return .None\n" +
        "struct Q<T>\n    Self is Copy when T is K\n    public let n: i32\nstruct Wc<T>\n    T is Copy\n    public let v: Option<T>\ncontract Kn\n    associate N\n";

    // QQ<T>{a} is Kz where T is Owned, and its evidence needs `a outlives static`.
    private const string Late = "contract Kz\n    associate W\n    func mk(self: ref/Self) -> ref/i32 during static\nfunc up<N>(n: ref/N) -> ref/i32 during static\n    N is Kz\n    return n.mk()\n" +
        "struct QQ<T> {a}\n    Self is Kz when T is Owned\n        associate Kz.W is Option<ref/(ref/i32 during a) during static>\n        public func mk(self: ref/Self) -> ref/i32 during a => self.r\n    public let n: Option<T>\n    public let r: ref/i32 during a\n    public init(n: Option<T>, r: ref/i32 during a)\n        self.n = n@move\n        self.r = r\n";

    // Two late uses of a D over w: S{a, w's region} and S{w's region, b}.
    private const string ToW = "    let z1 = D.init(p, q, S.init(xa, w))\n    let n1 = need(z1@ref)\n";
    private const string FromW = "    let z2 = D.init(p, q, S.init(w, xb))\n    let n2 = need(z2@ref)\n";

    private const string Open = "    let o: Option<ref/i32 during static> = .None\n    var p = o\n";

    private const string K = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\n";
    private const string Fields = "    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n";
    private const string Members = "    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n";

    // S is K needs `a outlives b`: mk's result gives Item its Type, whose layer stores it.
    private const string S = K + "struct S {a, b}\n    Self is K\n    Self is Equatable\n" + Fields + Members + "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n";
    private const string G = "func g<T>(t: ref/T) -> i32\n    T is K\n    return t.num()\n";
    private const string Gr = "group Gr\n    public func g<T>(t: ref/T) -> i32\n        T is K\n        return t.num()\n";
    private const string Op = "struct Op<T> {o}\n    public let v: ref/T during o\n";
    private const string OnS = "s: ref/S{t}";

    // A Closure for a Function Type whose first input fixes two of the three slots of Pair.
    private const string TwoBorrows = "func h(x: ref/i32 during p, y: ref/i32 during q) -> i32\n    let g: (Option<Page<List<Pair{s}>>>, ref/i32 during p, ref/i32 during q) -> ref/i32 during q = func [] (t, a, b) => a\n        origin s.a == p\n        origin s.b == q\n";

    // Ky<S{a, b}> is Copy by S{a, b} is K; Hd's Copy by that of its Field; Zi's projection `It` is i32, and its conformance needs `p outlives q`.
    private const string Ky = "struct Ky<T>\n    Self is Copy when T is K\n    public let n: i32\n    public let v: raw/T\n    public func peek(self: ref/Self) -> i32 => self.n\n";
    private const string OnKy = "s: Ky<S{t}>";
    private const string Hd = "struct Hd {a, b}\n    Self is Copy\n    public let k: Ky<S{v}>\n        origin v.a == a\n        origin v.b == b\n    public let m: i32\n";
    private const string Vw = "contract Vw\n    associate It\n    property item: Self.It has get\nstruct Sv {a, b}\n    Self is Vw\n    associate Vw.It is Ky<S{v}>\n        origin v.a == a\n        origin v.b == b\n    public let item: Ky<S{w}>\n        origin w.a == a\n        origin w.b == b\nfunc get<T>(t: ref/T) -> i32\n    T is Vw\n    let z = t.item\n    return 0\n";
    private const string Zi = "contract Srt\n    associate It\n    associate Jt\nstruct Zi {p, q}\n    Self is Srt\n    associate Srt.It is i32\n    associate Srt.Jt is Option<ref/(ref/i32 during p) during q>\n    public let x: Option<ref/i32 during p>\n    public let y: Option<ref/i32 during q>\n";
    private const string Uv = "x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n    origin t.p == u\n    origin t.q == v\n    return x\n";

    // Types whose formation uses S{a, b} is K: by a Constraint (Bx, Bt over a generic St), through a Field (Fl) and through a Field's Field (W).
    private const string Bx = "struct Box<T>\n    T is K\n    public let v: Option<T>\n";
    private const string Fl = "struct Fl {c, d}\n    public let f: Option<Box<S{v}>>\n        origin v.a == c\n        origin v.b == d\n";
    private const string W = "struct W {e, f}\n    public let g: Option<Fl{h}>\n        origin h.c == e\n        origin h.d == f\n";
    private const string Bt = Bx + "struct St<T> {a, b}\n    Self is K\n    public let z: Option<T>\n" + Members + "struct Qh<T> {c, d}\n    public let f: Option<Box<St<T>{v}>>\n        origin v.a == c\n        origin v.b == d\n";
    private const string OnOp = "s: ref/Op<S{t}>";
    private const string Pa = "contract PA\n    func pa(self: ref/Self) -> i32\ncontract CA: PA\ncontract CB: PA\nfunc gp<T>(t: ref/T) -> i32\n    T is PA\n    return 0\n";
    private const string Kp = "struct Rf<T> {z}\n    public let d: ref/T during z\ncontract Keep<X>\n    func size(self: ref/Self) -> i32\n";
    private const string Fn = "contract Fn\n    associate T0\n";
    private const string Nf = "(V, ref/i32) -> (Option<ref/V>, Option<ref/i32>)";
    private const string Wv = Fn + "struct Wv<V>\n    Self is Fn\n    associate Fn.T0 is " + Nf + "\n";

    // wf-i1's use: h's result, read through V = ref/i32 during b, is stored into y's target, which outlives b.
    private const string Give = "func give(v: ref/i32 during m, x: ref/i32 during n) -> (Option<ref/(ref/i32 during m) during n>, Option<ref/i32 during m>) => (.None, .Some(v))\n" +
        "func outer(w: ref/i32 during b, y: uniq/(ref/i32 during c) during d)\n    let h: Wv<ref/i32 during b>.(Fn).T0 = give\n    match h(w, y@follow).1\n        .Some(let r) => y@follow = r\n        .None => ()\n";

    // W<T> stores `ref/T during static`, so its formation needs `OwnedOrigins(T) outlives static`.
    private const string Ws = "struct W<T>\n    public let d: Option<ref/T during static>\n";

    // A Contract that fixes Item to W over its Self, its conformance S, and a use of that conformance (k's call of g).
    private const string FixedSelf = Ws + "contract K\n    associate Item is Option<W<Self>>\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n" +
        "    public init(x: ref/i32 during a) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T>(t: ref/T) -> i32\n    T is K\n    return t.num()\n" +
        "func k(p: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n";

    // A conditional conformance whose condition names `ref/T during static`, and a use of it at R{t} (k's call of use).
    private const string WhenUse = "contract Mark<E>\ncontract G\nstruct R {a}\n    Self is Mark<ref/Self during static>\n    public let x: ref/i32 during a\n" +
        "struct S<T>\n    Self is G when T is Mark<ref/T during static>\n    public let v: Option<T>\nfunc use<X>(s: ref/X) -> i32\n    X is G\n    return 0\n" +
        "func k(p: ref/i32, s: ref/S<R{t}>) -> i32\n    origin t.a == p\n";

    // A Contract K<E> and S{a}'s conformance to K<ref/i32 during a>, whose binding needs `a outlives static` (8.6.1); g uses it under
    // `T is K<ref/i32 during b>`; mk calls k with a borrow of a local that ends at mk's return (the natives' route).
    private const string KeepS = "contract K<E>\n    associate Item\n    func keep(self: ref/Self, e: E) -> ref/i32 during static\nstruct S {a}\n    Self is K<ref/i32 during a>\n" +
        "    associate Item is Option<W<ref/i32 during a>>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n" +
        "    public func keep(self: ref/Self, e: ref/i32 during static) -> ref/i32 during static => e\n";

    private const string Gk = "func g<T>(t: ref/T, q: ref/i32 during b) -> ref/i32 during static\n    T is K<ref/i32 during b>\n    return t.keep(q)\n";
    private const string Mk = "func mk() -> ref/i32 during static\n    let short: Array<i32> = [7, 7, 7, 7]\n    let s = S.init(short[0]@ref)\n    return k(short[0]@ref, s@ref)\n";

    private const string Take = "func take<T>(t: ref/T, x: ref/i32 during a, q: ref/i32 during b) -> i32\n    T is Keep<Rf<ref/i32 during a> during b>\n    return t.size()\nfunc outer(x: ref/i32 during m, q: ref/i32 during e) -> i32\n";
    private const string Lent = "contract Mark<E>\ncontract Kid<E> : Mark<ref/E during static>\ncontract Lend\n    func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x\n";
    private const string Nh = "struct Hold {s}\n    origin s outlives static\n    public let r: ref/i32 during s\nstruct Hs {a}\n    Self is Keep<() -> Hold during a>\n";
    private const string Nk = "func take<T>(t: ref/T, w: ref/i32 during b) -> i32\n    T is Keep<() -> Hold during b>\n    return 0\nfunc go(x: ref/i32 during q, h: ref/Hs{w}) -> i32\n    origin w.a == q\n";
    private const string Call = "    let s: H0<ref/i32 during m> during e = H0.init()\n    return take(s@ref, x, q)\n";
    // Sc{a, b} is Conv needs `a outlives b` and lets cv turn its input into its output; Cv's go uses that evidence through its Type parameter.
    private const string Cv = "contract Conv\n    associate In\n    associate Out\n    associate Wit\n    func cv(x: Self.In, w: Self.Wit) -> Self.Out\n    func wt() -> Self.Wit\n" +
        "struct Sc {a, b}\n    Self is Conv\n    associate Conv.In is ref/i32 during a\n    associate Conv.Out is ref/i32 during b\n    associate Conv.Wit is Option<ref/(ref/i32 during a) during b>\n" +
        "    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n" +
        "    public func cv(x: ref/i32 during a, w: Option<ref/(ref/i32 during a) during b>) -> ref/i32 during b => x\n    public func wt() -> Option<ref/(ref/i32 during a) during b> => .None\n" +
        "struct Cv<T>\n    T is Conv\n    public let v: Option<T>\n    public init() => self.v = .None\n    public func go(self: ref/Self, x: T.In) -> T.Out => T.cv(x@move, T.wt())\n";

    // A projection that stands for i32, with a condition on its subject (Zn's Field: OwnedOrigins(T) outlives o), and one without.
    private const string Zn = "contract Kk\n    associate X\nstruct Zn<T> {o}\n    Self is Kk\n    associate Kk.X is i32\n    public let u: Option<ref/T during o>\nstruct Zh<T>\n    Self is Kk\n    associate Kk.X is i32\n    public let u: Option<T>\n";
    private const string KzAtStatic = "contract Kz\n    associate W\n    func mk(self: ref/Self) -> ref/i32 during static\nstruct S {a}\n    Self is Copy\n    Self is Kz\n    associate Kz.W is Option<ref/(ref/i32 during a) during static>\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n    public func mk(self: ref/Self) -> ref/i32 during a => self.r\n";
    private const string Zx = "(Zn<ref/i32 during a> during b).(Kk).X";

    // The formation of Ev and Eu uses `Cv is Kk`, whose condition is `s outlives static`; Pe is a Contract whose child fixes L over its Type argument E.
    private const string Ev = "struct Cv {s}\n    Self is Kk\n    associate Kk.X is Option<ref/(ref/i32 during s) during static>\n    public let p: Option<ref/i32 during s>\nstruct Ev<T>\n    T is Kk\n    public let v: Option<T>\nstruct Eu<T>\n    T is Kk\n    public let v: Option<T>\n" +
        "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    E is Kk\n    associate Pa.L is ";

    // B is C by a condition over an Origin of a family (Fam) or of a requirement (Req), which X's own conformance at B proves and at D may not.
    private const string Fam = "contract C\n    associate El(step) is Ke<Self>\nopen struct B\n    Self is C\n    associate C.El(step) is X during step\n    public init() => ()\n";
    private const string Req = "contract C\n    func getu<U, V>(self: ref/Self, u: ref/U, v: ref/V, x: ref/i32 during q) -> i32\n        U is X during q\n        V is Self\nopen struct B\n    Self is C\n    public init() => ()\n    public func getu<U, V>(self: ref/Self, u: ref/U, v: ref/V, x: ref/i32 during q) -> i32\n        U is Ke<V>\n        return 0\n";

    // A Type whose binding needs `T outlives static`, and a Type whose subject names that binding.
    private const string Dd = "struct Dd<T>\n    Self is Hh\n    associate Hh.Ih is ref/T during static\n";
    private const string Dl = "Zh<Dd<ref/i32 during a>.(Hh).Ih>.(Kk).X\n";

    // A Type whose subject names the library's binding, whose Type needs `a outlives b`, and a Type of the program whose binding names one.
    private const string Al = "Zh<Array<ref/i32 during a>.(Iterable).IteratorType(b)>.(Kk).X";
    private const string Di = "struct Di<T>\n    Self is Hh\n    T is Iterable\n    associate Hh.Ih is T.(Iterable).IteratorType(static)\n";

    // The shapes of ADefinitionChoosesThePathsOnceAndEachUseOwesItsChoice: an input of evidence with two paths in a function (Fw), a requirement
    // and its implementation (Kw, Mw), a method (Gw), a Closure (Cw) and a nested function (Nw), and a use's value (Wpq).
    private const string Ww = "w: Option<Bp<Op<Tw{t}>>>";
    private const string Both = "    origin p outlives q\n    origin q outlives p\n";
    private const string Wpq = "    let " + Ww + " = .None\n        origin t.a == p\n        origin t.b == q\n";
    private const string Fw = "func f(" + Ww + ", x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n    origin t.a == u\n    origin t.b == v\n    return x\n";
    private const string Mw = "func m(self: ref/Self, " + Ww + ", x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n        origin t.a == u\n        origin t.b == v\n";
    private const string Kw = "contract Kw\n    " + Mw;
    private const string Gw = "struct Gw {a, b}\n    public let k: ref/i32 during a\n    public var o: ref/i32 during b\n    public init(k: ref/i32 during a, o: ref/i32 during b)\n        self.k = k\n        self.o = o\n    public func put(self: uniq/Self, " + Ww + ") -> ()\n        origin t.a == a\n        origin t.b == b\n        self.o = self.k\n";
    private const string Cw = "func [] (v: Option<Bp<Op<Tw{s}>>>, z: ref/i32 during s.a) -> ref/i32 during s.b => z\n";
    private const string Nw = "    func n(" + Ww + ", z: ref/i32 during u) -> ref/i32 during q\n        origin t.a == u\n        origin t.b == q\n        return z\n";

    // S{a, b} is K, which Pj's binding of X uses, needs `a outlives b`; what a block of ASpecificationHoldsByWhatEachPathThatItSpecifiesGives writes, each E one Type, and the
    // specification that needs the relation, at the Type's level or in a block.
    private const string Fixing = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct S {a, b}\n    Self is K\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n" +
        "    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\ncontract Q\n    associate X\nstruct Pj<Y>\n    Self is Q when Y is K\n        associate Q.X is i32\n    public let y: Option<Y>\ncontract Mt\n";

    private const string Bare = "        associate Ds.E is Option<i32>\n";
    private const string Gives = "        associate Ds.E is Option<i32> and Option<Pj<S{v}>.(Q).X>\n            origin v.a == a\n            origin v.b == b\n";
    private const string Part = "        associate Ds.E is Option<i32> and Option<Pj<S{v}>.(Q).X>\n            origin v.a == a\n            origin v.b == m\n";
    private const string At = "        origin r.a == a\n        origin r.b == (b and step)\n";
    private const string Level = "    associate Ds.El(step) is S{r}\n" + At;
    private const string InBlock = "        associate Ds.El(step) is S{r}\n            origin r.a == a\n            origin r.b == (b and step)\n";

    // Z{a} is Conv needs `a outlives static`.
    private const string Z = "struct Z {a}\n    Self is Conv\n    associate Conv.In is ref/i32 during a\n    associate Conv.Out is ref/i32 during static\n    associate Conv.Wit is Option<ref/(ref/i32 during a) during static>\n    public let x: Option<ref/i32 during a>\n" +
        "    public func cv(x: ref/i32 during a, w: Option<ref/(ref/i32 during a) during static>) -> ref/i32 during static => x\n    public func wt() -> Option<ref/(ref/i32 during a) during static> => .None\n";

    private const string Replaced = "    a = [9, 9, 9, 9]\n";
    private const string Used = "    Console.writeLine(\"\\(r@follow)\")\n";
    private const string Wr = "contract Z\n    func z(self: ref/Self) -> i32\nfunc gz<T>(t: ref/T) -> i32\n    T is Z\n    return 0\nstruct Wr<W> {w}\n    public let v: ref/W during w\n    Self is Z when W is ";

    // S{a} is Ks needs `a outlives static`; Wt and Gk1 are the Fields of a Wr<T> {i} and an implementation of Gt that uses `T is Ks`.
    private const string Ks = "contract Ks\n    associate Out\n    func mk(self: ref/Self) -> Self.Out\nstruct S {a}\n    Self is Ks\n    public let x: ref/i32 during a\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during static> => .None\ncontract Gt\n    func get(self: ref/Self) -> i32\n";
    private const string Wt = "    public let s: T\n    public let n: Option<ref/i32 during i>\n";
    private const string Gk1 = "    public func get(self: ref/Self) -> i32\n        T is Ks\n        return 0\n";
    private const string Run = "contract Run\n    func run<U>(self: ref/Self, u: ref/U, z: ref/i32 during c) -> i32\n        U is ";
    private const string Runs = "    public func run<U>(self: ref/Self, u: ref/U, z: ref/i32 during c) -> i32\n        U is Ks\n        return 0\n";
    private const string Tb = "struct Tb<B> {b}\n    Self is Ks\n    public let x: Option<ref/i32 during b>\n    public let y: Option<B>\n    public func mk(self: ref/Self) -> Option<ref/B during b> => .None\n";

    // Wq<X, S{v}> is Mark since S{v} is K, which needs `v.a outlives v.b`, or since X is Run, as Wr2's is since X is Rum. Rn is Run and Ro is Rum, each
    // by an implementation that uses `Self.E is Mark`.
    private const string Wq = "contract Mark\ncontract MA: Mark\ncontract MB: Mark\ncontract Run\n    associate E\n    func run<V>(self: ref/Self, v: ref/V) -> i32\n        V is Self.E\ncontract Rum\n    associate E\n    func run<V>(self: ref/Self, v: ref/V) -> i32\n        V is Self.E\n" +
        "struct Wq<X, Y>\n    Self is MA when Y is K\n    Self is MB when X is Run\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Wr2<X, Y>\n    Self is MA when Y is K\n    Self is MB when X is Rum\n    public let x: Option<X>\n    public let y: Option<Y>\n";

    private const string Vs = "        origin v.a == a\n        origin v.b == b\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n";
    private const string Rv = "    public func run<V>(self: ref/Self, v: ref/V) -> i32\n        V is Mark\n        return 0\n";
    private const string Rn = "struct Rn<T> {a, b}\n    Self is Run\n    associate Run.E is ";
    private const string Wo = "Wr2<Ro<T>{i}, S{v}>\n        origin i.a == a\n        origin i.b == b\n";
    private const string Ro = "struct Ro<T> {a, b}\n    Self is Rum\n    associate Rum.E is Wq<Rn<T>{i}, S{v}>\n        origin i.a == a\n        origin i.b == b\n" + Vs + Rv;
    private const string Rur = "contract Rur\n    associate E\n    func run<V>(self: ref/Self, v: ref/V) -> i32\n        V is Self.E\nstruct Wy<X, Y>\n    Self is MA when Y is K\n    Self is MB when X is Rur\n    public let x: Option<X>\n    public let y: Option<Y>\n";
    private const string Kf = "contract Kf\n    associate E\nstruct Hold<X>\n    X is Mark\n    public let x: Option<X>\n";
    private const string Rf = "struct Rn<T> {a, b}\n    Self is Kf\n    associate Kf.E is Fm<T>{v}\n" + Vs;
    private const string Fm = "struct Fm<T> {a, b}\n    public let h: Option<Hold<Wq<Rn<T>{i}, S{v}>>>\n        origin i.a == a\n        origin i.b == b\n" + Vs;
    private const string Xy = "    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n";
    // Wm<S{a, b}> is Mark needs `a outlives b`, and is K9 nothing.
    private const string Wm = "contract Mark\ncontract K9\nstruct Wm<Y>\n    Self is Mark when Y is K\n    Self is K9\n    public let y: Option<Y>\n";
    // Wn<T, S{a, b}> is Mark needs `a outlives b`, and is Nt nothing, where T is K8; of Wm, Nt is Refuted. Fo<X> gives what `X is Mark or Nt` does.
    private const string Wn = "contract Nt\ncontract K8\nstruct T8\n    Self is K8\nstruct Wn<T, Y>\n    Self is Mark when Y is K\n    Self is Nt when T is K8\n    public let t: Option<T>\n    public let y: Option<Y>\nstruct Fo<X>\n    X is Mark or Nt\n    public let x: Option<X>\n";
    private const string NeedDz = "func need<D>(d: ref/D) -> i32\n    D is Dz\n    return 0\nfunc use(s: ref/Bo{t}, x: ref/i32 during p, y: ref/i32 during q) -> i32\n    origin t.a == p\n    origin t.b == q\n";
    private const string Ua = "    public let u: Option<ref/i32 during a>\n" + Rv;

    // SPEC 8.6.3, 15.3.7, 15.6.1 (PLAN G2485): a conformance proves the Types that its implementation's own where clause names, which the
    // implementation's body assumes: from the Type's clauses, the conformance's `when` and the requirement's Constraints. Fail-before on
    // edf248bef: the rows that prove nothing were accepted, and a native lent past its storage.
    [Theory]
    [InlineData("    K is Kid<T>\n    Self is G\n", false)]
    [InlineData("    Self is G when K is Kid<T>\n", false)]
    [InlineData("    K is Kid<T>\n    T is Owned\n    Self is G\n", true)]
    [InlineData("    K is Kid<T>\n    Self is G when T is Owned\n", true)]
    public void AConformanceProvesTheTypesItsImplementationsWhereClauseNames(string clauses, bool valid)
        => Assert.Equal(valid ? string.Empty : "IncompatibleContractImplementation_Kd Self is G", MirBorrowsTest.Records(
            Lent + "contract G\n    func first(self: ref/Self) -> ref/i32 during static\n" +
            $"struct S<T, K>\n    T is Lend\n{clauses}    public var t: T\n    public var k: Option<K>\n    public init(t: T)\n        self.t = t@move\n        self.k = .None\n" +
            "    public func first(self: ref/Self) -> ref/i32 during static\n        K is Mark<ref/T during static>\n        return self.t.lend(.None)\npublic func main() => ()\n"));

    // The same for a requirement's own Type parameters: its Constraints alone prove them.
    [Theory]
    [InlineData("K is Kid<T>", "IncompatibleContractImplementation_Kd Self is G")]
    [InlineData("K is Mark<ref/T during static>", "")]
    public void ARequirementsConstraintsProveTheTypesItsImplementationNames(string constraint, string records)
        => Assert.Equal(records, MirBorrowsTest.Records(
            Lent + $"contract G\n    func first<K, T>(self: ref/Self, k: K, t: ref/T) -> ref/i32 during static\n        T is Lend\n        {constraint}\n" +
            "struct I0\n    Self is G\n    public init() => ()\n    public func first<K, T>(self: ref/Self, k: K, t: ref/T) -> ref/i32 during static\n" +
            "        T is Lend\n        K is Mark<ref/T during static>\n        return t.lend(.None)\npublic func main() => ()\n"));

    // SPEC 8.6.1, 8.6.3, 8.8.3 (PLAN G3021): what the verification of a conformance proves of its implementations by another conformance's evidence is
    // a condition of the conformance, which each use owes: S is Ks needs `a outlives static`, and the verification of Wr proves `T is Ks` by it.
    [Theory]
    [InlineData("a function's clause", "struct Wr<T> {i}\n    Self is Gt when T is S during i\n" + Wt + Gk1)]
    [InlineData("the block that holds the function", "contract Ch: Gt\nstruct Wr<T> {i}\n    Self is Gt when T is Ks\n        public func get(self: ref/Self) -> i32 => 0\n    Self is Ch when T is S during i\n" + Wt)]
    [InlineData("the block that holds a computed Property", "contract Gp\n    property g: i32 has get\ncontract Cp: Gp\nstruct Wr<T> {i}\n    Self is Gp when T is Ks\n        public computed g: i32\n            get() -> i32 => 0\n    Self is Cp when T is S during i\n" + Wt, "Gp")]
    [InlineData("an enum", "enum Wr<T> {i}\n    Self is Gt when T is S during i\n    Has(T, Option<ref/i32 during i>)\n" + Gk1)]
    [InlineData("a base's conformance", "open struct Bs<T> {i}\n    Self is Gt when T is S during i\n" + Wt + Gk1 + "struct Wr<T> {i}: Bs<T>{b}\n    origin b.i == i\n")]
    public void AConformanceOwesWhatItsImplementationsUseAsEvidence(string form, string declarations, string contract = "Gt")
    {
        foreach (var given in new[] { false, true })
        {
            var source = Ks + declarations + $"func need<V>(v: ref/V) -> i32\n    V is {contract}\n    return 0\n" +
                $"func use(w: ref/Wr<S during p>{{u}}, x: ref/i32 during p) -> i32\n    origin u.i == p\n{(given ? "    origin p outlives static\n" : string.Empty)}    return need(w)\n";
            OriginRelationDiagnosticTest.AssertRecords(form, source, given ? string.Empty : "UnprovenOriginRelation_Kd need(w)", null);
        }
    }

    // SPEC 8.6.1: "A condition on an Origin that a requirement itself introduces is not published: the requirement's premises must prove it", 8.6.3: of
    // a clause of the implementation and of the block that holds it alike, whatever names the Origin: S{c} is Ks needs `c outlives static`, Tb<B>{d}
    // needs `OwnedOrigins(B) outlives d`.
    [Theory]
    [InlineData("a clause", Run + "S during c\n~struct R\n    Self is Run\n" + Runs, "        origin c outlives static\n")]
    [InlineData("another conformance's block", "contract Run<A>\n    func run(self: ref/Self, a: ref/A, z: ref/i32 during c) -> i32\n        A is S during c\n~contract Ot\nstruct R<T>\n    Self is Ot when T is Ks\n        public func run(self: ref/Self, a: ref/T, z: ref/i32 during c) -> i32 => 0\n    Self is Run<T>\n    public let n: Option<T>\n", "        origin c outlives static\n")]
    [InlineData("two of the call's", Tb + "contract Run<A>\n    func run(self: ref/Self, a: ref/A, z: (ref/i32 during c, ref/i32 during d)) -> i32\n        A is Tb<ref/i32 during c> during d\n~contract Ot\nstruct R<T>\n    Self is Run<T>\n    Self is Ot when T is Ks\n        public func run(self: ref/Self, a: ref/T, z: (ref/i32 during c, ref/i32 during d)) -> i32 => 0\n    public let n: Option<T>\n", "        origin c outlives d\n")]
    [InlineData("a Type parameter's", "struct Tw<X>\n    Self is Ks\n    public let x: X\n    public func mk(self: ref/Self) -> Option<ref/X during static> => .None\ncontract Run\n    func run<U, V>(self: ref/Self, u: ref/U, v: Option<V>) -> i32\n        U is Tw<V>\n~struct R\n    Self is Run\n    public func run<U, V>(self: ref/Self, u: ref/U, v: Option<V>) -> i32\n        U is Ks\n        return 0\n", "        V is Owned\n")]
    [InlineData("what an ancestor's reference needs of a Type parameter", "contract Mark<E>\ncontract Kid<E> : Mark<ref/E during static>\nstruct Kk<T>\n    Self is Kid<T>\n    public let n: Option<T>\ncontract Hj\n    associate J\ncontract Run\n    func run<X, U>(self: ref/Self, x: ref/X, u: ref/U) -> i32\n        U is Kk<X>\n~struct R\n    Self is Run\n    public func run<X, U>(self: ref/Self, x: ref/X, u: ref/U) -> i32\n        U is Kk<X>\n        U is Kid<X>\n        return 0\n", "        X is Owned\n")]
    [InlineData("what it needs of a projection", "contract Mark<E>\ncontract Kid<E> : Mark<ref/E during static>\nstruct Kk<T>\n    Self is Kid<T>\n    public let n: Option<T>\ncontract Hj\n    associate J\ncontract Run\n    func run<X, U>(self: ref/Self, x: ref/X, u: ref/U) -> i32\n        X is Hj\n        U is Kk<X.J>\n~struct R\n    Self is Run\n    public func run<X, U>(self: ref/Self, x: ref/X, u: ref/U) -> i32\n        X is Hj\n        U is Kk<X.J>\n        U is Kid<X.J>\n        return 0\n", "        X.J is Owned\n")]
    [InlineData("a binding set's", Run + "S{k}\n        origin k.a outlives c\n~struct R\n    Self is Run\n" + Runs, "        origin k.a outlives static\n")]
    public void ARequirementProvesWhatItsImplementationUsesAsEvidenceOverAnyOtherOrigin(string form, string declarations, string clause)
    {
        foreach (var given in new[] { string.Empty, clause })
        {
            var source = Ks + declarations.Replace("~", given, StringComparison.Ordinal);
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "IncompatibleContractImplementation_Kd Self is Run" + (declarations.Contains("Run<T>", StringComparison.Ordinal) ? "<T>" : string.Empty), null);
        }
    }

    // SPEC 8.3.3, 8.6.1 (PLAN G3021): a conformance is no evidence for itself, not at other Origins (the use would owe `q outlives p` too) nor at a
    // taller Type, and conformances that rest on each other free no path of each other, whatever the order of the declarations. Each is read with its own
    // verification held pending: what the other proves through it alone is no evidence, and adds no condition ("its own condition", "at swapped Origins":
    // Ro owes `b outlives a` only through Rn). Two that wait for each other alone then take away nothing that rests on it ("a circle within").
    [Theory]
    [InlineData("a family's clause", "contract Rf\n    associate El(e) is Mark\nstruct Rn<T> {a, b}\n    Self is Rf\n    associate Rf.El(e) is Wq<Rn<T>{i}, S{v}>\n        origin i.a == a\n        origin i.b == b\n" + Vs, "Rf")]
    [InlineData("a binding's formation", Kf + "struct Rn<T> {a, b}\n    Self is Kf\n    associate Kf.E is Hold<Wq<Rn<Rn<T>{j}>{i}, S{v}>>\n        origin i.a == a\n        origin i.b == b\n        origin j.a == a\n        origin j.b == b\n" + Vs, "Kf")]
    [InlineData("an implementation's Constraint", Rn + "Wq<Rn<T>{i}, S{v}>\n        origin i.a == a\n        origin i.b == b\n" + Vs + Rv)]
    [InlineData("at other Origins", Rn + "Wq<Rn<T>{i}, S{v}>\n        origin i.a == b\n        origin i.b == a\n" + Vs + Rv)]
    [InlineData("two conformances", Rn + Wo + Vs + Rv + Ro)]
    [InlineData("two, the other first", Ro + Rn + Wo + Vs + Rv)]
    [InlineData("three conformances", Rn + Wo + Vs + Rv + Rur + "struct Ro<T> {a, b}\n    Self is Rum\n    associate Rum.E is Wy<Rt<T>{i}, S{v}>\n        origin i.a == a\n        origin i.b == b\n" + Vs + Rv + "struct Rt<T> {a, b}\n    Self is Rur\n    associate Rur.E is Wq<Rn<T>{i}, S{v}>\n        origin i.a == a\n        origin i.b == b\n" + Vs + Rv)]
    [InlineData("two, the other by its own condition too", Rn + Wo + Vs + Rv + "struct Wz<X, Y>\n    Self is MB when X is Run, Y is K\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Ro<T> {a, b}\n    Self is Rum\n    associate Rum.E is Wz<Rn<T>{i}, S{v}>\n        origin i.a == a\n        origin i.b == b\n        origin v.a == b\n        origin v.b == a\n" + Xy + Rv)]
    [InlineData("two, the other at swapped Origins", Rn + Wo + Vs + Rv + "struct Wx<X>\n    Self is MB when X is Run\n    public let x: Option<X>\nstruct Ro<T> {a, b}\n    Self is Rum\n    associate Rum.E is Wx<Rn<T>{i}>\n        origin i.a == b\n        origin i.b == a\n" + Xy + Rv)]
    [InlineData("an ancestor's by its child's", "contract Chi: Run\n    associate F\nstruct Wc<X, Y>\n    Self is MA when Y is K\n    Self is MB when X is Chi\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Rn<T> {a, b}\n    Self is Chi\n    associate Chi.F is i32\n    associate Run.E is Wc<Rn<T>{i}, S{v}>\n        origin i.a == a\n        origin i.b == b\n" + Vs + Rv)]
    [InlineData("a circle within", Kf + "contract Kz\n    associate E\nstruct Wz<X, Y, Z>\n    Self is MA when X is Kz\n    Self is MB when Y is Kf, Z is K\n    public let x: Option<X>\n    public let y: Option<Y>\n    public let z: Option<Z>\n" + Rf + "struct Rz<T> {a, b}\n    Self is Kz\n    associate Kz.E is Fm<T>{v}\n" + Vs + "struct Fm<T> {a, b}\n    public let h: Option<Hold<Wz<Rz<T>{i}, Rn<T>{j}, S{v}>>>\n        origin i.a == a\n        origin i.b == b\n        origin j.a == a\n        origin j.b == b\n" + Vs, "Kf")]
    [InlineData("a conformance and a formation", Kf + Rf + Fm, "Kf")]
    [InlineData("a formation and a conformance", Kf + Fm + Rf, "Kf")]
    public void ConformancesThatRestOnEachOtherFreeNone(string form, string declarations, string contract = "Run")
    {
        foreach (var given in new[] { false, true })
        {
            var source = S + Wq.Replace("X is Run", $"X is {contract}", StringComparison.Ordinal) + declarations +
                $"func need<V>(v: ref/V) -> i32\n    V is {contract}\n    return 0\nfunc use(s: ref/Rn<i32>{{t}}, x: ref/i32 during p, y: ref/i32 during q) -> i32\n    origin t.a == p\n    origin t.b == q\n{(given ? "    origin p outlives q\n" : string.Empty)}    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords(form, source, given ? string.Empty : "UnprovenOriginRelation_Kd need(s)", null);
        }
    }

    // SPEC 8.3.3, 8.6.1, 8.9.2 (PLAN G3021): a path that owes nothing at the complete Type that is used frees the others, though another path of its
    // conformance, or the same at another Type, rests on what is verified (`free`); one that rests on it frees nothing (`bound`). A circle's own
    // condition, once it stands, frees what is outside it where its Origins meet it.
    [Theory]
    [InlineData("one Type's two paths", "struct Ro<T> {a}\n    Self is Cx when T is Lf\n        associate E is T\n    Self is Cy when T is Wr2<Ro<~> during a, S during a>\n        associate E is T\n    public let t: Option<T>\n" + Ua, "Leaf", "i32", "Ro<Wr2<Ro<~> during p, S during p>>", "Rum")]
    [InlineData("another Type's two paths", "struct Rn<T> {a}\n    Self is Run\n    associate Run.E is Wr2<Ro<~> during a, S during a>\n" + Ua + "struct Ro<T> {a}\n    Self is Cx when T is Mark\n        associate E is T\n    Self is Cy when T is Wq<Rn<i32> during a, S during a>\n        associate E is T\n    public let t: Option<T>\n" + Ua, "Leaf", "Wq<Rn<i32> during a, S during a>", "Rn<i32>")]
    [InlineData("a clause's two paths", "contract Rk: Run\n    associate F is Mark\nstruct Wk<X, Y>\n    Self is MA when Y is Ks\n    Self is MB when X is ~\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Rn<T> {a}\n    Self is Rk\n    associate Run.E is Leaf\n    associate Rk.F is Wk<Rn<T> during a, S during a>\n" + Ua, "Run", "Rk", "Rn<i32>", "Rk")]
    [InlineData("a reader of a circle", "struct Rn<T> {a}\n    Self is Run\n    associate Run.E is Wr2<Ro<T> during ~, S during a>\n" + Ua + "struct Ro<T> {a}\n    Self is Rum\n    associate Rum.E is Wr2<Ro<T> during a, S during a>\n" + Ua, "static", "a", "Rn<i32>")]
    public void APathThatOwesNothingWhereItIsUsedFreesTheOthers(string form, string declarations, string free, string bound, string type, string contract = "Run")
    {
        foreach (var (part, given) in new[] { (free, string.Empty), (bound, string.Empty), (bound, "    origin p outlives static\n") })
        {
            var source = Ks + Wq.Replace("Y is K\n", "Y is Ks\n", StringComparison.Ordinal) + "contract Cx: Rum\ncontract Cy: Rum\ncontract Lf: Mark\nstruct Leaf\n    Self is Lf\n    public let n: i32\n" + declarations.Replace("~", part, StringComparison.Ordinal) +
                $"func need<V>(v: ref/V) -> i32\n    V is {contract}\n    return 0\nfunc use(s: ref/({type.Replace("~", part, StringComparison.Ordinal)} during p), x: ref/i32 during p) -> i32\n{given}    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {part} {given}", source, part == bound && given.Length == 0 ? "UnprovenOriginRelation_Kd need(s)" : string.Empty, null);
        }
    }

    // SPEC 8.3.3, 8.6.1, 8.9.2 (PLAN G3021): Rr's requirement needs `c outlives static` or that Ry is Rum, Ry's that or that Rr is Run: conditions on an
    // Origin of the call, which each requirement proves. Where Ry's states it, Ry stands without Rr and frees it; where none does, neither frees the
    // other. The order of the two structs decides nothing.
    [Theory]
    [InlineData("", "", false)]
    [InlineData("", "        origin c outlives static\n", true)]
    [InlineData("        origin c outlives static\n", "", true)]
    [InlineData("        origin c outlives static\n", "        origin c outlives static\n", true)]
    public void ARequirementIsReadInNoOrderOfTheConformances(string run, string rum, bool proven)
    {
        static string Choice(string name, string contract) => $"struct {name}<X, Y>\n    Self is MA when Y is Ks\n    Self is MB when X is {contract}\n    public let x: Option<X>\n    public let y: Option<Y>\n";
        static string Requirement(string name, string use, string given) => $"contract {name}\n    func run<U>(self: ref/Self, u: ref/U, z: ref/i32 during c) -> i32\n        U is {use}\n{given}";
        static string Struct(string name, string contract) => $"struct {name}\n    Self is {contract}\n    public let n: i32\n    public func run<U>(self: ref/Self, u: ref/U, z: ref/i32 during c) -> i32\n        U is Mark\n        return 0\n";
        var head = Ks + "contract Mark\ncontract MA: Mark\ncontract MB: Mark\n" + Requirement("Run", "Wq<Ry, S during c>", run) + Requirement("Rum", "Wy<Rr, S during c>", rum) + Choice("Wq", "Rum") + Choice("Wy", "Run");
        var (rr, ry, failed) = (Struct("Rr", "Run"), Struct("Ry", "Rum"), "IncompatibleContractImplementation_Kd Self is ");
        OriginRelationDiagnosticTest.AssertRecords($"{run} {rum}", head + rr + ry, proven ? string.Empty : $"{failed}Rum; {failed}Run", null);
        OriginRelationDiagnosticTest.AssertRecords($"{run} {rum}, Ry first", head + ry + rr, proven ? string.Empty : $"{failed}Rum; {failed}Run", null);
    }

    // SPEC 8.6.3, 15.6.5 (PLAN G3021, G2957): a condition that an implementation uses is read in the comparison with its requirement, whose own pair t/
    // is not the Type's s/: y's layer gives `c outlives d` where t is a borrow, which proves what Qs<t/V> needs there and nothing of what Qs<s/T> does.
    [Theory]
    [InlineData("A", "t/(ref/i32 during c) during d", "", false)]
    [InlineData("A", "t/(ref/i32 during c) during d", "        origin c outlives d\n", true)]
    [InlineData("t/V", "t/(ref/i32 during c) during d", "", true)]
    [InlineData("t/V", "i32", "", false)]
    public void ARequirementsPairIsNotTheConformingTypes(string pair, string layer, string given, bool proven)
    {
        var signature = $"    public func run<U, t/V>(self: ref/Self, u: ref/U, v: Option<t/V>, y: {layer}, z: (ref/i32 during c, ref/i32 during d)) -> i32\n        t is owner or ref\n        U is ";
        var source = "contract Kn\n    associate N\nstruct Qs<s/T> {a, b}\n    Self is Kn\n    associate Kn.N is Option<ref/(s/i32 during a) during b>\n    public let t: Option<s/T>\n" +
            "    public let v: ref/i32 during a\n    public let w: ref/i32 during b\ncontract Run<A>\n" +
            $"{signature.Replace("public ", string.Empty, StringComparison.Ordinal)}Qs<{pair}>{{i}}\n        origin i.a == c\n        origin i.b == d\n{given}" +
            $"struct R<s/T>\n    s is owner or ref\n    Self is Run<s/T>\n    public let n: Option<s/T>\n{signature}Kn\n        return 0\n";
        OriginRelationDiagnosticTest.AssertRecords($"{pair} {layer} {given}", source, proven ? string.Empty : "IncompatibleContractImplementation_Kd Self is Run<s/T>", null);
    }

    // The same of a condition of the conformance, which each use owes in the numbers of the Type's own pairs: R<i32> owes `p outlives static`, which the
    // requirement's t/ needs where it is a borrow, though its own s/ is an owner there.
    [Theory]
    [InlineData("", false)]
    [InlineData("    origin p outlives static\n", true)]
    public void AConditionOfARequirementsPairIsOwedAtEachUse(string given, bool proven)
    {
        const string Signature = "func run<U, t/V>(self: ref/Self, u: ref/U, v: Option<t/V>) -> i32\n        t is owner or ref\n        U is ";
        const string Source = "contract Kn\n    associate N\nstruct Qy<s/T, X>\n    s is owner or ref\n    Self is Kn\n    associate Kn.N is Option<s/X during static>\n    public let t: Option<s/T>\n    public let x: Option<X>\n" +
            $"contract Run\n    {Signature}Qy<t/V, Self>\nstruct R<s/T> {{a}}\n    Self is Run\n    public let n: Option<s/T>\n    public let q: ref/i32 during a\n    public {Signature}Kn\n        return 0\n" +
            "struct Hold<D>\n    D is Run\n    public let d: Option<D>\nfunc use(x: ref/i32 during p) -> i32\n";
        OriginRelationDiagnosticTest.AssertRecords(given, $"{Source}{given}    let h: Option<Hold<R<i32>{{k}}>> = .None\n        origin k.a == p\n    return 0\n", proven ? string.Empty : "UnprovenOriginRelation_Kd Option<Hold<R<i32>{k}>>", null);
    }

    // The owner case of a pair is numbered the same way (3.5.2; PLAN G2957): the requirement's Qo<w/W, Self> needs the Copy of `P<Self>`'s holder where w is an
    // owner, so R<s, r> owes `p outlives static` where the binder that it gives for w is one, whatever the other is, and nothing where that is a borrow.
    [Theory]
    [InlineData("w/W", "i32, ref/i32 during static", false)]
    [InlineData("w/W", "ref/i32 during static, i32", true)]
    [InlineData("x/Y", "i32, ref/i32 during static", true)]
    [InlineData("x/Y", "ref/i32 during static, i32", false)]
    [InlineData("t/V", "ref/i32 during static, ref/i32 during static", false)]
    public void AConditionOfAnOwnerCaseIsOwedInTheCaseOfTheTypesOwnPair(string pair, string arguments, bool proven)
    {
        const string Signature = "func run<U, t/V>(self: ref/Self during m, u: ref/U, v: Option<t/V>) -> i32\n        t is owner or ref\n";
        var source = CopyOwners + "struct Qo<s/T, X> {c}\n    s is owner or ref\n    Self is Kn\n    associate Kn.N is Option<Wc<s/Q<P<X> during static> during c>>\n    public let t: Option<s/T>\n    public let x: Option<X>\n    public let e: ref/i32 during c\n" +
            $"contract Run<w/W, x/Y>\n    {Signature}        w is owner or ref\n        x is owner or ref\n        U is Qo<{pair}, Self>{{i}}\n        origin i.c == m\n" +
            $"struct R<s/T, r/M> {{a}}\n    s is owner or ref\n    r is owner or ref\n    Self is Run<s/T, r/M>\n    public let n: Option<s/T>\n    public let o: Option<r/M>\n    public let q: ref/i32 during a\n    public {Signature}        U is Kn\n        return 0\n" +
            $"struct Hold<D, X, Y>\n    D is Run<X, Y>\n    public let d: Option<D>\nfunc use(x: ref/i32 during p) -> i32\n    let h: Option<Hold<R<{arguments}>{{k}}, {arguments}>> = .None\n        origin k.a == p\n    return 0\n";
        OriginRelationDiagnosticTest.AssertRecords($"{pair}, {arguments}", source, proven ? string.Empty : $"UnprovenOriginRelation_Kd Option<Hold<R<{arguments}>{{k}}, {arguments}>>", null);
    }

    // SPEC 8.3.3, 15.3.5 (PLAN G3021): `TB<.., S during a> is Pb` rests on `TA<..> is Pa` and that on it. What the walk of one of them left out for
    // the other is read anew once that walk ends, so the order of two clauses decides nothing: Fm needs both Origins to outlive `static` where Y
    // is S, and neither where Y is Fr, which frees the first path of TA.
    [Theory]
    [InlineData("    X is Pc\n    Y is Pb\n")]
    [InlineData("    Y is Pb\n    X is Pc\n")]
    public void TheOrderOfTwoClausesDecidesNothing(string clauses)
    {
        foreach (var (y, given, records) in new[] { ("S during b", "    origin p outlives static\n", "UnprovenOriginRelation_Kd Option<Fm{t}>"), ("S during b", "    origin p outlives static\n    origin q outlives static\n", string.Empty), ("Fr", string.Empty, string.Empty) })
        {
            var source = Ks + "struct Fr\n    Self is Ks\n    public let n: i32\n    public func mk(self: ref/Self) -> i32 => 0\ncontract Src\n    associate F\n" + string.Concat(new[] { "Pa", "Pb", "Pc" }.Select(static x => $"contract {x}\ncontract {x}1: {x}\ncontract {x}2: {x}\n")) +
                string.Concat(new[] { ("TA", "Pa1 when Y is Ks", "Pa2 when X is Src, X.(Src).F is Pb"), ("TB", "Pb1 when Y is Ks", "Pb2 when X is Pa"), ("TC", "Pc1 when Y is Copy", "Pc2 when X is Pa") }.Select(static x => $"struct {x.Item1}<X, Y>\n    Self is {x.Item2}\n    Self is {x.Item3}\n    public let x: Option<X>\n    public let y: Option<Y>\n")) +
                "struct Sx<Y> {a}\n    Self is Src\n    associate Src.F is TB<TA<Sx<Y> during a, Y>, S during a>\n    public let y: Option<Y>\n    public let u: Option<ref/i32 during a>\n" +
                $"struct Hold2<X, Y>\n{clauses}    public let x: Option<X>\n    public let y: Option<Y>\nstruct Fm {{a, b}}\n    public let h: Option<Hold2<TC<TA<Sx<{y}> during a, {y}>, i32>, TB<TA<Sx<{y}> during a, {y}>, S during a>>>\n    public let u: Option<ref/i32 during a>\n    public let w: Option<ref/i32 during b>\n" +
                $"func use(x: ref/i32 during p, y: ref/i32 during q) -> i32\n{given}    let w: Option<Fm{{t}}> = .None\n        origin t.a == p\n        origin t.b == q\n    return 0\n";
            OriginRelationDiagnosticTest.AssertRecords($"{clauses} {y} {given}", source, records, null);
        }
    }

    // SPEC 8.6.1 "Every use of the conformance as evidence, directly or indirectly": each use owes `p outlives q`, one record at `use` where
    // nothing proves it, and none where the caller states it. `body` begins with its function's further clauses.
    [Theory]
    [InlineData("a bound", S + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("a premise passed on", S + G + "func g1<U>(u: ref/U) -> i32\n    U is K\n    return g(u)\n", OnS, "    return g1(s)\n", "g1(s)")] // the generic body owes nothing
    [InlineData("a parent's path", K + "contract J: K\n    func j(self: ref/Self) -> i32\nstruct S {a, b}\n    Self is J\n" + Fields + Members + "    public func j(self: ref/Self) -> i32 => 0\n" + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("an inherited conformance", K + "open struct B {a, b}\n    Self is K\n" + Fields + Members + "struct S {a, b}: B{v}\n    origin v.a == a\n    origin v.b == b\n    public init(x: ref/i32 during a, y: ref/i32 during b): base(x, y) => ()\n" + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("a conditional conformance", S + G + Op + "    Self is K when T is K\n        associate K.Item is i32\n        public func mk(self: ref/Self) -> i32 => 0\n        public func num(self: ref/Self) -> i32 => 0\n", "s: ref/Op<Op<S{t}>>", "    return g(s)\n", "g(s)")] // through two conditions
    [InlineData("a condition of several atoms", S + "contract H\n    func h(self: ref/Self) -> i32\nstruct Op<T, U> {o}\n    Self is H when T is K, U is K\n        public func h(self: ref/Self) -> i32 => 0\n    public let v: ref/(Option<T>, Option<U>) during o\nfunc gh<T>(t: ref/T) -> i32\n    T is H\n    return 0\n", "x: ref/i32, y: ref/i32, s: ref/Op<S{u}, S{t}>", "    origin u.a == x\n    origin u.b == y\n    origin x outlives y\n    return gh(s)\n", "gh(s)")] // both atoms' evidence publishes
    [InlineData("a conditional member", S + Op + "    public func two(self: ref/Self) -> i32\n        T is K\n        return self.v.num()\n", OnOp, "    return s.two()\n", "s.two()")]
    [InlineData("a conditional Property read", S + "contract H\n    property pr: i32 has get\n" + Op + "    Self is H when T is K\n        public computed pr: i32\n            get() -> i32 => self.v.num()\n", OnOp, "    return s.pr\n", "s.pr")]
    [InlineData("a conditional Property write", S + "contract H\n    property pr: i32 has get, set\n" + Op + "    Self is H when T is K\n        public computed pr: i32\n            get() -> i32 => self.v.num()\n            set(value: i32) -> () => ()\n", "s: uniq/Op<S{t}>", "    s.pr = 1\n    return 0\n", "s.pr")]
    [InlineData("a function taken as a value", S + G, OnS, "    let c = g<S{u}>\n        origin u.a == p\n        origin u.b == q\n    return c(s)\n", "g<S{u}>")] // later calls of the value owe nothing more
    [InlineData("a Callable argument", S + G + "func ap<F, X>(f: F, x: ref/X) -> i32\n    F is Callable<(ref/X) -> i32>\n    return f(x)\n", OnS, "    return ap(g, s)\n", "g")]
    [InlineData("a written projection", S, OnS, "    let w: Option<(S{u}).(K).Item> = .None\n        origin u.a == p\n        origin u.b == q\n    return 0\n", "(S{u}).(K).Item")]
    [InlineData("a loop", S + "struct Cn\n    Self is Iterator\n    public init() => ()\n    public func next(self: uniq/Self) -> Option<i32> => .None\n" + Op + "    Self is IntoIterable when T is K\n        associate IntoIterable.IteratorType is Cn\n        public func intoIterator(self: Self) -> Cn => Cn.init()\n", "s: Op<S{t}>", "    for e in s@move => ()\n    return 0\n", "for e in s@move => ()")]
    [InlineData("an operator", S + Op + "    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\n", OnOp, "    return s + 1\n", "s + 1")]
    [InlineData("a composed comparison", S + Op + "    Self is Equatable when T is K\n        public func equals(self: ref/Self, other: ref/Self) -> bool => true\n", "s: ref/(Op<S{t}>, i32)", "    let w = s@follow == s@follow\n    return 0\n", "s@follow == s@follow")]
    [InlineData("an index", S + Op + "    Self is Indexable<i32> when T is K\n        public func index(self: ref/Self, key: ref/i32) -> ref/i32 during self\n            return $abort(\"no\")\n", OnOp, "    let w = s[0]\n    return 0\n", "s[0]")]
    [InlineData("an index by a specification that writes a projection", K + "struct S {a, b}\n    Self is K\n    Self is Indexable<i32>\n    associate Indexable<i32>.Element is Self.(K).Item\n" + Fields + Members + "    public func index(self: ref/Self, key: ref/i32) -> ref/Option<ref/(ref/i32 during a) during a> during self => $abort(\"no\")\n", OnS, "    let w = s[0]@ref\n    return 0\n", "s[0]")] // PLAN G3032: no Type of the implementation's result names the condition
    [InlineData("a formatting write", S + Op + "    Self is Utf8Format when T is K\n        public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => .Ok(())\n", OnOp, "    Console.writeLine(\"\\(s@follow)\")\n    return 0\n", "\"\\(s@follow)\"")]
    [InlineData("a premise that the reference supplies", S + G + "contract Use<E>\n    E is K\n    func tag(self: ref/Self) -> i32\nstruct Us {a, b}\n    Self is Use<S{v}>\n    origin v.a == a\n    origin v.b == b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public func tag(self: ref/Self) -> i32 => 0\nfunc h<T, E>(t: ref/T, e: ref/E) -> i32\n    T is Use<E>\n    return g(e)\n", OnS + ", u: ref/Us{w}", "    origin w.a == p\n    origin w.b == q\n    return h(u, s)\n", "h(u, s)")] // Use<E> has no associated Type of its own
    [InlineData("a requirement on an associated Type", S + G + "contract E\n    associate Elem is K\n    func el(self: ref/Self) -> ref/Self.Elem\nstruct Hd {c, d}\n    Self is E\n    associate E.Elem is S{r}\n        origin r.a == c\n        origin r.b == d\n    public let s: S{r}\n        origin r.a == c\n        origin r.b == d\n    public func el(self: ref/Self) -> ref/S{r}\n        origin r.a == c\n        origin r.b == d\n        return self.s@ref\nfunc ge<T>(t: ref/T) -> i32\n    T is E\n    return g(t.el())\n", OnS + ", h: ref/Hd{w}", "    origin w.c == p\n    origin w.d == q\n    return ge(h)\n", "ge(h)")]
    [InlineData("a parent's associated Type that the child fixes to its own", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C: P\n    associate I\n    associate P.V is I\n    func ci(self: ref/Self) -> Self.I\nstruct S {a, b}\n    Self is C\n" + Fields + "    public func pv(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\nfunc gv<T>(t: ref/T) -> i32\n    T is P\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("the same inside a Type", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C: P\n    associate I\n    associate P.V is (I, i32)\n    func ci(self: ref/Self) -> Self.I\nstruct S {a, b}\n    Self is C\n" + Fields + "    public func pv(self: ref/Self) -> (Option<ref/(ref/i32 during a) during b>, i32) => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\nfunc gv<T>(t: ref/T) -> i32\n    T is P\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("a specification that writes a projection", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C\n    associate I\n    func ci(self: ref/Self) -> Self.I\nstruct S {a, b}\n    Self is P\n    Self is C\n    associate P.V is Self.(C).I\n" + Fields + "    public func pv(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\nfunc gv<T>(t: ref/T) -> i32\n    T is P\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("the library's LendingIterator of an Iterator", "struct S {a, b}\n    Self is Iterator\n" + Fields + "    public func next(self: uniq/Self) -> Option<ref/(ref/i32 during a) during b> => .None\nfunc st<I>(it: uniq/I) -> i32\n    I is LendingIterator\n    let z = it.next()\n    return 0\n", "s: uniq/S{t}", "    return st(s)\n", "st(s)")]
    [InlineData("a Type that a premise identifies", S + "func gd<U>(u: ref/U) -> i32\n    U is K\n    return 0\n", OnS + ", u: ref/U", "    U is S{v}\n    origin v.a == p\n    origin v.b == q\n    return gd(u)\n", "gd(u)", "<U>")]
    [InlineData("a Closure's body", S + G, OnS, "    let c = func [s] () -> i32 => g(s)\n    return c()\n", "g(s)")]
    [InlineData("a written specification", K + "struct S {a, b}\n    Self is K\n    associate K.Item is Option<ref/(ref/i32 during a) during b>\n" + Fields + Members + G, OnS, "    return g(s)\n", "g(s)")] // the conformance's, never S's formation (O-820 (B'))
    [InlineData("a Copy", S + Ky, OnKy, "    let c = s\n    return 0\n", "s")] // SPEC 3.5.2, 8.6.1 (the owner's O-828 (A)): no Contract is named where a value is Copied
    [InlineData("an explicit Copy", S + Ky, OnKy, "    let c = s@copy\n    return 0\n", "s")]
    [InlineData("a Copy out of a borrow", S + Ky, "s: ref/Ky<S{t}>", "    let c = s@follow\n    return 0\n", "s@follow")]
    [InlineData("a Copy of a temporary", S + Ky + "func id<T>(t: T) -> T => t@move\n", OnKy, "    let c = id(s@move)@copy\n    return 0\n", "id(s@move)@copy")]
    [InlineData("a Copy into a capture", S + Ky, OnKy, "    let c = func [s] () -> i32 => 0\n    return 0\n", "func [s] () -> i32 => 0")]
    [InlineData("a Consuming call's Copy", S + Ky, OnKy, "    let c = func [s@move] () -> i32\n        let d = s@move\n        return d.n\n    return c()\n", "c")] // SPEC 7.7.3
    [InlineData("a Closure's Copy", S + Ky, OnKy, "    let c = func [s@move] () -> i32 => 0\n    let d = c\n    return 0\n", "c")]
    [InlineData("a Copy in a Closure's body", S + Ky, OnKy, "    let c = func [s@move] () -> i32\n        let d = s\n        return 0\n    return c()\n", "s")]
    [InlineData("a Tuple's Copy", S + Ky, OnKy, "    let c = (s@move, 1)\n    let d = c\n    return 0\n", "c")]
    [InlineData("a library Type's conditional Copy", S + Ky, "s: Option<Ky<S{t}>>", "    let c = s\n    return 0\n", "s")]
    [InlineData("a fill", S + Ky, OnKy, "    let c = [3 of s@move]\n    return 0\n", "[3 of s@move]")]
    [InlineData("a pair layer's owner case", S + Ky, "s: r/Ky<S{t}>, n: r/U", "    r is value or valueborrow\n    let c = s\n    return 0\n", "s", "<r/U>")]
    [InlineData("a Copy that rests on a Field's", S + Ky + Hd, "s: Hd{t}", "    let c = s\n    return 0\n", "s")]
    [InlineData("a standard getter's Copy", S + Ky + Vw, "s: Sv{t}", "    return get(s@ref)\n", "get(s@ref)")]
    public void EveryUseOfAConformanceOwesItsOriginConditions(string form, string declarations, string inputs, string body, string use, string slots = "")
    {
        foreach (var given in new[] { false, true })
        {
            var head = new StringBuilder(declarations).Append("func k").Append(slots).Append("(p: ref/i32, q: ref/i32, ").Append(inputs).Append(") -> i32\n    origin t.a == p\n    origin t.b == q\n");
            if (given)
            {
                head.Append("    origin p outlives q\n");
            }

            OriginRelationDiagnosticTest.AssertRecords(form, head.Append(body).ToString(), given ? string.Empty : $"UnprovenOriginRelation_Kd {use}", null);
        }
    }

    // SPEC 8.8.2, 8.9.2, 15.2.3 (PLAN G2794): p's Type is a region of the body until its last use, so where the use stands `T is Owned` is Unknown, and the Final
    // check proves it. The use owes what the path leaves all the same: `q outlives static`.
    [Theory]
    [InlineData("a bound", "", "    let w = QQ.init(p, x)\n    return up(w@ref)\n", "up(w@ref)")]
    [InlineData("a local borrow", "", "    let w = QQ.init(p, x)\n    let i = w@ref\n    return up(i)\n", "up(i)")]
    [InlineData("a formation", "struct Bo<S>\n    S is Kz\n    public let s: S\n    public init(s: S) => self.s = s@move\n    public func esc(self: ref/Self) -> ref/i32 during static => self.s.mk()\n", "    let b = Bo.init(QQ.init(p, x))\n    return b.esc()\n", "Bo.init(QQ.init(p, x))")]
    [InlineData("a conditional member", "contract Any\nstruct QM<S>\n    Self is Any when S is Kz\n        public func esc(self: ref/Self) -> ref/i32 during static => self.s.mk()\n    public let s: S\n    public init(s: S) => self.s = s@move\n", "    let b = QM.init(QQ.init(p, x))\n    return b.esc()\n", "b.esc()")]
    [InlineData("a condition of a condition", "struct Tw<S>\n    Self is Kz when S is Kz\n        associate Kz.W is i32\n        public func mk(self: ref/Self) -> ref/i32 during static => self.s.mk()\n    public let s: S\n    public init(s: S) => self.s = s@move\n", "    let b = Tw.init(QQ.init(p, x))\n    return up(b@ref)\n", "up(b@ref)")]
    [InlineData("a Closure's body", "", "    let w = QQ.init(p, x)\n    let c = func [w@move] () -> ref/i32 during static => up(w@ref)\n    return c()\n", "up(w@ref)")]
    [InlineData("a formatting write", "struct Fo<S>\n    Self is Utf8Format when S is Kz\n        public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => .Ok(())\n    public let s: S\n    public init(s: S) => self.s = s@move\n", "    let b = Fo.init(QQ.init(p, x))\n    Console.writeLine(\"\\(b)\")\n    return $abort(\"no\")\n", "\"\\(b)\"")]
    public void AUseWhosePathIsDecidedLaterOwesWhatThePathLeaves(string form, string declarations, string body, string use)
    {
        foreach (var (origin, records) in new[] { ("q", $"UnprovenOriginRelation_Kd {use}"), ("static", string.Empty) })
        {
            OriginRelationDiagnosticTest.AssertRecords($"{form}, {origin}", $"{Late}{declarations}func go(x: ref/i32 during {origin}) -> ref/i32 during static\n{Open}{body}", records, null);
        }
    }

    // A use that the Final check refuses has no path, so it owes nothing of the open one: one record.
    [Theory]
    [InlineData("a body without the premise", "func go<T>(p: Option<T>, x: ref/i32 during q) -> ref/i32 during static\n    let w = QQ.init(p@move, x)\n    return up(w@ref)\n", "UnprovenConstraint_Kd up(w@ref)")]
    [InlineData("an Origin that is not static", "func go(x: ref/i32 during q, y: ref/i32 during j) -> ref/i32 during static\n    let o: Option<ref/i32 during j> = .Some(y)\n    var p = o\n    let w = QQ.init(p, x)\n    return up(w@ref)\n", "UnprovenConstraint_Kd up(w@ref)")]
    [InlineData("a local value's", "func go(x: ref/i32 during q) -> ref/i32 during static\n    let n = 1\n    var p: Option<ref/i32> = .None\n    p = .Some(n@ref)\n    let w = QQ.init(p, x)\n    return up(w@ref)\n", "UnprovenConstraint_Kd up(w@ref)")]
    [InlineData("a part of a written Type", "struct Bo<S>\n    S is Kz\n    public let s: Option<S>\nfunc go(x: ref/i32 during q) -> i32\n    let w: Option<Bo<QQ<ref/i32>{u}>> = .None\n        origin u.a == q\n    return 0\n", "UnprovenConstraint_Kd Bo<QQ<ref/i32>{u}>")]
    public void AUseThatIsRefusedOwesNothingOfAnOpenPath(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, Late + body, records, null);

    // SPEC 8.9.2 (PLAN G2658): the open paths with one open condition are available together, and with them each that is proven where the use stands: nothing is owed where one is
    // free, else the union. Op<T, X, Y> is PA by CA and by CB, and `X is K` needs `a outlives b`, `Y is K` `c outlives d`.
    [Theory]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "a, b", "", "UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "a, b", "a outlives b", "")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "c, d", "", "UnprovenOriginRelation_Kd need(z@ref); UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "c, d", "a outlives b", "")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "c, d", "a outlives b; c outlives d", "")]
    [InlineData("X is K", "T is Owned, Y is K", "c, d", "", "UnprovenOriginRelation_Kd need(z@ref); UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("X is K", "T is Owned, Y is K", "c, d", "a outlives b", "")]
    public void OpenPathsAreOwedWhereTheyLeaveTheSame(string first, string second, string origins, string given, string records)
    {
        var y = origins.Split(", ");
        foreach (var (ca, cb) in new[] { (first, second), (second, first) })
        {
            var source = "contract K\n    associate Item\nstruct S {a, b}\n    Self is K\n    associate K.Item is Option<ref/(ref/i32 during a) during b>\n" + Fields + $"contract PA\ncontract CA: PA\ncontract CB: PA\nstruct Op<T, X, Y>\n    Self is CA when {ca}\n    Self is CB when {cb}\n" +
                "    public let t: Option<T>\n    public let x: X\n    public let y: Y\n    public init(t: Option<T>, x: X, y: Y)\n        self.t = t@move\n        self.x = x@move\n        self.y = y@move\nfunc need<D>(d: ref/D) -> i32\n    D is PA\n    return 0\n" +
                "func go(xa: ref/i32 during a, xb: ref/i32 during b, xc: ref/i32 during c, xd: ref/i32 during d) -> i32\n" + string.Concat(given.Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(static x => $"    origin {x}\n")) +
                $"{Open}    let z = Op.init(p, S.init(xa, xb), S.init(x{y[0]}, x{y[1]}))\n    return need(z@ref)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{ca} / {cb} at {origins}, {given}", source, records, null);
        }
    }

    // The same over two conformances that name P<i32> (`joint3/stop/read/p/lim0-*`, `rp-inst/lt/*`). Which of the paths are available is judged with the regions of the body closed (SPEC 8.9.2,
    // 15.2.3): `T is Owned` holds there where p's Origin is static, `U is Owned` where w's is, so a free one that holds then frees the use, and one that does not takes nothing off.
    [Theory]
    [InlineData("T is Owned", "T is Owned, Y is K", "static", "static", "")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "static", "static", "UnprovenOriginRelation_Kd need(z@ref); UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("T is Owned", "U is Owned, Y is K", "static", "static", "")]
    [InlineData("T is Owned", "U is Owned, Y is K", "a", "static", "UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("T is Owned", "U is Owned, Y is K", "static", "a", "")]
    [InlineData("T is Owned", "U is Owned, Y is K", "a", "a", "UnprovenConstraint_Kd need(z@ref)")]
    [InlineData("T is Owned", "X is K", "static", "static", "")]
    [InlineData("T is Owned", "X is K", "a", "static", "UnprovenOriginRelation_Kd need(z@ref)")]
    public void AFreePathThatHoldsWhereTheRegionsCloseFreesTheUse(string first, string second, string t, string u, string records)
    {
        string[] clauses = [$"    Self is A<V> when {first}\n", $"    Self is B<W> when {second}\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = "contract K\n    associate Item\nstruct S {a, b}\n    Self is K\n    associate K.Item is Option<ref/(ref/i32 during a) during b>\n" + Fields + $"contract P<E>\ncontract A<E>: P<E>\ncontract B<E>: P<E>\nstruct Op<T, U, X, Y, V, W>\n{paths}" +
                "    public let t: Option<T>\n    public let u: Option<U>\n    public let x: X\n    public let y: Y\n    public let v: Option<V>\n    public let w: Option<W>\n    public init(t: Option<T>, u: Option<U>, x: X, y: Y, v: Option<V>, w: Option<W>)\n        self.t = t@move\n        self.u = u@move\n        self.x = x@move\n        self.y = y@move\n        self.v = v@move\n        self.w = w@move\n" +
                "func need<D>(d: ref/D) -> i32\n    D is P<i32>\n    return 0\nfunc go(xa: ref/i32 during a, xb: ref/i32 during b, xc: ref/i32 during c, xd: ref/i32 during d) -> i32\n" +
                $"    let o: Option<ref/i32 during {t}> = .None\n    var p = o\n    let q: Option<ref/i32 during {u}> = .None\n    var r = q\n    let v: Option<i32> = .None\n    let z = Op.init(p, r, S.init(xa, xb), S.init(xc, xd), v, v)\n    return need(z@ref)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{first} / {second} at {t}, {u}", source, records, null);
        }
    }

    // SPEC 8.9.2, 15.6.1, 15.6.5 (PLAN G2658; `rp-inst/{am,an,lr,rv1}/*`): what a use owes by a path that the Final check alone proves is an ordinary relation of its body. p's
    // region is `static` and q's is a, so CA alone holds and leaves `a outlives b` of S{a, b}. w's candidate is `static`: w may still end at xa, but not where xa outlives it and it
    // outlives xb, nor where a proof took the candidate or a nested body reads it. `one`: `T is not Owned` at a region reads no Origin (10.1; the owner's O-1242 (A)), so neither
    // function is best and nothing took the candidate; `only`, whose Constraint is proven after the selection, takes it. A second `need` with a default more (10.4) changes nothing:
    // the first is selected in the view, where `E is PA` is open, and owes what it owes alone.
    [Theory]
    [InlineData("to a region", "    var w = hs\n" + ToW + "    return n1\n", "")]
    [InlineData("from a region", "    var w = hs\n" + FromW + "    return n2\n", "")]
    [InlineData("to a region and from it", "    var w = hs\n" + ToW + FromW + "    return n1 + n2\n", "UnprovenOriginRelation_Kd need(z2@ref)")]
    [InlineData("from a region and to it", "    var w = hs\n" + FromW + ToW + "    return n1 + n2\n", "UnprovenOriginRelation_Kd need(z2@ref)")]
    [InlineData("to a region that a proof took", "    var w = hs\n    let t = own(w)\n" + ToW + "    return n1\n", "UnprovenOriginRelation_Kd need(z1@ref)")]
    [InlineData("a chain to a region that a proof took", "    var w = hs\n    var v = hs\n    let t = own(v)\n" + ToW + "    let z2 = D.init(p, q, S.init(w, v))\n    let n2 = need(z2@ref)\n    return n1 + n2\n", "UnprovenOriginRelation_Kd need(z2@ref)")]
    [InlineData("the same, an assignment between", "    var w = hs\n    var u = w\n    var v = hs\n    let t = own(v)\n" + ToW + "    let z2 = D.init(p, q, S.init(u, v))\n    let n2 = need(z2@ref)\n    return n1 + n2\n", "UnprovenOriginRelation_Kd need(z2@ref)")]
    [InlineData("the same, an assignment last", "    var w = hs\n    var u = hs\n    var v = u\n    let t = own(v)\n" + ToW + "    let z2 = D.init(p, q, S.init(w, u))\n    let n2 = need(z2@ref)\n    return n1 + n2\n", "UnprovenOriginRelation_Kd need(z2@ref)")]
    [InlineData("the same, no proof", "    var w = hs\n    var u = w\n    var v = hs\n" + ToW + "    let z2 = D.init(p, q, S.init(u, v))\n    let n2 = need(z2@ref)\n    return n1 + n2\n", "")]
    [InlineData("to a region that a reference's Constraint took", "    var w = hs\n    let g: (Inv<ref/i32 during w>) -> i32 = only\n" + ToW + "    return n1\n", "UnprovenOriginRelation_Kd need(z1@ref)")]
    [InlineData("to a region that a reference's Constraint took with another's", "    var v = hs\n    var w = hs\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = both\n" + ToW + "    return n1\n", "UnprovenOriginRelation_Kd both; UnprovenOriginRelation_Kd need(z1@ref)")]
    [InlineData("to a region of a reference that no lifetime selects", "    var v = hs\n    var w = hs\n    let g: (Inv<ref/i32 during v>, Inv<ref/i32 during w>) -> i32 = one\n" + ToW + "    return n1\n", "AmbiguousBinding_Kd one")]
    [InlineData("a nested body, to static", "    var w = hs\n    let f = func [p, q, xa, w] () -> i32\n        let z = D.init(p, q, S.init(xa, w))\n        return need(z@ref)\n    return f()\n", "UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("a nested body, to a", "    var w = xa\n    let f = func [p, q, xa, w] () -> i32\n        let z = D.init(p, q, S.init(xa, w))\n        return need(z@ref)\n    return f()\n", "")]
    [InlineData("a formation", "    let z = D.init(p, q, S.init(xa, xb))\n    let h = Held.init(z@move)\n    return 0\n", "UnprovenOriginRelation_Kd Held.init(z@move)")]
    [InlineData("a formation that owes nothing", "    let z = D.init(p, q, S.init(xa, xa))\n    let h = Held.init(z@move)\n    return 0\n", "")]
    [InlineData("a Closure that captures it", "    let z = D.init(p, q, S.init(xa, xb))\n    let f = func [z@move] () -> i32 => need(z@ref)\n    return f()\n", "UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("a Closure that captures what owes nothing", "    let z = D.init(p, q, S.init(xa, xa))\n    let f = func [z@move] () -> i32 => need(z@ref)\n    return f()\n", "")]
    [InlineData("two Loans of locals", "    let n = 5\n    let m = 6\n    let z = D.init(p, q, S.init(n@ref, m@ref))\n    return need(z@ref)\n", "")]
    [InlineData("a Loan of a local, to b", "    let n = 5\n    let z = D.init(p, q, S.init(n@ref, xb))\n    return need(z@ref)\n", "UnsatisfiedOriginRelation_Kd need(z@ref)")]
    [InlineData("a written Type", "    var r = hs\n    var k = xa\n    let h: Option<Held<D<ref/i32 during r, ref/i32 during k, S{s}>>> = .None\n        origin s.a == a\n        origin s.b == b\n    return 0\n", "UnprovenOriginRelation_Kd Option<Held<D<ref/i32 during r, ref/i32 during k, S{s}>>>")]
    [InlineData("a written Type that owes nothing", "    var r = hs\n    var k = xa\n    let h: Option<Held<D<ref/i32 during r, ref/i32 during k, S{s}>>> = .None\n        origin s.a == a\n        origin s.b == a\n    return 0\n", "")]
    [InlineData("two paths, one free", "    var w = hs\n    let t = own(w)\n    let z = D.init(p, p, S.init(xa, w))\n    return need(z@ref)\n", "")]
    [InlineData("two paths that owe it", "    var w = hs\n    let t = own(w)\n    let z = D.init(p, p, S.init(xa, w))\n    return need(z@ref)\n", "UnprovenConstraint_Kd own(w)", "U is Owned, Y is K")] // owed at the use, so it bounds w
    [InlineData("two paths that owe it to a region", "    var w = hs\n    let z = D.init(p, p, S.init(xa, w))\n    return need(z@ref)\n", "", "U is Owned, Y is K")]
    public void WhatALateUseOwesIsARelationOfItsBody(string form, string body, string records, string second = "U is Owned")
    {
        string[] clauses = ["    Self is CA when T is Owned, Y is K\n", $"    Self is CB when {second}\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = "contract K\n    associate Item\nstruct S {a, b}\n    Self is K\n    associate K.Item is Option<ref/(ref/i32 during a) during b>\n" + Fields + $"contract PA\ncontract CA: PA\ncontract CB: PA\nstruct D<T, U, Y>\n{paths}" +
                "    public let t: Option<T>\n    public let u: Option<U>\n    public let y: Y\n    public init(t: Option<T>, u: Option<U>, y: Y)\n        self.t = t@move\n        self.u = u@move\n        self.y = y@move\nfunc need<E>(d: ref/E) -> i32\n    E is PA\n    return 0\n" +
                "func own<T>(x: T) -> i32\n    T is Owned\n    return 0\nstruct Held<E>\n    E is PA\n    public let e: E\n    public init(e: E) => self.e = e@move\n" +
                "struct Inv<T>\n    public let f: Option<(T) -> T>\nfunc one<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is not Owned\n    return 1\nfunc one<A, B>(a: Inv<ref/A during x>, b: Inv<ref/B during y>) -> i32 => 2\nfunc only<T>(a: Inv<T>) -> i32\n    T is Owned\n    return 1\nfunc both<T>(a: Inv<T>, b: Inv<T>) -> i32\n    T is Owned\n    return 1\n" +
                $"func go(xa: ref/i32 during a, xb: ref/i32 during b, hs: ref/i32 during static) -> i32\n{Open}    let o2: Option<ref/i32 during a> = .Some(xa)\n    var q = o2\n{body}";
            OriginRelationDiagnosticTest.AssertRecords($"{form}: {paths}", source, records, null);
            OriginRelationDiagnosticTest.AssertRecords($"{form}, two candidates: {paths}", source + "func need<E>(d: ref/E, tag: i32 = 0) -> i32 => 2\n", records, null);
        }
    }

    // The same where the relation carries a Loan (`rp-inst/ln/ln-late-ref-let-*`): `a outlives k`, which either path's evidence needs, lets the result that lives during k keep n's Loan. In a `for`
    // (`rp-inst/rv1/lk-loop-*`) it is what the iterator of the path needs.
    [Theory]
    [InlineData("    n = [1, 2, 3, 4]\n    return r@follow\n", "ComparisonLoanConflict_Kd n = [1, 2, 3, 4]")]
    [InlineData("    let c = r@follow\n    n = [1, 2, 3, 4]\n    return c\n", "")]
    public void WhatALateUseOwesKeepsALoan(string end, string records)
    {
        string[] clauses = ["    Self is KA when T is Owned\n", "    Self is KB when U is Owned, T is K\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source =
                $"contract K\ncontract Kz\n    associate W\n    associate V\n    func mk(self: ref/Self) -> Self.V\ncontract KA: Kz\ncontract KB: Kz\nfunc up<N>(n: ref/N) -> N.V\n    N is Kz\n    return n.mk()\nstruct QQ<T, U> {{a, k}}\n{paths}" +
                "    associate Kz.W is Option<ref/(ref/i32 during a) during k>\n    associate Kz.V is ref/i32 during k\n    public let t: Option<T>\n    public let u: Option<U>\n    public let r: ref/i32 during a\n    public let w: ref/i32 during k\n" +
                "    public init(t: Option<T>, u: Option<U>, r: ref/i32 during a, w: ref/i32 during k)\n        self.t = t@move\n        self.u = u@move\n        self.r = r\n        self.w = w\n    public func mk(self: ref/Self) -> ref/i32 during a => self.r\n" +
                $"func go(x: ref/i32 during q) -> i32\n{Open}    let o2: Option<ref/i32 during q> = .Some(x)\n    var p2 = o2\n    var n: Array<i32> = [7, 8, 9]\n    let m: i32 = 5\n    let w = QQ.init(p, p2, n[0]@ref, m@ref)\n    let r = up(w@ref)\n{end}";
            Assert.Equal((paths, records), (paths, MirBorrowsTest.Records(source)));
        }
    }

    // The loop owes it at the Type that its entry call opened (SPEC 15.6.4 step 1, 13.3.4): an element of the iterator lives during (b and q), so the record is the return's, and a loop
    // whose elements stay in the body needs no premise.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd r")]
    [InlineData("    origin q outlives b\n", "")]
    public void ALoopOwesWhatALatePathLeaves(string given, string records)
    {
        string[] clauses = ["    Self is IA when T is Owned\n", "    Self is IB when U is Owned, T is Copy\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = "contract IA: IntoIterable\ncontract IB: IntoIterable\nstruct It {a, b}\n    origin a outlives b\n    Self is Iterator\n    associate Iterator.Item is ref/i32 during b\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n    public init()\n        self.x = .None\n        self.y = .None\n" +
                $"    public func next(self: uniq/Self) -> Option<ref/i32 during b> => .None\nstruct Q<T, U> {{a, b}}\n{paths}    associate IntoIterable.IteratorType is It{{i}}\n        origin i.a == a\n        origin i.b == b\n    public let t: Option<T>\n    public let u: Option<U>\n" +
                "    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(t: Option<T>, u: Option<U>, x: ref/i32 during a, y: ref/i32 during b)\n        self.t = t@move\n        self.u = u@move\n        self.x = x\n        self.y = y\n" +
                "    public func intoIterator(self: Self) -> It{i}\n        origin i.a == a\n        origin i.b == b\n        return It.init()\n" +
                $"func go(x: ref/i32 during q, y: ref/i32 during b) -> ref/i32 during b\n{given}{Open}    let o2: Option<ref/i32 during q> = .Some(x)\n    var p2 = o2\n    let z = Q.init(p, p2, x, y)\n    var r = y\n    for e in z@move\n        r = e\n    return r\n";
            OriginRelationDiagnosticTest.AssertRecords($"{given}{paths}", source, records, null);
            OriginRelationDiagnosticTest.AssertRecords($"{given}{paths}, inside", source.Replace("    return r\n", "    return y\n", StringComparison.Ordinal), string.Empty, null);
        }
    }

    // SPEC 4.7.1 step 3, 8.6.1 (PLAN G3032): an index uses the conformance of each call that it selects, so one that only reads owes nothing of
    // UniqIndexable, whose indexUniq it does not run, whether that member stands in the conditional block or beside it. On dev ba6f3a4d3 a
    // read owed the block's member, and no use the conformance.
    [Theory]
    [InlineData("a read", "    return s[0]\n", "")]
    [InlineData("a shared borrow", "    let r = s[0]@ref\n    return r@follow\n", "")]
    [InlineData("a write", "    s[0] = 1\n    return 0\n", "UnprovenOriginRelation_Kd s[0]")]
    [InlineData("a compound assignment", "    s[0] += 1\n    return 0\n", "UnprovenOriginRelation_Kd s[0]")]
    [InlineData("an exclusive borrow", "    let e = s[0]@uniq\n    e@follow = 1\n    return 0\n", "UnprovenOriginRelation_Kd s[0]")]
    [InlineData("a read, then a write", "    let a = s[0]\n    s[0] = 1\n    return a\n", "UnprovenOriginRelation_Kd s[0]")]
    public void AnIndexOwesTheConditionsOfTheCallItSelects(string form, string body, string records)
    {
        const string Member = "public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq/i32 during self => self.n@uniq\n";
        foreach (var inside in new[] { false, true })
        {
            var source = S + "struct Op<T> {o}\n    Self is Indexable<i32>\n" + (inside ? string.Empty : "    Self is UniqIndexable<i32> when T is K\n") +
                "    associate Indexable<i32>.Element is i32\n    public var n: i32\n    public let v: ref/T during o\n    public func index(self: ref/Self, key: ref/i32) -> ref/i32 during self => self.n@ref\n" +
                (inside ? "    Self is UniqIndexable<i32> when T is K\n        " + Member : "    " + Member) +
                "func k(p: ref/i32, q: ref/i32, s: uniq/Op<S{t}>) -> i32\n    origin t.a == p\n    origin t.b == q\n" + body;
            OriginRelationDiagnosticTest.AssertRecords($"{form}, inside the block: {inside}", source, records, null);
        }
    }

    // SPEC 8.6.3, 15.3.3, 15.6.1 (owner O-866 (A), 12-17; PLAN G1459; fix1 trace-int F-INT2): an instance's evidence rests on its
    // declaration's Constraints alone. Its Origin clauses and formation rows are each use's obligations and decide no conformance, so a
    // closed Self's witness (`Op<S{t}>` is Addable when S{t} is K) is found in any scope; only S's conformance owes `p outlives q`.
    [Theory]
    [InlineData("f2-s1-v", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func mk(self: ref/Self) -> i32 => 0\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, s: ref/Op<S{t}>) -> i32\n    origin t.a == p\n    return s + 1\n", "")] // f2-s1-v (V): S {a}, no Origin condition
    [InlineData("f2-two-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{t}>{w}) -> i32\n    origin t.a == p\n    origin w.o == q\n    origin p outlives q\n    return s + 1\n", "")] // f2-two-v (V): the row stated by k
    [InlineData("f2-gen-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc h<U>(s: ref/Op<U>) -> i32\n    U is K\n    return s + 1\nfunc k(p: ref/i32, s: ref/Op<S{t}>) -> i32\n    origin t.a == p\n    return h(s)\n", "")] // f2-gen-v (V): an instance h<S{t}>
    [InlineData("f2-od-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func num(self: ref/Self) -> i32 => 0\nstruct Od<T> {o, c}\n    origin c outlives o\n    public let r: ref/i32 during o\n    public let e: ref/i32 during c\n    public let v: Option<T>\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Od<S{t}>{w}) -> i32\n    origin t.a == p\n    origin w.o == q\n    origin w.c == p\n    return s + 1\n", "")] // f2-od-v (V): a declared clause of a generic Type (dev CheckFaulted_Kd)
    [InlineData("f2-op-i", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {a, b}\n    Self is K\n    Self is Equatable\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{t}>) -> i32\n    origin t.a == p\n    origin t.b == q\n    return s + 1\n", "UnprovenOriginRelation_Kd s + 1")] // f2-op-i (I): S{t} is K owes p outlives q
    [InlineData("f2-call-i", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {a, b}\n    Self is K\n    Self is Equatable\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nstruct Op<T> {o}\n    public let v: ref/T during o\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{t}>) -> i32\n    origin t.a == p\n    origin t.b == q\n    return s.added(1@ref)\n", "UnprovenOriginRelation_Kd s.added(1@ref)")] // f2-call-i (I): the same by name
    public void AnInstancesOriginClausesDecideNoConformance(string form, string source, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);

    // SPEC 8.2.3, 8.3.2: U and S{t} are one Type in k, so its premise `U is K` is the evidence for Wr's `when` premise `S{t} is K`, which
    // owes nothing there (its caller does); without it, S's conformance is and owes `p outlives q`.
    [Fact]
    public void AUsePremiseProvesAClosedAtomBelowAWhen()
    {
        foreach (var premise in new[] { false, true })
        {
            var source = S + Wr + "K\n        public func z(self: ref/Self) -> i32 => 0\nfunc k<U>(p: ref/i32, q: ref/i32, s: ref/Wr<S{t}>, u: ref/U) -> i32\n    U is S{v}\n    origin v.a == p\n    origin v.b == q\n" +
                (premise ? "    U is K\n" : string.Empty) + "    origin t.a == p\n    origin t.b == q\n    return gz(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"U is K: {premise}", source, premise ? string.Empty : "UnprovenOriginRelation_Kd gz(s)", null);
        }
    }

    // SPEC 8.9.2 (O-829 (D)): CA and CB are two paths to PA, under the conditions `first` and `second` on T, U and V, whose conformances to K
    // need `p outlives q`, `x outlives y` and `z outlives w`. A path with nothing left to prove leaves nothing owed; else every path's
    // remaining conditions are owed. The order of the paths decides nothing.
    [Theory]
    [InlineData("T is Equatable", "T is K", "", "")]
    [InlineData("T is K", "T is K", "", "pq")]
    [InlineData("T is K", "T is K", "pq", "")]
    [InlineData("T is K", "U is K", "", "pq xy")]
    [InlineData("T is K", "U is K", "pq", "")]
    [InlineData("T is K", "U is K", "xy", "")]
    [InlineData("T is K", "U is K", "zw", "pq xy")]
    [InlineData("T is K", "T is K, U is K", "", "pq xy")]
    [InlineData("T is K", "T is K, U is K", "pq", "")]
    [InlineData("T is K", "T is K, U is K", "xy", "pq")]
    [InlineData("T is K, U is K", "U is K, V is K", "", "pq xy zw")]
    [InlineData("T is K, U is K", "U is K, V is K", "xy", "pq zw")]
    [InlineData("T is K, U is K", "U is K, V is K", "pq xy", "")]
    [InlineData("T is K, U is K", "U is K, V is K", "xy zw", "")]
    public void SeveralPathsOweWhatNoPathHasProven(string first, string second, string given, string owed)
    {
        foreach (var (a, b) in new[] { (first, second), (second, first) })
        {
            var source = new StringBuilder(S + Pa).Append("struct Op<T, U, V> {o}\n    Self is CA when ").Append(a).Append("\n    Self is CB when ").Append(b)
                .Append("\n    public let v: ref/(Option<T>, Option<U>, Option<V>) during o\n    public func pa(self: ref/Self) -> i32 => 0\n")
                .Append("func k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32, z: ref/i32, w: ref/i32, s: ref/Op<S{t}, S{u}, S{v}>) -> i32\n")
                .Append("    origin t.a == p\n    origin t.b == q\n    origin u.a == x\n    origin u.b == y\n    origin v.a == z\n    origin v.b == w\n");
            foreach (var relation in given.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                source.Append("    origin ").Append(relation[0]).Append(" outlives ").Append(relation[1]).Append('\n');
            }

            var count = owed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            OriginRelationDiagnosticTest.AssertRecords($"{a} | {b} | {given}", source.Append("    return gp(s)\n").ToString(), string.Join("; ", Enumerable.Repeat("UnprovenOriginRelation_Kd gp(s)", count)), null);
        }
    }

    // SPEC 8.9.2, 15.3.5: the path by X owes `a outlives b` where s is a borrow, the path by Y `c outlives d` in every case. Where s is an owner the
    // first is free, so each is owed in the borrow cases alone. A layer of s/ gives its relation in these, and a path that has nothing left in any
    // case frees the conformance, whatever the others owe (g2677/rescope/review1/p/own3-i).
    [Theory]
    [InlineData("s/(ref/i32 during a) during b", "s/(ref/i32 during c) during d", "")]
    [InlineData("s/(ref/i32 during a) during b", "(ref/i32 during c, ref/i32 during d)", "")]
    [InlineData("(ref/i32 during a, ref/i32 during b)", "(ref/i32 during c, ref/i32 during d)", "UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z)")]
    public void ARelationOfOnePathIsOwedInTheCasesOfEveryOther(string first, string second, string records)
    {
        foreach (var (a, b) in new[] { ("X", "Y"), ("Y", "X") })
        {
            var source = "contract Mark\ncontract MA: Mark\ncontract MB: Mark\ncontract Kn\n    associate N\n" +
                "struct Qs<s/T> {a, b}\n    Self is Kn\n    associate Kn.N is Option<ref/(s/i32 during a) during b>\n    public let t: Option<s/T>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n" +
                "struct Qr {c, d}\n    Self is Kn\n    associate Kn.N is Option<ref/(ref/i32 during c) during d>\n    public let v: ref/i32 during c\n    public let w: ref/i32 during d\n" +
                $"struct Vz<X, Y>\n    Self is MA when {a} is Kn\n    Self is MB when {b} is Kn\n    public let x: Option<X>\n    public let y: Option<Y>\nfunc need<D>(d: ref/D) -> i32\n    D is Mark\n    return 0\n" +
                $"func use<s/T>(z: ref/Vz<Qs<s/T>{{i}}, Qr{{j}}>, x: {first}, y: {second}) -> i32\n    s is owner or ref\n" +
                "    origin i.a == a\n    origin i.b == b\n    origin j.c == c\n    origin j.d == d\n    return need(z)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{first}, {second}, {a}", source, records, null);
        }
    }

    // The path by X owes its relation where s is a borrow and the path by Y its own where its binder is an owner (15.6.5, 3.5.2; PLAN G2957): of one binder, each
    // case has a path with nothing left; of two, the case of both owes both.
    [Theory]
    [InlineData("s/T", "")]
    [InlineData("ref/i32 during static", "")]
    [InlineData("t/U", "UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z)")]
    [InlineData("i32", "UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z)")]
    public void PathsThatOweInOppositeCasesFreeEachOther(string pair, string records)
    {
        foreach (var (a, b) in new[] { ("X", "Y"), ("Y", "X") })
        {
            var source = CopyOwners + "contract Mark\ncontract MA: Mark\ncontract MB: Mark\n" +
                "struct Qs<s/T> {a, b}\n    Self is Kn\n    associate Kn.N is Option<ref/(s/i32 during a) during b>\n    public let t: Option<s/T>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n" +
                "struct Qo<s/T> {c, d, e}\n    s is owner or ref\n    Self is Kn\n    associate Kn.N is Option<Wc<s/Q<P<ref/i32 during c> during d> during e>>\n    public let t: Option<s/T>\n    public let v: ref/i32 during c\n    public let w: ref/i32 during d\n    public let x: ref/i32 during e\n" +
                $"struct Vz<X, Y>\n    Self is MA when {a} is Kn\n    Self is MB when {b} is Kn\n    public let x: Option<X>\n    public let y: Option<Y>\nfunc need<D>(d: ref/D) -> i32\n    D is Mark\n    return 0\n" +
                $"func use<s/T, t/U>(z: ref/Vz<Qs<s/T>{{i}}, Qo<{pair}>{{j}}>, x: (ref/i32 during a, ref/i32 during b), y: (ref/i32 during c, ref/i32 during d, ref/i32 during e)) -> i32\n    s is owner or ref\n    t is owner or ref\n" +
                "    origin c outlives e\n    origin d outlives e\n    origin i.a == a\n    origin i.b == b\n    origin j.c == c\n    origin j.d == d\n    origin j.e == e\n    return need(z)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{pair}, {a}", source, records, null);
        }
    }

    // The same with a third path, by Z, whose row is owed where t is a borrow and given there by w's layer (`own3-i`, `own3-v`, `own3-pure-i`): one
    // path with nothing left in any case is enough among three, and with none each owes its row.
    [Theory]
    [InlineData("s/(ref/i32 during a) during b", "(ref/i32 during c, ref/i32 during d)", "t/(ref/i32 during e) during f", "")]
    [InlineData("s/(ref/i32 during a) during b", "s/(ref/i32 during c) during d", "t/(ref/i32 during e) during f", "")]
    [InlineData("s/(ref/i32 during a) during b", "(ref/i32 during c, ref/i32 during d)", "(ref/i32 during e, ref/i32 during f)", "")]
    [InlineData("(ref/i32 during a, ref/i32 during b)", "(ref/i32 during c, ref/i32 during d)", "(ref/i32 during e, ref/i32 during f)", "UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z)")]
    public void OneFreePathIsEnoughAmongThree(string first, string second, string third, string records)
    {
        var source = "contract Mark\ncontract MA: Mark\ncontract MB: Mark\ncontract MC: Mark\ncontract Kn\n    associate N\n" +
            "struct Qs<s/T> {a, b}\n    Self is Kn\n    associate Kn.N is Option<ref/(s/i32 during a) during b>\n    public let t: Option<s/T>\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n" +
            "struct Qr {c, d}\n    Self is Kn\n    associate Kn.N is Option<ref/(ref/i32 during c) during d>\n    public let v: ref/i32 during c\n    public let w: ref/i32 during d\n" +
            "struct Vz<X, Y, Z>\n    Self is MA when X is Kn\n    Self is MB when Y is Kn\n    Self is MC when Z is Kn\n    public let x: Option<X>\n    public let y: Option<Y>\n    public let z: Option<Z>\nfunc need<D>(d: ref/D) -> i32\n    D is Mark\n    return 0\n" +
            $"func use<s/T, t/U>(z: ref/Vz<Qs<s/T>{{i}}, Qr{{j}}, Qs<t/U>{{k}}>, x: {first}, y: {second}, w: {third}) -> i32\n    s is owner or ref\n    t is owner or ref\n" +
            "    origin i.a == a\n    origin i.b == b\n    origin j.c == c\n    origin j.d == d\n    origin k.a == e\n    origin k.b == f\n    return need(z)\n";
        OriginRelationDiagnosticTest.AssertRecords($"{first}, {second}, {third}", source, records, null);
    }

    // SPEC 8.9.2 inside the evidence for a `when` premise: Wr<W> is Z when W is PA, and Op reaches PA by CA (`p outlives q`) and by CB
    // (`x outlives y`). A path with nothing left leaves nothing owed, whatever the order.
    [Theory]
    [InlineData("", "pq xy")]
    [InlineData("pq", "")]
    [InlineData("xy", "")]
    public void APremisesEvidenceOwesWhatNoPathHasProven(string given, string owed)
    {
        foreach (var paths in new[] { "    Self is CA when T is K\n    Self is CB when U is K\n", "    Self is CB when U is K\n    Self is CA when T is K\n" })
        {
            var source = new StringBuilder(S + Pa + Wr + "PA\n        public func z(self: ref/Self) -> i32 => 0\nstruct Op<T, U> {o}\n").Append(paths)
                .Append("    public let v: ref/(Option<T>, Option<U>) during o\n    public func pa(self: ref/Self) -> i32 => 0\n")
                .Append("func k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32, s: ref/Wr<Op<S{t}, S{u}>>) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin u.a == x\n    origin u.b == y\n");
            foreach (var relation in given.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                source.Append("    origin ").Append(relation[0]).Append(" outlives ").Append(relation[1]).Append('\n');
            }

            var count = owed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            OriginRelationDiagnosticTest.AssertRecords($"{paths} | {given}", source.Append("    return gz(s)\n").ToString(), string.Join("; ", Enumerable.Repeat("UnprovenOriginRelation_Kd gz(s)", count)), null);
        }
    }

    // O-829 (D) point 2, SPEC 15.6.5: a fixed Origin contains every point of the body, so `p outlives n` for a Borrow of a local needs no premise
    // and constrains nothing: that path has none left. The relation of two local Borrows constrains the body's Loans, so it is left.
    [Theory]
    [InlineData("p, n@ref", "")]
    [InlineData("n@ref, m@ref", "UnprovenOriginRelation_Kd gp(s@ref)")]
    [InlineData("p, q", "UnprovenOriginRelation_Kd gp(s@ref); UnprovenOriginRelation_Kd gp(s@ref)")]
    public void WhatHoldsInEveryBodyIsNoCondition(string first, string records)
    {
        foreach (var paths in new[] { "    Self is CA when T is K\n    Self is CB when U is K\n", "    Self is CB when U is K\n    Self is CA when T is K\n" })
        {
            var source = S + Pa + "struct Op<T, U> {o}\n" + paths + "    public let v: ref/(Option<T>, Option<U>) during o\n    public init(v: ref/(Option<T>, Option<U>) during o) => self.v = v\n" +
                "    public func pa(self: ref/Self) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32) -> i32\n    let n: i32 = 1\n    let m: i32 = 1\n" +
                $"    let e: (Option<S>, Option<S>) = (.Some(S.init({first})), .Some(S.init(x, y)))\n    let s = Op<S, S>.init(e@ref)\n    return gp(s@ref)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{first} | {paths}", source, records, null);
        }
    }

    // SPEC 8.3.3, 8.9.2: a path that rests on the evidence that it is to give is none, whatever the order: CB's condition holds because
    // `Op<S> is PA` does, which is CA's. A supply that grows along such a path (`Op<Op<Op<T>>>` from `T`) ends.
    [Theory]
    [InlineData("    Self is Dep<Op<S{v}>>\n    origin v.a == a\n    origin v.b == b\n", "Op<T>", "", "Op<S{t}>")]
    [InlineData("", "Op<Op<T>>", "    Self is Dep<Op<Op<Op<T>>>> when T is K\n    Self is K when T is K\n        associate K.Item is i32\n        public func mk(self: ref/Self) -> i32 => 0\n        public func num(self: ref/Self) -> i32 => 0\n", "Op<Op<S{t}>>")]
    public void APathThatRestsOnItselfIsNone(string ofS, string supplied, string ofOp, string input)
    {
        foreach (var given in new[] { false, true })
        {
            foreach (var order in new[] { false, true })
            {
                var (a, b) = ("    Self is CA when T is K\n", $"    Self is CB when T is Dep<{supplied}>\n");
                var source = S.Replace("    Self is Equatable\n", "    Self is Equatable\n" + ofS, StringComparison.Ordinal) + Pa + "contract Dep<E>\n    E is PA\nstruct Op<T>\n" + (order ? a + b : b + a) + ofOp +
                    "    public let v: Option<T>\n    public init() => self.v = .None\n    public func pa(self: ref/Self) -> i32 => 0\n" +
                    $"func k(p: ref/i32, q: ref/i32, s: ref/{input}) -> i32\n    origin t.a == p\n    origin t.b == q\n" + (given ? "    origin p outlives q\n" : string.Empty) + "    return gp(s)\n";
                OriginRelationDiagnosticTest.AssertRecords($"{supplied} | {order}", source, given ? string.Empty : "UnprovenOriginRelation_Kd gp(s)", null);
            }
        }
    }

    // SPEC 8.9.2, 8.3.2 (G2389): the evidence walk over a `when` chain is linear in its depth. Op reaches PA by CA, with nothing left, and by
    // CB when T is PA, the next level; a closed atom n levels deep (k) and a generic one whose last level a premise proves (h), in both
    // orders: the walk stops at CA or reads the chain's paths once (EvidencePathWork).
    [Fact]
    public void TheEvidenceWalkIsLinearInAWhenChain()
    {
        foreach (var paths in new[] { "    Self is CA\n    Self is CB when T is PA\n", "    Self is CB when T is PA\n    Self is CA\n" })
        {
            long[] work = [.. new[] { 8, 16, 32, 64 }.Select(n => Work(paths, n))];
            Assert.True(work[0] > 0 && MirBorrowsTest.Grows(work[..3], 2) && MirBorrowsTest.Grows(work[1..], 2), $"{paths}: {string.Join(' ', work)}");
        }

        static long Work(string paths, int n)
        {
            string Nest(string inner) => string.Concat(Enumerable.Repeat("Op<", n)) + inner + new string('>', n);
            var c = CompilationTestHelper.ParseSuccess(S + Pa + "struct Op<T> {o}\n" + paths + "    public let v: ref/T during o\n    public func pa(self: ref/Self) -> i32 => 0\n" +
                $"func k(p: ref/i32, q: ref/i32, s: ref/{Nest("S{t}")}) -> i32\n    origin t.a == p\n    origin t.b == q\n    return gp(s)\nfunc h<U>(u: ref/{Nest("U")}) -> i32\n    U is PA\n    return gp(u)\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // SPEC 10.8, 15.6.1 (O-831 (B)): a conformance's conditions are checked against the Type argument that ordinary inference gave and never
    // shorten it: g5's T takes b from q and r, use's from q alone, also beside an argument that waits for T.
    [Theory]
    [InlineData("", true, true)]
    [InlineData("    origin p outlives q\n", false, false)]
    [InlineData("    origin p outlives r\n", true, false)]
    public void AConditionNeverBoundsTheSolve(string given, bool one, bool two)
    {
        const string declarations = S + "func use<T>(t: ref/T) -> i32\n    T is K\n    return 0\nfunc g5<T>(t: ref/T, u: ref/T) -> i32\n    T is K\n    return 0\nfunc g2<T>(t: ref/T, f: (ref/T) -> i32) -> i32\n    T is K\n    return f(t)\n" +
            "func k(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/S{t}, z: ref/S{v}) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin v.a == p\n    origin v.b == r\n";
        OriginRelationDiagnosticTest.AssertRecords("use(s)", declarations + given + "    return use(s)\n", one ? "UnprovenOriginRelation_Kd use(s)" : string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords("g2(s, x)", declarations + given + "    return g2(s, func (x) => 0)\n", one ? "UnprovenOriginRelation_Kd g2(s, func (x) => 0)" : string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords("g5(s, z)", declarations + given + "    return g5(s, z)\n", two ? "UnprovenOriginRelation_Kd g5(s, z)" : string.Empty, null);
    }

    // SPEC 8.6.1: what uses no evidence owes nothing: the Type alone, its own member, a candidate that is not selected and a
    // conformance whose condition does not hold. A member gets no premise from the conformance, so it owes what it uses.
    [Theory]
    [InlineData("the Type", S, "    let w: Option<S{u}> = .None\n        origin u.a == p\n        origin u.b == q\n    return 0\n", "")]
    [InlineData("its own member", S, "    return s.num()\n", "")]
    [InlineData("an unselected candidate", S + G + "func g(t: ref/S{u}) -> i32 => 0\n", "    return g(s)\n", "")]
    [InlineData("a family's requirement", S + "contract E\n    associate El(step) is K for ref/Self during step\nstruct H {c}\n    Self is E\n    associate E.El(step) is S{r}\n        origin r.a == c\n        origin r.b == step\n    public let x: ref/i32 during c\nfunc ge<T>(t: ref/T) -> i32\n    T is E\n    return 0\nfunc u(h: ref/H) -> i32 => ge(h)\n", "    return 0\n", "")] // SPEC 8.5.4: `c outlives step` is the specification's, which has `ref/Self during step`.
    [InlineData("a member of the Type", S + Gr + "struct L {a, b}\n    Self is K\n" + Fields + Members + "    public func me(self: ref/Self) -> i32 => Gr.g(self)\n", "    return 0\n", "UnprovenOriginRelation_Kd Gr.g(self)")]
    [InlineData("a member of a Type that states it", S + Gr + "struct L {a, b}\n    Self is K\n    origin a outlives b\n" + Fields + Members + "    public func me(self: ref/Self) -> i32 => Gr.g(self)\n", "    return 0\n", "")]
    public void WhatUsesNoEvidenceOwesNothing(string form, string declarations, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations + "func k(p: ref/i32, q: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n    origin t.b == q\n" + body, records, null);

    // SPEC 8.6.1 (O-833 (A), O-820 (B'); PLAN G2242 (7); DECISIONS R7-M460): the Origin conditions of a conformance's bound Contract
    // reference, its Type arguments', are the conformance's column and owed at each use, a fixed one as an abstract Type's owned atom: the
    // reference judges none of them, and a use that cannot prove one is refused at the call (conf-nog-v and conf-ref2-v, V, refused at the
    // reference before G2242's second commit).
    [Theory]
    [InlineData("conf-v", "struct H0<Y> {c}\n    Self is Keep<Rf<Y> during c>\n", "", "")]
    [InlineData("conf-opt-v", "struct H0<Y> {c}\n    Self is Keep<Option<Rf<Y> during c>>\n", "", "")]
    [InlineData("conf-ref-v", "struct H0<Y> {c}\n    Self is Keep<ref/Y during c>\n", "", "")]
    [InlineData("conf-use-v", "struct H0<Y> {c}\n    Self is Keep<Rf<Y> during c>\n", Take + "    origin m outlives e\n" + Call, "")]
    [InlineData("conf-use-i", "struct H0<Y> {c}\n    Self is Keep<Rf<Y> during c>\n", Take + Call, "UnprovenOriginRelation_Kd take(s@ref, x, q)")]
    [InlineData("conf-nog-v", "struct H1 {x, c}\n    Self is Keep<Rf<ref/i32 during x> during c>\n", "", "")]
    [InlineData("conf-ref2-v", "struct H1 {x, c}\n    Self is Keep<ref/(ref/i32 during x) during c>\n", "", "")]
    [InlineData("kp-use-i", Nh, Nk + "    return take(h, x)\n", "UnprovenOriginRelation_Kd Hold during b; UnprovenOriginRelation_Kd take(h, x)")] // the where clause of take is judged where it is written
    [InlineData("kp-use, proven at the use", Nh, Nk + "    origin q outlives static\n    return take(h, x)\n", "UnprovenOriginRelation_Kd Hold during b")]
    public void ABoundReferencesConditionsAreOwedAtEachUse(string form, string conformance, string use, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, Kp + conformance + "    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n" + use, records, null);

    // SPEC 8.6.1 (the owner's O-1128 (A); `joint3/spec-review/p/con-*`): a nested result in a Contract's own Type is judged where the Contract's flat Types are,
    // at each use of a conformance: the Contract has no record, over its argument, over Self or over a binding of its own.
    [Theory]
    [InlineData("over its argument", "contract La<E>\n    associate Out is () -> Option<ref/E during static>\n", "La<ref/i32 during b>")]
    [InlineData("over Self", "contract La<E>\n    associate Out is () -> Option<ref/Self during static>\n", "La<i32>")]
    [InlineData("in a parent reference", "contract Mk<E>\ncontract La<E>: Mk<() -> Option<ref/E during static>>\n", "La<ref/i32 during b>")]
    public void AContractsNestedResultIsOwedAtEachUse(string form, string contract, string reference)
    {
        foreach (var given in new[] { string.Empty, "    origin w.b outlives static\n" })
        {
            var source = $"{contract}struct Sb {{b}}\n    Self is {reference}\n    public let u: Option<ref/i32 during b>\n    public init() => self.u = .None\nfunc take<T, V>(t: ref/T, v: Option<V>) -> i32\n    T is La<V>\n    return 0\n" +
                $"func go(h: ref/Sb{{w}}, x: Option<{reference[3..^1].Replace("during b", "during w.b", System.StringComparison.Ordinal)}>) -> i32\n{given}    return take(h, x)\n";
            OriginRelationDiagnosticTest.AssertRecords(form + given, source, given.Length == 0 ? "UnprovenOriginRelation_Kd take(h, x)" : string.Empty, null);
        }
    }

    // SPEC 15.3.4 "Nested signatures", 15.6.1 "Published conditions" (PLAN G2134, G2242; `class1-study/d1220`): a nested signature's result
    // needs `OwnedOrigins(V) outlives p` for its per-call p, which no premise of the declaration proves; it is published by none and judged
    // where the Function Type is written, as at a parameter (wfp-decl-i): an associated binding (wfb-decl-i; wf-i1, whose use read a dead
    // local), through a parent Contract (wfb-par-i), a Field (wfb-fld-i), a Contract's fixed binding (wfb-spec-i), a conformance's argument
    // (wfb-arg-i). Valid: `V is Owned` (wfb-own-v), a result over the one input's Origin, its well-formedness the signature's own premise
    // (wfb-in-v, wfp-in-v; in a Field fres-v, in a Contract's fixed binding fnc-v), and a nested input, a premise of the signature proven at
    // each of its calls (fin-v, fin-c-v). The bindings were accepted while the declaration's hold reached into a Function Type.
    [Theory]
    [InlineData("wfb-decl-i", Wv, "UnprovenOriginRelation_Kd ref/V")]
    [InlineData("wf-i1", Wv + Give, "UnprovenOriginRelation_Kd ref/V")]
    [InlineData("wfb-par-i", Fn + "contract Gn: Fn\n    func gn(self: ref/Self) -> i32\nstruct Wv<V>\n    Self is Gn\n    associate Fn.T0 is " + Nf + "\n    public func gn(self: ref/Self) -> i32 => 0\n", "UnprovenOriginRelation_Kd ref/V")]
    [InlineData("wfb-fld-i", "struct Hf<V>\n    public let f: Option<" + Nf + ">\n", "UnprovenOriginRelation_Kd ref/V")]
    [InlineData("wfb-spec-i", "contract Fn<V>\n    associate T0 is " + Nf + "\n", "UnprovenOriginRelation_Kd ref/V")]
    [InlineData("wfb-arg-i", "contract Mark<E>\nstruct Wv<V>\n    Self is Mark<" + Nf + ">\n", "UnprovenOriginRelation_Kd ref/V")]
    [InlineData("wfp-decl-i", "func run<V>(h: " + Nf + ") -> i32 => 0\n", "UnprovenOriginRelation_Kd ref/V")]
    [InlineData("wfb-own-v", Fn + "struct Wv<V>\n    V is Owned\n    Self is Fn\n    associate Fn.T0 is " + Nf + "\n", "")]
    [InlineData("wfb-in-v", Fn + "struct Wv<V>\n    Self is Fn\n    associate Fn.T0 is (ref/V) -> Option<ref/V>\n", "")]
    [InlineData("wfp-in-v", "func run<V>(h: (ref/V) -> Option<ref/V>, w: ref/V) -> i32\n    let r = h(w)\n    return 0\n", "")]
    [InlineData("fres-v", "struct H<T>\n    public let f: (ref/T) -> Option<ref/T>\n", "")]
    [InlineData("fnc-v", "contract Fk<E>\n    associate F is (ref/E) -> Option<ref/E>\n", "")]
    [InlineData("fin-v", "struct H<T>\n    public let f: (Option<ref/T during static>) -> i32\n", "")]
    [InlineData("fin-c-v", "contract Fk<E>\n    associate F is (Option<ref/E during static>) -> i32\n", "")]
    public void ANestedSignaturesResultIsJudgedWhereItIsWritten(string form, string declarations, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations, records, null);

    // SPEC 15.6.1, 8.4.3, 8.5.3, 8.5.4, 8.6.1, 8.8.1 (O-820 (B'); PLAN G2134, G2242; `g2242/c2/hold/rs`): outside every Function Type, a Type
    // that a Constraint names is assumed by the declaration that states it and proven by each use: a Contract's fixed right-hand side
    // (`o757/g2242/p/fixw-v`; fixrw-v, a child Contract's clause), a parent reference's argument (kid-v), an associated Type's requirement
    // (req-v), a clause on an inherited associated Type (selfreq-v) and a conditional conformance's condition (when-v) are not judged where
    // they are written; a use that cannot prove the substituted condition is refused at the call (fixs-use-i, when-use-i; their twins prove it).
    [Theory]
    [InlineData("fixw-v", Ws + "contract K<E>\n    associate Item is Option<W<E>>\nstruct S {a}\n    Self is K<ref/i32 during a>\n    public let x: ref/i32 during a\n", "")]
    [InlineData("fixrw-v", Ws + "contract K\n    associate Item\ncontract J<E>: K\n    Self.(K).Item is Option<W<E>>\nstruct S {a}\n    Self is J<ref/i32 during a>\n    public let x: ref/i32 during a\n", "")]
    [InlineData("kid-v", "contract Mark<E>\ncontract Kid<E> : Mark<ref/E during static>\n", "")]
    [InlineData("req-v", "contract Mark<E>\ncontract Q<E>\n    associate X is Mark<ref/E during static>\n", "")]
    [InlineData("selfreq-v", "contract Mark<E>\ncontract K\n    associate Item\ncontract J<E> : K\n    Self.(K).Item is Mark<ref/E during static>\n", "")]
    [InlineData("when-v", "contract Mark<E>\ncontract G\nstruct S<T>\n    Self is G when T is Mark<ref/T during static>\n", "")]
    [InlineData("fixs-use-i", FixedSelf + "    return g(s)\n", "UnprovenOriginRelation_Kd g(s)")]
    [InlineData("fixs-use-v", FixedSelf + "    origin p outlives static\n    return g(s)\n", "")]
    [InlineData("when-use-i", WhenUse + "    return use(s)\n", "UnprovenOriginRelation_Kd use(s)")]
    [InlineData("when-use-v", WhenUse + "    origin p outlives static\n    return use(s)\n", "")]
    public void ATypeAConstraintNamesIsAssumedWhereStatedAndOwedAtEachUse(string form, string declarations, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations, records, null);

    // SPEC 8.6.1 "Every use of conformance evidence ... must establish its substituted Origin conditions", 15.6.4 step 3 (PLAN G2788;
    // `g2242/c2/hold/item5`): a call owes the evidence of its callee's Constraints under the call's one substitution, the one its proof
    // read, the callee's Origins included, so a Contract reference whose argument names the callee's Origin (`T is K<ref/i32 during b>`)
    // selects the conformance and owes its condition at the call: through a function, a method, a parent Contract, a generic method's
    // reference, a Closure's body, a nested argument, a per-call input, two references, a call that a local function's header demands in
    // the declaration phase (dem-i) and a parameter's default value (def-i) (refused at the call; fixb-nat-n, fixw-nat-n, r-meth-n,
    // r-par-n, tw-gm-i, tw-clo-i, tw-nest-i, tw-pc2-i, dem-i and def-i read a dead local on 6df707004). Valid: the caller proves it.
    // def-i has a second record, of the Loan that its failed relation passes (PLAN G3200; the text has the relation alone, SPEC 15.6.5): what
    // a default's copy moves, its caller judges, which does not ask the relations of the template.
    [Theory]
    [InlineData("fixb-nat-n", Ws + KeepS + Gk + "func k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    return g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("fixw-nat-n", Ws + "contract K<E>\n    associate Item is Option<W<E>>\n    func keep(self: ref/Self, e: E) -> ref/i32 during static\nstruct S {a}\n    Self is K<ref/i32 during a>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func keep(self: ref/Self, e: ref/i32 during static) -> ref/i32 during static => e\n" + Gk + "func k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    return g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("r-meth-n", Ws + KeepS + "struct M\n    public init() => ()\n    public func g<T>(self: ref/Self, t: ref/T, q: ref/i32 during b) -> ref/i32 during static\n        T is K<ref/i32 during b>\n        return t.keep(q)\nfunc k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    let m = M.init()\n    return m.g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd m.g(s, p)")]
    [InlineData("r-par-n", Ws + "contract K<E>\n    associate Item\n    func keep(self: ref/Self, e: E) -> ref/i32 during static\nstruct S {a}\n    Self is Kid<ref/i32 during a>\n    associate Item is Option<W<ref/i32 during a>>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func keep(self: ref/Self, e: ref/i32 during static) -> ref/i32 during static => e\ncontract Kid<E> : K<E>\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> ref/i32 during static\n    T is Kid<ref/i32 during b>\n    return t.keep(q)\nfunc k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    return g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("tw-gm-i", Ws + KeepS + "struct M<U>\n    public let z: Option<U>\n    public init() => self.z = .None\n    public func g<T>(self: ref/Self, t: ref/T, q: ref/U during b) -> ref/i32 during static\n        T is K<ref/U during b>\n        return t.keep(q)\nfunc k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    let m: M<i32> = M.init()\n    return m.g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd m.g(s, p)")]
    [InlineData("tw-clo-i", Ws + KeepS + Gk + "func k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    let c = func [s, p] () -> ref/i32 during static => g(s, p)\n    return c()\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("tw-nest-i", Ws + "contract K<E>\n    associate Item\n    func keep(self: ref/Self, e: E) -> ref/i32 during static\nstruct J<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\nstruct S {a}\n    Self is K<J<ref/i32 during a>>\n    associate Item is Option<W<ref/i32 during a>>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func keep(self: ref/Self, e: J<ref/i32 during static>) -> ref/i32 during static => e.v\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> ref/i32 during static\n    T is K<J<ref/i32 during b>>\n    return t.keep(J.init(q))\nfunc k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    return g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("tw-pc2-i", Ws + KeepS + Gk + "func mk() -> ref/i32 during static\n    let short: Array<i32> = [7, 7, 7, 7]\n    let s = S.init(short[0]@ref)\n    return g(s@ref, s.x)\n", "UnsatisfiedOriginRelation_Kd g(s@ref, s.x)")]
    [InlineData("tw-two-i", Ws + KeepS + "func g2<T, U>(t: ref/T, u: ref/U, q: ref/i32 during b, r: ref/i32 during c) -> ref/i32 during static\n    T is K<ref/i32 during b>\n    U is K<ref/i32 during c>\n    return u.keep(r)\nfunc k(p: ref/i32 during static, w: ref/i32, s: ref/S{t}, s2: ref/S{v}) -> ref/i32 during static\n    origin t.a == p\n    origin v.a == w\n    return g2(s, s2, p, w)\n", "UnprovenOriginRelation_Kd g2(s, s2, p, w)")]
    [InlineData("r-nest-i", Ws + "contract K<E>\n    associate Item\n    func num(self: ref/Self) -> i32\nstruct S2 {a}\n    Self is K<Option<ref/i32 during a>>\n    associate Item is Option<W<ref/i32 during a>>\n    public let x: ref/i32 during a\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> i32\n    T is K<Option<ref/i32 during b>>\n    return t.num()\nfunc k(p: ref/i32, s: ref/S2{t}) -> i32\n    origin t.a == p\n    return g(s, p)\n", "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("fixb-use-i", Ws + "contract K<E>\n    associate Item\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K<ref/i32 during a>\n    associate Item is Option<W<ref/i32 during a>>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> i32\n    T is K<ref/i32 during b>\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n    return g(s, p)\n", "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("fixw-use-i", Ws + "contract K<E>\n    associate Item is Option<W<E>>\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K<ref/i32 during a>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> i32\n    T is K<ref/i32 during b>\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n    return g(s, p)\n", "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("fixrw-use-i", Ws + "contract K\n    associate Item\ncontract J<E>: K\n    Self.(K).Item is Option<W<E>>\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is J<ref/i32 during a>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> i32\n    T is J<ref/i32 during b>\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n    return g(s, p)\n", "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("r-gen-v", Ws + KeepS + Gk + "func k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    origin p outlives static\n    return g(s, p)\n", "")]
    [InlineData("r-prem-v", Ws + KeepS + Gk + "func h<T>(t: ref/T, q: ref/i32 during c) -> ref/i32 during static\n    T is K<ref/i32 during c>\n    return g(t, q)\n", "")]
    [InlineData("tw-gm-v", Ws + KeepS + "struct M<U>\n    public let z: Option<U>\n    public init() => self.z = .None\n    public func g<T>(self: ref/Self, t: ref/T, q: ref/U during b) -> ref/i32 during static\n        T is K<ref/U during b>\n        return t.keep(q)\nfunc k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    origin p outlives static\n    let m: M<i32> = M.init()\n    return m.g(s, p)\n", "")]
    [InlineData("tw-clo-v", Ws + KeepS + Gk + "func k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    origin p outlives static\n    let c = func [s, p] () -> ref/i32 during static => g(s, p)\n    return c()\n", "")]
    [InlineData("tw-nest-v", Ws + "contract K<E>\n    associate Item\n    func keep(self: ref/Self, e: E) -> ref/i32 during static\nstruct J<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\nstruct S {a}\n    Self is K<J<ref/i32 during a>>\n    associate Item is Option<W<ref/i32 during a>>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func keep(self: ref/Self, e: J<ref/i32 during static>) -> ref/i32 during static => e.v\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> ref/i32 during static\n    T is K<J<ref/i32 during b>>\n    return t.keep(J.init(q))\nfunc k(p: ref/i32, s: ref/S{t}) -> ref/i32 during static\n    origin t.a == p\n    origin p outlives static\n    return g(s, p)\n", "")]
    [InlineData("tw-pc-v", Ws + KeepS + Gk + "func mk(p: ref/i32 during static) -> ref/i32 during static\n    let s = S.init(p)\n    return g(s@ref, p)\n", "")]
    [InlineData("tw-two-v", Ws + KeepS + "func g2<T, U>(t: ref/T, u: ref/U, q: ref/i32 during b, r: ref/i32 during c) -> ref/i32 during static\n    T is K<ref/i32 during b>\n    U is K<ref/i32 during c>\n    return u.keep(r)\nfunc k(p: ref/i32 during static, w: ref/i32 during static, s: ref/S{t}, s2: ref/S{v}) -> ref/i32 during static\n    origin t.a == p\n    origin v.a == w\n    return g2(s, s2, p, w)\n", "")]
    [InlineData("fixw-use-v", Ws + "contract K<E>\n    associate Item is Option<W<E>>\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is K<ref/i32 during a>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> i32\n    T is K<ref/i32 during b>\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n    origin p outlives static\n    return g(s, p)\n", "")]
    [InlineData("fixrw-use-v", Ws + "contract K\n    associate Item\ncontract J<E>: K\n    Self.(K).Item is Option<W<E>>\n    func num(self: ref/Self) -> i32\nstruct S {a}\n    Self is J<ref/i32 during a>\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T>(t: ref/T, q: ref/i32 during b) -> i32\n    T is J<ref/i32 during b>\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n    origin p outlives static\n    return g(s, p)\n", "")]
    [InlineData("dem-i", Ws + KeepS + Gk + "func mk() -> ref/i32 during static\n    let short: Array<i32> = [7, 7, 7, 7]\n    let s = S.init(short[0]@ref)\n    let v = g(s@ref, s.x)\n    func inner(y: Option<ref/i32 during v>) -> i32 => 0\n    return v\n", "UnsatisfiedOriginRelation_Kd g(s@ref, s.x)")]
    [InlineData("def-i", Ws + KeepS + Gk + "func h(s: ref/S{t}, v: ref/i32 during static = g(s, s.x)) -> ref/i32 during static\n    return v\nfunc mk() -> ref/i32 during static\n    let short: Array<i32> = [7, 7, 7, 7]\n    let s = S.init(short[0]@ref)\n    return h(s@ref)\n", "ComparisonLoanConflict_Kd let short: Array<i32> = [7, 7, 7, 7]; UnprovenOriginRelation_Kd g(s, s.x)")]
    [InlineData("dem-v", Ws + KeepS + Gk + "func mk(p: ref/i32 during static) -> ref/i32 during static\n    let s = S.init(p)\n    let v = g(s@ref, s.x)\n    func inner(y: Option<ref/i32 during v>) -> i32 => 0\n    return v\n", "")]
    [InlineData("def-v", Ws + KeepS + Gk + "func h(s: ref/S{t}, v: ref/i32 during static = g(s, s.x)) -> ref/i32 during static\n    origin t.a outlives static\n    return v\n", "")]
    public void AUseOwesTheConditionsItsProofSelected(string form, string declarations, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations, records, null);

    // SPEC 8.5.4, 8.6.1 (O-820 (B'); M's o757 ruling 31's g79 guard at its use, PLAN G2242): a family specification's row that names no
    // parameter of the family, the uniq case's `U outlives static`, belongs to the conformance, so forming H owes nothing (g79-uniq-v) and
    // each use of `H<uniq/i32, ref/string during c> is Peek` owes it (`g2242/c2/p/g79-use-i`, I; `g79-use-v`, V; labelled before their run).
    [Theory]
    [InlineData("g79-use-i", "c", "UnprovenOriginRelation_Kd gp(h)")]
    [InlineData("g79-use-v", "static", "")]
    public void AFamilysRowNamingNoParameterOfItIsOwedAtEachUse(string form, string origin, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, "contract Peek\n    associate Item(a) for ref/Self during a\nstruct H<s/T, U>\n    s is owner or uniq\n    Self is Peek\n    associate Peek.Item(a) is s/U during static\n    var item: s/T\nfunc gp<P>(p: ref/P) -> i32\n    P is Peek\n    return 0\nfunc f(h: ref/H<uniq/i32 during d, ref/string during " + origin + ">) -> i32\n    return gp(h)\n", records, null);

    // SPEC 15.6.1, 15.3.2, 15.6.4 step 3 (the owner's O-826 (A); DECISIONS R7-M460; PLAN G2242 part (2); `g2242/p/form-*`, `enum-case`,
    // `g2242/c2/p/form-nl`, `nl2`, `nl-en`, `tall`, `sib`): a Type is well formed only where the conditions of the conformances that its
    // formation uses for its Constraints hold, its declaration's, its containers' and those its stored Types publish, at any depth, in any order of the declarations. Each local
    // forms `type` at (p, q), whose S{p, q} is K needs `p outlives q`.
    [Theory]
    [InlineData("a Constraint", Bx, "Box<S{u}>", "u.a", "u.b")]
    [InlineData("an enum's Constraint", "enum Ek<T>\n    T is K\n    One(Option<T>)\n    Two\n", "Ek<S{u}>", "u.a", "u.b")]
    [InlineData("a container's Constraint", "struct Oc<T>\n    T is K\n    public let v: Option<T>\n    public struct In\n        public let n: i32\n", "Oc<S{u}>.In", "u.a", "u.b")]
    [InlineData("a Constraint beside an argument's layer", "struct B2<X, T>\n    T is K\n    public let w: Option<X>\n    public let v: Option<T>\n", "B2<Slice<i32> during p, S{u}>", "u.a", "u.b")]
    [InlineData("a Field's", Bx + Fl, "Fl{u}", "u.c", "u.d")]
    [InlineData("a Field's Field's", W + Fl + Bx, "W{u}", "u.e", "u.f")]
    [InlineData("a payload's", Bx + "enum Pay<X>\n    X is K\n    Two(Option<Box<X>>)\n    Non\nstruct Fe {c, d}\n    public let f: Option<Pay<S{v}>>\n        origin v.a == c\n        origin v.b == d\n", "Fe{u}", "u.c", "u.d")]
    [InlineData("a sibling's at a taller Type in a recursive Type", Bt + "struct Ln {c, d}\n    public let x: Option<Qh<i32>{t}>\n        origin t.c == c\n        origin t.d == c\n    public let y: Option<Qh<Option<i32>>{s}>\n        origin s.c == c\n        origin s.d == d\n    public let n: Option<rc/Ln{m}>\n        origin m.c == c\n        origin m.d == d\n", "Ln{u}", "u.c", "u.d")]
    public void AFormationOwesTheConditionsItUses(string form, string declarations, string type, string longer, string shorter)
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives q\n" })
        {
            var source = $"{S}{declarations}func k(p: ref/i32, q: ref/i32) -> i32\n{given}    let w: Option<{type}> = .None\n        origin {longer} == p\n        origin {shorter} == q\n    return 0\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : $"UnprovenOriginRelation_Kd Option<{type}>", null);
        }
    }

    // SPEC 15.3.5 "computed once per declaration ..., never by expanding instantiations": the publication reads each conformance that a
    // formation uses once (EvidencePathWork), for 8 holders as for 32, whatever the order of the declarations, and a
    // use of the last reads the one relation that each hands on; so does a chain whose every holder stores the next at two Type arguments,
    // which reaches 2^n instances (`g2242/c2/scale/dag`).
    [Fact]
    public void AFormationPublishesEachConditionOnce()
    {
        foreach (var n in new[] { 8, 32 })
        {
            string[] chain = [Fl.Replace("Fl ", "H0 ", StringComparison.Ordinal), .. Enumerable.Range(1, n).Select(static i => $"struct H{i} {{c, d}}\n    public let g: Option<H{i - 1}{{h}}>\n        origin h.c == c\n        origin h.d == d\n")];
            Assert.Equal(2, Work(string.Concat(chain), $"H{n}")); // H0's and Qh's.
            Assert.Equal(2, Work(string.Concat(chain.Reverse()), $"H{n}"));
            Assert.Equal(n + 1, Work("struct Wd {c, d}\n" + string.Concat(Enumerable.Range(0, n).Select(static i => $"    public let f{i}: Option<Box<St<[{i + 1} of i32]>{{v{i}}}>>\n        origin v{i}.a == c\n        origin v{i}.b == d\n")), "Wd"));
            Assert.Equal(1, Work(string.Concat(Enumerable.Range(1, n).Select(static i => $"struct T{i}<T> {{c, d}}\n" + string.Concat(new[] { "Option<T>", "(T, T)" }.Select((x, k) => $"    public let g{k}: Option<{(i == 1 ? "Qh" : $"T{i - 1}")}<{x}>{{h{k}}}>\n        origin h{k}.c == c\n        origin h{k}.d == d\n")))), $"T{n}<i32>"));
        }

        static int Work(string declarations, string type)
        {
            var c = CompilationTestHelper.ParseSuccess($"{S}{Bt}{declarations}func k(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    let w: Option<{type}{{u}}> = .None\n        origin u.c == p\n        origin u.d == q\n    return 0\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // SPEC 8.3.3, 15.3.5 (PLAN G3021): each conformance of a circle is read a fixed number of times (EvidencePathWork) for each whose verification is held
    // pending, itself and the others, whatever the order of the declarations; one on no circle once (AFormationPublishesEachConditionOnce).
    [Fact]
    public void ACircleReadsEachConformanceAFixedNumberOfTimesForEachHeld()
    {
        foreach (var n in new[] { 8, 32 })
        {
            string[] ring = [.. Enumerable.Range(0, n).Select(i => Rur.Replace("Rur", $"Ru{i}", StringComparison.Ordinal).Replace("Wy", $"Wy{i}", StringComparison.Ordinal) +
                Rn.Replace("Rn", $"Bo{i}", StringComparison.Ordinal).Replace("Run", $"Ru{i}", StringComparison.Ordinal) + $"Wy{(i + 1) % n}<Bo{(i + 1) % n}<T>{{i}}, S{{v}}>\n        origin i.a == a\n        origin i.b == b\n" + Vs + Rv)];
            Assert.Equal((4 * n * n) + (8 * n) + 1, Work(string.Concat(ring)));
            Assert.Equal((4 * n * n) + (8 * n) + 1, Work(string.Concat(ring.Reverse())));
        }

        static int Work(string declarations)
        {
            var c = CompilationTestHelper.ParseSuccess($"{S}{Wq}{declarations}func need<V>(v: ref/V) -> i32\n    V is Ru0\n    return 0\nfunc use(s: ref/Bo0<i32>{{t}}, x: ref/i32 during p, y: ref/i32 during q) -> i32\n    origin t.a == p\n    origin t.b == q\n    origin p outlives q\n    return need(s)\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // SPEC 8.6.1 (PLAN G2676; the rule at evidenceParts): H's reference of De, as written and as formed, and De's clause ask one atom, whose paths,
    // each Op's and S's, are walked once for all of them in each of the publication's two sweeps (EvidencePathWork).
    [Theory]
    [InlineData("Op<S{s}>", 4)]
    [InlineData("Op<Op<S{s}>>", 6)]
    public void AReferenceAndItsContractsClausesAreWalkedOnceASweep(string type, int expected)
    {
        var c = CompilationTestHelper.ParseSuccess(S + "contract De<E>\n    E is K\nstruct Op<T>\n    Self is K when T is K\n        associate Item is i32\n        public func mk(self: ref/Self) -> i32 => 0\n" +
            "        public func num(self: ref/Self) -> i32 => 0\n    public let v: raw/T\nstruct H {a, b}\n    Self is De<" + type + ">\n    origin s.a == a\n    origin s.b == b\n");
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(expected, c.Binding.EvidencePathWork);
    }

    // SPEC 8.6.1 "A declaration that publishes these obligations publishes their conjunction", 8.9.2 (O-829 (D), gap 1; `g2242/c2/p/tp-*`): a
    // formation that uses a conformance of two paths publishes what its own premises leave of both, or nothing where one has nothing left, and
    // no use chooses again; the same Type judged at the use itself needs one path alone.
    [Theory]
    [InlineData("D{u}", "", "p outlives q", "UnprovenOriginRelation_Kd Option<D{u}>")]
    [InlineData("D{u}", "", "q outlives p", "UnprovenOriginRelation_Kd Option<D{u}>")]
    [InlineData("D{u}", "", "p == q", "")]
    [InlineData("D{u}", "    origin c outlives d\n", "p outlives q", "")]
    [InlineData("Bp<Op<Tw{u}>>", "", "p outlives q", "")]
    public void AFormationFixesTheConditionsOfSeveralPaths(string type, string clause, string given, string records)
    {
        var (longer, shorter) = type.StartsWith('D') ? ("c", "d") : ("a", "b");
        var source = "contract A1\n    associate X1\ncontract A2\n    associate X2\nstruct Tw {a, b}\n    Self is A1\n    associate A1.X1 is Option<ref/(ref/i32 during a) during b>\n    Self is A2\n    associate A2.X2 is Option<ref/(ref/i32 during b) during a>\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\ncontract P\ncontract P1: P\ncontract P2: P\nstruct Op<T>\n    Self is P1 when T is A1\n    Self is P2 when T is A2\n    public let v: Option<T>\nstruct Bp<T>\n    T is P\n    public let v: Option<T>\n" +
            $"struct D {{c, d}}\n{clause}    public let f: Option<Bp<Op<Tw{{v}}>>>\n        origin v.a == c\n        origin v.b == d\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    origin {given}\n    let w: Option<{type}> = .None\n        origin u.{longer} == p\n        origin u.{shorter} == q\n    return 0\n";
        OriginRelationDiagnosticTest.AssertRecords($"{type} {clause} {given}", source, records, null);
    }

    // SPEC 15.3.5 "computed once per declaration ..., never by expanding instantiations. Each is the least fixed point", 8.3.3: a formation that
    // its own occurrence holds at other Origins, at the same Type or at a taller one, needs the conditions of both (`g2242/c2/p/perm`, `tall`); one that grows through it
    // (`S<(T, T)>`, `S<T.(N).Next>`) ends, its declaration and its use valid (`grow-tt-v`, `grow-ev-v`);
    // through a recursive Contract it ends with that Contract's record alone (SPEC 8.3.3, `grow-ev-use`).
    [Theory]
    [InlineData("Nt<i32>", "T")]
    [InlineData("Nt<i32>", "Option<i32>")]
    public void ARecursiveFormationIsAFixedPoint(string type, string argument)
    {
        var declarations = $"{S}{Bt}struct Nt<T> {{c, d}}\n    public let f: Option<Box<St<T>{{v}}>>\n        origin v.a == c\n        origin v.b == d\n    public let n: Option<rc/Nt<{argument}>{{m}}>\n        origin m.c == d\n        origin m.d == c\n";
        foreach (var (longer, records) in new[] { ("p", $"UnprovenOriginRelation_Kd Option<{type}{{u}}>"), ("q", string.Empty) })
        {
            OriginRelationDiagnosticTest.AssertRecords($"{argument} {longer}", $"{declarations}func k(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    let w: Option<{type}{{u}}> = .None\n        origin u.c == {longer}\n        origin u.d == q\n    return 0\n", records, null);
        }
    }

    [Theory]
    [InlineData("grow-tt-v", "struct Gt<T> {a, b}\n    Self is M\n    associate M.Item is Option<ref/(ref/i32 during a) during b>\n    public let z: Option<T>\n    public let w: Option<Wk<Gt<(T, T)>{c}>>\n        origin c.a == a\n        origin c.b == b\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    let w: Option<Gt<i32>{t}> = .None\n        origin t.a == p\n        origin t.b == q\n    return 0\n", "")]
    [InlineData("grow-ev-use", "contract N\n    associate Next is N\nstruct Gs<T> {a}\n    T is N\n    Self is M\n    associate M.Item is Option<ref/T during a>\n    public let r: ref/T during a\n    public let w: Option<Wk<Gs<T.(N).Next>{c}>>\n        origin c.a == a\nfunc use<T>(x: ref/T during q) -> i32\n    T is N\n    let w: Option<Gs<T>{t}> = .None\n        origin t.a == q\n    return 0\n", "CyclicBinding_Kd contract")]
    public void AFormationThatGrowsThroughItsEvidenceEnds(string form, string source, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, "contract M\n    associate Item\nstruct Wk<X>\n    X is M\n    public let n: i32\n" + source, records, null);

    // SPEC 15.6.4 step 3: a call proves its instantiated inputs, a default's included, its result, and a construction its Type; the
    // callee's Origins are fixed at m and n; what its signature's Types use is located as each of its clauses, at the first input that names the
    // longer Origin (`g2242/c2/p/sigcall-inv`, `deflt-inv`, `res-inv`, `slotsol`, `g2242/review-m/p/ctor-i`).
    [Theory]
    [InlineData("an input", "func h(w: Option<Box<S{t}>>, p: uniq/(ref/i32 during c), q: uniq/(ref/i32 during d)) -> i32", "0", "h(.None, p, q)", ".None")]
    [InlineData("a default", "func h(p: uniq/(ref/i32 during c), q: uniq/(ref/i32 during d), w: Option<Box<S{t}>> = .None) -> i32", "0", "h(p, q)", "p")]
    [InlineData("a result", "func h(p: uniq/(ref/i32 during c), q: uniq/(ref/i32 during d)) -> Option<Box<S{t}>>", ".None", "h(p, q)", "p")]
    [InlineData("a result below a layer", "func h(p: uniq/(ref/i32 during c), q: uniq/(ref/i32 during d), z: ref/i32) -> Option<ref/Box<S{t}> during z>", ".None", "h(p, q, z)", "p")]
    [InlineData("a construction", "struct Cn<T>\n    T is K\n    public let v: Option<T>\n    public init(v: Option<T>) => self.v = v@move\nfunc h(p: uniq/(ref/i32 during c), q: uniq/(ref/i32 during d)) -> Option<S{t}>", ".None", "Cn.init(h(p, q))", "Cn.init(h(p, q))")]
    [InlineData("a slot's solution", "struct S1<T> {b}\n    Self is K\n    public let y: ref/i32 during b\n    public let v: T\n    public func mk(self: ref/Self) -> Option<ref/T during b> => .None\n    public func num(self: ref/Self) -> i32 => 0\nfunc h<T>(f: (Option<T>) -> i32) -> Option<T>", ".None", "h(func [] (x: Option<Box<S1<ref/i32 during m> during n>>) -> i32 => 0)", "h(func [] (x: Option<Box<S1<ref/i32 during m> during n>>) -> i32 => 0)", "")]
    public void ACallOwesTheConditionsOfTheTypesItForms(string form, string signature, string result, string call, string use, string clauses = "    origin t.a == c\n    origin t.b == d\n")
    {
        foreach (var given in new[] { string.Empty, "    origin m outlives n\n" })
        {
            var source = $"{S}{Bx}{signature}\n{clauses}    return {result}\nfunc k(p: uniq/(ref/i32 during m), q: uniq/(ref/i32 during n), z: ref/i32) -> i32\n{given}    let r = {call}\n    return 0\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : $"UnprovenOriginRelation_Kd {use}", null);
        }
    }

    // SPEC 15.6.4 step 3, 10.8, 15.6.1 (M's ruling `g2242/c2/m-ruling-step3.md`, 12-19; `form-sig-call`, `sigcall-nl`, `res`, `deflt`, `resfl`,
    // `ctor-own`, `case-own`, `slotbox`): an Origin of the callee's own signature takes a conformance's conditions as bounds, so with p and q
    // unrelated h's Origin of q is their meet; a Type argument of the call is solved without them and checked.
    [Theory]
    [InlineData("an input", "func h(w: Option<Box<S{t}>>, p: ref/i32, q: ref/i32) -> i32\n    origin t.a == p\n    origin t.b == q\n    return 0\n", "h(.None, p, q)", "")]
    [InlineData("a default", "func h(p: ref/i32, q: ref/i32, w: Option<Box<S{t}>> = .None) -> i32\n    origin t.a == p\n    origin t.b == q\n    return 0\n", "h(p, q)", "")]
    [InlineData("a result", "func h(p: ref/i32, q: ref/i32) -> Option<Box<S{t}>>\n    origin t.a == p\n    origin t.b == q\n    return .None\n", "h(p, q)", "")]
    [InlineData("a result's Field", Fl + "func h(p: ref/i32, q: ref/i32) -> Option<Fl{t}>\n    origin t.c == p\n    origin t.d == q\n    return .None\n", "h(p, q)", "")]
    [InlineData("a construction", "struct Dc {c, d}\n    public let r: ref/i32 during c\n    public let s: ref/i32 during d\n    public let f: Option<Box<S{v}>>\n        origin v.a == c\n        origin v.b == d\n    public init(r: ref/i32 during c, s: ref/i32 during d)\n        self.r = r\n        self.s = s\n        self.f = .None\n", "Dc.init(p, q)", "")]
    [InlineData("a Case", "enum En {c, d}\n    Two(ref/i32 during c, ref/i32 during d)\n    Bx(Option<Box<S{v}>>)\n        origin v.a == c\n        origin v.b == d\n", "En.Two(p, q)", "")]
    [InlineData("a Case, a layer", "enum En {c, d}\n    Two(ref/i32 during c, ref/i32 during d)\n    Bx(Option<ref/(ref/i32 during c) during d>)\n", "En.Two(p, q)", "")]
    [InlineData("a Type argument of the call", "func h<T>(s: ref/T, w: Option<Box<T>>) -> i32\n    T is K\n    return 0\n", "h(s, .None)", "UnprovenOriginRelation_Kd h(s, .None)")] // T's Constraint, which h's Box<T> rests on
    public void ACalleesOwnOriginsTakeTheConditionsAsBounds(string form, string callee, string call, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{S}{Bx}{callee}func k(p: ref/i32, q: ref/i32, s: ref/S{{u}}) -> i32\n    origin u.a == p\n    origin u.b == q\n    let w = {call}\n    return 0\n", records, null);

    // SPEC 8.6.1 "also publishes the substituted Origin conditions of every other conformance that its verification uses as evidence": the
    // conformances that a binding's or the bound reference's Types use (`g2242/p/cyc-two`, `g2242/c2/p/confarg`), owed by each use of D's
    // conformance at gl's call; with the bound reference, gl's where clause's Type is an independent requirement too (15.6.1; PLAN G2788:
    // before, the call's owe read none of gl's Origins, selected no conformance and owed nothing).
    [Theory]
    [InlineData("a binding", "contract L\n    associate Two\nstruct D {c, d}\n    Self is L\n    associate L.Two is Option<Box<S{r}>>\n        origin r.a == c\n        origin r.b == d\n", "    T is L\n", "UnprovenOriginRelation_Kd gl(s, p, q)")]
    [InlineData("the bound reference", "contract L<X>\nstruct D {c, d}\n    Self is L<Option<Box<S{r}>>>\n    origin r.a == c\n    origin r.b == d\n", "    T is L<Option<Box<S{m}>>>\n    origin m.a == p\n    origin m.b == q\n", "UnprovenOriginRelation_Kd gl(s, p, q); UnprovenOriginRelation_Kd p")] // gl(s, p, q): the use of D's conformance (8.6.1); p: a Type that gl's where clause names, a clause of gl
    public void AConformancePublishesTheConditionsItsTypesUse(string form, string declarations, string bound, string records)
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives q\n" })
        {
            var source = $"{S}{Bx}{declarations}func gl<T>(t: ref/T, p: ref/i32, q: ref/i32) -> i32\n{bound}    return 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/D{{t}}) -> i32\n    origin t.c == p\n    origin t.d == q\n{given}    return gl(s, p, q)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : records, null);
        }
    }

    // SPEC 8.6.1 "publishes the remaining ... conditions": what the conforming Type's own formation or Constraint gives (`g2242/c2/p/colform`,
    // `colprem`) is no condition of the conformance, a use of which k's assumed input reaches; the same atom at other Origins is (`colswap`).
    [Theory]
    [InlineData("colform-v", "struct D {c, d}\n    Self is L\n    associate L.Two is Option<Box<S{r}>>\n        origin r.a == c\n        origin r.b == d\n    public let f: Option<Box<S{v}>>\n        origin v.a == c\n        origin v.b == d\n", "D{t}", "c", "d", "")]
    [InlineData("colswap-i", "struct D {c, d}\n    Self is L\n    associate L.Two is Option<Box<S{r}>>\n        origin r.a == d\n        origin r.b == c\n    public let f: Option<Box<S{v}>>\n        origin v.a == c\n        origin v.b == d\n", "D{t}", "c", "d", "UnprovenOriginRelation_Kd gl(w)")]
    [InlineData("colprem-v", "struct D<T>\n    T is K\n    Self is L\n    associate L.Two is Option<Box<T>>\n    public let v: Option<T>\n", "D<S{t}>", "a", "b", "")]
    public void AConformancePublishesWhatItsTypeDoesNotGive(string form, string declaration, string type, string longer, string shorter, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{S}{Bx}contract L\n    associate Two\nfunc gl<T>(t: ref/T) -> i32\n    T is L\n    return 0\n{declaration}func k(p: ref/i32, q: ref/i32, w: ref/{type}) -> i32\n    origin t.{longer} == p\n    origin t.{shorter} == q\n    return gl(w)\n", records, null);

    // SPEC 15.6.1 "A definition may assume that the Types of its signature (... and `Self`) and the Types its Constraints name ... are
    // well-formed": what it assumes is owed by whoever uses it, so a declaration's own Self, a where clause's Type, and what a body takes from an input of that
    // Type owe nothing there. A nested signature's result is proven where it is written (15.3.4), from what Fl's own formation publishes.
    [Theory]
    [InlineData("self-v", "    Self is Mk\n", "    public init() => self.f = .None\n    public func me(self: ref/Self) -> i32\n        let t: Option<Self> = .None\n        let s = Self.init()\n        return 0\n", "    return gm(w)\n", "")]
    [InlineData("where-own-v", "", "", "    return 0\nfunc bk<W>(x: ref/W, p: ref/i32, q: ref/i32) -> i32\n    W is Hold<Box<S{t}>>\n    origin t.a == p\n    origin t.b == q\n    return 0\n", "")]
    [InlineData("where-and-v", "", "", "    return 0\ncontract Mr\n    func r(self: ref/Self) -> i32\nfunc bk<W>(x: ref/W, p: ref/i32, q: ref/i32) -> i32\n    W is Mr and Hold<Box<S{t}>>\n    origin t.a == p\n    origin t.b == q\n    return 0\n", "")]
    [InlineData("fldread-v", "", "", "    let y = w.f@ref\n    match w.f@ref\n        .Some(let x) => return 1\n        .None => return 0\n", "")]
    [InlineData("pass-v", "", "", "    let y = w\n    return h(p, q, y)\nfunc h(p: ref/i32, q: ref/i32, w: ref/Fl{u}) -> i32\n    origin u.c == p\n    origin u.d == q\n    return 0\n", "")]
    [InlineData("layfn-v", "    public let g: Option<ref/((Option<Box<S{z}>>) -> i32) during d>\n        origin z.a == d\n        origin z.b == c\n", "", "    let y: Option<Fl{v}> = .None\n        origin v.c == static\n        origin v.d == q\n    return 0\n", "")]
    [InlineData("fnres-v", "    public let g: () -> Option<Box<S{z}>>\n        origin z.a == c\n        origin z.b == d\n", "", "    return 0\n", "")] // as a layer of the same Origins beside Fl's own (`c2/r2/p/w01-layres-v`, `w02-evres-v`, accepted on dev)
    [InlineData("fnres-i", "    public let g: () -> Option<Box<S{z}>>\n        origin z.a == d\n        origin z.b == c\n", "", "    return 0\n", "UnprovenOriginRelation_Kd Option<Box<S{z}>>")]
    public void WhatADefinitionAssumesOwesNothing(string form, string head, string members, string body, string records)
    {
        var declarations = S + Bx + "contract Mk\n    func me(self: ref/Self) -> i32\nfunc gm<T>(t: ref/T) -> i32\n    T is Mk\n    return t.me()\ncontract Hold<E>\n" + Fl.Replace("{c, d}\n", "{c, d}\n" + head, StringComparison.Ordinal) + members;
        OriginRelationDiagnosticTest.AssertRecords(form, $"{declarations}func k(p: ref/i32, q: ref/i32, w: ref/Fl{{u}}) -> i32\n    origin u.c == p\n    origin u.d == q\n{body}", records, null);
    }

    // SPEC 8.6.1, 11.6, 23.1.2 (PLAN G2242, G2426): what a stored Property's initializer owes is owed as in any body
    // (`g2242/c2/p/sp-fld-i`, I, accepted on dev 4bb46f279; `sp-fld-v`, V; labelled before their cells), by a call's Constraint or by the
    // formation of a Type that it writes (`hold-fl-i`, `hold-fl-v`). The rows' own form states no Type. Its expectation changed by the owner's
    // decision O-1106 no. 4 (PLAN G2975 (a)): the missing Type is an error of its own, which hides nothing that the initializer owes.
    [Theory]
    [InlineData("sp-fld-i", "p", "UnprovenOriginRelation_Kd A.tag<S during p>()")]
    [InlineData("sp-fld-v", "static", "")]
    [InlineData("hold-fl-i", "p", "UnprovenOriginRelation_Kd Hl during p", "Hl")]
    [InlineData("hold-fl-v", "static", "", "Hl")]
    public void AnInferredPropertysInitializerOwesTheConditionsItUses(string form, string origin, string records, string type = "S")
    {
        string Source(string annotation) => "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during static>\n        return .None\nstruct Hl {c}\n    public let f: Option<Box<S during c>>\n" + Bx + "group A\n    public func tag<T>() -> i32\n" + (type == "S" ? "        T is K\n" : string.Empty) + "        return 0\nstruct H {p}\n    public let r: ref/i32 during p\n    public let n" + annotation + " = A.tag<" + type + " during " + origin + ">()\n    public init(r: ref/i32 during p) => self.r = r\n";
        OriginRelationDiagnosticTest.AssertRecords(form, Source(": i32"), records, null);
        var missing = records.Length == 0 ? "ExpectedSyntax_Kd =" : "ExpectedSyntax_Kd =; " + records;
        Assert.Equal((form, missing), (form, MirBorrowsTest.Records(Source(string.Empty) + "public func main() => ()\n")));
    }

    // SPEC 15.6.1 "Every written or inferred Type must be well-formed" (PLAN G2242; `g2242/review-m/p/v01-var-i`, `v12-patvar-i`,
    // `g2242/c2/r2/p/k*`): a `var`, a Pattern binding and a for slot have their own regions, so their Type's evidence is owed at the binding,
    // and the value's alone does not answer for it. Each was accepted on d33b668fb (the var natively past its storage); with `p outlives q` it is valid.
    [Theory]
    [InlineData("a var", "    var c = b@move\n    return c.go(x)\n")]
    [InlineData("a Pattern binding", "    var o = Option.Some(b@move)\n    match o@move\n        .Some(var c) => return c.go(x)\n        .None => return y\n")]
    [InlineData("a for slot", "    let l = [b@move]\n    for var c in l\n        return c.go(x)\n    return y\n")]
    public void ABindingOwesTheEvidenceOfItsOwnType(string form, string body)
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives q\n" })
        {
            var source = $"{Cv}func esc(x: ref/i32 during p, y: ref/i32 during q, b: Cv<Sc{{s}}>) -> ref/i32 during q\n    origin s.a == y\n    origin s.b == y\n{given}{body}";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd c.go(x)", null);
        }
    }

    // SPEC 15.6.1, 15.3.4 (PLAN G3020; `projleak/p/pj-{ann,opt}-*`, `g3052/p3/pj-top-i`): a local's Type owes what a projection in it stands for,
    // though its subject's Origins are all given. W-636's dev accepts both, and natively the Closure's result reads freed storage (91 for 5): z's Type
    // alone would relate s and q. With `origin s outlives q` they are valid and print 5.
    [Theory]
    [InlineData("an annotation", ": Option<(In<ref/i32 during s> during q).(Kk).X> = .None")]
    [InlineData("an expression's written Type", " = Option<(In<ref/i32 during s> during q).(Kk).X>.None")]
    public void ALocalOwesWhatTheProjectionInItsTypeStandsFor(string form, string written)
    {
        foreach (var given in new[] { string.Empty, "    origin s outlives q\n" })
        {
            var source = "contract Kk\n    associate X\nstruct In<T> {b}\n    Self is Kk\n    associate Kk.X is Option<ref/T during b>\n    public init() => ()\n" +
                $"func f(x: ref/i32 during q, y: ref/i32 during s) -> ref/i32 during q\n{given}    let z{written}\n    let k = func [y, z@move] () -> ref/i32 during q => y\n    return k()\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd (In<ref/i32 during s> during q).(Kk).X", null);
        }
    }

    // SPEC 8.6.1, 8.3.2 "This applies also to inherited conformances and paths through parent Contracts" (PLAN G2242; `g2242/review-m/p/n13-io-i`,
    // `n15-ioex-i`): what proves `T is Chi<A>` proves T's conformance to each ancestor as Chi instantiates it, whose reference has conditions of
    // its own, whether or not T declares it too. Each lent past its storage on d33b668fb; with `p outlives static` it is valid.
    [Theory]
    [InlineData("an ancestor", "")]
    [InlineData("an ancestor declared too", "    Self is Par<ref/(ref/i32 during a) during static>\n")]
    public void AConformanceOwesItsAncestorsConditions(string form, string declared)
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives static\n" })
        {
            var source = "contract Io\n    associate In\n    associate Out\ncontract Par<E>: Io\n    func cv(x: Self.In, w: Option<E>) -> Self.Out\ncontract Chi<A>: Par<ref/A during static>\n" +
                $"struct Z {{a}}\n    Self is Chi<ref/i32 during a>\n{declared}    associate Io.In is ref/i32 during a\n    associate Io.Out is ref/i32 during static\n    public let x: Option<ref/i32 during a>\n" +
                "    public func cv(x: ref/i32 during a, w: Option<ref/(ref/i32 during a) during static>) -> ref/i32 during static => x\n" +
                "func gc<T, A>(w: Option<T>, e: Option<A>, x: T.(Io).In) -> T.(Io).Out\n    T is Chi<A>\n    return T.cv(x@move, .None)\n" +
                $"func esc(x: ref/i32 during p) -> ref/i32 during static\n{given}    return gc<Z during p, ref/i32 during p>(.None, .None, x)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd gc<Z during p, ref/i32 during p>(.None, .None, x)", null);
        }
    }

    // SPEC 8.4.3, 8.6.1, 15.3.7 (PLAN G402): S's path to A is keyed as D writes it, A<Self> with D's Self. A's clause on P is read at S, so the
    // comparison of cv assumes the condition of the evidence `Q<S>{a, b} is Mk<S>`, `a outlives b`.
    [Theory]
    [InlineData(" is Mk<X>", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    public void AComparisonAssumesTheEvidenceOfAnAncestorsClause(string clause, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract Mk<X>\n    associate W\nstruct Q<Y> {a, b}\n    Self is Mk<Y>\n    associate Mk<Y>.W is Option<ref/(ref/i32 during a) during b>\n    public let n: Option<Y>\n" +
            "    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n" +
            $"contract A<X>\n    associate In\n    associate Out\n    associate P{clause}\n    func cv(self: ref/Self, x: Self.In) -> Self.Out\ncontract D: A<Self>\n" +
            "struct S {a, b}\n    Self is D\n    associate A<Self>.In is ref/i32 during a\n    associate A<Self>.Out is ref/i32 during b\n" +
            "    associate A<Self>.P is Q<Self>{v}\n        origin v.a == a\n        origin v.b == b\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n" +
            "    public func cv(self: ref/Self, x: ref/i32 during a) -> ref/i32 during a => x\n"));

    // SPEC 15.6.1 "A definition may assume that the Types of its signature (... and `Self`) ... are well-formed" (PLAN G2242;
    // OriginPremiseRule.Evidence): what the signature's, or the own Type's, published evidence needs is a premise of the body for every Type that
    // it forms, as each use proves it: V, refused on d33b668fb, `local-v` apart.
    [Theory]
    [InlineData("local-v", "func f(x: ref/i32 during p, y: ref/i32 during q, b: Cv<Sc{s}>) -> ref/i32 during q\n    origin s.a == p\n    origin s.b == q\n    var c = b@move\n    return c.go(x)\n")]
    [InlineData("result-v", "func f(x: ref/i32 during p, y: ref/i32 during q) -> Cv<Sc{s}>\n    origin s.a == p\n    origin s.b == q\n    return Cv.init()\n")]
    [InlineData("accessor-v", Z + "struct A {p}\n    public let x: Option<ref/i32 during p>\n    public computed c: Cv<Z during p>\n        get() -> Cv<Z during p> => Cv.init()\n")]
    [InlineData("literal-v", Z + "func f(x: ref/i32 during p) -> i32\n    let g = func [] (z: ref/i32 during p, w: Cv<Z during p>) -> ref/i32 during static\n        var c = w@move\n        return c.go(z)\n    return 0\n")]
    [InlineData("own-v", "struct A {p, q}\n    public let c: Cv<Sc{s}>\n        origin s.a == p\n        origin s.b == q\n    public init() => self.c = Cv.init()\n    public func m(self: ref/Self, x: ref/i32 during p) -> ref/i32 during q\n        let h: Cv<Sc{r}> = Cv.init()\n            origin r.a == p\n            origin r.b == q\n        return h.go(x)\n")]
    public void WhatASignaturesTypesNeedIsAPremiseOfItsBody(string form, string declarations)
        => OriginRelationDiagnosticTest.AssertRecords(form, Cv + declarations, string.Empty, null);

    // The premise chooses no path of a conformance (SPEC 15.6.1, "Conditions of a conformance path": a condition that the same declaration
    // publishes because of conformance evidence is no such premise): Op<Tw> is P by the path that needs `c outlives d`, which D publishes, and by
    // the one that needs `d outlives c`, so neither path is proven and what is left of both is owed (`g2242/c2/p/tp-own-i`, I).
    [Fact]
    public void ThePublishedEvidenceDischargesNoPath()
    {
        const string Source = K + "contract A1\n    associate X1\ncontract A2\n    associate X2\nstruct Tw {a, b}\n    Self is K\n    Self is A1\n    associate A1.X1 is Option<ref/(ref/i32 during a) during b>\n    Self is A2\n    associate A2.X2 is Option<ref/(ref/i32 during b) during a>\n" + Fields + Members + Bx +
            "contract P\ncontract P1: P\ncontract P2: P\nstruct Op<T>\n    Self is P1 when T is A1\n    Self is P2 when T is A2\n    public let v: Option<T>\nstruct Bp<T>\n    T is P\n    public let v: Option<T>\n" +
            "struct D {c, d}\n    public let f: Option<Box<Tw{v}>>\n        origin v.a == c\n        origin v.b == d\n    public func g(self: ref/Self) -> i32\n        let w: Option<Bp<Op<Tw{u}>>> = .None\n            origin u.a == c\n            origin u.b == d\n        return 0\n";
        OriginRelationDiagnosticTest.AssertRecords("tp-own-i", Source, "UnprovenOriginRelation_Kd Option<Bp<Op<Tw{u}>>>", null);
    }

    // SPEC 8.6.1 "A declaration that publishes these obligations publishes their conjunction", 15.6.1, 8.9.2 (O-829 (D); `g2242/c2/r3/p/b6` to
    // `b9`, `d1` to `d23`): Op<Tw{a, b}> is P by two paths, one that needs `a outlives b` and one that needs `b outlives a`. A definition
    // chooses between them once, in its own scope: where nothing frees a path it assumes both conditions, and every use owes both, also
    // where the use's own premises free one (`q outlives p`). Fail-before on 812e1069b (a use chose again: each refused row but the first
    // was accepted) and on e7641911d (a definition assumed neither: each valid row but the two with `v outlives u` and MA alone was refused).
    [Theory]
    [InlineData(Fw, "", null)]
    [InlineData(Fw, Both + Wpq + "    return f(w@move, x, y)\n", "")]
    [InlineData(Fw, "    origin q outlives p\n" + Wpq + "    return f(w@move, x, y)\n", "f(w@move, x, y)")]
    [InlineData(Fw, "    origin q outlives p\n" + Wpq + "    let g = f\n    return g(w@move, x, y)\n", "g(w@move, x, y)")] // as its direct call: f's conditions bound u and v to (p and q)
    [InlineData(Fw, "    origin p outlives q\n" + Wpq + "    let g = f\n    return g(w@move, x, y)\n", "")]
    [InlineData(Kw + "struct Im\n    Self is Kw\n    public let n: i32\n    public " + Mw + "        return x\n", "", null)]
    [InlineData(Kw + "func g<T>(s: ref/T, " + Ww + ", x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n    T is Kw\n    origin t.a == u\n    origin t.b == v\n    return s.m(w@move, x, y)\n", "", null)]
    [InlineData(Kw + "func g<T>(s: ref/T, x: ref/i32 during p, y: ref/i32 during q) -> ref/i32 during q\n    T is Kw\n    origin q outlives p\n" + Wpq + "    return s.m(w@move, x, y)\n", "", "s.m(w@move, x, y)")]
    [InlineData(Gw, "", null)]
    [InlineData(Gw, Both + Wpq + "    var g = Gw.init(x, y)\n    g.put(w@move)\n    return g.o\n", "")]
    [InlineData(Gw, "    origin q outlives p\n" + Wpq + "    var g = Gw.init(x, y)\n    g.put(w@move)\n    return g.o\n", "g.o")]
    [InlineData("", Both + Wpq + "    let c = " + Cw + "    return c(w@move, x)\n", "")]
    [InlineData("", "    origin q outlives p\n" + Wpq + "    let c = " + Cw + "    return c(w@move, x)\n", "c(w@move, x)")]
    [InlineData("struct Hk<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n", "    let c = " + Cw + "    let h = Hk.init(c@move)\n    return y\n", "")] // a Closure's Type states none of them
    [InlineData("", Both + Nw + Wpq + "    return n(w@move, x)\n", "")]
    [InlineData("", "    origin q outlives p\n" + Nw + Wpq + "    return n(w@move, x)\n", "w@move")]
    [InlineData("func f(" + Ww + ", x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n    origin t.a == u\n    origin t.b == v\n    origin v outlives u\n    return y\n", "    origin q outlives p\n" + Wpq + "    return f(w@move, x, y)\n", "")]
    [InlineData("func f<T>(w: Option<Bp<Op<T>>>, y: ref/i32 during v) -> ref/i32 during v\n    T is A1\n    return y\n", "    origin p outlives q\n" + Wpq + "    return f(w@move, y)\n", "")]
    [InlineData("func f<T>(w: Option<Bp<Op<T>>>, y: ref/i32 during v) -> ref/i32 during v\n    T is A1\n    return y\n", "    origin q outlives p\n" + Wpq + "    return f(w@move, y)\n", "f(w@move, y)")]
    public void ADefinitionChoosesThePathsOnceAndEachUseOwesItsChoice(string declarations, string body, string? failure)
    {
        const string Source = K + "contract A1\n    associate X1\ncontract A2\n    associate X2\nstruct Tw {a, b}\n    Self is K\n    Self is A1\n    associate A1.X1 is Option<ref/(ref/i32 during a) during b>\n    Self is A2\n    associate A2.X2 is Option<ref/(ref/i32 during b) during a>\n" + Fields + Members +
            "contract P\ncontract P1: P\ncontract P2: P\nstruct Op<T>\n    Self is P1 when T is A1\n    Self is P2 when T is A2\n    public let v: Option<T>\nstruct Bp<T>\n    T is P\n    public let v: Option<T>\n";
        var use = body.Length == 0 ? string.Empty : "func esc(x: ref/i32 during p, y: ref/i32 during q) -> ref/i32 during q\n" + body;
        OriginRelationDiagnosticTest.AssertRecords(failure ?? "the definition", Source + declarations + use, string.IsNullOrEmpty(failure) ? string.Empty : "UnprovenOriginRelation_Kd " + failure, null);
    }

    // SPEC 15.3.7, 8.6.3 (PLAN G2242; `g2242/c2/r2/p/c21`, `c23`, `c24`): a comparison owes what the implementation's Types use as evidence, which
    // its body assumes and the required signature does not give.
    [Theory]
    [InlineData("a Function Item", "func im(x: ref/i32 during u, w: Option<Cv<Z during u>>) -> ref/i32 during static => x\n", "im")]
    [InlineData("a Function Type's value", "", "g@move")]
    [InlineData("a Closure", "", "func [] (z: ref/i32 during p, w: Option<Cv<Z during p>>) -> ref/i32 during static => z")]
    public void AComparisonOwesTheEvidenceOfItsImplementation(string form, string declarations, string implementation)
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives static\n" })
        {
            var source = $"{Cv}{Z}{declarations}func k(g: (ref/i32 during p, Option<Cv<Z during p>>) -> ref/i32 during static, x: ref/i32 during p) -> ref/i32 during static\n{given}" +
                $"    let h: (ref/i32 during p, Option<Cv<Z during static>>) -> ref/i32 during static = {implementation}\n    return h(x, .None)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : $"UnprovenOriginContract_Kd {implementation}", null);
        }
    }

    // SPEC 15.3.7: the comparison assumes the required signature's Types well formed, what they use as evidence included, so an implementation
    // of the same Types owes nothing, whatever the use relates (PLAN G2242; `g2242/c2/r2/p/y12-itemin-v`, `y13-local-v`, `y15-wit-v`, V).
    [Theory]
    [InlineData("an argument", "func hin(f: (ref/i32 during u, uniq/(ref/i32 during v), Option<Cv<Sc{t}>>) -> i32, x: ref/i32 during u, z: uniq/(ref/i32 during v)) -> i32\n    origin t.a == u\n    origin t.b == v\n    return 0\nfunc k(x: ref/i32 during p, y: uniq/(ref/i32 during q)) -> i32 => hin(pin, x, y)\n")]
    [InlineData("a local", "func k(x: ref/i32 during p, y: uniq/(ref/i32 during q)) -> i32\n    let f: (ref/i32 during p, uniq/(ref/i32 during q), Option<Cv<Sc{t}>>) -> i32 = pin\n        origin t.a == p\n        origin t.b == q\n    return 0\n")]
    [InlineData("a witness", "contract Rq\n    func m(self: ref/Self, x: ref/i32 during u, z: uniq/(ref/i32 during v), b: Option<Cv<Sc{t}>>) -> i32\n        origin t.a == u\n        origin t.b == v\nstruct Im\n    Self is Rq\n    public init() => ()\n    public func m(self: ref/Self, x: ref/i32 during u, z: uniq/(ref/i32 during v), b: Option<Cv<Sc{t}>>) -> i32\n        origin t.a == u\n        origin t.b == v\n        z@follow = x\n        return 0\n")]
    [InlineData("a witness's result", "contract Rq\n    func m(self: ref/Self, x: ref/i32 during u, y: ref/i32 during v, b: Option<Cv<Sc{t}>>) -> ref/i32 during v\n        origin t.a == u\n        origin t.b == v\nstruct Im\n    Self is Rq\n    public init() => ()\n    public func m(self: ref/Self, x: ref/i32 during u, y: ref/i32 during v, b: Option<Cv<Sc{t}>>) -> ref/i32 during u\n        origin t.a == u\n        origin t.b == v\n        return x\n")]
    [InlineData("a witness's input", "contract Rq\n    func m(self: ref/Self, x: ref/i32 during u, y: ref/i32 during v, b: Option<Cv<Sc{t}>>) -> i32\n        origin t.a == u\n        origin t.b == v\nstruct Im\n    Self is Rq\n    public init() => ()\n    public func m(self: ref/Self, x: ref/i32 during v, y: ref/i32 during v, b: Option<Cv<Sc{t}>>) -> i32\n        origin t.b == v\n        return 0\n")]
    [InlineData("a local's result", "func im(x: ref/i32 during u, y: ref/i32 during v, b: Option<Cv<Sc{t}>>) -> ref/i32 during u\n    origin t.a == u\n    origin t.b == v\n    return x\nfunc k(x: ref/i32 during p, y: ref/i32 during q) -> i32\n    let f: (ref/i32 during p, ref/i32 during q, Option<Cv<Sc{t}>>) -> ref/i32 during q = im\n        origin t.a == p\n        origin t.b == q\n    return 0\n")]
    public void AComparisonAssumesTheEvidenceOfItsRequiredSignature(string form, string declarations)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{Cv}func pin(x: ref/i32 during u, z: uniq/(ref/i32 during v), b: Option<Cv<Sc{{s}}>>) -> i32\n    origin s.a == u\n    origin s.b == v\n    z@follow = x\n    return 0\n{declarations}", string.Empty, null);

    // SPEC 15.6.4 (PLAN G2242; `g2242/c2/r2/p/q09b-loan-i`): the callee's contract lets its result keep x's Loan, since its input's Type needs
    // `u outlives v`, and the call proves it: accepted on d33b668fb, which read the replaced storage.
    [Theory]
    [InlineData("    a = [9, 9, 9, 9]\n    Console.writeLine(\"\\(r@follow)\")\n", false)]
    [InlineData("    Console.writeLine(\"\\(r@follow)\")\n    a = [9, 9, 9, 9]\n", true)]
    public void ACallsResultKeepsALoanThroughItsSignaturesEvidence(string end, bool valid)
        => Assert.Equal(valid ? string.Empty : "ComparisonLoanConflict_Kd a = [9, 9, 9, 9]", MirBorrowsTest.Records(
            $"{Cv}func fg(x: ref/i32 during u, y: ref/i32 during v, b: Cv<Sc{{s}}>) -> ref/i32 during v\n    origin s.a == u\n    origin s.b == v\n    return b.go(x)\n" +
            $"public func main()\n    var a: Array<i32> = [7, 7, 7, 7]\n    let one: i32 = 5\n    let r = fg(a[0]@ref, one@ref, Cv.init())\n{end}"));

    // The same for what the Type arguments of the call bring (`g2242/c2/review-m/p2/rv1-ref-i`, `rv4-owner-i`, `rv7-two-i`, `rv10-store-i`): the
    // instance D{c, d} is well formed only where `c outlives d`, by its Field's Type alone, so its implementation may keep x: each accepted on
    // 36bc80ecb, which read the replaced storage.
    [Theory]
    [InlineData("a borrowed instance", "func gsh<T>(w: ref/T, x: T.I, y: T.O) -> T.O\n    T is Sh\n    return T.sh(x@move, y@move)\n", "    let d = D.init()\n    let r = gsh(d@ref, a[0]@ref, one@ref)\n")]
    [InlineData("an owned instance", "func gsh<T>(w: T, x: T.I, y: T.O) -> T.O\n    T is Sh\n    return T.sh(x@move, y@move)\n", "    let r = gsh(D.init(), a[0]@ref, one@ref)\n")]
    [InlineData("two calls", "func gs0<T>(w: ref/T, x: T.I, y: T.O) -> T.O\n    T is Sh\n    return T.sh(x@move, y@move)\nfunc gsh<T>(w: ref/T, x: T.I, y: T.O) -> T.O\n    T is Sh\n    return gs0(w, x@move, y@move)\n", "    let d = D.init()\n    let r = gsh(d@ref, a[0]@ref, one@ref)\n")]
    [InlineData("a store", "func gst<T>(w: ref/T, x: T.I, z: uniq/T.O) -> ()\n    T is Sh\n    T.st(x@move, z)\n", "    let d = D.init()\n    var r: ref/i32 = one@ref\n    gst(d@ref, a[0]@ref, r@uniq)\n")]
    public void ACallsResultKeepsALoanThroughItsInstancesEvidence(string form, string callee, string call)
    {
        foreach (var (end, records) in new[] { (Used + Replaced, string.Empty), (Replaced + Used, "ComparisonLoanConflict_Kd a = [9, 9, 9, 9]") })
        {
            var source =
                $"{Cv}contract Sh\n    associate I\n    associate O\n    func sh(x: Self.I, y: Self.O) -> Self.O\n    func st(x: Self.I, z: uniq/Self.O) -> ()\n" +
                "struct D {c, d}\n    Self is Sh\n    associate Sh.I is ref/i32 during c\n    associate Sh.O is ref/i32 during d\n    public let f: Option<Cv<Sc{v}>>\n        origin v.a == c\n        origin v.b == d\n    public init() => self.f = .None\n" +
                "    public func sh(x: ref/i32 during c, y: ref/i32 during d) -> ref/i32 during d => x\n    public func st(x: ref/i32 during c, z: uniq/(ref/i32 during d)) -> () => z@follow = x\n" +
                $"{callee}public func main()\n    var a: Array<i32> = [7, 7, 7, 7]\n    let one: i32 = 5\n{call}{end}";
            Assert.Equal((form, records), (form, MirBorrowsTest.Records(source)));
        }
    }

    // The same for a Type argument that the signature names below a projection alone (SPEC 15.6.1, 15.6.4 step 3; `g2242/c2/r3/review/p/r1-*-i` to
    // `r12-*-i`): the conformance that the call hands is E{a, b}'s, a well-formed Type, whose Field gives `a outlives b` by a layer, a declared relation
    // or evidence, so ot may turn its input into its output. Fail-before on 21edd798e: each was accepted and read the replaced storage.
    [Theory]
    [InlineData("a layer", "Option<ref/(ref/i32 during a) during b>", "ge<E>(a[0]@ref)")]
    [InlineData("a declared relation", "Option<Rb{v}>\n        origin v.a == a\n        origin v.b == b", "ge<E>(a[0]@ref)")]
    [InlineData("evidence", "Option<Cv<Sc{v}>>\n        origin v.a == a\n        origin v.b == b", "ge<E>(a[0]@ref)")]
    [InlineData("a method's", "Option<Cv<Sc{v}>>\n        origin v.a == a\n        origin v.b == b", "Me.init().ge<E>(a[0]@ref)")]
    [InlineData("one of two", "Option<Cv<Sc{v}>>\n        origin v.a == a\n        origin v.b == b", "g2<i32, E>(1, a[0]@ref)")]
    [InlineData("in parentheses", "Option<Cv<Sc{v}>>\n        origin v.a == a\n        origin v.b == b", "(ge<E>)(a[0]@ref)")]
    [InlineData("below another Type", "Option<Cv<Sc{v}>>\n        origin v.a == a\n        origin v.b == b", "ge<Wo<E>>(a[0]@ref)")]
    public void ACallsResultKeepsALoanThroughTheFormationOfAHandedSelf(string form, string field, string call)
    {
        foreach (var (end, records) in new[] { (Used + Replaced, string.Empty), (Replaced + Used, "ComparisonLoanConflict_Kd a = [9, 9, 9, 9]") })
        {
            var source =
                $"{Cv}contract Ot\n    associate I\n    associate O\n    func ot(x: Self.I) -> Self.O\nstruct Rb {{a, b}}\n    origin a outlives b\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n" +
                $"struct E {{a, b}}\n    Self is Ot\n    associate Ot.I is ref/i32 during a\n    associate Ot.O is ref/i32 during b\n    public let w: {field}\n    public func ot(x: ref/i32 during a) -> ref/i32 during b => x\n" +
                "struct Wo<T>\n    Self is Ot when T is Ot\n        associate Ot.I is T.I\n        associate Ot.O is T.O\n        public func ot(x: T.I) -> T.O => T.ot(x@move)\n    public let v: Option<T>\n" +
                "func ge<T>(x: T.I) -> T.O\n    T is Ot\n    return T.ot(x@move)\nfunc g2<U, T>(u: U, x: T.I) -> T.O\n    T is Ot\n    return T.ot(x@move)\n" +
                "struct Me\n    public init() => ()\n    public func ge<T>(self: ref/Self, x: T.I) -> T.O\n        T is Ot\n        return T.ot(x@move)\n" +
                $"public func main()\n    var a: Array<i32> = [7, 7, 7, 7]\n    let r = {call}\n{end}";
            Assert.Equal((form, records), (form, MirBorrowsTest.Records(source)));
        }
    }

    // A handed conformance's Self takes no Type from the where clause's premises: K's Self stores `ref/T during static`, which g's clause names too,
    // so g assumes that T's Origins outlive static (SPEC 15.6.1; O-789 (P)) and its result may be c's borrow (`g2242/c2/r3c/p/{j1-ref,j5-two}-i`).
    [Theory]
    [InlineData("one", "", "", "", "    func mk(x: E) -> E\n")]
    [InlineData("beside another", "U, ", "    U is Sh\n", "Sv<ref/(ref/i32 during q) during static>, ", "")]
    public void AHandedSelfLeavesTheWhereClausesPremises(string form, string parameter, string clause, string argument, string member)
    {
        foreach (var (end, records) in new[] { ("    let s = r@follow\n    c@follow = 5\n", string.Empty), ("    c@follow = 5\n    let s = r@follow\n", "ComparisonLoanConflict_Kd c@follow = 5") })
        {
            var source =
                $"contract Mark<E>\n{member}struct Wk<V>\n    Self is Mark<V>\n    public let v: Option<V>\n    public func mk(x: V) -> V => x@move\n" +
                "contract Sh\n    associate I\n    func sh(x: Self.I) -> Self.I\nstruct Sv<V>\n    Self is Sh\n    associate Sh.I is V\n    public let v: Option<V>\n    public func sh(x: V) -> V => x@move\n" +
                $"func g<T, {parameter}K>(t: ref/T) -> ref/i32 during static\n{clause}    K is Mark<ref/T during static>\n    return $abort(\"x\")\n" +
                "func u(c: uniq/i32 during q) -> i32\n    origin q outlives static\n    let b = c@follow@ref\n" +
                $"    let r = g<ref/i32 during q, {argument}Wk<ref/(ref/i32 during q) during static>>(b@ref)\n{end}    return s\npublic func main() => ()\n";
            Assert.Equal((form, records), (form, MirBorrowsTest.Records(source)));
        }
    }

    // A written Type argument that omits an Origin owes what it needs where it is written, over the Origins that the call infers, so an ordinary
    // one is accepted (SPEC 10.8, 15.4.4; `g2242/c2/r3/p/x*-v`), whether a value gives them or nothing does.
    [Theory]
    [InlineData("    let o = none<V2>()\n    let r = size<V2>()\n")]
    [InlineData("    let l = Array<V2>.init(capacity: 2)\n    let r = size<Option<V2>>()\n")]
    [InlineData("    let q = a[0]@ref\n    let z = same<V2>(V2.init(.Some(q@ref)), V2.init(.None))\n    let r = size<i32>()\n")]
    [InlineData("    let q = a[0]@ref\n    let z = same<ref/(ref/i32)>(q@ref, q@ref)\n    let r = z@follow\n")]
    [InlineData("    let f = same<(ref/i32) -> i32>(dbl, dbl)\n    let r = f(a[0]@ref)\n")]
    public void AnOrdinaryWrittenTypeArgumentIsAccepted(string body)
    {
        var source =
            "struct V2 {a, b}\n    public let w: Option<ref/(ref/i32 during a) during b>\n    public init(w: Option<ref/(ref/i32 during a) during b>) => self.w = w\n" +
            "func none<T>() -> Option<T> => .None\nfunc size<T>() -> i32 => 4\nfunc same<T>(x: T, y: T) -> T => x@move\nfunc dbl(x: ref/i32) -> i32 => x@follow\n" +
            $"public func main()\n    var a: Array<i32> = [7, 7, 7, 7]\n{body}    Console.writeLine(\"\\(r)\")\n";
        Assert.Equal(string.Empty, MirBorrowsTest.Records(source));
    }

    // SPEC 15.3.5, Input premises (`g2242/c2/review-m/p2/vb10-fld-i`): a stored signature's input gives `p outlives static` by the conformance that its
    // Type uses, so p, the longer end, is invariant: Fs{p0} is no Fs{static}. Accepted on 36bc80ecb.
    [Theory]
    [InlineData("Cv<Z during p>", "UnprovenOriginRelation_Kd f@move")]
    [InlineData("ref/i32 during p", "")]
    public void AStoredSignaturesEvidenceIsAnOccurrence(string input, string records)
        => OriginRelationDiagnosticTest.AssertRecords(input, $"{Cv}{Z}struct Fs {{p}}\n    public let f: (ref/i32 during p, Option<{input}>) -> i32\nfunc cvt(f: Fs during p0, x: ref/i32 during p0) -> Fs during static => f@move\n", records, null);

    // SPEC 8.6.1, 15.6.1: a conformance assumes its own conditions (`Item`'s Type needs `a outlives b`, so a result at a fits Item's b), each use owes
    // them, and its least set rests on no other evidence: a conformance whose binding uses itself gives nothing (8.3.3; `r3/p/c1-self-i`).
    [Theory]
    [InlineData("its binding", "contract M\n    associate Item\n    func it(self: ref/Self) -> Self.Item\nstruct Zk {a, b}\n    Self is M\n    associate M.Item is (ref/i32 during b, Option<Cv<Sc{e}>>)\n        origin e.a == a\n        origin e.b == b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public func it(self: ref/Self) -> (ref/i32 during a, Option<Cv<Sc{e}>>)\n        origin e.a == a\n        origin e.b == b\n        return (self.x, .None)\n", "")]
    [InlineData("itself", "struct Y {c, d}\n    Self is Conv\n    associate Conv.In is ref/i32 during c\n    associate Conv.Out is ref/i32 during d\n    associate Conv.Wit is Option<Cv<Y{e}>>\n        origin e.c == c\n        origin e.d == d\n    public let k: Option<(ref/i32 during c, ref/i32 during d)>\n    public func cv(x: ref/i32 during c, w: Option<Cv<Y{e}>>) -> ref/i32 during d\n        origin e.c == c\n        origin e.d == d\n        return x\n    public func wt() -> Option<Cv<Y{e}>>\n        origin e.c == c\n        origin e.d == d\n        return .None\n", "UnprovenOriginRelation_Kd x")]
    public void AConformanceAssumesItsOwnConditionsAlone(string form, string declarations, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{Cv}{declarations}", records, null);

    // SPEC 8.6.1, 8.6.3, 15.6.1 (PLAN G2676; `slotuse/f5/joint/w3/p/ev-*`): a comparison assumes what each use of the conformance proves: the
    // conditions of the evidence for the Constraints of its Contract and of its reference's Containers, and for the requirement's own, which
    // the conformance publishes where `look` takes them (SPEC 8.6.1 as of 12-25; PLAN G3402), so that a use of `num` alone owes them too. `look`'s input needs `a outlives b` by them; the declaration states nothing.
    [Theory]
    [InlineData("the reference", "contract Ho<B>\n    B is Keeper\n    func num(self: ref/Self) -> i32\n    func look(self: ref/Self, x: Option<Shelf<B>>) -> i32\n", "    Self is Ho<Pair{t}>\n    origin t.a == a\n    origin t.b == b\n", "    B is Keeper\n    X is Ho<B>\n    return x.num()\n")]
    [InlineData("an associated Type", "contract Ho\n    associate B is Keeper\n    func num(self: ref/Self) -> i32\n    func look(self: ref/Self, x: Option<Shelf<Self.B>>) -> i32\n", "    Self is Ho\n    associate B is Pair{t}\n        origin t.a == a\n        origin t.b == b\n", "    X is Ho\n    return x.num()\n")]
    [InlineData("the reference's Container", "struct G<B>\n    B is Keeper\n    public contract Ho\n        func num(self: ref/Self) -> i32\n        func look(self: ref/Self, x: Option<Shelf<B>>) -> i32\n", "    Self is G<Pair{t}>.Ho\n    origin t.a == a\n    origin t.b == b\n", "    B is Keeper\n    X is G<B>.Ho\n    return x.num()\n")]
    [InlineData("the requirement's clause", "contract Ho<B>\n    func num(self: ref/Self) -> i32\n    func look(self: ref/Self, x: Option<Shelf<B>>) -> i32\n        B is Keeper\n", "    Self is Ho<Pair{t}>\n    origin t.a == a\n    origin t.b == b\n", "    B is Keeper\n    X is Ho<B>\n    return x.look(.None)\n")]
    [InlineData("the requirement's clause, another member called", "contract Ho<B>\n    func num(self: ref/Self) -> i32\n    func look(self: ref/Self, x: Option<Shelf<B>>) -> i32\n        B is Keeper\n", "    Self is Ho<Pair{t}>\n    origin t.a == a\n    origin t.b == b\n", "    X is Ho<B>\n    return x.num()\n")]
    public void AComparisonAssumesWhatEachUseOfItsConformanceProves(string form, string contract, string conformance, string use)
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives q\n" })
        {
            var source = "contract Keeper\n    associate Kept\nstruct Pair {a, b}\n    Self is Keeper\n    associate Kept is ref/(ref/i32 during a) during b\n    public let first: ref/i32 during a\n    public let second: ref/i32 during b\n" +
                $"struct Shelf<T>\n    T is Keeper\n    public let item: Option<T>\n{contract}struct Hx {{a, b}}\n{conformance}    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public func num(self: ref/Self) -> i32 => 1\n" +
                "    public func look(self: ref/Self, x: Option<Shelf<Pair{u}>>) -> i32\n        origin u.a == a\n        origin u.b == b\n        return 0\n" +
                $"func g<X, B>(x: ref/X, b: Option<B>) -> i32\n{use}func k(p: ref/i32, q: ref/i32, h: ref/Hx{{s}}, w: Option<Pair{{t}}>) -> i32\n    origin s.a == p\n    origin s.b == q\n    origin t.a == p\n    origin t.b == q\n{given}    return g(h, w@move)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length == 0 ? "UnprovenOriginRelation_Kd g(h, w@move)" : string.Empty, null);
        }
    }

    // The same as a relation between the Types compared: the result at `a` fits the required one by the row that the evidence or the Container's own
    // clause needs, and a use where nothing proves it is refused (`rv/p/evi-leak-*`, `ctn3-res-v`, `ctn-use-v`).
    [Theory]
    [InlineData("the reference", "contract Keeper\n    associate Kept\nstruct Pair {a, b}\n    Self is Keeper\n    associate Kept is ref/(ref/i32 during a) during b\n    public let first: ref/i32 during a\n    public let second: Option<ref/i32 during b>\nstruct Shelf<T>\n    T is Keeper\n    public let item: Option<T>\ncontract Ho<B>\n    B is Keeper\n    func look(self: ref/Self, x: Option<Shelf<B>>) -> ref/i32 during static\nstruct Hx {a}\n    Self is Ho<Pair{t}>\n    origin t.a == a\n    origin t.b == static\n    public let x: ref/i32 during a\n    public func look(self: ref/Self, x: Option<Shelf<Pair{u}>>) -> ref/i32 during a\n        origin u.a == a\n        origin u.b == static\n        return self.x\nfunc use<X, B>(x: ref/X, b: Option<B>) -> ref/i32 during static\n    B is Keeper\n    X is Ho<B>\n    return x.look(.None)\nfunc k(h: ref/Hx{s}, w: Option<Pair{t}>) -> ref/i32 during static\n    origin t.a == s.a\n    origin t.b == static\n", "s.a outlives static", "use(h, w@move)")]
    [InlineData("the Container's clause", "struct G {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public contract K\n        func f(self: ref/Self) -> ref/i32 during b\nstruct N {p, q}\n    Self is (G{k}).K\n    origin k.a == p\n    origin k.b == q\n    public let x: ref/i32 during p\n    public let y: ref/i32 during q\n    public func f(self: ref/Self) -> ref/i32 during p => self.x\nfunc via<X>(x: ref/X, v: ref/i32 during a, w: ref/i32 during b) -> ref/i32 during b\n    X is (G{k}).K\n    origin k.a == a\n    origin k.b == b\n    return x.f()\nfunc k(z: ref/(N{n}), v: ref/i32, w: ref/i32) -> ref/i32 during w\n    origin n.p == v\n    origin n.q == w\n", "v outlives w", "via(z, v, w)")]
    public void AComparisonsResultRestsOnWhatEachUseProves(string form, string declarations, string relation, string use)
    {
        OriginRelationDiagnosticTest.AssertRecords(form, $"{declarations}    origin {relation}\n    return {use}\n", string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords($"{form} at a use", $"{declarations}    return {use}\n", $"UnprovenOriginRelation_Kd {use}", null);
    }

    // SPEC 8.5.4, 15.3.4, 8.6.1 (PLAN G2242, G2498; `b-w606/s607/p/mg-{dir,nin,refn}-call-*`): the domain of a family that a conformance's binding or
    // bound reference applies, among a nested signature's inputs too, is its conformance's condition, not its declaration's: H states nothing
    // (the binding alone was refused on d33b668fb) and each use owes it (the nested ones were owed nowhere there).
    [Theory]
    [InlineData("a binding", "    Self is C\n    associate Fn is X.(KV).View(q, w)\n", "C")]
    [InlineData("a nested input of a binding", "    Self is C\n    associate Fn is (X.(KV).View(q, w)) -> i32\n", "C")]
    [InlineData("a nested input of the bound reference", "    Self is Mark<(X.(KV).View(q, w)) -> i32>\n", "Mark<(i32) -> i32>")]
    public void AFamilysDomainInAConformanceIsOwedAtEachUse(string form, string conformance, string contract)
    {
        foreach (var given in new[] { string.Empty, "    origin t.q outlives t.w\n" })
        {
            var source = "contract KV\n    associate View(a, b)\n        origin a outlives b\nstruct S0\n    Self is KV\n    associate View(a, b) is i32\n    public init() => ()\ncontract C\n    associate Fn\ncontract Mark<E>\n" +
                $"struct H<X> {{q, w}}\n    X is KV\n{conformance}    public let p: Option<(ref/bool during q, ref/bool during w)>\n    public let x: Option<X>\n" +
                $"func use<T>(t: ref/T) -> i32\n    T is {contract}\n    return 0\nfunc u(h: ref/H<S0>{{t}}) -> i32\n{given}    return use(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd use(h)", null);
        }
    }

    // SPEC 8.6.1, 15.6.1 (PLAN G3020; `subject/b2/p/{d,c}-*`): a conformance's column takes the Types of its bindings and of its bound reference as
    // written: a projection's subject and the Types in it, which the resolved Type (`X` is i32) no longer names. The declaration states
    // nothing, and each use owes the condition; one of a parent's conformance alone does not (SPEC 8.8.3).
    [Theory]
    [InlineData("a subject", "    Self is Hs\n    associate Hs.I is Option<" + Zx + ">\n", "Hs", true)]
    [InlineData("a Type in a subject", "    Self is Hs\n    associate Hs.I is Option<Zh<Option<ref/(ref/i32 during a) during b>>.(Kk).X>\n", "Hs", true)]
    [InlineData("a subject in a subject", "    Self is Hs\n    associate Hs.I is Zh<" + Zx + ">.(Kk).X\n", "Hs", true)]
    [InlineData("a subject in a nested input", "    Self is Hs\n    associate Hs.I is (" + Zx + ") -> i32\n", "Hs", true)]
    [InlineData("a nested input in a subject", "    Self is Hs\n    associate Hs.I is Zh<(ref/(ref/i32 during a) during b) -> i32>.(Kk).X\n", "Hs", false)] // the signature's own premise
    [InlineData("the bound reference", "    Self is Mark<" + Zx + ">\n", "Mark<i32>", true)]
    [InlineData("the reference of a child alone", "    Self is Mark<" + Zx + ">\n", "Hp", false)]
    public void AConformanceOwesTheConditionsOfItsTypesAsWritten(string form, string conformance, string contract, bool owed)
    {
        foreach (var given in new[] { string.Empty, "    origin t.a outlives t.b\n" })
        {
            var source = $"{Zn}contract Hs\n    associate I\ncontract Hp\ncontract Mark<E>: Hp\n" +
                $"struct H {{a, b}}\n{conformance}    public let p: Option<(ref/bool during a, ref/bool during b)>\nfunc use<T>(t: ref/T) -> i32\n    T is {contract}\n    return 0\nfunc u(h: ref/H{{t}}) -> i32\n{given}    return use(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, owed && given.Length == 0 ? "UnprovenOriginRelation_Kd use(h)" : string.Empty, null);
        }
    }

    // SPEC 8.6.1, 8.5.4: the conformance's verification alone assumes such a condition (`cv` returns x at b), never a member; a subject's Constraint is
    // judged where it is written, and a relation over a family's own Origin is its specification's.
    [Theory]
    [InlineData("the implementation", "Option<" + Zx + ">", "", "", "")]
    [InlineData("no condition", "i32", "", "", "IncompatibleContractImplementation_Kd Self is Cs")]
    [InlineData("a member", "Option<" + Zx + ">", "", "    public func m(x: ref/i32 during a) -> ref/i32 during b => x\n", "UnprovenOriginRelation_Kd x")]
    [InlineData("the reference's Container", "Option<" + Zx + ">", "    Self is (Gc{k}).Kg\n    origin k.a == a\n    origin k.b == b\n", "", "")]
    [InlineData("an heir's comparison", "Option<" + Zx + ">", "", "struct Hr {a, b}: H{v}\n    origin v.a == a\n    origin v.b == b\n    public init(): base() => ()\nstruct Nd<T>\n    T is Cs\n    public let v: Option<T>\nstruct Hu {a, b}\n    public let n: Option<Nd<Hr{v}>>\n        origin v.a == a\n        origin v.b == b\n", "")]
    [InlineData("a subject's Constraint", "(Option<" + Zx + ">, Option<Zh<Zc<Hc>>.(Kk).X>)", "", "", "UnsatisfiedConstraint_Kd Zc<Hc>")]
    [InlineData("a per-call Origin", "(Option<" + Zx + ">, (ref/i32) -> Option<ref/(ref/i32 during a)>)", "", "", "UnprovenOriginRelation_Kd ref/(ref/i32 during a)")] // no use names it
    [InlineData("a family's own Origin", "Option<" + Zx + ">", "    Self is Fs\n    associate Fs.V(p) is Option<(Zn<ref/i32 during p> during b).(Kk).X>\n", "", "InvalidOriginBinding_Kd Fs.V(p) is Option<(Zn<ref/i32 during p> during b).(Kk).X>; UnprovenOriginRelation_Kd (Zn<ref/i32 during p> during b); UnprovenOriginRelation_Kd Option<(Zn<ref/i32 during p> during b).(Kk).X>")]
    public void AConformanceAloneAssumesTheConditionsOfItsTypesAsWritten(string form, string wit, string clauses, string members, string records)
    {
        var source = $"{Zn}struct Hc\nstruct Zc<T>\n    T is Copy\n    Self is Kk\n    associate Kk.X is i32\n    public let u: Option<T>\ncontract Fs\n    associate V(p)\nstruct Gc {{a, b}}\n    origin a outlives b\n    public let p: Option<(ref/i32 during a, ref/i32 during b)>\n    public contract Kg\n        func cv(x: ref/i32 during a) -> ref/i32 during b\ncontract Cs\n    associate In\n    associate Out\n    associate Wit\n    func cv(x: Self.In) -> Self.Out\n" +
            $"open struct H {{a, b}}\n    Self is Cs\n    associate Cs.In is ref/i32 during a\n    associate Cs.Out is ref/i32 during b\n    associate Cs.Wit is {wit}\n{clauses}    public let p: Option<(ref/bool during a, ref/bool during b)>\n    public init() => self.p = .None\n    public func cv(x: ref/i32 during a) -> ref/i32 during a => x\n{members}";
        OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);
    }

    // SPEC 8.6.1 (K's ruling (A) on blind set 1225be; `subject/b2/rv/p/{o,i,r,z}-*`, `subject/b2/k/p/*`): a binding's conditions are those of the Type that
    // each clause that fixes it writes, the bindings of the same conformance that it names included: an ancestor's that names one of the
    // child's owes what the Type's specification writes for that one, and nothing of the child's others. SPEC 15.3.4 (`subject/b2/k/p/{nd,nre,nop}-*`,
    // `joint3/late/a/ln-*`): a nested result counts at any depth, less what an input of a signature around it gives.
    [Theory]
    [InlineData("the child's binding", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n    associate Pa.L is It\n", "Ca\n    associate Ca.It is Option<" + Zx + ">", "Pa", "b")]
    [InlineData("a chain of bindings", "contract Pa\n    associate L\n    associate M\ncontract Ca: Pa\n    associate It\n    associate Pa.L is (Self.(Pa).M, i32)\n    associate Pa.M is Option<It>\n", "Ca\n    associate Ca.It is " + Zx, "Pa", "b")]
    [InlineData("another binding of the child", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n    associate Ot\n    associate Pa.L is It\n", "Ca\n    associate Ca.It is i32\n    associate Ca.Ot is " + Zx, "Pa", "")]
    [InlineData("a family's application", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate V(p)\n    associate Pa.L is Self.V(static)\n", "Ca\n    associate Ca.V(p) is " + Zx, "Pa", "b")]
    [InlineData("a binding in a subject", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n    associate Pa.L is Zh<It>.(Kk).X\n", "Ca\n    associate Ca.It is " + Zx, "Pa", "b")]
    [InlineData("the ancestor's reference", "contract Pa<E>\ncontract Co\n    associate In\ncontract Ca: Co, Pa<Self.(Co).In>\n", "Ca\n    associate Co.In is " + Zx, "Pa<i32>", "b")]
    [InlineData("a circle through a subject", "contract Pa\n    associate L\n", "Pa\n    associate Pa.L is (Zn<(Self.(Pa).L, ref/i32 during a)> during b).(Kk).X", "Pa", "b")]
    [InlineData("a nested result's binding", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n    associate Pa.L is () -> It\n", "Ca\n    associate Ca.It is " + Zx, "Pa", "b")]
    [InlineData("a nested result at depth", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n    associate Pa.L is Option<(i32) -> (i32, () -> Option<It>)>\n", "Ca\n    associate Ca.It is " + Zx, "Pa", "b")]
    [InlineData("a nested result's argument", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate Pa.L is () -> Option<E>\n", "Ca<ref/(ref/i32 during a) during b>", "Pa", "b")]
    [InlineData("a nested result beside its input", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate Pa.L is (E) -> () -> Option<E>\n", "Ca<ref/(ref/i32 during a) during b>", "Pa", "")]
    [InlineData("a nested result's binding beside its input", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate It\n    associate Pa.L is (E) -> It\n", "Ca<ref/(ref/i32 during a) during b>\n    associate Ca<ref/(ref/i32 during a) during b>.It is " + Zx, "Pa", "")]
    [InlineData("that binding beside it and alone", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate It\n    associate Pa.L is ((E) -> It, It)\n", "Ca<ref/(ref/i32 during a) during b>\n    associate Ca<ref/(ref/i32 during a) during b>.It is " + Zx, "Pa", "b")]
    [InlineData("a nested result alone and within its excuse", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate Pa.L is (() -> Option<E>, Option<(() -> Option<E>, E) -> i32>)\n", "Ca<ref/(ref/i32 during a) during b>", "Pa", "b")]
    [InlineData("a nested result within its excuse and alone", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate Pa.L is (Option<(() -> Option<E>, E) -> i32>, () -> Option<E>)\n", "Ca<ref/(ref/i32 during a) during b>", "Pa", "b")]
    [InlineData("a nested result's evidence", Ev + "() -> Option<Ev<E>>\n", "Ca<Cv during a>", "Pa", "static")]
    [InlineData("a nested result's evidence, of an input", Ev + "(() -> Option<Ev<E>>) -> i32\n", "Ca<Cv during a>", "Pa", "static")]
    [InlineData("a nested result's evidence beside its input", Ev + "(Ev<E>) -> () -> Option<Ev<E>>\n", "Ca<Cv during a>", "Pa", "")]
    [InlineData("a nested result's evidence beside another Type's", Ev + "(Eu<E>) -> Option<Ev<E>>\n", "Ca<Cv during a>", "Pa", "")]
    [InlineData("a nested result's evidence alone and within its excuse", Ev + "(() -> Option<Ev<E>>, Option<(() -> Option<Ev<E>>, Ev<E>) -> i32>)\n", "Ca<Cv during a>", "Pa", "static")]
    [InlineData("a nested result's evidence within its excuse and alone", Ev + "(Option<(() -> Option<Ev<E>>, Ev<E>) -> i32>, () -> Option<Ev<E>>)\n", "Ca<Cv during a>", "Pa", "static")]
    [InlineData("a nested result's relation beside its input's evidence", Ev + "(Ev<E>) -> E.(Kk).X\n", "Ca<Cv during a>", "Pa", "")]
    [InlineData("that relation at depth, written in the Type", Ev + "i32\n", "Pa\n    associate Pa.L is (Ev<Cv during a>) -> () -> Option<ref/(ref/i32 during a) during static>", "Pa", "")]
    [InlineData("that relation by a relation and evidence of the inputs", Ev + "i32\n", "Pa\n    associate Pa.L is (Option<ref/(ref/i32 during a) during b>, Ev<Cv during b>) -> Option<ref/(ref/i32 during a) during static>", "Pa", "")]
    [InlineData("that relation by neither", Ev + "i32\n", "Pa\n    associate Pa.L is (Option<ref/(ref/i32 during b) during a>, Ev<Cv during b>) -> Option<ref/(ref/i32 during a) during static>", "Pa", "static")]
    [InlineData("that relation beside another signature's evidence", Ev + "((Ev<E>) -> i32, () -> E.(Kk).X)\n", "Ca<Cv during a>", "Pa", "static")]
    [InlineData("a Contract's clause", "contract Pa\n    associate In\n    associate L is (Zn<Self.In> during static).(Kk).X\n", "Pa\n    associate Pa.In is ref/i32 during a", "Pa", "static")]
    [InlineData("a Contract's clause beside the Type's", "contract Pa\n    associate In\n    associate L is (Zn<Self.In> during static).(Kk).X\n", "Pa\n    associate Pa.In is ref/i32 during a\n    associate Pa.L is i32", "Pa", "static")]
    public void ABindingOwesWhatEachClauseThatFixesItWrites(string form, string contracts, string conformance, string contract, string shorter)
    {
        foreach (var given in new[] { string.Empty, $"    origin t.a outlives {(shorter == "static" ? shorter : "t.b")}\n" })
        {
            var source = $"{Zn}{contracts}struct H {{a, b}}\n    Self is {conformance}\n    public let p: Option<(ref/bool during a, ref/bool during b)>\nfunc use<T>(t: ref/T) -> i32\n    T is {contract}\n    return 0\nfunc u(h: ref/H{{t}}) -> i32\n{given}    return use(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, shorter.Length != 0 && given.Length == 0 ? "UnprovenOriginRelation_Kd use(h)" : string.Empty, null);
        }
    }

    // SPEC 8.6.1, 8.6.2 (`joint3/late/n/ne-heir-*`): a use of the heir's evidence owes what its base's nested result needs.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd use(h)")]
    [InlineData("    origin t.a outlives static\n", "")]
    public void ANestedResultsEvidenceIsOwedAtTheHeir(string given, string records)
    {
        var source = $"{Zn}{Ev}() -> Option<Ev<E>>\nopen struct B {{a}}\n    Self is Ca<Cv during a>\n    public let p: Option<ref/bool during a>\n    public init() => self.p = .None\nstruct H {{a}} : B during a\n    public init() : base() => ()\n" +
            $"func use<T>(t: ref/T) -> i32\n    T is Pa\n    return 0\nfunc u(h: ref/H{{t}}) -> i32\n{given}    return use(h)\n";
        OriginRelationDiagnosticTest.AssertRecords(given, source, records, null);
    }

    // SPEC 15.3.4, 15.6.5 (`joint3/o1128-read/p6/con66-*`): a condition of a pair binder past the numbered ones (PairBinder.Bit) is needed in every case, so what the
    // input gives where another binder borrows does not prove it, and the use owes it.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd need(h)")]
    [InlineData("    origin c outlives static\n", "")]
    public void AnUnnumberedPairsConditionIsNotProvenInAnotherPairsCase(string given, string records)
    {
        var pairs = Enumerable.Range(0, 66);
        var source = "contract Kz\n    associate W\nstruct P<s/T> {r}\n    s is owner or ref\n    Self is Kz\n    associate Kz.W is Option<s/T during r>\n    public let y: Option<ref/i32 during r>\n    public let z: Option<s/T>\n" +
            "struct Shelf<M>\n    M is Kz\n    public let item: Option<M>\ncontract Pa\n    associate L\ncontract Ca<q/A, B>: Pa\n    q is owner or ref\n    associate Pa.L is (B) -> Option<Shelf<P<q/A> during static>>\n" +
            $"struct H<{string.Concat(pairs.Select(static i => $"s{i}/Y{i}, "))}u/X>\n{string.Concat(pairs.Select(static i => $"    s{i} is owner or ref\n"))}    u is owner or ref\n    Self is Ca<u/X, Option<s0/X during static>>\n    public let w: Option<X>\n" +
            $"func need<Z>(z: ref/Z) -> i32\n    Z is Pa\n    return 1\nfunc go(h: ref/H<{string.Concat(pairs.Select(static _ => "i32, "))}ref/(ref/i32 during c) during d>) -> i32\n{given}    return need(h)\n";
        OriginRelationDiagnosticTest.AssertRecords(given, source, records, null);
    }

    // SPEC 8.8.2, 8.6.1 (PLAN G2677; `g2677/second/review/p/{hw,hwr}-*`): an inherited path's binding and reference are read by the base's `when` (PartUse), so what its
    // evidence needs is owed at the use alone, by the path that proves the premise there: Wq<J0, ..> is Mark by MB, which needs nothing, and Wq<i32, ..> by MA alone.
    [Theory]
    [InlineData("contract Dz<T>\n    associate E is Mark\n", "Dz<T> when T is Mark\n        associate Dz<T>.E is T", "J0", "")]
    [InlineData("contract Dz<T>\n    associate E is Mark\n", "Dz<T> when T is Mark\n        associate Dz<T>.E is T", "i32", "UnprovenOriginRelation_Kd need(s, k)")]
    [InlineData("contract Dz<T>\n    T is Mark\n", "Dz<T> when T is Mark", "J0", "")]
    [InlineData("contract Dz<T>\n    T is Mark\n", "Dz<T> when T is Mark", "i32", "UnprovenOriginRelation_Kd need(s, k)")]
    public void AnInheritedPathIsReadByTheBasesPremises(string contract, string conformance, string argument, string records)
    {
        var source = $"contract Mark\ncontract MA: Mark\ncontract MB: Mark\ncontract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract Ok\nstruct J0\n    Self is Ok\n{contract}struct Wq<X, Y, A, B>\n    Self is MA when Y is Mix<A, B>\n    Self is MB when X is Ok\n    public let x: Option<X>\n    public let y: Option<Y>\n" +
            "struct Sg<X> {b}\n    Self is Mix<X, ref/i32 during b>\n    public let x: Option<X>\n    public let w: ref/i32 during b\n    public func mk(self: ref/Self) -> Option<ref/X during b> => .None\n" +
            $"open struct Bc<T>\n    Self is {conformance}\n    public let t: Option<T>\n    public init() => self.t = .None\nstruct Hr<X> {{a, b}}: Bc<Wq<X, Sg<ref/i32 during a> during b, ref/i32 during a, ref/i32 during b>>\n    public let v: Option<(ref/i32 during a, ref/i32 during b)>\n    public init(): base() => self.v = .None\n" +
            $"func need<D, T>(d: ref/D, t: ref/Option<T>) -> i32\n    D is Dz<T>\n    return 0\nfunc use(s: ref/Hr<{argument}>{{t}}, k: ref/Option<Wq<{argument}, Sg<ref/i32 during p> during q, ref/i32 during p, ref/i32 during q>>) -> i32\n    origin t.a == p\n    origin t.b == q\n    return need(s, k)\n";
        OriginRelationDiagnosticTest.AssertRecords(conformance + argument, source, records, null);
    }

    // SPEC 8.5.1, 8.6.1 (PLAN G3161; `g2677/second/review/p/sp-i`, `g3471/ev/p/sp-*-v`, `g3471/ow/p/{cap,inf}-*`): a conformance owes what the evidence for each clause that specifies
    // its associated Type needs, all that the clause says beside the binding, and a clause that fixes none.
    [Theory]
    [InlineData("    associate Dz.E is Wm<S{v}> and Mark\n" + Vs, true)]
    [InlineData("    associate Dz.E is Wm<S{v}> and K9\n" + Vs, false)]
    [InlineData("    associate Dz.E is Wm<S{v}>\n        origin v.a == a\n        origin v.b == b\n    associate Dz.E is Mark\n" + Xy, true)]
    [InlineData("    associate Dz.E is Mark\n" + Xy + "    public func ge(self: ref/Self) -> Option<Wm<S{v}>>\n        origin v.a == a\n        origin v.b == b\n        return .None\n", true, "    func ge(self: ref/Self) -> Option<Self.E>\n")]
    [InlineData("    associate Dz.E is K9\n" + Xy + "    public func ge(self: ref/Self) -> Option<Wm<S{v}>>\n        origin v.a == a\n        origin v.b == b\n        return .None\n", false, "    func ge(self: ref/Self) -> Option<Self.E>\n")]
    public void AConformanceOwesWhatItsSpecificationsUseAsEvidence(string specification, bool owes, string requirement = "")
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives q\n" })
        {
            var source = $"{S}{Wm}contract Dz\n    associate E\n{requirement}struct Bo {{a, b}}\n    Self is Dz\n{specification}{NeedDz}{given}    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{specification} {given}", source, owes && given.Length == 0 ? "UnprovenOriginRelation_Kd need(s)" : string.Empty, null);
        }
    }

    // SPEC 8.5.4 (PLAN G3161; `g3471/ow/p/{fam,famcap}-*`): what a family's specification says beside the binding holds for every value of its Origins, which the specification proves.
    [Theory]
    [InlineData(" and Mark\n        origin v.a == a\n        origin v.b == step\n", "UnprovenOriginRelation_Kd Wm<S{v}> and Mark")]
    [InlineData(" and K9\n        origin v.a == a\n        origin v.b == step\n", "")]
    [InlineData("\n        origin v.a == a\n        origin v.b == step\n    associate Dz.El(step) is Mark\n", "UnprovenOriginRelation_Kd Mark")]
    public void AFamilysSpecificationProvesWhatItSaysBesideTheBinding(string specification, string records)
        => OriginRelationDiagnosticTest.AssertRecords(specification, $"{S}{Wm}contract Dz\n    associate El(step)\nstruct Bo {{a, b}}\n    Self is Dz\n    associate Dz.El(step) is Wm<S{{v}}>{specification}{Xy}{NeedDz}    return need(s)\n", records, null);

    // SPEC 8.3.2, 8.6.1, 8.9.2 (PLAN G3160; `g2677/second/review/p/or-i`, `g3471/ev/p/or-*`, `g3471/ow/p/{fn,late}-*`): what a use's `or` is proven by is evidence that it uses: it owes what its
    // proven alternatives need, as the paths of a conformance do, so one that needs nothing frees the others, wherever it stands. A clause of the Contract and one of a function are one.
    [Theory]
    [InlineData("Mark or i32", true)]
    [InlineData("(Mark and K9) or i32", true)]
    [InlineData("Mark or K9", false)]
    [InlineData("K9 or Mark", false)]
    public void AnAlternativeOwesWhatItsEvidenceNeeds(string alternatives, bool owes)
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives q\n" })
        {
            var records = owes && given.Length == 0 ? "UnprovenOriginRelation_Kd need(s)" : string.Empty;
            OriginRelationDiagnosticTest.AssertRecords($"{alternatives} {given}", $"{S}{Wm}contract Dz\n    associate E is {alternatives}\nstruct Bo {{a, b}}\n    Self is Dz\n    associate Dz.E is Wm<S{{v}}>\n{Vs}{NeedDz}{given}    return need(s)\n", records, null);
            OriginRelationDiagnosticTest.AssertRecords($"a function's {alternatives} {given}", $"{S}{Wm}func need<D>(d: ref/D) -> i32\n    D is {alternatives}\n    return 0\nfunc use(s: ref/Wm<S{{t}}>, x: ref/i32 during p, y: ref/i32 during q) -> i32\n    origin t.a == p\n    origin t.b == q\n{given}    return need(s)\n", records, null);
        }
    }

    // SPEC 8.3.2 (Exact assumption), 8.6.1 (PLAN G3160; `g3471/ow/ob/p/pi-*`): a premise that states the `or`, whole or as an operand of it, is a way to it that needs nothing, since each
    // caller has owed it; another `or` is none. T is Wm<R1<V>>, for which Mark needs `V outlives static`.
    [Theory]
    [InlineData("", "Mark or Nt", "UnprovenOriginRelation_Kd need(t)")]
    [InlineData("Mark or Nt", "Mark or Nt", "")]
    [InlineData("Mark or Nt", "(Mark or Nt) or Mt", "")]
    [InlineData("Mark or Nt", "Mt or (Mark or Nt)", "")]
    [InlineData("Nt or K9", "Mark or Nt", "UnprovenOriginRelation_Kd need(t)")]
    public void APremiseThatStatesTheAlternativesFreesThem(string premise, string alternatives, string records)
    {
        var stated = premise.Length == 0 ? string.Empty : $"    T is {premise}\n";
        var source = $"{S}{Wm}contract Mt\ncontract Nt\nstruct R1<T>\n    Self is K\n    public let r: Option<T>\n    public func mk(self: ref/Self) -> Option<ref/T during static> => .None\n    public func num(self: ref/Self) -> i32 => 0\n" +
            $"func need<X>(x: ref/X) -> i32\n    X is {alternatives}\n    return 0\nfunc use<T, V>(t: ref/T, v: ref/V) -> i32\n    T is Wm<R1<V>>\n{stated}    return need(t)\n";
        OriginRelationDiagnosticTest.AssertRecords($"{alternatives}: {premise}", source, records, null);
    }

    // SPEC 8.9.2, 8.13.2, 15.6.1 (PLAN G3160; `g3471/ow/rv2/p/{rp-clos,mn-cb-or,da-spec-or,rp-spec,sm-imp}-*`): what a Type or a Constraint gives by an `or` is what each operand gives that is not
    // Refuted there. Nt is Refuted at Wm<S{v}>, so it is Mark's `v.a outlives v.b`; at Wn<T8, S{v}> Nt needs nothing, so it is nothing, and what asks for Mark alone is refused.
    [Theory]
    [InlineData("a Function Type", "func use(x: ref/i32 during p, y: ref/i32 during q) -> i32\n    let c: (Option<Fo<#t>>, ref/#u) -> i32 = func [] (h, w) -> i32 => Nd.need(w)\n        origin t.a == p\n        origin t.b == q\n        origin u.a == p\n        origin u.b == q\n    return 0\n", "UnprovenOriginRelation_Kd Nd.need(w)")]
    [InlineData("a callback in a Field", "struct Vis {a, b}\n    public let on: (Option<Fo<#v>>, ref/#u) -> i32\n        origin v.a == a\n        origin v.b == b\n        origin u.a == a\n        origin u.b == b\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n    public init()\n        self.x = .None\n        self.y = .None\n        self.on = func [] (h, w) -> i32 => Nd.need(w)\n", "UnprovenOriginRelation_Kd Nd.need(w)")]
    [InlineData("a specialization", "func g<X>(x: ref/X) -> i32\n    X is Mark or Nt\n    return 0\nspecialize func g<#>(x: ref/#) -> i32\n    return Nd.need(x)\n", "UnprovenOriginRelation_Kd Nd.need(x)")]
    [InlineData("an implementation", "contract Cz\n    associate E\n    func take(self: ref/Self, h: ref/Fo<Self.E>, w: ref/Self.E) -> i32\n        Self.E is Mark or Nt\nstruct Bo {a, b}\n    Self is Cz\n    associate Cz.E is #v\n        origin v.a == a\n        origin v.b == b\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n    public func take(self: ref/Self, h: ref/Fo<#v>, w: ref/#u) -> i32\n        origin v.a == a\n        origin v.b == b\n        origin u.a == a\n        origin u.b == b\n        return Nd.need(w)\n", "UnprovenOriginRelation_Kd Nd.need(w)")]
    public void AnAlternativeGivesWhatEachThatMayHoldGives(string reader, string declarations, string records)
    {
        foreach (var (type, gives) in new[] { ("Wm<S@>", true), ("Wn<T8, S@>", false) })
        {
            // `#v` is the Type with the set v, `#` the one with none.
            var stated = System.Text.RegularExpressions.Regex.Replace(declarations, "#([a-z]?)", match => type.Replace("@", match.Groups[1].Length == 0 ? string.Empty : $"{{{match.Groups[1].Value}}}", StringComparison.Ordinal));
            OriginRelationDiagnosticTest.AssertRecords($"{reader}: {type}", $"{S}{Wm}{Wn}group Nd\n    public func need<X>(x: ref/X) -> i32\n        X is Mark\n        return 0\n{stated}", gives ? string.Empty : records, null);
        }
    }

    // SPEC 8.9.2, 15.6.1 (PLAN G3160; `g3471/ow/h1/p/{h1-clo,orboth-clo}-*`, `g3471/ow/rv2/p/lk-impl-i`): an operand that is Unknown is a way too, with what its own paths give; under a premise that
    // proves it (the requirement's `X is K8`) as well.
    [Theory]
    [InlineData("I is K8", false)]
    [InlineData("I is K8, Y is K", true)]
    public void AnUnknownAlternativeGivesWhatItsPathsGive(string condition, bool gives)
    {
        var types = $"{S}contract Mark\ncontract Nt\ncontract K8\nstruct Zw<I, Y>\n    Self is Mark when Y is K\n    Self is Nt when {condition}\n    public let i: Option<I>\n    public let y: Option<Y>\nstruct H<D>\n    D is Mark or Nt\n    public let d: Option<D>\n";
        const string Signature = "h: Option<H<Zw<I, S{t}>>>, x: ref/i32 during p, y: ref/i32 during q) -> ref/i32 during q\n        origin t.a == p\n        origin t.b == q\n";
        OriginRelationDiagnosticTest.AssertRecords($"a Function Type: {condition}", $"{types}func reader<I>(v: ref/i32 during p, w: ref/i32 during q, i: ref/I) -> i32\n    let c: (Option<H<Zw<I, S{{t}}>>>, ref/i32 during p) -> ref/i32 during q = func [] (h, x) -> ref/i32 during q => x\n        origin t.a == p\n        origin t.b == q\n    return 0\n", gives ? string.Empty : "UnprovenOriginContract_Kd func [] (h, x) -> ref/i32 during q => x", null);
        OriginRelationDiagnosticTest.AssertRecords($"an implementation: {condition}", $"{types}contract Cm\n    func m<I>(self: ref/Self, {Signature}        I is K8\nstruct Im\n    Self is Cm\n    public let n: i32\n    public func m<I>(self: ref/Self, {Signature}        return x\n", gives ? string.Empty : "IncompatibleContractImplementation_Kd Self is Cm", null);
    }

    // SPEC 8.6.1, 8.9.2, 15.6.1 (PLAN G3160, G3161; `g3471/ow/rv/p/assume-*`, `g3471/ow/rv2/p/{gf-ret-or,lk-call,lc-conf-t8}-*`): what a definition takes from its one proven alternative, or from the column
    // of its conformance, each use owes, also where another alternative that needs nothing holds there; where that one holds at the definition, it takes nothing.
    [Theory]
    [InlineData("contract Dz\n    associate E\n    associate R\n    func f(self: ref/Self) -> Option<Self.R>\nstruct Bo {a, b}\n    Self is Dz\n    associate Dz.E is Wm<S{v}> and Mark\n", "Bo{t}", "UnprovenOriginRelation_Kd need(s)")]
    [InlineData("contract Dz\n    associate E is Mark or Nt\n    associate R\n    func f(self: ref/Self) -> Option<Self.R>\nstruct Bo<X> {a, b}\n    Self is Dz\n    associate Dz.E is Wn<X, S{v}>\n", "Bo<T8>{t}", "UnprovenOriginRelation_Kd need(s)")]
    public void AUseOwesWhatTheComparisonTookFromTheColumn(string declarations, string type, string records)
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives q\n" })
        {
            var source = $"{S}{Wm}{Wn}{declarations}        origin v.a == a\n        origin v.b == b\n    associate Dz.R is ref/i32 during b\n{Xy}    public func f(self: ref/Self) -> Option<ref/i32 during a> => self.x\n{NeedDz.Replace("Bo{t}", type, StringComparison.Ordinal)}{given}    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{type} {given}", source, given.Length == 0 ? records : string.Empty, null);
        }
    }

    // The same of what a function takes from its signature (`gf-ret-or`, `lk-call`): at I, where Nt is Unknown, Mark's relation; at T8 nothing.
    [Theory]
    [InlineData("I", "", "UnprovenOriginRelation_Kd f<T8>(.None, x, y)")]
    [InlineData("I", "    origin p outlives q\n", "")]
    [InlineData("T8", "    origin p outlives q\n", "UnprovenOriginRelation_Kd x")]
    public void AUseOwesWhatADefinitionTookFromItsSignature(string at, string given, string records)
        => OriginRelationDiagnosticTest.AssertRecords($"{at} {given}", $"{S}{Wm}{Wn}func f<I>(h: Option<Fo<Wn<{at}, S{{t}}>>>, x: ref/i32 during p, y: ref/i32 during q) -> ref/i32 during q\n    origin t.a == p\n    origin t.b == q\n    return x\nfunc use(x: ref/i32 during p, y: ref/i32 during q) -> ref/i32 during q\n{given}    return f<T8>(.None, x, y)\n", records, null);

    // SPEC 8.6.1, 8.9.2 (PLAN G3160, G3161; `g3471/ow/ob/p/{ty,blk,fs}-*`): of two paths, each has what its own specification uses. One at the Type's level is both paths', so a use owes it; one in a
    // block is that path's alone, and a use that has the other path owes nothing; a family's holds by what each path gives.
    [Theory]
    [InlineData("", "", " and Mark", true)]
    [InlineData("", "", " and (Mark or Nt)", true)]
    [InlineData("", "", " and (Mark or K9)", false)]
    [InlineData(" and Mark", "", null, false)]
    [InlineData(" and (Mark or Nt)", "", null, false)]
    [InlineData(" and Mark", " and Mark", null, true)]
    [InlineData(" and Mark", " and (Mark or K9)", null, false)]
    public void APathOwesWhatItsOwnSpecificationsUse(string first, string second, string? level, bool owes)
    {
        const string At = "            origin v.a == a\n            origin v.b == b\n";
        var stated = level is null ? string.Empty : $"    associate Dz.E is Wm<S{{v}}>{level}\n        origin v.a == a\n        origin v.b == b\n";
        string[] clauses = ["    Self is Da when T is Mt\n" + (level is null ? $"        associate Dz.E is Wm<S{{v}}>{first}\n{At}" : string.Empty), "    Self is Db when T is Mt\n" + (level is null ? $"        associate Dz.E is Wm<S{{v}}>{second}\n{At}" : string.Empty)];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = $"{S}{Wm}contract Nt\ncontract Mt\nstruct Tm\n    Self is Mt\n    public let n: i32\ncontract Dz\n    associate E\ncontract Da: Dz\ncontract Db: Dz\nstruct Bo<T> {{a, b}}\n{paths}{stated}    public let t: Option<T>\n{Xy}" +
                NeedDz.Replace("Bo{t}", "Bo<Tm>{t}", StringComparison.Ordinal) + "    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{paths}{stated}", source, owes ? "UnprovenOriginRelation_Kd need(s)" : string.Empty, null);
        }
    }

    // SPEC 8.9.2, 15.2.3 (PLAN G3160): an alternative that is Unknown where the use stands is judged by the Final check, as an open path is.
    [Theory]
    [InlineData("Kz or i32", "q", "UnprovenOriginRelation_Kd need(w@ref)")]
    [InlineData("Kz or i32", "static", "")]
    [InlineData("Kz or K9", "q", "")]
    public void AnAlternativeThatIsDecidedLaterOwesWhatItsEvidenceNeeds(string alternatives, string origin, string records)
        => OriginRelationDiagnosticTest.AssertRecords($"{alternatives} {origin}", $"contract K9\n{Late.Replace("struct QQ<T> {a}\n", "struct QQ<T> {a}\n    Self is K9\n", StringComparison.Ordinal)}func need<N>(n: ref/N) -> i32\n    N is {alternatives}\n    return 0\nfunc go(x: ref/i32 during {origin}) -> i32\n{Open}    let w = QQ.init(p, x)\n    return need(w@ref)\n", records, null);

    // SPEC 8.6.1 (`joint3/review-diff/p/chain-*`, `joint3/review-diff/r2/p/c{d,e}-*`): what one conformance publishes for is read for the fewest inputs around it alone
    // (PublishedTypes): the binding of each Type names the next one's in two signatures, so a walk for each signature, or for each set of the inputs above it, would
    // double at every level.
    [Theory]
    [InlineData("()", "(i32)")]
    [InlineData("()", "(Rn during a)")]
    [InlineData("(Rn during a)", "()")]
    public void ANestedResultIsReadForTheFewestInputs(string first, string second)
    {
        long[] work = [.. new[] { 4, 8, 16 }.Select(Work)];
        Assert.True(work[0] > 0 && work[1] <= 4 * work[0] && work[2] <= 4 * work[1], string.Join(' ', work));

        long Work(int n)
        {
            var types = string.Concat(Enumerable.Range(0, n + 1).Select(i => $"struct R{i} {{a}}\n    Self is Kk\n    associate Kk.X is {(i == n ? "ref/i32 during a" : $"({first} -> (R{i + 1} during a).(Kk).X, {second} -> (R{i + 1} during a).(Kk).X)".Replace("Rn", $"R{i}", System.StringComparison.Ordinal))}\n    public let r: ref/i32 during a\n"));
            var c = CompilationTestHelper.ParseSuccess($"contract Kk\n    associate X\n{types}");
            c.Binding.OriginProofMetrics = new();
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.OriginProofMetrics.WellFormedParts;
        }
    }

    // SPEC 8.6.1 (`subject/b2/k/p/oin-*`): a projection of another instance of the conforming Type names that instance's binding, not Self's.
    [Theory]
    [InlineData("static", "")]
    [InlineData("a", "UnprovenOriginRelation_Kd use(h)")]
    public void AnotherInstancesBindingIsNotSelfs(string at, string records)
    {
        var source = $"{Zn}contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\nstruct Sc {{a}}\n    Self is Ca\n    associate Pa.L is Option<(Sc during {at}).(Ca).It>\n    associate Ca.It is (Zn<ref/i32 during a> during static).(Kk).X\n" +
            "    public let x: Option<ref/i32 during a>\nfunc use<T>(t: ref/T) -> i32\n    T is Pa\n    return 0\nfunc u(h: ref/Sc) -> i32 => use(h)\n";
        OriginRelationDiagnosticTest.AssertRecords(at, source, records, null);
    }

    // SPEC 8.6.1 (`subject/b2/k/p/{rest,ord}-{ev,nm}-*`): what a projection's subject owes as formed is one, whichever path of the pass meets the first
    // premise. Here `Hh`'s alone has one, and it is declared after the Type whose binding, or the child's that this one names, rests on it, or before.
    [Theory]
    [InlineData("the binding's own, last", "    associate Pa.L is " + Dl + "    associate Ca.It is i32\n", false)]
    [InlineData("the binding's own, first", "    associate Pa.L is " + Dl + "    associate Ca.It is i32\n", true)]
    [InlineData("a nested result's, last", "    associate Pa.L is () -> " + Dl + "    associate Ca.It is i32\n", false)]
    [InlineData("a nested result's, first", "    associate Pa.L is () -> " + Dl + "    associate Ca.It is i32\n", true)]
    [InlineData("a named binding's, last", "    associate Pa.L is Self.(Ca).It\n    associate Ca.It is " + Dl, false)]
    [InlineData("a named binding's, first", "    associate Pa.L is Self.(Ca).It\n    associate Ca.It is " + Dl, true)]
    public void AFormedSubjectOwesTheSameWhicheverPathMeetsAPremiseFirst(string form, string bindings, bool first)
    {
        foreach (var given in new[] { string.Empty, "    origin t.a outlives static\n" })
        {
            var type = $"struct Sc {{a}}\n    Self is Ca\n{bindings}    public let x: Option<ref/i32 during a>\n";
            var source = $"{Zn}contract Hh\n    associate Ih\ncontract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n{(first ? Dd + type : type + Dd)}" +
                $"func use<T>(t: ref/T) -> i32\n    T is Pa\n    return 0\nfunc u(h: ref/Sc{{t}}) -> i32\n{given}    return use(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length == 0 ? "UnprovenOriginRelation_Kd use(h)" : string.Empty, null);
        }
    }

    // SPEC 8.6.1 (`subject/b2/k/p3`, the reviewer's `k3-lib-*`): nor does it depend on a conformance that nothing here names. The premise is that of a
    // library Type's binding, which no path of the program has; the program's one premise, if any, is `Un`'s, declared before or after.
    [Theory]
    [InlineData("a binding", "", "    associate Pa.L is " + Al + "\n", "UnprovenOriginRelation_Kd use(h)", "")]
    [InlineData("a nested result", "", "    associate Pa.L is () -> " + Al + "\n", "UnprovenOriginRelation_Kd use(h)", "")]
    [InlineData("a bound reference", "contract Rr<T>\n    associate Y\n", "    associate Pa.L is i32\n    Self is Rr<" + Al + ">\n    associate Rr<" + Al + ">.Y is i32\n", "", "")]
    [InlineData("a binding of the program that names the library's", Di, "    associate Pa.L is Zh<Di<Array<ref/i32 during a>>.(Hh).Ih>.(Kk).X\n", "InvalidOriginBinding_Kd T.(Iterable).IteratorType(static); UnprovenOriginRelation_Kd use(h)", "InvalidOriginBinding_Kd T.(Iterable).IteratorType(static)")]
    public void AnUnrelatedConformanceDecidesNothing(string form, string declared, string bindings, string open, string given)
    {
        const string Un = "contract Uu\n    associate U\nstruct Un {c}\n    Self is Uu\n    associate Uu.U is Option<ref/(ref/i32 during static) during c>\n    public let z: Option<ref/i32 during c>\n";
        foreach (var (before, after) in new[] { (string.Empty, string.Empty), (Un, string.Empty), (string.Empty, Un) })
        {
            foreach (var (clause, records) in new[] { (string.Empty, open), ("    origin t.a outlives static\n", given) })
            {
                var source = $"{Zn}contract Hh\n    associate Ih\ncontract Pa\n    associate L\n{before}{declared}struct Sc {{a, b}}\n    Self is Pa\n{bindings}    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n" +
                    $"{after}func use<T>(t: ref/T) -> i32\n    T is Pa\n    return 0\nfunc u(h: ref/Sc{{t}}) -> i32\n{clause}    return use(h)\n";
                OriginRelationDiagnosticTest.AssertRecords($"{form} {before.Length} {after.Length} {clause}", source, records, null);
            }
        }
    }

    // SPEC 8.6.1, 8.8.3: the verification of the ancestor's conformance assumes the same (`nx` returns its result at a, L is at b), nothing that only the
    // child's other binding needs.
    [Theory]
    [InlineData("the child's binding", "Option<" + Zx + ">", "i32", "")]
    [InlineData("another binding of the child", "Option<i32>", "Option<" + Zx + ">", "IncompatibleContractImplementation_Kd Self is Ca")]
    public void AnAncestorsConformanceAssumesWhatItsBindingNames(string form, string it, string other, string records)
    {
        var source = $"{Zn}contract Pa\n    associate L\n    func nx(self: ref/Self) -> Self.L\ncontract Ca: Pa\n    associate It\n    associate Ot\n    associate Pa.L is It\nstruct H {{a, b}}\n    Self is Ca\n" +
            $"    associate Ca.It is (ref/i32 during b, {it})\n    associate Ca.Ot is {other}\n    public let x: ref/i32 during a\n    public let y: Option<ref/i32 during b>\n    public func nx(self: ref/Self) -> (ref/i32 during a, Option<i32>) => (self.x, .None)\n";
        OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);
    }

    // SPEC 8.6.1, 8.5.4: a Contract's clause that no binding holds keeps its condition where it is written: a Constraint's argument, a clause of its own.
    [Theory]
    [InlineData("a binding", "    associate L is (Zn<Self.In> during static).(Kk).X\n", "")]
    [InlineData("a Constraint", "    associate L is Mk<(Zn<Self.In> during static).(Kk).X>\n", "UnprovenConstraint_Kd contract")]
    [InlineData("a clause", "    associate L\n    Self.L is (Zn<Self.In> during static).(Kk).X\n", "UnprovenConstraint_Kd contract")]
    public void AContractsClauseOwesWhatNoBindingHolds(string form, string clause, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{Zn}contract Mk<E>\ncontract Pa\n    associate In\n{clause}", records, null);

    // SPEC 3.5, 13.4, 7.3, 15.1.6 (the owner's O-828: "an operation that needs no proof of the conditional Copy"): a Move, a borrow, an inspection and
    // a Copy of another part owe nothing, nor does the declaration of a holder.
    [Theory]
    [InlineData("    let c = s@move\n    return c.n\n")]
    [InlineData("    let c = s@ref\n    let d = c\n    return d.peek()\n")]
    [InlineData("    let c = func [s@move] () -> i32 => s.n\n    return c()\n")]
    [InlineData("    let c = s.v\n    let d = s.v\n    return s.n\n")]
    [InlineData("    let v = 3\n    return match v\n        0 => 0\n        let n => n@follow\n")] // a whole Subject's binding Copies a reference (SPEC 15.1.6)
    [InlineData("    let v = 3\n    return match v\n        let n if n@follow > 1 => n@follow\n        _ => 0\n")]
    [InlineData("    return match p\n        0 => 0\n        let n => n@follow\n")]
    public void WhatNeedsNoCopyOwesNothing(string body)
        => OriginRelationDiagnosticTest.AssertRecords(body, $"{S}{Ky}{Hd}func k(p: ref/i32, q: ref/i32, {OnKy}) -> i32\n    origin t.a == p\n    origin t.b == q\n{body}", string.Empty, null);

    // SPEC 8.5.2, 15.6.1, 15.6.4 step 3 "read before their projections are resolved" (PLAN G2242; `g2242/c3/p/d*`, `c2/r3/review/p/{c10,j12}-prhid-*`):
    // a projection whose binding names no Origin of its subject (`It` is i32) is a use of the conformance in the contract that writes it. The
    // definition assumes `u outlives v` (it returns x at v), and each use owes it.
    [Theory]
    [InlineData("a parameter", "func f(w: (Zi{t}).(Srt).It, " + Uv, "f(1, x, y)")]
    [InlineData("an input of a nested signature", "func f(g: ((Zi{t}).(Srt).It) -> i32, " + Uv, "f(func [] (w: i32) -> i32 => w, x, y)")]
    [InlineData("a where clause", "func f<T>(w: T, x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n    T is (Zi{t}).(Srt).It\n    origin t.p == u\n    origin t.q == v\n    return x\n", "f(1, x, y)")]
    [InlineData("a result", "func f(x: ref/i32 during u, y: ref/i32 during v) -> ((Zi{t}).(Srt).It, ref/i32 during v)\n    origin t.p == u\n    origin t.q == v\n    return (1, x)\n", "f(x, y).1")]
    [InlineData("a Field", "struct Hp {a, b}\n    public let w: (Zi{t}).(Srt).It\n        origin t.p == a\n        origin t.q == b\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\nfunc f(h: Option<Hp{t}>, x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n    origin t.a == u\n    origin t.b == v\n    return x\n", "f(.None, x, y)")]
    [InlineData("a binding", "contract Oc\n    associate Ob\nstruct Bn {a, b}\n    Self is Oc\n    associate Oc.Ob is (Zi{t}).(Srt).It\n        origin t.p == a\n        origin t.q == b\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\nstruct Nd<T>\n    T is Oc\n    public let v: Option<T>\nfunc f(h: Option<Nd<Bn{t}>>, x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n    origin t.a == u\n    origin t.b == v\n    return x\n", "f(.None, x, y)")]
    [InlineData("a getter's result", "struct Cp {a, b}\n    public let x: Option<ref/i32 during a>\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = .Some(x)\n        self.y = y\n    public computed c: ((Zi{t}).(Srt).It, ref/i32 during b)\n        origin t.p == a\n        origin t.q == b\n        get() -> (i32, ref/i32 during b) => (1, self.y)\n", "Cp.init(x, y).c.1", "Cp.init(x, y)")]
    [InlineData("an accessor's own header", "struct Zb<T> {o}\n    Self is Srt\n    associate Srt.It is i32\n    associate Srt.Jt is Option<ref/T during o>\n    public let x: Option<T>\n    public let y: Option<ref/i32 during o>\nstruct Cp {a, b}\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n    public computed c: (i32, ref/i32 during b)\n        get() -> ((Zb<ref/i32 during a> during b).(Srt).It, ref/i32 during b) => (1, self.x)\n", "Cp.init(x, y).c.1", "Cp.init(x, y)")]
    [InlineData("the subject's own formation", "struct Nx<T>\n    T is Srt\n    Self is Srt\n    associate Srt.It is i32\n    associate Srt.Jt is i32\n    public let v: Option<T>\nfunc f(w: Nx<Zi{t}>.(Srt).It, " + Uv, "f(1, x, y)")]
    public void AWrittenProjectionIsAUseOfItsConformance(string form, string declarations, string call, string owed = "")
    {
        foreach (var given in new[] { string.Empty, "    origin p outlives q\n" })
        {
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", $"{Zi}{declarations}func esc(x: ref/i32 during p, y: ref/i32 during q) -> ref/i32 during q\n{given}    return {call}\n", given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd " + (owed.Length == 0 ? call : owed), null);
        }

        // SPEC 15.6.4 step 3, 10.8: an Origin of the callee's own signature takes the condition as a bound, so v is the meet of p and q here; the
        // Origins of a getter's receiver are the construction's, which that call has fixed.
        var records = owed.Length == 0 ? string.Empty : "UnprovenOriginRelation_Kd " + owed;
        OriginRelationDiagnosticTest.AssertRecords(form, $"{Zi}{declarations}func esc(x: ref/i32 during p, y: ref/i32 during q) -> i32\n    let r = {call}\n    return r@follow\n", records, null);
    }

    // SPEC 15.3.4: a nested signature's result is a Type of the declaration that contains it, which proves what its projection uses.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd (Zi{t}).(Srt).It")]
    [InlineData("    origin u outlives v\n", "")]
    public void AProjectionInANestedResultIsProvenWhereItIsWritten(string given, string records)
        => OriginRelationDiagnosticTest.AssertRecords(given, $"{Zi}func f(g: (i32) -> (Zi{{t}}).(Srt).It, x: ref/i32 during u, y: ref/i32 during v) -> i32\n    origin t.p == u\n    origin t.q == v\n{given}    return 0\n", records, null);

    // SPEC 8.5.4, 8.6.1 (PLAN G2242 (3)): what the binding of a family uses as evidence, for its Contract's clause, its own formation or a projection
    // that it writes: a relation over the family's Origins is proven by the specification, from the family's domain, for every value; any other
    // belongs to the conformance and each use owes it, and the domain proves none of those, nor a member's comparison. S{a, b} is K needs a outlives b,
    // W<T> is K that T is Owned by static. A family that the Contract fixes has no
    // specification: its Contract's domain proves them there (Temporary: what that leaves is a located limit).
    [Theory]
    [InlineData("an Origin of the Type", "contract C\n    associate El(step) is K for ref/Self during step\n", "    Self is C\n    associate C.El(step) is S{r}\n        origin r.a == step\n        origin r.b == c\n", "UnprovenOriginRelation_Kd S{r}")]
    [InlineData("the domain", "contract C\n    associate El(step) is K for ref/Self during step\n", "    Self is C\n    associate C.El(step) is S{r}\n        origin r.a == c\n        origin r.b == step\n", "")]
    [InlineData("no Origin of the family", "contract C\n    associate El(step) is K for ref/Self during step\n", "    Self is C\n    associate C.El(step) is S{r}\n        origin r.a == c\n        origin r.b == d\n", "UnprovenOriginRelation_Kd each(h)")]
    [InlineData("two Origins", "contract C\n    associate El(s, t) is K\n", "    Self is C\n    associate C.El(s, t) is S{r}\n        origin r.a == s\n        origin r.b == t\n", "UnprovenOriginRelation_Kd S{r}")]
    [InlineData("the requirement's clause", "contract C\n    associate El(s, t) is K\n        origin s outlives t\n", "    Self is C\n    associate C.El(s, t) is S{r}\n        origin r.a == s\n        origin r.b == t\n", "")]
    [InlineData("a child's clause", "contract P\n    associate El(s, t)\ncontract C: P\n    associate P.El(s, t) is K\n", "    Self is C\n    associate P.El(s, t) is S{r}\n        origin r.a == s\n        origin r.b == t\n", "UnprovenOriginRelation_Kd S{r}")]
    [InlineData("a formation", "contract C\n    associate El(s, t)\n", "    Self is C\n    associate C.El(s, t) is Bx<S{r}>\n        origin r.a == s\n        origin r.b == t\n", "UnprovenOriginRelation_Kd Bx<S{r}>")]
    [InlineData("a formation in the domain", "contract C\n    associate El(s, t)\n        origin s outlives t\n", "    Self is C\n    associate C.El(s, t) is Bx<S{r}>\n        origin r.a == s\n        origin r.b == t\n", "")]
    [InlineData("a projection", "contract C\n    associate El(s, t)\n", "    Self is C\n    associate C.El(s, t) is (S{r}).(K).Tag\n        origin r.a == s\n        origin r.b == t\n", "UnprovenOriginRelation_Kd (S{r}).(K).Tag")]
    [InlineData("a Type parameter beside the family's Origin", "contract C\n    associate El(step) is K for ref/(ref/i32 during step) during static\n", "    Self is C\n    associate C.El(step) is W<ref/T during step>\n", "UnprovenOriginRelation_Kd each(h)")]
    [InlineData("what the domain relates through the family", "contract C\n    associate El(step) is K for (ref/Self during step, ref/(ref/i32 during step) during static)\n", "    Self is C\n    associate C.El(step) is S{r}\n        origin r.a == c\n        origin r.b == static\n", "UnprovenOriginRelation_Kd each(h)")]
    [InlineData("a comparison", "contract C\n    associate El(step) for (ref/Self during step, ref/(ref/i32 during step) during static)\n    func out(self: ref/Self) -> ref/i32 during static\n", "    Self is C\n    associate C.El(step) is (ref/(ref/i32 during c) during step, ref/(ref/i32 during step) during static)\n", "IncompatibleContractImplementation_Kd Self is C")]
    [InlineData("fixed by the Contract", "contract P\n    associate El(s, t) is S{r}\n        origin r.a == s\n        origin r.b == t\ncontract C: P\n    associate P.El(s, t) is K\n", "    Self is C\n", "Unsupported_Kd Self is C")]
    [InlineData("fixed by the Contract, in its domain", "contract P\n    associate El(s, t) is S{r}\n        origin r.a == s\n        origin r.b == t\n        origin s outlives t\ncontract C: P\n    associate P.El(s, t) is K\n", "    Self is C\n", "")]
    [InlineData("fixed by a child, in its parent's domain", "contract O\n    associate El(s, t)\n        origin s outlives t\ncontract P: O\n    associate O.El(s, t) is S{r}\n        origin r.a == s\n        origin r.b == t\ncontract C: P\n    associate O.El(s, t) is K\n", "    Self is C\n", "")]
    [InlineData("fixed by the Contract to a Type that needs it", "contract C\n    associate El(s, t) is Bx<S{r}>\n        origin r.a == s\n        origin r.b == t\n", "    Self is C\n", "")]
    [InlineData("fixed by the Contract, against its domain", "contract P\n    associate El(s, t) is S{r}\n        origin r.a == t\n        origin r.b == s\n        origin s outlives t\ncontract C: P\n    associate P.El(s, t) is K\n", "    Self is C\n", "Unsupported_Kd Self is C")]
    public void AFamilysConditionsAreProvenByItsSpecification(string form, string contracts, string conformance, string records)
    {
        var body = "contract K\n    associate Out\n    associate Tag\n    func mk(self: ref/Self) -> Self.Out\n    func tag(self: ref/Self) -> Self.Tag\n" +
            "struct S {a, b}\n    Self is K\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
            "    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during b> => .None\n    public func tag(self: ref/Self) -> i32 => 0\n" +
            "struct W<T>\n    Self is K\n    public let x: Option<T>\n    public init(x: Option<T>) => self.x = x@move\n    public func mk(self: ref/Self) -> Option<ref/T during static> => .None\n    public func tag(self: ref/Self) -> i32 => 0\n" +
            "struct Bx<T>\n    T is K\n    public let v: Option<T>\n    public init(v: Option<T>) => self.v = v@move\n" + contracts +
            "struct H<T> {c, d}\n" + conformance + "    public let x: ref/i32 during c\n    public let y: ref/i32 during d\n    public let z: Option<T>\n" +
            "    public init(x: ref/i32 during c, y: ref/i32 during d)\n        self.x = x\n        self.y = y\n        self.z = .None\n    public func out(self: ref/Self) -> ref/i32 during c => self.x\n" +
            "func each<T>(t: ref/T) -> i32\n    T is C\n    return 0\nfunc use(h: ref/H<ref/i32 during v>) -> i32 => each(h)\n";
        OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3585; `g3471/ow/{rv/p/lc-proj-a-i,sp/p}`): a specification holds for each path that it specifies, by what that path gives, whichever
    // clause stands first: one at the Type's level for each path of the identity, one in a block for that conformance's alone. K of S{a, b} needs `a outlives b`,
    // which Gives' condition gives, Part's together with `m outlives b`, and Bare's does not.
    [Theory]
    [InlineData("a path that gives nothing", Gives, Bare, Level, "", "UnprovenOriginRelation_Kd S{r}")]
    [InlineData("each path gives it", Gives, Gives, Level, "", "")]
    [InlineData("the declaration gives it", Gives, Bare, Level, "    origin a outlives b\n", "")]
    [InlineData("one path with the declaration", Gives, Part, Level, "    origin m outlives b\n", "")]
    [InlineData("one path without the declaration", Gives, Part, Level, "", "UnprovenOriginRelation_Kd S{r}")]
    [InlineData("a block beside another's", Gives + InBlock, Bare + InBlock, "", "", "UnprovenOriginRelation_Kd S{r}")]
    [InlineData("each block gives it", Gives + InBlock, Gives + InBlock, "", "", "")]
    public void ASpecificationHoldsByWhatEachPathThatItSpecifiesGives(string form, string first, string second, string level, string declared, string records)
    {
        string[] clauses = [$"    Self is Da when T is Mt\n{first}", $"    Self is Db when T is Mt\n{second}"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = Fixing + $"contract Ds\n    associate E\n    associate El(step) is K\ncontract Da: Ds\ncontract Db: Ds\nstruct Bt<T> {{a, b, m}}\n{declared}{paths}{level}" +
                "    public let t: Option<T>\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n    public let z: Option<ref/i32 during m>\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form}: {paths}", source, records, null);
        }
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3585; `g3471/ow/sp/p/fix-*`): so does what a Contract says of a family that a Contract fixes: Mi's clause is a condition of the path of
    // Mi, which a use of `Bt is Mi` takes without Ci's. K of Zk<V>{s} needs that V outlives s, which `a outlives static` gives.
    [Theory]
    [InlineData("the child's binding", "Ci<ref/i32 during a>.F", "Po<ref/i32 during a>.E", "Unsupported_Kd Self is Ci<ref/i32 during a>")]
    [InlineData("the parent's binding", "Po<ref/i32 during a>.E", "Ci<ref/i32 during a>.F", "")]
    public void AFixedFamilysClauseHoldsByWhatItsOwnPathGives(string form, string gives, string bare, string records)
    {
        var source = Fixing + "struct Zk<V> {s}\n    Self is K\n    public let x: Option<V>\n    public let y: Option<ref/i32 during s>\n    public func mk(self: ref/Self) -> Option<ref/V during s> => .None\n" +
                "contract Po<V>\n    associate E\n    associate El(step) is Zk<V>{r}\n        origin r.s == step\ncontract Mi<V>: Po<V>\n    associate Po<V>.El(step) is K\ncontract Ci<V>: Mi<V>\n    associate F\n" +
                $"struct Bt {{a}}\n    Self is Ci<ref/i32 during a>\n    associate {gives} is Option<i32> and Option<Pj<S{{v}}>.(Q).X>\n        origin v.a == a\n        origin v.b == static\n" +
                $"    associate {bare} is Option<i32>\n    public let x: Option<ref/i32 during a>\n";
        OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3585; `g3471/ow/rl/p/{ms,mt,mhq,mse}-*`): so does one that names one of two references which are one conformance in the Type's head scope
    // alone: by its Contract's clause, by its Type's well-formedness and by the evidence in it. A use owes nothing where one path gives nothing, so only it is refused.
    [Theory]
    [InlineData("    N is i32\n", "N", " is K", "El(step) is S{r}\n" + At, "UnprovenOriginRelation_Kd S{r}")]
    [InlineData("    N is Pt\n    N.(Pt).Y is i32\n", "N.(Pt).Y", " is K", "El(step) is S{r}\n" + At, "UnprovenOriginRelation_Kd S{r}")]
    [InlineData("    N is Pt\n    N.(Pt).Y is i32\n", "N.(Pt).Y", "", "Ds<i32>.El(step) is Option<ref/(ref/i32 during a) during (b and step)>\n", "InvalidOriginBinding_Kd Ds<i32>.El(step) is Option<ref/(ref/i32 during a) during (b and step)>; UnprovenOriginRelation_Kd ref/(ref/i32 during a) during (b and step)")]
    [InlineData("    N is i32\n", "N", "", "El(step) is Zl<S{r}>\n" + At, "UnprovenOriginRelation_Kd Zl<S{r}>")]
    public void ASpecificationOfJoinedReferencesHoldsByWhatEachPathGives(string joined, string argument, string required, string specification, string records)
    {
        foreach (var (first, second) in new[] { (Gives, Bare), (Bare, Gives), (Gives, Gives) })
        {
            string[] clauses = ["    Self is Da when T is Mt\n" + first.Replace("Ds.", "Ds<i32>."), $"    Self is Db<{argument}> when T is Mt\n" + second.Replace("Ds.", $"Ds<{argument}>.")];
            foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
            {
                var source = Fixing + "struct Zl<Y>\n    Y is K\n    public let y: Option<Y>\ncontract Pt\n    associate Y\n" +
                    $"contract Ds<V>\n    associate E\n    associate El(step){required}\ncontract Da: Ds<i32>\ncontract Db<V>: Ds<V>\nstruct Bt<T, N> {{a, b}}\n{joined}{paths}    associate {specification}" +
                    "    public let t: Option<T>\n    public let n: Option<N>\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n";
                OriginRelationDiagnosticTest.AssertRecords($"{argument}: {paths}", source, first == second ? string.Empty : records, null);
            }
        }
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3585; `g3471/ow/rl/p/{one-k8-v,one-solo7n-i}`): the evidence in a specification may need of one path what another path of it is free of: where T
    // is Nt, Wz is Mk without `S{r} is K`. Each path is asked for its own.
    [Theory]
    [InlineData(Gives, "")]
    [InlineData(Bare, "UnprovenOriginRelation_Kd Nz<Wz<T, S{r}>>")]
    public void EvidenceInASpecificationHoldsForThePathThatNeedsIt(string first, string records)
    {
        var source = Fixing + "contract Nt\ncontract Mk\ncontract MkA: Mk\ncontract MkB: Mk\nstruct Wz<T, Y>\n    Self is MkA when Y is K\n    Self is MkB when T is Nt\n    public let t: Option<T>\n    public let y: Option<Y>\n" +
            "struct Nz<Y>\n    Y is Mk\n    public let y: Option<Y>\ncontract Ds\n    associate E\n    associate El(step)\ncontract Da: Ds\ncontract Db: Ds\n" +
            $"struct Bt<T> {{a, b}}\n    Self is Da when T is Mt\n{first}    Self is Db when T is Nt\n{Bare}    associate Ds.El(step) is Nz<Wz<T, S{{r}}>>\n{At}" +
            "    public let t: Option<T>\n    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n";
        OriginRelationDiagnosticTest.AssertRecords(first, source, records, null);
    }

    // SPEC 8.6.1, 8.8.3 (PLAN G3585; `g3471/ow/rl/p/fixev-mi-v`): Mi's clause on the family that Po fixes needs `a outlives static`, which the evidence of Po's own clause needs of
    // each use of Po, and so of each use of Mi.
    [Fact]
    public void AFixedFamilysClauseHoldsByWhatTheParentsEvidenceNeeds()
    {
        var source = Fixing + "contract Mark\nstruct Wm<Y>\n    Self is Mark when Y is K\n    public let y: Option<Y>\n" +
            "struct Zk<V> {s}\n    Self is K\n    public let x: Option<V>\n    public let y: Option<ref/i32 during s>\n    public func mk(self: ref/Self) -> Option<ref/V during s> => .None\n" +
            "contract Po<V>\n    associate E is Mark\n    associate El(step) is Zk<V>{r}\n        origin r.s == step\ncontract Mi<V>: Po<V>\n    associate Po<V>.El(step) is K\n" +
            "struct Bt {a}\n    Self is Mi<ref/i32 during a>\n    associate Po<ref/i32 during a>.E is Wm<S{v}>\n        origin v.a == a\n        origin v.b == static\n    public let x: Option<ref/i32 during a>\n";
        OriginRelationDiagnosticTest.AssertRecords("the parent's evidence", source, string.Empty, null);
    }

    // SPEC 8.9.2, 8.8.2, 15.6.1 (PLAN G2242, G2923; `joint-1222/review/p/rv-every-v`, `rv-ftna-v`, `p-b2/gvf-*`): what the well-formed input of a
    // Function Type gives is read over the available paths of `Op<Two{t}, D> is PA`, in either order: CA's needs `a outlives b` and CC's
    // nothing. A path whose condition is Refuted at the Type (SPEC 8.2.3: heads that differ, whatever Origins stand beside them) is none of them, so the input gives what f owes. One that a use may have proven
    // counts, so it gives nothing: an Origin that is `static` there, an equal one, a Type parameter; f, a definition, chooses CA's and its
    // uses owe the relation (O-829 (D)). One that is Proven leaves f itself nothing.
    [Theory]
    [InlineData("D is MC", "i32", "", "", "")]
    [InlineData("D is Copy", "Pl", "", "", "")]
    [InlineData("D is Copy, D is MC", "i32", "", "", "")]
    [InlineData("T is ME, T.Va is MC", "i32", "", "", "")]
    [InlineData("T is MD<D>", "i32", "", "", "")]
    [InlineData("T is Option<i64>", "i32", "", "", "")]
    [InlineData("D is Option<T>", "ref/i32 during k", "", "", "")]
    [InlineData("D is Owned", "i32", "", "", "UnprovenOriginRelation_Kd x")]
    [InlineData("D is Owned", "ref/i32 during k", "", "", "UnprovenOriginContract_Kd f")]
    [InlineData("T is MD<D>", "ref/i32 during k", "", "", "UnprovenOriginContract_Kd f")]
    [InlineData("D is MC", "E", "<E>", "", "UnprovenOriginContract_Kd f<E>")]
    [InlineData("D is Copy, D is MC", "E", "<E>", "    E is Copy\n", "UnprovenOriginContract_Kd f<E>")]
    public void ATypeGivesWhatItsAvailablePathsNeed(string condition, string d, string binder, string premises, string records)
    {
        string[] clauses = ["    Self is CA when T is MA\n", $"    Self is CC when {condition}\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = "contract MA\n    associate Wa\ncontract MC\ncontract MD<A>\ncontract ME\n    associate Va\nstruct Two {a, b}\n    Self is MA\n" +
                "    associate MA.Wa is Option<ref/(ref/i32 during a) during b>\n    Self is MD<ref/i32 during a>\n    Self is ME\n    associate ME.Va is i32\n" +
                "    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\nstruct Pl\n    public let n: i32\n" +
                $"contract PA\ncontract CA: PA\ncontract CC: PA\nstruct Op<T, D>\n{paths}    public let v: Option<T>\n    public let d: Option<D>\n" +
                $"struct Box<T>\n    T is PA\n    public let v: Option<T>\nfunc f{binder}(w: Option<Box<Op<Two{{t}}, {d}>>>, x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n" +
                premises + "    origin t.a == u\n    origin t.b == v\n    return x\n";
            var value = $"func h{binder}(x: ref/i32 during p, y: ref/i32 during q{(d.Contains('k') ? ", z: ref/i32 during k" : string.Empty)}) -> i32\n{premises}    let g: (Option<Box<Op<Two{{t}}, {d}>>>, ref/i32 during p, ref/i32 during q) -> ref/i32 during q = f{binder}\n" +
                "        origin t.a == p\n        origin t.b == q\n    return 0\n";
            OriginRelationDiagnosticTest.AssertRecords(paths, source, records.EndsWith(" x", StringComparison.Ordinal) ? records : string.Empty, null);
            if (!records.EndsWith(" x", StringComparison.Ordinal))
            {
                OriginRelationDiagnosticTest.AssertRecords(paths, source + value, records, null);
            }
        }
    }

    // SPEC 8.9.2: what each path proves by all of its conditions, not what each states: Fc owes `c outlives m` and `m outlives d`, Fa `c outlives d`
    // alone, or the same two, so a well-formed input gives g the relation that f owes, whichever clause stands first (`joint-1222/review/p3/rl-two-v`).
    [Theory]
    [InlineData("MA", "")]
    [InlineData("MB", "")]
    [InlineData("MC", "UnprovenOriginContract_Kd f")]
    public void ATypeGivesWhatEachPathsConditionsProveTogether(string other, string records)
    {
        string[] clauses = [$"    Self is Fa when E is {other}\n", "    Self is Fc when E is MB\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source =
                "contract MA\n    associate Wa\ncontract MB\n    associate Wb\n    associate Wc\ncontract MC\n    associate Wd\ncontract Fw\ncontract Fa: Fw\ncontract Fc: Fw\nstruct Two {c, m, d}\n    Self is MA\n" +
                "    associate MA.Wa is Option<ref/(ref/i32 during c) during d>\n    Self is MB\n    associate MB.Wb is Option<ref/(ref/i32 during c) during m>\n    associate MB.Wc is Option<ref/(ref/i32 during m) during d>\n" +
                "    Self is MC\n    associate MC.Wd is Option<ref/(ref/i32 during c) during m>\n    public let x: Option<ref/i32 during c>\n    public let y: Option<ref/i32 during m>\n    public let z: Option<ref/i32 during d>\n" +
                $"struct S<E>\n{paths}    public let e: Option<E>\nstruct Table<T>\n    T is Fw\n    public let v: Option<T>\n" +
                "func f(t: Option<Table<S<Two{s}>>>, x: ref/i32 during u, y: ref/i32 during v) -> ref/i32 during v\n    origin s.c == u\n    origin s.d == v\n    origin u outlives v\n    return x\n" +
                "func h(x: ref/i32 during p, y: ref/i32 during q, z: ref/i32 during e) -> i32\n    let g: (Option<Table<S<Two{s}>>>, ref/i32 during p, ref/i32 during q) -> ref/i32 during q = f\n" +
                "        origin s.c == p\n        origin s.d == q\n        origin s.m == e\n    return 7\n";
            OriginRelationDiagnosticTest.AssertRecords(paths, source, records, null);
        }
    }

    // SPEC 8.9.2, 15.3.6: two slots of an annotation that its clauses make one Origin are one Origin to the comparison of the paths: Name's owes
    // `a outlives b`, Text's `a outlives c`, and b and c are both q. Where c is a itself, Text's path promises nothing about q, and a use may choose
    // it: the last row's result would keep an element that its caller replaces (`joint-1222/review-last/p/a5-day-v`, `review-merge/{p/r2-triv-i,b/day-leak-i}`).
    [Theory]
    [InlineData(TwoBorrows + "        origin s.c == q\n    return 7\n", "")]
    [InlineData(TwoBorrows + "        origin s.c == p\n    return 7\n", "UnprovenOriginRelation_Kd a")]
    [InlineData("func last(x: ref/i32 during q, c: uniq/Array<i32>) -> ref/i32 during q\n    let z = c@follow[0]@ref\n    let g: (Option<Page<List<Pair{s}>>>, ref/i32 during z) -> ref/i32 during q = func [] (t, a) => a\n        origin s.a == z\n        origin s.b == q\n        origin s.c == z\n    return g(.None, z)\n", "UnprovenOriginRelation_Kd a")]
    public void ThePathsOfAnAnnotationAreComparedOverItsOrigins(string use, string records)
    {
        string[] clauses = ["    Self is ShowName when E is Name\n", "    Self is ShowText when E is Text\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source =
                "contract Name\n    associate N\ncontract Text\n    associate X\ncontract Show\ncontract ShowName: Show\ncontract ShowText: Show\n" +
                "struct Pair {a, b, c}\n    Self is Name\n    associate Name.N is Option<ref/(ref/i32 during a) during b>\n    Self is Text\n    associate Text.X is Option<ref/(ref/i32 during a) during c>\n" +
                "    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\n    public let z: Option<ref/i32 during c>\n" +
                $"struct List<E>\n{paths}    public let e: Option<E>\nstruct Page<T>\n    T is Show\n    public let v: Option<T>\n{use}";
            OriginRelationDiagnosticTest.AssertRecords(paths, source, records, null);
        }
    }

    // The same where CC's condition is a Callable one over a region that g's Type leaves open (SPEC 15.6.1: an Origin is never a difference of two
    // signatures): a use may have proven it, as where the region is bound, so CC counts and the input gives nothing (`joint-1222/review/p3/rl-min-call*`).
    [Theory]
    [InlineData("")]
    [InlineData("        origin m.o == i\n        origin n.o == j\n")]
    public void APathWhoseCallableConditionReadsAnOpenRegionIsAvailable(string bound)
    {
        const string Type = "Option<Box<Op<Two{t}, (Hold{m}) -> i32, Hold{n}>>>";
        const string Inputs = "x: ref/i32 during k, y: ref/i32 during l, a: ref/i32 during i, b: ref/i32 during j) -> ref/i32 during l\n";
        var source =
            "contract MA\n    associate Wa\nstruct Two {a, b}\n    Self is MA\n    associate MA.Wa is Option<ref/(ref/i32 during a) during b>\n" +
            "    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\nstruct Hold {o}\n    public let v: ref/i32 during o\n" +
            "contract PA\ncontract CA: PA\ncontract CC: PA\nstruct Op<T, F, B>\n    Self is CA when T is MA\n    Self is CC when F is Callable<(B) -> i32>\n" +
            "    public let v: Option<T>\n    public let f: Option<F>\n    public let b: Option<B>\nstruct Box<T>\n    T is PA\n    public let v: Option<T>\n" +
            $"func first(w: {Type}, {Inputs}    origin t.a == k\n    origin t.b == l\n    origin m.o == i\n    origin n.o == j\n    return x\n" +
            $"func h({Inputs}    origin j outlives i\n    let g: ({Type}, ref/i32 during k, ref/i32 during l, ref/i32 during i, ref/i32 during j) -> ref/i32 during l = first\n" +
            $"        origin t.a == k\n        origin t.b == l\n{bound}    return y\n";
        OriginRelationDiagnosticTest.AssertRecords(bound, source, "UnprovenOriginContract_Kd first", null);
    }

    // SPEC 15.6.4 step 3, 8.15.2 (PLAN G2242): a callee's condition bounds the solve in the Semantics cases that the call's binding selects, as the
    // call owes it: `p outlives t` where s is a borrow. The callee's s and the caller's r stand at different places among their binders.
    [Theory]
    [InlineData("a borrow", "func g(m: ref/i32 during c, o: ref/i32 during d, n: ref/i32) -> i32\n    let r = f(m, o, n, .None)\n", "    let k: Option<ref/i32 during r> = .None\n    return 0\n", "")]
    [InlineData("a borrow, t fixed", "func g(m: ref/i32 during c, o: ref/i32 during d, n: ref/i32) -> ref/i32 during c\n", "    return f(m, o, n, .None)\n", "UnprovenOriginRelation_Kd f(m, o, n, .None)")]
    [InlineData("an owner", "func g(m: ref/i32 during c, o: ref/i32 during d) -> ref/i32 during c\n", "    return f(m, o, 1, .None)\n", "")]
    [InlineData("the caller's pair", "func g<q/W, r/V>(m: ref/i32 during c, o: ref/i32 during d, a: q/W, n: r/V) -> i32\n    q is ref or owner\n    r is ref or owner\n", "    let l = f(m, o, n@move, .None)\n    let k: Option<ref/i32 during l> = .None\n    return 0\n", "")]
    [InlineData("the caller's pair, an owner alone", "func g<q/W, r/V>(m: ref/i32 during c, o: ref/i32 during d, a: q/W, n: r/V) -> ref/i32 during c\n    q is ref or owner\n    r is owner\n", "    return f(m, o, n@move, .None)\n", "")]
    public void AConditionBoundsACallInTheCasesItsBindingSelects(string form, string header, string end, string records)
    {
        var body = "contract MA\n    associate Wa\nstruct Pc<s/T> {a, b}\n    s is ref or owner\n    Self is MA\n    associate MA.Wa is Option<s/(ref/i32 during a) during b>\n    public let z: Option<s/T>\n" +
            "    public let x: Option<ref/i32 during a>\n    public let y: Option<ref/i32 during b>\nstruct Hm<T>\n    T is MA\n    public let v: Option<T>\n" +
            "func f<s/U>(x: ref/i32 during t, y: ref/i32 during p, u: s/U, w: Option<Hm<Pc<s/U>{e}>>) -> ref/i32 during t\n    s is ref or owner\n    origin e.a == p\n    origin e.b == t\n    return x\n" + header + end;
        OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);
    }

    // SPEC 8.1.1, 8.6.1, 8.15.2 (PLAN G2904): a condition of a conformance is read at `s/V` as a formation's row is (SplitCase): at `owner/(ref/X)` the pair
    // is a `ref` whose target is X, so its own layer `t/X during static` asks nothing of the Borrow's own Origin, and what the pair's owner case needs
    // (RegionCases.Absent) is neither given nor owed. A body is given what each use owes.
    [Theory]
    [InlineData("a layer, given at s owner", true, "func k<s/T>(z: s/T, u: ref/i32 during o, v: ref/i32 during o, d: ref/W<H<s/(ref/i32 during o)>>) -> i32\n    s is owner\n    return keep(v)\n", "UnprovenOriginRelation_Kd v")]
    [InlineData("a layer, given at s ref", true, "func k<s/T>(z: s/T, u: ref/i32 during o, v: ref/i32 during o, d: ref/W<H<s/(ref/i32 during o) during o>>) -> i32\n    s is ref\n    return keep(v)\n", "")]
    [InlineData("a layer, owed at s owner", true, "func k<s/T>(z: s/T, u: ref/i32 during o, v: ref/i32) -> i32\n    s is owner\n    let w: Option<W<H<s/(ref/i32 during o)>>> = .None\n    return 0\n", "")]
    [InlineData("a layer, owed at s ref", true, "func k<s/T>(z: s/T, u: ref/i32 during o, v: ref/i32) -> i32\n    s is ref\n    let w: Option<W<H<s/(ref/i32 during o) during o>>> = .None\n    return 0\n", "UnprovenOriginRelation_Kd Option<W<H<s/(ref/i32 during o) during o>>>")]
    [InlineData("the owner case, given where r is a Borrow", false, "func k<s/T>(z: s/T, u: ref/i32 during o, v: ref/i32 during e, d: ref/W<P<s/(ref/i32 during o)>{t}>) -> i32\n    s is owner\n    origin t.a == e\n    return keep(v)\n", "UnprovenOriginRelation_Kd v")]
    [InlineData("the owner case, given where r is owner", false, "func k<s/T>(z: s/T, u: ref/i32 during o, v: ref/i32 during e, d: ref/W<P<s/i32>{t}>) -> i32\n    s is owner\n    origin t.a == e\n    return keep(v)\n", "")]
    [InlineData("the owner case, owed where r is a Borrow", false, "func k<s/T>(z: s/T, u: ref/i32 during o, v: ref/i32) -> i32\n    s is owner\n    let w: Option<W<P<s/(ref/i32 during o)>{t}>> = .None\n        origin t.a == v\n    return 0\n", "")]
    [InlineData("the owner case, owed where r is owner", false, "func k<s/T>(z: s/T, u: ref/i32 during o, v: ref/i32) -> i32\n    s is owner\n    let w: Option<W<P<s/i32>{t}>> = .None\n        origin t.a == v\n    return 0\n", "UnprovenOriginRelation_Kd Option<W<P<s/i32>{t}>>")]
    [InlineData("a function value that leaves its maker", true, "func mk<s/T>(z: s/T, w: ref/i32 during o) -> (Option<W<H<s/(ref/i32 during o)>>>, ref/i32 during o) -> ref/i32 during static\n    s is owner\n    T is Owned\n    return func [] (d, v) => v\n", "UnprovenOriginRelation_Kd v")] // printed 91 for 7
    [InlineData("a function value that keeps the Borrow", true, "func mk<s/T>(z: s/T, w: ref/i32 during o) -> (Option<W<H<s/(ref/i32 during o)>>>, ref/i32 during o) -> ref/i32 during o\n    s is owner\n    T is Owned\n    return func [] (d, v) => v\n", "")]
    public void AConditionIsReadWhereItsArgumentSplits(string form, bool layer, string body, string records)
    {
        var declarations = layer
            ? "contract Peek\n    associate Item\nstruct H<t/X>\n    t is ref or uniq\n    Self is Peek\n    associate Peek.Item is Option<t/X during static>\n    public var y: Option<t/X>\nstruct W<M>\n    M is Peek\n"
            : "contract Peek\n    associate Item\nstruct S {a}\n    Self is Peek\n    associate Peek.Item is Option<ref/(ref/i32 during a) during static>\n    public let x: ref/i32 during a\nstruct Cp<T>\n    Self is Copy when T is Peek\n    public let v: raw/T\n" +
                "struct P<r/U> {a}\n    r is owner or ref\n    Self is Copy\n    public let y: r/Cp<S{v}> during a\n        origin v.a == a\nstruct W<M>\n    M is Copy\n";
        OriginRelationDiagnosticTest.AssertRecords(form, declarations + "    public var m: Option<M>\nfunc keep(v: ref/i32 during static) -> i32 => 0\n" + body, records, null);
    }

    // SPEC 8.4.3, 8.6.1, 8.8.3 (the owner's O-833 (A); PLAN G2242 (7), G2716): the conditions of the reference that a refinement entails,
    // read at the conforming Type, are the conformance's and owed at each use of the child's evidence, by whatever the reference names: a
    // parameter, `Self`, an associated Type, through a parent's parent, below a structure, behind a `when` and as a `when` premise's or an
    // associated Type's evidence, and where a clause of the Type also writes that reference, in whatever order. The Contract and the
    // conformance owe nothing, and a use that proves them is valid.
    [Theory]
    [InlineData("a parameter", "contract Kid<E> : Mark<ref/E during static>\n", "    Self is Kid<ref/i32 during x>\n", "Kid<ref/i32 during b>")]
    [InlineData("Self", "contract Kid : Mark<ref/Self during static>\n", "    Self is Kid\n", "Kid")]
    [InlineData("an associated Type", "contract Pi\n    associate E\ncontract Kid : Pi, Mark<ref/Self.E during static>\n", "    Self is Kid\n    associate E is ref/i32 during x\n", "Kid")]
    [InlineData("a parent's parent", "contract Mid<E> : Mark<ref/E during static>\ncontract Kid : Mid<Self>\n", "    Self is Kid\n", "Kid")]
    [InlineData("below a structure", "contract Kid : Mark<Option<(ref/Self during static, i32)>>\n", "    Self is Kid\n", "Kid")]
    [InlineData("a premise's evidence", "contract Low : Mark<ref/Self during static>\nstruct Lo {x}\n    Self is Low\n    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\ncontract Kid\n    associate L is Low\n", "    Self is Kid\n    associate L is Lo during x\n", "Kid")]
    [InlineData("a clause that writes it before", "contract Pi\n    associate E\ncontract Kid : Pi, Mark<ref/Self.(Pi).E during static>\n", "    Self is Mark<ref/Self.(Pi).E during static>\n    Self is Kid\n    associate E is ref/i32 during x\n", "Kid")]
    public void ARefinementsReferenceIsOwedAtEachUse(string form, string contracts, string conformance, string premise)
    {
        var declarations = "contract Mark<E>\n    func size(self: ref/Self) -> i32\n" + contracts + "struct H {x}\n" + conformance +
            "    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n" +
            $"func take<T>(t: ref/T, w: Option<ref/i32 during b>) -> i32\n    T is {premise}\n    return 0\n";
        OriginRelationDiagnosticTest.AssertRecords(form, declarations + "func outer(s: ref/(H during h), w: Option<ref/i32 during h>) -> i32 => take(s, w)\n", "UnprovenOriginRelation_Kd take(s, w)", null);
        OriginRelationDiagnosticTest.AssertRecords(form, declarations + "func outer(s: ref/(H during static), w: Option<ref/i32 during static>) -> i32 => take(s, w)\n", string.Empty, null);
    }

    // SPEC 8.6.2, 8.6.1, 8.5.4 (`joint3/attack3/p/inh-fam-*`, `joint3/assume/p/{pr,po}-*`): an inherited conformance's parts, its Contract's references and
    // its clauses on a family, are formed at `Self` the heir, whatever its base gives, so each use of the heir's evidence owes their conditions, as it does
    // where the heir writes the clause itself; accepted before for every form but that one.
    [Theory]
    [InlineData("a parent's reference", "", "B", "")]
    [InlineData("through a base between", "open struct M : B\n    public init() : base() => ()\n", "M", "")]
    [InlineData("the heir's own clause", "", "B", "    Self is Kid\n")]
    public void AnInheritedConformanceOwesItsReferencesAtTheHeir(string form, string between, string heritage, string clause)
    {
        var declarations = "contract Mark<E>\ncontract Kid : Mark<Option<ref/Self during static>>\nopen struct B\n    Self is Kid\n    public init() => ()\n" +
            $"{between}struct D {{x}} : {heritage}\n{clause}    public let e: Option<ref/i32 during x>\n    public init() : base() => self.e = .None\n";
        AssertOwedAtTheHeir(form, declarations);
    }

    [Theory]
    [InlineData("inherited", "")]
    [InlineData("the heir's own clause", "    Self is Kid\n    associate Kid.El(step) is X during x\n")]
    public void AnInheritedConformanceOwesItsClausesOnAFamilyAtTheHeir(string form, string clause)
    {
        var declarations = "contract Ke<Q>\n    associate W\nstruct X {s}\n    Self is Ke<B during s>\n    associate Ke<B during s>.W is i32\n    Self is Ke<D during s>\n    associate Ke<D during s>.W is Option<ref/(ref/i32 during s) during static>\n" +
            "    public let r: Option<ref/i32 during s>\ncontract Kid\n    associate El(step) is Ke<Self>\nopen struct B {x}\n    Self is Kid\n    associate Kid.El(step) is X during x\n    public let e: Option<ref/i32 during x>\n    public init() => self.e = .None\n" +
            $"struct D {{x}} : B during x\n{clause}    public init() : base() => ()\n";
        AssertOwedAtTheHeir(form, declarations);
    }

    // SPEC 8.6.2, 8.5.4, 15.6.1 (PLAN G3096; `g3096/p/f1-*`): an heir whose mapping fails a condition at its placed conditions has no path for any reader, a written Type of a
    // Field or in a body included: the pass judges its paths again once it has published the conditions (SettlePublishedConformances).
    [Theory]
    [InlineData("a Field", Fam, "struct Hf\n    public let z: Option<Zq<D>>\n", "UnsatisfiedConstraint_Kd Zq<D>; UnsatisfiedConstraint_Kd let z: Option<Zq<D>>")]
    [InlineData("a Field of the heir's heir, which owes nothing itself", Fam, "struct Hf\n    public let z: Option<Zq<Dd>>\n", "UnsatisfiedConstraint_Kd Zq<Dd>; UnsatisfiedConstraint_Kd let z: Option<Zq<Dd>>")]
    [InlineData("a Case in a body", Fam, "func u() -> ()\n    let z = Ze<D>.E\n", "UnsatisfiedConstraint_Kd Ze<D>")]
    [InlineData("a Function Item", Fam, "func u(d: ref/D) -> i32\n    let f = us<D>\n    return f(d)\n", "UnsatisfiedConstraint_Kd us<D>")]
    [InlineData("a Field, by a requirement's Origin", Req, "struct Hf\n    public let z: Option<Zq<D>>\n", "UnsatisfiedConstraint_Kd Zq<D>; UnsatisfiedConstraint_Kd let z: Option<Zq<D>>")]
    public void AnHeirWithoutItsConditionsHasNoPathForAnyReader(string form, string contract, string use, string records)
    {
        foreach (var binding in new[] { "Option<ref/(ref/i32 during s) during static>", "i32" })
        {
            var source = $"contract Ke<Q>\n    associate W\nstruct X {{s}}\n    Self is Ke<B>\n    associate Ke<B>.W is i32\n    Self is Ke<D>\n    associate Ke<D>.W is {binding}\n    Self is Ke<Dd>\n    associate Ke<Dd>.W is i32\n    public let r: Option<ref/i32 during s>\n{contract}open struct D : B\n    public init() : base() => ()\nstruct Dd : D\n    public init() : base() => ()\n" +
                $"struct Zq<T>\n    T is C\n    public let t: Option<T>\n    public init() => self.t = .None\nenum Ze<T>\n    T is C\n    E\nfunc us<T>(t: ref/T) -> i32\n    T is C\n    return 0\n{use}";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {binding}", source, binding == "i32" ? string.Empty : records, null);
        }
    }

    // SPEC 8.6.2, 8.6.1 (`g2677/rescope/build2/p/heir-d-*`): what its implementation uses is judged there too: at D, `U is Mark` rests on MA and MB alike, whose
    // conditions leave c unproven, so D has no path and only its use has a record.
    [Theory]
    [InlineData("", "NoApplicableOverload_Kd need(d)")]
    [InlineData("        origin c outlives static\n", "")]
    public void AnInheritedConformanceNeedsItsImplementationsEvidenceAtTheHeir(string given, string records)
    {
        var source = "contract K\n    associate Out\n    func mk(self: ref/Self) -> Self.Out\nstruct S {a}\n    Self is K\n    public let x: ref/i32 during a\n    public func mk(self: ref/Self) -> Option<ref/(ref/i32 during a) during static> => .None\n" +
            "contract Eqx\n    func same(self: ref/Self, other: ref/Self) -> i32\ncontract Mark\ncontract MA: Mark\ncontract MB: Mark\nstruct Wz<X, Y>\n    Self is MA when X is Eqx\n    Self is MB when Y is K\n    public let x: Option<X>\n    public let y: Option<Y>\n" +
            $"contract Run\n    func run<U>(self: ref/Self, u: ref/U, z: ref/i32 during c) -> i32\n        U is Wz<Self, S during c>\n{given}open struct B\n    Self is Eqx\n    Self is Run\n    public let n: i32\n    public func same(self: ref/Self, other: ref/Self) -> i32 => 0\n" +
            "    public func run<U>(self: ref/Self, u: ref/U, z: ref/i32 during c) -> i32\n        U is Mark\n        return 0\nstruct D : B\n    public let m: i32\nfunc need<T>(t: ref/T) -> i32\n    T is Run\n    return 0\nfunc use(d: ref/D) -> i32 => need(d)\n";
        OriginRelationDiagnosticTest.AssertRecords(given, source, records, null);
    }

    // SPEC 4.9.1, 15.6.1, 15.8.2 (`joint3/attack3/p/de-{mov,nst}-*`): a Dictionary literal forms its Type, so it owes what `K is Equatable` needs, as a
    // construction does: a Closure that takes the Dictionary assumes it by the well-formedness of its environment. Accepted before, and the first read
    // freed storage natively.
    [Theory]
    [InlineData("    let m = [c: 1]\n    let f = func [m@move, x] () -> ref/i32 during static => x\n    return f()\n")]
    [InlineData("    let f = func [c, x] () -> ref/i32 during static\n        let m = [c: 1]\n        let g = func [m@move, x] () -> ref/i32 during static => x\n        return g()\n    return f()\n")]
    public void ADictionaryLiteralOwesItsKeysEvidence(string body)
    {
        foreach (var given in new[] { string.Empty, "    origin q outlives static\n" })
        {
            var source = KzAtStatic + "struct Ec<T>\n    T is Copy\n    Self is Copy\n    public let t: T\n    public init(t: T) => self.t = t\n    Self is Equatable when T is Kz\n" +
                $"        public func equals(self: ref/Self, other: ref/Self) -> bool => self.t.mk()@follow == other.t.mk()@follow\nfunc go(x: ref/i32 during q) -> ref/i32 during static\n{given}    let c = Ec.init(S.init(x))\n{body}";
            OriginRelationDiagnosticTest.AssertRecords(given + body, source, given.Length == 0 ? "UnprovenOriginRelation_Kd [c: 1]" : string.Empty, null);
        }
    }

    // SPEC 8.13.2, 8.6.1 (`joint3/attack3/p/sp-*`): a specialization's body assumes the conditions of the Constraints that it inherits, at its arguments;
    // each call owes the original's. The valid ones were refused before, at the body.
    [Theory]
    [InlineData("us(t)")]
    [InlineData("t.mk()")]
    public void ASpecializationAssumesTheConditionsOfTheConstraintsItInherits(string result)
    {
        foreach (var given in new[] { string.Empty, "    origin q outlives static\n" })
        {
            var source = KzAtStatic + "func us<T>(t: ref/T) -> ref/i32 during static\n    T is Kz\n    return t.mk()\nfunc uz<T>(t: ref/T) -> ref/i32 during static\n    T is Kz\n    return t.mk()\n" +
                $"specialize func uz<S>(t: ref/S) -> ref/i32 during static => {result}\nfunc go(x: ref/i32 during q) -> ref/i32 during static\n{given}    let s = S.init(x)\n    return uz(s@ref)\n";
            OriginRelationDiagnosticTest.AssertRecords(given + result, source, given.Length == 0 ? "UnprovenOriginRelation_Kd uz(s@ref)" : string.Empty, null);
        }
    }

    // SPEC 8.4.3, 8.9.2, 15.6.1 (PLAN G3186; `rp-g3186/p/dy-*`): Table<I, K> is Lister<i32> by its rank's clause, which owes `a outlives static` for a Name, and at `I = i32` by its
    // rows' too, which owes nothing and which a call may take, whichever clause stands first. So a definition over I has the relation only where it states it, or where that other
    // way owes it as well. Each was accepted without, and the read freed storage natively (91 for 7 at O0 and O2).
    [Theory]
    [InlineData("func reader<I>(w: ref/i32 during p, k: Option<I>) -> ((Option<Page<Table<I, Name during p>>>, ref/i32 during p) -> ref/i32 during static)\n    I is Owned\n@    return func [] (h: Option<Page<Table<I, Name during p>>>, y: ref/i32 during p) -> ref/i32 during static => y\n", "UnprovenOriginContract_Kd func [] (h: Option<Page<Table<I, Name during p>>>, y: ref/i32 during p) -> ref/i32 during static => y")]
    [InlineData("func item<I>(h: Option<Page<Table<I, Name during p>>>, y: ref/i32 during p) -> ref/i32 during static => y\nfunc reader<I>(w: ref/i32 during p, k: Option<I>) -> ((Option<Page<Table<I, Name during p>>>, ref/i32 during p) -> ref/i32 during static)\n    I is Owned\n@    return item<I>\n", "UnprovenOriginContract_Kd item<I>")]
    [InlineData("contract Has\n    associate F\nfunc reader<Q>(h: Option<Page<Table<Q.F, Name during p>>>, y: ref/i32 during p, k: Option<Q>) -> ref/i32 during static\n    Q is Has\n    Q.F is i32\n@    return y\n", "UnprovenOriginRelation_Kd y")]
    public void ADefinitionAssumesWhatEachConformanceThatMayNameTheReferenceOwes(string definition, string records)
    {
        foreach (var free in new[] { true, false })
        {
            string[] clauses = [$"    Self is ByRow<I>{(free ? string.Empty : " when K is Keyed")}\n", "    Self is ByRank<i32> when K is Keyed\n"];
            foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
            {
                var source = Listed(paths);
                OriginRelationDiagnosticTest.AssertRecords(paths, source + definition.Replace("@", string.Empty), free ? records : string.Empty, null);
                OriginRelationDiagnosticTest.AssertRecords(paths, source + definition.Replace("@", "    origin p outlives static\n"), string.Empty, null);
            }
        }
    }

    // The same reference where the premises refute the other way (SPEC 8.2.3): no use of reader has it, so the relation is given (`joint3/stop/read/p/day-feed-v`).
    [Fact]
    public void AConformanceThatIsRefutedToNameTheReferenceTakesNothingAway()
        => OriginRelationDiagnosticTest.AssertRecords(
            "Q.F is string",
            Listed("    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n") + "contract Has\n    associate F\nfunc reader<Q>(h: Option<Page<Table<Q.F, Name during p>>>, y: ref/i32 during p, k: Option<Q>) -> ref/i32 during static\n    Q is Has\n    Q.F is string\n    return y\n",
            string.Empty,
            null);

    // Where no definition over I stands between, the callback is made at the known Type and needs nothing.
    [Fact]
    public void ACallbackAtAKnownTypeTakesTheWayThatOwesNothing()
    {
        var source = Listed("    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n") + "func each(f: (Option<Page<Table<i32, Name during p>>>) -> i32, w: ref/i32 during p) -> i32 => f(.None)\n" +
            "func go(x: ref/i32 during q) -> i32 => each(func [] (h: Option<Page<Table<i32, Name during q>>>) -> i32 => 7, x)\nlet n = [5]\nConsole.writeLine(\"\\(go(n[0]@ref))\")\n";
        ScalarEmissionTest.EmitFixture("ConformanceTwoWaysCallback", source, "7\n");
    }

    // SPEC 8.4.3, 8.9.2 (`joint3/stop/read/p/gsup-*`): three parents name Pr at X, i32 and string, and U is Kq<i32> by K0's clause for nothing. No clause that a way's own
    // premise leads back to takes it out, whichever parent stands first: accepted natively where the walk of one member cut it.
    [Theory]
    [InlineData("Pr<X0>, Pr<X1>, Pr<X2>")]
    [InlineData("Pr<X1>, Pr<X0>, Pr<X2>")]
    [InlineData("Pr<X2>, Pr<X1>, Pr<X0>")]
    public void AWayIsNotCutWhereItsPremiseLeadsBack(string parents)
    {
        const string Element = "U<Bs<X> during a, S during a, X, i32, string>\n";
        foreach (var given in new[] { string.Empty, "    origin q outlives static\n" })
        {
            var source = "contract Mx\n    associate W\nstruct S {a}\n    Self is Mx\n    associate Mx.W is Option<ref/(ref/i32 during a) during static>\n    public let r: ref/i32 during a\ncontract Kq<X>\ncontract Pr<X>\n    associate E is Kq<X>\n" +
                "contract K0<X>: Kq<X>\ncontract K1<X>: Kq<X>\ncontract K2<X>: Kq<X>\ncontract K3<X>: Kq<X>\nstruct U<D, W, P0, P1, P2>\n    Self is K2<P0> when W is Mx\n    Self is K1<P1> when W is Mx\n    Self is K0<P1> when D is Pr<P2>\n    Self is K3<P2>\n" +
                $"    public let d: Option<D>\n    public let w: Option<W>\ncontract Ch<X0, X1, X2>: {parents}\nstruct Bs<X> {{a}}\n    Self is Ch<X, i32, string>\n    associate Pr<X>.E is {Element}    associate Pr<i32>.E is {Element}    associate Pr<string>.E is {Element}" +
                "    public let r: ref/i32 during a\n    public let k: Option<X>\nstruct Hp<D>\n    D is Pr<i32>\n    public let d: Option<D>\n" +
                $"func conv<X>(h: Option<Hp<Bs<X> during q>>, x: ref/i32 during q, k: Option<X>) -> ref/i32 during static\n{given}    return x\n";
            OriginRelationDiagnosticTest.AssertRecords(parents + given, source, given.Length == 0 ? "UnprovenOriginRelation_Kd x" : string.Empty, null);
        }
    }

    // SPEC 8.6.1, 8.8.2 (PLAN G3186; `rp-g3186/p/{rb,rs,ro}-*`): what an implementation takes from the evidence for a requirement's premise, by the paths available in that
    // verification, the conformance publishes: Im<I> stands, and each use of it owes `p outlives static`, through generic functions and Types too, although at `I = i32` the
    // premise itself owes nothing. One that takes nothing publishes nothing; a relation over the requirement's own Origin is refused at the conformance. A way that only a
    // later use's Type arguments prove, `when I is Copy`, is none of those available (`rp-g3186/rv/p/un-cpy-*`).
    [Theory]
    [InlineData("return reads(i@ref, t@move)", "reads(i@ref, t@move)")]
    [InlineData("return twice(i@ref, t@move)", "twice(i@ref, t@move)")]
    [InlineData("return held(.None, x)", ".None")]
    public void AConformanceOwesWhatItsImplementationsTakeFromARequirement(string use, string record)
    {
        foreach (var paths in new[]
        {
            "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "    Self is ByRank<i32> when K is Keyed\n    Self is ByRow<I>\n",
            "    Self is ByRow<i32> when I is Copy\n    Self is ByRank<i32> when K is Keyed\n", "    Self is ByRank<i32> when K is Keyed\n    Self is ByRow<i32> when I is Copy\n",
        })
        {
            foreach (var (stated, body) in new[] { ("        origin p outlives static\n", "self.y"), (string.Empty, "$abort(\"none\")") })
            {
                foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
                {
                    var source = Listed(paths) + "contract Reads<D>\n    func read(self: ref/Self) -> ref/i32 during static\n        D is Lister<i32>\nstruct Im<I> {p}\n    Self is Reads<Table<I, Name during p>>\n    public let y: ref/i32 during p\n" +
                        $"    public let k: Option<I>\n    public init(y: ref/i32 during p, k: Option<I>)\n        self.y = y\n        self.k = k@move\n    public func read(self: ref/Self) -> ref/i32 during static\n{stated}        return {body}\n" +
                        "func reads<T, D>(t: ref/T, d: Option<D>) -> ref/i32 during static\n    T is Reads<D>\n    D is Lister<i32>\n    return t.read()\nfunc twice<T, D>(t: ref/T, d: Option<D>) -> ref/i32 during static\n    T is Reads<D>\n    D is Lister<i32>\n    return reads(t, d@move)\n" +
                        "struct Held<T, D>\n    T is Reads<D>\n    public let t: Option<T>\n    public let d: Option<D>\nfunc held(h: Option<Held<Im<i32> during q, Table<i32, Name during q>>>, y: ref/i32 during q) -> ref/i32 during static => $abort(\"none\")\n" +
                        $"func go(x: ref/i32 during q) -> ref/i32 during static\n{given}    let k: Option<i32> = .None\n    let i = Im.init(x, k)\n    let t: Option<Table<i32, Name during q>> = .None\n    {use}\n";
                    OriginRelationDiagnosticTest.AssertRecords(paths + use + given, source, given.Length == 0 && stated.Length != 0 ? $"UnprovenOriginRelation_Kd {record}" : string.Empty, null);
                }
            }
        }
    }

    // SPEC 8.6.1, 15.6.1 (O-1219 (A): the relation that the comparison needs and that only the evidence for the requirement's premises proves; PLAN G3186; `rp-g3186/rv/p/{pj,wt}-*`): read takes
    // `p outlives static` by a projection in its signature, or by a Type that its Constraint names. Im stands, and each use of it owes the relation.
    [Theory]
    [InlineData("", "v: Option<@.(Lister<i32>).Row>", "")]
    [InlineData("<U>", "u: Option<U>", "        U is Page<@>\n")]
    public void AConformanceOwesWhatTheSignatureOfAnImplementationTakes(string slots, string input, string constraint)
    {
        foreach (var paths in new[] { "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "    Self is ByRank<i32> when K is Keyed\n    Self is ByRow<I>\n" })
        {
            string At(string argument) => $"    func read{slots}(self: ref/Self, {input}) -> ref/i32 during static\n{constraint}".Replace("@", argument);
            var source = Listed(paths).Replace("contract Lister<T>\n", "contract Lister<T>\n    associate Row\n").Replace("    public let i:", "    associate Lister<I>.Row is i32\n    associate Lister<i32>.Row is i32\n    public let i:") +
                $"contract Reads<D>\n{At("D")}        D is Lister<i32>\nstruct Im<I> {{p}}\n    Self is Reads<Table<I, Name during p>>\n    public let y: ref/i32 during p\n    public let k: Option<I>\n" +
                $"    public init(y: ref/i32 during p, k: Option<I>)\n        self.y = y\n        self.k = k@move\n    public {At("Table<I, Name during p>").TrimStart()}        return self.y\n" +
                "struct Held<T, D>\n    T is Reads<D>\n    public let t: Option<T>\n    public let d: Option<D>\nfunc held(h: Option<Held<Im<i32> during q, Table<i32, Name during q>>>, y: ref/i32 during q) -> i32 => 0\n";
            foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
            {
                OriginRelationDiagnosticTest.AssertRecords(paths + given, source + $"func go(x: ref/i32 during q) -> i32\n{given}    return held(.None, x)\n", given.Length == 0 ? "UnprovenOriginRelation_Kd .None" : string.Empty, null);
            }
        }
    }

    // SPEC 15.6.1 "An Origin well-formedness condition is published by the contract that needs it", 8.6.1, 8.8.3 (PLAN G3186; `rp-g3186/rv2/{e-day,e-par,y-out,c-dom}-*`, `p/tk-own-*`): the
    // comparison of read with its requirement takes `a outlives static` from the evidence for the requirement's premise: for its result, also over the requirement's own Origin u, for
    // its input or for that input's formation. Im stands, and each use of it owes the relation. Each was refused at the conformance.
    [Theory]
    [InlineData("Reads", "(self: ref/Self) -> ref/i32 during static", "(self: ref/Self) -> ref/i32 during a => self.y")]
    [InlineData("Child", "(self: ref/Self) -> ref/i32 during static", "(self: ref/Self) -> ref/i32 during a => self.y")]
    [InlineData("Reads", "(self: ref/Self, o: ref/i32 during u) -> ref/i32 during u", "(self: ref/Self, o: ref/i32 during u) -> ref/i32 during a => self.y")]
    [InlineData("Reads", "(self: ref/Self, r: R)", "(self: ref/Self, r: ref/i32 during static) => ()")]
    [InlineData("Reads", "(self: ref/Self, v: Option<ref/(ref/i32 during static) during static>)", "(self: ref/Self, v: Option<ref/(ref/i32 during a) during static>) => ()")]
    public void AConformanceOwesEachRelationThatItsComparisonsTake(string contract, string requirement, string implementation)
    {
        foreach (var paths in new[] { "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "    Self is ByRank<i32> when K is Keyed\n    Self is ByRow<I>\n" })
        {
            var source = Listed(paths) + $"contract Reads<D, R>\n    func read{requirement}\n        D is Lister<i32>\ncontract Child<D, R>: Reads<D, R>\n" +
                $"struct Im<I> {{a}}\n    Self is {contract}<Table<I, Name during a>, ref/i32 during a>\n    public let y: ref/i32 during a\n    public let k: Option<I>\n    public init(y: ref/i32 during a, k: Option<I>)\n        self.y = y\n        self.k = k@move\n" +
                $"    public func read{implementation}\nfunc uses<T, D, R>(t: ref/T, d: Option<D>, r: Option<R>) -> i32\n    T is Reads<D, R>\n    return 0\n";
            foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
            {
                var use = $"func go(x: ref/i32 during q) -> i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init(x, k)\n    let d: Option<Table<i32, Name during q>> = .None\n    let r: Option<ref/i32 during q> = .None\n    return uses(i@ref, d@move, r)\n";
                OriginRelationDiagnosticTest.AssertRecords(paths + implementation + given, source + use, given.Length == 0 ? "UnprovenOriginRelation_Kd uses(i@ref, d@move, r)" : string.Empty, null);
            }
        }
    }

    // SPEC 15.3.4, 15.6.1, 8.6.1 (PLAN G3186; `rp-g3186/rv3/{day-each,n-nst1,o-size1,o-size2}-*`): read is compared where each relation is asked. What the inputs of a nested required signature prove there,
    // `a` outlives that signature's own Origin or `static`, is not taken from the evidence for the premise, so no use owes it; where they do not prove it, each use does. A relation over the requirement's own
    // Origin u is taken as `a outlives static`, whether the premise has one way (Keyed) or two (Lister<i32>). An input proves what the evidence that its formation uses gives too (Hold, `rv4/w{1,2}-*`),
    // of any signature around the relation, but not the requirement's own (`r4t/l{1,2,5,6}-*`), whether the declarations stand before or after Im.
    // Of several ways to that evidence it proves what each gives: one that waits for Im's own conformance gives what stands without it (`rv5/{ds,dt}*`, `r4t/c*`), one that waits for a circle of others what they owe (`r7r/rw*`), and one that comes back to what it is to prove is none (`r5t/ring*`).
    // What waits for a circle is owed by the ways that its declaration may take, not by those that some argument would open, and by a use at each argument (`r8p/cir-*`).
    [Theory]
    [InlineData("Lister<i32>", "(self: ref/Self, show: (ref/E) -> i32) -> i32", "(self: ref/Self, show: (ref/(ref/i32 during a)) -> i32) -> i32", true)]
    [InlineData("Lister<i32>", "(self: ref/Self, show: (F) -> i32) -> i32", "(self: ref/Self, show: (ref/i32 during a) -> i32) -> i32", false)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<ref/E during static>) -> F)", "(self: ref/Self) -> ((Option<ref/(ref/i32 during a) during static>) -> ref/i32 during a)", true)]
    [InlineData("Keyed", "(self: ref/Self) -> ((i32) -> F)", "(self: ref/Self) -> ((i32) -> ref/i32 during a)", false)]
    [InlineData("Keyed", "(self: ref/Self, o: ref/i32 during u) -> ref/i32 during u", "(self: ref/Self, o: ref/i32 during u) -> ref/i32 during a", false)]
    [InlineData("Lister<i32>", "(self: ref/Self, o: ref/i32 during u) -> ref/i32 during u", "(self: ref/Self, o: ref/i32 during u) -> ref/i32 during a", false)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Name during a>) -> ref/i32 during a)", true)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<D>) -> F)", "(self: ref/Self) -> ((Option<Name during a>) -> ref/i32 during a)", false)]
    [InlineData("Keyed", "(self: ref/Self, show: (Hold<D>) -> E) -> i32", "(self: ref/Self, show: (Hold<Name during a>) -> ref/i32 during static) -> i32", true)]
    [InlineData("Keyed", "(self: ref/Self, show: (Option<D>) -> E) -> i32", "(self: ref/Self, show: (Option<Name during a>) -> ref/i32 during static) -> i32", false)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> ((i32) -> F))", "(self: ref/Self) -> ((Hold<Name during a>) -> ((i32) -> ref/i32 during a))", true)]
    [InlineData("Keyed", "(self: ref/Self) -> ((i32) -> ((Hold<D>) -> F))", "(self: ref/Self) -> ((i32) -> ((Hold<Name during a>) -> ref/i32 during a))", true)]
    [InlineData("Keyed", "(self: ref/Self, h: Hold<D>) -> ((i32) -> F)", "(self: ref/Self, h: Hold<Name during a>) -> ((i32) -> ref/i32 during a)", false)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Page<Pair<D, Self, D, E, F>>) -> F)", "(self: ref/Self) -> ((Page<Pair<Name during a, Im<I> during a, Name during a, ref/i32 during a, ref/i32 during static>>) -> ref/i32 during a)", false, "", "struct Pair<A, B, D, E, F>\n    Self is ByRow<i32> when B is Reads<D, E, F>\n    Self is ByRank<i32> when A is Keyed\n    public let x: Option<(A, B, D, E, F)>\n")]
    [InlineData("Lister<i32>", "(self: ref/Self) -> ((Page<D>) -> F)", "(self: ref/Self) -> ((Page<Dual<Name during a, Loop during a>>) -> ref/i32 during a)", false, "Dual<Name during @, Loop during @>", "struct Dual<A, B>\n    Self is ByRow<i32> when B is Keyed\n    Self is ByRank<i32> when A is Keyed\n    public let x: Option<(A, B)>\nstruct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Loop {p}\n    Self is Keyed\n    associate Keyed.Key is Option<Need<Im<i32> during p, Dual<Name during p, Loop during p>, ref/i32 during p, ref/i32 during static>>\n    public let y: ref/i32 during p\n")]
    [InlineData("Lister<i32>", "(self: ref/Self) -> ((Page<D>) -> F)", "(self: ref/Self) -> ((Page<Dual<Name during a, Name during a>>) -> ref/i32 during a)", true, "Dual<Name during @, Name during @>", "struct Dual<A, B>\n    Self is ByRow<i32> when B is Keyed\n    Self is ByRank<i32> when A is Keyed\n    public let x: Option<(A, B)>\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late during a>) -> ref/i32 during a)", true, "Late during @", "struct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Late {p}\n    Self is Keyed\n    associate Keyed.Key is (ref/(ref/i32 during p) during static, Option<Need<Im<i32> during p, Late during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late during a>) -> ref/i32 during a)", true, "Late during @", "struct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Late {p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name during p>>, Option<Need<Im<i32> during p, Late during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late during a>) -> ref/i32 during a)", true, "Late during @", "struct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Late {p}\n    Self is Keyed\n    associate Keyed.Key is Option<Hold<Aux during p>>\nstruct Aux {p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name during p>>, Option<Need<Im<i32> during p, Late during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<D>) -> F)", "(self: ref/Self) -> ((Option<Late during a>) -> ref/i32 during a)", false, "Late during @", "struct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Late {p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name during p>>, Option<Need<Im<i32> during p, Late during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<D>) -> F)", "(self: ref/Self) -> ((Option<Late during a>) -> ref/i32 during a)", false, "Late during @", "struct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Late {p}\n    Self is Keyed\n    associate Keyed.Key is (ref/(ref/i32 during p) during static, Option<Need<Im<i32> during p, Late during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\n")]
    [InlineData("Lister<i32>", "(self: ref/Self) -> ((Page<D>) -> F)", "(self: ref/Self) -> ((Page<Ring<Knot during a, Name during a>>) -> ref/i32 during a)", true, "Ring<Knot during @, Name during @>", "struct Ring<A, B>\n    Self is ByRow<i32> when A is Keyed, A.(Keyed).Key is Lister<i32>\n    Self is ByRank<i32> when B is Keyed\n    public let x: Option<(A, B)>\nstruct Knot {p}\n    Self is Keyed\n    associate Keyed.Key is Ring<Knot during p, Name during p>\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late<i64> during a>) -> ref/i32 during a)", true, "Late<i64> during @", "contract Marked\n    associate Mark\nstruct Held<K>\n    K is Marked\n    public let x: Option<K>\ncontract Marks<L, F>\n    func act(self: ref/Self) -> ((Held<L>) -> F)\n        L is Marked\nstruct Needs<P, L, F>\n    P is Marks<L, F>\n    public let x: Option<P>\nstruct Own {a}\n    Self is Marks<Aux during a, ref/i32 during static>\n    public let y: ref/i32 during a\n    public func act(self: ref/Self) -> ((Held<Aux during a>) -> ref/i32 during a) => $abort(\"none\")\nstruct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Both<I, K>\n    Self is ByRow<I> when K is Marked\n    Self is ByRank<i32> when K is Keyed\n    public let x: Option<(I, K)>\nstruct Aux {p}\n    Self is Marked\n    associate Marked.Mark is (Option<Hold<Name during p>>, Option<Needs<Own during p, Aux during p, ref/i32 during static>>)\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name during p>>, Option<Need<Im<i32> during p, Late<i64> during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\nstruct Late<T> {p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Both<T, Aux during p>>>\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<D>) -> F)", "(self: ref/Self) -> ((Option<Late<i64> during a>) -> ref/i32 during a)", false, "Late<i64> during @", "contract Marked\n    associate Mark\nstruct Held<K>\n    K is Marked\n    public let x: Option<K>\ncontract Marks<L, F>\n    func act(self: ref/Self) -> ((Held<L>) -> F)\n        L is Marked\nstruct Needs<P, L, F>\n    P is Marks<L, F>\n    public let x: Option<P>\nstruct Own {a}\n    Self is Marks<Aux during a, ref/i32 during static>\n    public let y: ref/i32 during a\n    public func act(self: ref/Self) -> ((Held<Aux during a>) -> ref/i32 during a) => $abort(\"none\")\nstruct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Both<I, K>\n    Self is ByRow<I> when K is Marked\n    Self is ByRank<i32> when K is Keyed\n    public let x: Option<(I, K)>\nstruct Aux {p}\n    Self is Marked\n    associate Marked.Mark is (Option<Hold<Name during p>>, Option<Needs<Own during p, Aux during p, ref/i32 during static>>)\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name during p>>, Option<Need<Im<i32> during p, Late<i64> during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\nstruct Late<T> {p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Both<T, Aux during p>>>\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late<i64> during a>) -> ref/i32 during a)", true, "Late<i64> during @", "struct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Aux {p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name during p>>, Option<Need<Im<i32> during p, Late<i64> during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\nstruct Late<T> {p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Table<T, Aux during p>>>\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late<i32> during a>) -> ref/i32 during a)", true, "Late<i32> during @", "struct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Aux {p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name during p>>, Option<Need<Im<i32> during p, Late<i32> during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\nstruct Late<T> {p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Table<T, Aux during p>>>\n    public let y: ref/i32 during p\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late<Array<i32>> during a>) -> ref/i32 during a)", true, "Late<Array<i32>> during @", "struct Need<P, D, E, F>\n    P is Reads<D, E, F>\n    public let x: Option<P>\nstruct Turn<I, K>\n    Self is ByRow<i32> when I is Copy\n    Self is ByRank<i32> when K is Keyed\n    public let x: Option<(I, K)>\nstruct Aux {p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name during p>>, Option<Need<Im<i32> during p, Late<Array<i32>> during p, ref/i32 during p, ref/i32 during static>>)\n    public let y: ref/i32 during p\nstruct Late<T> {p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Turn<T, Aux during p>>>\n    public let y: ref/i32 during p\n")]
    public void AConformanceTakesWhatItsComparisonLeavesUnprovenWhereItIsAsked(string premise, string requirement, string implementation, bool proven, string named = "", string declared = "")
    {
        string At(string argument, string origin) => named.Length != 0 ? named.Replace("@", origin) : premise == "Keyed" ? $"Name during {origin}" : $"Table<{argument}, Name during {origin}>";
        var listed = Listed("    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n") + "struct Hold<K>\n    K is Keyed\n    public let x: Option<K>\n" + declared;
        var source = $"contract Reads<D, E, F>\n    func read{requirement}\n        D is {premise}\n" +
            $"struct Im<I> {{a}}\n    Self is Reads<{At("I", "a")}, ref/i32 during a, ref/i32 during static>\n    public let y: ref/i32 during a\n    public let k: Option<I>\n    public init(y: ref/i32 during a, k: Option<I>)\n        self.y = y\n        self.k = k@move\n" +
            $"    public func read{implementation} => $abort(\"none\")\nfunc uses<T, D, E, F>(t: ref/T, d: Option<D>, e: Option<E>, f: Option<F>) -> i32\n    T is Reads<D, E, F>\n    return 0\n";
        foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
        {
            var use = $"func go(x: ref/i32 during q) -> i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init(x, k)\n    let d: Option<{At("i32", "q")}> = .None\n    let e: Option<ref/i32 during q> = .None\n    let f: Option<ref/i32 during static> = .None\n    return uses(i@ref, d@move, e, f)\n";
            foreach (var program in new[] { listed + source + use, source + use + listed })
            {
                OriginRelationDiagnosticTest.AssertRecords(implementation + given, program, proven || given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd uses(i@ref, d@move, e, f)", null);
            }
        }
    }

    // SPEC 8.3.3, 8.6.1, 8.9.2 (PLAN G3186; `rp-g3186/rv6/{pd,s4,t4,v3,y3}*`): conformances that wait for each other owe the same, whichever stands first: what an input gives counts only
    // what stands without their circle, so that a relation is published by each whose binding needs it. `via X` has X's conformance as one of two ways, `gives` needs `p outlives static`.
    [Theory]
    [InlineData("((via B) -> gives); (Option<Hold<B>>, ((via A) -> gives))")]
    [InlineData("(((via C) -> gives), ((Hold<C>) -> gives)); Option<Hold<A>>; (((Hold<A>) -> gives), Option<via B>)")]
    [InlineData("((Hold<B>) -> gives); (Option<via C>, ((via A) -> gives)); Option<Hold<A>>")]
    [InlineData("Option<via B>; ((Hold<C>) -> gives); Option<via D>; ((Hold<A>) -> gives)")]
    [InlineData("Option<via B>; ((via C) -> gives); Option<via D>; ((via A) -> gives)")]
    public void ConformancesThatWaitForEachOtherOweTheSameInEveryOrder(string keys)
    {
        var types = keys.Split("; ").Select(static (key, i) => (Name: (char)('A' + i), Key: Regex.Replace(Regex.Replace(key.Replace("gives", "Option<Hold<Name during p>>"), "Hold<([A-D])>", "Hold<$1 during p>"), "via ([A-D])", "Page<Table<Name during p, $1 during p>>"))).ToArray();
        var uses = string.Concat(types.Select(static x => $"func go{x.Name}(x: ref/i32 during q) -> i32\n    let of{x.Name}: Option<{x.Name} during q> = .None\n    return only(of{x.Name}@move)\n"));
        foreach (var first in types)
        {
            var declared = string.Concat(types.OrderBy(x => x != first).Select(static x => $"struct {x.Name} {{p}}\n    Self is Keyed\n    associate Keyed.Key is {x.Key}\n    public let y: ref/i32 during p\n"));
            OriginRelationDiagnosticTest.AssertRecords($"{keys}; {first.Name} first", TwoWays() + "func only<K>(k: Option<K>) -> i32\n    K is Keyed\n    return 0\n" + declared + uses, string.Join("; ", types.Select(static x => $"UnprovenOriginRelation_Kd only(of{x.Name}@move)")), null);
        }
    }

    // SPEC 8.3.3, 8.6.1, 15.6.1 (PLAN G3186; `rp-g3186/rv9/{c1,c2,na,mu,st-none}*`): so do two circles, one of which asks for the other only by a comparison that a row of its own lets it make, whichever is
    // declared first: `act` names what Late's conformance owes, in a projection or in a nested input, and D's evidence gives it. In the last, Late owes nothing where its way by Aux does, so its input gives nothing.
    [Theory]
    [InlineData("(self: ref/Self, k: G) -> i32", "(self: ref/Self, k: (Late during n).(Coded).Code) -> i32", "Aux during @", "i32", "(Option<Held<Name during p>>, need)", "(Option<Held<Name during p>>, Option<Held<Mate during p>>)", false)]
    [InlineData("(self: ref/Self) -> G", "(self: ref/Self) -> ((Held<Late during n>) -> ref/i32 during n)", "Aux during @", "(Held<Late during @>) -> ref/i32 during static", "(Option<Held<Name during p>>, need)", "(Option<Held<Name during p>>, Option<Held<Mate during p>>)", true)]
    [InlineData("(self: ref/Self, k: G) -> i32", "(self: ref/Self, k: (Late during n).(Coded).Code) -> i32", "Table<#, Aux during @>", "i32", "(Option<Held<Name during p>>, need)", "(Option<Held<Name during p>>, Option<Held<Mate during p>>)", false)]
    [InlineData("(self: ref/Self, k: G) -> i32", "(self: ref/Self, k: (Late during n).(Coded).Code) -> i32", "Aux during @", "i32", "(Option<Held<Name during p>>, need)", "(Option<Held<Name during p>>, Option<Need<Cost during p, Late during p, i32>>)", false)]
    [InlineData("(self: ref/Self) -> G", "(self: ref/Self) -> ((Held<Late during n>) -> ref/i32 during n)", "Name during @", "(Held<Late during @>) -> ref/i32 during static", "need", "(Option<Page<Both<Aux during p, Name during p>>>, Option<Held<Aux during p>>)", false)]
    public void CirclesThatAskForEachOtherByAComparisonOweTheSameInEveryOrder(string requirement, string implementation, string d, string g, string aux, string late, bool proven)
    {
        string At(string type, string argument, string origin) => type.Replace("#", argument).Replace("@", origin);
        string Linked(string name, string link) => $"struct {name} {{p}}\n    Self is Coded\n    associate Coded.Code is i32\n    associate Coded.Link is {link.Replace("need", $"Option<Need<Price<i64> during p, {At(d, "i64", "p")}, {At(g, "i64", "p")}>>")}\n    public let y: ref/i32 during p\n";
        var listed = "contract Coded\n    associate Code\n    associate Link\nstruct Held<K>\n    K is Coded\n    public let x: Option<K>\ncontract Lister<T>\ncontract ByRow<T>: Lister<T>\ncontract ByRank<T>: Lister<T>\nstruct Page<D>\n    D is Lister<i32>\n    public let x: Option<D>\n" +
            "struct Table<I, K>\n    Self is ByRow<I>\n    Self is ByRank<i32> when K is Coded\n    public let x: Option<(I, K)>\nstruct Both<I, K>\n    Self is ByRow<i32> when I is Coded\n    Self is ByRank<i32> when K is Coded\n    public let x: Option<(I, K)>\n" +
            $"contract Column<D, G>\n    func act{requirement}\n        D is {(d.StartsWith("Table", StringComparison.Ordinal) ? "Lister<i32>" : "Coded")}\nstruct Need<P, D, G>\n    P is Column<D, G>\n    public let x: Option<P>\nfunc uses<T, D, G>(t: ref/T, d: Option<D>, g: Option<G>) -> i32\n    T is Column<D, G>\n    return 0\n" + Linked("Name", "ref/(ref/i32 during p) during static");
        string[] declared =
        [
            $"struct Price<I> {{n}}\n    Self is Column<{At(d, "I", "n")}, {At(g, "I", "n")}>\n    public let y: ref/i32 during n\n    public let k: Option<I>\n    public init(y: ref/i32 during n, k: Option<I>)\n        self.y = y\n        self.k = k@move\n    public func act{implementation} => $abort(\"none\")\n",
            Linked("Aux", aux),
            Linked("Late", late),
            late.Contains("Cost", StringComparison.Ordinal) ? "struct Cost {n}\n    Self is Column<Late during n, i32>\n    public let y: ref/i32 during n\n    public func act(self: ref/Self, k: (Aux during n).(Coded).Code) -> i32 => 7\n" : Linked("Mate", "Option<Held<Late during p>>"),
        ];
        foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
        {
            var use = $"func go(x: ref/i32 during q) -> i32\n{given}    let k: Option<i32> = .None\n    let price = Price.init(x, k)\n    let d: Option<{At(d, "i32", "q")}> = .None\n    let g: Option<{At(g, "i32", "q")}> = .None\n    return uses(price@ref, d@move, g@move)\n";
            for (var i = 0; i < declared.Length; i++)
            {
                OriginRelationDiagnosticTest.AssertRecords($"{implementation}; {late}; {i} first; {given}", listed + string.Concat(declared[i..]) + string.Concat(declared[..i]) + use, proven || given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd uses(price@ref, d@move, g@move)", null);
            }
        }
    }

    // SPEC 8.3.3, 8.6.1, 8.9.2 (PLAN G3186; `rp-g3186/r10/ex-*`, `rp-g3186/rv10/{u-i,w-v,y-v}-*`): a way that needs the conformance that is being verified is none, so what it would owe is neither owed nor waited for where
    // another way is left. `act` names a projection of the Type in P's row; its premise is over the Type in P's reference. The last is the use: of one Type, or of P's conformance.
    [Theory]
    [InlineData("A: Option<Page<Table<A, C, B>>>; B: Option<Held<A>>; C: (Option<Held<Name>>, Option<Held<D>>); D: Option<Held<C>>", "A", true)]
    [InlineData("A: Option<Page<Table<D, Name, D>>>; B: Option<Held<C>>; C: Option<Page<Table<C, A, B>>>; D: Option<Held<B>>", "D", true)]
    [InlineData("A: Option<Held<C>>; B: (Option<Need<P, C>>, Option<Page<Table<C, Name, C>>>); C: Option<Page<Table<C, B, A>>>; P: C, B", "P", true)]
    [InlineData("A: Option<Page<Table<C, Plain, B>>>; B: Option<Held<A>>; C: (Option<Need<P, B>>, Option<Page<Table<B, B, Name>>>); P: B, B", "P", false)]
    public void AWayThatNeedsTheConformanceItselfIsNoneInEveryOrder(string keys, string used, bool proven)
    {
        static string Over(string text, string origin) => Regex.Replace(text, @"\b([A-DP]|Name|Plain)\b", $"$1 during {origin}");
        const string Y = "    public let y: ref/i32 during p\n";
        var types = keys.Split("; ").Select(static x => x.Split(": ")).ToArray();
        var declared = types.Select(static x => x[0] == "P" ?
            $"struct P {{p}}\n    Self is Column<{Over(x[1].Split(", ")[0], "p")}>\n{Y}    public init(y: ref/i32 during p) => self.y = y\n    public func act(self: ref/Self, k: ({Over(x[1].Split(", ")[1], "p")}).(Keyed).Code) -> i32 => 7\n" :
            $"struct {x[0]} {{p}}\n    Self is Keyed\n    associate Keyed.Code is i32\n    associate Keyed.Key is {Over(x[1], "p")}\n{Y}").ToArray();
        var source = "contract Keyed\n    associate Code\n    associate Key\nstruct Name {p}\n    Self is Keyed\n    associate Keyed.Code is ref/(ref/i32 during p) during static\n    associate Keyed.Key is i32\n" +
            $"struct Plain {{p}}\n    Self is Keyed\n    associate Keyed.Code is i32\n    associate Keyed.Key is i32\n{Y}struct Held<K>\n    K is Keyed\n    public let x: Option<K>\ncontract Lister<T>\ncontract ByRow<T>: Lister<T>\ncontract ByRank<T>: Lister<T>\n" +
            "struct Page<D>\n    D is Lister<i32>\n    public let x: Option<D>\nstruct Table<I, J, K>\n    Self is ByRow<i32> when I is Keyed, J is Keyed\n    Self is ByRank<i32> when K is Keyed\n    public let x: Option<(I, J, K)>\n" +
            "contract Column<D>\n    func act(self: ref/Self, k: i32) -> i32\n        D is Keyed\nstruct Need<P, D>\n    P is Column<D>\n    public let x: Option<P>\nfunc width<T, D>(t: ref/T, d: Option<D>) -> i32\n    T is Column<D>\n    return 0\nfunc only<K>(k: Option<K>) -> i32\n    K is Keyed\n    return 0\n";
        var call = used == "P" ? "width(P.init(x)@ref, d@move)" : "only(d@move)";
        foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
        {
            var use = $"func go(x: ref/i32 during q) -> i32\n{given}    let d: Option<{Over(used == "P" ? types[^1][1].Split(", ")[0] : used, "q")}> = .None\n    return {call}\n";
            for (var i = 0; i < declared.Length; i++)
            {
                OriginRelationDiagnosticTest.AssertRecords($"{keys}; {i} first; {given}", source + string.Concat(declared[i..]) + string.Concat(declared[..i]) + use, proven || given.Length != 0 ? string.Empty : $"UnprovenOriginRelation_Kd {call}", null);
            }
        }
    }

    // SPEC 8.3.3, 8.6.1 (PLAN G3186; `rp-g3186/rv5/pd{f,r}-*`): the same where one of the two is a premise-free conformance whose argument is the signature: a use of it owes the relation, not the declarations.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConformanceOverASignatureOwesWhatItsInputWaitsFor(bool proven)
    {
        const string Signature = "((Page<Table<Name during @, Loop during @>>) -> Option<Hold<Name during @>>)";
        var loop = $"struct Loop {{p}}\n    Self is Keyed\n    associate Keyed.Key is Option<Need<Price during p, {Signature.Replace("@", "p")}>>\n";
        var price = $"struct Price {{n}}\n    Self is Tag<{Signature.Replace("@", "n")}>\n    public let head: ref/i32 during n\n";
        var use = $"func go(x: ref/i32 during q, t: ref/Price{{s}}) -> i32\n    origin s.n == q\n{(proven ? "    origin q outlives static\n" : string.Empty)}    let f: Option<{Signature.Replace("@", "q")}> = .None\n    return width(t, f@move)\n";
        foreach (var declared in new[] { loop + price, price + loop })
        {
            OriginRelationDiagnosticTest.AssertRecords(declared, TwoWays() + "contract Tag<X>\nstruct Need<P, X>\n    P is Tag<X>\n    public let p: Option<P>\nfunc width<T, X>(t: ref/T, x: Option<X>) -> i32\n    T is Tag<X>\n    return 0\n" + declared + use, proven ? string.Empty : "UnprovenOriginRelation_Kd width(t, f@move)", null);
        }
    }

    // SPEC 8.6.1 (PLAN G3402; `rp-g3186/ask/line{o,p}-*`): the same where the premise has one way, by which any use would take the relation: Price publishes `n outlives static`, which title takes by its
    // own clause or by its result, so a use that calls size alone owes it, as `Im<I>`'s does. A use then owes nothing for u, which title does not take: the conformance publishes the
    // relation taken, and not what proves it (O-1219 (A)).
    [Theory]
    [InlineData("static\n        origin n outlives static\n        return self.head")]
    [InlineData("n => self.head")]
    public void AConformanceOwesWhatItTakesFromAPremiseOfOneWay(string title)
    {
        var source = "contract Keyed\n    associate Key\nstruct Name {p}\n    Self is Keyed\n    associate Keyed.Key is ref/(ref/i32 during p) during static\nstruct Line<A, B>\n    Self is Keyed when A is Keyed, B is Keyed\n    associate Keyed.Key is i32\n" +
            "contract Column<D>\n    func size(self: ref/Self) -> i32\n    func title(self: ref/Self) -> ref/i32 during static\n        D is Keyed\nstruct Price {n, u}\n    Self is Column<Line<Name during n, Name during u>>\n    public let head: ref/i32 during n\n    public let unit: ref/i32 during u\n" +
            $"    public func size(self: ref/Self) -> i32 => 8\n    public func title(self: ref/Self) -> ref/i32 during {title}\nfunc width<T, D>(column: ref/T, line: Option<D>) -> i32\n    T is Column<D>\n    return column.size()\n";
        foreach (var given in new[] { "    origin a outlives static\n", string.Empty, "    origin b outlives static\n" })
        {
            var use = $"func go(p: ref/Price{{s}}, l: Option<Line<Name during a, Name during b>>) -> i32\n    origin s.n == a\n    origin s.u == b\n{given}    return width(p, l@move)\n";
            OriginRelationDiagnosticTest.AssertRecords(title + given, source + use, given.Contains(" a ") ? string.Empty : "UnprovenOriginRelation_Kd width(p, l@move)", null);
        }
    }

    // SPEC 8.6.1, 8.9.2, 15.3.5, 15.3.6 (PLAN G3186; `rp-g3186/rv2/{f-un2,d-mr-two0,o-cir-two-0,d-sh-two0}-*`): the conformance publishes the relation that read takes, `a outlives static`, and not what
    // proves it: two available ways that each need a relation of their own, one premise's evidence with a meet on its right and that of two more, a circle through the Type's own
    // conformance, a second proof; or a premise's evidence with what a binding publishes (`p/tk-cme-*`), which is owed too. A use that proves the relation owes nothing more, and one that proves another alone is refused.
    [Theory]
    [InlineData("Table<I, Name during a, Name during b>", "    Self is ByRow<i32> when L is Keyed\n    Self is ByRank<i32> when K is Keyed\n", "i32")]
    [InlineData("Table<I, Cell<ref/i32 during a> during (b and c), i32>; Table<I, Name during b, i32>; Table<I, Name during c, i32>", "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "i32")]
    [InlineData("Table<I, Name during a, i32>", "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "Option<Held<Im<i32> during a, Table<i32, Name during a, i32>>>")]
    [InlineData("Table<I, Name during a, i32>; Table<I, Cell<ref/i32 during a> during b, i32>; Table<I, Name during b, i32>", "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "i32")]
    [InlineData("Table<I, Cell<ref/i32 during a> during b, i32>", "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "i32", "Kept<Name during b>")]
    public void AConformanceOwesTheRelationTakenAndNotWhatProvesIt(string premises, string paths, string other, string key = "i32")
    {
        var origins = "abc".Where(x => Regex.IsMatch(premises, $@"\b{x}\b")).ToArray();
        var tables = premises.Split("; ");
        string Each(string between, Func<int, string> each) => string.Join(between, Enumerable.Range(0, tables.Length).Select(each));
        string Of(string between, Func<char, string> each) => string.Join(between, origins.Select(each));
        var source = $"contract Keyed\n    associate Key\n    associate Other\nstruct Name {{a}}\n    Self is Keyed\n    associate Keyed.Key is Option<ref/(ref/i32 during a) during static>\n    associate Keyed.Other is {other}\n    public let text: ref/i32 during a\n" +
            "struct Cell<A> {b}\n    Self is Keyed\n    associate Keyed.Key is Option<ref/A during b>\n    associate Keyed.Other is i32\n    public let x: Option<A>\n    public let y: ref/i32 during b\ncontract Lister<T>\ncontract ByRow<T>: Lister<T>\ncontract ByRank<T>: Lister<T>\n" +
            $"struct Table<I, K, L>\n{paths}    public let i: Option<I>\n    public let k: Option<K>\n    public let l: Option<L>\n{(other == "i32" ? string.Empty : "struct Held<T, D>\n    T is Reads<D>\n    public let t: Option<T>\n    public let d: Option<D>\n")}" +
            $"struct Kept<K>\n    K is Keyed\n    public let k: Option<K>\ncontract Reads<{Each(", ", static i => $"D{i}")}>\n    associate Key\n    func read(self: ref/Self)\n{Each(string.Empty, static i => $"        D{i} is Lister<i32>\n")}struct Im<I> {{{Of(", ", static x => $"{x}")}}}\n    Self is Reads<{Each(", ", i => tables[i])}>\n    associate Reads<{Each(", ", i => tables[i])}>.Key is {key}\n" +
            $"{Of(string.Empty, static x => $"    public let f{x}: ref/i32 during {x}\n")}    public let k: Option<I>\n    public init({Of(", ", static x => $"v{x}: ref/i32 during {x}")}, k: Option<I>)\n{Of(string.Empty, static x => $"        self.f{x} = v{x}\n")}        self.k = k@move\n" +
            $"    public func read(self: ref/Self)\n        origin a outlives static\n        ()\nfunc uses<T, {Each(", ", static i => $"D{i}")}>(t: ref/T, {Each(", ", static i => $"d{i}: Option<D{i}>")}) -> i32\n    T is Reads<{Each(", ", static i => $"D{i}")}>\n    return 0\n";
        var (at, use) = (premises.Replace("<I,", "<i32,").Replace("during a", "during q").Replace("during b", "during r").Replace("(b and c)", "(r and s)").Replace("during c", "during s").Split("; "), $"uses(i@ref, {Each(", ", static i => $"d{i}@move")})");
        const string Another = "    origin r outlives static\n";
        var bound = key == "i32" ? string.Empty : Another;
        var proof = "    origin q outlives static\n" + bound;
        foreach (var given in new[] { proof, string.Empty, Another })
        {
            if (origins.Length != 1 || given != Another)
            {
                var body = $"func go({Of(", ", static x => $"{x}: ref/i32 during {"qrs"[x - 'a']}")}) -> i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init({Of(", ", static x => $"{x}")}, k)\n{Each(string.Empty, i => $"    let d{i}: Option<{at[i]}> = .None\n")}    return {use}\n";
                OriginRelationDiagnosticTest.AssertRecords(premises + given, source + body, given == proof ? string.Empty : string.Join("; ", Enumerable.Repeat($"UnprovenOriginRelation_Kd {use}", given.Length == 0 && bound.Length != 0 ? 2 : 1)), null); // One for each relation that is owed.
            }
        }
    }

    // SPEC 8.6.1 (PLAN G3186; `rp-g3186/p/{sp-prm,mt}-*`): of two premises the conformance publishes the evidence that its implementation takes, and not the other's, by which it could
    // prove the same relation a longer way: `b outlives static` gives nothing for `a outlives static`.
    [Theory]
    [InlineData("a outlives static", true, false)]
    [InlineData("b outlives static", false, true)]
    [InlineData("a outlives static; b outlives static", true, true)]
    [InlineData("(a and b) outlives static", true, true)]
    public void AConformanceOwesTheEvidenceOfThePremisesThatItsImplementationsUse(string clauses, bool first, bool second)
    {
        foreach (var paths in new[] { "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "    Self is ByRank<i32> when K is Keyed\n    Self is ByRow<I>\n" })
        {
            var source = Listed(paths) + "contract Reads<D, E>\n    func read(self: ref/Self)\n        D is Lister<i32>\n        E is Lister<i32>\nstruct Im<I> {a, b}\n    Self is Reads<Table<I, Name during a>, Table<I, Name during b>>\n" +
                "    public let y: ref/i32 during a\n    public let z: ref/i32 during b\n    public let k: Option<I>\n    public init(y: ref/i32 during a, z: ref/i32 during b, k: Option<I>)\n        self.y = y\n        self.z = z\n        self.k = k@move\n" +
                $"    public func read(self: ref/Self)\n{string.Concat(clauses.Split("; ").Select(static x => $"        origin {x}\n"))}        ()\nfunc uses<T, D, E>(t: ref/T, d: Option<D>, e: Option<E>) -> i32\n    T is Reads<D, E>\n    return 0\n";
            foreach (var (q, r) in new[] { (true, true), (true, false), (false, true) })
            {
                var given = (q ? "    origin q outlives static\n" : string.Empty) + (r ? "    origin r outlives static\n" : string.Empty);
                var use = $"func go(x: ref/i32 during q, y: ref/i32 during r) -> i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init(x, y, k)\n    let d: Option<Table<i32, Name during q>> = .None\n    let e: Option<Table<i32, Name during r>> = .None\n    return uses(i@ref, d@move, e@move)\n";
                OriginRelationDiagnosticTest.AssertRecords(paths + clauses + given, source + use, (first && !q) || (second && !r) ? "UnprovenOriginRelation_Kd uses(i@ref, d@move, e@move)" : string.Empty, null);
            }
        }
    }

    // SPEC 8.6.1, 8.6.2, 8.9.2 (PLAN G3127; `rp-g3186/rv/p/{aw,pl}-*`): a column counts an inherited path by the verdict that knows the columns and what the path placed, whatever
    // the order of the declarations: D's to C waits for B's own condition and is Q's one way, so Q publishes it, and so does Box, whose reader assumes it.
    [Theory]
    [InlineData("D")]
    [InlineData("D2")]
    public void AColumnReadsAnInheritedPathThatWaitsForItsOwnCondition(string heir)
    {
        string[] declarations =
        [
            "contract Kz\n    associate Wz\n", "struct Nm {a}\n    Self is Kz\n    associate Kz.Wz is Option<ref/(ref/i32 during a) during static>\n    public let u: ref/i32 during a\n",
            "struct Pz<X>\n    X is Kz\n    public let x: Option<X>\n", "contract C\n    associate El\n    func get(self: ref/Self) -> ref/i32 during static\n",
            "open struct B {a}\n    Self is C\n    associate C.El is Pz<Nm during a>\n    public let r: ref/i32 during a\n    public func get(self: ref/Self) -> ref/i32 during static\n        origin a outlives static\n        return self.r\n",
            "open struct D {a}: B during a\n", "struct D2 {a}: D during a\n", "contract W<X>\n    X is C\n", $"struct Q {{a}}\n    Self is W<{heir} during a>\n    public let r: ref/i32 during a\n",
            "struct Page<X>\n    X is C\n    public let x: Option<X>\n", $"struct Box {{a}}\n    public let p: Option<Page<{heir} during a>>\n", "func read(h: Option<Box during p>, y: ref/i32 during p) -> ref/i32 during static => y\n",
            "func us<T, X>(t: ref/T, e: Option<X>) -> i32\n    T is W<X>\n    return 0\n",
        ];
        foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
        {
            var uses = $"func go(t: ref/(Q during q), x: ref/i32 during q) -> i32\n{given}    let e: Option<{heir} during q> = .None\n    return us(t, e@move)\nfunc page(x: ref/i32 during q) -> ref/i32 during static\n{given}    return read(.None, x)\n";
            foreach (var source in new[] { string.Concat(declarations) + uses, uses + string.Concat(declarations.Reverse()) })
            {
                OriginRelationDiagnosticTest.AssertRecords(heir + given, source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd .None; UnprovenOriginRelation_Kd us(t, e@move)", null);
            }
        }
    }

    // SPEC 8.6.1, 8.6.2, 8.8.2 (PLAN G3127; `joint3/attack-given/p/heir-ref-v`): that verdict reads what the signatures state too: `y` gives `q outlives x` by the evidence of its Type, so
    // B is Sh, with an heir as without one. Over the other Origin it gives nothing for the result.
    [Theory]
    [InlineData("")]
    [InlineData("struct D<V>: B<V>\n    public let n: i32\n")]
    public void AnInheritedPathIsJudgedByWhatTheSignaturesState(string heir)
    {
        foreach (var (inner, outer) in new[] { ("q", "x"), ("x", "q") })
        {
            var inputs = $"self: ref/Self, y: Wk<P<ref/i32 during {inner}> during {outer}>, d: ref/i32 during q, e: ref/i32 during x";
            var source = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct P<X> {z}\n    Self is K\n    public let v: Option<X>\n    public let y: ref/i32 during z\n    public func mk(self: ref/Self) -> Option<ref/X during z> => .None\n" +
                $"struct Wk<T>\n    T is K\n    public let v: Option<T>\ncontract Sh<W>\n    func sh({inputs}) -> ref/i32 during x\nopen struct B<V>\n    Self is Sh<V>\n    public func sh({inputs}) -> ref/i32 during q => d\n{heir}";
            OriginRelationDiagnosticTest.AssertRecords(heir + inner, source, inner == "q" ? string.Empty : "IncompatibleContractImplementation_Kd Self is Sh<V>", null);
        }
    }

    // SPEC 8.1.1, 8.6.1, 15.2.3 (PLAN G3186; `joint3/attack3/p/zl-{r,u}-abs-*`): Ph<V> reads V as `s/T`, whose target's Origins are not V's own: each has its one atom (OwnedOrigin), so the
    // column of Sc, which its own requirement reads, holds one row for each and ends.
    [Theory]
    [InlineData("ref")]
    [InlineData("uniq")]
    public void AColumnOverTheTargetOfAParameterEnds(string layer)
    {
        foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
        {
            var source = "contract Kl\n    associate X\nstruct Ph<s/T>\n    Self is Kl\n    associate Kl.X is Option<ref/(s/T) during static>\n    public let v: Option<s/T>\nstruct Zp<X>\n    X is Kl\n    public let x: Option<X>\n" +
                "contract Cz\n    associate G\n    func gz(self: ref/Self) -> Self.G\nstruct Sc<V>\n    Self is Cz\n    associate Cz.G is Option<Zp<Ph<V>>>\n    public let v: Option<V>\n    public init() => self.v = .None\n    public func gz(self: ref/Self) -> Self.(Cz).G => $abort(\"none\")\n" +
                $"func tz<T>(t: ref/T) -> T.(Cz).G\n    T is Cz\n    return t.gz()\nfunc cp(o: Option<Zp<Ph<{layer}/i32 during m>>>, x: ref/i32 during m) -> ref/i32 during static => x\n" +
                $"func go(x: ref/i32 during q) -> ref/i32 during static\n{given}    let s = Sc<{layer}/i32 during q>.init()\n    return cp(tz(s@ref), x)\n";
            OriginRelationDiagnosticTest.AssertRecords(layer + given, source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd tz(s@ref)", null);
        }
    }

    // The same: D's inherited path to C fails by a condition that it places at the family alone (8.5.4), so it is no way, and Q owes what D's own path needs.
    [Fact]
    public void AColumnReadsNoInheritedPathThatItsPlacedConditionRefuses()
    {
        string[] declarations =
        [
            "contract Ke<Q>\n    associate W\n",
            "struct X {s, t}\n    Self is Ke<B during t>\n    associate Ke<B during t>.W is i32\n    Self is Ke<D during t>\n    associate Ke<D during t>.W is Option<ref/(ref/i32 during s) during static>\n    public let x: Option<ref/i32 during s>\n    public let y: Option<ref/i32 during t>\n",
            "struct Z {s, t}\n    Self is Ke<D during t>\n    associate Ke<D during t>.W is Option<ref/(ref/i32 during t) during static>\n    public let x: Option<ref/i32 during s>\n    public let y: Option<ref/i32 during t>\n",
            "contract C\n    associate El(step) is Ke<Self>\n", "contract C2: C\n",
            "open struct B {t}\n    Self is C\n    associate C.El(step) is X{v}\n        origin v.s == step\n        origin v.t == t\n    public let b: Option<ref/i32 during t>\n",
            "struct D {a}: B during a\n    Self is C2\n    associate C.El(step) is Z{v}\n        origin v.s == step\n        origin v.t == a\n    public let p: ref/i32 during a\n",
            "contract W<X>\n    X is C\n", "struct Q {a}\n    Self is W<D during a>\n    public let r: ref/i32 during a\n", "func us<T, X>(t: ref/T, e: Option<X>) -> i32\n    T is W<X>\n    return 0\n",
        ];
        foreach (var given in new[] { "    origin q outlives static\n", string.Empty })
        {
            var use = $"func go(t: ref/(Q during q), x: ref/i32 during q) -> i32\n{given}    let e: Option<D during q> = .None\n    return us(t, e@move)\n";
            foreach (var source in new[] { string.Concat(declarations) + use, use + string.Concat(declarations.Reverse()) })
            {
                OriginRelationDiagnosticTest.AssertRecords(given, source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd us(t, e@move)", null);
            }
        }
    }

    // SPEC 8.9.2, 8.6.1 (PLAN G3186): the paths that a definition and a conformance read (EvidencePathWork) grow with the members whose reference may be the premise's, and with the
    // requirements that ask that premise, and no faster.
    [Theory]
    [InlineData("members")]
    [InlineData("requirements")]
    public void WhatAPremiseMayTakeIsReadOnceForEachMember(string form)
    {
        var work = new[] { 8, 16, 32 }.Select(n => Work(form == "members" ? n : 2, form == "requirements" ? n : 1)).ToArray();
        Assert.True(work[2] - work[1] is > 0 and var last && last <= (2 * (work[1] - work[0])) + 4, string.Join(", ", work));

        static int Work(int members, int requirements)
        {
            string Each(int count, Func<int, string> each) => string.Concat(Enumerable.Range(0, count).Select(each));
            var source = Listed($"    Self is ByRank<i32> when K is Keyed\n{Each(members, static i => $"    Self is By{i}<M{i}> when K is Keyed\n")}").Replace("struct Table<I, K>", $"struct Table<I, K{Each(members, static i => $", M{i}")}>") +
                Each(members, static i => $"contract By{i}<T>: Lister<T>\n") + $"contract Reads<D>\n{Each(requirements, static i => $"    func read{i}(self: ref/Self)\n        D is Lister<i32>\n")}" +
                $"struct Im<I> {{p}}\n    Self is Reads<Table<I, Name during p{Each(members, static _ => ", I")}>>\n    public let y: ref/i32 during p\n    public let k: Option<I>\n" +
                Each(requirements, static i => $"    public func read{i}(self: ref/Self)\n        origin p outlives static\n        ()\n") +
                $"func show<I>(h: Option<Page<Table<I, Name during p{Each(members, static _ => ", I")}>>>, y: ref/i32 during p) -> i32 => 0\n";
            var c = CompilationTestHelper.ParseSuccess(source);
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // SPEC 8.6.1 (PLAN G3186; `rp-g3186/rv2/cost.py`): what a conformance publishes is asked by one comparison of each requirement, and each relation asked is proven once with what
    // the premises give: the work of the closures is the relations asked by the premises, both n in the first row, and grows with the requirements and no faster.
    [Theory]
    [InlineData("premises", 4)]
    [InlineData("requirements", 2)]
    public void WhatAConformanceTakesIsAskedOnceForEachRequirement(string form, int growth)
    {
        var work = new[] { 8, 16, 32 }.Select(n => form == "premises" ? Work(n, 2) : Work(2, n)).ToArray();
        Assert.True(work[2] - work[1] is > 0 and var last && last <= growth * (work[1] - work[0]), string.Join(", ", work));

        static long Work(int premises, int requirements)
        {
            string Each(int count, string between, Func<int, string> each) => string.Join(between, Enumerable.Range(0, count).Select(each));
            var source = Listed("    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n") +
                $"contract Reads<{Each(premises, ", ", static i => $"D{i}")}>\n{Each(requirements, string.Empty, r => $"    func read{r}(self: ref/Self)\n{Each(premises, string.Empty, static i => $"        D{i} is Lister<i32>\n")}")}" +
                $"struct Im<I> {{{Each(premises, ", ", static i => $"p{i}")}}}\n    Self is Reads<{Each(premises, ", ", static i => $"Table<I, Name during p{i}>")}>\n{Each(premises, string.Empty, static i => $"    public let f{i}: ref/i32 during p{i}\n")}    public let k: Option<I>\n" +
                Each(requirements, string.Empty, r => $"    public func read{r}(self: ref/Self)\n{Each(premises, string.Empty, static i => $"        origin p{i} outlives static\n")}        ()\n");
            var c = CompilationTestHelper.ParseSuccess(source);
            c.Binding.OriginProofMetrics = new();
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            var metrics = c.Binding.OriginProofMetrics;
            return metrics.WrittenEdges + metrics.Insertions + metrics.Activations;
        }
    }

    // SPEC 8.6.2, 8.9.2 (PLAN G3127; `rp-g3186/p/pt-*`): D is C by its own clause, whose binding Z needs `a outlives static`. Its base's X is no Ke<D>, so D does not inherit that path,
    // and a use of D owes what its own needs, as where the base is no C at all; in any order of the declarations. Accepted before, and `mk` gave freed storage natively.
    [Theory]
    [InlineData("    Self is C\n    associate C.El is X\n")]
    [InlineData("")]
    public void APathThatTheHeirCannotHaveFreesNoUse(string inherited)
    {
        string[] types =
        [
            "struct X\n    Self is Ke<B>\n    associate Ke<B>.W is i32\n    public func mk(q: ref/B) -> ref/i32 during static => $abort(\"none\")\n",
            $"open struct B\n{inherited}    public init() => ()\n",
            "struct Z {s}\n    Self is Ke<D during s>\n    associate Ke<D during s>.W is i32\n    origin s outlives static\n    public let z: Option<ref/i32 during s>\n    public func mk(q: ref/(D during s)) -> ref/i32 during s => q.p\n",
            "struct D {a} : B\n    Self is C2\n    associate C.El is Z during a\n    public let p: ref/i32 during a\n    public init(p: ref/i32 during a) : base() => self.p = p\n",
        ];
        foreach (var order in new int[][] { [0, 1, 2, 3], [3, 2, 1, 0], [2, 0, 3, 1] })
        {
            foreach (var given in new[] { string.Empty, "    origin q outlives static\n" })
            {
                var source = "contract Ke<Q>\n    associate W\n    func mk(q: ref/Q) -> ref/i32 during static\ncontract C\n    associate El is Ke<Self>\ncontract C2: C\n" + string.Concat(order.Select(x => types[x])) +
                    $"func us<T>(t: ref/T) -> ref/i32 during static\n    T is C\n    return T.El.mk(t)\nfunc go(x: ref/i32 during q) -> ref/i32 during static\n{given}    let d = D.init(x)\n    return us(d@ref)\n";
                OriginRelationDiagnosticTest.AssertRecords(string.Concat(order) + given, source, given.Length == 0 ? "UnprovenOriginRelation_Kd us(d@ref)" : string.Empty, null);
            }
        }
    }

    // SPEC 8.6.1, 8.8.3 (`joint3/stop/read/p/{cls-ch*,exc-*,exg-*}`): a child rests on all its parents. So `D is Ch<i32, i32>` gives conv the relation that one of them needs and
    // each use owes it, whichever parent Ch names first. A use of Pr<i32> owes what a parent of Pr needs.
    [Theory]
    [InlineData("Bs<i32, i32>")]
    [InlineData("Hr")]
    [InlineData("Hy")]
    public void AChildGivesAndOwesWhatEachOfItsParentsDoes(string type)
    {
        foreach (var parents in new[] { "Pr<Z>, Pr<X>", "Pr<X>, Pr<Z>" })
        {
            var source = TwoParents(parents, true);
            var use = $"func us<D>(d: ref/D) -> i32\n    D is Ch<i32, i32>\n    return 0\nfunc go(d: ref/({type} during q)) -> i32\n";
            OriginRelationDiagnosticTest.AssertRecords(parents, source + $"struct Hc<D>\n    D is Ch<i32, i32>\n    public let d: Option<D>\nfunc conv(h: Option<Hc<{type} during q>>, x: ref/i32 during q) -> ref/i32 during static => x\n", string.Empty, null);
            OriginRelationDiagnosticTest.AssertRecords(parents, source + use + "    return us(d)\n", "UnprovenOriginRelation_Kd us(d)", null);
            OriginRelationDiagnosticTest.AssertRecords(parents, source + use + "    origin q outlives static\n    return us(d)\n", string.Empty, null);
            var above = TwoParents(parents, false).Replace("contract Pr<X>\n", "contract Pr<X>: Gp<X>\ncontract Gp<X>\n").Replace("associate Pr<", "associate Gp<");
            OriginRelationDiagnosticTest.AssertRecords(parents, above + use.Replace("Ch<i32, i32>", "Pr<i32>") + "    return us(d)\n", "UnprovenOriginRelation_Kd us(d)", null);
        }
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G2658; `rp-inst/p/fo-owe-*`): what a use owes is read over the paths of every conformance that names the reference: the condition
    // of the one that holds, whatever their order, and nothing where another that holds is free.
    [Theory]
    [InlineData("i32", "UnsatisfiedOriginRelation_Kd us(d@ref)")]
    [InlineData("string", "")]
    public void AUseOwesByEveryConformanceThatNamesTheReference(string argument, string records)
    {
        foreach (var clauses in new[] { "    Self is A<X> when T is string\n    Self is B<Y> when K is Mx\n", "    Self is B<Y> when K is Mx\n    Self is A<X> when T is string\n" })
        {
            var source = "contract Mx\n    associate W\nstruct S {a}\n    Self is Mx\n    associate Mx.W is Option<ref/(ref/i32 during a) during static>\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n" +
                $"contract P<U>\ncontract A<U>: P<U>\ncontract B<U>: P<U>\nstruct D<T, K, X, Y>\n{clauses}    public let k: K\n    public init(k: K) => self.k = k@move\n" +
                $"func us<V>(d: ref/V) -> i32\n    V is P<i32>\n    return 1\nfunc go() -> i32\n    let n: i32 = 5\n    let d = D<{argument}, S, i32, i32>.init(S.init(n@ref))\n    return us(d@ref)\n";
            OriginRelationDiagnosticTest.AssertRecords(argument + clauses, source, records, null);
        }
    }

    // The same (`rp-g3186/p/gp-{xz,zx}-{0,1}`): two parents of one conformance give the reference, one of them through a condition that is not met; the other is free.
    [Theory]
    [InlineData("Pr<X>, Pr<Z>", "contract Pr<X>\n    associate E is Kq<X>\n", "Pr")]
    [InlineData("Pr<Z>, Pr<X>", "contract Pr<X>\n    associate E is Kq<X>\n", "Pr")]
    [InlineData("Pr<X>, Pr<Z>", "contract Pr<X>: Gp<X>\ncontract Gp<X>\n    associate E is Kq<X>\n", "Gp")]
    [InlineData("Pr<Z>, Pr<X>", "contract Pr<X>: Gp<X>\ncontract Gp<X>\n    associate E is Kq<X>\n", "Gp")]
    public void AFreeParentFreesTheUseInEitherOrder(string parents, string contracts, string bound)
    {
        var source = "contract Mx\n    associate W\nstruct S {a}\n    Self is Mx\n    associate Mx.W is Option<ref/(ref/i32 during a) during static>\n    public let r: ref/i32 during a\n" +
            $"contract Kq<X>\ncontract Ka<X>: Kq<X>\ncontract Kb<X>: Kq<X>\n{contracts}contract Ch<X, Z>: {parents}\nstruct Et<Y, X, Z>\n    Self is Ka<X>\n    Self is Kb<Z> when Y is Mx\n    public let y: Option<Y>\n" +
            $"open struct Bs<X, Z> {{a}}\n    Self is Ch<X, Z>\n    associate {bound}<X>.E is Et<S during a, X, Z>\n    associate {bound}<Z>.E is Et<S during a, X, Z>\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n" +
            "func us<D>(d: ref/D) -> i32\n    D is Pr<i32>\n    return 0\nfunc go(d: ref/(Bs<i32, i32> during q)) -> i32 => us(d)\n";
        OriginRelationDiagnosticTest.AssertRecords(parents + bound, source, string.Empty, null);
    }

    private static string TwoParents(string parents, bool free)
        => "contract Mx\n    associate W\nstruct S {a}\n    Self is Mx\n    associate Mx.W is Option<ref/(ref/i32 during a) during static>\n    public let r: ref/i32 during a\n" +
            $"contract Kq<X>\ncontract Ka<X>: Kq<X>\ncontract Kb<X>: Kq<X>\ncontract Pr<X>\n    associate E is Kq<X>\ncontract Ch<X, Z>: {parents}\n" +
            $"struct Et<Y, X, Z>\n    Self is Ka<X>{(free ? string.Empty : " when Y is Mx")}\n    Self is Kb<Z> when Y is Mx\n    public let y: Option<Y>\nopen struct Bs<X, Z> {{a}}\n    Self is Ch<X, Z>\n" +
            "    associate Pr<X>.E is Et<S during a, X, Z>\n    associate Pr<Z>.E is Et<S during a, X, Z>\n    public let r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n" +
            "struct Hr {a}: Bs<i32, i32> during a\n    public init(r: ref/i32 during a): base(r) => ()\nopen struct Hx<X, Z> {a}: Bs<X, Z> during a\n    public init(r: ref/i32 during a): base(r) => ()\n" +
            "struct Hy {a}: Hx<i32, i32> during a\n    public init(r: ref/i32 during a): base(r) => ()\nstruct Hp<D>\n    D is Pr<i32>\n    public let d: Option<D>\n";

    private static string Listed(string paths)
        => "contract Keyed\n    associate Key\nstruct Name {a}\n    Self is Keyed\n    associate Keyed.Key is Option<ref/(ref/i32 during a) during static>\n    public let text: ref/i32 during a\n" +
            $"contract Lister<T>\ncontract ByRow<T>: Lister<T>\ncontract ByRank<T>: Lister<T>\nstruct Table<I, K>\n{paths}    public let i: Option<I>\n    public let k: Option<K>\n" +
            "struct Page<D>\n    D is Lister<i32>\n    public let d: Option<D>\n";

    // Table<I, K> is a Lister<i32> in two ways, by the conformance of each argument; a Hold asks for its argument's.
    private static string TwoWays()
        => Listed("    Self is ByRow<i32> when K is Keyed\n    Self is ByRank<i32> when I is Keyed\n") + "struct Hold<K>\n    K is Keyed\n    public let x: Option<K>\n";

    // A use of the heir D's Kid owes `x outlives static`: refused over h, accepted over static.
    private static void AssertOwedAtTheHeir(string form, string declarations)
    {
        foreach (var at in new[] { "h", "static" })
        {
            var source = declarations + $"func take<T>(t: ref/T) -> i32\n    T is Kid\n    return 0\nfunc outer(s: ref/(D during {at})) -> i32 => take(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {at}", source, at == "h" ? "UnprovenOriginRelation_Kd take(s)" : string.Empty, null);
        }
    }
}
