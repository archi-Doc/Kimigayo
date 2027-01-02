// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// SPEC 8.6.1, 8.8.2, 8.9.2, 15.6.1 (the owner's O-820 (B'), O-829 (D), O-831 (B); PLAN G2242; Binding.ConformanceConditions): the Origin
// conditions that a conformance's associated-Type bindings need belong to the conformance, and each use of it as evidence owes them.
public class ConformanceConditionTest
{
    // Q<P<X>{z}> is Copy where P<X> is K, so where `X outlives z`, and Wc needs the Copy of its argument.
    private const string CopyOwners = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct P<X> {origin z}\n    Self is K\n    public let v: Option<X>\n    public let y: ref{z}/i32\n    public func mk(self: ref/Self) -> Option<ref{z}/X>\n        return .None\n" +
        "struct Q<T>\n    Self is Copy when T is K\n    public let n: i32\nstruct Wc<T is Copy>\n    public let v: Option<T>\ncontract Kn\n    associate N\n";

    // QQ<T>{a} is Kz where T is Owned, and its evidence needs `a outlives static`.
    private const string Late = "contract Kz\n    associate W\n    func mk(self: ref/Self) -> ref{static}/i32\nfunc up<N is Kz>(n: ref/N) -> ref{static}/i32\n    return n.mk()\n" +
        "struct QQ<T> {origin a}\n    Self is Kz when T is Owned\n        associate Kz.W is Option<ref{static}/ref{a}/i32>\n        public func mk(self: ref/Self) -> ref{a}/i32 => self.r\n    public let n: Option<T>\n    public let r: ref{a}/i32\n    public init(n: Option<T>, r: ref{a}/i32)\n        self.n = n@move\n        self.r = r\n";

    // Two late uses of a D over w: S{a: a, b: w's region} and S{a: w's region, b: b}.
    private const string ToW = "    let z1 = D.init(p, q, S.init(xa, w))\n    let n1 = need(z1@ref)\n";
    private const string FromW = "    let z2 = D.init(p, q, S.init(w, xb))\n    let n2 = need(z2@ref)\n";

    private const string Open = "    let o: Option<ref{static}/i32> = .None\n    var p = o\n";

    private const string K = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\n";
    private const string Fields = "    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n";
    private const string Members = "    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n";

    // S is K needs `a outlives b`: mk's result gives Item its Type, whose layer stores it.
    private const string S = K + "struct S {origin a, origin b}\n    Self is K\n    Self is Equatable\n" + Fields + Members + "    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n";
    private const string G = "func g<T is K>(t: ref/T) -> i32\n    return t.num()\n";
    private const string Gr = "group Gr\n    public func g<T is K>(t: ref/T) -> i32\n        return t.num()\n";
    private const string Op = "struct Op<T> {origin o}\n    public let v: ref{o}/T\n";
    private const string OnS = "s: ref/S{a: p, b: q}";

    // A Closure for a Function Type whose first input names the three slots of Pair: g's Tuple fixes two of them, and sC to the Origin between the two texts.
    private const string TwoBorrows = "func h(x: ref/i32, y: ref/i32) -> i32\n    let g: ((Option<Page<List<Pair{a: sA, b: sB, c: sC}>>>, ref{x}/i32, ref{y}/i32) -> ref{y}/i32, Option<Eql{a: origin sA, b: x}>, Option<Eql{a: origin sB, b: y}>, Option<Eql{a: origin sC, b: ";
    private const string TwoBorrowsEnd = "}>) = (func [] (t, a, b) => a, .None, .None, .None)\n    return 7\n";

    // Ky<S{a: a, b: b}> is Copy by S{a: a, b: b} is K; Hd's Copy by that of its Field; Zi's projection `It` is i32, and its conformance needs `p outlives q`.
    private const string Ky = "struct Ky<T>\n    Self is Copy when T is K\n    public let n: i32\n    public let v: raw/T\n    public func peek(self: ref/Self) -> i32 => self.n\n";
    private const string OnKy = "s: Ky<S{a: p, b: q}>";
    private const string Hd = "struct Hd {origin a, origin b}\n    Self is Copy\n    public let k: Ky<S{a: a, b: b}>\n    public let m: i32\n";
    private const string Vw = "contract Vw\n    associate It\n    property item: Self.It has get\nstruct Sv {origin a, origin b}\n    Self is Vw\n    associate Vw.It is Ky<S{a: a, b: b}>\n    public let item: Ky<S{a: a, b: b}>\nfunc get<T is Vw>(t: ref/T) -> i32\n    let z = t.item\n    return 0\n";
    private const string Zi = "contract Srt\n    associate It\n    associate Jt\nstruct Zi {origin p, origin q}\n    Self is Srt\n    associate Srt.It is i32\n    associate Srt.Jt is Option<ref{q}/ref{p}/i32>\n    public let x: Option<ref{p}/i32>\n    public let y: Option<ref{q}/i32>\n";
    private const string Uv = "x: ref{u}/i32, y: ref{v}/i32) -> ref{v}/i32\n    return x\n";

    // Types whose formation uses S{a: a, b: b} is K: by a Constraint (Bx, Bt over a generic St), through a Field (Fl) and through a Field's Field (W).
    private const string Bx = "struct Box<T is K>\n    public let v: Option<T>\n";
    // Host<X>{h} is Src needs X to outlive h, so Need<Host<ref{q}/i32>{h}> needs `q outlives h`, and the body of the init of Views uses it.
    private const string Hosts = "contract Src\n    associate Jt\nstruct Host<X> {origin h}\n    Self is Src\n    associate Src.Jt is ref{h}/X\n    public let z: ref{h}/i32\nstruct Need<U is Src>\n    public let n: i32\n";
    private const string Views = " {origin q, origin h}\n    public let f: Option<Need<Host<ref{q}/i32>{h}>>\n    public var b: ref{h}/i32\n    public init(a: uniq/ref{q}/i32, b: uniq/ref{h}/i32)\n        self.b = a@follow\n        self.f = .None\n";
    private const string Related = " {origin q, origin h}\n    q outlives h\n    public var b: ref{h}/i32\n    public init(a: uniq/ref{q}/i32, b: uniq/ref{h}/i32) => self.b = a@follow\n";
    private const string Layered = " {origin q, origin h}\n    public let f: Option<ref{h}/ref{q}/i32>\n    public init(a: uniq/ref{q}/i32, b: uniq/ref{h}/i32) => self.f = .None\n";
    private const string At = "UnprovenOriginRelation_Kd MADE";
    private const string Make = "func mk {origin q, origin h} (a: uniq/ref{q}/i32, b: uniq/ref{h}/i32) -> Box{q: q, h: h} => Box{q: q, h: h}.init(a@move, b@move)\n";
    private const string Fl = "struct Fl {origin c, origin d}\n    public let f: Option<Box<S{a: c, b: d}>>\n";
    private const string W = "struct W {origin e, origin f}\n    public let g: Option<Fl{c: e, d: f}>\n";
    private const string Bt = Bx + "struct St<T> {origin a, origin b}\n    Self is K\n    public let z: Option<T>\n" + Members + "struct Qh<T> {origin c, origin d}\n    public let f: Option<Box<St<T>{a: c, b: d}>>\n";
    private const string OnOp = "s: ref/Op<S{a: p, b: q}>";
    private const string Pa = "contract PA\n    func pa(self: ref/Self) -> i32\ncontract CA: PA\ncontract CB: PA\nfunc gp<T is PA>(t: ref/T) -> i32\n    return 0\n";
    private const string Kp = "struct Rf<T> {origin z}\n    public let d: ref{z}/T\ncontract Keep<X>\n    func size(self: ref/Self) -> i32\n";
    private const string Fn = "contract Fn\n    associate T0\n";
    private const string Nf = "(V, ref/i32) -> (Option<ref/V>, Option<ref/i32>)";
    private const string Wv = Fn + "struct Wv<V>\n    Self is Fn\n    associate Fn.T0 is " + Nf + "\n";

    // wf-i1's use: h's result, read through V = ref{b}/i32, is stored into y's target, which outlives b.
    private const string Give = "func give(v: ref/i32, x: ref/i32) -> (Option<ref{x}/ref{v}/i32>, Option<ref{v}/i32>) => (.None, .Some(v))\n" +
        "func outer(w: ref/i32, y: uniq/ref/i32)\n    let h: Wv<ref{w}/i32>.(Fn).T0 = give\n    match h(w, y@follow).1\n        .Some(let r) => y@follow = r\n        .None => ()\n";

    // W<T> stores `ref{static}/T`, so its formation needs `OwnedOrigins(T) outlives static`.
    private const string Ws = "struct W<T>\n    public let d: Option<ref{static}/T>\n";

    // A Contract that fixes Item to W over its Self, its conformance S, and a use of that conformance (k's call of g).
    private const string FixedSelf = Ws + "contract K\n    associate Item is Option<W<Self>>\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is K\n    public let x: ref{a}/i32\n" +
        "    public init(x: ref{a}/i32) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T is K>(t: ref/T) -> i32\n    return t.num()\n" +
        "func k(p: ref/i32, s: ref/S{p}) -> i32\n";

    // A conditional conformance whose condition names `ref{static}/T`, and a use of it at R{t} (k's call of use).
    private const string WhenUse = "contract Mark<E>\ncontract G\nstruct R {origin a}\n    Self is Mark<ref{static}/Self>\n    public let x: ref{a}/i32\n" +
        "struct S<T>\n    Self is G when T is Mark<ref{static}/T>\n    public let v: Option<T>\nfunc use<X is G>(s: ref/X) -> i32\n    return 0\n" +
        "func k(p: ref/i32, s: ref/S<R{p}>) -> i32\n";

    // A Contract K<E> and S{a}'s conformance to K<ref{a}/i32>, whose binding needs `a outlives static` (8.6.1); g uses it under
    // `T is K<ref{b}/i32>`; mk calls k with a borrow of a local that ends at mk's return (the natives' route).
    private const string KeepS = "contract K<E>\n    associate Item\n    func keep(self: ref/Self, e: E) -> ref{static}/i32\nstruct S {origin a}\n    Self is K<ref{a}/i32>\n" +
        "    associate Item is Option<W<ref{a}/i32>>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n" +
        "    public func keep(self: ref/Self, e: ref{static}/i32) -> ref{static}/i32 => e\n";

    private const string Gk = "func g<T is K<ref{q}/i32>>(t: ref/T, q: ref/i32) -> ref{static}/i32\n    return t.keep(q)\n";
    private const string Mk = "func mk() -> ref{static}/i32\n    let short: Array<i32> = [7, 7, 7, 7]\n    let s = S.init(short[0]@ref)\n    return k(short[0]@ref, s@ref)\n";

    private const string Take = "func take<T is Keep<Rf<ref{x}/i32>{q}>>(t: ref/T, x: ref/i32, q: ref/i32) -> i32\n    return t.size()\nfunc outer(x: ref/i32, q: ref/i32) -> i32\n";
    private const string Lent = "contract Mark<E>\ncontract Kid<E> : Mark<ref{static}/E>\ncontract Lend\n    func lend {origin x} (self: ref/Self, w: Option<ref{x}/Self>) -> ref{x}/i32\n";
    private const string Nh = "struct Hold {origin s}\n    s outlives static\n    public let r: ref{s}/i32\nstruct Hs {origin a}\n    Self is Keep<() -> Hold{a}>\n";
    private const string Nk = "func take<T is Keep<() -> Hold{b}>>(t: ref/T, b: ref/i32) -> i32\n    return 0\nfunc go {origin q} (x: ref{q}/i32, h: ref/Hs{q}) -> i32\n";
    private const string Call = "    let s: H0<ref{x}/i32>{q} = H0.init()\n    return take(s@ref, x, q)\n";
    // Sc{a: a, b: b} is Conv needs `a outlives b` and lets cv turn its input into its output; Cv's go uses that evidence through its Type parameter.
    private const string Cv = "contract Conv\n    associate In\n    associate Out\n    associate Wit\n    func cv(x: Self.In, w: Self.Wit) -> Self.Out\n    func wt() -> Self.Wit\n" +
        "struct Sc {origin a, origin b}\n    Self is Conv\n    associate Conv.In is ref{a}/i32\n    associate Conv.Out is ref{b}/i32\n    associate Conv.Wit is Option<ref{b}/ref{a}/i32>\n" +
        "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n" +
        "    public func cv(x: ref{a}/i32, w: Option<ref{b}/ref{a}/i32>) -> ref{b}/i32 => x\n    public func wt() -> Option<ref{b}/ref{a}/i32> => .None\n" +
        "struct Cv<T is Conv>\n    public let v: Option<T>\n    public init() => self.v = .None\n    public func go(self: ref/Self, x: T.In) -> T.Out => T.cv(x@move, T.wt())\n";

    // A projection that stands for i32, with a condition on its subject (Zn's Field: OwnedOrigins(T) outlives o), and one without.
    private const string Zn = "contract Kk\n    associate X\nstruct Zn<T> {origin o}\n    Self is Kk\n    associate Kk.X is i32\n    public let u: Option<ref{o}/T>\nstruct Zh<T>\n    Self is Kk\n    associate Kk.X is i32\n    public let u: Option<T>\n";
    private const string KzAtStatic = "contract Kz\n    associate W\n    func mk(self: ref/Self) -> ref{static}/i32\nstruct S {origin a}\n    Self is Copy\n    Self is Kz\n    associate Kz.W is Option<ref{static}/ref{a}/i32>\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n    public func mk(self: ref/Self) -> ref{a}/i32 => self.r\n";
    private const string Zx = "Zn<ref{a}/i32>{b}.(Kk).X";

    // The formation of Ev and Eu uses `Cv is Kk`, whose condition is `s outlives static`; Pe is a Contract whose child fixes L over its Type argument E.
    private const string Ev = "struct Cv {origin s}\n    Self is Kk\n    associate Kk.X is Option<ref{static}/ref{s}/i32>\n    public let p: Option<ref{s}/i32>\nstruct Ev<T is Kk>\n    public let v: Option<T>\nstruct Eu<T is Kk>\n    public let v: Option<T>\n" +
        "contract Pa\n    associate L\ncontract Ca<E is Kk>: Pa\n    associate Pa.L is ";

    // B is C by a condition over an Origin of a family (Fam) or of a requirement (Req), which X's own conformance at B proves and at D may not.
    private const string Fam = "contract C\n    associate El{origin step} is Ke<Self>\nopen struct B\n    Self is C\n    associate C.El{origin step} is X{step}\n    public init() => ()\n";
    private const string Req = "contract C\n    func getu<U is X{x}, V is Self>(self: ref/Self, u: ref/U, v: ref/V, x: ref/i32) -> i32\nopen struct B\n    Self is C\n    public init() => ()\n    public func getu<U is Ke<V>, V>(self: ref/Self, u: ref/U, v: ref/V, x: ref/i32) -> i32\n        return 0\n";

    // A Type whose binding needs `T outlives static`, and a Type whose subject names that binding.
    private const string Dd = "struct Dd<T>\n    Self is Hh\n    associate Hh.Ih is ref{static}/T\n";
    private const string Dl = "Zh<Dd<ref{a}/i32>.(Hh).Ih>.(Kk).X\n";

    // A Type whose subject names the library's binding, whose Type needs `a outlives b`, and a Type of the program whose binding names one.
    private const string Al = "Zh<Array<ref{a}/i32>.(Iterable).IteratorType{b}>.(Kk).X";
    private const string Di = "struct Di<T is Iterable>\n    Self is Hh\n    associate Hh.Ih is T.(Iterable).IteratorType{static}\n";

    // The shapes of ADefinitionChoosesThePathsOnceAndEachUseOwesItsChoice: an input of evidence with two paths in a function (Fw), a requirement
    // and its implementation (Kw, Mw), a method (Gw), a Closure (Cw) and a nested function (Nw), and a use's value (Wpq).
    private const string Ww = "w: Option<Bp<Op<Tw{a: tA, b: tB}>>>";
    private const string Both = "    x outlives y\n    y outlives x\n";
    private const string Wpq = "    let w: Option<Bp<Op<Tw{a: x, b: y}>>> = .None\n";
    private const string Fw = "func f {origin tA, origin tB} (" + Ww + ", x: ref/i32, y: ref/i32) -> ref{y}/i32\n    tA outlives x\n    x outlives tA\n    tB outlives y\n    y outlives tB\n    return x\n";
    private const string Mw = "func m {origin tA, origin tB} (self: ref/Self, " + Ww + ", x: ref/i32, y: ref/i32) -> ref{y}/i32\n        tA outlives x\n        x outlives tA\n        tB outlives y\n        y outlives tB\n";
    private const string Kw = "contract Kw\n    " + Mw;
    private const string Gw = "struct Gw {origin a, origin b}\n    public let k: ref{a}/i32\n    public var o: ref{b}/i32\n    public init(k: ref{a}/i32, o: ref{b}/i32)\n        self.k = k\n        self.o = o\n    public func put {origin tA, origin tB} (self: uniq/Self, " + Ww + ") -> ()\n        tA outlives a\n        a outlives tA\n        tB outlives b\n        b outlives tB\n        self.o = self.k\n";
    private const string Cw = "func [] (v: Option<Bp<Op<Tw{a: sa, b: sb}>>>, z: ref{sa}/i32) -> ref{sb}/i32 => z\n";
    private const string Nw = "    func n {origin tA, origin tB} (" + Ww + ", z: ref/i32) -> ref{y}/i32\n        tA outlives z\n        z outlives tA\n        tB outlives y\n        y outlives tB\n        return z\n";

    // S{a: a, b: b} is K, which Pj's binding of X uses, needs `a outlives b`; what a block of ASpecificationHoldsByWhatEachPathThatItSpecifiesGives writes, each E one Type, and the
    // specification that needs the relation, at the Type's level or in a block.
    private const string Fixing = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct S {origin a, origin b}\n    Self is K\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n" +
        "    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\ncontract Q\n    associate X\nstruct Pj<Y>\n    Self is Q when Y is K\n        associate Q.X is i32\n    public let y: Option<Y>\ncontract Mt\n";

    private const string Bare = "        associate Ds.E is Option<i32>\n";
    private const string Gives = "        associate Ds.E is Option<i32> and Option<Pj<S{a: a, b: b}>.(Q).X>\n";
    private const string Part = "        associate Ds.E is Option<i32> and Option<Pj<S{a: a, b: m}>.(Q).X>\n";
    private const string Meet = "S{a: a, b: b and step}";
    private const string Level = "    associate Ds.El{origin step} is " + Meet + "\n";
    private const string InBlock = "        associate Ds.El{origin step} is S{a: a, b: b and step}\n";

    // Z{a} is Conv needs `a outlives static`.
    private const string Z = "struct Z {origin a}\n    Self is Conv\n    associate Conv.In is ref{a}/i32\n    associate Conv.Out is ref{static}/i32\n    associate Conv.Wit is Option<ref{static}/ref{a}/i32>\n    public let x: Option<ref{a}/i32>\n" +
        "    public func cv(x: ref{a}/i32, w: Option<ref{static}/ref{a}/i32>) -> ref{static}/i32 => x\n    public func wt() -> Option<ref{static}/ref{a}/i32> => .None\n";

    private const string Replaced = "    a = [9, 9, 9, 9]\n";
    private const string Used = "    Console.writeLine(\"\\(r@follow)\")\n";
    private const string Wr = "contract Z\n    func z(self: ref/Self) -> i32\nfunc gz<T is Z>(t: ref/T) -> i32\n    return 0\nstruct Wr<W> {origin w}\n    public let v: ref{w}/W\n    Self is Z when W is ";

    // S{a} is Ks needs `a outlives static`; Wt and Gk1 are Fields of a Wr<T> {origin i} and an implementation of Gt that uses `T is Ks`.
    private const string Ks = "contract Ks\n    associate Out\n    func mk(self: ref/Self) -> Self.Out\nstruct S {origin a}\n    Self is Ks\n    public let x: ref{a}/i32\n    public func mk(self: ref/Self) -> Option<ref{static}/ref{a}/i32> => .None\ncontract Gt\n    func get(self: ref/Self) -> i32\n";
    private const string Wt = "    public let s: T\n    public let n: Option<ref{i}/i32>\n";
    private const string Gk1 = "    public func get(self: ref/Self) -> i32\n        T is Ks\n        return 0\n";
    private const string Run = "contract Run\n    func run<U is ";
    private const string Runs = "    public func run<U is Ks>(self: ref/Self, u: ref/U, z: ref/i32) -> i32\n        return 0\n";
    private const string Tb = "struct Tb<B> {origin b}\n    Self is Ks\n    public let x: Option<ref{b}/i32>\n    public let y: Option<B>\n    public func mk(self: ref/Self) -> Option<ref{b}/B> => .None\n";

    // Wq<X, S{a: a, b: b}> is Mark since that S is K, which needs `a outlives b`, or since X is Run, as Wr2's is since X is Rum. Rn is Run and Ro is Rum, each
    // by an implementation that uses `Self.E is Mark`.
    private const string Wq = "contract Mark\ncontract MA: Mark\ncontract MB: Mark\ncontract Run\n    associate E\n    func run<V is Self.E>(self: ref/Self, v: ref/V) -> i32\ncontract Rum\n    associate E\n    func run<V is Self.E>(self: ref/Self, v: ref/V) -> i32\n" +
        "struct Wq<X, Y>\n    Self is MA when Y is K\n    Self is MB when X is Run\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Wr2<X, Y>\n    Self is MA when Y is K\n    Self is MB when X is Rum\n    public let x: Option<X>\n    public let y: Option<Y>\n";

    private const string Vs = "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n";
    private const string Rv = "    public func run<V is Mark>(self: ref/Self, v: ref/V) -> i32\n        return 0\n";
    private const string Rn = "struct Rn<T> {origin a, origin b}\n    Self is Run\n    associate Run.E is ";
    private const string Wo = "Wr2<Ro<T>{a: a, b: b}, S{a: a, b: b}>\n";
    private const string Ro = "struct Ro<T> {origin a, origin b}\n    Self is Rum\n    associate Rum.E is Wq<Rn<T>{a: a, b: b}, S{a: a, b: b}>\n" + Vs + Rv;
    private const string Rur = "contract Rur\n    associate E\n    func run<V is Self.E>(self: ref/Self, v: ref/V) -> i32\nstruct Wy<X, Y>\n    Self is MA when Y is K\n    Self is MB when X is Rur\n    public let x: Option<X>\n    public let y: Option<Y>\n";
    private const string Kf = "contract Kf\n    associate E\nstruct Hold<X is Mark>\n    public let x: Option<X>\n";
    private const string Rf = "struct Rn<T> {origin a, origin b}\n    Self is Kf\n    associate Kf.E is Fm<T>{a: a, b: b}\n" + Vs;
    private const string Fm = "struct Fm<T> {origin a, origin b}\n    public let h: Option<Hold<Wq<Rn<T>{a: a, b: b}, S{a: a, b: b}>>>\n" + Vs;
    private const string Xy = "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n";
    // Wm<S{a: a, b: b}> is Mark needs `a outlives b`, and is K9 nothing.
    private const string Wm = "contract Mark\ncontract K9\nstruct Wm<Y>\n    Self is Mark when Y is K\n    Self is K9\n    public let y: Option<Y>\n";
    // Wn<T, S{a: a, b: b}> is Mark needs `a outlives b`, and is Nt nothing, where T is K8; of Wm, Nt is Refuted. Fo<X> gives what `X is Mark or Nt` does.
    private const string Wn = "contract Nt\ncontract K8\nstruct T8\n    Self is K8\nstruct Wn<T, Y>\n    Self is Mark when Y is K\n    Self is Nt when T is K8\n    public let t: Option<T>\n    public let y: Option<Y>\nstruct Fo<X is Mark or Nt>\n    public let x: Option<X>\n";
    private const string NeedDz = "func need<D is Dz>(d: ref/D) -> i32\n    return 0\nfunc use {origin p, origin q} (s: ref/Bo{a: p, b: q}, x: ref{p}/i32, y: ref{q}/i32) -> i32\n";
    private const string Ua = "    public let u: Option<ref{a}/i32>\n" + Rv;

    // SPEC 8.2.3, 8.9.2 (Q-1482): Pr's conformance needs a outlives b through Kept. A proof that sees Pr through
    // an owner layer must carry that condition to the call, just as a proof on Pr itself does.
    private const string Keeper = "contract Keeper<O>\n    associate Kept\n    func none(self: ref/Self) -> Self.Kept\n    func give(self: ref/Self, w: Self.Kept) -> O\n" +
        "struct Pr {origin a, origin b}\n    Self is Keeper<ref{b}/i32>\n    associate Kept is Option<ref{b}/ref{a}/i32>\n" + Fields +
        "    public func none(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n    public func give(self: ref/Self, w: Option<ref{b}/ref{a}/i32>) -> ref{b}/i32 => self.x\n" +
        "func go<T is Keeper<O>, O>(x: ref/T, y: O) -> O\n    return x.give(x.none())\n";

    private const string Pr = "Pr{a: a, b: h}";
    private const string ReadPr = "func read<t/Z> {origin a, origin h} (k: t/Z, w: ref{a}/i32, p: ref/"; // `w` names `a` where no clause does.
    private const string ReadResult = ", y: ref{h}/i32) -> ref{h}/i32\n    t is ";
    private const string ReadCall = "    return go(p, y)\n";
    private const string Longer = "    a outlives h\n";

    [Theory]
    [InlineData(Pr)]
    [InlineData("t/" + Pr)]
    [InlineData("t/(t/" + Pr + ")")]
    public void OwnerLayersPreserveTheConditionsOfTheConformance(string subject)
    {
        var header = Keeper + ReadPr + subject + ReadResult + "owner\n";
        OriginRelationDiagnosticTest.AssertRecords(subject, header + Longer + ReadCall, string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords(subject, header + ReadCall, "UnprovenOriginRelation_Kd go(p, y)", null);
    }

    [Fact]
    public void ALayerThatAlsoAdmitsRefCannotUseItsTargetsConformanceAlone()
        => OriginRelationDiagnosticTest.AssertRecords("owner or ref", Keeper + ReadPr + "t/" + Pr + ReadResult + "owner or ref\n" + Longer + ReadCall, "UnprovenConstraint_Kd go(p, y)", null);

    [Theory]
    [InlineData("r@follow", "ComparisonLoanConflict_Kd a = 5")]
    [InlineData("1", "")]
    public void TheBorrowReturnedThroughAnOwnerLayerBlocksAWriteUntilItsLastUse(string result, string records)
    {
        const string Body = "func body<t/Z>(k: t/Z) -> i32\n    t is owner\n    var n: i32 = 1\n    var a: i32 = 2\n    let m = n@ref\n" +
            "    let p = Pr.init(a@ref, m)@t\n    let r = go(p@ref, m)\n    a = 5\n    return ";
        OriginRelationDiagnosticTest.AssertRecords(result, Keeper + Body + result + "\n", records, null);
    }

    // SPEC 8.2.3, 3.5.2 (Q-1759): the Copy of Wrap rests on Pr's conformance, whose argument may name the binder of the outer layer again: `t/W<t/U>` is `W<U>`.
    [Theory]
    [InlineData("ref{h}/i32")]
    [InlineData("t/ref{h}/i32")]
    public void AnOwnerLayerIsOffAtEveryPositionOfACopiedType(string argument)
    {
        var header = Keeper + "struct Wrap<T, O>\n    Self is Copy when T is Keeper<O>\n    public let n: i32\n" + ReadPr + "t/Option<Wrap<" + Pr + ", " + argument + ">>) -> i32\n    t is owner\n";
        const string Copied = "    let c = p@follow\n    return 1\n";
        OriginRelationDiagnosticTest.AssertRecords(argument, header + Longer + Copied, string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords(argument, header + Copied, "UnprovenOriginRelation_Kd p@follow", null);
    }

    // SPEC 8.2.3, 8.6.1 (Q-1759; PLAN G2507): a projection reads the target of an owner layer too, with the loan that its item keeps; an associated Type written with such a layer stays as written.
    [Theory]
    [InlineData("r@follow", "ComparisonLoanConflict_Kd a = 5")]
    [InlineData("1", "")]
    public void AProjectionReadsTheTargetOfAnOwnerLayer(string result, string records)
    {
        var program = "contract Holder\n    associate Item\n    func item(self: ref/Self) -> Self.Item\nstruct Box {origin a}\n    Self is Holder\n    associate Item is ref{a}/i32\n" +
            "    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func item(self: ref/Self) -> ref{a}/i32 => self.v\n" +
            "contract HasItem\n    associate Item\nstruct Lt<t/Z>\n    t is owner\n    Self is HasItem\n    associate Item is t/i32\n    public let y: t/Z\n    public init(y: t/Z) => self.y = y@move\n" +
            "func ask<T is Holder>(x: ref/T) -> T.(Holder).Item\n    return x.item()\n" +
            "func body<t/Z>(k: t/Z) -> i32\n    t is owner\n    var a: i32 = 2\n    let v = a@ref\n    let f = Box.init(v)@t\n    let r: ref/i32 = ask(f@ref)\n" +
            $"    a = 5\n    return {result}\n";
        OriginRelationDiagnosticTest.AssertRecords(result, program, records, null);
    }

    // SPEC 8.2.3, 15.3.6 (Q-1759 with Q-1720): what a use leaves to its body for a Contract's argument is read from the conformance of the target of an owner layer.
    [Theory]
    [InlineData("    let e: Option<ref/i32> = .None\n", "")]
    [InlineData("    let a: i32 = 1\n    let e: Option<ref/i32> = .Some(a@ref)\n", "UnprovenConstraint_Kd g(e, S.init()@t)")]
    public void AContractArgumentIsLeftToTheBodyThroughAnOwnerLayer(string e, string records)
    {
        var program = "contract Holds<X>\nstruct S\n    Self is Holds<ref{static}/i32>\n    public init() => ()\nfunc g<F is Holds<ref{a0}/i32>> {origin a0} (v: Option<ref{a0}/i32>, f: F) -> i32\n    return 0\n" +
            $"func h<t/Z>(k: t/Z) -> i32\n    t is owner\n{e}    return g(e, S.init()@t)\n";
        OriginRelationDiagnosticTest.AssertRecords(records, program, records, null);
    }

    [Fact]
    public void AnOriginalOwnerPairUsesItsTargetsContractPremise()
        => OriginRelationDiagnosticTest.AssertRecords("t/Z", K + G + "func f<t/Z>(x: ref/t/Z) -> i32\n    t is owner\n    Z is K\n    return g(x)\n", string.Empty, null);

    // SPEC 8.6.3, 15.3.7, 15.6.1 (PLAN G2485): a conformance proves the Types that its implementation's own where clause names, which the
    // implementation's body assumes: from the Type's clauses, the conformance's `when` and the requirement's Constraints. Fail-before on
    // edf248bef: the rows that prove nothing were accepted, and a native lent past its storage.
    [Theory]
    [InlineData("T is Lend, K is Kid<T>", "    Self is G\n", false)]
    [InlineData("T is Lend, K", "    Self is G when K is Kid<T>\n", false)]
    [InlineData("T is Lend and Owned, K is Kid<T>", "    Self is G\n", true)]
    [InlineData("T is Lend, K is Kid<T>", "    Self is G when T is Owned\n", true)]
    public void AConformanceProvesTheTypesItsImplementationsWhereClauseNames(string slots, string clauses, bool valid)
        => Assert.Equal(valid ? string.Empty : "IncompatibleContractImplementation_Kd Self is G", MirBorrowsTest.Records(
            Lent + "contract G\n    func first(self: ref/Self) -> ref{static}/i32\n" +
            $"struct S<{slots}>\n{clauses}    public var t: T\n    public var k: Option<K>\n    public init(t: T)\n        self.t = t@move\n        self.k = .None\n" +
            "    public func first(self: ref/Self) -> ref{static}/i32\n        K is Mark<ref{static}/T>\n        return self.t.lend(.None)\npublic func main() => ()\n"));

    // The same for a requirement's own Type parameters: its Constraints alone prove them.
    [Theory]
    [InlineData("K is Kid<T>", "IncompatibleContractImplementation_Kd Self is G")]
    [InlineData("K is Mark<ref{static}/T>", "")]
    public void ARequirementsConstraintsProveTheTypesItsImplementationNames(string constraint, string records)
        => Assert.Equal(records, MirBorrowsTest.Records(
            Lent + $"contract G\n    func first<{constraint}, T is Lend>(self: ref/Self, k: K, t: ref/T) -> ref{{static}}/i32\n" +
            "struct I0\n    Self is G\n    public init() => ()\n    public func first<K is Mark<ref{static}/T>, T is Lend>(self: ref/Self, k: K, t: ref/T) -> ref{static}/i32\n" +
            "        return t.lend(.None)\npublic func main() => ()\n"));

    // SPEC 8.6.1, 8.6.3, 8.8.3 (PLAN G3021): what the verification of a conformance proves of its implementations by another conformance's evidence is
    // a condition of the conformance, which each use owes: S is Ks needs `a outlives static`, and the verification of Wr proves `T is Ks` by it.
    [Theory]
    [InlineData("a function's clause", "struct Wr<T> {origin i}\n    Self is Gt when T is S{i}\n" + Wt + Gk1)]
    [InlineData("the block that holds the function", "contract Ch: Gt\nstruct Wr<T> {origin i}\n    Self is Gt when T is Ks\n        public func get(self: ref/Self) -> i32 => 0\n    Self is Ch when T is S{i}\n" + Wt)]
    [InlineData("the block that holds a computed Property", "contract Gp\n    property g: i32 has get\ncontract Cp: Gp\nstruct Wr<T> {origin i}\n    Self is Gp when T is Ks\n        public computed g: i32\n            get() => 0\n    Self is Cp when T is S{i}\n" + Wt, "Gp")]
    [InlineData("an enum", "enum Wr<T> {origin i}\n    Self is Gt when T is S{i}\n    Has(T, Option<ref{i}/i32>)\n" + Gk1)]
    [InlineData("a base's conformance", "open struct Bs<T> {origin i}\n    Self is Gt when T is S{i}\n" + Wt + Gk1 + "struct Wr<T> {origin i}: Bs<T>{i}\n")]
    public void AConformanceOwesWhatItsImplementationsUseAsEvidence(string form, string declarations, string contract = "Gt")
    {
        foreach (var given in new[] { false, true })
        {
            var source = Ks + declarations + $"func need<V is {contract}>(v: ref/V) -> i32\n    return 0\n" +
                $"func use {{origin p}} (w: ref/Wr<S{{p}}>{{p}}, x: ref{{p}}/i32) -> i32\n{(given ? "    p outlives static\n" : string.Empty)}    return need(w)\n";
            OriginRelationDiagnosticTest.AssertRecords(form, source, given ? string.Empty : "UnprovenOriginRelation_Kd need(w)", null);
        }
    }

    // SPEC 8.6.1: "A condition on an Origin that a requirement itself introduces is not published: the requirement's premises must prove it", 8.6.3: of
    // a clause of the implementation and of the block that holds it alike, whatever names the Origin: S{c} is Ks needs `c outlives static`, Tb<B>{d}
    // needs `OwnedOrigins(B) outlives d`.
    [Theory]
    [InlineData("a clause", Run + "S{z}>(self: ref/Self, u: ref/U, z: ref/i32) -> i32\n~struct R\n    Self is Run\n" + Runs, "        z outlives static\n")]
    [InlineData("another conformance's block", "contract Run<A>\n    func run(self: ref/Self, a: ref/A, z: ref/i32) -> i32\n        A is S{z}\n~contract Ot\nstruct R<T>\n    Self is Ot when T is Ks\n        public func run(self: ref/Self, a: ref/T, z: ref/i32) -> i32 => 0\n    Self is Run<T>\n    public let n: Option<T>\n", "        z outlives static\n")]
    [InlineData("two of the call's", Tb + "contract Run<A>\n    func run {origin c, origin d} (self: ref/Self, a: ref/A, z: (ref{c}/i32, ref{d}/i32)) -> i32\n        A is Tb<ref{c}/i32>{d}\n~contract Ot\nstruct R<T>\n    Self is Run<T>\n    Self is Ot when T is Ks\n        public func run(self: ref/Self, a: ref/T, z: (ref/i32, ref/i32)) -> i32 => 0\n    public let n: Option<T>\n", "        c outlives d\n")]
    [InlineData("a Type parameter's", "struct Tw<X>\n    Self is Ks\n    public let x: X\n    public func mk(self: ref/Self) -> Option<ref{static}/X> => .None\ncontract Run\n    func run<U is Tw<V>, V~>(self: ref/Self, u: ref/U, v: Option<V>) -> i32\nstruct R\n    Self is Run\n    public func run<U is Ks, V>(self: ref/Self, u: ref/U, v: Option<V>) -> i32\n        return 0\n", " is Owned")]
    [InlineData("what an ancestor's reference needs of a Type parameter", "contract Mark<E>\ncontract Kid<E> : Mark<ref{static}/E>\nstruct Kk<T>\n    Self is Kid<T>\n    public let n: Option<T>\ncontract Hj\n    associate J\ncontract Run\n    func run<X~, U is Kk<X>>(self: ref/Self, x: ref/X, u: ref/U) -> i32\nstruct R\n    Self is Run\n    public func run<X, U is Kk<X> and Kid<X>>(self: ref/Self, x: ref/X, u: ref/U) -> i32\n        return 0\n", " is Owned")]
    [InlineData("what it needs of a projection", "contract Mark<E>\ncontract Kid<E> : Mark<ref{static}/E>\nstruct Kk<T>\n    Self is Kid<T>\n    public let n: Option<T>\ncontract Hj\n    associate J\ncontract Run\n    func run<X is Hj, U is Kk<X.J>>(self: ref/Self, x: ref/X, u: ref/U) -> i32\n~struct R\n    Self is Run\n    public func run<X is Hj, U is Kk<X.J> and Kid<X.J>>(self: ref/Self, x: ref/X, u: ref/U) -> i32\n        return 0\n", "        X.J is Owned\n")]
    public void ARequirementProvesWhatItsImplementationUsesAsEvidenceOverAnyOtherOrigin(string form, string declarations, string clause)
    {
        foreach (var given in new[] { string.Empty, clause })
        {
            var source = Ks + declarations.Replace("~", given, StringComparison.Ordinal);
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "IncompatibleContractImplementation_Kd Self is Run" + (declarations.Contains("Run<T>", StringComparison.Ordinal) ? "<T>" : string.Empty), null);
        }
    }

    // SPEC 8.3.3, 8.6.1, 8.9.2 (PLAN G3021; DECISIONS Q89): a conformance is no evidence for itself, not at other Origins nor at a taller Type, and conformances that rest on
    // each other free no path of each other, whatever the order of the declarations. A way that leads back is owed as each other is (`both`: the use owes
    // `q outlives p` too, which Rn's own way at swapped Origins brings, or Ro's).
    [Theory]
    [InlineData("a family's clause", "contract Rf\n    associate El{origin e} is Mark\nstruct Rn<T> {origin a, origin b}\n    Self is Rf\n    associate Rf.El{_} is Wq<Rn<T>{a: a, b: b}, S{a: a, b: b}>\n" + Vs, "Rf")]
    [InlineData("a binding's formation", Kf + "struct Rn<T> {origin a, origin b}\n    Self is Kf\n    associate Kf.E is Hold<Wq<Rn<Rn<T>{a: a, b: b}>{a: a, b: b}, S{a: a, b: b}>>\n" + Vs, "Kf")]
    [InlineData("an implementation's Constraint", Rn + "Wq<Rn<T>{a: a, b: b}, S{a: a, b: b}>\n" + Vs + Rv)]
    [InlineData("at other Origins", Rn + "Wq<Rn<T>{a: b, b: a}, S{a: a, b: b}>\n" + Vs + Rv, "Run", true)]
    [InlineData("two conformances", Rn + Wo + Vs + Rv + Ro)]
    [InlineData("two, the other first", Ro + Rn + Wo + Vs + Rv)]
    [InlineData("three conformances", Rn + Wo + Vs + Rv + Rur + "struct Ro<T> {origin a, origin b}\n    Self is Rum\n    associate Rum.E is Wy<Rt<T>{a: a, b: b}, S{a: a, b: b}>\n" + Vs + Rv + "struct Rt<T> {origin a, origin b}\n    Self is Rur\n    associate Rur.E is Wq<Rn<T>{a: a, b: b}, S{a: a, b: b}>\n" + Vs + Rv)]
    [InlineData("two, the other by its own condition too", Rn + Wo + Vs + Rv + "struct Wz<X, Y>\n    Self is MB when X is Run, Y is K\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Ro<T> {origin a, origin b}\n    Self is Rum\n    associate Rum.E is Wz<Rn<T>{a: a, b: b}, S{a: b, b: a}>\n" + Xy + Rv, "Run", true)]
    [InlineData("two, the other at swapped Origins", Rn + Wo + Vs + Rv + "struct Wx<X>\n    Self is MB when X is Run\n    public let x: Option<X>\nstruct Ro<T> {origin a, origin b}\n    Self is Rum\n    associate Rum.E is Wx<Rn<T>{a: b, b: a}>\n" + Xy + Rv, "Run", true)]
    [InlineData("an ancestor's by its child's", "contract Chi: Run\n    associate F\nstruct Wc<X, Y>\n    Self is MA when Y is K\n    Self is MB when X is Chi\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Rn<T> {origin a, origin b}\n    Self is Chi\n    associate Chi.F is i32\n    associate Run.E is Wc<Rn<T>{a: a, b: b}, S{a: a, b: b}>\n" + Vs + Rv)]
    [InlineData("a circle within", Kf + "contract Kz\n    associate E\nstruct Wz<X, Y, Z>\n    Self is MA when X is Kz\n    Self is MB when Y is Kf, Z is K\n    public let x: Option<X>\n    public let y: Option<Y>\n    public let z: Option<Z>\n" + Rf + "struct Rz<T> {origin a, origin b}\n    Self is Kz\n    associate Kz.E is Fm<T>{a: a, b: b}\n" + Vs + "struct Fm<T> {origin a, origin b}\n    public let h: Option<Hold<Wz<Rz<T>{a: a, b: b}, Rn<T>{a: a, b: b}, S{a: a, b: b}>>>\n" + Vs, "Kf")]
    [InlineData("a conformance and a formation", Kf + Rf + Fm, "Kf")]
    [InlineData("a formation and a conformance", Kf + Fm + Rf, "Kf")]
    public void ConformancesThatRestOnEachOtherFreeNone(string form, string declarations, string contract = "Run", bool both = false)
    {
        foreach (var given in new[] { false, true })
        {
            var source = S + Wq.Replace("X is Run", $"X is {contract}", StringComparison.Ordinal) + declarations +
                $"func need<V is {contract}>(v: ref/V) -> i32\n    return 0\nfunc use {{origin p, origin q}} (s: ref/Rn<i32>{{a: p, b: q}}, x: ref{{p}}/i32, y: ref{{q}}/i32) -> i32\n{(given ? "    p outlives q\n" + (both ? "    q outlives p\n" : string.Empty) : string.Empty)}    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords(form, source, given ? string.Empty : "UnprovenOriginRelation_Kd need(s)" + (both ? "; UnprovenOriginRelation_Kd need(s)" : string.Empty), null);
        }
    }

    // SPEC 8.3.3, 8.6.1, 8.9.2 (PLAN G3021): a path that owes nothing at the complete Type that is used frees the others, though another path of its
    // conformance, or the same at another Type, rests on what is verified (`free`); one that rests on it frees nothing (`bound`). A circle's own
    // condition, once it stands, frees what is outside it where its Origins meet it.
    [Theory]
    [InlineData("one Type's two paths", "struct Ro<T> {origin a}\n    Self is Cx when T is Lf\n        associate E is T\n    Self is Cy when T is Wr2<Ro<~>{a}, S{a}>\n        associate E is T\n    public let t: Option<T>\n" + Ua, "Leaf", "i32", "Ro<Wr2<Ro<~>{p}, S{p}>>", "Rum")]
    [InlineData("another Type's two paths", "struct Rn<T> {origin a}\n    Self is Run\n    associate Run.E is Wr2<Ro<~>{a}, S{a}>\n" + Ua + "struct Ro<T> {origin a}\n    Self is Cx when T is Mark\n        associate E is T\n    Self is Cy when T is Wq<Rn<i32>{a}, S{a}>\n        associate E is T\n    public let t: Option<T>\n" + Ua, "Leaf", "Wq<Rn<i32>{a}, S{a}>", "Rn<i32>")]
    [InlineData("a clause's two paths", "contract Rk: Run\n    associate F is Mark\nstruct Wk<X, Y>\n    Self is MA when Y is Ks\n    Self is MB when X is ~\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Rn<T> {origin a}\n    Self is Rk\n    associate Run.E is Leaf\n    associate Rk.F is Wk<Rn<T>{a}, S{a}>\n" + Ua, "Run", "Rk", "Rn<i32>", "Rk")]
    [InlineData("a reader of a circle", "struct Rn<T> {origin a}\n    Self is Run\n    associate Run.E is Wr2<Ro<T>{~}, S{a}>\n" + Ua + "struct Ro<T> {origin a}\n    Self is Rum\n    associate Rum.E is Wr2<Ro<T>{a}, S{a}>\n" + Ua, "static", "a", "Rn<i32>")]
    public void APathThatOwesNothingWhereItIsUsedFreesTheOthers(string form, string declarations, string free, string bound, string type, string contract = "Run")
    {
        foreach (var (part, given) in new[] { (free, string.Empty), (bound, string.Empty), (bound, "    p outlives static\n") })
        {
            var source = Ks + Wq.Replace("Y is K\n", "Y is Ks\n", StringComparison.Ordinal) + "contract Cx: Rum\ncontract Cy: Rum\ncontract Lf: Mark\nstruct Leaf\n    Self is Lf\n    public let n: i32\n" + declarations.Replace("~", part, StringComparison.Ordinal) +
                $"func need<V is {contract}>(v: ref/V) -> i32\n    return 0\nfunc use {{origin p}} (s: ref/{type.Replace("~", part, StringComparison.Ordinal)}{{p}}, x: ref{{p}}/i32) -> i32\n{given}    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {part} {given}", source, part == bound && given.Length == 0 ? "UnprovenOriginRelation_Kd need(s)" : string.Empty, null);
        }
    }

    // SPEC 8.3.3, 8.6.1, 8.9.2 (PLAN G3021; DECISIONS Q89): Rr's requirement needs `c outlives static` or that Ry is Rum, Ry's that or that Rr is Run: conditions on an
    // Origin of the call, which each requirement proves. Neither frees the other, also where Ry's states it: its other way leads back to Rr. So each
    // requirement that does not state it fails, and the conformance of one that does rests on the other's (SPEC 23.1.2). The order of the two structs decides nothing.
    [Theory]
    [InlineData("", "")]
    [InlineData("", "        z outlives static\n")]
    [InlineData("        z outlives static\n", "")]
    [InlineData("        z outlives static\n", "        z outlives static\n")]
    public void ARequirementIsReadInNoOrderOfTheConformances(string run, string rum)
    {
        static string Choice(string name, string contract) => $"struct {name}<X, Y>\n    Self is MA when Y is Ks\n    Self is MB when X is {contract}\n    public let x: Option<X>\n    public let y: Option<Y>\n";
        static string Requirement(string name, string use, string given) => $"contract {name}\n    func run<U is {use}>(self: ref/Self, u: ref/U, z: ref/i32) -> i32\n{given}";
        static string Struct(string name, string contract) => $"struct {name}\n    Self is {contract}\n    public let n: i32\n    public func run<U is Mark>(self: ref/Self, u: ref/U, z: ref/i32) -> i32\n        return 0\n";
        var head = Ks + "contract Mark\ncontract MA: Mark\ncontract MB: Mark\n" + Requirement("Run", "Wq<Ry, S{z}>", run) + Requirement("Rum", "Wy<Rr, S{z}>", rum) + Choice("Wq", "Rum") + Choice("Wy", "Run");
        var (rr, ry) = (Struct("Rr", "Run"), Struct("Ry", "Rum"));
        var records = string.Join("; ", new[] { (Name: "Rum", Given: rum), (Name: "Run", Given: run) }.Where(static x => x.Given.Length == 0).Select(static x => "IncompatibleContractImplementation_Kd Self is " + x.Name));
        OriginRelationDiagnosticTest.AssertRecords($"{run} {rum}", head + rr + ry, records, null);
        OriginRelationDiagnosticTest.AssertRecords($"{run} {rum}, Ry first", head + ry + rr, records, null);
    }

    // SPEC 8.6.3, 15.6.5 (PLAN G3021, G2957): a condition that an implementation uses is read in the comparison with its requirement, whose own pair t/
    // is not the Type's s/: y's layer gives `c outlives d` where t is a borrow, which proves what Qs<t/V> needs there and nothing of what Qs<s/T> does.
    [Theory]
    [InlineData("A", "t{d}/ref{c}/i32", "", false)]
    [InlineData("A", "t{d}/ref{c}/i32", "        c outlives d\n", true)]
    [InlineData("t/V", "t{d}/ref{c}/i32", "", true)]
    [InlineData("t/V", "i32", "", false)]
    public void ARequirementsPairIsNotTheConformingTypes(string pair, string layer, string given, bool proven)
    {
        string Signature(string use) => $"func run<U is {use}, t/V> {{origin c, origin d}} (self: ref/Self, u: ref/U, v: Option<t/V>, y: {layer}, z: (ref{{c}}/i32, ref{{d}}/i32), w: (ref{{c}}/i32, ref{{d}}/i32)) -> i32\n        t is owner or ref\n";
        var source = "contract Kn\n    associate N\nstruct Qs<s/T> {origin a, origin b}\n    Self is Kn\n    associate Kn.N is Option<ref{b}/s{a}/i32>\n    public let t: Option<s/T>\n" +
            "    public let v: ref{a}/i32\n    public let w: ref{b}/i32\ncontract Run<A>\n" +
            "    " + Signature("Qs<" + pair + ">{a: c, b: d}") + given +
            $"struct R<s/T>\n    s is owner or ref\n    Self is Run<s/T>\n    public let n: Option<s/T>\n    public {Signature("Kn")}        return 0\n";
        OriginRelationDiagnosticTest.AssertRecords($"{pair} {layer} {given}", source, proven ? string.Empty : "IncompatibleContractImplementation_Kd Self is Run<s/T>", null);
    }

    // The same of a condition of the conformance, which each use owes in the numbers of the Type's own pairs: R<i32> owes `p outlives static`, which the
    // requirement's t/ needs where it is a borrow, though its own s/ is an owner there.
    [Theory]
    [InlineData("", false)]
    [InlineData("    x outlives static\n", true)]
    public void AConditionOfARequirementsPairIsOwedAtEachUse(string given, bool proven)
    {
        const string Generic = "func run<U is ", Inputs = ", t/V>(self: ref/Self, u: ref/U, v: Option<t/V>) -> i32\n        t is owner or ref\n";
        const string Source = "contract Kn\n    associate N\nstruct Qy<s/T, X>\n    s is owner or ref\n    Self is Kn\n    associate Kn.N is Option<s{static}/X>\n    public let t: Option<s/T>\n    public let x: Option<X>\n" +
            $"contract Run\n    {Generic}Qy<t/V, Self>{Inputs}struct R<s/T> {{origin a}}\n    Self is Run\n    public let n: Option<s/T>\n    public let q: ref{{a}}/i32\n    public {Generic}Kn{Inputs}        return 0\n" +
            "struct Hold<D is Run>\n    public let d: Option<D>\nfunc use(x: ref/i32) -> i32\n";
        OriginRelationDiagnosticTest.AssertRecords(given, $"{Source}{given}    let h: Option<Hold<R<i32>{{x}}>> = .None\n    return 0\n", proven ? string.Empty : "UnprovenOriginRelation_Kd Option<Hold<R<i32>{x}>>", null);
    }

    // The owner case of a pair is numbered the same way (3.5.2; PLAN G2957): the requirement's Qo<w/W, Self> needs the Copy of `P<Self>`'s holder where w is an
    // owner, so R<s, r> owes `p outlives static` where the binder that it gives for w is one, whatever the other is, and nothing where that is a borrow.
    [Theory]
    [InlineData("w/W", "i32, ref{static}/i32", false)]
    [InlineData("w/W", "ref{static}/i32, i32", true)]
    [InlineData("x/Y", "i32, ref{static}/i32", true)]
    [InlineData("x/Y", "ref{static}/i32, i32", false)]
    [InlineData("t/V", "ref{static}/i32, ref{static}/i32", false)]
    public void AConditionOfAnOwnerCaseIsOwedInTheCaseOfTheTypesOwnPair(string pair, string arguments, bool proven)
    {
        const string Generic = "func run<U is ", Inputs = ", t/V>(self: ref/Self, u: ref/U, v: Option<t/V>) -> i32\n        t is owner or ref\n";
        var source = CopyOwners + "struct Qo<s/T, X> {origin c}\n    s is owner or ref\n    Self is Kn\n    associate Kn.N is Option<Wc<s{c}/Q<P<X>{static}>>>\n    public let t: Option<s/T>\n    public let x: Option<X>\n    public let e: ref{c}/i32\n" +
            $"contract Run<w/W, x/Y>\n    {Generic}Qo<{pair}, Self>{{self}}{Inputs}        w is owner or ref\n        x is owner or ref\n" +
            $"struct R<s/T, r/M> {{origin a}}\n    s is owner or ref\n    r is owner or ref\n    Self is Run<s/T, r/M>\n    public let n: Option<s/T>\n    public let o: Option<r/M>\n    public let q: ref{{a}}/i32\n    public {Generic}Kn{Inputs}        return 0\n" +
            $"struct Hold<D is Run<X, Y>, X, Y>\n    public let d: Option<D>\nfunc use(x: ref/i32) -> i32\n    let h: Option<Hold<R<{arguments}>{{x}}, {arguments}>> = .None\n    return 0\n";
        OriginRelationDiagnosticTest.AssertRecords($"{pair}, {arguments}", source, proven ? string.Empty : $"UnprovenOriginRelation_Kd Option<Hold<R<{arguments}>{{x}}, {arguments}>>", null);
    }

    // SPEC 8.3.3, 15.3.5 (PLAN G3021): `TB<.., S{a}> is Pb` rests on `TA<..> is Pa` and that on it. What the walk of one of them left out for
    // the other is read anew once that walk ends, so the order of two clauses decides nothing: Fm needs both Origins to outlive `static` where Y
    // is S, and neither where Y is Fr, which frees the first path of TA.
    [Theory]
    [InlineData("X is Pc, Y is Pb")]
    [InlineData("Y is Pb, X is Pc")]
    public void TheOrderOfTwoClausesDecidesNothing(string slots)
    {
        foreach (var (y, given, records) in new[] { ("S{b}", "    x outlives static\n", "UnprovenOriginRelation_Kd Option<Fm{a: x, b: y}>"), ("S{b}", "    x outlives static\n    y outlives static\n", string.Empty), ("Fr", string.Empty, string.Empty) })
        {
            var (c, b) = ($"TC<TA<Sx<{y}>{{a}}, {y}>, i32>", $"TB<TA<Sx<{y}>{{a}}, {y}>, S{{a}}>");
            var source = Ks + "struct Fr\n    Self is Ks\n    public let n: i32\n    public func mk(self: ref/Self) -> i32 => 0\ncontract Src\n    associate F\n" + string.Concat(new[] { "Pa", "Pb", "Pc" }.Select(static x => $"contract {x}\ncontract {x}1: {x}\ncontract {x}2: {x}\n")) +
                string.Concat(new[] { ("TA", "Pa1 when Y is Ks", "Pa2 when X is Src, X.(Src).F is Pb"), ("TB", "Pb1 when Y is Ks", "Pb2 when X is Pa"), ("TC", "Pc1 when Y is Copy", "Pc2 when X is Pa") }.Select(static x => $"struct {x.Item1}<X, Y>\n    Self is {x.Item2}\n    Self is {x.Item3}\n    public let x: Option<X>\n    public let y: Option<Y>\n")) +
                "struct Sx<Y> {origin a}\n    Self is Src\n    associate Src.F is TB<TA<Sx<Y>{a}, Y>, S{a}>\n    public let y: Option<Y>\n    public let u: Option<ref{a}/i32>\n" +
                $"struct Hold2<{slots}>\n    public let x: Option<X>\n    public let y: Option<Y>\nstruct Fm {{origin a, origin b}}\n    public let h: Option<Hold2<{(slots[0] == 'X' ? $"{c}, {b}" : $"{b}, {c}")}>>\n    public let u: Option<ref{{a}}/i32>\n    public let w: Option<ref{{b}}/i32>\n" +
                $"func use(x: ref/i32, y: ref/i32) -> i32\n{given}    let w: Option<Fm{{a: x, b: y}}> = .None\n    return 0\n";
            OriginRelationDiagnosticTest.AssertRecords($"{slots} {y} {given}", source, records, null);
        }
    }

    // SPEC 8.6.1 "Every use of the conformance as evidence, directly or indirectly": each use owes `p outlives q`, one record at `use` where
    // nothing proves it, and none where the caller states it. `body` begins with its function's further clauses.
    [Theory]
    [InlineData("a bound", S + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("a premise passed on", S + G + "func g1<U is K>(u: ref/U) -> i32\n    return g(u)\n", OnS, "    return g1(s)\n", "g1(s)")] // the generic body owes nothing
    [InlineData("a parent's path", K + "contract J: K\n    func j(self: ref/Self) -> i32\nstruct S {origin a, origin b}\n    Self is J\n" + Fields + Members + "    public func j(self: ref/Self) -> i32 => 0\n" + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("an inherited conformance", K + "open struct B {origin a, origin b}\n    Self is K\n" + Fields + Members + "struct S {origin a, origin b}: B{a: a, b: b}\n    public init(x: ref{a}/i32, y: ref{b}/i32): base(x, y) => ()\n" + G, OnS, "    return g(s)\n", "g(s)")]
    [InlineData("a conditional conformance", S + G + Op + "    Self is K when T is K\n        associate K.Item is i32\n        public func mk(self: ref/Self) -> i32 => 0\n        public func num(self: ref/Self) -> i32 => 0\n", "s: ref/Op<Op<S{a: p, b: q}>>", "    return g(s)\n", "g(s)")] // through two conditions
    [InlineData("a condition of several atoms", S + "contract H\n    func h(self: ref/Self) -> i32\nstruct Op<T, U> {origin o}\n    Self is H when T is K, U is K\n        public func h(self: ref/Self) -> i32 => 0\n    public let v: ref{o}/(Option<T>, Option<U>)\nfunc gh<T is H>(t: ref/T) -> i32\n    return 0\n", "x: ref/i32, y: ref/i32, s: ref/Op<S{a: x, b: y}, S{a: p, b: q}>", "    x outlives y\n    return gh(s)\n", "gh(s)")] // both atoms' evidence publishes
    [InlineData("a conditional member", S + Op + "    public func two(self: ref/Self) -> i32\n        T is K\n        return self.v.num()\n", OnOp, "    return s.two()\n", "s.two()")]
    [InlineData("a conditional Property read", S + "contract H\n    property pr: i32 has get\n" + Op + "    Self is H when T is K\n        public computed pr: i32\n            get() => self.v.num()\n", OnOp, "    return s.pr\n", "s.pr")]
    [InlineData("a conditional Property write", S + "contract H\n    property pr: i32 has get, set\n" + Op + "    Self is H when T is K\n        public computed pr: i32\n            get() => self.v.num()\n            set(value: i32) => ()\n", "s: uniq/Op<S{a: p, b: q}>", "    s.pr = 1\n    return 0\n", "s.pr")]
    [InlineData("a function taken as a value", S + G, OnS, "    let c = g<S{a: p, b: q}>\n    return c(s)\n", "g<S{a: p, b: q}>")] // later calls of the value owe nothing more
    [InlineData("a Callable argument", S + G + "func ap<F is Callable<(ref/X) -> i32>, X>(f: F, x: ref/X) -> i32\n    return f(x)\n", OnS, "    return ap(g, s)\n", "g")]
    [InlineData("a written projection", S, OnS, "    let w: Option<S{a: p, b: q}.(K).Item> = .None\n    return 0\n", "S{a: p, b: q}.(K).Item")]
    [InlineData("a loop", S + "struct Cn\n    Self is Iterator\n    public init() => ()\n    public func next(self: uniq/Self) -> Option<i32> => .None\n" + Op + "    Self is IntoIterable when T is K\n        associate IntoIterable.IteratorType is Cn\n        public func intoIterator(self: Self) -> Cn => Cn.init()\n", "s: Op<S{a: p, b: q}>", "    for e in s@move => ()\n    return 0\n", "for e in s@move => ()")]
    [InlineData("an operator", S + Op + "    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\n", OnOp, "    return s + 1\n", "s + 1")]
    [InlineData("a composed comparison", S + Op + "    Self is Equatable when T is K\n        public func equals(self: ref/Self, other: ref/Self) -> bool => true\n", "s: ref/(Op<S{a: p, b: q}>, i32)", "    let w = s@follow == s@follow\n    return 0\n", "s@follow == s@follow")]
    [InlineData("an index", S + Op + "    Self is Indexable<i32> when T is K\n        public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32\n            return $abort(\"no\")\n", OnOp, "    let w = s[0]\n    return 0\n", "s[0]")]
    [InlineData("an index by a specification that writes a projection", K + "struct S {origin a, origin b}\n    Self is K\n    Self is Indexable<i32>\n    associate Indexable<i32>.Element is Self.(K).Item\n" + Fields + Members + "    public func index(self: ref/Self, key: ref/i32) -> ref{self}/Option<ref{a}/ref{a}/i32> => $abort(\"no\")\n", OnS, "    let w = s[0]@ref\n    return 0\n", "s[0]")] // PLAN G3032: no Type of the implementation's result names the condition
    [InlineData("a formatting write", S + Op + "    Self is Utf8Format when T is K\n        public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => .Ok(())\n", OnOp, "    Console.writeLine(\"\\(s@follow)\")\n    return 0\n", "\"\\(s@follow)\"")]
    [InlineData("a premise that the reference supplies", S + G + "contract Use<E is K>\n    func tag(self: ref/Self) -> i32\nstruct Us {origin a, origin b}\n    Self is Use<S{a: a, b: b}>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public func tag(self: ref/Self) -> i32 => 0\nfunc h<T is Use<E>, E>(t: ref/T, e: ref/E) -> i32\n    return g(e)\n", OnS + ", u: ref/Us{a: p, b: q}", "    return h(u, s)\n", "h(u, s)")] // Use<E> has no associated Type of its own
    [InlineData("a requirement on an associated Type", S + G + "contract E\n    associate Elem is K\n    func el(self: ref/Self) -> ref/Self.Elem\nstruct Hd {origin c, origin d}\n    Self is E\n    associate E.Elem is S{a: c, b: d}\n    public let s: S{a: c, b: d}\n    public func el(self: ref/Self) -> ref/S{a: c, b: d}\n        return self.s@ref\nfunc ge<T is E>(t: ref/T) -> i32\n    return g(t.el())\n", OnS + ", h: ref/Hd{c: p, d: q}", "    return ge(h)\n", "ge(h)")]
    [InlineData("a parent's associated Type that the child fixes to its own", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C: P\n    associate I\n    associate P.V is I\n    func ci(self: ref/Self) -> Self.I\nstruct S {origin a, origin b}\n    Self is C\n" + Fields + "    public func pv(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\nfunc gv<T is P>(t: ref/T) -> i32\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("the same inside a Type", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C: P\n    associate I\n    associate P.V is (I, i32)\n    func ci(self: ref/Self) -> Self.I\nstruct S {origin a, origin b}\n    Self is C\n" + Fields + "    public func pv(self: ref/Self) -> (Option<ref{b}/ref{a}/i32>, i32) => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\nfunc gv<T is P>(t: ref/T) -> i32\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("a specification that writes a projection", "contract P\n    associate V\n    func pv(self: ref/Self) -> Self.V\ncontract C\n    associate I\n    func ci(self: ref/Self) -> Self.I\nstruct S {origin a, origin b}\n    Self is P\n    Self is C\n    associate P.V is Self.(C).I\n" + Fields + "    public func pv(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => $abort(\"no\")\n    public func ci(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\nfunc gv<T is P>(t: ref/T) -> i32\n    return 0\n", OnS, "    return gv(s)\n", "gv(s)")]
    [InlineData("the library's LendingIterator of an Iterator", "struct S {origin a, origin b}\n    Self is Iterator\n" + Fields + "    public func next(self: uniq/Self) -> Option<ref{b}/ref{a}/i32> => .None\nfunc st<I is LendingIterator>(it: uniq/I) -> i32\n    let z = it.next()\n    return 0\n", "s: uniq/S{a: p, b: q}", "    return st(s)\n", "st(s)")]
    [InlineData("a Type that a premise identifies", S + "func gd<U is K>(u: ref/U) -> i32\n    return 0\n", OnS + ", u: ref/U", "    return gd(u)\n", "gd(u)", "<U is S{a: p, b: q}>")]
    [InlineData("a Closure's body", S + G, OnS, "    let c = func [s] () -> i32 => g(s)\n    return c()\n", "g(s)")]
    [InlineData("a written specification", K + "struct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n" + Fields + Members + G, OnS, "    return g(s)\n", "g(s)")] // the conformance's, never S's formation (O-820 (B'))
    [InlineData("a Copy", S + Ky, OnKy, "    let c = s\n    return 0\n", "s")] // SPEC 3.5.2, 8.6.1 (the owner's O-828 (A)): no Contract is named where a value is Copied
    [InlineData("an explicit Copy", S + Ky, OnKy, "    let c = s@copy\n    return 0\n", "s")]
    [InlineData("a Copy out of a borrow", S + Ky, "s: ref/Ky<S{a: p, b: q}>", "    let c = s@follow\n    return 0\n", "s@follow")]
    [InlineData("a Copy of a temporary", S + Ky + "func id<T>(t: T) -> T => t@move\n", OnKy, "    let c = id(s@move)@copy\n    return 0\n", "id(s@move)@copy")]
    [InlineData("a Copy into a capture", S + Ky, OnKy, "    let c = func [s] () -> i32 => 0\n    return 0\n", "func [s] () -> i32 => 0")]
    [InlineData("a Consuming call's Copy", S + Ky, OnKy, "    let c = func [s@move] () -> i32\n        let d = s@move\n        return d.n\n    return c()\n", "c")] // SPEC 7.7.3
    [InlineData("a Closure's Copy", S + Ky, OnKy, "    let c = func [s@move] () -> i32 => 0\n    let d = c\n    return 0\n", "c")]
    [InlineData("a Copy in a Closure's body", S + Ky, OnKy, "    let c = func [s@move] () -> i32\n        let d = s\n        return 0\n    return c()\n", "s")]
    [InlineData("a Tuple's Copy", S + Ky, OnKy, "    let c = (s@move, 1)\n    let d = c\n    return 0\n", "c")]
    [InlineData("a library Type's conditional Copy", S + Ky, "s: Option<Ky<S{a: p, b: q}>>", "    let c = s\n    return 0\n", "s")]
    [InlineData("a fill", S + Ky, OnKy, "    let c = [3 of s@move]\n    return 0\n", "[3 of s@move]")]
    [InlineData("a pair layer's owner case", S + Ky, "s: r/Ky<S{a: p, b: q}>, n: r/U", "    r is value or valueborrow\n    let c = s\n    return 0\n", "s", "<r/U>")]
    [InlineData("a Copy that rests on a Field's", S + Ky + Hd, "s: Hd{a: p, b: q}", "    let c = s\n    return 0\n", "s")]
    [InlineData("a standard getter's Copy", S + Ky + Vw, "s: Sv{a: p, b: q}", "    return get(s@ref)\n", "get(s@ref)")]
    public void EveryUseOfAConformanceOwesItsOriginConditions(string form, string declarations, string inputs, string body, string use, string slots = "")
    {
        foreach (var given in new[] { false, true })
        {
            var head = new StringBuilder(declarations).Append("func k").Append(slots).Append("(p: ref/i32, q: ref/i32, ").Append(inputs).Append(") -> i32\n");
            if (given)
            {
                head.Append("    p outlives q\n");
            }

            OriginRelationDiagnosticTest.AssertRecords(form, head.Append(body).ToString(), given ? string.Empty : $"UnprovenOriginRelation_Kd {use}", null);
        }
    }

    // SPEC 8.6.1, 8.6.2: an heir's conformance publishes the Origin conditions of the evidence of the heir's line about an inherited associated Type (Wrap<Two{a: a, b: b}> is
    // Mark by Two{a: a, b: b} is Maker, which needs `a outlives b`), so each use of the heir owes them and none of the base's; a declared conformance to that Contract takes the
    // line, and a use by the inherited path owes nothing. An identity of two Origins is checked at the line and published by none.
    [Theory]
    [InlineData("Wrap<Two{a: a, b: b}>", "    associate Shelf.Entry is Mark\n", "Old", "", "UnprovenOriginRelation_Kd need(s)")]
    [InlineData("Wrap<Two{a: a, b: b}>", "    associate Shelf.Entry is Mark\n", "Old", "    p outlives q\n", "")]
    [InlineData("Wrap<Two{a: a, b: b}>", "    associate Shelf.Entry is Mark\n", "Books", "", "")]
    [InlineData("Wrap<Two{a: a, b: b}>", "    Self is Shelf\n    associate Shelf.Entry is Wrap<Two{a: a, b: b}> and Mark\n", "Old", "", "")]
    [InlineData("ref{a}/string", "    associate Shelf.Entry is ref{a}/string\n", "Old", "", "")]
    [InlineData("ref{a}/string", "    associate Shelf.Entry is ref{b}/string\n", "Old", "", "UnprovenConstraint_Kd Shelf.Entry is ref{b}/string")]
    public void AUseOfAnHeirOwesWhatTheHeirsLineNeeds(string entry, string lines, string used, string given, string records)
    {
        const string Views = "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n";
        const string Maker = "contract Maker\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct Two {origin a, origin b}\n    Self is Maker\n" + Views + "    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n" +
            "contract Mark\nstruct Wrap<Y>\n    Self is Mark when Y is Maker\n    public let y: Option<Y>\n";
        var source = Maker + $"contract Shelf\n    associate Entry\nopen struct Books {{origin a, origin b}}\n    Self is Shelf\n    associate Shelf.Entry is {entry}\n{Views}    public init()\n        self.x = .None\n        self.y = .None\n" +
            $"struct Old {{origin a, origin b}}: Books{{a: a, b: b}}\n{lines}    public init(): base() => ()\nfunc need<D is Shelf>(d: ref/D) -> i32\n    return 0\nfunc use(p: ref/i32, q: ref/i32, s: ref/{used}{{a: p, b: q}}) -> i32\n{given}    return need(s)\n";
        OriginRelationDiagnosticTest.AssertRecords($"{used} {lines} {given}", source, records, null);
    }

    // SPEC 8.8.2, 8.9.2, 15.2.3 (PLAN G2794): p's Type is a region of the body until its last use, so where the use stands `T is Owned` is Unknown, and the Final
    // check proves it. The use owes what the path leaves all the same: `q outlives static`.
    [Theory]
    [InlineData("a bound", "", "    let w = QQ.init(p, x)\n    return up(w@ref)\n", "up(w@ref)")]
    [InlineData("a local borrow", "", "    let w = QQ.init(p, x)\n    let i = w@ref\n    return up(i)\n", "up(i)")]
    [InlineData("a formation", "struct Bo<S is Kz>\n    public let s: S\n    public init(s: S) => self.s = s@move\n    public func esc(self: ref/Self) -> ref{static}/i32 => self.s.mk()\n", "    let b = Bo.init(QQ.init(p, x))\n    return b.esc()\n", "Bo.init(QQ.init(p, x))")]
    [InlineData("a formation, by a getter", "struct Bo<S is Kz>\n    public let s: S\n    public init(s: S) => self.s = s@move\n    public computed esc: ref{static}/i32\n        get() => self.s.mk()\n", "    let b = Bo.init(QQ.init(p, x))\n    return b.esc\n", "Bo.init(QQ.init(p, x))")]
    [InlineData("a conditional member", "contract Any\nstruct QM<S>\n    Self is Any when S is Kz\n        public func esc(self: ref/Self) -> ref{static}/i32 => self.s.mk()\n    public let s: S\n    public init(s: S) => self.s = s@move\n", "    let b = QM.init(QQ.init(p, x))\n    return b.esc()\n", "b.esc()")]
    [InlineData("a condition of a condition", "struct Tw<S>\n    Self is Kz when S is Kz\n        associate Kz.W is i32\n        public func mk(self: ref/Self) -> ref{static}/i32 => self.s.mk()\n    public let s: S\n    public init(s: S) => self.s = s@move\n", "    let b = Tw.init(QQ.init(p, x))\n    return up(b@ref)\n", "up(b@ref)")]
    [InlineData("a Closure's body", "", "    let w = QQ.init(p, x)\n    let c = func [w@move] () -> ref{static}/i32 => up(w@ref)\n    return c()\n", "up(w@ref)")]
    [InlineData("a formatting write", "struct Fo<S>\n    Self is Utf8Format when S is Kz\n        public func format(self: ref/Self, writer: uniq/Utf8Writer) -> Result<(), BufferFull> => .Ok(())\n    public let s: S\n    public init(s: S) => self.s = s@move\n", "    let b = Fo.init(QQ.init(p, x))\n    Console.writeLine(\"\\(b)\")\n    return $abort(\"no\")\n", "\"\\(b)\"")]
    public void AUseWhosePathIsDecidedLaterOwesWhatThePathLeaves(string form, string declarations, string body, string use)
    {
        foreach (var (layer, records) in new[] { ("ref", $"UnprovenOriginRelation_Kd {use}"), ("ref{static}", string.Empty) })
        {
            OriginRelationDiagnosticTest.AssertRecords($"{form}, {layer}", $"{Late}{declarations}func go(x: {layer}/i32) -> ref{{static}}/i32\n{Open}{body}", records, null);
        }
    }

    // A use that the Final check refuses has no path, so it owes nothing of the open one: one record.
    [Theory]
    [InlineData("a body without the premise", "func go<T>(p: Option<T>, x: ref/i32) -> ref{static}/i32\n    let w = QQ.init(p@move, x)\n    return up(w@ref)\n", "UnprovenConstraint_Kd up(w@ref)")]
    [InlineData("an Origin that is not static", "func go(x: ref/i32, y: ref/i32) -> ref{static}/i32\n    let o: Option<ref{y}/i32> = .Some(y)\n    var p = o\n    let w = QQ.init(p, x)\n    return up(w@ref)\n", "UnprovenConstraint_Kd up(w@ref)")]
    [InlineData("a local value's", "func go(x: ref/i32) -> ref{static}/i32\n    let n = 1\n    var p: Option<ref/i32> = .None\n    p = .Some(n@ref)\n    let w = QQ.init(p, x)\n    return up(w@ref)\n", "UnprovenConstraint_Kd up(w@ref)")]
    [InlineData("a part of a written Type", "struct Bo<S is Kz>\n    public let s: Option<S>\nfunc go(x: ref/i32) -> i32\n    let w: Option<Bo<QQ<ref/i32>{x}>> = .None\n    return 0\n", "UnprovenConstraint_Kd Bo<QQ<ref/i32>{x}>")]
    public void AUseThatIsRefusedOwesNothingOfAnOpenPath(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, Late + body, records, null);

    // SPEC 8.9.2 (PLAN G2658): the open paths with one open condition are available together, and with them each that is proven where the use stands: nothing is owed where one is
    // free, else the union. Op<T, X, Y> is PA by CA and by CB, and `X is K` needs `a outlives b`, `Y is K` `c outlives d`.
    [Theory]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "a, b", "", "UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "a, b", "xa outlives xb", "")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "c, d", "", "UnprovenOriginRelation_Kd need(z@ref); UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "c, d", "xa outlives xb", "")]
    [InlineData("T is Owned, X is K", "T is Owned, Y is K", "c, d", "xa outlives xb; xc outlives xd", "")]
    [InlineData("X is K", "T is Owned, Y is K", "c, d", "", "UnprovenOriginRelation_Kd need(z@ref); UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("X is K", "T is Owned, Y is K", "c, d", "xa outlives xb", "")]
    public void OpenPathsAreOwedWhereTheyLeaveTheSame(string first, string second, string origins, string given, string records)
    {
        var y = origins.Split(", ");
        foreach (var (ca, cb) in new[] { (first, second), (second, first) })
        {
            var source = "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n" + Fields + $"contract PA\ncontract CA: PA\ncontract CB: PA\nstruct Op<T, X, Y>\n    Self is CA when {ca}\n    Self is CB when {cb}\n" +
                "    public let t: Option<T>\n    public let x: X\n    public let y: Y\n    public init(t: Option<T>, x: X, y: Y)\n        self.t = t@move\n        self.x = x@move\n        self.y = y@move\nfunc need<D is PA>(d: ref/D) -> i32\n    return 0\n" +
                "func go(xa: ref/i32, xb: ref/i32, xc: ref/i32, xd: ref/i32) -> i32\n" + string.Concat(given.Split("; ", StringSplitOptions.RemoveEmptyEntries).Select(static x => $"    {x}\n")) +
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
    [InlineData("T is Owned", "U is Owned, Y is K", "xa", "static", "UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("T is Owned", "U is Owned, Y is K", "static", "xa", "")]
    [InlineData("T is Owned", "U is Owned, Y is K", "xa", "xa", "UnprovenConstraint_Kd need(z@ref)")]
    [InlineData("T is Owned", "X is K", "static", "static", "")]
    [InlineData("T is Owned", "X is K", "xa", "static", "UnprovenOriginRelation_Kd need(z@ref)")]
    public void AFreePathThatHoldsWhereTheRegionsCloseFreesTheUse(string first, string second, string t, string u, string records)
    {
        string[] clauses = [$"    Self is A<V> when {first}\n", $"    Self is B<W> when {second}\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n" + Fields + $"contract P<E>\ncontract A<E>: P<E>\ncontract B<E>: P<E>\nstruct Op<T, U, X, Y, V, W>\n{paths}" +
                "    public let t: Option<T>\n    public let u: Option<U>\n    public let x: X\n    public let y: Y\n    public let v: Option<V>\n    public let w: Option<W>\n    public init(t: Option<T>, u: Option<U>, x: X, y: Y, v: Option<V>, w: Option<W>)\n        self.t = t@move\n        self.u = u@move\n        self.x = x@move\n        self.y = y@move\n        self.v = v@move\n        self.w = w@move\n" +
                "func need<D is P<i32>>(d: ref/D) -> i32\n    return 0\nfunc go(xa: ref/i32, xb: ref/i32, xc: ref/i32, xd: ref/i32) -> i32\n" +
                $"    let o: Option<ref{{{t}}}/i32> = .None\n    var p = o\n    let q: Option<ref{{{u}}}/i32> = .None\n    var r = q\n    let v: Option<i32> = .None\n    let z = Op.init(p, r, S.init(xa, xb), S.init(xc, xd), v, v)\n    return need(z@ref)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{first} / {second} at {t}, {u}", source, records, null);
        }
    }

    // SPEC 8.9.2, 15.6.1, 15.6.5 (PLAN G2658; `rp-inst/{am,an,lr,rv1}/*`): what a use owes by a path that the Final check alone proves is an ordinary relation of its body. p's
    // region is `static` and q's is a, so CA alone holds and leaves `a outlives b` of S{a: a, b: b}. w's candidate is `static`: w may still end at xa, but not where xa outlives it and it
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
    [InlineData("to a region that a reference's Constraint took", "    var w = hs\n    let g: (Inv<ref{w}/i32>) -> i32 = only\n" + ToW + "    return n1\n", "UnprovenOriginRelation_Kd need(z1@ref)")]
    [InlineData("to a region that a reference's Constraint took with another's", "    var v = hs\n    var w = hs\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = both\n" + ToW + "    return n1\n", "UnprovenOriginRelation_Kd both; UnprovenOriginRelation_Kd need(z1@ref)")]
    [InlineData("to a region of a reference that no lifetime selects", "    var v = hs\n    var w = hs\n    let g: (Inv<ref{v}/i32>, Inv<ref{w}/i32>) -> i32 = one\n" + ToW + "    return n1\n", "AmbiguousBinding_Kd one")]
    [InlineData("a nested body, to static", "    var w = hs\n    let f = func [p, q, xa, w] () -> i32\n        let z = D.init(p, q, S.init(xa, w))\n        return need(z@ref)\n    return f()\n", "UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("a nested body, to a", "    var w = xa\n    let f = func [p, q, xa, w] () -> i32\n        let z = D.init(p, q, S.init(xa, w))\n        return need(z@ref)\n    return f()\n", "")]
    [InlineData("a formation", "    let z = D.init(p, q, S.init(xa, xb))\n    let h = Held.init(z@move)\n    return 0\n", "UnprovenOriginRelation_Kd Held.init(z@move)")]
    [InlineData("a formation that owes nothing", "    let z = D.init(p, q, S.init(xa, xa))\n    let h = Held.init(z@move)\n    return 0\n", "")]
    [InlineData("a Closure that captures it", "    let z = D.init(p, q, S.init(xa, xb))\n    let f = func [z@move] () -> i32 => need(z@ref)\n    return f()\n", "UnprovenOriginRelation_Kd need(z@ref)")]
    [InlineData("a Closure that captures what owes nothing", "    let z = D.init(p, q, S.init(xa, xa))\n    let f = func [z@move] () -> i32 => need(z@ref)\n    return f()\n", "")]
    [InlineData("two Loans of locals", "    let n = 5\n    let m = 6\n    let z = D.init(p, q, S.init(n@ref, m@ref))\n    return need(z@ref)\n", "")]
    [InlineData("a Loan of a local, to b", "    let n = 5\n    let z = D.init(p, q, S.init(n@ref, xb))\n    return need(z@ref)\n", "UnsatisfiedOriginRelation_Kd need(z@ref)")]
    [InlineData("a written Type", "    var r = hs\n    var k = xa\n    let h: Option<Held<D<ref{r}/i32, ref{k}/i32, S{a: xa, b: xb}>>> = .None\n    return 0\n", "UnprovenOriginRelation_Kd Option<Held<D<ref{r}/i32, ref{k}/i32, S{a: xa, b: xb}>>>")]
    [InlineData("a written Type that owes nothing", "    var r = hs\n    var k = xa\n    let h: Option<Held<D<ref{r}/i32, ref{k}/i32, S{a: xa, b: xa}>>> = .None\n    return 0\n", "")]
    [InlineData("two paths, one free", "    var w = hs\n    let t = own(w)\n    let z = D.init(p, p, S.init(xa, w))\n    return need(z@ref)\n", "")]
    [InlineData("two paths that owe it", "    var w = hs\n    let t = own(w)\n    let z = D.init(p, p, S.init(xa, w))\n    return need(z@ref)\n", "UnprovenConstraint_Kd own(w)", "U is Owned, Y is K")] // owed at the use, so it bounds w
    [InlineData("two paths that owe it to a region", "    var w = hs\n    let z = D.init(p, p, S.init(xa, w))\n    return need(z@ref)\n", "", "U is Owned, Y is K")]
    public void WhatALateUseOwesIsARelationOfItsBody(string form, string body, string records, string second = "U is Owned")
    {
        string[] clauses = ["    Self is CA when T is Owned, Y is K\n", $"    Self is CB when {second}\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n" + Fields + $"contract PA\ncontract CA: PA\ncontract CB: PA\nstruct D<T, U, Y>\n{paths}" +
                "    public let t: Option<T>\n    public let u: Option<U>\n    public let y: Y\n    public init(t: Option<T>, u: Option<U>, y: Y)\n        self.t = t@move\n        self.u = u@move\n        self.y = y@move\nfunc need<E is PA>(d: ref/E) -> i32\n    return 0\n" +
                "func own<T is Owned>(x: T) -> i32\n    return 0\nstruct Held<E is PA>\n    public let e: E\n    public init(e: E) => self.e = e@move\n" +
                "struct Inv<T>\n    public let f: Option<(T) -> T>\nfunc one<T is not Owned>(a: Inv<T>, b: Inv<T>) -> i32\n    return 1\nfunc one<A, B>(a: Inv<ref/A>, b: Inv<ref/B>) -> i32 => 2\nfunc only<T is Owned>(a: Inv<T>) -> i32\n    return 1\nfunc both<T is Owned>(a: Inv<T>, b: Inv<T>) -> i32\n    return 1\n" +
                $"func go(xa: ref/i32, xb: ref/i32, hs: ref{{static}}/i32) -> i32\n{Open}    let o2: Option<ref{{xa}}/i32> = .Some(xa)\n    var q = o2\n{body}";
            OriginRelationDiagnosticTest.AssertRecords($"{form}: {paths}", source, records, null);
            var two = source.Replace("func need<E is PA>(d: ref/E) -> i32\n    return 0\n", "internal group One\n    internal func need<E is PA>(d: ref/E) -> i32\n        return 0\ninternal group Two\n    internal func need<E>(d: ref/E, tag: i32 = 0) -> i32 => 2\n", StringComparison.Ordinal);
            OriginRelationDiagnosticTest.AssertRecords($"{form}, two candidates: {paths}", "alias One\nalias Two\n" + two, records, null);
        }
    }

    // The same where the relation carries a Loan (`rp-inst/ln/ln-late-ref-let-*`): `a outlives k`, which either path's evidence needs, lets the result `{k}` keep n's Loan. In a `for`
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
                $"contract K\ncontract Kz\n    associate W\n    associate V\n    func mk(self: ref/Self) -> Self.V\ncontract KA: Kz\ncontract KB: Kz\nfunc up<N is Kz>(n: ref/N) -> N.V\n    return n.mk()\nstruct QQ<T, U> {{origin a, origin k}}\n{paths}" +
                "    associate Kz.W is Option<ref{k}/ref{a}/i32>\n    associate Kz.V is ref{k}/i32\n    public let t: Option<T>\n    public let u: Option<U>\n    public let r: ref{a}/i32\n    public let w: ref{k}/i32\n" +
                "    public init(t: Option<T>, u: Option<U>, r: ref{a}/i32, w: ref{k}/i32)\n        self.t = t@move\n        self.u = u@move\n        self.r = r\n        self.w = w\n    public func mk(self: ref/Self) -> ref{a}/i32 => self.r\n" +
                $"func go(x: ref/i32) -> i32\n{Open}    let o2: Option<ref{{x}}/i32> = .Some(x)\n    var p2 = o2\n    var n: Array<i32> = [7, 8, 9]\n    let m: i32 = 5\n    let w = QQ.init(p, p2, n[0]@ref, m@ref)\n    let r = up(w@ref)\n{end}";
            Assert.Equal((paths, records), (paths, MirBorrowsTest.Records(source)));
        }
    }

    // SPEC 14.6.2, 15.6.4 step 1, 15.6.1: the loop's entry opens z's Type as the call of intoIterator by its name does (Binding.NamesOccurrence), whose result's Type needs `a outlives b`. So the
    // late path's evidence is owed at the slots of that call, and what fails is the use that needs an item at b.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd r")]
    [InlineData("    x outlives y\n", "")]
    public void ALoopOwesWhatALatePathLeaves(string given, string records)
    {
        string[] clauses = ["    Self is IA when T is Owned\n", "    Self is IB when U is Owned, T is Copy\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = "contract IA: IntoIterable\ncontract IB: IntoIterable\nstruct It {origin a, origin b}\n    a outlives b\n    Self is Iterator\n    associate Iterator.Item is ref{b}/i32\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n    public init()\n        self.x = .None\n        self.y = .None\n" +
                $"    public func next(self: uniq/Self) -> Option<ref{{b}}/i32> => .None\nstruct Q<T, U> {{origin a, origin b}}\n{paths}    associate IntoIterable.IteratorType is It{{a: a, b: b}}\n    public let t: Option<T>\n    public let u: Option<U>\n" +
                "    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(t: Option<T>, u: Option<U>, x: ref{a}/i32, y: ref{b}/i32)\n        self.t = t@move\n        self.u = u@move\n        self.x = x\n        self.y = y\n" +
                "    public func intoIterator(self: Self) -> It{a: a, b: b}\n        return It.init()\n" +
                $"func go(x: ref/i32, y: ref/i32) -> ref{{y}}/i32\n{given}{Open}    let o2: Option<ref{{x}}/i32> = .Some(x)\n    var p2 = o2\n    let z = Q.init(p, p2, x, y)\n    var r = y\n    for e in z@move\n        r = e\n    return r\n";
            OriginRelationDiagnosticTest.AssertRecords($"{given}{paths}", source, records, null);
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
        const string Member = "public func indexUniq(self: uniq/Self, key: ref/i32) -> uniq{self}/i32 => self.n@uniq\n";
        foreach (var inside in new[] { false, true })
        {
            var source = S + "struct Op<T> {origin o}\n    Self is Indexable<i32>\n" + (inside ? string.Empty : "    Self is UniqIndexable<i32> when T is K\n") +
                "    associate Indexable<i32>.Element is i32\n    public var n: i32\n    public let v: ref{o}/T\n    public func index(self: ref/Self, key: ref/i32) -> ref{self}/i32 => self.n@ref\n" +
                (inside ? "    Self is UniqIndexable<i32> when T is K\n        " + Member : "    " + Member) +
                "func k(p: ref/i32, q: ref/i32, s: uniq/Op<S{a: p, b: q}>) -> i32\n" + body;
            OriginRelationDiagnosticTest.AssertRecords($"{form}, inside the block: {inside}", source, records, null);
        }
    }

    // SPEC 8.6.3, 15.3.3, 15.6.1 (owner O-866 (A), 12-17; PLAN G1459; fix1 trace-int F-INT2): an instance's evidence rests on its
    // declaration's Constraints alone. Its Origin clauses and formation rows are each use's obligations and decide no conformance, so a
    // closed Self's witness (`Op<S{..}>` is Addable when S{..} is K) is found in any scope; only S's conformance owes `p outlives q`.
    [Theory]
    [InlineData("f2-s1-v", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is K\n    public let x: ref{a}/i32\n    public func mk(self: ref/Self) -> i32 => 0\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {origin o}\n    public let v: ref{o}/T\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, s: ref/Op<S{p}>) -> i32\n    return s + 1\n", "")] // f2-s1-v (V): S {origin a}, no Origin condition
    [InlineData("f2-two-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is K\n    public let x: ref{a}/i32\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {origin o}\n    public let v: ref{o}/T\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{p}>{q}) -> i32\n    p outlives q\n    return s + 1\n", "")] // f2-two-v (V): the row stated by k
    [InlineData("f2-gen-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is K\n    public let x: ref{a}/i32\n    public func num(self: ref/Self) -> i32 => 0\nstruct Op<T> {origin o}\n    public let v: ref{o}/T\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc h<U is K>(s: ref/Op<U>) -> i32\n    return s + 1\nfunc k(p: ref/i32, s: ref/Op<S{p}>) -> i32\n    return h(s)\n", "")] // f2-gen-v (V): an instance h<S{p}>
    [InlineData("f2-od-v", "contract K\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is K\n    public let x: ref{a}/i32\n    public func num(self: ref/Self) -> i32 => 0\nstruct Od<T> {origin o, origin c}\n    c outlives o\n    public let r: ref{o}/i32\n    public let e: ref{c}/i32\n    public let v: Option<T>\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Od<S{p}>{o: q, c: p}) -> i32\n    return s + 1\n", "")] // f2-od-v (V): a declared clause of a generic Type (dev CheckFaulted_Kd)
    [InlineData("f2-op-i", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {origin a, origin b}\n    Self is K\n    Self is Equatable\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nstruct Op<T> {origin o}\n    public let v: ref{o}/T\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{a: p, b: q}>) -> i32\n    return s + 1\n", "UnprovenOriginRelation_Kd s + 1")] // f2-op-i (I): S{a: p, b: q} is K owes p outlives q
    [InlineData("f2-call-i", "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n    func num(self: ref/Self) -> i32\nstruct S {origin a, origin b}\n    Self is K\n    Self is Equatable\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32>\n        return .None\n    public func num(self: ref/Self) -> i32 => 0\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\nstruct Op<T> {origin o}\n    public let v: ref{o}/T\n    Self is Addable<i32> when T is K\n        public func added(self: ref/Self, right: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/Op<S{a: p, b: q}>) -> i32\n    return s.added(1@ref)\n", "UnprovenOriginRelation_Kd s.added(1@ref)")] // f2-call-i (I): the same by name
    public void AnInstancesOriginClausesDecideNoConformance(string form, string source, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);

    // SPEC 8.2.3, 8.3.2: U and S{a: p, b: q} are one Type in k, so its premise `U is K` is the evidence for Wr's `when` premise that this S is K, which
    // owes nothing there (its caller does); without it, S's conformance is and owes `p outlives q`.
    [Fact]
    public void AUsePremiseProvesAClosedAtomBelowAWhen()
    {
        foreach (var premise in new[] { false, true })
        {
            var source = S + Wr + "K\n        public func z(self: ref/Self) -> i32 => 0\nfunc k<U is S{a: p, b: q}" +
                (premise ? " and K" : string.Empty) + ">(p: ref/i32, q: ref/i32, s: ref/Wr<S{a: p, b: q}>, u: ref/U) -> i32\n    return gz(s)\n";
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
            var source = new StringBuilder(S + Pa).Append("struct Op<T, U, V> {origin o}\n    Self is CA when ").Append(a).Append("\n    Self is CB when ").Append(b)
                .Append("\n    public let v: ref{o}/(Option<T>, Option<U>, Option<V>)\n    public func pa(self: ref/Self) -> i32 => 0\n")
                .Append("func k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32, z: ref/i32, w: ref/i32, s: ref/Op<S{a: p, b: q}, S{a: x, b: y}, S{a: z, b: w}>) -> i32\n");
            foreach (var relation in given.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                source.Append("    ").Append(relation[0]).Append(" outlives ").Append(relation[1]).Append('\n');
            }

            var count = owed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            OriginRelationDiagnosticTest.AssertRecords($"{a} | {b} | {given}", source.Append("    return gp(s)\n").ToString(), string.Join("; ", Enumerable.Repeat("UnprovenOriginRelation_Kd gp(s)", count)), null);
        }
    }

    // SPEC 8.9.2, 15.3.5: the path by X owes `a outlives b` where s is a borrow, the path by Y `c outlives d` in every case. Where s is an owner the
    // first is free, so each is owed in the borrow cases alone. A layer of s/ gives its relation in these, and a path that has nothing left in any
    // case frees the conformance, whatever the others owe (g2677/rescope/review1/p/own3-i).
    [Theory]
    [InlineData("s{b}/ref{a}/i32", "s{d}/ref{c}/i32", "")]
    [InlineData("s{b}/ref{a}/i32", "(ref{c}/i32, ref{d}/i32)", "")]
    [InlineData("(ref{a}/i32, ref{b}/i32)", "(ref{c}/i32, ref{d}/i32)", "UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z)")]
    public void ARelationOfOnePathIsOwedInTheCasesOfEveryOther(string first, string second, string records)
    {
        foreach (var (a, b) in new[] { ("X", "Y"), ("Y", "X") })
        {
            var source = "contract Mark\ncontract MA: Mark\ncontract MB: Mark\ncontract Kn\n    associate N\n" +
                "struct Qs<s/T> {origin a, origin b}\n    Self is Kn\n    associate Kn.N is Option<ref{b}/s{a}/i32>\n    public let t: Option<s/T>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n" +
                "struct Qr {origin c, origin d}\n    Self is Kn\n    associate Kn.N is Option<ref{d}/ref{c}/i32>\n    public let v: ref{c}/i32\n    public let w: ref{d}/i32\n" +
                $"struct Vz<X, Y>\n    Self is MA when {a} is Kn\n    Self is MB when {b} is Kn\n    public let x: Option<X>\n    public let y: Option<Y>\nfunc need<D is Mark>(d: ref/D) -> i32\n    return 0\n" +
                $"func use<s/T> {{origin a, origin b, origin c, origin d}} (z: ref/Vz<Qs<s/T>{{a: a, b: b}}, Qr{{c: c, d: d}}>, x: {first}, y: {second}) -> i32\n    s is owner or ref\n" +
                "    return need(z)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{first}, {second}, {a}", source, records, null);
        }
    }

    // The path by X owes its relation where s is a borrow and the path by Y its own where its binder is an owner (15.6.5, 3.5.2; PLAN G2957): of one binder, each
    // case has a path with nothing left; of two, the case of both owes both.
    [Theory]
    [InlineData("s/T", "")]
    [InlineData("ref{static}/i32", "")]
    [InlineData("t/U", "UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z)")]
    [InlineData("i32", "UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z)")]
    public void PathsThatOweInOppositeCasesFreeEachOther(string pair, string records)
    {
        foreach (var (a, b) in new[] { ("X", "Y"), ("Y", "X") })
        {
            var source = CopyOwners + "contract Mark\ncontract MA: Mark\ncontract MB: Mark\n" +
                "struct Qs<s/T> {origin a, origin b}\n    Self is Kn\n    associate Kn.N is Option<ref{b}/s{a}/i32>\n    public let t: Option<s/T>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n" +
                "struct Qo<s/T> {origin c, origin d, origin e}\n    s is owner or ref\n    Self is Kn\n    associate Kn.N is Option<Wc<s{e}/Q<P<ref{c}/i32>{d}>>>\n    public let t: Option<s/T>\n    public let v: ref{c}/i32\n    public let w: ref{d}/i32\n    public let x: ref{e}/i32\n" +
                $"struct Vz<X, Y>\n    Self is MA when {a} is Kn\n    Self is MB when {b} is Kn\n    public let x: Option<X>\n    public let y: Option<Y>\nfunc need<D is Mark>(d: ref/D) -> i32\n    return 0\n" +
                $"func use<s/T, t/U> {{origin a, origin b, origin c, origin d, origin e}} (z: ref/Vz<Qs<s/T>{{a: a, b: b}}, Qo<{pair}>{{c: c, d: d, e: e}}>, x: (ref{{a}}/i32, ref{{b}}/i32), y: (ref{{c}}/i32, ref{{d}}/i32, ref{{e}}/i32)) -> i32\n    s is owner or ref\n    t is owner or ref\n" +
                "    c outlives e\n    d outlives e\n    return need(z)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{pair}, {a}", source, records, null);
        }
    }

    // The same with a third path, by Z, whose row is owed where t is a borrow and given there by w's layer (`own3-i`, `own3-v`, `own3-pure-i`): one
    // path with nothing left in any case is enough among three, and with none each owes its row.
    [Theory]
    [InlineData("s{b}/ref{a}/i32", "(ref{c}/i32, ref{d}/i32)", "t{f}/ref{e}/i32", "")]
    [InlineData("s{b}/ref{a}/i32", "s{d}/ref{c}/i32", "t{f}/ref{e}/i32", "")]
    [InlineData("s{b}/ref{a}/i32", "(ref{c}/i32, ref{d}/i32)", "(ref{e}/i32, ref{f}/i32)", "")]
    [InlineData("(ref{a}/i32, ref{b}/i32)", "(ref{c}/i32, ref{d}/i32)", "(ref{e}/i32, ref{f}/i32)", "UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z); UnprovenOriginRelation_Kd need(z)")]
    public void OneFreePathIsEnoughAmongThree(string first, string second, string third, string records)
    {
        var source = "contract Mark\ncontract MA: Mark\ncontract MB: Mark\ncontract MC: Mark\ncontract Kn\n    associate N\n" +
            "struct Qs<s/T> {origin a, origin b}\n    Self is Kn\n    associate Kn.N is Option<ref{b}/s{a}/i32>\n    public let t: Option<s/T>\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n" +
            "struct Qr {origin c, origin d}\n    Self is Kn\n    associate Kn.N is Option<ref{d}/ref{c}/i32>\n    public let v: ref{c}/i32\n    public let w: ref{d}/i32\n" +
            "struct Vz<X, Y, Z>\n    Self is MA when X is Kn\n    Self is MB when Y is Kn\n    Self is MC when Z is Kn\n    public let x: Option<X>\n    public let y: Option<Y>\n    public let z: Option<Z>\nfunc need<D is Mark>(d: ref/D) -> i32\n    return 0\n" +
            $"func use<s/T, t/U> {{origin a, origin b, origin c, origin d, origin e, origin f}} (z: ref/Vz<Qs<s/T>{{a: a, b: b}}, Qr{{c: c, d: d}}, Qs<t/U>{{a: e, b: f}}>, x: {first}, y: {second}, w: {third}) -> i32\n    s is owner or ref\n    t is owner or ref\n" +
            "    return need(z)\n";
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
            var source = new StringBuilder(S + Pa + Wr + "PA\n        public func z(self: ref/Self) -> i32 => 0\nstruct Op<T, U> {origin o}\n").Append(paths)
                .Append("    public let v: ref{o}/(Option<T>, Option<U>)\n    public func pa(self: ref/Self) -> i32 => 0\n")
                .Append("func k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32, s: ref/Wr<Op<S{a: p, b: q}, S{a: x, b: y}>>) -> i32\n");
            foreach (var relation in given.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                source.Append("    ").Append(relation[0]).Append(" outlives ").Append(relation[1]).Append('\n');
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
            var source = S + Pa + "struct Op<T, U> {origin o}\n" + paths + "    public let v: ref{o}/(Option<T>, Option<U>)\n    public init(v: ref{o}/(Option<T>, Option<U>)) => self.v = v\n" +
                "    public func pa(self: ref/Self) -> i32 => 0\nfunc k(p: ref/i32, q: ref/i32, x: ref/i32, y: ref/i32) -> i32\n    let n: i32 = 1\n    let m: i32 = 1\n" +
                $"    let e: (Option<S>, Option<S>) = (.Some(S.init({first})), .Some(S.init(x, y)))\n    let s = Op<S, S>.init(e@ref)\n    return gp(s@ref)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{first} | {paths}", source, records, null);
        }
    }

    // SPEC 8.3.3, 8.9.2: a path that rests on the evidence that it is to give is none, whatever the order: CB's condition holds because
    // `Op<S> is PA` does, which is CA's. A supply that grows along such a path (`Op<Op<Op<T>>>` from `T`) ends.
    [Theory]
    [InlineData("    Self is Dep<Op<S{a: a, b: b}>>\n", "Op<T>", "", "Op<S{a: p, b: q}>")]
    [InlineData("", "Op<Op<T>>", "    Self is Dep<Op<Op<Op<T>>>> when T is K\n    Self is K when T is K\n        associate K.Item is i32\n        public func mk(self: ref/Self) -> i32 => 0\n        public func num(self: ref/Self) -> i32 => 0\n", "Op<Op<S{a: p, b: q}>>")]
    public void APathThatRestsOnItselfIsNone(string ofS, string supplied, string ofOp, string input)
    {
        foreach (var given in new[] { false, true })
        {
            foreach (var order in new[] { false, true })
            {
                var (a, b) = ("    Self is CA when T is K\n", $"    Self is CB when T is Dep<{supplied}>\n");
                var source = S.Replace("    Self is Equatable\n", "    Self is Equatable\n" + ofS, StringComparison.Ordinal) + Pa + "contract Dep<E is PA>\nstruct Op<T>\n" + (order ? a + b : b + a) + ofOp +
                    "    public let v: Option<T>\n    public init() => self.v = .None\n    public func pa(self: ref/Self) -> i32 => 0\n" +
                    $"func k(p: ref/i32, q: ref/i32, s: ref/{input}) -> i32\n" + (given ? "    p outlives q\n" : string.Empty) + "    return gp(s)\n";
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
            var c = CompilationTestHelper.ParseSuccess(S + Pa + "struct Op<T> {origin o}\n" + paths + "    public let v: ref{o}/T\n    public func pa(self: ref/Self) -> i32 => 0\n" +
                $"func k(p: ref/i32, q: ref/i32, s: ref/{Nest("S{a: p, b: q}")}) -> i32\n    return gp(s)\nfunc h<U is PA>(u: ref/{Nest("U")}) -> i32\n    return gp(u)\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // SPEC 10.8, 15.6.1 (O-831 (B)): a conformance's conditions are checked against the Type argument that ordinary inference gave and never
    // shorten it: g5's T takes b from q and r, use's from q alone, also beside an argument that waits for T.
    [Theory]
    [InlineData("", true, true)]
    [InlineData("    p outlives q\n", false, false)]
    [InlineData("    p outlives r\n", true, false)]
    public void AConditionNeverBoundsTheSolve(string given, bool one, bool two)
    {
        const string declarations = S + "func use<T is K>(t: ref/T) -> i32\n    return 0\nfunc g5<T is K>(t: ref/T, u: ref/T) -> i32\n    return 0\nfunc g2<T is K>(t: ref/T, f: (ref/T) -> i32) -> i32\n    return f(t)\n" +
            "func k(p: ref/i32, q: ref/i32, r: ref/i32, s: ref/S{a: p, b: q}, z: ref/S{a: p, b: r}) -> i32\n";
        OriginRelationDiagnosticTest.AssertRecords("use(s)", declarations + given + "    return use(s)\n", one ? "UnprovenOriginRelation_Kd use(s)" : string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords("g2(s, x)", declarations + given + "    return g2(s, func (x) => 0)\n", one ? "UnprovenOriginRelation_Kd g2(s, func (x) => 0)" : string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords("g5(s, z)", declarations + given + "    return g5(s, z)\n", two ? "UnprovenOriginRelation_Kd g5(s, z)" : string.Empty, null);
    }

    // SPEC 8.6.1: what uses no evidence owes nothing: the Type alone, its own member, a candidate that is not selected and a
    // conformance whose condition does not hold. A member gets no premise from the conformance, so it owes what it uses.
    [Theory]
    [InlineData("the Type", S, "    let w: Option<S{a: p, b: q}> = .None\n    return 0\n", "")]
    [InlineData("its own member", S, "    return s.num()\n", "")]
    [InlineData("an unselected candidate", S + G + "func g(t: ref/S) -> i32 => 0\n", "    return g(s)\n", "")]
    [InlineData("a family's requirement", S + "contract E\n    associate El{origin step} is K for ref{step}/Self\nstruct H {origin c}\n    Self is E\n    associate E.El{origin step} is S{a: c, b: step}\n    public let x: ref{c}/i32\nfunc ge<T is E>(t: ref/T) -> i32\n    return 0\nfunc u(h: ref/H) -> i32 => ge(h)\n", "    return 0\n", "")] // SPEC 8.5.4: `c outlives step` is the specification's, which has `ref{step}/Self`.
    [InlineData("a member of the Type", S + Gr + "struct L {origin a, origin b}\n    Self is K\n" + Fields + Members + "    public func me(self: ref/Self) -> i32 => Gr.g(self)\n", "    return 0\n", "UnprovenOriginRelation_Kd Gr.g(self)")]
    [InlineData("a member of a Type that states it", S + Gr + "struct L {origin a, origin b}\n    Self is K\n    a outlives b\n" + Fields + Members + "    public func me(self: ref/Self) -> i32 => Gr.g(self)\n", "    return 0\n", "")]
    public void WhatUsesNoEvidenceOwesNothing(string form, string declarations, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations + "func k(p: ref/i32, q: ref/i32, s: ref/S{a: p, b: q}) -> i32\n" + body, records, null);

    // SPEC 8.6.1 (O-833 (A), O-820 (B'); PLAN G2242 (7); DECISIONS R7-M460): the Origin conditions of a conformance's bound Contract
    // reference, its Type arguments', are the conformance's column and owed at each use, a fixed one as an abstract Type's owned atom: the
    // reference judges none of them, and a use that cannot prove one is refused at the call (conf-nog-v and conf-ref2-v, V, refused at the
    // reference before G2242's second commit).
    [Theory]
    [InlineData("conf-v", "struct H0<Y> {origin c}\n    Self is Keep<Rf<Y>{c}>\n", "", "")]
    [InlineData("conf-opt-v", "struct H0<Y> {origin c}\n    Self is Keep<Option<Rf<Y>{c}>>\n", "", "")]
    [InlineData("conf-ref-v", "struct H0<Y> {origin c}\n    Self is Keep<ref{c}/Y>\n", "", "")]
    [InlineData("conf-use-v", "struct H0<Y> {origin c}\n    Self is Keep<Rf<Y>{c}>\n", Take + "    x outlives q\n" + Call, "")]
    [InlineData("conf-use-i", "struct H0<Y> {origin c}\n    Self is Keep<Rf<Y>{c}>\n", Take + Call, "UnprovenOriginRelation_Kd take(s@ref, x, q)")]
    [InlineData("conf-nog-v", "struct H1 {origin x, origin c}\n    Self is Keep<Rf<ref{x}/i32>{c}>\n", "", "")]
    [InlineData("conf-ref2-v", "struct H1 {origin x, origin c}\n    Self is Keep<ref{c}/ref{x}/i32>\n", "", "")]
    [InlineData("kp-use-i", Nh, Nk + "    return take(h, x)\n", "UnprovenOriginRelation_Kd Hold{b}; UnprovenOriginRelation_Kd take(h, x)")] // the where clause of take is judged where it is written
    [InlineData("kp-use, proven at the use", Nh, Nk + "    q outlives static\n    return take(h, x)\n", "UnprovenOriginRelation_Kd Hold{b}")]
    public void ABoundReferencesConditionsAreOwedAtEachUse(string form, string conformance, string use, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, Kp + conformance + "    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n" + use, records, null);

    // SPEC 8.6.1 (the owner's O-1128 (A); `joint3/spec-review/p/con-*`): a nested result in a Contract's own Type is judged where the Contract's flat Types are,
    // at each use of a conformance: the Contract has no record, over its argument, over Self or over a binding of its own.
    [Theory]
    [InlineData("over its argument", "contract La<E>\n    associate Out is () -> Option<ref{static}/E>\n", "La<ref{b}/i32>")]
    [InlineData("over Self", "contract La<E>\n    associate Out is () -> Option<ref{static}/Self>\n", "La<i32>")]
    [InlineData("in a parent reference", "contract Mk<E>\ncontract La<E>: Mk<() -> Option<ref{static}/E>>\n", "La<ref{b}/i32>")]
    public void AContractsNestedResultIsOwedAtEachUse(string form, string contract, string reference)
    {
        foreach (var given in new[] { string.Empty, "    h.b outlives static\n" })
        {
            var source = $"{contract}struct Sb {{origin b}}\n    Self is {reference}\n    public let u: Option<ref{{b}}/i32>\n    public init() => self.u = .None\nfunc take<T is La<V>, V>(t: ref/T, v: Option<V>) -> i32\n    return 0\n" +
                $"func go(h: ref/Sb, x: Option<{reference[3..^1].Replace("{b}", "{h.b}", System.StringComparison.Ordinal)}>) -> i32\n{given}    return take(h, x)\n";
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
    [InlineData("wfb-own-v", Fn + "struct Wv<V is Owned>\n    Self is Fn\n    associate Fn.T0 is " + Nf + "\n", "")]
    [InlineData("wfb-in-v", Fn + "struct Wv<V>\n    Self is Fn\n    associate Fn.T0 is (ref/V) -> Option<ref/V>\n", "")]
    [InlineData("wfp-in-v", "func run<V>(h: (ref/V) -> Option<ref/V>, w: ref/V) -> i32\n    let r = h(w)\n    return 0\n", "")]
    [InlineData("fres-v", "struct H<T>\n    public let f: (ref/T) -> Option<ref/T>\n", "")]
    [InlineData("fnc-v", "contract Fk<E>\n    associate F is (ref/E) -> Option<ref/E>\n", "")]
    [InlineData("fin-v", "struct H<T>\n    public let f: (Option<ref{static}/T>) -> i32\n", "")]
    [InlineData("fin-c-v", "contract Fk<E>\n    associate F is (Option<ref{static}/E>) -> i32\n", "")]
    public void ANestedSignaturesResultIsJudgedWhereItIsWritten(string form, string declarations, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations, records, null);

    // SPEC 15.6.1, 8.4.3, 8.5.3, 8.5.4, 8.6.1, 8.8.1 (O-820 (B'); PLAN G2134, G2242; `g2242/c2/hold/rs`): outside every Function Type, a Type
    // that a Constraint names is assumed by the declaration that states it and proven by each use: a Contract's fixed right-hand side
    // (`o757/g2242/p/fixw-v`; fixrw-v, a child Contract's clause), a parent reference's argument (kid-v), an associated Type's requirement
    // (req-v), a clause on an inherited associated Type (selfreq-v) and a conditional conformance's condition (when-v) are not judged where
    // they are written; a use that cannot prove the substituted condition is refused at the call (fixs-use-i, when-use-i; their twins prove it).
    [Theory]
    [InlineData("fixw-v", Ws + "contract K<E>\n    associate Item is Option<W<E>>\nstruct S {origin a}\n    Self is K<ref{a}/i32>\n    public let x: ref{a}/i32\n", "")]
    [InlineData("fixrw-v", Ws + "contract K\n    associate Item\ncontract J<E>: K\n    Self.(K).Item is Option<W<E>>\nstruct S {origin a}\n    Self is J<ref{a}/i32>\n    public let x: ref{a}/i32\n", "")]
    [InlineData("kid-v", "contract Mark<E>\ncontract Kid<E> : Mark<ref{static}/E>\n", "")]
    [InlineData("req-v", "contract Mark<E>\ncontract Q<E>\n    associate X is Mark<ref{static}/E>\n", "")]
    [InlineData("selfreq-v", "contract Mark<E>\ncontract K\n    associate Item\ncontract J<E> : K\n    Self.(K).Item is Mark<ref{static}/E>\n", "")]
    [InlineData("when-v", "contract Mark<E>\ncontract G\nstruct S<T>\n    Self is G when T is Mark<ref{static}/T>\n", "")]
    [InlineData("fixs-use-i", FixedSelf + "    return g(s)\n", "UnprovenOriginRelation_Kd g(s)")]
    [InlineData("fixs-use-v", FixedSelf + "    p outlives static\n    return g(s)\n", "")]
    [InlineData("when-use-i", WhenUse + "    return use(s)\n", "UnprovenOriginRelation_Kd use(s)")]
    [InlineData("when-use-v", WhenUse + "    p outlives static\n    return use(s)\n", "")]
    public void ATypeAConstraintNamesIsAssumedWhereStatedAndOwedAtEachUse(string form, string declarations, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations, records, null);

    // SPEC 8.6.1 "Every use of conformance evidence ... must establish its substituted Origin conditions", 15.6.4 step 3 (PLAN G2788;
    // `g2242/c2/hold/item5`): a call owes the evidence of its callee's Constraints under the call's one substitution, the one its proof
    // read, the callee's Origins included, so a Contract reference whose argument names the callee's Origin (`T is K<ref{b}/i32>`)
    // selects the conformance and owes its condition at the call: through a function, a method, a parent Contract, a generic method's
    // reference, a Closure's body, a nested argument, a per-call input, two references and a parameter's default value (def-i)
    // (refused at the call; fixb-nat-n, fixw-nat-n, r-meth-n, r-par-n, tw-gm-i, tw-clo-i, tw-nest-i, tw-pc2-i and def-i read a dead
    // local on 6df707004). Valid: the caller proves it. def-i has a second record, of the Loan that its failed relation passes (PLAN
    // G3200; the text has the relation alone, SPEC 15.6.5): what a default's copy moves, its caller judges, which does not ask the
    // relations of the template.
    [Theory]
    [InlineData("fixb-nat-n", Ws + KeepS + Gk + "func k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    return g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("fixw-nat-n", Ws + "contract K<E>\n    associate Item is Option<W<E>>\n    func keep(self: ref/Self, e: E) -> ref{static}/i32\nstruct S {origin a}\n    Self is K<ref{a}/i32>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func keep(self: ref/Self, e: ref{static}/i32) -> ref{static}/i32 => e\n" + Gk + "func k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    return g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("r-meth-n", Ws + KeepS + "struct M\n    public init() => ()\n    public func g<T is K<ref{q}/i32>>(self: ref/Self, t: ref/T, q: ref/i32) -> ref{static}/i32\n        return t.keep(q)\nfunc k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    let m = M.init()\n    return m.g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd m.g(s, p)")]
    [InlineData("r-par-n", Ws + "contract K<E>\n    associate Item\n    func keep(self: ref/Self, e: E) -> ref{static}/i32\nstruct S {origin a}\n    Self is Kid<ref{a}/i32>\n    associate Item is Option<W<ref{a}/i32>>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func keep(self: ref/Self, e: ref{static}/i32) -> ref{static}/i32 => e\ncontract Kid<E> : K<E>\nfunc g<T is Kid<ref{q}/i32>>(t: ref/T, q: ref/i32) -> ref{static}/i32\n    return t.keep(q)\nfunc k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    return g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("tw-gm-i", Ws + KeepS + "struct M<U>\n    public let z: Option<U>\n    public init() => self.z = .None\n    public func g<T is K<ref{q}/U>>(self: ref/Self, t: ref/T, q: ref/U) -> ref{static}/i32\n        return t.keep(q)\nfunc k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    let m: M<i32> = M.init()\n    return m.g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd m.g(s, p)")]
    [InlineData("tw-clo-i", Ws + KeepS + Gk + "func k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    let c = func [s, p] () -> ref{static}/i32 => g(s, p)\n    return c()\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("tw-nest-i", Ws + "contract K<E>\n    associate Item\n    func keep(self: ref/Self, e: E) -> ref{static}/i32\nstruct J<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\nstruct S {origin a}\n    Self is K<J<ref{a}/i32>>\n    associate Item is Option<W<ref{a}/i32>>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func keep(self: ref/Self, e: J<ref{static}/i32>) -> ref{static}/i32 => e.v\nfunc g<T is K<J<ref{q}/i32>>>(t: ref/T, q: ref/i32) -> ref{static}/i32\n    return t.keep(J.init(q))\nfunc k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    return g(s, p)\n" + Mk, "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("tw-pc2-i", Ws + KeepS + Gk + "func mk() -> ref{static}/i32\n    let short: Array<i32> = [7, 7, 7, 7]\n    let s = S.init(short[0]@ref)\n    return g(s@ref, s.x)\n", "UnsatisfiedOriginRelation_Kd g(s@ref, s.x)")]
    [InlineData("tw-two-i", Ws + KeepS + "func g2<T is K<ref{q}/i32>, U is K<ref{r}/i32>>(t: ref/T, u: ref/U, q: ref/i32, r: ref/i32) -> ref{static}/i32\n    return u.keep(r)\nfunc k(p: ref{static}/i32, w: ref/i32, s: ref/S{p}, s2: ref/S{w}) -> ref{static}/i32\n    return g2(s, s2, p, w)\n", "UnprovenOriginRelation_Kd g2(s, s2, p, w)")]
    [InlineData("r-nest-i", Ws + "contract K<E>\n    associate Item\n    func num(self: ref/Self) -> i32\nstruct S2 {origin a}\n    Self is K<Option<ref{a}/i32>>\n    associate Item is Option<W<ref{a}/i32>>\n    public let x: ref{a}/i32\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T is K<Option<ref{q}/i32>>>(t: ref/T, q: ref/i32) -> i32\n    return t.num()\nfunc k(p: ref/i32, s: ref/S2{p}) -> i32\n    return g(s, p)\n", "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("fixb-use-i", Ws + "contract K<E>\n    associate Item\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is K<ref{a}/i32>\n    associate Item is Option<W<ref{a}/i32>>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T is K<ref{q}/i32>>(t: ref/T, q: ref/i32) -> i32\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{p}) -> i32\n    return g(s, p)\n", "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("fixw-use-i", Ws + "contract K<E>\n    associate Item is Option<W<E>>\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is K<ref{a}/i32>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T is K<ref{q}/i32>>(t: ref/T, q: ref/i32) -> i32\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{p}) -> i32\n    return g(s, p)\n", "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("fixrw-use-i", Ws + "contract K\n    associate Item\ncontract J<E>: K\n    Self.(K).Item is Option<W<E>>\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is J<ref{a}/i32>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T is J<ref{q}/i32>>(t: ref/T, q: ref/i32) -> i32\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{p}) -> i32\n    return g(s, p)\n", "UnprovenOriginRelation_Kd g(s, p)")]
    [InlineData("r-gen-v", Ws + KeepS + Gk + "func k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    p outlives static\n    return g(s, p)\n", "")]
    [InlineData("r-prem-v", Ws + KeepS + Gk + "func h<T is K<ref{q}/i32>>(t: ref/T, q: ref/i32) -> ref{static}/i32\n    return g(t, q)\n", "")]
    [InlineData("tw-gm-v", Ws + KeepS + "struct M<U>\n    public let z: Option<U>\n    public init() => self.z = .None\n    public func g<T is K<ref{q}/U>>(self: ref/Self, t: ref/T, q: ref/U) -> ref{static}/i32\n        return t.keep(q)\nfunc k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    p outlives static\n    let m: M<i32> = M.init()\n    return m.g(s, p)\n", "")]
    [InlineData("tw-clo-v", Ws + KeepS + Gk + "func k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    p outlives static\n    let c = func [s, p] () -> ref{static}/i32 => g(s, p)\n    return c()\n", "")]
    [InlineData("tw-nest-v", Ws + "contract K<E>\n    associate Item\n    func keep(self: ref/Self, e: E) -> ref{static}/i32\nstruct J<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\nstruct S {origin a}\n    Self is K<J<ref{a}/i32>>\n    associate Item is Option<W<ref{a}/i32>>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func keep(self: ref/Self, e: J<ref{static}/i32>) -> ref{static}/i32 => e.v\nfunc g<T is K<J<ref{q}/i32>>>(t: ref/T, q: ref/i32) -> ref{static}/i32\n    return t.keep(J.init(q))\nfunc k(p: ref/i32, s: ref/S{p}) -> ref{static}/i32\n    p outlives static\n    return g(s, p)\n", "")]
    [InlineData("tw-pc-v", Ws + KeepS + Gk + "func mk(p: ref{static}/i32) -> ref{static}/i32\n    let s = S.init(p)\n    return g(s@ref, p)\n", "")]
    [InlineData("tw-two-v", Ws + KeepS + "func g2<T is K<ref{q}/i32>, U is K<ref{r}/i32>>(t: ref/T, u: ref/U, q: ref/i32, r: ref/i32) -> ref{static}/i32\n    return u.keep(r)\nfunc k(p: ref{static}/i32, w: ref{static}/i32, s: ref/S{p}, s2: ref/S{w}) -> ref{static}/i32\n    return g2(s, s2, p, w)\n", "")]
    [InlineData("fixw-use-v", Ws + "contract K<E>\n    associate Item is Option<W<E>>\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is K<ref{a}/i32>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T is K<ref{q}/i32>>(t: ref/T, q: ref/i32) -> i32\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{p}) -> i32\n    p outlives static\n    return g(s, p)\n", "")]
    [InlineData("fixrw-use-v", Ws + "contract K\n    associate Item\ncontract J<E>: K\n    Self.(K).Item is Option<W<E>>\n    func num(self: ref/Self) -> i32\nstruct S {origin a}\n    Self is J<ref{a}/i32>\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func num(self: ref/Self) -> i32 => 0\nfunc g<T is J<ref{q}/i32>>(t: ref/T, q: ref/i32) -> i32\n    return t.num()\nfunc k(p: ref/i32, s: ref/S{p}) -> i32\n    p outlives static\n    return g(s, p)\n", "")]
    [InlineData("def-i", Ws + KeepS + Gk + "func h(s: ref/S, v: ref{static}/i32 = g(s, s.x)) -> ref{static}/i32\n    return v\nfunc mk() -> ref{static}/i32\n    let short: Array<i32> = [7, 7, 7, 7]\n    let s = S.init(short[0]@ref)\n    return h(s@ref)\n", "ComparisonLoanConflict_Kd let short: Array<i32> = [7, 7, 7, 7]; UnprovenOriginRelation_Kd g(s, s.x)")]
    [InlineData("def-v", Ws + KeepS + Gk + "func h(s: ref/S, v: ref{static}/i32 = g(s, s.x)) -> ref{static}/i32\n    s.a outlives static\n    return v\n", "")]
    public void AUseOwesTheConditionsItsProofSelected(string form, string declarations, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, declarations, records, null);

    // SPEC 8.5.4, 8.6.1 (O-820 (B'); M's o757 ruling 31's g79 guard at its use, PLAN G2242): a family specification's row that names no
    // parameter of the family, the uniq case's `U outlives static`, belongs to the conformance, so forming H owes nothing (g79-uniq-v) and
    // each use of `H<uniq/i32, ref{c}/string> is Peek` owes it (`g2242/c2/p/g79-use-i`, I; `g79-use-v`, V; labelled before their run).
    [Theory]
    [InlineData("g79-use-i", "ref", "UnprovenOriginRelation_Kd gp(h)")]
    [InlineData("g79-use-v", "ref{static}", "")]
    public void AFamilysRowNamingNoParameterOfItIsOwedAtEachUse(string form, string layer, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, "contract Peek\n    associate Item{origin a} for ref{a}/Self\nstruct H<s/T, U>\n    s is owner or uniq\n    Self is Peek\n    associate Peek.Item{_} is s{static}/U\n    var item: s/T\nfunc gp<P is Peek>(p: ref/P) -> i32\n    return 0\nfunc f(h: ref/H<uniq/i32, " + layer + "/string>) -> i32\n    return gp(h)\n", records, null);

    // SPEC 15.6.1, 15.3.2, 15.6.4 step 3 (the owner's O-826 (A); DECISIONS R7-M460; PLAN G2242 part (2); `g2242/p/form-*`, `enum-case`,
    // `g2242/c2/p/form-nl`, `nl2`, `nl-en`, `tall`, `sib`): a Type is well formed only where the conditions of the conformances that its
    // formation uses for its Constraints hold, its declaration's, its containers' and those its stored Types publish, at any depth, in any order of the declarations. Each local
    // forms `type` at (p, q), whose S{a: p, b: q} is K needs `p outlives q`.
    [Theory]
    [InlineData("a Constraint", Bx, "Box<S{a: p, b: q}>")]
    [InlineData("an enum's Constraint", "enum Ek<T is K>\n    One(Option<T>)\n    Two\n", "Ek<S{a: p, b: q}>")]
    [InlineData("a container's Constraint", "struct Oc<T is K>\n    public let v: Option<T>\n    public struct In\n        public let n: i32\n", "Oc<S{a: p, b: q}>.In")]
    [InlineData("a Constraint beside an argument's layer", "struct B2<X, T is K>\n    public let w: Option<X>\n    public let v: Option<T>\n", "B2<Slice<i32>{p}, S{a: p, b: q}>")]
    [InlineData("a Field's", Bx + Fl, "Fl{c: p, d: q}")]
    [InlineData("a Field's Field's", W + Fl + Bx, "W{e: p, f: q}")]
    [InlineData("a payload's", Bx + "enum Pay<X is K>\n    Two(Option<Box<X>>)\n    Non\nstruct Fe {origin c, origin d}\n    public let f: Option<Pay<S{a: c, b: d}>>\n", "Fe{c: p, d: q}")]
    [InlineData("a sibling's at a taller Type in a recursive Type", Bt + "struct Ln {origin c, origin d}\n    public let x: Option<Qh<i32>{c: c, d: c}>\n    public let y: Option<Qh<Option<i32>>{c: c, d: d}>\n    public let n: Option<rc/Ln{c: c, d: d}>\n", "Ln{c: p, d: q}")]
    public void AFormationOwesTheConditionsItUses(string form, string declarations, string type)
    {
        foreach (var given in new[] { string.Empty, "    p outlives q\n" })
        {
            var source = $"{S}{declarations}func k(p: ref/i32, q: ref/i32) -> i32\n{given}    let w: Option<{type}> = .None\n    return 0\n";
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
            string[] chain = [Fl.Replace("Fl ", "H0 ", StringComparison.Ordinal), .. Enumerable.Range(1, n).Select(static i => $"struct H{i} {{origin c, origin d}}\n    public let g: Option<H{i - 1}{{c: c, d: d}}>\n")];
            Assert.Equal(2, Work(string.Concat(chain), $"H{n}")); // H0's and Qh's.
            Assert.Equal(2, Work(string.Concat(chain.Reverse()), $"H{n}"));
            Assert.Equal(n + 1, Work("struct Wd {origin c, origin d}\n" + string.Concat(Enumerable.Range(0, n).Select(static i => $"    public let f{i}: Option<Box<St<[{i + 1} of i32]>{{a: c, b: d}}>>\n")), "Wd"));
            Assert.Equal(1, Work(string.Concat(Enumerable.Range(1, n).Select(static i => $"struct T{i}<T> {{origin c, origin d}}\n" + string.Concat(new[] { "Option<T>", "(T, T)" }.Select((x, k) => $"    public let g{k}: Option<{(i == 1 ? "Qh" : $"T{i - 1}")}<{x}>{{c: c, d: d}}>\n")))), $"T{n}<i32>"));
        }

        static int Work(string declarations, string type)
        {
            var c = CompilationTestHelper.ParseSuccess($"{S}{Bt}{declarations}func k(p: ref/i32, q: ref/i32) -> i32\n    p outlives q\n    let w: Option<{type}{{c: p, d: q}}> = .None\n    return 0\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // SPEC 8.3.3, 15.3.5 (PLAN G3021; DECISIONS Q89): each conformance of a circle is read a fixed number of times (EvidencePathWork),
    // whatever the order of the declarations; one on no circle once (AFormationPublishesEachConditionOnce).
    [Fact]
    public void ACircleReadsEachConformanceAFixedNumberOfTimes()
    {
        foreach (var n in new[] { 8, 32 })
        {
            string[] ring = [.. Enumerable.Range(0, n).Select(i => Rur.Replace("Rur", $"Ru{i}", StringComparison.Ordinal).Replace("Wy", $"Wy{i}", StringComparison.Ordinal) +
                Rn.Replace("Rn", $"Bo{i}", StringComparison.Ordinal).Replace("Run", $"Ru{i}", StringComparison.Ordinal) + $"Wy{(i + 1) % n}<Bo{(i + 1) % n}<T>{{a: a, b: b}}, S{{a: a, b: b}}>\n" + Vs + Rv)];
            Assert.Equal((16 * n) + 1, Work(string.Concat(ring)));
            Assert.Equal((16 * n) + 1, Work(string.Concat(ring.Reverse())));
        }

        static int Work(string declarations)
        {
            var c = CompilationTestHelper.ParseSuccess($"{S}{Wq}{declarations}func need<V is Ru0>(v: ref/V) -> i32\n    return 0\nfunc use {{origin p, origin q}} (s: ref/Bo0<i32>{{a: p, b: q}}, x: ref{{p}}/i32, y: ref{{q}}/i32) -> i32\n    p outlives q\n    return need(s)\n");
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            return c.Binding.EvidencePathWork;
        }
    }

    // SPEC 8.6.1 (PLAN G2676; the rule at evidenceParts): H's reference of De, as written and as formed, and De's clause ask one atom, whose paths,
    // each Op's and S's, are walked once for all of them in each of the publication's two sweeps (EvidencePathWork).
    [Theory]
    [InlineData("Op<S{a: a, b: b}>", 4)]
    [InlineData("Op<Op<S{a: a, b: b}>>", 6)]
    public void AReferenceAndItsContractsClausesAreWalkedOnceASweep(string type, int expected)
    {
        var c = CompilationTestHelper.ParseSuccess(S + "contract De<E is K>\nstruct Op<T>\n    Self is K when T is K\n        associate Item is i32\n        public func mk(self: ref/Self) -> i32 => 0\n" +
            "        public func num(self: ref/Self) -> i32 => 0\n    public let v: raw/T\nstruct H {origin a, origin b}\n    Self is De<" + type + ">\n");
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(expected, c.Binding.EvidencePathWork);
    }

    // SPEC 8.6.1 "A declaration that publishes these obligations publishes their conjunction", 8.9.2 (O-829 (D), gap 1; `g2242/c2/p/tp-*`): a
    // formation that uses a conformance of two paths publishes what its own premises leave of both, or nothing where one has nothing left, and
    // no use chooses again; the same Type judged at the use itself needs one path alone.
    [Theory]
    [InlineData("D{c: p, d: q}", "", "p outlives q", "UnprovenOriginRelation_Kd Option<D{c: p, d: q}>")]
    [InlineData("D{c: p, d: q}", "", "q outlives p", "UnprovenOriginRelation_Kd Option<D{c: p, d: q}>")]
    [InlineData("D{c: p, d: q}", "", "p outlives q\n    q outlives p", "")]
    [InlineData("D{c: p, d: q}", "    c outlives d\n", "p outlives q", "")]
    [InlineData("Bp<Op<Tw{a: p, b: q}>>", "", "p outlives q", "")]
    public void AFormationFixesTheConditionsOfSeveralPaths(string type, string clause, string given, string records)
    {
        var source = "contract A1\n    associate X1\ncontract A2\n    associate X2\nstruct Tw {origin a, origin b}\n    Self is A1\n    associate A1.X1 is Option<ref{b}/ref{a}/i32>\n    Self is A2\n    associate A2.X2 is Option<ref{a}/ref{b}/i32>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\ncontract P\ncontract P1: P\ncontract P2: P\nstruct Op<T>\n    Self is P1 when T is A1\n    Self is P2 when T is A2\n    public let v: Option<T>\nstruct Bp<T is P>\n    public let v: Option<T>\n" +
            $"struct D {{origin c, origin d}}\n{clause}    public let f: Option<Bp<Op<Tw{{a: c, b: d}}>>>\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    {given}\n    let w: Option<{type}> = .None\n    return 0\n";
        OriginRelationDiagnosticTest.AssertRecords($"{type} {clause} {given}", source, records, null);
    }

    // SPEC 15.3.5 "computed once per declaration ..., never by expanding instantiations. Each is the least fixed point", 8.3.3: a formation that
    // its own occurrence holds at other Origins, at the same Type or at a taller one, needs the conditions of both (`g2242/c2/p/perm`, `tall`); one that grows through it
    // (`S<(T, T)>`, `S<Option<T>>`) ends, its declaration and its use valid (`grow-tt-v`, `grow-opt-use-v`). One that grows through a projection
    // (`S<T.(N).Next>`) needs a recursive Contract and ends with that Contract's record alone (SPEC 8.3.3, `grow-ev-use`).
    [Theory]
    [InlineData("Nt<i32>", "T")]
    [InlineData("Nt<i32>", "Option<i32>")]
    public void ARecursiveFormationIsAFixedPoint(string type, string argument)
    {
        var declarations = $"{S}{Bt}struct Nt<T> {{origin c, origin d}}\n    public let f: Option<Box<St<T>{{a: c, b: d}}>>\n    public let n: Option<rc/Nt<{argument}>{{c: d, d: c}}>\n";
        foreach (var (longer, records) in new[] { ("p", $"UnprovenOriginRelation_Kd Option<{type}{{c: p, d: q}}>"), ("q", string.Empty) })
        {
            OriginRelationDiagnosticTest.AssertRecords($"{argument} {longer}", $"{declarations}func k(p: ref/i32, q: ref/i32) -> i32\n    p outlives q\n    let w: Option<{type}{{c: {longer}, d: q}}> = .None\n    return 0\n", records, null);
        }
    }

    [Theory]
    [InlineData("grow-tt-v", "struct Gt<T> {origin a, origin b}\n    Self is M\n    associate M.Item is Option<ref{b}/ref{a}/i32>\n    public let z: Option<T>\n    public let w: Option<Wk<Gt<(T, T)>{a: a, b: b}>>\nfunc k(p: ref/i32, q: ref/i32) -> i32\n    p outlives q\n    let w: Option<Gt<i32>{a: p, b: q}> = .None\n    return 0\n", "")]
    [InlineData("grow-opt-use-v", "struct Gs<T> {origin a}\n    Self is M\n    associate M.Item is Option<ref{a}/T>\n    public let r: ref{a}/T\n    public let w: Option<Wk<Gs<Option<T>>{a}>>\nfunc use<T>(x: ref/T) -> i32\n    let w: Option<Gs<T>{x}> = .None\n    return 0\n", "")]
    [InlineData("grow-ev-use", "contract N\n    associate Next is N\nstruct Gs<T is N> {origin a}\n    Self is M\n    associate M.Item is Option<ref{a}/T>\n    public let r: ref{a}/T\n    public let w: Option<Wk<Gs<T.(N).Next>{a}>>\nfunc use<T is N>(x: ref/T) -> i32\n    let w: Option<Gs<T>{x}> = .None\n    return 0\n", "CyclicBinding_Kd contract")]
    public void AFormationThatGrowsThroughItsEvidenceEnds(string form, string source, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, "contract M\n    associate Item\nstruct Wk<X is M>\n    public let n: i32\n" + source, records, null);

    // SPEC 15.6.4 step 3: a call proves its instantiated inputs, a default's included, its result, and a construction its Type; the
    // callee's Origins are fixed at m and n; what its signature's Types use is located as each of its clauses, at the first input that names the
    // longer Origin (`g2242/c2/p/sigcall-inv`, `deflt-inv`, `res-inv`, `slotsol`, `g2242/review-m/p/ctor-i`).
    [Theory]
    [InlineData("an input", "func h {origin c, origin d} (w: Option<Box<S{a: c, b: d}>>, p: uniq/ref{c}/i32, q: uniq/ref{d}/i32) -> i32", "0", "h(.None, p, q)", ".None")]
    [InlineData("a default", "func h {origin c, origin d} (p: uniq/ref{c}/i32, q: uniq/ref{d}/i32, w: Option<Box<S{a: c, b: d}>> = .None) -> i32", "0", "h(p, q)", "p")]
    [InlineData("a result", "func h {origin c, origin d} (p: uniq/ref{c}/i32, q: uniq/ref{d}/i32) -> Option<Box<S{a: c, b: d}>>", ".None", "h(p, q)", "p")]
    [InlineData("a result below a layer", "func h {origin c, origin d} (p: uniq/ref{c}/i32, q: uniq/ref{d}/i32, z: ref/i32) -> Option<ref{z}/Box<S{a: c, b: d}>>", ".None", "h(p, q, z)", "p")]
    [InlineData("a construction", "struct Cn<T is K>\n    public let v: Option<T>\n    public init(v: Option<T>) => self.v = v@move\nfunc h {origin c, origin d} (p: uniq/ref{c}/i32, q: uniq/ref{d}/i32) -> Option<S{a: c, b: d}>", ".None", "Cn.init(h(p, q))", "Cn.init(h(p, q))")]
    [InlineData("a slot's solution", "struct S1<T> {origin b}\n    Self is K\n    public let y: ref{b}/i32\n    public let v: T\n    public func mk(self: ref/Self) -> Option<ref{b}/T> => .None\n    public func num(self: ref/Self) -> i32 => 0\nfunc h<T>(f: (Option<T>) -> i32) -> Option<T>", ".None", "h(func [] (x: Option<Box<S1<ref{m}/i32>{n}>>) -> i32 => 0)", "h(func [] (x: Option<Box<S1<ref{m}/i32>{n}>>) -> i32 => 0)", "")]
    public void ACallOwesTheConditionsOfTheTypesItForms(string form, string signature, string result, string call, string use, string clauses = "")
    {
        foreach (var given in new[] { string.Empty, "    m outlives n\n" })
        {
            var source = $"{S}{Bx}{signature}\n{clauses}    return {result}\nfunc k {{origin m, origin n}} (p: uniq/ref{{m}}/i32, q: uniq/ref{{n}}/i32, z: ref/i32, named: (ref{{m}}/i32, ref{{n}}/i32)) -> i32\n{given}    let r = {call}\n    return 0\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : $"UnprovenOriginRelation_Kd {use}", null);
        }
    }

    // SPEC 15.6.1, 15.6.4 step 3, 8.6.1 (PLAN G2017): a construction owes what the same call of a function owes, once and at the same place: what the constructor's signature
    // states of its Type (a Field's, which its body uses, a base's) at the first input that names the longer Origin, and what the Type's own Constraints, or its container's, need of
    // the arguments at the call.
    [Theory]
    [InlineData("a container's Constraint", S + "struct Out<T is K>\n    public struct In\n        public let v: Option<T>\n        public init(v: Option<T>) => self.v = v@move\nfunc mk<T is K>(v: Option<T>) -> Out<T>.In => Out<T>.In.init(v@move)\n", "v: Option<S{a: m, b: n}>", "Out<S{a: m, b: n}>.In.init(v@move)", "mk(v@move)", At)]
    [InlineData("a Constraint that an input's Type has too", S + "struct Cm<T is K>\n    public let n: i32\nstruct Cn<T is K>\n    public let v: Option<T>\n    public init(v: Option<T>, w: Option<Cm<T>>) => self.v = v@move\nfunc mk<T is K>(v: Option<T>, w: Option<Cm<T>>) -> Cn<T> => Cn<T>.init(v@move, w@move)\n", "v: Option<S{a: m, b: n}>", "Cn.init(v@move, .None)", "mk(v@move, .None)", At)]
    [InlineData("a conditional Copy, of a pair", S + "struct Q<T>\n    Self is Copy when T is K\n    public let n: i32\nstruct Cc<T is Copy>\n    public let v: Option<T>\n    public init(v: Option<T>) => self.v = v@move\nfunc mk<T is Copy>(v: Option<T>) -> Cc<T> => Cc<T>.init(v@move)\n", "v: Option<s{o}/Q<S{a: m, b: n}>>, o: ref/i32", "Cc.init(v@move)", "mk(v@move)", At)]
    [InlineData("a Field", Hosts + "struct Box" + Views + Make, "x: uniq/ref{m}/i32, y: uniq/ref{n}/i32", "Box.init(x@move, y@move)", "mk(x@move, y@move)", "UnprovenOriginRelation_Kd x@move")]
    [InlineData("a base", Hosts + "open struct Bs" + Views + "struct Box {origin q, origin h}: Bs{q: q, h: h}\n    public init(a: uniq/ref{q}/i32, b: uniq/ref{h}/i32): base(a@move, b@move) => ()\n" + Make, "x: uniq/ref{m}/i32, y: uniq/ref{n}/i32", "Box.init(x@move, y@move)", "mk(x@move, y@move)", "UnprovenOriginRelation_Kd x@move")]
    [InlineData("a clause", "struct Box" + Related + Make, "x: uniq/ref{m}/i32, y: uniq/ref{n}/i32", "Box.init(x@move, y@move)", "mk(x@move, y@move)", "UnprovenConstraint_Kd MADE")]
    [InlineData("a Field's layer", "struct Box" + Layered + Make, "x: uniq/ref{m}/i32, y: uniq/ref{n}/i32", "Box.init(x@move, y@move)", "mk(x@move, y@move)", "UnprovenConstraint_Kd MADE")]
    public void AConstructionOwesWhatItsFunctionOwes(string form, string declarations, string inputs, string construction, string call, string record)
    {
        foreach (var made in new[] { construction, call })
        {
            foreach (var given in new[] { string.Empty, "    m outlives n\n" })
            {
                var source = $"{declarations}func k<s/X> {{origin m, origin n}} ({inputs}, z: (ref{{m}}/i32, ref{{n}}/i32), u: Option<s/X>) -> i32\n    s is owner or ref\n{given}    let r = {made}\n    return 0\n";
                OriginRelationDiagnosticTest.AssertRecords($"{form}, {made} {given}", source, given.Length != 0 ? string.Empty : record.Replace("MADE", made, StringComparison.Ordinal), null);
            }
        }
    }

    // SPEC 15.6.4 step 3, 10.8, 15.6.1 (M's ruling `g2242/c2/m-ruling-step3.md`, 12-19; `form-sig-call`, `sigcall-nl`, `res`, `deflt`, `resfl`,
    // `ctor-own`, `case-own`, `slotbox`): an Origin of the callee's own signature takes a conformance's conditions as bounds, so with p and q
    // unrelated h's Origin of q is their meet; a Type argument of the call is solved without them and checked.
    [Theory]
    [InlineData("an input", "func h(w: Option<Box<S{a: p, b: q}>>, p: ref/i32, q: ref/i32) -> i32\n    return 0\n", "h(.None, p, q)", "")]
    [InlineData("a default", "func h(p: ref/i32, q: ref/i32, w: Option<Box<S{a: p, b: q}>> = .None) -> i32\n    return 0\n", "h(p, q)", "")]
    [InlineData("a result", "func h(p: ref/i32, q: ref/i32) -> Option<Box<S{a: p, b: q}>>\n    return .None\n", "h(p, q)", "")]
    [InlineData("a result's Field", Fl + "func h(p: ref/i32, q: ref/i32) -> Option<Fl{c: p, d: q}>\n    return .None\n", "h(p, q)", "")]
    [InlineData("a construction", "struct Dc {origin c, origin d}\n    public let r: ref{c}/i32\n    public let s: ref{d}/i32\n    public let f: Option<Box<S{a: c, b: d}>>\n    public init(r: ref{c}/i32, s: ref{d}/i32)\n        self.r = r\n        self.s = s\n        self.f = .None\n", "Dc.init(p, q)", "")]
    [InlineData("a Case", "enum En {origin c, origin d}\n    Two(ref{c}/i32, ref{d}/i32)\n    Bx(Option<Box<S{a: c, b: d}>>)\n", "En.Two(p, q)", "")]
    [InlineData("a Case, a layer", "enum En {origin c, origin d}\n    Two(ref{c}/i32, ref{d}/i32)\n    Bx(Option<ref{d}/ref{c}/i32>)\n", "En.Two(p, q)", "")]
    [InlineData("a Type argument of the call", "func h<T is K>(s: ref/T, w: Option<Box<T>>) -> i32\n    return 0\n", "h(s, .None)", "UnprovenOriginRelation_Kd h(s, .None)")] // T's Constraint, which h's Box<T> rests on
    public void ACalleesOwnOriginsTakeTheConditionsAsBounds(string form, string callee, string call, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{S}{Bx}{callee}func k(p: ref/i32, q: ref/i32, s: ref/S{{a: p, b: q}}) -> i32\n    let w = {call}\n    return 0\n", records, null);

    // SPEC 8.6.1 "also publishes the substituted Origin conditions of every other conformance that its verification uses as evidence": the
    // conformances that a binding's or the bound reference's Types use (`g2242/p/cyc-two`, `g2242/c2/p/confarg`), owed by each use of D's
    // conformance at gl's call; with the bound reference, gl's where clause's Type is an independent requirement too (15.6.1; PLAN G2788:
    // before, the call's owe read none of gl's Origins, selected no conformance and owed nothing).
    [Theory]
    [InlineData("a binding", "contract L\n    associate Two\nstruct D {origin c, origin d}\n    Self is L\n    associate L.Two is Option<Box<S{a: c, b: d}>>\n", "T is L", "UnprovenOriginRelation_Kd gl(s, p, q)")]
    [InlineData("the bound reference", "contract L<X>\nstruct D {origin c, origin d}\n    Self is L<Option<Box<S{a: c, b: d}>>>\n", "T is L<Option<Box<S{a: p, b: q}>>>", "UnprovenOriginRelation_Kd gl(s, p, q); UnprovenOriginRelation_Kd p")] // gl(s, p, q): the use of D's conformance (8.6.1); p: a Type that gl's where clause names, a clause of gl
    public void AConformancePublishesTheConditionsItsTypesUse(string form, string declarations, string bound, string records)
    {
        foreach (var given in new[] { string.Empty, "    p outlives q\n" })
        {
            var source = $"{S}{Bx}{declarations}func gl<{bound}>(t: ref/T, p: ref/i32, q: ref/i32) -> i32\n    return 0\nfunc k(p: ref/i32, q: ref/i32, s: ref/D{{c: p, d: q}}) -> i32\n{given}    return gl(s, p, q)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : records, null);
        }
    }

    // SPEC 8.6.1 "publishes the remaining ... conditions": what the conforming Type's own formation or Constraint gives (`g2242/c2/p/colform`,
    // `colprem`) is no condition of the conformance, a use of which k's assumed input reaches; the same atom at other Origins is (`colswap`).
    [Theory]
    [InlineData("colform-v", "struct D {origin c, origin d}\n    Self is L\n    associate L.Two is Option<Box<S{a: c, b: d}>>\n    public let f: Option<Box<S{a: c, b: d}>>\n", "D{c: p, d: q}", "")]
    [InlineData("colswap-i", "struct D {origin c, origin d}\n    Self is L\n    associate L.Two is Option<Box<S{a: d, b: c}>>\n    public let f: Option<Box<S{a: c, b: d}>>\n", "D{c: p, d: q}", "UnprovenOriginRelation_Kd gl(w)")]
    [InlineData("colprem-v", "struct D<T is K>\n    Self is L\n    associate L.Two is Option<Box<T>>\n    public let v: Option<T>\n", "D<S{a: p, b: q}>", "")]
    public void AConformancePublishesWhatItsTypeDoesNotGive(string form, string declaration, string type, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{S}{Bx}contract L\n    associate Two\nfunc gl<T is L>(t: ref/T) -> i32\n    return 0\n{declaration}func k(p: ref/i32, q: ref/i32, w: ref/{type}) -> i32\n    return gl(w)\n", records, null);

    // SPEC 15.6.1 "A definition may assume that the Types of its signature (... and `Self`) and the Types its Constraints name ... are
    // well-formed": what it assumes is owed by whoever uses it, so a declaration's own Self, a where clause's Type, and what a body takes from an input of that
    // Type owe nothing there. A nested signature's result is proven where it is written (15.3.4), from what Fl's own formation publishes.
    [Theory]
    [InlineData("self-v", "    Self is Mk\n", "    public init() => self.f = .None\n    public func me(self: ref/Self) -> i32\n        let t: Option<Self> = .None\n        let s = Self.init()\n        return 0\n", "    return gm(w)\n", "")]
    [InlineData("where-own-v", "", "", "    return 0\nfunc bk<W is Hold<Box<S{a: p, b: q}>>>(x: ref/W, p: ref/i32, q: ref/i32) -> i32\n    return 0\n", "")]
    [InlineData("where-and-v", "", "", "    return 0\ncontract Mr\n    func r(self: ref/Self) -> i32\nfunc bk<W is Mr and Hold<Box<S{a: p, b: q}>>>(x: ref/W, p: ref/i32, q: ref/i32) -> i32\n    return 0\n", "")]
    [InlineData("fldread-v", "", "", "    let y = w.f@ref\n    match w.f@ref\n        .Some(let x) => return 1\n        .None => return 0\n", "")]
    [InlineData("pass-v", "", "", "    let y = w\n    return h(p, q, y)\nfunc h(p: ref/i32, q: ref/i32, w: ref/Fl{c: p, d: q}) -> i32\n    return 0\n", "")]
    [InlineData("layfn-v", "    public let g: Option<ref{d}/((Option<Box<S{a: d, b: c}>>) -> i32)>\n", "", "    let y: Option<Fl{c: static, d: q}> = .None\n    return 0\n", "")]
    [InlineData("fnres-v", "    public let g: () -> Option<Box<S{a: c, b: d}>>\n", "", "    return 0\n", "")] // as a layer of the same Origins beside Fl's own (`c2/r2/p/w01-layres-v`, `w02-evres-v`, accepted on dev)
    [InlineData("fnres-i", "    public let g: () -> Option<Box<S{a: d, b: c}>>\n", "", "    return 0\n", "UnprovenOriginRelation_Kd Option<Box<S{a: d, b: c}>>")]
    public void WhatADefinitionAssumesOwesNothing(string form, string head, string members, string body, string records)
    {
        var declarations = S + Bx + "contract Mk\n    func me(self: ref/Self) -> i32\nfunc gm<T is Mk>(t: ref/T) -> i32\n    return t.me()\ncontract Hold<E>\n" + Fl.Replace("{origin c, origin d}\n", "{origin c, origin d}\n" + head, StringComparison.Ordinal) + members;
        OriginRelationDiagnosticTest.AssertRecords(form, $"{declarations}func k(p: ref/i32, q: ref/i32, w: ref/Fl{{c: p, d: q}}) -> i32\n{body}", records, null);
    }

    // SPEC 8.6.1, 11.6, 23.1.2 (PLAN G2242, G2426): what a stored Property's initializer owes is owed as in any body
    // (`g2242/c2/p/sp-fld-i`, I, accepted on dev 4bb46f279; `sp-fld-v`, V; labelled before their cells), by a call's Constraint or by the
    // formation of a Type that it writes (`hold-fl-i`, `hold-fl-v`). The rows' own form states no Type. Its expectation changed by the owner's
    // decision O-1106 no. 4 (PLAN G2975 (a)): the missing Type is an error of its own, which hides nothing that the initializer owes.
    [Theory]
    [InlineData("sp-fld-i", "p", "UnprovenOriginRelation_Kd A.tag<S{p}>()")]
    [InlineData("sp-fld-v", "static", "")]
    [InlineData("hold-fl-i", "p", "UnprovenOriginRelation_Kd Hl{p}", "Hl")]
    [InlineData("hold-fl-v", "static", "", "Hl")]
    public void AnInferredPropertysInitializerOwesTheConditionsItUses(string form, string origin, string records, string type = "S")
    {
        string Source(string annotation) => "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct S {origin a}\n    Self is K\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public func mk(self: ref/Self) -> Option<ref{static}/ref{a}/i32>\n        return .None\nstruct Hl {origin c}\n    public let f: Option<Box<S{c}>>\n" + Bx + "group A\n    public func tag<T" + (type == "S" ? " is K" : string.Empty) + ">() -> i32\n        return 0\nstruct H {origin p}\n    public let r: ref{p}/i32\n    public let n" + annotation + " = A.tag<" + type + "{" + origin + "}>()\n    public init(r: ref{p}/i32) => self.r = r\n";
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
        foreach (var given in new[] { string.Empty, "    x outlives y\n" })
        {
            var source = $"{Cv}func esc(x: ref/i32, y: ref/i32, b: Cv<Sc{{a: y, b: y}}>) -> ref{{y}}/i32\n{given}{body}";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd c.go(x)", null);
        }
    }

    // SPEC 15.6.1, 15.3.4 (PLAN G3020; `projleak/p/pj-{ann,opt}-*`, `g3052/p3/pj-top-i`): a local's Type owes what a projection in it stands for,
    // though its subject's Origins are all given. W-636's dev accepts both, and natively the Closure's result reads freed storage (91 for 5): z's Type
    // alone would relate s and q. With `s outlives q` they are valid and print 5.
    [Theory]
    [InlineData("an annotation", ": Option<In<ref{y}/i32>{x}.(Kk).X> = .None")]
    [InlineData("an expression's written Type", " = Option<In<ref{y}/i32>{x}.(Kk).X>.None")]
    public void ALocalOwesWhatTheProjectionInItsTypeStandsFor(string form, string written)
    {
        foreach (var given in new[] { string.Empty, "    y outlives x\n" })
        {
            var source = "contract Kk\n    associate X\nstruct In<T> {origin b}\n    Self is Kk\n    associate Kk.X is Option<ref{b}/T>\n    public init() => ()\n" +
                $"func f(x: ref/i32, y: ref/i32) -> ref{{x}}/i32\n{given}    let z{written}\n    let k = func [y, z@move] () -> ref{{x}}/i32 => y\n    return k()\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd In<ref{y}/i32>{x}.(Kk).X", null);
        }
    }

    // SPEC 8.6.1, 8.3.2 "This applies also to inherited conformances and paths through parent Contracts" (PLAN G2242; `g2242/review-m/p/n13-io-i`,
    // `n15-ioex-i`): what proves `T is Chi<A>` proves T's conformance to each ancestor as Chi instantiates it, whose reference has conditions of
    // its own, whether or not T declares it too. Each lent past its storage on d33b668fb; with `p outlives static` it is valid.
    [Theory]
    [InlineData("an ancestor", "")]
    [InlineData("an ancestor declared too", "    Self is Par<ref{static}/ref{a}/i32>\n")]
    public void AConformanceOwesItsAncestorsConditions(string form, string declared)
    {
        foreach (var given in new[] { string.Empty, "    x outlives static\n" })
        {
            var source = "contract Io\n    associate In\n    associate Out\ncontract Par<E>: Io\n    func cv(x: Self.In, w: Option<E>) -> Self.Out\ncontract Chi<A>: Par<ref{static}/A>\n" +
                $"struct Z {{origin a}}\n    Self is Chi<ref{{a}}/i32>\n{declared}    associate Io.In is ref{{a}}/i32\n    associate Io.Out is ref{{static}}/i32\n    public let x: Option<ref{{a}}/i32>\n" +
                "    public func cv(x: ref{a}/i32, w: Option<ref{static}/ref{a}/i32>) -> ref{static}/i32 => x\n" +
                "func gc<T is Chi<A>, A>(w: Option<T>, e: Option<A>, x: T.(Io).In) -> T.(Io).Out\n    return T.cv(x@move, .None)\n" +
                $"func esc(x: ref/i32) -> ref{{static}}/i32\n{given}    return gc<Z{{x}}, ref{{x}}/i32>(.None, .None, x)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd gc<Z{x}, ref{x}/i32>(.None, .None, x)", null);
        }
    }

    // SPEC 8.4.3, 8.6.1, 15.3.7 (PLAN G402): S's path to A is keyed as D writes it, A<Self> with D's Self. A's clause on P is read at S, so the
    // comparison of cv assumes the condition of the evidence `Q<S>{a: a, b: b} is Mk<S>`, `a outlives b`.
    [Theory]
    [InlineData(" is Mk<X>", "clean")]
    [InlineData("", "1*IncompatibleContractImplementation_Kd")]
    public void AComparisonAssumesTheEvidenceOfAnAncestorsClause(string clause, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "contract Mk<X>\n    associate W\nstruct Q<Y> {origin a, origin b}\n    Self is Mk<Y>\n    associate Mk<Y>.W is Option<ref{b}/ref{a}/i32>\n    public let n: Option<Y>\n" +
            "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n" +
            $"contract A<X>\n    associate In\n    associate Out\n    associate P{clause}\n    func cv(self: ref/Self, x: Self.In) -> Self.Out\ncontract D: A<Self>\n" +
            "struct S {origin a, origin b}\n    Self is D\n    associate A<Self>.In is ref{a}/i32\n    associate A<Self>.Out is ref{b}/i32\n" +
            "    associate A<Self>.P is Q<Self>{a: a, b: b}\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n" +
            "    public func cv(self: ref/Self, x: ref{a}/i32) -> ref{a}/i32 => x\n"));

    // SPEC 15.6.1 "A definition may assume that the Types of its signature (... and `Self`) ... are well-formed" (PLAN G2242;
    // OriginPremiseRule.Evidence): what the signature's, or the own Type's, published evidence needs is a premise of the body for every Type that
    // it forms, as each use proves it: V, refused on d33b668fb, `local-v` apart.
    [Theory]
    [InlineData("local-v", "func f {origin p, origin q} (x: ref{p}/i32, y: ref{q}/i32, b: Cv<Sc{a: p, b: q}>) -> ref{q}/i32\n    var c = b@move\n    return c.go(x)\n")]
    [InlineData("result-v", "func f(x: ref/i32, y: ref/i32) -> Cv<Sc{a: x, b: y}>\n    return Cv.init()\n")]
    [InlineData("accessor-v", Z + "struct A {origin p}\n    public let x: Option<ref{p}/i32>\n    public computed c: Cv<Z{p}>\n        get() => Cv.init()\n")]
    [InlineData("literal-v", Z + "func f(x: ref/i32) -> i32\n    let g = func [] (z: ref{x}/i32, w: Cv<Z{x}>) -> ref{static}/i32\n        var c = w@move\n        return c.go(z)\n    return 0\n")]
    [InlineData("own-v", "struct A {origin p, origin q}\n    public let c: Cv<Sc{a: p, b: q}>\n    public init() => self.c = Cv.init()\n    public func m(self: ref/Self, x: ref{p}/i32) -> ref{q}/i32\n        let h: Cv<Sc{a: p, b: q}> = Cv.init()\n        return h.go(x)\n")]
    public void WhatASignaturesTypesNeedIsAPremiseOfItsBody(string form, string declarations)
        => OriginRelationDiagnosticTest.AssertRecords(form, Cv + declarations, string.Empty, null);

    // The premise chooses no path of a conformance (SPEC 15.6.1, "Conditions of a conformance path": a condition that the same declaration
    // publishes because of conformance evidence is no such premise): Op<Tw> is P by the path that needs `c outlives d`, which D publishes, and by
    // the one that needs `d outlives c`, so neither path is proven and what is left of both is owed (`g2242/c2/p/tp-own-i`, I).
    [Fact]
    public void ThePublishedEvidenceDischargesNoPath()
    {
        const string Source = K + "contract A1\n    associate X1\ncontract A2\n    associate X2\nstruct Tw {origin a, origin b}\n    Self is K\n    Self is A1\n    associate A1.X1 is Option<ref{b}/ref{a}/i32>\n    Self is A2\n    associate A2.X2 is Option<ref{a}/ref{b}/i32>\n" + Fields + Members + Bx +
            "contract P\ncontract P1: P\ncontract P2: P\nstruct Op<T>\n    Self is P1 when T is A1\n    Self is P2 when T is A2\n    public let v: Option<T>\nstruct Bp<T is P>\n    public let v: Option<T>\n" +
            "struct D {origin c, origin d}\n    public let f: Option<Box<Tw{a: c, b: d}>>\n    public func g(self: ref/Self) -> i32\n        let w: Option<Bp<Op<Tw{a: c, b: d}>>> = .None\n        return 0\n";
        OriginRelationDiagnosticTest.AssertRecords("tp-own-i", Source, "UnprovenOriginRelation_Kd Option<Bp<Op<Tw{a: c, b: d}>>>", null);
    }

    // SPEC 8.6.1 "A declaration that publishes these obligations publishes their conjunction", 15.6.1, 8.9.2 (O-829 (D); `g2242/c2/r3/p/b6` to
    // `b9`, `d1` to `d23`): Op<Tw{..}> is P by two paths, one that needs `a outlives b` and one that needs `b outlives a`. A definition
    // chooses between them once, in its own scope: where nothing frees a path it assumes both conditions, and every use owes both, also
    // where the use's own premises free one (`q outlives p`). Fail-before on 812e1069b (a use chose again: each refused row but the first
    // was accepted) and on e7641911d (a definition assumed neither: each valid row but the two with `v outlives u` and MA alone was refused).
    [Theory]
    [InlineData(Fw, "", null)]
    [InlineData(Fw, Both + Wpq + "    return f(w@move, x, y)\n", "")]
    [InlineData(Fw, "    y outlives x\n" + Wpq + "    return f(w@move, x, y)\n", "f(w@move, x, y)")]
    [InlineData(Fw, "    y outlives x\n" + Wpq + "    let g = f\n    return g(w@move, x, y)\n", "g(w@move, x, y)")] // as its direct call: f's conditions bound u and v to (p and q)
    [InlineData(Fw, "    x outlives y\n" + Wpq + "    let g = f\n    return g(w@move, x, y)\n", "")]
    [InlineData(Kw + "struct Im\n    Self is Kw\n    public let n: i32\n    public " + Mw + "        return x\n", "", null)]
    [InlineData(Kw + "func g<T is Kw> {origin tA, origin tB} (s: ref/T, " + Ww + ", x: ref/i32, y: ref/i32) -> ref{y}/i32\n    tA outlives x\n    x outlives tA\n    tB outlives y\n    y outlives tB\n    return s.m(w@move, x, y)\n", "", null)]
    [InlineData(Kw + "func g<T is Kw>(s: ref/T, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    y outlives x\n" + Wpq + "    return s.m(w@move, x, y)\n", "", "s.m(w@move, x, y)")]
    [InlineData(Gw, "", null)]
    [InlineData(Gw, Both + Wpq + "    var g = Gw.init(x, y)\n    g.put(w@move)\n    return g.o\n", "")]
    [InlineData(Gw, "    y outlives x\n" + Wpq + "    var g = Gw.init(x, y)\n    g.put(w@move)\n    return g.o\n", "g.o")]
    [InlineData("", Both + Wpq + "    let h0: Option<Tw{a: origin sa, b: origin sb}> = .None\n    let c = " + Cw + "    return c(w@move, x)\n", "")]
    [InlineData("", "    y outlives x\n" + Wpq + "    let h0: Option<Tw{a: origin sa, b: origin sb}> = .None\n    let c = " + Cw + "    return c(w@move, x)\n", "c(w@move, x)")]
    [InlineData("struct Hk<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\n", "    let h0: Option<Tw{a: origin sa, b: origin sb}> = .None\n    let c = " + Cw + "    let h = Hk.init(c@move)\n    return y\n", "")] // a Closure's Type states none of them
    [InlineData("", Both + Nw + Wpq + "    return n(w@move, x)\n", "")]
    [InlineData("", "    y outlives x\n" + Nw + Wpq + "    return n(w@move, x)\n", "w@move")]
    [InlineData("func f {origin tA, origin tB} (" + Ww + ", x: ref/i32, y: ref/i32) -> ref{y}/i32\n    tA outlives x\n    x outlives tA\n    tB outlives y\n    y outlives tB\n    y outlives x\n    return y\n", "    y outlives x\n" + Wpq + "    return f(w@move, x, y)\n", "")]
    [InlineData("func f<T is A1>(w: Option<Bp<Op<T>>>, y: ref/i32) -> ref{y}/i32\n    return y\n", "    x outlives y\n" + Wpq + "    return f(w@move, y)\n", "")]
    [InlineData("func f<T is A1>(w: Option<Bp<Op<T>>>, y: ref/i32) -> ref{y}/i32\n    return y\n", "    y outlives x\n" + Wpq + "    return f(w@move, y)\n", "f(w@move, y)")]
    public void ADefinitionChoosesThePathsOnceAndEachUseOwesItsChoice(string declarations, string body, string? failure)
    {
        const string Source = K + "contract A1\n    associate X1\ncontract A2\n    associate X2\nstruct Tw {origin a, origin b}\n    Self is K\n    Self is A1\n    associate A1.X1 is Option<ref{b}/ref{a}/i32>\n    Self is A2\n    associate A2.X2 is Option<ref{a}/ref{b}/i32>\n" + Fields + Members +
            "contract P\ncontract P1: P\ncontract P2: P\nstruct Op<T>\n    Self is P1 when T is A1\n    Self is P2 when T is A2\n    public let v: Option<T>\nstruct Bp<T is P>\n    public let v: Option<T>\n";
        var use = body.Length == 0 ? string.Empty : "func esc(x: ref/i32, y: ref/i32) -> ref{y}/i32\n" + body;
        OriginRelationDiagnosticTest.AssertRecords(failure ?? "the definition", Source + declarations + use, string.IsNullOrEmpty(failure) ? string.Empty : "UnprovenOriginRelation_Kd " + failure, null);
    }

    // SPEC 15.3.7, 8.6.3 (PLAN G2242; `g2242/c2/r2/p/c21`, `c23`, `c24`): a comparison owes what the implementation's Types use as evidence, which
    // its body assumes and the required signature does not give.
    [Theory]
    [InlineData("a Function Item", "func im {origin u} (x: ref{u}/i32, w: Option<Cv<Z{u}>>) -> ref{static}/i32 => x\n", "im")]
    [InlineData("a Function Type's value", "", "g@move")]
    [InlineData("a Closure", "", "func [] (z: ref{p}/i32, w: Option<Cv<Z{p}>>) -> ref{static}/i32 => z")]
    public void AComparisonOwesTheEvidenceOfItsImplementation(string form, string declarations, string implementation)
    {
        foreach (var given in new[] { string.Empty, "    p outlives static\n" })
        {
            var source = $"{Cv}{Z}{declarations}func k {{origin p}} (g: (ref{{p}}/i32, Option<Cv<Z{{p}}>>) -> ref{{static}}/i32, x: ref{{p}}/i32) -> ref{{static}}/i32\n{given}" +
                $"    let h: (ref{{p}}/i32, Option<Cv<Z{{static}}>>) -> ref{{static}}/i32 = {implementation}\n    return h(x, .None)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : $"UnprovenOriginContract_Kd {implementation}", null);
        }
    }

    // SPEC 15.3.7: the comparison assumes the required signature's Types well formed, what they use as evidence included, so an implementation
    // of the same Types owes nothing, whatever the use relates (PLAN G2242; `g2242/c2/r2/p/y12-itemin-v`, `y13-local-v`, `y15-wit-v`, V).
    [Theory]
    [InlineData("an argument", "func hin {origin u, origin v} (f: (ref{u}/i32, uniq/ref{v}/i32, Option<Cv<Sc{a: u, b: v}>>) -> i32, x: ref{u}/i32, z: uniq/ref{v}/i32) -> i32\n    return 0\nfunc k(x: ref/i32, y: uniq/ref/i32) -> i32 => hin(pin, x, y)\n")]
    [InlineData("a local", "func k {origin q} (x: ref/i32, y: uniq/ref{q}/i32) -> i32\n    let f: (ref{x}/i32, uniq/ref{q}/i32, Option<Cv<Sc{a: x, b: q}>>) -> i32 = pin\n    return 0\n")]
    [InlineData("a witness", "contract Rq\n    func m {origin u, origin v} (self: ref/Self, x: ref{u}/i32, z: uniq/ref{v}/i32, b: Option<Cv<Sc{a: u, b: v}>>) -> i32\nstruct Im\n    Self is Rq\n    public init() => ()\n    public func m {origin u, origin v} (self: ref/Self, x: ref{u}/i32, z: uniq/ref{v}/i32, b: Option<Cv<Sc{a: u, b: v}>>) -> i32\n        z@follow = x\n        return 0\n")]
    [InlineData("a witness's result", "contract Rq\n    func m {origin u, origin v} (self: ref/Self, x: ref{u}/i32, y: ref{v}/i32, b: Option<Cv<Sc{a: u, b: v}>>) -> ref{v}/i32\nstruct Im\n    Self is Rq\n    public init() => ()\n    public func m {origin u, origin v} (self: ref/Self, x: ref{u}/i32, y: ref{v}/i32, b: Option<Cv<Sc{a: u, b: v}>>) -> ref{u}/i32\n        return x\n")]
    [InlineData("a witness's input", "contract Rq\n    func m {origin u, origin v} (self: ref/Self, x: ref{u}/i32, y: ref{v}/i32, b: Option<Cv<Sc{a: u, b: v}>>) -> i32\nstruct Im\n    Self is Rq\n    public init() => ()\n    public func m {origin v} (self: ref/Self, x: ref{v}/i32, y: ref{v}/i32, b: Option<Cv<Sc{b: v}>>) -> i32\n        return 0\n")]
    [InlineData("a local's result", "func im {origin u, origin v} (x: ref{u}/i32, y: ref{v}/i32, b: Option<Cv<Sc{a: u, b: v}>>) -> ref{u}/i32\n    return x\nfunc k(x: ref/i32, y: ref/i32) -> i32\n    let f: (ref{x}/i32, ref{y}/i32, Option<Cv<Sc{a: x, b: y}>>) -> ref{y}/i32 = im\n    return 0\n")]
    public void AComparisonAssumesTheEvidenceOfItsRequiredSignature(string form, string declarations)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{Cv}func pin {{origin u, origin v}} (x: ref{{u}}/i32, z: uniq/ref{{v}}/i32, b: Option<Cv<Sc{{a: u, b: v}}>>) -> i32\n    z@follow = x\n    return 0\n{declarations}", string.Empty, null);

    // SPEC 15.6.4 (PLAN G2242; `g2242/c2/r2/p/q09b-loan-i`): the callee's contract lets its result keep x's Loan, since its input's Type needs
    // `u outlives v`, and the call proves it: accepted on d33b668fb, which read the replaced storage.
    [Theory]
    [InlineData("    a = [9, 9, 9, 9]\n    Console.writeLine(\"\\(r@follow)\")\n", false)]
    [InlineData("    Console.writeLine(\"\\(r@follow)\")\n    a = [9, 9, 9, 9]\n", true)]
    public void ACallsResultKeepsALoanThroughItsSignaturesEvidence(string end, bool valid)
        => Assert.Equal(valid ? string.Empty : "ComparisonLoanConflict_Kd a = [9, 9, 9, 9]", MirBorrowsTest.Records(
            $"{Cv}func fg {{origin u, origin v}} (x: ref{{u}}/i32, y: ref{{v}}/i32, b: Cv<Sc{{a: u, b: v}}>) -> ref{{v}}/i32\n    return b.go(x)\n" +
            $"public func main()\n    var a: Array<i32> = [7, 7, 7, 7]\n    let one: i32 = 5\n    let r = fg(a[0]@ref, one@ref, Cv.init())\n{end}"));

    // The same for what the Type arguments of the call bring (`g2242/c2/review-m/p2/rv1-ref-i`, `rv4-owner-i`, `rv7-two-i`, `rv10-store-i`): the
    // instance D{c: c, d: d} is well formed only where `c outlives d`, by its Field's Type alone, so its implementation may keep x: each accepted on
    // 36bc80ecb, which read the replaced storage.
    [Theory]
    [InlineData("a borrowed instance", "func gsh<T is Sh>(w: ref/T, x: T.I, y: T.O) -> T.O\n    return T.sh(x@move, y@move)\n", "    let d = D.init()\n    let r = gsh(d@ref, a[0]@ref, one@ref)\n")]
    [InlineData("an owned instance", "func gsh<T is Sh>(w: T, x: T.I, y: T.O) -> T.O\n    return T.sh(x@move, y@move)\n", "    let r = gsh(D.init(), a[0]@ref, one@ref)\n")]
    [InlineData("two calls", "func gs0<T is Sh>(w: ref/T, x: T.I, y: T.O) -> T.O\n    return T.sh(x@move, y@move)\nfunc gsh<T is Sh>(w: ref/T, x: T.I, y: T.O) -> T.O\n    return gs0(w, x@move, y@move)\n", "    let d = D.init()\n    let r = gsh(d@ref, a[0]@ref, one@ref)\n")]
    [InlineData("a store", "func gst<T is Sh>(w: ref/T, x: T.I, z: uniq/T.O) -> ()\n    T.st(x@move, z)\n", "    let d = D.init()\n    var r: ref/i32 = one@ref\n    gst(d@ref, a[0]@ref, r@uniq)\n")]
    public void ACallsResultKeepsALoanThroughItsInstancesEvidence(string form, string callee, string call)
    {
        foreach (var (end, records) in new[] { (Used + Replaced, string.Empty), (Replaced + Used, "ComparisonLoanConflict_Kd a = [9, 9, 9, 9]") })
        {
            var source =
                $"{Cv}contract Sh\n    associate I\n    associate O\n    func sh(x: Self.I, y: Self.O) -> Self.O\n    func st(x: Self.I, z: uniq/Self.O) -> ()\n" +
                "struct D {origin c, origin d}\n    Self is Sh\n    associate Sh.I is ref{c}/i32\n    associate Sh.O is ref{d}/i32\n    public let f: Option<Cv<Sc{a: c, b: d}>>\n    public init() => self.f = .None\n" +
                "    public func sh(x: ref{c}/i32, y: ref{d}/i32) -> ref{d}/i32 => x\n    public func st(x: ref{c}/i32, z: uniq/ref{d}/i32) -> () => z@follow = x\n" +
                $"{callee}public func main()\n    var a: Array<i32> = [7, 7, 7, 7]\n    let one: i32 = 5\n{call}{end}";
            Assert.Equal((form, records), (form, MirBorrowsTest.Records(source)));
        }
    }

    // The same for a Type argument that the signature names below a projection alone (SPEC 15.6.1, 15.6.4 step 3; `g2242/c2/r3/review/p/r1-*-i` to
    // `r12-*-i`): the conformance that the call hands is E{a: a, b: b}'s, a well-formed Type, whose Field gives `a outlives b` by a layer, a declared relation
    // or evidence, so ot may turn its input into its output. Fail-before on 21edd798e: each was accepted and read the replaced storage.
    [Theory]
    [InlineData("a layer", "Option<ref{b}/ref{a}/i32>", "ge<E>(a[0]@ref)")]
    [InlineData("a declared relation", "Option<Rb{a: a, b: b}>", "ge<E>(a[0]@ref)")]
    [InlineData("evidence", "Option<Cv<Sc{a: a, b: b}>>", "ge<E>(a[0]@ref)")]
    [InlineData("a method's", "Option<Cv<Sc{a: a, b: b}>>", "Me.init().ge<E>(a[0]@ref)")]
    [InlineData("one of two", "Option<Cv<Sc{a: a, b: b}>>", "g2<i32, E>(1, a[0]@ref)")]
    [InlineData("in parentheses", "Option<Cv<Sc{a: a, b: b}>>", "(ge<E>)(a[0]@ref)")]
    [InlineData("below another Type", "Option<Cv<Sc{a: a, b: b}>>", "ge<Wo<E>>(a[0]@ref)")]
    public void ACallsResultKeepsALoanThroughTheFormationOfAHandedSelf(string form, string field, string call)
    {
        foreach (var (end, records) in new[] { (Used + Replaced, string.Empty), (Replaced + Used, "ComparisonLoanConflict_Kd a = [9, 9, 9, 9]") })
        {
            var source =
                $"{Cv}contract Ot\n    associate I\n    associate O\n    func ot(x: Self.I) -> Self.O\nstruct Rb {{origin a, origin b}}\n    a outlives b\n    public let x: Option<ref{{a}}/i32>\n    public let y: Option<ref{{b}}/i32>\n" +
                $"struct E {{origin a, origin b}}\n    Self is Ot\n    associate Ot.I is ref{{a}}/i32\n    associate Ot.O is ref{{b}}/i32\n    public let w: {field}\n    public func ot(x: ref{{a}}/i32) -> ref{{b}}/i32 => x\n" +
                "struct Wo<T>\n    Self is Ot when T is Ot\n        associate Ot.I is T.I\n        associate Ot.O is T.O\n        public func ot(x: T.I) -> T.O => T.ot(x@move)\n    public let v: Option<T>\n" +
                "func ge<T is Ot>(x: T.I) -> T.O\n    return T.ot(x@move)\nfunc g2<U, T is Ot>(u: U, x: T.I) -> T.O\n    return T.ot(x@move)\n" +
                "struct Me\n    public init() => ()\n    public func ge<T is Ot>(self: ref/Self, x: T.I) -> T.O\n        return T.ot(x@move)\n" +
                $"public func main()\n    var a: Array<i32> = [7, 7, 7, 7]\n    let r = {call}\n{end}";
            Assert.Equal((form, records), (form, MirBorrowsTest.Records(source)));
        }
    }

    // A handed conformance's Self takes no Type from the where clause's premises: K's Self stores `ref{static}/T`, which g's clause names too,
    // so g assumes that T's Origins outlive static (SPEC 15.6.1; O-789 (P)) and its result may be c's borrow (`g2242/c2/r3c/p/{j1-ref,j5-two}-i`).
    [Theory]
    [InlineData("one", "", "", "    func mk(x: E) -> E\n")]
    [InlineData("beside another", "U is Sh, ", "Sv<ref{static}/ref{c}/i32>, ", "")]
    public void AHandedSelfLeavesTheWhereClausesPremises(string form, string parameter, string argument, string member)
    {
        foreach (var (end, records) in new[] { ("    let s = r@follow\n    c@follow = 5\n", string.Empty), ("    c@follow = 5\n    let s = r@follow\n", "ComparisonLoanConflict_Kd c@follow = 5") })
        {
            var source =
                $"contract Mark<E>\n{member}struct Wk<V>\n    Self is Mark<V>\n    public let v: Option<V>\n    public func mk(x: V) -> V => x@move\n" +
                "contract Sh\n    associate I\n    func sh(x: Self.I) -> Self.I\nstruct Sv<V>\n    Self is Sh\n    associate Sh.I is V\n    public let v: Option<V>\n    public func sh(x: V) -> V => x@move\n" +
                $"func g<T, {parameter}K is Mark<ref{{static}}/T>>(t: ref/T) -> ref{{static}}/i32\n    return $abort(\"x\")\n" +
                "func u(c: uniq/i32) -> i32\n    c outlives static\n    let b = c@follow@ref\n" +
                $"    let r = g<ref{{c}}/i32, {argument}Wk<ref{{static}}/ref{{c}}/i32>>(b@ref)\n{end}    return s\npublic func main() => ()\n";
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
            "struct V2 {origin a, origin b}\n    public let w: Option<ref{b}/ref{a}/i32>\n    public init(w: Option<ref{b}/ref{a}/i32>) => self.w = w\n" +
            "func none<T>() -> Option<T> => .None\nfunc size<T>() -> i32 => 4\nfunc same<T>(x: T, y: T) -> T => x@move\nfunc dbl(x: ref/i32) -> i32 => x@follow\n" +
            $"public func main()\n    var a: Array<i32> = [7, 7, 7, 7]\n{body}    Console.writeLine(\"\\(r)\")\n";
        Assert.Equal(string.Empty, MirBorrowsTest.Records(source));
    }

    // SPEC 15.3.5, Input premises (`g2242/c2/review-m/p2/vb10-fld-i`): a stored signature's input gives `p outlives static` by the conformance that its
    // Type uses, so p, the longer end, is invariant: Fs{p0} is no Fs{static}. Accepted on 36bc80ecb.
    [Theory]
    [InlineData("Cv<Z{p}>", "UnprovenOriginRelation_Kd f@move")]
    [InlineData("ref{p}/i32", "")]
    public void AStoredSignaturesEvidenceIsAnOccurrence(string input, string records)
        => OriginRelationDiagnosticTest.AssertRecords(input, $"{Cv}{Z}struct Fs {{origin p}}\n    public let f: (ref{{p}}/i32, Option<{input}>) -> i32\nfunc cvt {{origin p0}} (f: Fs{{p0}}, x: ref{{p0}}/i32) -> Fs{{static}} => f@move\n", records, null);

    // SPEC 8.6.1, 15.6.1: a conformance assumes its own conditions (`Item`'s Type needs `a outlives b`, so a result at a fits Item's b), each use owes
    // them, and its least set rests on no other evidence: a conformance whose binding uses itself gives nothing (8.3.3; `r3/p/c1-self-i`).
    [Theory]
    [InlineData("its binding", "contract M\n    associate Item\n    func it(self: ref/Self) -> Self.Item\nstruct Zk {origin a, origin b}\n    Self is M\n    associate M.Item is (ref{b}/i32, Option<Cv<Sc{a: a, b: b}>>)\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public func it(self: ref/Self) -> (ref{a}/i32, Option<Cv<Sc{a: a, b: b}>>)\n        return (self.x, .None)\n", "")]
    [InlineData("itself", "struct Y {origin c, origin d}\n    Self is Conv\n    associate Conv.In is ref{c}/i32\n    associate Conv.Out is ref{d}/i32\n    associate Conv.Wit is Option<Cv<Y{c: c, d: d}>>\n    public let k: Option<(ref{c}/i32, ref{d}/i32)>\n    public func cv(x: ref{c}/i32, w: Option<Cv<Y{c: c, d: d}>>) -> ref{d}/i32\n        return x\n    public func wt() -> Option<Cv<Y{c: c, d: d}>>\n        return .None\n", "UnprovenOriginRelation_Kd x")]
    public void AConformanceAssumesItsOwnConditionsAlone(string form, string declarations, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, $"{Cv}{declarations}", records, null);

    // SPEC 8.6.1, 8.6.3, 15.6.1 (PLAN G2676; `slotuse/f5/joint/w3/p/ev-*`): a comparison assumes what each use of the conformance proves: the
    // conditions of the evidence for the Constraints of its Contract and of its reference's Containers, and for the requirement's own, which
    // the conformance publishes where `look` takes them (SPEC 8.6.1 as of 12-25; PLAN G3402), so that a use of `num` alone owes them too. `look`'s input needs `a outlives b` by them; the declaration states nothing.
    [Theory]
    [InlineData("the reference", "contract Ho<B is Keeper>\n    func num(self: ref/Self) -> i32\n    func look(self: ref/Self, x: Option<Shelf<B>>) -> i32\n", "    Self is Ho<Pair{a: a, b: b}>\n", "X is Ho<B>, B is Keeper", "    return x.num()\n")]
    [InlineData("an associated Type", "contract Ho\n    associate B is Keeper\n    func num(self: ref/Self) -> i32\n    func look(self: ref/Self, x: Option<Shelf<Self.B>>) -> i32\n", "    Self is Ho\n    associate B is Pair{a: a, b: b}\n", "X is Ho, B", "    return x.num()\n")]
    [InlineData("the reference's Container", "struct G<B is Keeper>\n    public contract Ho\n        func num(self: ref/Self) -> i32\n        func look(self: ref/Self, x: Option<Shelf<B>>) -> i32\n", "    Self is G<Pair{a: a, b: b}>.Ho\n", "X is G<B>.Ho, B is Keeper", "    return x.num()\n")]
    [InlineData("the requirement's clause", "contract Ho<B>\n    func num(self: ref/Self) -> i32\n    func look(self: ref/Self, x: Option<Shelf<B>>) -> i32\n        B is Keeper\n", "    Self is Ho<Pair{a: a, b: b}>\n", "X is Ho<B>, B is Keeper", "    return x.look(.None)\n")]
    [InlineData("the requirement's clause, another member called", "contract Ho<B>\n    func num(self: ref/Self) -> i32\n    func look(self: ref/Self, x: Option<Shelf<B>>) -> i32\n        B is Keeper\n", "    Self is Ho<Pair{a: a, b: b}>\n", "X is Ho<B>, B", "    return x.num()\n")]
    public void AComparisonAssumesWhatEachUseOfItsConformanceProves(string form, string contract, string conformance, string slots, string use)
    {
        foreach (var given in new[] { string.Empty, "    p outlives q\n" })
        {
            var source = "contract Keeper\n    associate Kept\nstruct Pair {origin a, origin b}\n    Self is Keeper\n    associate Kept is ref{b}/ref{a}/i32\n    public let first: ref{a}/i32\n    public let second: ref{b}/i32\n" +
                $"struct Shelf<T is Keeper>\n    public let item: Option<T>\n{contract}struct Hx {{origin a, origin b}}\n{conformance}    public let x: ref{{a}}/i32\n    public let y: ref{{b}}/i32\n    public func num(self: ref/Self) -> i32 => 1\n" +
                "    public func look(self: ref/Self, x: Option<Shelf<Pair{a: a, b: b}>>) -> i32\n        return 0\n" +
                $"func g<{slots}>(x: ref/X, b: Option<B>) -> i32\n{use}func k(p: ref/i32, q: ref/i32, h: ref/Hx{{a: p, b: q}}, w: Option<Pair{{a: p, b: q}}>) -> i32\n{given}    return g(h, w@move)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length == 0 ? "UnprovenOriginRelation_Kd g(h, w@move)" : string.Empty, null);
        }
    }

    // The same as a relation between the Types compared: the result at `a` fits the required one by the row that the evidence or the Container's own
    // clause needs, and a use where nothing proves it is refused (`rv/p/evi-leak-*`, `ctn3-res-v`, `ctn-use-v`).
    [Theory]
    [InlineData("the reference", "contract Keeper\n    associate Kept\nstruct Pair {origin a, origin b}\n    Self is Keeper\n    associate Kept is ref{b}/ref{a}/i32\n    public let first: ref{a}/i32\n    public let second: Option<ref{b}/i32>\nstruct Shelf<T is Keeper>\n    public let item: Option<T>\ncontract Ho<B is Keeper>\n    func look(self: ref/Self, x: Option<Shelf<B>>) -> ref{static}/i32\nstruct Hx {origin a}\n    Self is Ho<Pair{a: a, b: static}>\n    public let x: ref{a}/i32\n    public func look(self: ref/Self, x: Option<Shelf<Pair{a: a, b: static}>>) -> ref{a}/i32\n        return self.x\nfunc use<X is Ho<B>, B is Keeper>(x: ref/X, b: Option<B>) -> ref{static}/i32\n    return x.look(.None)\nfunc k {origin s} (h: ref/Hx{s}, w: Option<Pair{a: s, b: static}>) -> ref{static}/i32\n", "s outlives static", "use(h, w@move)")]
    [InlineData("the Container's clause", "struct G {origin a, origin b}\n    a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public contract K\n        func f(self: ref/Self) -> ref{b}/i32\nstruct N {origin p, origin q}\n    Self is G{a: p, b: q}.K\n    public let x: ref{p}/i32\n    public let y: ref{q}/i32\n    public func f(self: ref/Self) -> ref{p}/i32 => self.x\nfunc via<X is G{a: v, b: w}.K>(x: ref/X, v: ref/i32, w: ref/i32) -> ref{w}/i32\n    return x.f()\nfunc k(z: ref/N{p: v, q: w}, v: ref/i32, w: ref/i32) -> ref{w}/i32\n", "v outlives w", "via(z, v, w)")]
    public void AComparisonsResultRestsOnWhatEachUseProves(string form, string declarations, string relation, string use)
    {
        OriginRelationDiagnosticTest.AssertRecords(form, $"{declarations}    {relation}\n    return {use}\n", string.Empty, null);
        OriginRelationDiagnosticTest.AssertRecords($"{form} at a use", $"{declarations}    return {use}\n", $"UnprovenOriginRelation_Kd {use}", null);
    }

    // SPEC 8.5.4, 15.3.4, 8.6.1 (PLAN G2242, G2498; `b-w606/s607/p/mg-{dir,nin,refn}-call-*`): the domain of a family that a conformance's binding or
    // bound reference applies, among a nested signature's inputs too, is its conformance's condition, not its declaration's: H states nothing
    // (the binding alone was refused on d33b668fb) and each use owes it (the nested ones were owed nowhere there).
    [Theory]
    [InlineData("a binding", "    Self is C\n    associate Fn is X.(KV).View{q, w}\n", "C")]
    [InlineData("a nested input of a binding", "    Self is C\n    associate Fn is (X.(KV).View{q, w}) -> i32\n", "C")]
    [InlineData("a nested input of the bound reference", "    Self is Mark<(X.(KV).View{q, w}) -> i32>\n", "Mark<(i32) -> i32>")]
    public void AFamilysDomainInAConformanceIsOwedAtEachUse(string form, string conformance, string contract)
    {
        foreach (var given in new[] { string.Empty, "    h.q outlives h.w\n" })
        {
            var source = "contract KV\n    associate View{origin a, origin b}\n        a outlives b\nstruct S0\n    Self is KV\n    associate View{_, _} is i32\n    public init() => ()\ncontract C\n    associate Fn\ncontract Mark<E>\n" +
                $"struct H<X is KV> {{origin q, origin w}}\n{conformance}    public let p: Option<(ref{{q}}/bool, ref{{w}}/bool)>\n    public let x: Option<X>\n" +
                $"func use<T is {contract}>(t: ref/T) -> i32\n    return 0\nfunc u(h: ref/H<S0>) -> i32\n{given}    return use(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd use(h)", null);
        }
    }

    // SPEC 8.6.1, 15.6.1 (PLAN G3020; `subject/b2/p/{d,c}-*`): a conformance's column takes the Types of its bindings and of its bound reference as
    // written: a projection's subject and the Types in it, which the resolved Type (`X` is i32) no longer names. The declaration states
    // nothing, and each use owes the condition; one of a parent's conformance alone does not (SPEC 8.8.3).
    [Theory]
    [InlineData("a subject", "    Self is Hs\n    associate Hs.I is Option<" + Zx + ">\n", "Hs", true)]
    [InlineData("a Type in a subject", "    Self is Hs\n    associate Hs.I is Option<Zh<Option<ref{b}/ref{a}/i32>>.(Kk).X>\n", "Hs", true)]
    [InlineData("a subject in a subject", "    Self is Hs\n    associate Hs.I is Zh<" + Zx + ">.(Kk).X\n", "Hs", true)]
    [InlineData("a subject in a nested input", "    Self is Hs\n    associate Hs.I is (" + Zx + ") -> i32\n", "Hs", true)]
    [InlineData("a nested input in a subject", "    Self is Hs\n    associate Hs.I is Zh<(ref{b}/ref{a}/i32) -> i32>.(Kk).X\n", "Hs", false)] // the signature's own premise
    [InlineData("the bound reference", "    Self is Mark<" + Zx + ">\n", "Mark<i32>", true)]
    [InlineData("the reference of a child alone", "    Self is Mark<" + Zx + ">\n", "Hp", false)]
    public void AConformanceOwesTheConditionsOfItsTypesAsWritten(string form, string conformance, string contract, bool owed)
    {
        foreach (var given in new[] { string.Empty, "    h.a outlives h.b\n" })
        {
            var source = $"{Zn}contract Hs\n    associate I\ncontract Hp\ncontract Mark<E>: Hp\n" +
                $"struct H {{origin a, origin b}}\n{conformance}    public let p: Option<(ref{{a}}/bool, ref{{b}}/bool)>\nfunc use<T is {contract}>(t: ref/T) -> i32\n    return 0\nfunc u(h: ref/H) -> i32\n{given}    return use(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, owed && given.Length == 0 ? "UnprovenOriginRelation_Kd use(h)" : string.Empty, null);
        }
    }

    // SPEC 8.6.1, 8.5.4: the conformance's verification alone assumes such a condition (`cv` returns x at b), never a member; a subject's Constraint is
    // judged where it is written, and a relation over a family's own Origin is its specification's.
    [Theory]
    [InlineData("the implementation", "Option<" + Zx + ">", "", "", "")]
    [InlineData("no condition", "i32", "", "", "IncompatibleContractImplementation_Kd Self is Cs")]
    [InlineData("a member", "Option<" + Zx + ">", "", "    public func m(x: ref{a}/i32) -> ref{b}/i32 => x\n", "UnprovenOriginRelation_Kd x")]
    [InlineData("the reference's Container", "Option<" + Zx + ">", "    Self is Gc{a: a, b: b}.Kg\n", "", "")]
    [InlineData("an heir's comparison", "Option<" + Zx + ">", "", "struct Hr {origin a, origin b}: H{a: a, b: b}\n    public init(): base() => ()\nstruct Nd<T is Cs>\n    public let v: Option<T>\nstruct Hu {origin a, origin b}\n    public let n: Option<Nd<Hr{a: a, b: b}>>\n", "")]
    [InlineData("a subject's Constraint", "(Option<" + Zx + ">, Option<Zh<Zc<Hc>>.(Kk).X>)", "", "", "UnsatisfiedConstraint_Kd Zc<Hc>")]
    [InlineData("a per-call Origin", "(Option<" + Zx + ">, (ref/i32) -> Option<ref/ref{a}/i32>)", "", "", "UnprovenOriginRelation_Kd ref/ref{a}/i32")] // no use names it
    [InlineData("a family's own Origin", "Option<" + Zx + ">", "    Self is Fs\n    associate Fs.V{origin p} is Option<Zn<ref{p}/i32>{b}.(Kk).X>\n", "", "InvalidOriginBinding_Kd Fs.V{origin p} is Option<Zn<ref{p}/i32>{b}.(Kk).X>; UnprovenOriginRelation_Kd Option<Zn<ref{p}/i32>{b}.(Kk).X>")]
    public void AConformanceAloneAssumesTheConditionsOfItsTypesAsWritten(string form, string wit, string clauses, string members, string records)
    {
        var source = $"{Zn}struct Hc\nstruct Zc<T is Copy>\n    Self is Kk\n    associate Kk.X is i32\n    public let u: Option<T>\ncontract Fs\n    associate V{{origin p}}\nstruct Gc {{origin a, origin b}}\n    a outlives b\n    public let p: Option<(ref{{a}}/i32, ref{{b}}/i32)>\n    public contract Kg\n        func cv(x: ref{{a}}/i32) -> ref{{b}}/i32\ncontract Cs\n    associate In\n    associate Out\n    associate Wit\n    func cv(x: Self.In) -> Self.Out\n" +
            $"open struct H {{origin a, origin b}}\n    Self is Cs\n    associate Cs.In is ref{{a}}/i32\n    associate Cs.Out is ref{{b}}/i32\n    associate Cs.Wit is {wit}\n{clauses}    public let p: Option<(ref{{a}}/bool, ref{{b}}/bool)>\n    public init() => self.p = .None\n    public func cv(x: ref{{a}}/i32) -> ref{{a}}/i32 => x\n{members}";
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
    [InlineData("a family's application", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate V{origin p}\n    associate Pa.L is Self.V{static}\n", "Ca\n    associate Ca.V{_} is " + Zx, "Pa", "b")]
    [InlineData("a binding in a subject", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n    associate Pa.L is Zh<It>.(Kk).X\n", "Ca\n    associate Ca.It is " + Zx, "Pa", "b")]
    [InlineData("the ancestor's reference", "contract Pa<E>\ncontract Co\n    associate In\ncontract Ca: Co, Pa<Self.(Co).In>\n", "Ca\n    associate Co.In is " + Zx, "Pa<i32>", "b")]
    [InlineData("a circle through a subject", "contract Pa\n    associate L\n", "Pa\n    associate Pa.L is Zn<(Self.(Pa).L, ref{a}/i32)>{b}.(Kk).X", "Pa", "b")]
    [InlineData("a nested result's binding", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n    associate Pa.L is () -> It\n", "Ca\n    associate Ca.It is " + Zx, "Pa", "b")]
    [InlineData("a nested result at depth", "contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n    associate Pa.L is Option<(i32) -> (i32, () -> Option<It>)>\n", "Ca\n    associate Ca.It is " + Zx, "Pa", "b")]
    [InlineData("a nested result's argument", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate Pa.L is () -> Option<E>\n", "Ca<ref{b}/ref{a}/i32>", "Pa", "b")]
    [InlineData("a nested result beside its input", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate Pa.L is (E) -> () -> Option<E>\n", "Ca<ref{b}/ref{a}/i32>", "Pa", "")]
    [InlineData("a nested result's binding beside its input", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate It\n    associate Pa.L is (E) -> It\n", "Ca<ref{b}/ref{a}/i32>\n    associate Ca<ref{b}/ref{a}/i32>.It is " + Zx, "Pa", "")]
    [InlineData("that binding beside it and alone", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate It\n    associate Pa.L is ((E) -> It, It)\n", "Ca<ref{b}/ref{a}/i32>\n    associate Ca<ref{b}/ref{a}/i32>.It is " + Zx, "Pa", "b")]
    [InlineData("a nested result alone and within its excuse", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate Pa.L is (() -> Option<E>, Option<(() -> Option<E>, E) -> i32>)\n", "Ca<ref{b}/ref{a}/i32>", "Pa", "b")]
    [InlineData("a nested result within its excuse and alone", "contract Pa\n    associate L\ncontract Ca<E>: Pa\n    associate Pa.L is (Option<(() -> Option<E>, E) -> i32>, () -> Option<E>)\n", "Ca<ref{b}/ref{a}/i32>", "Pa", "b")]
    [InlineData("a nested result's evidence", Ev + "() -> Option<Ev<E>>\n", "Ca<Cv{a}>", "Pa", "static")]
    [InlineData("a nested result's evidence, of an input", Ev + "(() -> Option<Ev<E>>) -> i32\n", "Ca<Cv{a}>", "Pa", "static")]
    [InlineData("a nested result's evidence beside its input", Ev + "(Ev<E>) -> () -> Option<Ev<E>>\n", "Ca<Cv{a}>", "Pa", "")]
    [InlineData("a nested result's evidence beside another Type's", Ev + "(Eu<E>) -> Option<Ev<E>>\n", "Ca<Cv{a}>", "Pa", "")]
    [InlineData("a nested result's evidence alone and within its excuse", Ev + "(() -> Option<Ev<E>>, Option<(() -> Option<Ev<E>>, Ev<E>) -> i32>)\n", "Ca<Cv{a}>", "Pa", "static")]
    [InlineData("a nested result's evidence within its excuse and alone", Ev + "(Option<(() -> Option<Ev<E>>, Ev<E>) -> i32>, () -> Option<Ev<E>>)\n", "Ca<Cv{a}>", "Pa", "static")]
    [InlineData("a nested result's relation beside its input's evidence", Ev + "(Ev<E>) -> E.(Kk).X\n", "Ca<Cv{a}>", "Pa", "")]
    [InlineData("that relation at depth, written in the Type", Ev + "i32\n", "Pa\n    associate Pa.L is (Ev<Cv{a}>) -> () -> Option<ref{static}/ref{a}/i32>", "Pa", "")]
    [InlineData("that relation by a relation and evidence of the inputs", Ev + "i32\n", "Pa\n    associate Pa.L is (Option<ref{b}/ref{a}/i32>, Ev<Cv{b}>) -> Option<ref{static}/ref{a}/i32>", "Pa", "")]
    [InlineData("that relation by neither", Ev + "i32\n", "Pa\n    associate Pa.L is (Option<ref{a}/ref{b}/i32>, Ev<Cv{b}>) -> Option<ref{static}/ref{a}/i32>", "Pa", "static")]
    [InlineData("that relation beside another signature's evidence", Ev + "((Ev<E>) -> i32, () -> E.(Kk).X)\n", "Ca<Cv{a}>", "Pa", "static")]
    [InlineData("a Contract's clause", "contract Pa\n    associate In\n    associate L is Zn<Self.In>{static}.(Kk).X\n", "Pa\n    associate Pa.In is ref{a}/i32", "Pa", "static")]
    [InlineData("a Contract's clause beside the Type's", "contract Pa\n    associate In\n    associate L is Zn<Self.In>{static}.(Kk).X\n", "Pa\n    associate Pa.In is ref{a}/i32\n    associate Pa.L is i32", "Pa", "static")]
    public void ABindingOwesWhatEachClauseThatFixesItWrites(string form, string contracts, string conformance, string contract, string shorter)
    {
        foreach (var given in new[] { string.Empty, $"    h.a outlives {(shorter == "static" ? shorter : "h.b")}\n" })
        {
            var source = $"{Zn}{contracts}struct H {{origin a, origin b}}\n    Self is {conformance}\n    public let p: Option<(ref{{a}}/bool, ref{{b}}/bool)>\nfunc use<T is {contract}>(t: ref/T) -> i32\n    return 0\nfunc u(h: ref/H) -> i32\n{given}    return use(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, shorter.Length != 0 && given.Length == 0 ? "UnprovenOriginRelation_Kd use(h)" : string.Empty, null);
        }
    }

    // SPEC 8.6.1, 8.6.2 (`joint3/late/n/ne-heir-*`): a use of the heir's evidence owes what its base's nested result needs.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd use(h)")]
    [InlineData("    h.a outlives static\n", "")]
    public void ANestedResultsEvidenceIsOwedAtTheHeir(string given, string records)
    {
        var source = $"{Zn}{Ev}() -> Option<Ev<E>>\nopen struct B {{origin a}}\n    Self is Ca<Cv{{a}}>\n    public let p: Option<ref{{a}}/bool>\n    public init() => self.p = .None\nstruct H {{origin a}} : B{{a}}\n    public init() : base() => ()\n" +
            $"func use<T is Pa>(t: ref/T) -> i32\n    return 0\nfunc u(h: ref/H) -> i32\n{given}    return use(h)\n";
        OriginRelationDiagnosticTest.AssertRecords(given, source, records, null);
    }

    // SPEC 15.3.4, 15.6.5 (`joint3/o1128-read/p6/con66-*`): a condition of a pair binder past the numbered ones (PairBinder.Bit) is needed in every case, so what the
    // input gives where another binder borrows does not prove it, and the use owes it.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd need(h)")]
    [InlineData("    x outlives static\n", "")]
    public void AnUnnumberedPairsConditionIsNotProvenInAnotherPairsCase(string given, string records)
    {
        var pairs = Enumerable.Range(0, 66);
        var source = "contract Kz\n    associate W\nstruct P<s/T> {origin r}\n    s is owner or ref\n    Self is Kz\n    associate Kz.W is Option<s{r}/T>\n    public let y: Option<ref{r}/i32>\n    public let z: Option<s/T>\n" +
            "struct Shelf<M is Kz>\n    public let item: Option<M>\ncontract Pa\n    associate L\ncontract Ca<q/A, B>: Pa\n    q is owner or ref\n    associate Pa.L is (B) -> Option<Shelf<P<q/A>{static}>>\n" +
            $"struct H<{string.Concat(pairs.Select(static i => $"s{i}/Y{i}, "))}u/X>\n{string.Concat(pairs.Select(static i => $"    s{i} is owner or ref\n"))}    u is owner or ref\n    Self is Ca<u/X, Option<s0{{static}}/X>>\n    public let w: Option<X>\n" +
            $"func need<Z is Pa>(z: ref/Z) -> i32\n    return 1\nfunc go(h: ref/H<{string.Concat(pairs.Select(static _ => "i32, "))}ref/ref{{x}}/i32>, x: ref/i32) -> i32\n{given}    return need(h)\n";
        OriginRelationDiagnosticTest.AssertRecords(given, source, records, null);
    }

    // SPEC 8.8.2, 8.6.1 (PLAN G2677; `g2677/second/review/p/{hw,hwr}-*`): an inherited path's binding and reference are read by the base's `when` (PartUse), so what its
    // evidence needs is owed at the use alone, by the path that proves the premise there: Wq<J0, ..> is Mark by MB, which needs nothing, and Wq<i32, ..> by MA alone.
    [Theory]
    [InlineData("contract Dz<T>\n    associate E is Mark\n", "Dz<T> when T is Mark\n        associate Dz<T>.E is T", "J0", "")]
    [InlineData("contract Dz<T>\n    associate E is Mark\n", "Dz<T> when T is Mark\n        associate Dz<T>.E is T", "i32", "UnprovenOriginRelation_Kd need(s, k)")]
    [InlineData("contract Dz<T is Mark>\n", "Dz<T> when T is Mark", "J0", "")]
    [InlineData("contract Dz<T is Mark>\n", "Dz<T> when T is Mark", "i32", "UnprovenOriginRelation_Kd need(s, k)")]
    public void AnInheritedPathIsReadByTheBasesPremises(string contract, string conformance, string argument, string records)
    {
        var source = $"contract Mark\ncontract MA: Mark\ncontract MB: Mark\ncontract Mix<A, B>\n    associate W\n    func mk(self: ref/Self) -> Self.W\ncontract Ok\nstruct J0\n    Self is Ok\n{contract}struct Wq<X, Y, A, B>\n    Self is MA when Y is Mix<A, B>\n    Self is MB when X is Ok\n    public let x: Option<X>\n    public let y: Option<Y>\n" +
            "struct Sg<X> {origin b}\n    Self is Mix<X, ref{b}/i32>\n    public let x: Option<X>\n    public let w: ref{b}/i32\n    public func mk(self: ref/Self) -> Option<ref{b}/X> => .None\n" +
            $"open struct Bc<T>\n    Self is {conformance}\n    public let t: Option<T>\n    public init() => self.t = .None\nstruct Hr<X> {{origin a, origin b}}: Bc<Wq<X, Sg<ref{{a}}/i32>{{b}}, ref{{a}}/i32, ref{{b}}/i32>>\n    public let v: Option<(ref{{a}}/i32, ref{{b}}/i32)>\n    public init(): base() => self.v = .None\n" +
            $"func need<D is Dz<T>, T>(d: ref/D, t: ref/Option<T>) -> i32\n    return 0\nfunc use {{origin p, origin q}} (s: ref/Hr<{argument}>{{a: p, b: q}}, k: ref/Option<Wq<{argument}, Sg<ref{{p}}/i32>{{q}}, ref{{p}}/i32, ref{{q}}/i32>>) -> i32\n    return need(s, k)\n";
        OriginRelationDiagnosticTest.AssertRecords(conformance + argument, source, records, null);
    }

    // SPEC 8.5.1, 8.6.1 (PLAN G3161; `g2677/second/review/p/sp-i`, `g3471/ev/p/sp-*-v`, `g3471/ow/p/{cap,inf}-*`): a conformance owes what the evidence for each clause that specifies
    // its associated Type needs, all that the clause says beside the binding, and a clause that fixes none.
    [Theory]
    [InlineData("    associate Dz.E is Wm<S{a: a, b: b}> and Mark\n" + Vs, true)]
    [InlineData("    associate Dz.E is Wm<S{a: a, b: b}> and K9\n" + Vs, false)]
    [InlineData("    associate Dz.E is Wm<S{a: a, b: b}>\n    associate Dz.E is Mark\n" + Xy, true)]
    [InlineData("    associate Dz.E is Mark\n" + Xy + "    public func ge(self: ref/Self) -> Option<Wm<S{a: a, b: b}>>\n        return .None\n", true, "    func ge(self: ref/Self) -> Option<Self.E>\n")]
    [InlineData("    associate Dz.E is K9\n" + Xy + "    public func ge(self: ref/Self) -> Option<Wm<S{a: a, b: b}>>\n        return .None\n", false, "    func ge(self: ref/Self) -> Option<Self.E>\n")]
    public void AConformanceOwesWhatItsSpecificationsUseAsEvidence(string specification, bool owes, string requirement = "")
    {
        foreach (var given in new[] { string.Empty, "    p outlives q\n" })
        {
            var source = $"{S}{Wm}contract Dz\n    associate E\n{requirement}struct Bo {{origin a, origin b}}\n    Self is Dz\n{specification}{NeedDz}{given}    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{specification} {given}", source, owes && given.Length == 0 ? "UnprovenOriginRelation_Kd need(s)" : string.Empty, null);
        }
    }

    // SPEC 8.5.4 (PLAN G3161; `g3471/ow/p/{fam,famcap}-*`): what a family's specification says beside the binding holds for every value of its Origins, which the specification proves.
    [Theory]
    [InlineData(" and Mark\n", "UnprovenOriginRelation_Kd Wm<S{a: a, b: step}> and Mark")]
    [InlineData(" and K9\n", "")]
    [InlineData("\n    associate Dz.El{_} is Mark\n", "UnprovenOriginRelation_Kd Mark")]
    public void AFamilysSpecificationProvesWhatItSaysBesideTheBinding(string specification, string records)
        => OriginRelationDiagnosticTest.AssertRecords(specification, $"{S}{Wm}contract Dz\n    associate El{{origin step}}\nstruct Bo {{origin a, origin b}}\n    Self is Dz\n    associate Dz.El{{origin step}} is Wm<S{{a: a, b: step}}>{specification}{Xy}{NeedDz}    return need(s)\n", records, null);

    // SPEC 8.3.2, 8.6.1, 8.9.2 (PLAN G3160; `g2677/second/review/p/or-i`, `g3471/ev/p/or-*`, `g3471/ow/p/{fn,late}-*`): what a use's `or` is proven by is evidence that it uses: it owes what its
    // proven alternatives need, as the paths of a conformance do, so one that needs nothing frees the others, wherever it stands. A clause of the Contract and one of a function are one.
    [Theory]
    [InlineData("Mark or i32", true)]
    [InlineData("(Mark and K9) or i32", true)]
    [InlineData("Mark or K9", false)]
    [InlineData("K9 or Mark", false)]
    public void AnAlternativeOwesWhatItsEvidenceNeeds(string alternatives, bool owes)
    {
        foreach (var given in new[] { string.Empty, "    p outlives q\n" })
        {
            var records = owes && given.Length == 0 ? "UnprovenOriginRelation_Kd need(s)" : string.Empty;
            OriginRelationDiagnosticTest.AssertRecords($"{alternatives} {given}", $"{S}{Wm}contract Dz\n    associate E is {alternatives}\nstruct Bo {{origin a, origin b}}\n    Self is Dz\n    associate Dz.E is Wm<S{{a: a, b: b}}>\n{Vs}{NeedDz}{given}    return need(s)\n", records, null);
            OriginRelationDiagnosticTest.AssertRecords($"a function's {alternatives} {given}", $"{S}{Wm}func need<D is {alternatives}>(d: ref/D) -> i32\n    return 0\nfunc use {{origin p, origin q}} (s: ref/Wm<S{{a: p, b: q}}>, x: ref{{p}}/i32, y: ref{{q}}/i32) -> i32\n{given}    return need(s)\n", records, null);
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
        var stated = premise.Length == 0 ? string.Empty : $" and ({premise})";
        var source = $"{S}{Wm}contract Mt\ncontract Nt\nstruct R1<T>\n    Self is K\n    public let r: Option<T>\n    public func mk(self: ref/Self) -> Option<ref{{static}}/T> => .None\n    public func num(self: ref/Self) -> i32 => 0\n" +
            $"func need<X is {alternatives}>(x: ref/X) -> i32\n    return 0\nfunc use<T is Wm<R1<V>>{stated}, V>(t: ref/T, v: ref/V) -> i32\n    return need(t)\n";
        OriginRelationDiagnosticTest.AssertRecords($"{alternatives}: {premise}", source, records, null);
    }

    // SPEC 8.9.2, 15.6.1 (PLAN G3160; `g3471/ow/rv2/p/{rp-clos,mn-cb-or,sm-imp}-*`): what a Type or a Constraint gives by an `or` is what each operand gives that is not
    // Refuted there. Nt is Refuted at Wm<S{a: a, b: b}>, so it is Mark's `a outlives b`; at Wn<T8, S{a: a, b: b}> Nt needs nothing, so it is nothing, and what asks for Mark alone is refused.
    [Theory]
    [InlineData("a Function Type", "func use(x: ref/i32, y: ref/i32) -> i32\n    let c: (Option<Fo<#xy>>, ref/#xy) -> i32 = func [] (h, w) -> i32 => Nd.need(w)\n    return 0\n", "UnprovenOriginRelation_Kd Nd.need(w)")]
    [InlineData("a callback in a Field", "struct Vis {origin a, origin b}\n    public let on: (Option<Fo<#ab>>, ref/#ab) -> i32\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n    public init()\n        self.x = .None\n        self.y = .None\n        self.on = func [] (h, w) -> i32 => Nd.need(w)\n", "UnprovenOriginRelation_Kd Nd.need(w)")]
    [InlineData("an implementation", "contract Cz\n    associate E\n    func take(self: ref/Self, h: ref/Fo<Self.E>, w: ref/Self.E) -> i32\n        Self.E is Mark or Nt\nstruct Bo {origin a, origin b}\n    Self is Cz\n    associate Cz.E is #ab\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n    public func take(self: ref/Self, h: ref/Fo<#ab>, w: ref/#ab) -> i32\n        return Nd.need(w)\n", "UnprovenOriginRelation_Kd Nd.need(w)")]
    public void AnAlternativeGivesWhatEachThatMayHoldGives(string reader, string declarations, string records)
    {
        foreach (var (type, gives) in new[] { ("Wm<S@>", true), ("Wn<T8, S@>", false) })
        {
            // `#ab` is the Type at a and b, `#` the one that names no Origin.
            var stated = System.Text.RegularExpressions.Regex.Replace(declarations, "#([a-z]{2})?", match => type.Replace("@", match.Groups[1].Value is [var a, var b] ? $"{{a: {a}, b: {b}}}" : string.Empty, StringComparison.Ordinal));
            OriginRelationDiagnosticTest.AssertRecords($"{reader}: {type}", $"{S}{Wm}{Wn}group Nd\n    public func need<X is Mark>(x: ref/X) -> i32\n        return 0\n{stated}", gives ? string.Empty : records, null);
        }
    }

    // SPEC 8.9.2, 15.6.1 (PLAN G3160; `g3471/ow/h1/p/{h1-clo,orboth-clo}-*`, `g3471/ow/rv2/p/lk-impl-i`): an operand that is Unknown is a way too, with what its own paths give; under a premise that
    // proves it (the requirement's `X is K8`) as well.
    [Theory]
    [InlineData("I is K8", false)]
    [InlineData("I is K8, Y is K", true)]
    public void AnUnknownAlternativeGivesWhatItsPathsGive(string condition, bool gives)
    {
        var types = $"{S}contract Mark\ncontract Nt\ncontract K8\nstruct Zw<I, Y>\n    Self is Mark when Y is K\n    Self is Nt when {condition}\n    public let i: Option<I>\n    public let y: Option<Y>\nstruct H<D is Mark or Nt>\n    public let d: Option<D>\n";
        const string Signature = "h: Option<H<Zw<I, S{a: p, b: q}>>>, x: ref{p}/i32, y: ref{q}/i32) -> ref{q}/i32\n";
        OriginRelationDiagnosticTest.AssertRecords($"a Function Type: {condition}", $"{types}func reader<I>(p: ref/i32, q: ref/i32, i: ref/I) -> i32\n    let c: (Option<H<Zw<I, S{{a: p, b: q}}>>>, ref{{p}}/i32) -> ref{{q}}/i32 = func [] (h, x) -> ref{{q}}/i32 => x\n    return 0\n", gives ? string.Empty : "UnprovenOriginContract_Kd func [] (h, x) -> ref{q}/i32 => x", null);
        OriginRelationDiagnosticTest.AssertRecords($"an implementation: {condition}", $"{types}contract Cm\n    func m<I is K8> {{origin p, origin q}} (self: ref/Self, {Signature}struct Im\n    Self is Cm\n    public let n: i32\n    public func m<I> {{origin p, origin q}} (self: ref/Self, {Signature}        return x\n", gives ? string.Empty : "IncompatibleContractImplementation_Kd Self is Cm", null);
    }

    // SPEC 8.6.1, 8.9.2, 15.6.1 (PLAN G3160, G3161; `g3471/ow/rv/p/assume-*`, `g3471/ow/rv2/p/{gf-ret-or,lk-call,lc-conf-t8}-*`): what a definition takes from its one proven alternative, or from the column
    // of its conformance, each use owes, also where another alternative that needs nothing holds there; where that one holds at the definition, it takes nothing.
    [Theory]
    [InlineData("contract Dz\n    associate E\n    associate R\n    func f(self: ref/Self) -> Option<Self.R>\nstruct Bo {origin a, origin b}\n    Self is Dz\n    associate Dz.E is Wm<S{a: a, b: b}> and Mark\n", "Bo{a: p, b: q}", "UnprovenOriginRelation_Kd need(s)")]
    [InlineData("contract Dz\n    associate E is Mark or Nt\n    associate R\n    func f(self: ref/Self) -> Option<Self.R>\nstruct Bo<X> {origin a, origin b}\n    Self is Dz\n    associate Dz.E is Wn<X, S{a: a, b: b}>\n", "Bo<T8>{a: p, b: q}", "UnprovenOriginRelation_Kd need(s)")]
    public void AUseOwesWhatTheComparisonTookFromTheColumn(string declarations, string type, string records)
    {
        foreach (var given in new[] { string.Empty, "    p outlives q\n" })
        {
            var source = $"{S}{Wm}{Wn}{declarations}    associate Dz.R is ref{{b}}/i32\n{Xy}    public func f(self: ref/Self) -> Option<ref{{a}}/i32> => self.x\n{NeedDz.Replace("Bo{a: p, b: q}", type, StringComparison.Ordinal)}{given}    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{type} {given}", source, given.Length == 0 ? records : string.Empty, null);
        }
    }

    // The same of what a function takes from its signature (`gf-ret-or`, `lk-call`): at I, where Nt is Unknown, Mark's relation; at T8 nothing.
    [Theory]
    [InlineData("I", "", "UnprovenOriginRelation_Kd f<T8>(.None, x, y)")]
    [InlineData("I", "    x outlives y\n", "")]
    [InlineData("T8", "    x outlives y\n", "UnprovenOriginRelation_Kd x")]
    public void AUseOwesWhatADefinitionTookFromItsSignature(string at, string given, string records)
        => OriginRelationDiagnosticTest.AssertRecords($"{at} {given}", $"{S}{Wm}{Wn}func f<I> {{origin p, origin q}} (h: Option<Fo<Wn<{at}, S{{a: p, b: q}}>>>, x: ref{{p}}/i32, y: ref{{q}}/i32) -> ref{{q}}/i32\n    return x\nfunc use(x: ref/i32, y: ref/i32) -> ref{{y}}/i32\n{given}    return f<T8>(.None, x, y)\n", records, null);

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
        var stated = level is null ? string.Empty : $"    associate Dz.E is Wm<S{{a: a, b: b}}>{level}\n";
        string[] clauses = ["    Self is Da when T is Mt\n" + (level is null ? $"        associate Dz.E is Wm<S{{a: a, b: b}}>{first}\n" : string.Empty), "    Self is Db when T is Mt\n" + (level is null ? $"        associate Dz.E is Wm<S{{a: a, b: b}}>{second}\n" : string.Empty)];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = $"{S}{Wm}contract Nt\ncontract Mt\nstruct Tm\n    Self is Mt\n    public let n: i32\ncontract Dz\n    associate E\ncontract Da: Dz\ncontract Db: Dz\nstruct Bo<T> {{origin a, origin b}}\n{paths}{stated}    public let t: Option<T>\n{Xy}" +
                NeedDz.Replace("Bo{a: p, b: q}", "Bo<Tm>{a: p, b: q}", StringComparison.Ordinal) + "    return need(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{paths}{stated}", source, owes ? "UnprovenOriginRelation_Kd need(s)" : string.Empty, null);
        }
    }

    // SPEC 8.9.2, 15.2.3 (PLAN G3160): an alternative that is Unknown where the use stands is judged by the Final check, as an open path is.
    [Theory]
    [InlineData("Kz or i32", "ref", "UnprovenOriginRelation_Kd need(w@ref)")]
    [InlineData("Kz or i32", "ref{static}", "")]
    [InlineData("Kz or K9", "ref", "")]
    public void AnAlternativeThatIsDecidedLaterOwesWhatItsEvidenceNeeds(string alternatives, string layer, string records)
        => OriginRelationDiagnosticTest.AssertRecords($"{alternatives} {layer}", $"contract K9\n{Late.Replace("struct QQ<T> {origin a}\n", "struct QQ<T> {origin a}\n    Self is K9\n", StringComparison.Ordinal)}func need<N is {alternatives}>(n: ref/N) -> i32\n    return 0\nfunc go(x: {layer}/i32) -> i32\n{Open}    let w = QQ.init(p, x)\n    return need(w@ref)\n", records, null);

    // SPEC 8.6.1 (`joint3/review-diff/p/chain-*`, `joint3/review-diff/r2/p/c{d,e}-*`): what one conformance publishes for is read for the fewest inputs around it alone
    // (PublishedTypes): the binding of each Type names the next one's in two signatures, so a walk for each signature, or for each set of the inputs above it, would
    // double at every level.
    [Theory]
    [InlineData("()", "(i32)")]
    [InlineData("()", "(Rn{a})")]
    [InlineData("(Rn{a})", "()")]
    public void ANestedResultIsReadForTheFewestInputs(string first, string second)
    {
        long[] work = [.. new[] { 4, 8, 16 }.Select(Work)];
        Assert.True(work[0] > 0 && work[1] <= 4 * work[0] && work[2] <= 4 * work[1], string.Join(' ', work));

        long Work(int n)
        {
            var types = string.Concat(Enumerable.Range(0, n + 1).Select(i => $"struct R{i} {{origin a}}\n    Self is Kk\n    associate Kk.X is {(i == n ? "ref{a}/i32" : $"({first} -> R{i + 1}{{a}}.(Kk).X, {second} -> R{i + 1}{{a}}.(Kk).X)".Replace("Rn", $"R{i}", System.StringComparison.Ordinal))}\n    public let r: ref{{a}}/i32\n"));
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
        var source = $"{Zn}contract Pa\n    associate L\ncontract Ca: Pa\n    associate It\nstruct Sc {{origin a}}\n    Self is Ca\n    associate Pa.L is Option<Sc{{{at}}}.(Ca).It>\n    associate Ca.It is Zn<ref{{a}}/i32>{{static}}.(Kk).X\n" +
            "    public let x: Option<ref{a}/i32>\nfunc use<T is Pa>(t: ref/T) -> i32\n    return 0\nfunc u(h: ref/Sc) -> i32 => use(h)\n";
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
        foreach (var given in new[] { string.Empty, "    h.a outlives static\n" })
        {
            var type = $"struct Sc {{origin a}}\n    Self is Ca\n{bindings}    public let x: Option<ref{{a}}/i32>\n";
            var source = $"{Zn}contract Hh\n    associate Ih\ncontract Pa\n    associate L\ncontract Ca: Pa\n    associate It\n{(first ? Dd + type : type + Dd)}" +
                $"func use<T is Pa>(t: ref/T) -> i32\n    return 0\nfunc u(h: ref/Sc) -> i32\n{given}    return use(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length == 0 ? "UnprovenOriginRelation_Kd use(h)" : string.Empty, null);
        }
    }

    // SPEC 8.6.1 (`subject/b2/k/p3`, the reviewer's `k3-lib-*`): nor does it depend on a conformance that nothing here names. The premise is that of a
    // library Type's binding, which no path of the program has; the program's one premise, if any, is `Un`'s, declared before or after.
    [Theory]
    [InlineData("a binding", "", "    associate Pa.L is " + Al + "\n", "UnprovenOriginRelation_Kd use(h)", "")]
    [InlineData("a nested result", "", "    associate Pa.L is () -> " + Al + "\n", "UnprovenOriginRelation_Kd use(h)", "")]
    [InlineData("a bound reference", "contract Rr<T>\n    associate Y\n", "    associate Pa.L is i32\n    Self is Rr<" + Al + ">\n    associate Rr<" + Al + ">.Y is i32\n", "", "")]
    [InlineData("a binding of the program that names the library's", Di, "    associate Pa.L is Zh<Di<Array<ref{a}/i32>>.(Hh).Ih>.(Kk).X\n", "InvalidOriginBinding_Kd T.(Iterable).IteratorType{static}; UnprovenOriginRelation_Kd use(h)", "InvalidOriginBinding_Kd T.(Iterable).IteratorType{static}")]
    public void AnUnrelatedConformanceDecidesNothing(string form, string declared, string bindings, string open, string given)
    {
        const string Un = "contract Uu\n    associate U\nstruct Un {origin c}\n    Self is Uu\n    associate Uu.U is Option<ref{c}/ref{static}/i32>\n    public let z: Option<ref{c}/i32>\n";
        foreach (var (before, after) in new[] { (string.Empty, string.Empty), (Un, string.Empty), (string.Empty, Un) })
        {
            foreach (var (clause, records) in new[] { (string.Empty, open), ("    h.a outlives static\n", given) })
            {
                var source = $"{Zn}contract Hh\n    associate Ih\ncontract Pa\n    associate L\n{before}{declared}struct Sc {{origin a, origin b}}\n    Self is Pa\n{bindings}    public let x: Option<ref{{a}}/i32>\n    public let y: Option<ref{{b}}/i32>\n" +
                    $"{after}func use<T is Pa>(t: ref/T) -> i32\n    return 0\nfunc u(h: ref/Sc) -> i32\n{clause}    return use(h)\n";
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
        var source = $"{Zn}contract Pa\n    associate L\n    func nx(self: ref/Self) -> Self.L\ncontract Ca: Pa\n    associate It\n    associate Ot\n    associate Pa.L is It\nstruct H {{origin a, origin b}}\n    Self is Ca\n" +
            $"    associate Ca.It is (ref{{b}}/i32, {it})\n    associate Ca.Ot is {other}\n    public let x: ref{{a}}/i32\n    public let y: Option<ref{{b}}/i32>\n    public func nx(self: ref/Self) -> (ref{{a}}/i32, Option<i32>) => (self.x, .None)\n";
        OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);
    }

    // SPEC 8.6.1: what a Contract writes at an associated Type or in a clause of its own, a projection's subject and the arguments of its Contract reference
    // included, is a condition of each conformance to it: the Contract assumes it, and each use of the conformance proves it, also through a child Contract.
    [Theory]
    [InlineData("a binding", "    associate L is Zn<Self.In>{static}.(Kk).X\n", "i32", "Pa")]
    [InlineData("a clause", "    associate L\n    Self.L is Zn<Self.In>{static}.(Kk).X\n", "i32", "Pa")]
    [InlineData("a Constraint", "    associate L is Mk<Zn<Self.In>{static}.(Kk).X>\n", "Mx", "Pa")]
    [InlineData("a subject's argument", "    associate L is Mk<Zh<Zn<Self.In>{static}>.(Kk).X>\n", "Mx", "Pa")]
    [InlineData("a Contract reference", "    associate L is Mk<Zr<Zn<Self.In>{static}>.(Kr<Zn<Self.In>{static}>).X>\n", "Mx", "Pa")]
    [InlineData("a child Contract", "    associate L is Mk<Zn<Self.In>{static}.(Kk).X>\n", "Mx", "Ch")]
    public void WhatAContractWritesIsOwedByEachUse(string form, string clause, string binding, string contract)
    {
        foreach (var given in new[] { "    h.a outlives static\n", string.Empty })
        {
            var source = $"{Zn}contract Kr<A>\n    associate X\nstruct Zr<T>\n    Self is Kr<T>\n    associate Kr<T>.X is i32\n" +
                $"contract Mk<E>\nstruct Mx\n    Self is Mk<i32>\ncontract Pa\n    associate In\n{clause}contract Ch: Pa\n" +
                $"struct H {{origin a}}\n    Self is {contract}\n    associate Pa.In is ref{{a}}/i32\n    associate Pa.L is {binding}\n    public let x: Option<ref{{a}}/i32>\n" +
                $"func keep<T is Pa>(t: ref/T) -> i32\n    return 0\nfunc c(h: ref/H) -> i32\n{given}    return keep(h)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd keep(h)", null);
        }
    }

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
        => OriginRelationDiagnosticTest.AssertRecords(body, $"{S}{Ky}{Hd}func k(p: ref/i32, q: ref/i32, {OnKy}) -> i32\n{body}", string.Empty, null);

    // SPEC 8.5.2, 15.6.1, 15.6.4 step 3 "read before their projections are resolved" (PLAN G2242; `g2242/c3/p/d*`, `c2/r3/review/p/{c10,j12}-prhid-*`):
    // a projection whose binding names no Origin of its subject (`It` is i32) is a use of the conformance in the contract that writes it. The
    // definition assumes `u outlives v` (it returns x at v), and each use owes it.
    [Theory]
    [InlineData("a parameter", "func f {origin u, origin v} (w: Zi{p: u, q: v}.(Srt).It, " + Uv, "f(1, x, y)")]
    [InlineData("an input of a nested signature", "func f {origin u, origin v} (g: (Zi{p: u, q: v}.(Srt).It) -> i32, " + Uv, "f(func [] (w: i32) -> i32 => w, x, y)")]
    [InlineData("a where clause", "func f<T is Zi{p: x, q: y}.(Srt).It>(w: T, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    return x\n", "f(1, x, y)")]
    [InlineData("a result", "func f(x: ref/i32, y: ref/i32) -> (Zi{p: x, q: y}.(Srt).It, ref{y}/i32)\n    return (1, x)\n", "f(x, y).1")]
    [InlineData("a Field", "struct Hp {origin a, origin b}\n    public let w: Zi{p: a, q: b}.(Srt).It\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\nfunc f {origin u, origin v} (h: Option<Hp{a: u, b: v}>, x: ref{u}/i32, y: ref{v}/i32) -> ref{v}/i32\n    return x\n", "f(.None, x, y)")]
    [InlineData("a binding", "contract Oc\n    associate Ob\nstruct Bn {origin a, origin b}\n    Self is Oc\n    associate Oc.Ob is Zi{p: a, q: b}.(Srt).It\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\nstruct Nd<T is Oc>\n    public let v: Option<T>\nfunc f {origin u, origin v} (h: Option<Nd<Bn{a: u, b: v}>>, x: ref{u}/i32, y: ref{v}/i32) -> ref{v}/i32\n    return x\n", "f(.None, x, y)")]
    [InlineData("a getter's result", "struct Cp {origin a, origin b}\n    public let x: Option<ref{a}/i32>\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = .Some(x)\n        self.y = y\n    public computed c: (Zi{p: a, q: b}.(Srt).It, ref{b}/i32)\n        get() => (1, self.y)\n", "Cp.init(x, y).c.1")]
    [InlineData("a getter's result over an argument", "struct Zb<T> {origin o}\n    Self is Srt\n    associate Srt.It is i32\n    associate Srt.Jt is Option<ref{o}/T>\n    public let x: Option<T>\n    public let y: Option<ref{o}/i32>\nstruct Cp {origin a, origin b}\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public computed c: (Zb<ref{a}/i32>{b}.(Srt).It, ref{b}/i32)\n        get() => (1, self.x)\n", "Cp.init(x, y).c.1")]
    [InlineData("the subject's own formation", "struct Nx<T is Srt>\n    Self is Srt\n    associate Srt.It is i32\n    associate Srt.Jt is i32\n    public let v: Option<T>\nfunc f {origin u, origin v} (w: Nx<Zi{p: u, q: v}>.(Srt).It, " + Uv, "f(1, x, y)")]
    public void AWrittenProjectionIsAUseOfItsConformance(string form, string declarations, string call)
    {
        foreach (var given in new[] { string.Empty, "    x outlives y\n" })
        {
            OriginRelationDiagnosticTest.AssertRecords($"{form} {given}", $"{Zi}{declarations}func esc(x: ref/i32, y: ref/i32) -> ref{{y}}/i32\n{given}    return {call}\n", given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd " + call, null);
        }

        // SPEC 15.6.4 step 3, 10.8: an Origin of the callee's own signature takes the condition as a bound, so v is the meet of p and q here, and
        // so does a slot of the Type of a getter's receiver (15.6.4 step 1).
        OriginRelationDiagnosticTest.AssertRecords(form, $"{Zi}{declarations}func esc(x: ref/i32, y: ref/i32) -> i32\n    let r = {call}\n    return r@follow\n", string.Empty, null);
    }

    // SPEC 15.3.4: a nested signature's result is a Type of the declaration that contains it, which proves what its projection uses.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd Zi{p: u, q: v}.(Srt).It")]
    [InlineData("    u outlives v\n", "")]
    public void AProjectionInANestedResultIsProvenWhereItIsWritten(string given, string records)
        => OriginRelationDiagnosticTest.AssertRecords(given, $"{Zi}func f {{origin u, origin v}} (g: (i32) -> Zi{{p: u, q: v}}.(Srt).It, x: ref{{u}}/i32, y: ref{{v}}/i32) -> i32\n{given}    return 0\n", records, null);

    // SPEC 8.5.4, 8.6.1 (PLAN G2242 (3)): what the binding of a family uses as evidence, for its Contract's clause, its own formation or a projection
    // that it writes: a relation over the family's Origins is proven by the specification, from the family's domain, for every value; any other
    // belongs to the conformance and each use owes it, and the domain proves none of those, nor a member's comparison. S{a: a, b: b} is K needs a outlives b,
    // W<T> is K that T is Owned by static. A family that the Contract fixes has no
    // specification: its Contract's domain proves them there (Temporary: what that leaves is a located limit).
    [Theory]
    [InlineData("an Origin of the Type", "contract C\n    associate El{origin step} is K for ref{step}/Self\n", "    Self is C\n    associate C.El{origin step} is S{a: step, b: c}\n", "UnprovenOriginRelation_Kd S{a: step, b: c}")]
    [InlineData("the domain", "contract C\n    associate El{origin step} is K for ref{step}/Self\n", "    Self is C\n    associate C.El{origin step} is S{a: c, b: step}\n", "")]
    [InlineData("no Origin of the family", "contract C\n    associate El{origin step} is K for ref{step}/Self\n", "    Self is C\n    associate C.El{_} is S{a: c, b: d}\n", "UnprovenOriginRelation_Kd each(h)")]
    [InlineData("two Origins", "contract C\n    associate El{origin s, origin t} is K\n", "    Self is C\n    associate C.El{origin s, origin t} is S{a: s, b: t}\n", "UnprovenOriginRelation_Kd S{a: s, b: t}")]
    [InlineData("the requirement's clause", "contract C\n    associate El{origin s, origin t} is K\n        s outlives t\n", "    Self is C\n    associate C.El{origin s, origin t} is S{a: s, b: t}\n", "")]
    [InlineData("a child's clause", "contract P\n    associate El{origin s, origin t}\ncontract C: P\n    associate P.El{_, _} is K\n", "    Self is C\n    associate P.El{origin s, origin t} is S{a: s, b: t}\n", "UnprovenOriginRelation_Kd S{a: s, b: t}")]
    [InlineData("a formation", "contract C\n    associate El{origin s, origin t}\n", "    Self is C\n    associate C.El{origin s, origin t} is Bx<S{a: s, b: t}>\n", "UnprovenOriginRelation_Kd Bx<S{a: s, b: t}>")]
    [InlineData("a formation in the domain", "contract C\n    associate El{origin s, origin t}\n        s outlives t\n", "    Self is C\n    associate C.El{origin s, origin t} is Bx<S{a: s, b: t}>\n", "")]
    [InlineData("a projection", "contract C\n    associate El{origin s, origin t}\n", "    Self is C\n    associate C.El{origin s, origin t} is S{a: s, b: t}.(K).Tag\n", "UnprovenOriginRelation_Kd S{a: s, b: t}.(K).Tag")]
    [InlineData("a Type parameter beside the family's Origin", "contract C\n    associate El{origin step} is K for ref{static}/ref{step}/i32\n", "    Self is C\n    associate C.El{origin step} is W<ref{step}/T>\n", "UnprovenOriginRelation_Kd each(h)")]
    [InlineData("what the domain relates through the family", "contract C\n    associate El{origin step} is K for (ref{step}/Self, ref{static}/ref{step}/i32)\n", "    Self is C\n    associate C.El{_} is S{a: c, b: static}\n", "UnprovenOriginRelation_Kd each(h)")]
    [InlineData("a comparison", "contract C\n    associate El{origin step} for (ref{step}/Self, ref{static}/ref{step}/i32)\n    func out(self: ref/Self) -> ref{static}/i32\n", "    Self is C\n    associate C.El{origin step} is (ref{step}/ref{c}/i32, ref{static}/ref{step}/i32)\n", "IncompatibleContractImplementation_Kd Self is C")]
    [InlineData("fixed by the Contract", "contract P\n    associate El{origin s, origin t} is S{a: s, b: t}\ncontract C: P\n    associate P.El{_, _} is K\n", "    Self is C\n", "Unsupported_Kd Self is C")]
    [InlineData("fixed by the Contract, in its domain", "contract P\n    associate El{origin s, origin t} is S{a: s, b: t}\n        s outlives t\ncontract C: P\n    associate P.El{_, _} is K\n", "    Self is C\n", "")]
    [InlineData("fixed by a child, in its parent's domain", "contract O\n    associate El{origin s, origin t}\n        s outlives t\ncontract P: O\n    associate O.El{origin s, origin t} is S{a: s, b: t}\ncontract C: P\n    associate O.El{_, _} is K\n", "    Self is C\n", "")]
    [InlineData("fixed by the Contract to a Type that needs it", "contract C\n    associate El{origin s, origin t} is Bx<S{a: s, b: t}>\n", "    Self is C\n", "")]
    [InlineData("fixed by the Contract, against its domain", "contract P\n    associate El{origin s, origin t} is S{a: t, b: s}\n        s outlives t\ncontract C: P\n    associate P.El{_, _} is K\n", "    Self is C\n", "Unsupported_Kd Self is C")]
    public void AFamilysConditionsAreProvenByItsSpecification(string form, string contracts, string conformance, string records)
    {
        var body = "contract K\n    associate Out\n    associate Tag\n    func mk(self: ref/Self) -> Self.Out\n    func tag(self: ref/Self) -> Self.Tag\n" +
            "struct S {origin a, origin b}\n    Self is K\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
            "    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\n    public func tag(self: ref/Self) -> i32 => 0\n" +
            "struct W<T>\n    Self is K\n    public let x: Option<T>\n    public init(x: Option<T>) => self.x = x@move\n    public func mk(self: ref/Self) -> Option<ref{static}/T> => .None\n    public func tag(self: ref/Self) -> i32 => 0\n" +
            "struct Bx<T is K>\n    public let v: Option<T>\n    public init(v: Option<T>) => self.v = v@move\n" + contracts +
            "struct H<T> {origin c, origin d}\n" + conformance + "    public let x: ref{c}/i32\n    public let y: ref{d}/i32\n    public let z: Option<T>\n" +
            "    public init(x: ref{c}/i32, y: ref{d}/i32)\n        self.x = x\n        self.y = y\n        self.z = .None\n    public func out(self: ref/Self) -> ref{c}/i32 => self.x\n" +
            "func each<T is C>(t: ref/T) -> i32\n    return 0\nfunc use(h: ref/H<ref/i32>) -> i32 => each(h)\n";
        OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3585; `g3471/ow/{rv/p/lc-proj-a-i,sp/p}`): a specification holds for each path that it specifies, by what that path gives, whichever
    // clause stands first: one at the Type's level for each path of the identity, one in a block for that conformance's alone. K of S{a: a, b: b} needs `a outlives b`,
    // which Gives' condition gives, Part's together with `m outlives b`, and Bare's does not.
    [Theory]
    [InlineData("a path that gives nothing", Gives, Bare, Level, "", "UnprovenOriginRelation_Kd " + Meet)]
    [InlineData("each path gives it", Gives, Gives, Level, "", "")]
    [InlineData("the declaration gives it", Gives, Bare, Level, "    a outlives b\n", "")]
    [InlineData("one path with the declaration", Gives, Part, Level, "    m outlives b\n", "")]
    [InlineData("one path without the declaration", Gives, Part, Level, "", "UnprovenOriginRelation_Kd " + Meet)]
    [InlineData("a block beside another's", Gives + InBlock, Bare + InBlock, "", "", "UnprovenOriginRelation_Kd " + Meet)]
    [InlineData("each block gives it", Gives + InBlock, Gives + InBlock, "", "", "")]
    public void ASpecificationHoldsByWhatEachPathThatItSpecifiesGives(string form, string first, string second, string level, string declared, string records)
    {
        string[] clauses = [$"    Self is Da when T is Mt\n{first}", $"    Self is Db when T is Mt\n{second}"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = Fixing + $"contract Ds\n    associate E\n    associate El{{origin step}} is K\ncontract Da: Ds\ncontract Db: Ds\nstruct Bt<T> {{origin a, origin b, origin m}}\n{declared}{paths}{level}" +
                "    public let t: Option<T>\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n    public let z: Option<ref{m}/i32>\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form}: {paths}", source, records, null);
        }
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3585; `g3471/ow/sp/p/fix-*`): so does what a Contract says of a family that a Contract fixes: Mi's clause is a condition of the path of
    // Mi, which a use of `Bt is Mi` takes without Ci's. K of Zk<V>{s} needs that V outlives s, which `a outlives static` gives.
    [Theory]
    [InlineData("the child's binding", "Ci<ref{a}/i32>.F", "Po<ref{a}/i32>.E", "Unsupported_Kd Self is Ci<ref{a}/i32>")]
    [InlineData("the parent's binding", "Po<ref{a}/i32>.E", "Ci<ref{a}/i32>.F", "")]
    public void AFixedFamilysClauseHoldsByWhatItsOwnPathGives(string form, string gives, string bare, string records)
    {
        var source = Fixing + "struct Zk<V> {origin s}\n    Self is K\n    public let x: Option<V>\n    public let y: Option<ref{s}/i32>\n    public func mk(self: ref/Self) -> Option<ref{s}/V> => .None\n" +
                "contract Po<V>\n    associate E\n    associate El{origin step} is Zk<V>{step}\ncontract Mi<V>: Po<V>\n    associate Po<V>.El{_} is K\ncontract Ci<V>: Mi<V>\n    associate F\n" +
                $"struct Bt {{origin a}}\n    Self is Ci<ref{{a}}/i32>\n    associate {gives} is Option<i32> and Option<Pj<S{{a: a, b: static}}>.(Q).X>\n" +
                $"    associate {bare} is Option<i32>\n    public let x: Option<ref{{a}}/i32>\n";
        OriginRelationDiagnosticTest.AssertRecords(form, source, records, null);
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3585; `g3471/ow/rl/p/{ms,mt,mhq,mse}-*`): so does one that names one of two references which are one conformance in the Type's head scope
    // alone: by its Contract's clause, by its Type's well-formedness and by the evidence in it. A use owes nothing where one path gives nothing, so only it is refused.
    [Theory]
    [InlineData("N is i32", "", "N", " is K", "El{origin step} is " + Meet + "\n", "UnprovenOriginRelation_Kd " + Meet)]
    [InlineData("N is Pt", "    N.(Pt).Y is i32\n", "N.(Pt).Y", " is K", "El{origin step} is " + Meet + "\n", "UnprovenOriginRelation_Kd " + Meet)]
    [InlineData("N is Pt", "    N.(Pt).Y is i32\n", "N.(Pt).Y", "", "Ds<i32>.El{origin step} is Option<ref{b and step}/ref{a}/i32>\n", "InvalidOriginBinding_Kd Ds<i32>.El{origin step} is Option<ref{b and step}/ref{a}/i32>; UnprovenOriginRelation_Kd ref{b and step}/ref{a}/i32")]
    [InlineData("N is i32", "", "N", "", "El{origin step} is Zl<" + Meet + ">\n", "UnprovenOriginRelation_Kd Zl<" + Meet + ">")]
    public void ASpecificationOfJoinedReferencesHoldsByWhatEachPathGives(string slot, string joined, string argument, string required, string specification, string records)
    {
        foreach (var (first, second) in new[] { (Gives, Bare), (Bare, Gives), (Gives, Gives) })
        {
            string[] clauses = ["    Self is Da when T is Mt\n" + first.Replace("Ds.", "Ds<i32>."), $"    Self is Db<{argument}> when T is Mt\n" + second.Replace("Ds.", $"Ds<{argument}>.")];
            foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
            {
                var source = Fixing + "struct Zl<Y is K>\n    public let y: Option<Y>\ncontract Pt\n    associate Y\n" +
                    $"contract Ds<V>\n    associate E\n    associate El{{origin step}}{required}\ncontract Da: Ds<i32>\ncontract Db<V>: Ds<V>\nstruct Bt<T, {slot}> {{origin a, origin b}}\n{joined}{paths}    associate {specification}" +
                    "    public let t: Option<T>\n    public let n: Option<N>\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n";
                OriginRelationDiagnosticTest.AssertRecords($"{argument}: {paths}", source, first == second ? string.Empty : records, null);
            }
        }
    }

    // SPEC 8.6.1, 8.9.2 (PLAN G3585; `g3471/ow/rl/p/{one-k8-v,one-solo7n-i}`): the evidence in a specification may need of one path what another path of it is free of: where T
    // is Nt, Wz is Mk without `S is K`. Each path is asked for its own.
    [Theory]
    [InlineData(Gives, "")]
    [InlineData(Bare, "UnprovenOriginRelation_Kd Nz<Wz<T, " + Meet + ">>")]
    public void EvidenceInASpecificationHoldsForThePathThatNeedsIt(string first, string records)
    {
        var source = Fixing + "contract Nt\ncontract Mk\ncontract MkA: Mk\ncontract MkB: Mk\nstruct Wz<T, Y>\n    Self is MkA when Y is K\n    Self is MkB when T is Nt\n    public let t: Option<T>\n    public let y: Option<Y>\n" +
            "struct Nz<Y is Mk>\n    public let y: Option<Y>\ncontract Ds\n    associate E\n    associate El{origin step}\ncontract Da: Ds\ncontract Db: Ds\n" +
            $"struct Bt<T> {{origin a, origin b}}\n    Self is Da when T is Mt\n{first}    Self is Db when T is Nt\n{Bare}    associate Ds.El{{origin step}} is Nz<Wz<T, {Meet}>>\n" +
            "    public let t: Option<T>\n    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n";
        OriginRelationDiagnosticTest.AssertRecords(first, source, records, null);
    }

    // SPEC 8.6.1, 8.8.3 (PLAN G3585; `g3471/ow/rl/p/fixev-mi-v`): Mi's clause on the family that Po fixes needs `a outlives static`, which the evidence of Po's own clause needs of
    // each use of Po, and so of each use of Mi.
    [Fact]
    public void AFixedFamilysClauseHoldsByWhatTheParentsEvidenceNeeds()
    {
        var source = Fixing + "contract Mark\nstruct Wm<Y>\n    Self is Mark when Y is K\n    public let y: Option<Y>\n" +
            "struct Zk<V> {origin s}\n    Self is K\n    public let x: Option<V>\n    public let y: Option<ref{s}/i32>\n    public func mk(self: ref/Self) -> Option<ref{s}/V> => .None\n" +
            "contract Po<V>\n    associate E is Mark\n    associate El{origin step} is Zk<V>{step}\ncontract Mi<V>: Po<V>\n    associate Po<V>.El{_} is K\n" +
            "struct Bt {origin a}\n    Self is Mi<ref{a}/i32>\n    associate Po<ref{a}/i32>.E is Wm<S{a: a, b: static}>\n    public let x: Option<ref{a}/i32>\n";
        OriginRelationDiagnosticTest.AssertRecords("the parent's evidence", source, string.Empty, null);
    }

    // SPEC 8.9.2, 8.8.2, 15.6.1 (PLAN G2242, G2923; `joint-1222/review/p/rv-every-v`, `rv-ftna-v`, `p-b2/gvf-*`): what the well-formed input of a
    // Function Type gives is read over the available paths of `Op<Two{..}, D> is PA`, in either order: CA's needs `a outlives b` and CC's
    // nothing. A path whose condition is Refuted at the Type (SPEC 8.2.3: heads that differ, whatever Origins stand beside them) is none of them, so the input gives what f owes. One that a use may have proven
    // counts, so it gives nothing: an Origin that is `static` there, an equal one, a Type parameter; f, a definition, chooses CA's and its
    // uses owe the relation (O-829 (D)). One that is Proven leaves f itself nothing.
    [Theory]
    [InlineData("D is MC", "i32", "", "")]
    [InlineData("D is Copy", "Pl", "", "")]
    [InlineData("D is Copy, D is MC", "i32", "", "")]
    [InlineData("T is ME, T.Va is MC", "i32", "", "")]
    [InlineData("T is MD<D>", "i32", "", "")]
    [InlineData("T is Option<i64>", "i32", "", "")]
    [InlineData("D is Option<T>", "ref/i32", "", "")]
    [InlineData("D is Owned", "i32", "", "UnprovenOriginRelation_Kd x")]
    [InlineData("D is Owned", "ref/i32", "", "UnprovenOriginContract_Kd f")]
    [InlineData("T is MD<D>", "ref/i32", "", "UnprovenOriginContract_Kd f")]
    [InlineData("D is MC", "E", "<E>", "UnprovenOriginContract_Kd f<E>")]
    [InlineData("D is Copy, D is MC", "E", "<E is Copy>", "UnprovenOriginContract_Kd f<E>")]
    public void ATypeGivesWhatItsAvailablePathsNeed(string condition, string d, string binder, string records)
    {
        string[] clauses = ["    Self is CA when T is MA\n", $"    Self is CC when {condition}\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source = "contract MA\n    associate Wa\ncontract MC\ncontract MD<A>\ncontract ME\n    associate Va\nstruct Two {origin a, origin b}\n    Self is MA\n" +
                "    associate MA.Wa is Option<ref{b}/ref{a}/i32>\n    Self is MD<ref{a}/i32>\n    Self is ME\n    associate ME.Va is i32\n" +
                "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\nstruct Pl\n    public let n: i32\n" +
                $"contract PA\ncontract CA: PA\ncontract CC: PA\nstruct Op<T, D>\n{paths}    public let v: Option<T>\n    public let d: Option<D>\n" +
                $"struct Box<T is PA>\n    public let v: Option<T>\nfunc f{binder} {{origin u, origin v}} (w: Option<Box<Op<Two{{a: u, b: v}}, {d}>>>, x: ref{{u}}/i32, y: ref{{v}}/i32) -> ref{{v}}/i32\n" +
                "    return x\n";
            var value = $"func h{binder}(x: ref/i32, y: ref/i32{(d.Contains('/') ? ", z: ref/i32" : string.Empty)}) -> i32\n    let g: (Option<Box<Op<Two{{a: x, b: y}}, {d.Replace("ref/", "ref{z}/", StringComparison.Ordinal)}>>>, ref{{x}}/i32, ref{{y}}/i32) -> ref{{y}}/i32 = f{(binder.Length == 0 ? string.Empty : "<E>")}\n" +
                "    return 0\n";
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
                "contract MA\n    associate Wa\ncontract MB\n    associate Wb\n    associate Wc\ncontract MC\n    associate Wd\ncontract Fw\ncontract Fa: Fw\ncontract Fc: Fw\nstruct Two {origin c, origin m, origin d}\n    Self is MA\n" +
                "    associate MA.Wa is Option<ref{d}/ref{c}/i32>\n    Self is MB\n    associate MB.Wb is Option<ref{m}/ref{c}/i32>\n    associate MB.Wc is Option<ref{d}/ref{m}/i32>\n" +
                "    Self is MC\n    associate MC.Wd is Option<ref{m}/ref{c}/i32>\n    public let x: Option<ref{c}/i32>\n    public let y: Option<ref{m}/i32>\n    public let z: Option<ref{d}/i32>\n" +
                $"struct S<E>\n{paths}    public let e: Option<E>\nstruct Table<T is Fw>\n    public let v: Option<T>\n" +
                "func f {origin u, origin v} (t: Option<Table<S<Two{c: u, d: v}>>>, x: ref{u}/i32, y: ref{v}/i32) -> ref{v}/i32\n    u outlives v\n    return x\n" +
                "func h(x: ref/i32, y: ref/i32, z: ref/i32) -> i32\n    let g: (Option<Table<S<Two{c: x, m: z, d: y}>>>, ref{x}/i32, ref{y}/i32) -> ref{y}/i32 = f\n" +
                "    return 7\n";
            OriginRelationDiagnosticTest.AssertRecords(paths, source, records, null);
        }
    }

    // SPEC 8.9.2, 15.3.6: two slots of an annotation that its conditions make one Origin are one Origin to the comparison of the paths: Name's owes
    // `a outlives b`, Text's `a outlives c`, and b and c are both q. Where c is a itself, Text's path promises nothing about q, and a use may choose
    // it: the last row's result would keep an element that its caller replaces (`joint-1222/review-last/p/a5-day-v`, `review-merge/{p/r2-triv-i,b/day-leak-i}`).
    [Theory]
    [InlineData(TwoBorrows + "y" + TwoBorrowsEnd, "")]
    [InlineData(TwoBorrows + "x" + TwoBorrowsEnd, "UnprovenOriginRelation_Kd a")]
    [InlineData("func last(x: ref/i32, c: uniq/Array<i32>) -> ref{x}/i32\n    let z = c@follow[0]@ref\n    let g: ((Option<Page<List<Pair{a: sA, b: sB, c: sC}>>>, ref{z}/i32) -> ref{x}/i32, Option<Eql{a: origin sA, b: z}>, Option<Eql{a: origin sB, b: x}>, Option<Eql{a: origin sC, b: z}>) = (func [] (t, a) => a, .None, .None, .None)\n    return g.0(.None, z)\n", "UnprovenOriginRelation_Kd a")]
    public void ThePathsOfAnAnnotationAreComparedOverItsOrigins(string use, string records)
    {
        string[] clauses = ["    Self is ShowName when E is Name\n", "    Self is ShowText when E is Text\n"];
        foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
        {
            var source =
                "contract Name\n    associate N\ncontract Text\n    associate X\ncontract Show\ncontract ShowName: Show\ncontract ShowText: Show\n" +
                "struct Pair {origin a, origin b, origin c}\n    Self is Name\n    associate Name.N is Option<ref{b}/ref{a}/i32>\n    Self is Text\n    associate Text.X is Option<ref{c}/ref{a}/i32>\n" +
                "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\n    public let z: Option<ref{c}/i32>\n" +
                $"struct List<E>\n{paths}    public let e: Option<E>\nstruct Page<T is Show>\n    public let v: Option<T>\n{use}" + LocalOriginClauseTest.EqlType;
            OriginRelationDiagnosticTest.AssertRecords(paths, source, records, null);
        }
    }

    // The same where CC's condition is a Callable one over a region that g's Type leaves open (SPEC 15.6.1: an Origin is never a difference of two
    // signatures): a use may have proven it, as where the region is bound, so CC counts and the input gives nothing (`joint-1222/review/p3/rl-min-call*`).
    [Theory]
    [InlineData("", "")]
    [InlineData(", Option<Eql{a: m, b: a}>, Option<Eql{a: n, b: b}>", ", .None, .None")]
    public void APathWhoseCallableConditionReadsAnOpenRegionIsAvailable(string bound, string values)
    {
        static string Type(string two, string m, string n) => $"Option<Box<Op<Two{{{two}}}, (Hold{{{m}}}) -> i32, Hold{{{n}}}>>>";
        const string Inputs = "x: ref/i32, y: ref/i32, a: ref/i32, b: ref/i32) -> ref{y}/i32\n";
        var source =
            "contract MA\n    associate Wa\nstruct Two {origin a, origin b}\n    Self is MA\n    associate MA.Wa is Option<ref{b}/ref{a}/i32>\n" +
            "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\nstruct Hold {origin o}\n    public let v: ref{o}/i32\n" +
            "contract PA\ncontract CA: PA\ncontract CC: PA\nstruct Op<T, F, B>\n    Self is CA when T is MA\n    Self is CC when F is Callable<(B) -> i32>\n" +
            "    public let v: Option<T>\n    public let f: Option<F>\n    public let b: Option<B>\nstruct Box<T is PA>\n    public let v: Option<T>\n" +
            $"func first(w: {Type("a: x, b: y", "a", "b")}, {Inputs}    return x\n" +
            $"func h({Inputs}    b outlives a\n    let g: (({Type("a: x, b: y", "m", "n")}, ref{{x}}/i32, ref{{y}}/i32, ref{{a}}/i32, ref{{b}}/i32) -> ref{{y}}/i32, Option<Hold{{origin m}}>, Option<Hold{{origin n}}>{bound}) = (first, .None, .None{values})\n" +
            "    return y\n" + LocalOriginClauseTest.EqlType;
        OriginRelationDiagnosticTest.AssertRecords(bound, source, "UnprovenOriginContract_Kd first", null);
    }

    // SPEC 15.6.4 step 3, 8.15.2 (PLAN G2242): a callee's condition bounds the solve in the Semantics cases that the call's binding selects, as the
    // call owes it: `p outlives t` where s is a borrow. The callee's s and the caller's r stand at different places among their binders.
    [Theory]
    [InlineData("a borrow", "func g(m: ref/i32, o: ref/i32, n: ref/i32) -> i32\n    let r = f(m, o, n, .None)\n", "    let k: Option<ref{r}/i32> = .None\n    return 0\n", "")]
    [InlineData("a borrow, t fixed", "func g(m: ref/i32, o: ref/i32, n: ref/i32) -> ref{m}/i32\n", "    return f(m, o, n, .None)\n", "UnprovenOriginRelation_Kd f(m, o, n, .None)")]
    [InlineData("an owner", "func g(m: ref/i32, o: ref/i32) -> ref{m}/i32\n", "    return f(m, o, 1, .None)\n", "")]
    [InlineData("the caller's pair", "func g<q/W, r/V>(m: ref/i32, o: ref/i32, a: q/W, n: r/V) -> i32\n    q is ref or owner\n    r is ref or owner\n", "    let l = f(m, o, n@move, .None)\n    let k: Option<ref{l}/i32> = .None\n    return 0\n", "")]
    [InlineData("the caller's pair, an owner alone", "func g<q/W, r/V>(m: ref/i32, o: ref/i32, a: q/W, n: r/V) -> ref{m}/i32\n    q is ref or owner\n    r is owner\n", "    return f(m, o, n@move, .None)\n", "")]
    public void AConditionBoundsACallInTheCasesItsBindingSelects(string form, string header, string end, string records)
    {
        var body = "contract MA\n    associate Wa\nstruct Pc<s/T> {origin a, origin b}\n    s is ref or owner\n    Self is MA\n    associate MA.Wa is Option<s{b}/ref{a}/i32>\n    public let z: Option<s/T>\n" +
            "    public let x: Option<ref{a}/i32>\n    public let y: Option<ref{b}/i32>\nstruct Hm<T is MA>\n    public let v: Option<T>\n" +
            "func f<s/U> {origin t, origin p} (x: ref{t}/i32, y: ref{p}/i32, u: s/U, w: Option<Hm<Pc<s/U>{a: p, b: t}>>) -> ref{t}/i32\n    s is ref or owner\n    return x\n" + header + end;
        OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);
    }

    // SPEC 8.1.1, 8.6.1, 8.15.2 (PLAN G2904): a condition of a conformance is read at `s/V` as a formation's row is (SplitCase): at `owner/(ref/X)` the pair
    // is a `ref` whose target is X, so its own layer `t{static}/X` asks nothing of the Borrow's own Origin, and what the pair's owner case needs
    // (RegionCases.Absent) is neither given nor owed. A body is given what each use owes.
    [Theory]
    [InlineData("a layer, given at s owner", true, "func k<s/T> {origin o} (z: s/T, u: ref{o}/i32, v: ref{o}/i32, d: ref/W<H<s/ref{o}/i32>>) -> i32\n    s is owner\n    return keep(v)\n", "UnprovenOriginRelation_Kd v")]
    [InlineData("a layer, given at s ref", true, "func k<s/T> {origin o} (z: s/T, u: ref{o}/i32, v: ref{o}/i32, d: ref/W<H<s{o}/ref{o}/i32>>) -> i32\n    s is ref\n    return keep(v)\n", "")]
    [InlineData("a layer, owed at s owner", true, "func k<s/T>(z: s/T, u: ref/i32, v: ref/i32) -> i32\n    s is owner\n    let w: Option<W<H<s/ref{u}/i32>>> = .None\n    return 0\n", "")]
    [InlineData("a layer, owed at s ref", true, "func k<s/T>(z: s/T, u: ref/i32, v: ref/i32) -> i32\n    s is ref\n    let w: Option<W<H<s{u}/ref{u}/i32>>> = .None\n    return 0\n", "UnprovenOriginRelation_Kd Option<W<H<s{u}/ref{u}/i32>>>")]
    [InlineData("the owner case, given where r is a Borrow", false, "func k<s/T> {origin o, origin e} (z: s/T, u: ref{o}/i32, v: ref{e}/i32, d: ref/W<P<s/ref{o}/i32>{e}>) -> i32\n    s is owner\n    return keep(v)\n", "UnprovenOriginRelation_Kd v")]
    [InlineData("the owner case, given where r is owner", false, "func k<s/T> {origin e} (z: s/T, u: ref/i32, v: ref{e}/i32, d: ref/W<P<s/i32>{e}>) -> i32\n    s is owner\n    return keep(v)\n", "")]
    [InlineData("the owner case, owed where r is a Borrow", false, "func k<s/T>(z: s/T, u: ref/i32, v: ref/i32) -> i32\n    s is owner\n    let w: Option<W<P<s/ref{u}/i32>{v}>> = .None\n    return 0\n", "")]
    [InlineData("the owner case, owed where r is owner", false, "func k<s/T>(z: s/T, u: ref/i32, v: ref/i32) -> i32\n    s is owner\n    let w: Option<W<P<s/i32>{v}>> = .None\n    return 0\n", "UnprovenOriginRelation_Kd Option<W<P<s/i32>{v}>>")]
    [InlineData("a function value that leaves its maker", true, "func mk<s/T>(z: s/T, w: ref/i32) -> (Option<W<H<s/ref{w}/i32>>>, ref{w}/i32) -> ref{static}/i32\n    s is owner\n    T is Owned\n    return func [] (d, v) => v\n", "UnprovenOriginRelation_Kd v")] // printed 91 for 7
    [InlineData("a function value that keeps the Borrow", true, "func mk<s/T>(z: s/T, w: ref/i32) -> (Option<W<H<s/ref{w}/i32>>>, ref{w}/i32) -> ref{w}/i32\n    s is owner\n    T is Owned\n    return func [] (d, v) => v\n", "")]
    public void AConditionIsReadWhereItsArgumentSplits(string form, bool layer, string body, string records)
    {
        var declarations = layer
            ? "contract Peek\n    associate Item\nstruct H<t/X>\n    t is ref or uniq\n    Self is Peek\n    associate Peek.Item is Option<t{static}/X>\n    public var y: Option<t/X>\nstruct W<M is Peek>\n"
            : "contract Peek\n    associate Item\nstruct S {origin a}\n    Self is Peek\n    associate Peek.Item is Option<ref{static}/ref{a}/i32>\n    public let x: ref{a}/i32\nstruct Cp<T>\n    Self is Copy when T is Peek\n    public let v: raw/T\n" +
                "struct P<r/U> {origin a}\n    r is owner or ref\n    Self is Copy\n    public let y: r{a}/Cp<S{a}>\nstruct W<M is Copy>\n";
        OriginRelationDiagnosticTest.AssertRecords(form, declarations + "    public var m: Option<M>\nfunc keep(v: ref{static}/i32) -> i32 => 0\n" + body, records, null);
    }

    // SPEC 8.4.3, 8.6.1, 8.8.3 (the owner's O-833 (A); PLAN G2242 (7), G2716): the conditions of the reference that a refinement entails,
    // read at the conforming Type, are the conformance's and owed at each use of the child's evidence, by whatever the reference names: a
    // parameter, `Self`, an associated Type, through a parent's parent, below a structure, behind a `when` and as a `when` premise's or an
    // associated Type's evidence, and where a clause of the Type also writes that reference, in whatever order. The Contract and the
    // conformance owe nothing, and a use that proves them is valid.
    [Theory]
    [InlineData("a parameter", "contract Kid<E> : Mark<ref{static}/E>\n", "    Self is Kid<ref{x}/i32>\n", "Kid<ref{b}/i32>")]
    [InlineData("Self", "contract Kid : Mark<ref{static}/Self>\n", "    Self is Kid\n", "Kid")]
    [InlineData("an associated Type", "contract Pi\n    associate E\ncontract Kid : Pi, Mark<ref{static}/Self.E>\n", "    Self is Kid\n    associate E is ref{x}/i32\n", "Kid")]
    [InlineData("a parent's parent", "contract Mid<E> : Mark<ref{static}/E>\ncontract Kid : Mid<Self>\n", "    Self is Kid\n", "Kid")]
    [InlineData("below a structure", "contract Kid : Mark<Option<(ref{static}/Self, i32)>>\n", "    Self is Kid\n", "Kid")]
    [InlineData("a premise's evidence", "contract Low : Mark<ref{static}/Self>\nstruct Lo {origin x}\n    Self is Low\n    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\ncontract Kid\n    associate L is Low\n", "    Self is Kid\n    associate L is Lo{x}\n", "Kid")]
    [InlineData("a clause that writes it before", "contract Pi\n    associate E\ncontract Kid : Pi, Mark<ref{static}/Self.(Pi).E>\n", "    Self is Mark<ref{static}/Self.(Pi).E>\n    Self is Kid\n    associate E is ref{x}/i32\n", "Kid")]
    public void ARefinementsReferenceIsOwedAtEachUse(string form, string contracts, string conformance, string premise)
    {
        var inputs = premise.Contains("{b}", StringComparison.Ordinal) ? " {origin b} (t: ref/T, w: Option<ref{b}/i32>)" : "(t: ref/T, w: Option<ref/i32>)";
        var declarations = "contract Mark<E>\n    func size(self: ref/Self) -> i32\n" + contracts + "struct H {origin x}\n" + conformance +
            "    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n" +
            $"func take<T is {premise}>{inputs} -> i32\n    return 0\n";
        OriginRelationDiagnosticTest.AssertRecords(form, declarations + "func outer {origin h} (s: ref/H{h}, w: Option<ref{h}/i32>) -> i32 => take(s, w)\n", "UnprovenOriginRelation_Kd take(s, w)", null);
        OriginRelationDiagnosticTest.AssertRecords(form, declarations + "func outer(s: ref/H{static}, w: Option<ref{static}/i32>) -> i32 => take(s, w)\n", string.Empty, null);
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
        var declarations = "contract Mark<E>\ncontract Kid : Mark<Option<ref{static}/Self>>\nopen struct B\n    Self is Kid\n    public init() => ()\n" +
            $"{between}struct D {{origin x}} : {heritage}\n{clause}    public let e: Option<ref{{x}}/i32>\n    public init() : base() => self.e = .None\n";
        AssertOwedAtTheHeir(form, declarations);
    }

    [Theory]
    [InlineData("inherited", "")]
    [InlineData("the heir's own clause", "    Self is Kid\n    associate Kid.El{_} is X{x}\n")]
    public void AnInheritedConformanceOwesItsClausesOnAFamilyAtTheHeir(string form, string clause)
    {
        var declarations = "contract Ke<Q>\n    associate W\nstruct X {origin s}\n    Self is Ke<B{s}>\n    associate Ke<B{s}>.W is i32\n    Self is Ke<D{s}>\n    associate Ke<D{s}>.W is Option<ref{static}/ref{s}/i32>\n" +
            "    public let r: Option<ref{s}/i32>\ncontract Kid\n    associate El{origin step} is Ke<Self>\nopen struct B {origin x}\n    Self is Kid\n    associate Kid.El{_} is X{x}\n    public let e: Option<ref{x}/i32>\n    public init() => self.e = .None\n" +
            $"struct D {{origin x}} : B{{x}}\n{clause}    public init() : base() => ()\n";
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
        foreach (var binding in new[] { "Option<ref{static}/ref{s}/i32>", "i32" })
        {
            var source = $"contract Ke<Q>\n    associate W\nstruct X {{origin s}}\n    Self is Ke<B>\n    associate Ke<B>.W is i32\n    Self is Ke<D>\n    associate Ke<D>.W is {binding}\n    Self is Ke<Dd>\n    associate Ke<Dd>.W is i32\n    public let r: Option<ref{{s}}/i32>\n{contract}open struct D : B\n    public init() : base() => ()\nstruct Dd : D\n    public init() : base() => ()\n" +
                $"struct Zq<T is C>\n    public let t: Option<T>\n    public init() => self.t = .None\nenum Ze<T is C>\n    E\nfunc us<T is C>(t: ref/T) -> i32\n    return 0\n{use}";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {binding}", source, binding == "i32" ? string.Empty : records, null);
        }
    }

    // SPEC 8.6.2, 8.6.1 (`g2677/rescope/build2/p/heir-d-*`): what its implementation uses is judged there too: at D, `U is Mark` rests on MA and MB alike, whose
    // conditions leave c unproven, so D has no path and only its use has a record.
    [Theory]
    [InlineData("", "NoApplicableOverload_Kd need(d)")]
    [InlineData("        z outlives static\n", "")]
    public void AnInheritedConformanceNeedsItsImplementationsEvidenceAtTheHeir(string given, string records)
    {
        var source = "contract K\n    associate Out\n    func mk(self: ref/Self) -> Self.Out\nstruct S {origin a}\n    Self is K\n    public let x: ref{a}/i32\n    public func mk(self: ref/Self) -> Option<ref{static}/ref{a}/i32> => .None\n" +
            "contract Eqx\n    func same(self: ref/Self, other: ref/Self) -> i32\ncontract Mark\ncontract MA: Mark\ncontract MB: Mark\nstruct Wz<X, Y>\n    Self is MA when X is Eqx\n    Self is MB when Y is K\n    public let x: Option<X>\n    public let y: Option<Y>\n" +
            $"contract Run\n    func run<U is Wz<Self, S{{z}}>>(self: ref/Self, u: ref/U, z: ref/i32) -> i32\n{given}open struct B\n    Self is Eqx\n    Self is Run\n    public let n: i32\n    public func same(self: ref/Self, other: ref/Self) -> i32 => 0\n" +
            "    public func run<U is Mark>(self: ref/Self, u: ref/U, z: ref/i32) -> i32\n        return 0\nstruct D : B\n    public let m: i32\nfunc need<T is Run>(t: ref/T) -> i32\n    return 0\nfunc use(d: ref/D) -> i32 => need(d)\n";
        OriginRelationDiagnosticTest.AssertRecords(given, source, records, null);
    }

    // SPEC 4.9.1, 15.6.1, 15.8.2 (`joint3/attack3/p/de-{mov,nst}-*`): a Dictionary literal forms its Type, so it owes what `K is Equatable` needs, as a
    // construction does: a Closure that takes the Dictionary assumes it by the well-formedness of its environment. Accepted before, and the first read
    // freed storage natively.
    [Theory]
    [InlineData("    let m = [c: 1]\n    let f = func [m@move, x] () -> ref{static}/i32 => x\n    return f()\n")]
    [InlineData("    let f = func [c, x] () -> ref{static}/i32\n        let m = [c: 1]\n        let g = func [m@move, x] () -> ref{static}/i32 => x\n        return g()\n    return f()\n")]
    public void ADictionaryLiteralOwesItsKeysEvidence(string body)
    {
        foreach (var given in new[] { string.Empty, "    x outlives static\n" })
        {
            var source = KzAtStatic + "struct Ec<T is Copy>\n    Self is Copy\n    public let t: T\n    public init(t: T) => self.t = t\n    Self is Equatable when T is Kz\n" +
                $"        public func equals(self: ref/Self, other: ref/Self) -> bool => self.t.mk()@follow == other.t.mk()@follow\nfunc go(x: ref/i32) -> ref{{static}}/i32\n{given}    let c = Ec.init(S.init(x))\n{body}";
            OriginRelationDiagnosticTest.AssertRecords(given + body, source, given.Length == 0 ? "UnprovenOriginRelation_Kd [c: 1]" : string.Empty, null);
        }
    }

    // SPEC 8.13.2, 8.6.1 (DECISIONS Q135; `q1617/dr/p`, `q1617/rv/own`, `q1617/b/p`): the header of a specialization uses that S is K, by a Constraint of its original or by one of its Type arguments, so it proves there what that needs
    // from what the declarations state, whatever its body does; the body then has what any body has. `mv` stores x over y: the caller that knows S only by the Constraint sees no relation, and where such a body was accepted the
    // read of y read freed storage natively.
    [Theory]
    [InlineData("func f<X is K>(d: uniq/X) -> ()\n    ()\nspecialize func f<S>(d: uniq/S) -> () => ()\n", "UnprovenOriginRelation_Kd S")]
    [InlineData("func f<X is K>(d: uniq/X) -> ()\n    ()\nspecialize func f<S>(d: uniq/S) -> () => d.y = d.x\n", "UnprovenOriginRelation_Kd S; UnprovenOriginRelation_Kd d.x")]
    [InlineData("func f<X is K or No>(d: uniq/X) -> ()\n    ()\nspecialize func f<S>(d: uniq/S) -> () => ()\n", "UnprovenOriginRelation_Kd S")] // No is Refuted at S,
    [InlineData("func f<X is K or Fr>(d: uniq/X) -> ()\n    ()\nspecialize func f<S>(d: uniq/S) -> () => ()\n", "")] // and Fr needs nothing there.
    [InlineData("func f<X is Fr and K>(d: uniq/X) -> ()\n    ()\nspecialize func f<S>(d: uniq/S) -> () => ()\n", "UnprovenOriginRelation_Kd S")]
    [InlineData("func f<T, X is K>(t: T, d: uniq/X) -> ()\n    ()\nspecialize func f<i32, S>(t: i32, d: uniq/S) -> () => ()\n", "UnprovenOriginRelation_Kd S")]
    [InlineData("func f<T is K>() -> i32\n    return 0\nspecialize func f<S>() -> i32 => 1\n", "UnprovenOriginRelation_Kd S")] // No input shows S.
    [InlineData("func f<X is K>(d: uniq/Bx<X>) -> i32\n    return 0\nspecialize func f<S>(d: uniq/Bx<S>) -> i32 => d.size()\n", "UnprovenOriginRelation_Kd S")] // Nor does Bx<S> prove itself.
    [InlineData("func f<T>(d: ref/T) -> i32 => 0\nspecialize func f<Bx<S>>(d: ref/Bx<S>) -> i32 => 1\n", "UnprovenOriginRelation_Kd Bx<S>")]
    [InlineData("func f<X is K>(d: uniq/X) -> Option<X.(K).Item>\n    return .None\nspecialize func f<S>(d: uniq/S) -> Option<S.(K).Item> => .None\n", "UnprovenOriginRelation_Kd S")] // Nor the item.
    [InlineData("func f<X>(d: uniq/X) -> () => ()\nspecialize func f<S>(d: uniq/S) -> () => need(d)\n", "UnprovenOriginRelation_Kd need(d)")] // The original asks nothing.
    [InlineData("func f<T>(d: uniq/Bx<S>, t: T) -> () => ()\nspecialize func f<i32>(d: uniq/Bx<S>, t: i32) -> () => mv(d)\n", "")] // The signature of the original needs it, and each caller sees that.
    [InlineData("func f<X is K>(d: uniq/X) -> ()\n    ()\nspecialize func f<S>(d: uniq/S) -> () => fire(d, .On(up))\n", "UnprovenOriginRelation_Kd S; UnprovenOriginRelation_Kd fire(d, .On(up))")]
    [InlineData("func f<F, X is K>(g: F, d: uniq/X) -> () => ()\nspecialize func f<((i32) -> i32, i32), S>(g: ((i32) -> i32, i32), d: uniq/S) -> () => ()\n", "UnprovenOriginRelation_Kd S")] // Nor what stands beside a Function Type,
    [InlineData("func f<F, X is K>(g: F, d: uniq/Bx<X>) -> () => ()\nspecialize func f<(i32) -> ((i32) -> i32), S>(g: (i32) -> ((i32) -> i32), d: uniq/Bx<S>) -> () => d.w.y = d.w.x\n", "UnprovenOriginRelation_Kd S")] // the first argument itself or in one.
    public void ASpecializationProvesWhatItsConstraintsNeed(string functions, string records)
    {
        foreach (var stated in new[] { string.Empty, "    a outlives b\n" })
        {
            var source = "contract K\n    associate Item\ncontract No\ncontract Fr\nstruct S {origin a, origin b}\n" + stated + "    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n    Self is Fr\n    public var x: ref{a}/i32\n    public var y: ref{b}/i32\n" +
                "struct Bx<W is K>\n    public var w: W\n    public func size(self: ref/Self) -> i32 => 1\nfunc need<X is K>(d: uniq/X) -> ()\n    ()\nenum Ev<W is K>\n    On((uniq/W, Option<W.(K).Item>) -> ())\n" +
                "func fire<W is K>(d: uniq/W, e: Ev<W>) -> ()\n    ()\nfunc up(d: uniq/S, i: Option<Option<ref{d.b}/ref{d.a}/i32>>) -> () => d.y = d.x\nfunc mv(d: uniq/Bx<S>) -> () => d.w.y = d.w.x\n" + functions;
            OriginRelationDiagnosticTest.AssertRecords(stated + functions, source, stated.Length == 0 ? records : string.Empty, null);
        }
    }

    // SPEC 23.1 (DECISIONS Q135): the record stands at the Type argument whose two slots it names, which are the line that is missing in that Type. A Constraint that no relation would prove is unproven itself (PLAN G863), no limit.
    [Theory]
    [InlineData("i32, S", "t: i32, d: uniq/S", "X is K", "UnprovenOriginRelation_Kd S", "requires S.a outlives S.b, which is not proven")]
    [InlineData("ref/i32, S", "t: ref/i32, d: uniq/S", "X is K", "UnprovenOriginRelation_Kd S", "requires S.a outlives S.b, which is not proven")]
    [InlineData("i32, uniq/S", "t: i32, d: uniq/uniq/S", "X is Owned", "UnprovenConstraint_Kd f<i32, uniq/S>(t: i32, d: uniq/uniq/S) -> () => ()", null)]
    public void AHeaderNamesWhatItsTypeDoesNotState(string argument, string input, string clause, string records, string? label)
    {
        var source = "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n" +
            $"func f<T, {clause}>(t: T, d: uniq/X) -> ()\n    ()\nspecialize func f<{argument}>({input}) -> () => ()\n";
        OriginRelationDiagnosticTest.AssertRecords(argument, source, records, label);
    }

    // What proves it there: a layer of the original's signature, and what S publishes of itself, here by a Field that keeps an item (`q1617/b/p/lend-*`, `q1617/dr/p/pub-v`).
    [Theory]
    [InlineData("a: b, b: step", "")]
    [InlineData("a: step, b: b", "UnprovenOriginRelation_Kd Cell")]
    public void ALayerOfTheOriginalsSignatureProvesIt(string item, string records)
    {
        var source = "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\ncontract Lender\n    associate E{origin step}\nstruct Cell {origin b}\n    Self is Lender\n" +
            $"    associate Lender.E{{origin step}} is S{{{item}}}\n    public let y: ref{{b}}/i32\nfunc peek<D is Lender>(d: ref/D) -> i32\n    D.(Lender).E{{d}} is K\n    return 0\nspecialize func peek<Cell>(d: ref/Cell) -> i32 => d.y@follow\n";
        OriginRelationDiagnosticTest.AssertRecords(item, source, records, null);
    }

    // SPEC 8.13.2, 15.6.1: so do the Types that the definition of the original assumes well formed: one that its Constraint alone names, and a result beside a projection, which stays unresolved
    // there. What a projection resolves to is no premise, below a layer that takes its Semantics from it neither: its item shows `a outlives b` (`q1617/j753/p/{wt-day-v,lr-fld-*}`, `kc/rs-same-v`).
    [Theory]
    [InlineData("func width<T is Table>(t: ref/T, page: ref/i32) -> i32\n    T.(Table).Row{page} is Shown<ref{page}/T>\n    return 1\nspecialize func width<Names>(t: ref/Names, page: ref/i32) -> i32 => 2\n", "")]
    [InlineData("func width<T is Table and Source>(t: ref/T, page: ref/i32) -> Option<ref{page}/(T, T.(Source).Item)>\n    T.(Table).Row{page} is Tall\n    return .None\nspecialize func width<Names>(t: ref/Names, page: ref/i32) -> Option<ref{page}/(Names, i32)> => .None\n", "")]
    [InlineData("func width<T is Table and Source>(t: ref/T, page: ref/i32) -> Option<(T, T.(Source).Item)>\n    T.(Table).Row{page} is Tall\n    return .None\nspecialize func width<Names>(t: ref/Names, page: ref/i32) -> Option<(Names, i32)> => .None\n", "UnprovenOriginRelation_Kd Names")]
    [InlineData("func f<D is Source>(d: uniq/D, z: Wrap<D.(Source).Item>.(Lay).Under) -> ()\n    ()\nspecialize func f<Two>(d: uniq/Two, z: Bx<ref{d.b}/ref{d.a}/i32>) -> () => ()\n", "UnprovenOriginRelation_Kd Two")]
    [InlineData("func f<D is Source>(d: uniq/D, z: ref/Wrap<D.(Source).Item>.(Lay).Under) -> ()\n    ()\nspecialize func f<Two>(d: uniq/Two, z: ref/Bx<ref{d.b}/ref{d.a}/i32>) -> () => ()\n", "UnprovenOriginRelation_Kd Two")]
    public void WhatTheOriginalAssumesOfItsTypesProvesIt(string functions, string records)
    {
        var source = "contract Shown<A>\ncontract Tall\n    associate Top\ncontract Table\n    associate Row{origin step}\ncontract Source\n    associate Item\n" +
            "struct Names {origin b}\n    Self is Table\n    associate Table.Row{origin step} is Name{s: step, b: b}\n    Self is Source\n    associate Source.Item is i32\n    public let first: ref{b}/i32\n" +
            "struct Name {origin s, origin b}\n    Self is Shown<ref{s}/Names{b}>\n    Self is Tall\n    associate Tall.Top is ref{s}/ref{b}/i32\n" +
            "contract Lay\n    associate Under\nstruct Bx<X>\nstruct Wrap<s/T>\n    Self is Lay\n    associate Lay.Under is Bx<T>\n" +
            "struct Two {origin a, origin b}\n    Self is Source\n    associate Source.Item is ref{b}/ref{b}/ref{a}/i32\n    public var x: ref{a}/i32\n    public var y: ref{b}/i32\n" + functions;
        OriginRelationDiagnosticTest.AssertRecords(functions, source, "UnprovenConstraint_Kd T" + (records.Length == 0 ? string.Empty : "; " + records), null);
    }

    [Theory]
    [InlineData("    public let kept: Option<Rd<S2{a: a, b: b}>>\n", "")]
    [InlineData("", "UnprovenOriginRelation_Kd S")]
    public void WhatAKeyPublishesOfItselfProvesIt(string field, string records)
    {
        var source = "contract K2\n    associate Item\nstruct S2 {origin a, origin b}\n    Self is K2\n    associate K2.Item is Option<ref{b}/ref{a}/i32>\nstruct Rd<W is K2>\n    public let w: Option<W>\ncontract K\n    associate Item\n" +
            "struct S {origin a, origin b}\n    Self is K\n    associate K.Item is Rd<S2{a: a, b: b}>\n    public var x: ref{a}/i32\n    public var y: ref{b}/i32\n" + field +
            "func f<X is K>(d: uniq/X) -> Option<X.(K).Item>\n    return .None\nspecialize func f<S>(d: uniq/S) -> Option<S.(K).Item>\n    d.y = d.x\n    return .None\n";
        OriginRelationDiagnosticTest.AssertRecords(field, source, records, null);
    }

    // SPEC 8.4.3, 8.9.2, 15.6.1 (PLAN G3186; `rp-g3186/p/dy-*`): Table<I, K> is Lister<i32> by its rank's clause, which owes `a outlives static` for a Name, and at `I = i32` by its
    // rows' too, which owes nothing and which a call may take, whichever clause stands first. So a definition over I has the relation only where it states it, or where that other
    // way owes it as well. Each was accepted without, and the read freed storage natively (91 for 7 at O0 and O2).
    [Theory]
    [InlineData("func reader<I is Owned>(p: ref/i32, k: Option<I>) -> ((Option<Page<Table<I, Name{p}>>>, ref{p}/i32) -> ref{static}/i32)\n@    return func [] (h: Option<Page<Table<I, Name{p}>>>, y: ref{p}/i32) -> ref{static}/i32 => y\n", "UnprovenOriginContract_Kd func [] (h: Option<Page<Table<I, Name{p}>>>, y: ref{p}/i32) -> ref{static}/i32 => y")]
    [InlineData("func item<I> {origin p} (h: Option<Page<Table<I, Name{p}>>>, y: ref{p}/i32) -> ref{static}/i32 => y\nfunc reader<I is Owned>(p: ref/i32, k: Option<I>) -> ((Option<Page<Table<I, Name{p}>>>, ref{p}/i32) -> ref{static}/i32)\n@    return item<I>\n", "UnprovenOriginContract_Kd item<I>")]
    [InlineData("contract Has\n    associate F\nfunc reader<Q is Has> {origin p} (h: Option<Page<Table<Q.F, Name{p}>>>, y: ref{p}/i32, k: Option<Q>) -> ref{static}/i32\n    Q.F is i32\n@    return y\n", "UnprovenOriginRelation_Kd y")]
    public void ADefinitionAssumesWhatEachConformanceThatMayNameTheReferenceOwes(string definition, string records)
    {
        foreach (var free in new[] { true, false })
        {
            string[] clauses = [$"    Self is ByRow<I>{(free ? string.Empty : " when K is Keyed")}\n", "    Self is ByRank<i32> when K is Keyed\n"];
            foreach (var paths in new[] { clauses[0] + clauses[1], clauses[1] + clauses[0] })
            {
                var source = Listed(paths);
                OriginRelationDiagnosticTest.AssertRecords(paths, source + definition.Replace("@", string.Empty), free ? records : string.Empty, null);
                OriginRelationDiagnosticTest.AssertRecords(paths, source + definition.Replace("@", "    p outlives static\n"), string.Empty, null);
            }
        }
    }

    // The same reference where the premises refute the other way (SPEC 8.2.3): no use of reader has it, so the relation is given (`joint3/stop/read/p/day-feed-v`).
    [Fact]
    public void AConformanceThatIsRefutedToNameTheReferenceTakesNothingAway()
        => OriginRelationDiagnosticTest.AssertRecords(
            "Q.F is string",
            Listed("    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n") + "contract Has\n    associate F\nfunc reader<Q is Has> {origin p} (h: Option<Page<Table<Q.F, Name{p}>>>, y: ref{p}/i32, k: Option<Q>) -> ref{static}/i32\n    Q.F is string\n    return y\n",
            string.Empty,
            null);

    // Where no definition over I stands between, the callback is made at the known Type and needs nothing.
    [Fact]
    public void ACallbackAtAKnownTypeTakesTheWayThatOwesNothing()
    {
        var source = Listed("    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n") + "func each {origin p} (f: (Option<Page<Table<i32, Name{p}>>>) -> i32, w: ref{p}/i32) -> i32 => f(.None)\n" +
            "func go(x: ref/i32) -> i32 => each(func [] (h: Option<Page<Table<i32, Name{x}>>>) -> i32 => 7, x)\nlet n = [5]\nConsole.writeLine(\"\\(go(n[0]@ref))\")\n";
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
        const string Element = "U<Bs<X>{a}, S{a}, X, i32, string>\n";
        foreach (var given in new[] { string.Empty, "    q outlives static\n" })
        {
            var source = "contract Mx\n    associate W\nstruct S {origin a}\n    Self is Mx\n    associate Mx.W is Option<ref{static}/ref{a}/i32>\n    public let r: ref{a}/i32\ncontract Kq<X>\ncontract Pr<X>\n    associate E is Kq<X>\n" +
                "contract K0<X>: Kq<X>\ncontract K1<X>: Kq<X>\ncontract K2<X>: Kq<X>\ncontract K3<X>: Kq<X>\nstruct U<D, W, P0, P1, P2>\n    Self is K2<P0> when W is Mx\n    Self is K1<P1> when W is Mx\n    Self is K0<P1> when D is Pr<P2>\n    Self is K3<P2>\n" +
                $"    public let d: Option<D>\n    public let w: Option<W>\ncontract Ch<X0, X1, X2>: {parents}\nstruct Bs<X> {{origin a}}\n    Self is Ch<X, i32, string>\n    associate Pr<X>.E is {Element}    associate Pr<i32>.E is {Element}    associate Pr<string>.E is {Element}" +
                "    public let r: ref{a}/i32\n    public let k: Option<X>\nstruct Hp<D is Pr<i32>>\n    public let d: Option<D>\n" +
                $"func conv<X> {{origin q}} (h: Option<Hp<Bs<X>{{q}}>>, x: ref{{q}}/i32, k: Option<X>) -> ref{{static}}/i32\n{given}    return x\n";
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
            foreach (var (stated, body) in new[] { ("        p outlives static\n", "self.y"), (string.Empty, "$abort(\"none\")") })
            {
                foreach (var given in new[] { "    x outlives static\n", string.Empty })
                {
                    var source = Listed(paths) + "contract Reads<D>\n    func read(self: ref/Self) -> ref{static}/i32\n        D is Lister<i32>\nstruct Im<I> {origin p}\n    Self is Reads<Table<I, Name{p}>>\n    public let y: ref{p}/i32\n" +
                        $"    public let k: Option<I>\n    public init(y: ref{{p}}/i32, k: Option<I>)\n        self.y = y\n        self.k = k@move\n    public func read(self: ref/Self) -> ref{{static}}/i32\n{stated}        return {body}\n" +
                        "func reads<T is Reads<D>, D is Lister<i32>>(t: ref/T, d: Option<D>) -> ref{static}/i32\n    return t.read()\nfunc twice<T is Reads<D>, D is Lister<i32>>(t: ref/T, d: Option<D>) -> ref{static}/i32\n    return reads(t, d@move)\n" +
                        "struct Held<T is Reads<D>, D>\n    public let t: Option<T>\n    public let d: Option<D>\nfunc held {origin q} (h: Option<Held<Im<i32>{q}, Table<i32, Name{q}>>>, y: ref{q}/i32) -> ref{static}/i32 => $abort(\"none\")\n" +
                        $"func go(x: ref/i32) -> ref{{static}}/i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init(x, k)\n    let t: Option<Table<i32, Name{{x}}>> = .None\n    {use}\n";
                    OriginRelationDiagnosticTest.AssertRecords(paths + use + given, source, given.Length == 0 && stated.Length != 0 ? $"UnprovenOriginRelation_Kd {record}" : string.Empty, null);
                }
            }
        }
    }

    // SPEC 8.6.1, 15.6.1 (O-1219 (A): the relation that the comparison needs and that only the evidence for the requirement's premises proves; PLAN G3186; `rp-g3186/rv/p/{pj,wt}-*`): read takes
    // `p outlives static` by a projection in its signature, or by a Type that its Constraint names. Im stands, and each use of it owes the relation.
    [Theory]
    [InlineData("", "v: Option<@.(Lister<i32>).Row>")]
    [InlineData("<U is Page<@>>", "u: Option<U>")]
    public void AConformanceOwesWhatTheSignatureOfAnImplementationTakes(string slots, string input)
    {
        foreach (var paths in new[] { "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "    Self is ByRank<i32> when K is Keyed\n    Self is ByRow<I>\n" })
        {
            string At(string argument) => $"    func read{slots}(self: ref/Self, {input}) -> ref{{static}}/i32\n".Replace("@", argument);
            var source = Listed(paths).Replace("contract Lister<T>\n", "contract Lister<T>\n    associate Row\n").Replace("    public let i:", "    associate Lister<I>.Row is i32\n    associate Lister<i32>.Row is i32\n    public let i:") +
                $"contract Reads<D>\n{At("D")}        D is Lister<i32>\nstruct Im<I> {{origin p}}\n    Self is Reads<Table<I, Name{{p}}>>\n    public let y: ref{{p}}/i32\n    public let k: Option<I>\n" +
                $"    public init(y: ref{{p}}/i32, k: Option<I>)\n        self.y = y\n        self.k = k@move\n    public {At("Table<I, Name{p}>").TrimStart()}        return self.y\n" +
                "struct Held<T is Reads<D>, D>\n    public let t: Option<T>\n    public let d: Option<D>\nfunc held {origin q} (h: Option<Held<Im<i32>{q}, Table<i32, Name{q}>>>, y: ref{q}/i32) -> i32 => 0\n";
            foreach (var given in new[] { "    x outlives static\n", string.Empty })
            {
                OriginRelationDiagnosticTest.AssertRecords(paths + given, source + $"func go(x: ref/i32) -> i32\n{given}    return held(.None, x)\n", given.Length == 0 ? "UnprovenOriginRelation_Kd .None" : string.Empty, null);
            }
        }
    }

    // SPEC 15.6.1 "An Origin well-formedness condition is published by the contract that needs it", 8.6.1, 8.8.3 (PLAN G3186; `rp-g3186/rv2/{e-day,e-par,y-out,c-dom}-*`, `p/tk-own-*`): the
    // comparison of read with its requirement takes `a outlives static` from the evidence for the requirement's premise: for its result, also over the requirement's own Origin u, for
    // its input or for that input's formation. Im stands, and each use of it owes the relation. Each was refused at the conformance.
    [Theory]
    [InlineData("Reads", "(self: ref/Self) -> ref{static}/i32", "(self: ref/Self) -> ref{a}/i32 => self.y")]
    [InlineData("Child", "(self: ref/Self) -> ref{static}/i32", "(self: ref/Self) -> ref{a}/i32 => self.y")]
    [InlineData("Reads", "(self: ref/Self, o: ref/i32) -> ref{o}/i32", "(self: ref/Self, o: ref/i32) -> ref{a}/i32 => self.y")]
    [InlineData("Reads", "(self: ref/Self, r: R)", "(self: ref/Self, r: ref{static}/i32) => ()")]
    [InlineData("Reads", "(self: ref/Self, v: Option<ref{static}/ref{static}/i32>)", "(self: ref/Self, v: Option<ref{static}/ref{a}/i32>) => ()")]
    public void AConformanceOwesEachRelationThatItsComparisonsTake(string contract, string requirement, string implementation)
    {
        foreach (var paths in new[] { "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "    Self is ByRank<i32> when K is Keyed\n    Self is ByRow<I>\n" })
        {
            var source = Listed(paths) + $"contract Reads<D, R>\n    func read{requirement}\n        D is Lister<i32>\ncontract Child<D, R>: Reads<D, R>\n" +
                $"struct Im<I> {{origin a}}\n    Self is {contract}<Table<I, Name{{a}}>, ref{{a}}/i32>\n    public let y: ref{{a}}/i32\n    public let k: Option<I>\n    public init(y: ref{{a}}/i32, k: Option<I>)\n        self.y = y\n        self.k = k@move\n" +
                $"    public func read{implementation}\nfunc uses<T is Reads<D, R>, D, R>(t: ref/T, d: Option<D>, r: Option<R>) -> i32\n    return 0\n";
            foreach (var given in new[] { "    x outlives static\n", string.Empty })
            {
                var use = $"func go(x: ref/i32) -> i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init(x, k)\n    let d: Option<Table<i32, Name{{x}}>> = .None\n    let r: Option<ref{{x}}/i32> = .None\n    return uses(i@ref, d@move, r)\n";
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
    [InlineData("Lister<i32>", "(self: ref/Self, show: (ref/E) -> i32) -> i32", "(self: ref/Self, show: (ref/ref{a}/i32) -> i32) -> i32", true)]
    [InlineData("Lister<i32>", "(self: ref/Self, show: (F) -> i32) -> i32", "(self: ref/Self, show: (ref{a}/i32) -> i32) -> i32", false)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<ref{static}/E>) -> F)", "(self: ref/Self) -> ((Option<ref{static}/ref{a}/i32>) -> ref{a}/i32)", true)]
    [InlineData("Keyed", "(self: ref/Self) -> ((i32) -> F)", "(self: ref/Self) -> ((i32) -> ref{a}/i32)", false)]
    [InlineData("Keyed", "(self: ref/Self, o: ref/i32) -> ref{o}/i32", "(self: ref/Self, o: ref/i32) -> ref{a}/i32", false)]
    [InlineData("Lister<i32>", "(self: ref/Self, o: ref/i32) -> ref{o}/i32", "(self: ref/Self, o: ref/i32) -> ref{a}/i32", false)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Name{a}>) -> ref{a}/i32)", true)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<D>) -> F)", "(self: ref/Self) -> ((Option<Name{a}>) -> ref{a}/i32)", false)]
    [InlineData("Keyed", "(self: ref/Self, show: (Hold<D>) -> E) -> i32", "(self: ref/Self, show: (Hold<Name{a}>) -> ref{static}/i32) -> i32", true)]
    [InlineData("Keyed", "(self: ref/Self, show: (Option<D>) -> E) -> i32", "(self: ref/Self, show: (Option<Name{a}>) -> ref{static}/i32) -> i32", false)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> ((i32) -> F))", "(self: ref/Self) -> ((Hold<Name{a}>) -> ((i32) -> ref{a}/i32))", true)]
    [InlineData("Keyed", "(self: ref/Self) -> ((i32) -> ((Hold<D>) -> F))", "(self: ref/Self) -> ((i32) -> ((Hold<Name{a}>) -> ref{a}/i32))", true)]
    [InlineData("Keyed", "(self: ref/Self, h: Hold<D>) -> ((i32) -> F)", "(self: ref/Self, h: Hold<Name{a}>) -> ((i32) -> ref{a}/i32)", false)]
    [InlineData("Keyed", "(self: ref/Self) -> ((Page<Pair<D, Self, D, E, F>>) -> F)", "(self: ref/Self) -> ((Page<Pair<Name{a}, Im<I>{a}, Name{a}, ref{a}/i32, ref{static}/i32>>) -> ref{a}/i32)", false, "", "struct Pair<A, B, D, E, F>\n    Self is ByRow<i32> when B is Reads<D, E, F>\n    Self is ByRank<i32> when A is Keyed\n    public let x: Option<(A, B, D, E, F)>\n")]
    [InlineData("Lister<i32>", "(self: ref/Self) -> ((Page<D>) -> F)", "(self: ref/Self) -> ((Page<Dual<Name{a}, Loop{a}>>) -> ref{a}/i32)", false, "Dual<Name{@}, Loop{@}>", "struct Dual<A, B>\n    Self is ByRow<i32> when B is Keyed\n    Self is ByRank<i32> when A is Keyed\n    public let x: Option<(A, B)>\nstruct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Loop {origin p}\n    Self is Keyed\n    associate Keyed.Key is Option<Need<Im<i32>{p}, Dual<Name{p}, Loop{p}>, ref{p}/i32, ref{static}/i32>>\n    public let y: ref{p}/i32\n")]
    [InlineData("Lister<i32>", "(self: ref/Self) -> ((Page<D>) -> F)", "(self: ref/Self) -> ((Page<Dual<Name{a}, Name{a}>>) -> ref{a}/i32)", true, "Dual<Name{@}, Name{@}>", "struct Dual<A, B>\n    Self is ByRow<i32> when B is Keyed\n    Self is ByRank<i32> when A is Keyed\n    public let x: Option<(A, B)>\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late{a}>) -> ref{a}/i32)", true, "Late{@}", "struct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Late {origin p}\n    Self is Keyed\n    associate Keyed.Key is (ref{static}/ref{p}/i32, Option<Need<Im<i32>{p}, Late{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late{a}>) -> ref{a}/i32)", true, "Late{@}", "struct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Late {origin p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name{p}>>, Option<Need<Im<i32>{p}, Late{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late{a}>) -> ref{a}/i32)", true, "Late{@}", "struct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Late {origin p}\n    Self is Keyed\n    associate Keyed.Key is Option<Hold<Aux{p}>>\nstruct Aux {origin p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name{p}>>, Option<Need<Im<i32>{p}, Late{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<D>) -> F)", "(self: ref/Self) -> ((Option<Late{a}>) -> ref{a}/i32)", false, "Late{@}", "struct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Late {origin p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name{p}>>, Option<Need<Im<i32>{p}, Late{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<D>) -> F)", "(self: ref/Self) -> ((Option<Late{a}>) -> ref{a}/i32)", false, "Late{@}", "struct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Late {origin p}\n    Self is Keyed\n    associate Keyed.Key is (ref{static}/ref{p}/i32, Option<Need<Im<i32>{p}, Late{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\n")]
    [InlineData("Lister<i32>", "(self: ref/Self) -> ((Page<D>) -> F)", "(self: ref/Self) -> ((Page<Ring<Knot{a}, Name{a}>>) -> ref{a}/i32)", true, "Ring<Knot{@}, Name{@}>", "struct Ring<A, B>\n    Self is ByRow<i32> when A is Keyed, A.(Keyed).Key is Lister<i32>\n    Self is ByRank<i32> when B is Keyed\n    public let x: Option<(A, B)>\nstruct Knot {origin p}\n    Self is Keyed\n    associate Keyed.Key is Ring<Knot{p}, Name{p}>\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late<i64>{a}>) -> ref{a}/i32)", true, "Late<i64>{@}", "contract Marked\n    associate Mark\nstruct Held<K is Marked>\n    public let x: Option<K>\ncontract Marks<L, F>\n    func act(self: ref/Self) -> ((Held<L>) -> F)\n        L is Marked\nstruct Needs<P is Marks<L, F>, L, F>\n    public let x: Option<P>\nstruct Own {origin a}\n    Self is Marks<Aux{a}, ref{static}/i32>\n    public let y: ref{a}/i32\n    public func act(self: ref/Self) -> ((Held<Aux{a}>) -> ref{a}/i32) => $abort(\"none\")\nstruct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Both<I, K>\n    Self is ByRow<I> when K is Marked\n    Self is ByRank<i32> when K is Keyed\n    public let x: Option<(I, K)>\nstruct Aux {origin p}\n    Self is Marked\n    associate Marked.Mark is (Option<Hold<Name{p}>>, Option<Needs<Own{p}, Aux{p}, ref{static}/i32>>)\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name{p}>>, Option<Need<Im<i32>{p}, Late<i64>{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\nstruct Late<T> {origin p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Both<T, Aux{p}>>>\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Option<D>) -> F)", "(self: ref/Self) -> ((Option<Late<i64>{a}>) -> ref{a}/i32)", false, "Late<i64>{@}", "contract Marked\n    associate Mark\nstruct Held<K is Marked>\n    public let x: Option<K>\ncontract Marks<L, F>\n    func act(self: ref/Self) -> ((Held<L>) -> F)\n        L is Marked\nstruct Needs<P is Marks<L, F>, L, F>\n    public let x: Option<P>\nstruct Own {origin a}\n    Self is Marks<Aux{a}, ref{static}/i32>\n    public let y: ref{a}/i32\n    public func act(self: ref/Self) -> ((Held<Aux{a}>) -> ref{a}/i32) => $abort(\"none\")\nstruct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Both<I, K>\n    Self is ByRow<I> when K is Marked\n    Self is ByRank<i32> when K is Keyed\n    public let x: Option<(I, K)>\nstruct Aux {origin p}\n    Self is Marked\n    associate Marked.Mark is (Option<Hold<Name{p}>>, Option<Needs<Own{p}, Aux{p}, ref{static}/i32>>)\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name{p}>>, Option<Need<Im<i32>{p}, Late<i64>{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\nstruct Late<T> {origin p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Both<T, Aux{p}>>>\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late<i64>{a}>) -> ref{a}/i32)", true, "Late<i64>{@}", "struct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Aux {origin p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name{p}>>, Option<Need<Im<i32>{p}, Late<i64>{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\nstruct Late<T> {origin p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Table<T, Aux{p}>>>\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late<i32>{a}>) -> ref{a}/i32)", true, "Late<i32>{@}", "struct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Aux {origin p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name{p}>>, Option<Need<Im<i32>{p}, Late<i32>{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\nstruct Late<T> {origin p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Table<T, Aux{p}>>>\n    public let y: ref{p}/i32\n")]
    [InlineData("Keyed", "(self: ref/Self) -> ((Hold<D>) -> F)", "(self: ref/Self) -> ((Hold<Late<Array<i32>>{a}>) -> ref{a}/i32)", true, "Late<Array<i32>>{@}", "struct Need<P is Reads<D, E, F>, D, E, F>\n    public let x: Option<P>\nstruct Turn<I, K>\n    Self is ByRow<i32> when I is Copy\n    Self is ByRank<i32> when K is Keyed\n    public let x: Option<(I, K)>\nstruct Aux {origin p}\n    Self is Keyed\n    associate Keyed.Key is (Option<Hold<Name{p}>>, Option<Need<Im<i32>{p}, Late<Array<i32>>{p}, ref{p}/i32, ref{static}/i32>>)\n    public let y: ref{p}/i32\nstruct Late<T> {origin p}\n    Self is Keyed\n    associate Keyed.Key is Option<Page<Turn<T, Aux{p}>>>\n    public let y: ref{p}/i32\n")]
    public void AConformanceTakesWhatItsComparisonLeavesUnprovenWhereItIsAsked(string premise, string requirement, string implementation, bool proven, string named = "", string declared = "")
    {
        string At(string argument, string origin) => named.Length != 0 ? named.Replace("@", origin) : premise == "Keyed" ? "Name{" + origin + "}" : $"Table<{argument}, Name{{{origin}}}>";
        var listed = Listed("    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n") + "struct Hold<K is Keyed>\n    public let x: Option<K>\n" + declared;
        var source = $"contract Reads<D, E, F>\n    func read{requirement}\n        D is {premise}\n" +
            $"struct Im<I> {{origin a}}\n    Self is Reads<{At("I", "a")}, ref{{a}}/i32, ref{{static}}/i32>\n    public let y: ref{{a}}/i32\n    public let k: Option<I>\n    public init(y: ref{{a}}/i32, k: Option<I>)\n        self.y = y\n        self.k = k@move\n" +
            $"    public func read{implementation} => $abort(\"none\")\nfunc uses<T is Reads<D, E, F>, D, E, F>(t: ref/T, d: Option<D>, e: Option<E>, f: Option<F>) -> i32\n    return 0\n";
        foreach (var given in new[] { "    x outlives static\n", string.Empty })
        {
            var use = $"func go(x: ref/i32) -> i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init(x, k)\n    let d: Option<{At("i32", "x")}> = .None\n    let e: Option<ref{{x}}/i32> = .None\n    let f: Option<ref{{static}}/i32> = .None\n    return uses(i@ref, d@move, e, f)\n";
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
        var types = keys.Split("; ").Select(static (key, i) => (Name: (char)('A' + i), Key: Regex.Replace(Regex.Replace(key.Replace("gives", "Option<Hold<Name{p}>>"), "Hold<([A-D])>", "Hold<$1{p}>"), "via ([A-D])", "Page<Table<Name{p}, $1{p}>>"))).ToArray();
        var uses = string.Concat(types.Select(static x => $"func go{x.Name}(x: ref/i32) -> i32\n    let of{x.Name}: Option<{x.Name}{{x}}> = .None\n    return only(of{x.Name}@move)\n"));
        foreach (var first in types)
        {
            var declared = string.Concat(types.OrderBy(x => x != first).Select(static x => $"struct {x.Name} {{origin p}}\n    Self is Keyed\n    associate Keyed.Key is {x.Key}\n    public let y: ref{{p}}/i32\n"));
            OriginRelationDiagnosticTest.AssertRecords($"{keys}; {first.Name} first", TwoWays() + "func only<K is Keyed>(k: Option<K>) -> i32\n    return 0\n" + declared + uses, string.Join("; ", types.Select(static x => $"UnprovenOriginRelation_Kd only(of{x.Name}@move)")), null);
        }
    }

    // SPEC 8.3.3, 8.6.1, 15.6.1 (PLAN G3186; `rp-g3186/rv9/{c1,c2,na,mu,st-none}*`): so do two circles, one of which asks for the other only by a comparison that a row of its own lets it make, whichever is
    // declared first: `act` names what Late's conformance owes, in a projection or in a nested input, and D's evidence gives it. In the last, Late owes nothing where its way by Aux does, so its input gives nothing.
    [Theory]
    [InlineData("(self: ref/Self, k: G) -> i32", "(self: ref/Self, k: Late{n}.(Coded).Code) -> i32", "Aux@", "i32", "(Option<Held<Name{p}>>, need)", "(Option<Held<Name{p}>>, Option<Held<Mate{p}>>)", false)]
    [InlineData("(self: ref/Self) -> G", "(self: ref/Self) -> ((Held<Late{n}>) -> ref{n}/i32)", "Aux@", "(Held<Late@>) -> ref{static}/i32", "(Option<Held<Name{p}>>, need)", "(Option<Held<Name{p}>>, Option<Held<Mate{p}>>)", true)]
    [InlineData("(self: ref/Self, k: G) -> i32", "(self: ref/Self, k: Late{n}.(Coded).Code) -> i32", "Table<#, Aux@>", "i32", "(Option<Held<Name{p}>>, need)", "(Option<Held<Name{p}>>, Option<Held<Mate{p}>>)", false)]
    [InlineData("(self: ref/Self, k: G) -> i32", "(self: ref/Self, k: Late{n}.(Coded).Code) -> i32", "Aux@", "i32", "(Option<Held<Name{p}>>, need)", "(Option<Held<Name{p}>>, Option<Need<Cost{p}, Late{p}, i32>>)", false)]
    [InlineData("(self: ref/Self) -> G", "(self: ref/Self) -> ((Held<Late{n}>) -> ref{n}/i32)", "Name@", "(Held<Late@>) -> ref{static}/i32", "need", "(Option<Page<Both<Aux{p}, Name{p}>>>, Option<Held<Aux{p}>>)", false)]
    public void CirclesThatAskForEachOtherByAComparisonOweTheSameInEveryOrder(string requirement, string implementation, string d, string g, string aux, string late, bool proven)
    {
        string At(string type, string argument, string origin) => type.Replace("#", argument).Replace("@", origin);
        string Linked(string name, string link) => $"struct {name} {{origin p}}\n    Self is Coded\n    associate Coded.Code is i32\n    associate Coded.Link is {link.Replace("need", $"Option<Need<Price<i64>{{p}}, {At(d, "i64", "{p}")}, {At(g, "i64", "{p}")}>>")}\n    public let y: ref{{p}}/i32\n";
        var listed = "contract Coded\n    associate Code\n    associate Link\nstruct Held<K is Coded>\n    public let x: Option<K>\ncontract Lister<T>\ncontract ByRow<T>: Lister<T>\ncontract ByRank<T>: Lister<T>\nstruct Page<D is Lister<i32>>\n    public let x: Option<D>\n" +
            "struct Table<I, K>\n    Self is ByRow<I>\n    Self is ByRank<i32> when K is Coded\n    public let x: Option<(I, K)>\nstruct Both<I, K>\n    Self is ByRow<i32> when I is Coded\n    Self is ByRank<i32> when K is Coded\n    public let x: Option<(I, K)>\n" +
            $"contract Column<D, G>\n    func act{requirement}\n        D is {(d.StartsWith("Table", StringComparison.Ordinal) ? "Lister<i32>" : "Coded")}\nstruct Need<P is Column<D, G>, D, G>\n    public let x: Option<P>\nfunc uses<T is Column<D, G>, D, G>(t: ref/T, d: Option<D>, g: Option<G>) -> i32\n    return 0\n" + Linked("Name", "ref{static}/ref{p}/i32");
        string[] declared =
        [
            $"struct Price<I> {{origin n}}\n    Self is Column<{At(d, "I", "{n}")}, {At(g, "I", "{n}")}>\n    public let y: ref{{n}}/i32\n    public let k: Option<I>\n    public init(y: ref{{n}}/i32, k: Option<I>)\n        self.y = y\n        self.k = k@move\n    public func act{implementation} => $abort(\"none\")\n",
            Linked("Aux", aux),
            Linked("Late", late),
            late.Contains("Cost", StringComparison.Ordinal) ? "struct Cost {origin n}\n    Self is Column<Late{n}, i32>\n    public let y: ref{n}/i32\n    public func act(self: ref/Self, k: Aux{n}.(Coded).Code) -> i32 => 7\n" : Linked("Mate", "Option<Held<Late{p}>>"),
        ];
        foreach (var given in new[] { "    x outlives static\n", string.Empty })
        {
            var use = $"func go(x: ref/i32) -> i32\n{given}    let k: Option<i32> = .None\n    let price = Price.init(x, k)\n    let d: Option<{At(d, "i32", "{x}")}> = .None\n    let g: Option<{At(g, "i32", "{x}")}> = .None\n    return uses(price@ref, d@move, g@move)\n";
            for (var i = 0; i < declared.Length; i++)
            {
                OriginRelationDiagnosticTest.AssertRecords($"{implementation}; {late}; {i} first; {given}", listed + string.Concat(declared[i..]) + string.Concat(declared[..i]) + use, proven || given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd uses(price@ref, d@move, g@move)", null);
            }
        }
    }

    // SPEC 8.3.3, 8.6.1, 8.9.2 (PLAN G3186; `rp-g3186/r10/ex-*`, `rp-g3186/rv10/{u-i,w-v,y-v}-*`; DECISIONS Q89): a way that leads back to the conformance counts beside another, so what it owes is owed, whichever is
    // declared first. `act` names a projection of the Type in P's row; its premise is over the Type in P's reference. The last is the use: of one Type, or of P's conformance.
    [Theory]
    [InlineData("A: Option<Page<Table<A, C, B>>>; B: Option<Held<A>>; C: (Option<Held<Name>>, Option<Held<D>>); D: Option<Held<C>>", "A")]
    [InlineData("A: Option<Page<Table<D, Name, D>>>; B: Option<Held<C>>; C: Option<Page<Table<C, A, B>>>; D: Option<Held<B>>", "D")]
    [InlineData("A: Option<Held<C>>; B: (Option<Need<P, C>>, Option<Page<Table<C, Name, C>>>); C: Option<Page<Table<C, B, A>>>; P: C, B", "P")]
    [InlineData("A: Option<Page<Table<C, Plain, B>>>; B: Option<Held<A>>; C: (Option<Need<P, B>>, Option<Page<Table<B, B, Name>>>); P: B, B", "P")]
    public void AWayThatLeadsBackIsOwedInEveryOrder(string keys, string used)
    {
        static string Over(string text, string origin) => Regex.Replace(text, @"\b([A-DP]|Name|Plain)\b", "$1{" + origin + "}");
        const string Y = "    public let y: ref{p}/i32\n";
        var types = keys.Split("; ").Select(static x => x.Split(": ")).ToArray();
        var declared = types.Select(static x => x[0] == "P" ?
            $"struct P {{origin p}}\n    Self is Column<{Over(x[1].Split(", ")[0], "p")}>\n{Y}    public init(y: ref{{p}}/i32) => self.y = y\n    public func act(self: ref/Self, k: {Over(x[1].Split(", ")[1], "p")}.(Keyed).Code) -> i32 => 7\n" :
            $"struct {x[0]} {{origin p}}\n    Self is Keyed\n    associate Keyed.Code is i32\n    associate Keyed.Key is {Over(x[1], "p")}\n{Y}").ToArray();
        var source = "contract Keyed\n    associate Code\n    associate Key\nstruct Name {origin p}\n    Self is Keyed\n    associate Keyed.Code is ref{static}/ref{p}/i32\n    associate Keyed.Key is i32\n" +
            $"struct Plain {{origin p}}\n    Self is Keyed\n    associate Keyed.Code is i32\n    associate Keyed.Key is i32\n{Y}struct Held<K is Keyed>\n    public let x: Option<K>\ncontract Lister<T>\ncontract ByRow<T>: Lister<T>\ncontract ByRank<T>: Lister<T>\n" +
            "struct Page<D is Lister<i32>>\n    public let x: Option<D>\nstruct Table<I, J, K>\n    Self is ByRow<i32> when I is Keyed, J is Keyed\n    Self is ByRank<i32> when K is Keyed\n    public let x: Option<(I, J, K)>\n" +
            "contract Column<D>\n    func act(self: ref/Self, k: i32) -> i32\n        D is Keyed\nstruct Need<P is Column<D>, D>\n    public let x: Option<P>\nfunc width<T is Column<D>, D>(t: ref/T, d: Option<D>) -> i32\n    return 0\nfunc only<K is Keyed>(k: Option<K>) -> i32\n    return 0\n";
        var call = used == "P" ? "width(P.init(x)@ref, d@move)" : "only(d@move)";
        foreach (var given in new[] { "    x outlives static\n", string.Empty })
        {
            var use = $"func go(x: ref/i32) -> i32\n{given}    let d: Option<{Over(used == "P" ? types[^1][1].Split(", ")[0] : used, "x")}> = .None\n    return {call}\n";
            for (var i = 0; i < declared.Length; i++)
            {
                OriginRelationDiagnosticTest.AssertRecords($"{keys}; {i} first; {given}", source + string.Concat(declared[i..]) + string.Concat(declared[..i]) + use, given.Length != 0 ? string.Empty : $"UnprovenOriginRelation_Kd {call}", null);
            }
        }
    }

    // SPEC 8.3.3, 8.9.2, 15.3.5 (DECISIONS Q89; `q1754/own/{o1,o3,o13}`): in a circle a way that leads back frees nothing, also by a conformance that is free itself (Book, by i32), nor in a circle
    // through a Type's conditions (Frame); outside it a way that owes nothing frees the others (Late over static).
    [Theory]
    [InlineData("Chapter: Option<Page<Table<Book{p}, Name{p}>>>; Book: Option<Page<Table<Chapter{p}, Plain>>>", "only", "Chapter{x}", false)]
    [InlineData("Chapter: Option<Page<Table<Book{p}, Name{p}>>>; Book: Option<Page<Table<Chapter{p}, Plain>>>", "only", "Book{x}", true)]
    [InlineData("Host: Option<Page<Table<Guest{p}, Plain>>>; Guest: Option<Frame{p}>; Frame: Option<Page<Table<Host{p}, Name{p}>>>", "only", "Guest{x}", false)]
    [InlineData("Late: Option<Page<Table<Late{p}, Name{p}>>>", "only", "Late{x}", false)]
    [InlineData("Late: Option<Page<Table<Late{p}, Name{p}>>>", "listed", "Table<Late{static}, Name{x}>", true)]
    [InlineData("Late: Option<Page<Table<Late{p}, Name{p}>>>", "listed", "Table<Late{x}, Name{x}>", false)]
    public void AWayThatLeadsBackFreesNothing(string keys, string use, string used, bool proven)
    {
        var declared = keys.Split("; ").Select(static x => x.Split(": ")).Select(static x =>
            $"struct {x[0]} {{origin p}}\n" + (x[0] == "Frame" ? $"    public let row: {x[1]}\n" : $"    Self is Keyed\n    associate Keyed.Key is {x[1]}\n    public let y: ref{{p}}/i32\n")).ToArray();
        var source = TwoWays() + "struct Plain\n    Self is Keyed\n    associate Keyed.Key is i32\nfunc only<K is Keyed>(k: Option<K>) -> i32\n    return 0\nfunc listed<D is Lister<i32>>(d: Option<D>) -> i32\n    return 0\n";
        foreach (var given in new[] { "    x outlives static\n", string.Empty })
        {
            var asked = $"func go(x: ref/i32) -> i32\n{given}    let k: Option<{used}> = .None\n    return {use}(k@move)\n";
            foreach (var order in new[] { declared, declared.Reverse() })
            {
                OriginRelationDiagnosticTest.AssertRecords(keys + used + given, source + string.Concat(order) + asked, proven || given.Length != 0 ? string.Empty : $"UnprovenOriginRelation_Kd {use}(k@move)", null);
            }
        }
    }

    // SPEC 8.6.2, 8.9.2, 15.3.5 (DECISIONS Q89; PLAN G3827; `q1754/g3827/p/e-*`): a circle through a requirement's Constraint is such a circle. Panel is Drawn only if Rim<Panel> is an Album, whose Cover holds a Page
    // that lists by `Panel is Drawn` or by its last Name. So the use in `go` owes what Note takes, `q outlives static`. Accepted before, and `go` gave freed storage natively.
    [Fact]
    public void AWayThatLeadsBackThroughARequirementsConstraintFreesNothing()
    {
        const string Source = "contract Keyed\n    associate Key\nstruct Name {origin a}\n    Self is Keyed\n    associate Keyed.Key is Option<ref{static}/ref{a}/i32>\n    public let text: ref{a}/i32\ncontract Lister\ncontract ByRow: Lister\ncontract ByRank: Lister\n" +
            "struct Table<T, I, K>\n    Self is ByRow when T is Drawn, I is Keyed\n    Self is ByRank when K is Keyed\n    public let row: Option<(T, I, K)>\nstruct Page<D is Lister>\n    public let d: Option<D>\ncontract Keeper<V>\n" +
            "    func keep(v: V) -> ref{static}/i32\ncontract Album<V>\n    associate Cover is Keeper<V>\ncontract ByFrame<V>: Album<V>\ncontract ByPanel<V>: Album<V>\ncontract Drawn\n" +
            "    func draw<U is Rim<Self>{s: z, t: static}>(self: ref/Self, u: ref/U, z: ref/i32) -> i32\n";
        string[] types =
        [
            "struct Plain {origin s}\n    Self is Keeper<ref{s}/i32>\n    public let x: Option<ref{s}/i32>\n    public func keep(v: ref{s}/i32) -> ref{static}/i32 => $abort(\"none\")\n",
            "struct Note {origin s, origin t}\n    Self is Keeper<ref{s}/i32>\n    public let page: Option<Page<Table<Panel, Name{s}, Name{t}>>>\n    public func keep(v: ref{s}/i32) -> ref{static}/i32 => v\n",
            "struct Rim<X> {origin s, origin t}\n    Self is ByFrame<ref{s}/i32> when X is Frame\n        associate Album<ref{s}/i32>.Cover is Plain{s}\n    Self is ByPanel<ref{s}/i32> when X is Panel\n        associate Album<ref{s}/i32>.Cover is Note{s: s, t: t}\n    public let x: Option<(ref{s}/i32, ref{t}/i32)>\n    public init() => self.x = .None\n",
            "open struct Frame\n    Self is Drawn\n    public init() => ()\n    public func draw<U is Album<ref{z}/i32>>(self: ref/Self, u: ref/U, z: ref/i32) -> i32\n        return 1\n",
            "struct Panel: Frame\n    public init(): base() => ()\n",
        ];
        foreach (var given in new[] { "    x outlives static\n", string.Empty })
        {
            foreach (var order in new[] { types, types.Reverse() })
            {
                var use = $"func cover<U is Album<V>, V>(u: ref/U, z: V) -> ref{{static}}/i32\n    return U.(Album<V>).Cover.keep(z@move)\n" +
                    $"func go(x: ref/i32) -> ref{{static}}/i32\n{given}    let u: Rim<Panel>{{s: x, t: static}} = Rim.init()\n    return cover(u@ref, x)\n";
                OriginRelationDiagnosticTest.AssertRecords(given, Source + string.Concat(order) + use, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd cover(u@ref, x)", null);
            }
        }
    }

    // SPEC 8.3.3, 15.6.1 (DECISIONS Q89; `q1754/rvc/p/e1-*`, `q1754/x/e1n`): in a circle an input gives only what is owed whichever way holds. Chapter is listed by Leaf, whose own list comes back to it through Node or
    // holds by Book, and so owes nothing, or by Name. So Book's `Hold<Chapter{p}>` does not give the `p outlives static` of its result, unless Leaf owes it too.
    [Theory]
    [InlineData("Far<Node{p}, Book{p}>", false)]
    [InlineData("(Far<Node{p}, Book{p}>, ref{static}/ref{p}/i32)", true)]
    public void AnInputInACircleGivesWhatIsOwedWhicheverWayHolds(string leaf, bool proven)
    {
        static string Lists(string name) => $"struct {name}<I, K>\n    Self is ByRow when I is Keyed, I.(Keyed).Key is Lister\n    Self is ByRank when K is Keyed\n";
        static string Keyed(string name, string key) => $"struct {name} {{origin p}}\n    Self is Keyed\n    associate Keyed.Key is {key}\n";
        var source = "contract Keyed\n    associate Key\ncontract Lister\ncontract ByRow: Lister\ncontract ByRank: Lister\nstruct Page<D is Lister>\nstruct Hold<K is Keyed>\n" + Lists("Near") + Lists("Far") +
            Keyed("Name", "ref{static}/ref{p}/i32") + "func only<K is Keyed>(k: Option<K>) -> i32\n    return 1\nfunc of(k: Option<Book>) -> i32 => only(k@move)\n";
        string[] declared = [Keyed("Node", "Near<Leaf{p}, Name{p}>"), Keyed("Leaf", leaf), Keyed("Chapter", "Option<Page<Near<Leaf{p}, Name{p}>>>"), Keyed("Book", "(Hold<Chapter{p}>) -> Option<Hold<Name{p}>>")];
        foreach (var order in new[] { declared, declared.Reverse() })
        {
            OriginRelationDiagnosticTest.AssertRecords(leaf, source + string.Concat(order), proven ? string.Empty : "UnprovenOriginRelation_Kd only(k@move)", null);
        }
    }

    // SPEC 8.3.3, 8.6.2, 8.9.2 (DECISIONS Q89; `q1754/own/{o5,o6,o7,o8}`, `rp-g3188/c/every/fall`): so it is where an inherited conformance fails by that alone: Panel's Edge would owe `step outlives static`, but
    // Frame owes the condition of each way (`owed`), and `P is not Widget` is not proven. One that fails for another reason, a member that the heir cannot have, is no way.
    // Whoever forms Rim<Frame{..}> owes those conditions, so a definition that takes one may assume them (SPEC 15.6.1).
    [Theory]
    [InlineData("First when P is Widget, A is Cached; Second when B is Cached", "Drawable", "", "sb", "Unknown")]
    [InlineData("First when P is Widget, A is Cached; Second when B is Cached; Third when P is Widget, C is Cached", "Drawable", "", "sbc", "Unknown")]
    [InlineData("First when P is Widget, A is Cached; Second when B is Cached; Third when Q is Widget, C is Cached", "Drawable", "", "sbc", "Unknown")]
    [InlineData("First when P is Widget; Second when A is Cached", "(not First) or Second", "", "s", "Unknown")]
    [InlineData("First when P is Widget, A is Cached; Second when B is Cached", "Drawable", "same(self: ref/Self, other: ref/Self) -> bool", "b", "Refuted")]
    public void WhatAWayThatLeadsBackOwesIsOwedWhereTheHeirFailsByItAlone(string ways, string drawn, string member, string owed, string heir)
    {
        const string Head = "contract Cached\n    associate Entry\nstruct Label {origin a}\n    Self is Cached\n    associate Cached.Entry is Option<ref{static}/ref{a}/i32>\n    public let text: ref{a}/i32\n" +
            "contract Drawable\ncontract First: Drawable\ncontract Second: Drawable\ncontract Third: Drawable\ncontract Edged<W>\n    associate Shows\n" +
            "func show<X is Edged<Panel>>(x: Option<X>) -> i32\n    return 1\nfunc plain<P is not Widget>(p: Option<P>) -> i32\n    return 1\n" +
            "struct Rim<X is Edged<Panel>>\n    public let x: Option<X>\n";
        const string Row = "Option<Canvas<Row<Panel, Plate, Label{s}, Label{b}, Label{c}>>>";
        var source = Head + $"struct Row<P, Q, A, B, C>\n    Self is {ways.Replace("; ", "\n    Self is ")}\n    public let cells: Option<(P, Q, A, B, C)>\nstruct Canvas<X is {drawn}>\n    public let x: Option<X>\n" +
            $"contract Widget\n    associate Edge{{origin step}} is Edged<Self>\n{(member.Length == 0 ? string.Empty : $"    func {member}\n")}";
        string Base(string name, string edge) => $"open struct {name}\n    Self is Widget\n    associate Widget.Edge{{origin step}} is Frame{{{edge}}}\n{(member.Length == 0 ? string.Empty : $"    public func {member} => true\n")}";
        string[] declared =
        [
            "struct Frame {origin s, origin b, origin c}\n    Self is Edged<Base>\n    associate Edged<Base>.Shows is i32\n    Self is Edged<Ground>\n    associate Edged<Ground>.Shows is i32\n" +
                $"    Self is Edged<Panel>\n    associate Edged<Panel>.Shows is {Row}\n    Self is Edged<Plate>\n    associate Edged<Plate>.Shows is {Row}\n    public let y: Option<(ref{{s}}/i32, ref{{b}}/i32, ref{{c}}/i32)>\n",
            Base("Base", "s: step, b: static, c: static"),
            "struct Panel: Base\n",
            Base("Ground", "s: static, b: static, c: step"),
            "struct Plate: Ground\n",
        ];
        var uses = string.Concat("sbc".Select(x => $"func by{x}(x: ref/i32) -> i32\n    let of{x}: Option<Frame{{{string.Join(", ", "sbc".Select(y => $"{y}: {(x == y ? "x" : "static")}"))}}}> = .None\n    return show(of{x}@move)\n")) +
            "func none() -> i32\n    let panel: Option<Panel> = .None\n    return plain(panel@move)\n" +
            string.Concat("sbc".Select(x => $"func given{x} {{origin p}} (rim: Option<Rim<Frame{{{string.Join(", ", "sbc".Select(y => $"{y}: {(x == y ? "p" : "static")}"))}}}>>, r{x}: ref{{p}}/i32) -> ref{{static}}/i32\n    return r{x}\n"));
        var expected = string.Join("; ", owed.Select(static x => $"UnprovenOriginRelation_Kd show(of{x}@move)")) + (heir == "Unknown" ? "; UnprovenConstraint_Kd plain(panel@move)" : string.Empty) +
            string.Concat("sbc".Except(owed).Select(static x => $"; UnprovenOriginRelation_Kd r{x}"));
        for (var i = 0; i < declared.Length; i++)
        {
            OriginRelationDiagnosticTest.AssertRecords($"{ways}; {drawn}; {member}; {i} first", source + string.Concat(declared[i..]) + string.Concat(declared[..i]) + uses, expected, null);
        }
    }

    // SPEC 8.3.3, 8.6.2 (DECISIONS Q89; `rp-g3188/rv8/p/{ng2,ng3}-*`): Wing is Quiet only where Panel is no Widget, which stands in Frame's circle, so Wing waits for that verdict before its own. Where Panel's Edge would owe
    // `step outlives static`, a condition of no way that leads back, Wing is Quiet and the way by it is free; where Panel is a Widget, Wing is not Quiet, its way is none and brings no condition of Label.
    [Theory]
    [InlineData("P is Quiet", "A is Cached", "{origin step} is Edging<Label{step}>")]
    [InlineData("P is Quiet, A is Cached", "F is Shown", "{_} is Edging<Label{static}>")]
    public void AnHeirWaitsForTheConformanceThatItDenies(string first, string second, string edge)
    {
        var head = "contract Cached\n    associate Entry\nstruct Label {origin a}\n    Self is Cached\n    associate Cached.Entry is ref{static}/ref{a}/i32\ncontract Drawable\ncontract First: Drawable\ncontract Second: Drawable\n" +
            "struct Canvas<X is Drawable>\ncontract Shown\n    associate Shows\ncontract Marked<Q>\ncontract Quiet\n    associate Sign is not Marked<Self>\ncontract Edged<W>\ncontract Widget\n    associate Inner\n    associate Edge{origin step} is Edged<Self>\n" +
            $"struct Row<P, A, F>\n    Self is First when {first}\n    Self is Second when {second}\n" + "struct Need<T>\n    Self is First when T is Shown\nstruct Edging<L>\n    Self is Edged<Base>\n    Self is Edged<Panel> when L is Cached\nstruct Tag<T>\n    Self is Marked<Wing> when T is Widget\n";
        string[] declared =
        [
            "struct Frame {origin a}\n    Self is Shown\n    associate Shown.Shows is Option<Canvas<Row<Wing, Label{a}, Frame{static}>>>\n",
            "open struct Base\n    Self is Widget\n    associate Widget.Inner is Option<Canvas<Need<Frame{static}>>>\n    associate Widget.Edge" + edge + "\n",
            "struct Panel: Base\n",
            "open struct Calm\n    Self is Quiet\n    associate Quiet.Sign is Tag<Panel>\n",
            "struct Wing: Calm\n",
        ];
        for (var i = 0; i < declared.Length; i++)
        {
            var source = head + string.Concat(declared[i..]) + string.Concat(declared[..i]) + "func show<X is Shown>(x: Option<X>) -> i32\n    return 1\nfunc by(f: Option<Frame>) -> i32 => show(f@move)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{first}, {i} first", source, string.Empty, null);
        }
    }

    // SPEC 8.6.1, 8.6.3, 8.9.2 (`q1754/exc/p`): a conformance that is proven by what its own column gives is a way for the others while the columns are read, as it is after them: Label is Named by `a outlives static`, which
    // Mark's evidence asks and its `name` states. So Label{static} frees Mark{a}'s way, and Sheet publishes nothing: a use of it owes no relation of `q`, and its own `text` has none to rest on; and where Label{a} is the only
    // way, Sheet publishes its condition: the use owes `q outlives static` (`taken-pass-i`: else a borrow of a dead local is handed on as static).
    [Theory]
    [InlineData("Label{static}, Mark{a}", "Named", "", false)]
    [InlineData("Cover, Mark{a}", "Titled", "contract Titled\n    associate Title is Named\nstruct Cover\n    Self is Titled\n    associate Titled.Title is Label{static}\n", false)]
    [InlineData("Tag{static}, Mark{a}", "Named", "struct Tag {origin a}: Label{a}\n    public init(y: ref{a}/i32): base(y) => ()\n", false)]
    [InlineData("Label{a}, i32", "Named", "", true)]
    [InlineData("Tag{a}, i32", "Named", "struct Tag {origin a}: Label{a}\n    public init(y: ref{a}/i32): base(y) => ()\n", true)]
    [InlineData("Flag<Label{static}>, Mark{a}", "Copy", "struct Flag<T>\n    Self is Copy when T is Named\n    public let n: i32\n", false)]
    [InlineData("Flag<Label{a}>, i32", "Copy", "struct Flag<T>\n    Self is Copy when T is Named\n    public let n: i32\n", true)]
    public void AConformanceProvenByItsOwnColumnIsAWayWhileTheColumnsAreRead(string pair, string contract, string declarations, bool owed)
    {
        string[] declared =
        [
            "contract Kept\n    associate Of\nstruct Mark {origin a}\n    Self is Kept\n    associate Kept.Of is Option<ref{static}/ref{a}/i32>\nstruct Case<X is Kept>\ncontract Named\n    associate Key\n    func name(self: ref/Self) -> ref{static}/i32\n",
            "open struct Label {origin a}\n    Self is Named\n    associate Named.Key is Case<Mark{a}>\n    public let y: ref{a}/i32\n    public init(y: ref{a}/i32) => self.y = y\n    public func name(self: ref/Self) -> ref{static}/i32\n        a outlives static\n        return self.y\n",
            declarations + $"contract Shown\ncontract First: Shown\ncontract Second: Shown\nstruct Pair<T, U>\n    Self is First when T is {contract}\n    Self is Second when U is Kept\nstruct Frame<X is Shown>\n",
            "contract Page\n    associate Body\n    func text(self: ref/Self) -> ref{static}/i32\nfunc use<T is Page>(t: ref/T) -> i32\n    return 1\nfunc go(x: ref/i32) -> i32\n    let t = Sheet.init(x)\n    return use(t@ref)\n",
        ];
        var sheet = $"struct Sheet {{origin a}}\n    Self is Page\n    associate Page.Body is Frame<Pair<{pair}>>\n    public let y: ref{{a}}/i32\n    public init(y: ref{{a}}/i32) => self.y = y\n    public func text(self: ref/Self) -> ref{{static}}/i32";
        foreach (var order in new[] { declared, declared.Reverse() })
        {
            var source = string.Concat(order) + sheet;
            OriginRelationDiagnosticTest.AssertRecords(pair, source + " => $abort(\"none\")\n", owed ? "UnprovenOriginRelation_Kd use(t@ref)" : string.Empty, null);
            OriginRelationDiagnosticTest.AssertRecords(pair, source + "\n        a outlives static\n        return self.y\n", owed ? "UnprovenOriginRelation_Kd use(t@ref)" : "IncompatibleContractImplementation_Kd Self is Page", null);
        }
    }

    // SPEC 8.3.3, 8.6.1 (PLAN G3186; `rp-g3186/rv5/pd{f,r}-*`): the same where one of the two is a premise-free conformance whose argument is the signature: a use of it owes the relation, not the declarations.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConformanceOverASignatureOwesWhatItsInputWaitsFor(bool proven)
    {
        const string Signature = "((Page<Table<Name{@}, Loop{@}>>) -> Option<Hold<Name{@}>>)";
        var loop = $"struct Loop {{origin p}}\n    Self is Keyed\n    associate Keyed.Key is Option<Need<Price{{p}}, {Signature.Replace("@", "p")}>>\n";
        var price = $"struct Price {{origin n}}\n    Self is Tag<{Signature.Replace("@", "n")}>\n    public let head: ref{{n}}/i32\n";
        var use = $"func go {{origin q}} (x: ref{{q}}/i32, t: ref/Price{{q}}) -> i32\n{(proven ? "    q outlives static\n" : string.Empty)}    let f: Option<{Signature.Replace("@", "q")}> = .None\n    return width(t, f@move)\n";
        foreach (var declared in new[] { loop + price, price + loop })
        {
            OriginRelationDiagnosticTest.AssertRecords(declared, TwoWays() + "contract Tag<X>\nstruct Need<P is Tag<X>, X>\n    public let p: Option<P>\nfunc width<T is Tag<X>, X>(t: ref/T, x: Option<X>) -> i32\n    return 0\n" + declared + use, proven ? string.Empty : "UnprovenOriginRelation_Kd width(t, f@move)", null);
        }
    }

    // SPEC 8.6.1 (PLAN G3402; `rp-g3186/ask/line{o,p}-*`): the same where the premise has one way, by which any use would take the relation: Price publishes `n outlives static`, which title takes by its
    // own clause or by its result, so a use that calls size alone owes it, as `Im<I>`'s does. A use then owes nothing for u, which title does not take: the conformance publishes the
    // relation taken, and not what proves it (O-1219 (A)).
    [Theory]
    [InlineData("static}/i32\n        n outlives static\n        return self.head")]
    [InlineData("n}/i32 => self.head")]
    public void AConformanceOwesWhatItTakesFromAPremiseOfOneWay(string title)
    {
        var source = "contract Keyed\n    associate Key\nstruct Name {origin p}\n    Self is Keyed\n    associate Keyed.Key is ref{static}/ref{p}/i32\nstruct Line<A, B>\n    Self is Keyed when A is Keyed, B is Keyed\n    associate Keyed.Key is i32\n" +
            "contract Column<D>\n    func size(self: ref/Self) -> i32\n    func title(self: ref/Self) -> ref{static}/i32\n        D is Keyed\nstruct Price {origin n, origin u}\n    Self is Column<Line<Name{n}, Name{u}>>\n    public let head: ref{n}/i32\n    public let unit: ref{u}/i32\n" +
            $"    public func size(self: ref/Self) -> i32 => 8\n    public func title(self: ref/Self) -> ref{{" + title + "\nfunc width<T is Column<D>, D>(column: ref/T, line: Option<D>) -> i32\n    return column.size()\n";
        foreach (var given in new[] { "    a outlives static\n", string.Empty, "    b outlives static\n" })
        {
            var use = $"func go {{origin a, origin b}} (p: ref/Price{{n: a, u: b}}, l: Option<Line<Name{{a}}, Name{{b}}>>) -> i32\n{given}    return width(p, l@move)\n";
            OriginRelationDiagnosticTest.AssertRecords(title + given, source + use, given.Contains(" a ") ? string.Empty : "UnprovenOriginRelation_Kd width(p, l@move)", null);
        }
    }

    // SPEC 8.6.1, 8.9.2, 15.3.5, 15.3.6 (PLAN G3186; `rp-g3186/rv2/{f-un2,d-mr-two0,o-cir-two-0,d-sh-two0}-*`): the conformance publishes the relation that read takes, `a outlives static`, and not what
    // proves it: two available ways that each need a relation of their own, one premise's evidence with a meet on its right and that of two more, a circle through the Type's own
    // conformance, a second proof; or a premise's evidence with what a binding publishes (`p/tk-cme-*`), which is owed too. A use that proves the relation owes nothing more, and one that proves another alone is refused.
    [Theory]
    [InlineData("Table<I, Name{a}, Name{b}>", "    Self is ByRow<i32> when L is Keyed\n    Self is ByRank<i32> when K is Keyed\n", "i32")]
    [InlineData("Table<I, Cell<ref{a}/i32>{b and c}, i32>; Table<I, Name{b}, i32>; Table<I, Name{c}, i32>", "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "i32")]
    [InlineData("Table<I, Name{a}, i32>", "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "Option<Held<Im<i32>{a}, Table<i32, Name{a}, i32>>>")]
    [InlineData("Table<I, Name{a}, i32>; Table<I, Cell<ref{a}/i32>{b}, i32>; Table<I, Name{b}, i32>", "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "i32")]
    [InlineData("Table<I, Cell<ref{a}/i32>{b}, i32>", "    Self is ByRow<I>\n    Self is ByRank<i32> when K is Keyed\n", "i32", "Kept<Name{b}>")]
    public void AConformanceOwesTheRelationTakenAndNotWhatProvesIt(string premises, string paths, string other, string key = "i32")
    {
        var origins = "abc".Where(x => Regex.IsMatch(premises, $@"\b{x}\b")).ToArray();
        var tables = premises.Split("; ");
        string Each(string between, Func<int, string> each) => string.Join(between, Enumerable.Range(0, tables.Length).Select(each));
        string Of(string between, Func<char, string> each) => string.Join(between, origins.Select(each));
        static string Borrow(object origin) => $"ref{{{origin}}}/i32";
        var source = $"contract Keyed\n    associate Key\n    associate Other\nstruct Name {{origin a}}\n    Self is Keyed\n    associate Keyed.Key is Option<ref{{static}}/ref{{a}}/i32>\n    associate Keyed.Other is {other}\n    public let text: ref{{a}}/i32\n" +
            "struct Cell<A> {origin b}\n    Self is Keyed\n    associate Keyed.Key is Option<ref{b}/A>\n    associate Keyed.Other is i32\n    public let x: Option<A>\n    public let y: ref{b}/i32\ncontract Lister<T>\ncontract ByRow<T>: Lister<T>\ncontract ByRank<T>: Lister<T>\n" +
            $"struct Table<I, K, L>\n{paths}    public let i: Option<I>\n    public let k: Option<K>\n    public let l: Option<L>\n{(other == "i32" ? string.Empty : "struct Held<T is Reads<D>, D>\n    public let t: Option<T>\n    public let d: Option<D>\n")}" +
            $"struct Kept<K is Keyed>\n    public let k: Option<K>\ncontract Reads<{Each(", ", static i => $"D{i}")}>\n    associate Key\n    func read(self: ref/Self)\n{Each(string.Empty, static i => $"        D{i} is Lister<i32>\n")}struct Im<I> {{{Of(", ", static x => $"origin {x}")}}}\n    Self is Reads<{Each(", ", i => tables[i])}>\n    associate Reads<{Each(", ", i => tables[i])}>.Key is {key}\n" +
            $"{Of(string.Empty, static x => $"    public let f{x}: {Borrow(x)}\n")}    public let k: Option<I>\n    public init({Of(", ", static x => $"v{x}: {Borrow(x)}")}, k: Option<I>)\n{Of(string.Empty, static x => $"        self.f{x} = v{x}\n")}        self.k = k@move\n" +
            $"    public func read(self: ref/Self)\n        a outlives static\n        ()\nfunc uses<T is Reads<{Each(", ", static i => $"D{i}")}>, {Each(", ", static i => $"D{i}")}>(t: ref/T, {Each(", ", static i => $"d{i}: Option<D{i}>")}) -> i32\n    return 0\n";
        var (at, use) = (premises.Replace("<I,", "<i32,").Split("; "), $"uses(i@ref, {Each(", ", static i => $"d{i}@move")})");
        const string Another = "    b outlives static\n";
        var bound = key == "i32" ? string.Empty : Another;
        var proof = "    a outlives static\n" + bound;
        foreach (var given in new[] { proof, string.Empty, Another })
        {
            if (origins.Length != 1 || given != Another)
            {
                var body = $"func go({Of(", ", static x => $"{x}: ref/i32")}) -> i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init({Of(", ", static x => $"{x}")}, k)\n{Each(string.Empty, i => $"    let d{i}: Option<{at[i]}> = .None\n")}    return {use}\n";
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
            var source = Listed(paths) + "contract Reads<D, E>\n    func read(self: ref/Self)\n        D is Lister<i32>\n        E is Lister<i32>\nstruct Im<I> {origin a, origin b}\n    Self is Reads<Table<I, Name{a}>, Table<I, Name{b}>>\n" +
                "    public let y: ref{a}/i32\n    public let z: ref{b}/i32\n    public let k: Option<I>\n    public init(y: ref{a}/i32, z: ref{b}/i32, k: Option<I>)\n        self.y = y\n        self.z = z\n        self.k = k@move\n" +
                $"    public func read(self: ref/Self)\n{string.Concat(clauses.Split("; ").Select(static x => $"        {x}\n"))}        ()\nfunc uses<T is Reads<D, E>, D, E>(t: ref/T, d: Option<D>, e: Option<E>) -> i32\n    return 0\n";
            foreach (var (q, r) in new[] { (true, true), (true, false), (false, true) })
            {
                var given = (q ? "    x outlives static\n" : string.Empty) + (r ? "    y outlives static\n" : string.Empty);
                var use = $"func go(x: ref/i32, y: ref/i32) -> i32\n{given}    let k: Option<i32> = .None\n    let i = Im.init(x, y, k)\n    let d: Option<Table<i32, Name{{x}}>> = .None\n    let e: Option<Table<i32, Name{{y}}>> = .None\n    return uses(i@ref, d@move, e@move)\n";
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
            "contract Kz\n    associate Wz\n", "struct Nm {origin a}\n    Self is Kz\n    associate Kz.Wz is Option<ref{static}/ref{a}/i32>\n    public let u: ref{a}/i32\n",
            "struct Pz<X is Kz>\n    public let x: Option<X>\n", "contract C\n    associate El\n    func get(self: ref/Self) -> ref{static}/i32\n",
            "open struct B {origin a}\n    Self is C\n    associate C.El is Pz<Nm{a}>\n    public let r: ref{a}/i32\n    public func get(self: ref/Self) -> ref{static}/i32\n        a outlives static\n        return self.r\n",
            "open struct D {origin a}: B{a}\n", "struct D2 {origin a}: D{a}\n", "contract W<X is C>\n", $"struct Q {{origin a}}\n    Self is W<{heir}{{a}}>\n    public let r: ref{{a}}/i32\n",
            "struct Page<X is C>\n    public let x: Option<X>\n", $"struct Box {{origin a}}\n    public let p: Option<Page<{heir}{{a}}>>\n", "func read {origin p} (h: Option<Box{p}>, y: ref{p}/i32) -> ref{static}/i32 => y\n",
            "func us<T is W<X>, X>(t: ref/T, e: Option<X>) -> i32\n    return 0\n",
        ];
        foreach (var given in new[] { "    x outlives static\n", string.Empty })
        {
            var uses = $"func go(t: ref/Q{{x}}, x: ref/i32) -> i32\n{given}    let e: Option<{heir}{{x}}> = .None\n    return us(t, e@move)\nfunc page(x: ref/i32) -> ref{{static}}/i32\n{given}    return read(.None, x)\n";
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
            var inputs = $"self: ref/Self, y: Wk<P<ref{{{inner}}}/i32>{{{outer}}}>, d: ref{{q}}/i32, e: ref{{x}}/i32";
            var source = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct P<X> {origin z}\n    Self is K\n    public let v: Option<X>\n    public let y: ref{z}/i32\n    public func mk(self: ref/Self) -> Option<ref{z}/X> => .None\n" +
                $"struct Wk<T is K>\n    public let v: Option<T>\ncontract Sh<W>\n    func sh {{origin q, origin x}} ({inputs}) -> ref{{x}}/i32\nopen struct B<V>\n    Self is Sh<V>\n    public func sh {{origin q, origin x}} ({inputs}) -> ref{{q}}/i32 => d\n{heir}";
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
        foreach (var given in new[] { "    x outlives static\n", string.Empty })
        {
            var source = "contract Kl\n    associate X\nstruct Ph<s/T>\n    Self is Kl\n    associate Kl.X is Option<ref{static}/(s/T)>\n    public let v: Option<s/T>\nstruct Zp<X is Kl>\n    public let x: Option<X>\n" +
                "contract Cz\n    associate G\n    func gz(self: ref/Self) -> Self.G\nstruct Sc<V>\n    Self is Cz\n    associate Cz.G is Option<Zp<Ph<V>>>\n    public let v: Option<V>\n    public init() => self.v = .None\n    public func gz(self: ref/Self) -> Self.(Cz).G => $abort(\"none\")\n" +
                $"func tz<T is Cz>(t: ref/T) -> T.(Cz).G\n    return t.gz()\nfunc cp {{origin m}} (o: Option<Zp<Ph<{layer}{{m}}/i32>>>, x: ref{{m}}/i32) -> ref{{static}}/i32 => x\n" +
                $"func go(x: ref/i32) -> ref{{static}}/i32\n{given}    let s = Sc<{layer}{{x}}/i32>.init()\n    return cp(tz(s@ref), x)\n";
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
            "struct X {origin s, origin t}\n    Self is Ke<B{t}>\n    associate Ke<B{t}>.W is i32\n    Self is Ke<D{t}>\n    associate Ke<D{t}>.W is Option<ref{static}/ref{s}/i32>\n    public let x: Option<ref{s}/i32>\n    public let y: Option<ref{t}/i32>\n",
            "struct Z {origin s, origin t}\n    Self is Ke<D{t}>\n    associate Ke<D{t}>.W is Option<ref{static}/ref{t}/i32>\n    public let x: Option<ref{s}/i32>\n    public let y: Option<ref{t}/i32>\n",
            "contract C\n    associate El{origin step} is Ke<Self>\n", "contract C2: C\n",
            "open struct B {origin t}\n    Self is C\n    associate C.El{origin step} is X{s: step, t: t}\n    public let b: Option<ref{t}/i32>\n",
            "struct D {origin a}: B{a}\n    Self is C2\n    associate C.El{origin step} is Z{s: step, t: a}\n    public let p: ref{a}/i32\n",
            "contract W<X is C>\n", "struct Q {origin a}\n    Self is W<D{a}>\n    public let r: ref{a}/i32\n", "func us<T is W<X>, X>(t: ref/T, e: Option<X>) -> i32\n    return 0\n",
        ];
        foreach (var given in new[] { "    q outlives static\n", string.Empty })
        {
            var use = $"func go {{origin q}} (t: ref/Q{{q}}, x: ref{{q}}/i32) -> i32\n{given}    let e: Option<D{{q}}> = .None\n    return us(t, e@move)\n";
            foreach (var source in new[] { string.Concat(declarations) + use, use + string.Concat(declarations.Reverse()) })
            {
                OriginRelationDiagnosticTest.AssertRecords(given, source, given.Length != 0 ? string.Empty : "UnprovenOriginRelation_Kd us(t, e@move)", null);
            }
        }
    }

    // SPEC 8.6.1, 8.8.2, 15.6.4 (PLAN G3188; `rp-g3186/rv/p/aw-wh-b`, 91 for 7 where nothing owes it): Q is W by an Op<B{a}> that is M when that B is C, which needs `a outlives static`. The column of
    // `Q is W` is read while `B is C` waits for its verification and holds nothing of that way, so a use owes by the clauses of the reference too.
    [Fact]
    public void AUseOwesByTheClausesOfItsReferenceWhereTheColumnWaited()
    {
        foreach (var (premise, records) in new[] { (string.Empty, "UnprovenOriginRelation_Kd: return uw(t@ref)"), ("    x outlives static\n", string.Empty) })
        {
            var source =
                "contract Kz\n    associate Wz\nstruct Nm {origin a}\n    Self is Kz\n    associate Kz.Wz is Option<ref{static}/ref{a}/i32>\n" +
                "    public let u: ref{a}/i32\nstruct Pz<X is Kz>\n    public let x: Option<X>\ncontract C\n    associate El\n" +
                "    func get(self: ref/Self) -> ref{static}/i32\nstruct B {origin a}\n    Self is C\n    associate C.El is Pz<Nm{a}>\n    public let r: ref{a}/i32\n" +
                "    public init(r: ref{a}/i32) => self.r = r\n    public func get(self: ref/Self) -> ref{static}/i32\n        a outlives static\n" +
                "        return self.r\ncontract M\nstruct Op<T>\n    Self is M when T is C\n    public let t: T\n    public init(t: T) => self.t = t@move\n" +
                "contract W\n    associate E is M\nstruct Q {origin a}\n    Self is W\n    associate W.E is Op<B{a}>\n    public let r: ref{a}/i32\n" +
                "    public init(r: ref{a}/i32) => self.r = r\nfunc uw<T is W>(t: ref/T) -> i32\n    return 1\nfunc go(x: ref/i32) -> i32\n" +
                premise + "    let t = Q.init(x)\n    return uw(t@ref)\npublic func main() => ()\n";
            CompilationTestHelper.AssertRecordsAtLines($"when {premise}", source, records);
        }
    }

    // SPEC 8.6.1, 15.6.4, 15.8.2 (PLAN G3188; `rp-g3188/p/own3g`, 0 for 41 with three levels): He<F2<..>> is Go by what F2's Item needs, He<F1<..>>'s own Go, and so on to St's, which needs `a outlives b`.
    // F0 to F2 are equally tall, so the walk of what the use owes meets Hi's conformance again at a Type as tall as before.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void AUseOwesWhatAConformanceNeedsHoweverDeepItRestsOnItself(int levels)
    {
        static string Held(int level) => level == 0 ? "Hi<S, A, Q>" : $"Hi<He<F{level - 1}<S, A, Q>, A, Q>, A, Q>";
        var program =
            "contract Go<A, Q>\n    associate W\n    func go(self: ref/Self, x: A, s: uniq/Q, w: Option<Self.W>)\nfunc run<T is Go<A, Q>, A, Q>(t: ref/T, x: A, s: uniq/Q)\n" +
            "    t.go(x@move, s, .None)\nstruct St {origin p, origin q}\n    Self is Go<ref{p}/i32, ref{q}/i32>\n    associate W is ref{q}/ref{p}/i32\n" +
            "    public let a: ref{p}/i32\n    public let b: ref{q}/i32\n    public init(a: ref{p}/i32, b: ref{q}/i32)\n        self.a = a\n        self.b = b\n" +
            "    public func go(self: ref/Self, x: ref{p}/i32, s: uniq/ref{q}/i32, w: Option<ref{q}/ref{p}/i32>) => s@follow = x\ncontract Has\n    associate Item\n" +
            "    func item(self: ref/Self) -> ref/Self.Item\ncontract PA\ncontract PB: PA\n    associate In\n    func inn(self: ref/Self) -> ref/Self.In\ncontract Pe<A, Q>: PA\n" +
            "    associate In is Go<A, Q>\n    func inn(self: ref/Self) -> ref/Self.In\nstruct He<T is Has, A, Q>\n    public let t: T\n" +
            "    public init(t: T, x: ref/A, q: ref/Q) => self.t = t@move\n    Self is Go<A, Q> when T.Item is Pe<A, Q>\n        associate W is ()\n" +
            "        public func go(self: ref/Self, x: A, s: uniq/Q, w: Option<()>) => self.t.item().inn().go(x@move, s, .None)\nstruct Hi<U, A, Q>\n    Self is PA\n" +
            "    public let u: U\n    public init(u: U, x: ref/A, q: ref/Q) => self.u = u@move\n    Self is Pe<A, Q> when U is Go<A, Q>\n        associate In is U\n" +
            "        public func inn(self: ref/Self) -> ref/U => self.u@ref\n" +
            string.Concat(Enumerable.Range(0, levels).Select(i => $"struct F{i}<S, A, Q>\n    Self is Has\n    associate Has.Item is {Held(i)}\n    public let h: {Held(i)}\n" +
                $"    public init(h: {Held(i)}) => self.h = h@move\n    public func item(self: ref/Self) -> ref/{Held(i)} => self.h@ref\n"));
        foreach (var (premise, records) in new[] { (string.Empty, "UnprovenOriginRelation_Kd: run(h, x, y@uniq)"), ("    a outlives b\n", string.Empty) })
        {
            var use = $"func k {{origin a, origin b}} (x: ref{{a}}/i32, o: ref{{b}}/i32, h: ref/(He<F{levels - 1}<St{{p: a, q: b}}, ref{{a}}/i32, ref{{b}}/i32>, ref{{a}}/i32, ref{{b}}/i32>)) -> ref{{b}}/i32\n" +
                $"{premise}    var y: ref{{b}}/i32 = o\n    run(h, x, y@uniq)\n    return y\npublic func main() => ()\n";
            CompilationTestHelper.AssertRecordsAtLines($"{levels} {premise}", program + use, records);
        }
    }

    // SPEC 8.9.2 (PLAN G3188; `joint3/dev2/b9/read/p/way1`): what a use supplies is read by itself, so its walk makes no way of what the use owes one that rests on itself. Op<Sm> is PA by CA, whose condition
    // is a clause of the Type and needs nothing, and by CB, which needs `p outlives q`: PA is owed by neither, CB by the second alone.
    [Theory]
    [InlineData("PA", "")]
    [InlineData("CB", "UnprovenOriginRelation_Kd: return use(s)")]
    public void ASupplyTakesNoWayFromWhatAUseOwes(string asked, string records)
    {
        var source =
            "contract Has\n    associate Item\ncontract Maker\n    associate Made\n    func mk(self: ref/Self) -> Self.Made\ncontract PA\ncontract CA: PA\n" +
            "contract CB: PA\nstruct Op<T is Has>\n    T.Item is PA\n    Self is CA when T.Item is PA\n    Self is CB when T is Maker\n" +
            "    public let v: Option<T>\n    public init() => self.v = .None\nstruct Pl\n    Self is PA\n    public init() => ()\nstruct Fi\n    Self is Has\n" +
            "    associate Has.Item is Pl\nstruct Sm {origin a, origin b}\n    Self is Has\n    associate Has.Item is Op<Fi>\n    Self is Maker\n" +
            "    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n" +
            "    public func mk(self: ref/Self) -> Option<ref{b}/ref{a}/i32> => .None\nfunc use<T is " + asked + ">(t: ref/T) -> i32\n" +
            "    return 0\nfunc paths(p: ref/i32, q: ref/i32, s: ref/Op<Sm{a: p, b: q}>) -> i32\n    return use(s)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(asked, source, records);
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
                $"struct Im<I> {{origin p}}\n    Self is Reads<Table<I, Name{{p}}{Each(members, static _ => ", I")}>>\n    public let y: ref{{p}}/i32\n    public let k: Option<I>\n" +
                Each(requirements, static i => $"    public func read{i}(self: ref/Self)\n        p outlives static\n        ()\n") +
                $"func show<I> {{origin p}} (h: Option<Page<Table<I, Name{{p}}{Each(members, static _ => ", I")}>>>, y: ref{{p}}/i32) -> i32 => 0\n";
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
                $"struct Im<I> {{{Each(premises, ", ", static i => $"origin p{i}")}}}\n    Self is Reads<{Each(premises, ", ", static i => $"Table<I, Name{{p{i}}}>")}>\n{Each(premises, string.Empty, static i => $"    public let f{i}: ref{{p{i}}}/i32\n")}    public let k: Option<I>\n" +
                Each(requirements, string.Empty, r => $"    public func read{r}(self: ref/Self)\n{Each(premises, string.Empty, static i => $"        p{i} outlives static\n")}        ()\n");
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
            "struct X\n    Self is Ke<B>\n    associate Ke<B>.W is i32\n    public func mk(q: ref/B) -> ref{static}/i32 => $abort(\"none\")\n",
            $"open struct B\n{inherited}    public init() => ()\n",
            "struct Z {origin s}\n    Self is Ke<D{s}>\n    associate Ke<D{s}>.W is i32\n    s outlives static\n    public let z: Option<ref{s}/i32>\n    public func mk(q: ref/D{s}) -> ref{s}/i32 => q.p\n",
            "struct D {origin a} : B\n    Self is C2\n    associate C.El is Z{a}\n    public let p: ref{a}/i32\n    public init(p: ref{a}/i32) : base() => self.p = p\n",
        ];
        foreach (var order in new int[][] { [0, 1, 2, 3], [3, 2, 1, 0], [2, 0, 3, 1] })
        {
            foreach (var given in new[] { string.Empty, "    x outlives static\n" })
            {
                var source = "contract Ke<Q>\n    associate W\n    func mk(q: ref/Q) -> ref{static}/i32\ncontract C\n    associate El is Ke<Self>\ncontract C2: C\n" + string.Concat(order.Select(x => types[x])) +
                    $"func us<T is C>(t: ref/T) -> ref{{static}}/i32\n    return T.El.mk(t)\nfunc go(x: ref/i32) -> ref{{static}}/i32\n{given}    let d = D.init(x)\n    return us(d@ref)\n";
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
            var use = $"func us<D is Ch<i32, i32>>(d: ref/D) -> i32\n    return 0\nfunc go(d: ref/{type}) -> i32\n";
            OriginRelationDiagnosticTest.AssertRecords(parents, source + $"struct Hc<D is Ch<i32, i32>>\n    public let d: Option<D>\nfunc conv {{origin q}} (h: Option<Hc<{type}{{q}}>>, x: ref{{q}}/i32) -> ref{{static}}/i32 => x\n", string.Empty, null);
            OriginRelationDiagnosticTest.AssertRecords(parents, source + use + "    return us(d)\n", "UnprovenOriginRelation_Kd us(d)", null);
            OriginRelationDiagnosticTest.AssertRecords(parents, source + use + "    d.a outlives static\n    return us(d)\n", string.Empty, null);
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
            var source = "contract Mx\n    associate W\nstruct S {origin a}\n    Self is Mx\n    associate Mx.W is Option<ref{static}/ref{a}/i32>\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n" +
                $"contract P<U>\ncontract A<U>: P<U>\ncontract B<U>: P<U>\nstruct D<T, K, X, Y>\n{clauses}    public let k: K\n    public init(k: K) => self.k = k@move\n" +
                $"func us<V is P<i32>>(d: ref/V) -> i32\n    return 1\nfunc go() -> i32\n    let n: i32 = 5\n    let d = D<{argument}, S, i32, i32>.init(S.init(n@ref))\n    return us(d@ref)\n";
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
        var source = "contract Mx\n    associate W\nstruct S {origin a}\n    Self is Mx\n    associate Mx.W is Option<ref{static}/ref{a}/i32>\n    public let r: ref{a}/i32\n" +
            $"contract Kq<X>\ncontract Ka<X>: Kq<X>\ncontract Kb<X>: Kq<X>\n{contracts}contract Ch<X, Z>: {parents}\nstruct Et<Y, X, Z>\n    Self is Ka<X>\n    Self is Kb<Z> when Y is Mx\n    public let y: Option<Y>\n" +
            $"open struct Bs<X, Z> {{origin a}}\n    Self is Ch<X, Z>\n    associate {bound}<X>.E is Et<S{{a}}, X, Z>\n    associate {bound}<Z>.E is Et<S{{a}}, X, Z>\n    public let r: ref{{a}}/i32\n    public init(r: ref{{a}}/i32) => self.r = r\n" +
            "func us<D is Pr<i32>>(d: ref/D) -> i32\n    return 0\nfunc go(d: ref/Bs<i32, i32>) -> i32 => us(d)\n";
        OriginRelationDiagnosticTest.AssertRecords(parents + bound, source, string.Empty, null);
    }

    // SPEC 8.2.3, 8.8.2 (PLAN G4012): that a body makes two Types one is an agreement by which a whole clause of a use holds in that body, whichever use left it. It selects no path, though a clause of the same call needs the
    // same agreement, and no way of an `or`. Fail-before: "the same call" was accepted, since a path's condition read the relations that the call's own clause had left.
    [Theory]
    [InlineData("one Type", "let w = Work.init(a, a)\nlet n = run(w@ref)", "")]
    [InlineData("two Types", "let w = Work.init(a, b)\nlet n = run(w@ref)", "UnprovenConstraint_Kd: let n = run(w@ref)")]
    [InlineData("two Types that a call before makes one", "same(a, b)\nlet w = Work.init(a, b)\nlet n = run(w@ref)", "UnprovenConstraint_Kd: let n = run(w@ref)")]
    [InlineData("two Types that the same call makes one", "let w = Work.init(a, b)\nlet n = both(a, b, w@ref)", "UnprovenConstraint_Kd: let n = both(a, b, w@ref)")]
    [InlineData("two Types that a Type before makes one", "let p = Same.init(a, b)\nlet w = Work.init(a, b)\nlet n = run(w@ref)", "UnprovenConstraint_Kd: let n = run(w@ref)")]
    [InlineData("two Types that a Type before makes one, asked by a Type", "let p = Same.init(a, b)\nlet h = Hold.init(Work.init(a, b))\nlet n = h.k.go()", "UnprovenConstraint_Kd: let h = Hold.init(Work.init(a, b))")]
    [InlineData("a way of an `or`, after such a Type", "let p = Same.init(a, b)\nlet n = either(a, b)", "UnprovenConstraint_Kd: let n = either(a, b)")]
    [InlineData("a way of an `or`", "let n = either(a, b)", "UnprovenConstraint_Kd: let n = either(a, b)")]
    public void TheAgreementOfABodySelectsNoPathAndNoWay(string form, string body, string record)
    {
        const string Types = "contract Job\n    func go(self: ref/Self) -> i32\nstruct Same<T is U, U>\n    public let a: T\n    public let b: U\n    public init(a: T, b: U)\n        self.a = a@move\n        self.b = b@move\n" +
            "struct Work<T, U>\n    Self is Job when T is U\n        public func go(self: ref/Self) -> i32 => 7\n    public let a: T\n    public let b: U\n    public init(a: T, b: U)\n        self.a = a@move\n        self.b = b@move\n" +
            "struct Hold<K is Job>\n    public let k: K\n    public init(k: K) => self.k = k@move\n" +
            "func run<J is Job>(j: ref/J) -> i32\n    return j.go()\nfunc both<T is U, U, J is Job>(a: T, b: U, j: ref/J) -> i32\n    return j.go()\n" +
            "func either<T is U or Job, U>(a: T, b: U) -> i32\n    return 8\nfunc same<T is U, U>(a: T, b: U)\n    ()\n";
        var program = $"{Types}public func main()\n    let own: Array<i32> = [343, 7]\n    var a = own[0]@ref\n    var b = own[1]@ref\n    {body.Replace("\n", "\n    ", StringComparison.Ordinal)}\n    Console.writeLine(\"\\(n)\")\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, record);
    }

    private static string TwoParents(string parents, bool free)
        => "contract Mx\n    associate W\nstruct S {origin a}\n    Self is Mx\n    associate Mx.W is Option<ref{static}/ref{a}/i32>\n    public let r: ref{a}/i32\n" +
            $"contract Kq<X>\ncontract Ka<X>: Kq<X>\ncontract Kb<X>: Kq<X>\ncontract Pr<X>\n    associate E is Kq<X>\ncontract Ch<X, Z>: {parents}\n" +
            $"struct Et<Y, X, Z>\n    Self is Ka<X>{(free ? string.Empty : " when Y is Mx")}\n    Self is Kb<Z> when Y is Mx\n    public let y: Option<Y>\nopen struct Bs<X, Z> {{origin a}}\n    Self is Ch<X, Z>\n" +
            "    associate Pr<X>.E is Et<S{a}, X, Z>\n    associate Pr<Z>.E is Et<S{a}, X, Z>\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\n" +
            "struct Hr {origin a}: Bs<i32, i32>{a}\n    public init(r: ref{a}/i32): base(r) => ()\nopen struct Hx<X, Z> {origin a}: Bs<X, Z>{a}\n    public init(r: ref{a}/i32): base(r) => ()\n" +
            "struct Hy {origin a}: Hx<i32, i32>{a}\n    public init(r: ref{a}/i32): base(r) => ()\nstruct Hp<D is Pr<i32>>\n    public let d: Option<D>\n";

    private static string Listed(string paths)
        => "contract Keyed\n    associate Key\nstruct Name {origin a}\n    Self is Keyed\n    associate Keyed.Key is Option<ref{static}/ref{a}/i32>\n    public let text: ref{a}/i32\n" +
            $"contract Lister<T>\ncontract ByRow<T>: Lister<T>\ncontract ByRank<T>: Lister<T>\nstruct Table<I, K>\n{paths}    public let i: Option<I>\n    public let k: Option<K>\n" +
            "struct Page<D is Lister<i32>>\n    public let d: Option<D>\n";

    // Table<I, K> is a Lister<i32> in two ways, by the conformance of each argument; a Hold asks for its argument's.
    private static string TwoWays()
        => Listed("    Self is ByRow<i32> when K is Keyed\n    Self is ByRank<i32> when I is Keyed\n") + "struct Hold<K is Keyed>\n    public let x: Option<K>\n";

    // A use of the heir D's Kid owes `x outlives static`: refused over h, accepted over static.
    private static void AssertOwedAtTheHeir(string form, string declarations)
    {
        foreach (var at in new[] { string.Empty, "{static}" })
        {
            var source = declarations + $"func take<T is Kid>(t: ref/T) -> i32\n    return 0\nfunc outer(s: ref/D{at}) -> i32 => take(s)\n";
            OriginRelationDiagnosticTest.AssertRecords($"{form} {at}", source, at.Length == 0 ? "UnprovenOriginRelation_Kd take(s)" : string.Empty, null);
        }
    }
}
