// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Numerics;
using System.Reflection;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>Call retention, the Binding view A5's Loan flow reads for calls (<c>TyCtxt.Retains</c>, design A3 4.3 C1+C8, DECISIONS
/// R4-M51): which outputs of a call may retain which arguments under the premises the callee's body is checked under (SPEC 15.6.4), as
/// rows <c>input kind output</c> (the result, or <c>store j</c>, the storage input j's exclusive, raw or invariant layers let the call
/// write), whether the result is untied, the untied stores and the stores written only in the receiver's referent (<c>referent store
/// j</c>, DECISIONS BU-42).</summary>
public sealed partial class RetentionTest
{
    // A struct B that stores its Type argument, and B^64<i32> and B^65<i32>, whose storage heights are 64 and 65 (DECISIONS BU-12's bound
    // is 64).
    internal const string Box = "struct B<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n";

    internal const string Box64 = "B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<B<" +
        "i32>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>>";

    internal const string Box65 = "B<" + Box64 + ">";

    // G240's forms (the designs' and R4's probes; the rejected spelling MISSING is a Binding failure, its repair valid). Bad's Field;
    // Sx holding Bad through a handle; keep2's result during x beside a Bad input, then v written while the result lives; stash storing
    // x's borrow into slot beside a Bad input, then x written while slot lives; Pick's payload Origin, with a conflict beside its call;
    // Bad beside a Field of height 65; G growing beside a failed Field.
    internal const string Bad = "struct Bad\n    public var m: MISSING\n";

    internal const string Phantom = "struct Ph<T>\n";

    // A Contract whose Type argument can name an Origin, for `X.(K<..>).Y` (PLAN G1985).
    internal const string KeyedY = "contract K<B>\n    associate Y\n";

    // Contracts that supply an identity two steps down (PLAN G1985): `R1<B>` gives `Self.(Q1).N is R0<B>`, `R0<B>` gives `Self.(Q0).W is
    // B`; SL and SM are two abstract chains of four steps.
    internal const string SuppliedTwoDeep = "contract Q0\n    associate W\ncontract Q1\n    associate N is Q0\ncontract R0<B>: Q0\n    Self.(Q0).W is B\n" +
        "contract R1<B>: Q1\n    Self.(Q1).N is R0<B>\ncontract Q2\n    associate Y is Q1\ncontract J0\n    associate V\ncontract J1\n    associate C is J0\n" +
        "contract J2\n    associate C is J1\ncontract J3\n    associate C is J2\ncontract M0\n    associate V\ncontract M1\n    associate C is M0\n" +
        "contract M2\n    associate C is M1\ncontract M3\n    associate C is M2\n";

    internal const string SL = "X.(J3).C.(J2).C.(J1).C.(J0).V";

    internal const string SM = "X.(M3).C.(M2).C.(M1).C.(M0).V";

    // A struct with an i32 Field, one that owns raw storage, and an open one that shows nothing.
    internal const string SharedLayer = "struct Bx\n    public var x: i32\n    public init(x: i32) => self.x = x\n" +
        "struct Ar\n    let h: raw/u8 during self\n    public init() => self.h = null\nopen struct Shape\n";

    // A holder of an exclusive borrow by its Origin argument, for a counted handle's payload (PLAN G2376).
    internal const string Bu = "struct Bu {b}\n    public let e: uniq/i32 during b\n    public init(e: uniq/i32 during b) => self.e = e@move\n";

    // A holder of a borrow by its Origin argument (C-352's C9 rows: a chain of reads through a struct Field).
    internal const string ChainHolder = "struct Hd {s}\n    public var r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n";

    // PLAN G2082's forms: a Box Bx whose payload an rc or arc handle owns, a by-value holder Hd of an rc/Bx, a store of a borrow.
    internal const string RcForms = "struct Bx<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nstruct Hd<T>\n    public let b: rc/Bx<T>\n" +
        "    public init(b: rc/Bx<T>) => self.b = b@move\nfunc store(h: uniq/(ref/i32 during o), v: ref/i32 during o) => h@follow = v@move\n";

    internal const string Handle = Bad + "struct Sx\n    public var x: rc/Bad\nfunc f(s: uniq/Sx, p: raw/i32) => ()\nfunc g(s: uniq/Sx) => f(s, null)\n";

    internal const string Keep2 = Bad + "func keep2(x: ref/i32, b: uniq/Bad) -> ref/i32 during x => x\nfunc g(b: uniq/Bad)\n    var v = 1\n" +
        "    let r = keep2(v@ref, b)\n    v = 2\n    let k = r@follow\n";

    internal const string Stash = Bad + "func stash(slot: uniq/(ref/i32 during a), value: ref/i32 during a, b: uniq/Bad) => slot@follow = value\n" +
        "func g(b: uniq/Bad)\n    var x = 1\n    var y = 2\n    var slot = y@ref\n    stash(slot@uniq, x@ref, b)\n    x = 3\n    let k = slot@follow\n";

    internal const string Pick = "enum Pick {s}\n    First(ref/i32 during MISSING)\n    Second(ref/i32 during s)\n" +
        "    public func choose(self: ref/Self, useFirst: bool) -> i32 => 0\nfunc g(pair: uniq/Pick, useFirst: bool) -> i32\n    var x = 1\n" +
        "    let r = x@ref\n    let n = pair.choose(useFirst)\n    x = 2\n    let k = r@follow\n    return n\n";

    internal const string Tall = Box + Bad + "    public var big: " + Box65 + "\nfunc f(b: uniq/Bad, p: raw/i32) => ()\nfunc g(b: uniq/Bad) => f(b, null)\n";

    internal const string Growing = "struct G<T>\n    public var m: MISSING\n    public var next: raw/G<(T, T)>\nfunc f(g: uniq/G<i32>, p: raw/i32) => ()\n" +
        "func h(g: uniq/G<i32>) => f(g, null)\n";

    // Site 3 of DECISIONS R4-M118: Selection's payload Origin MISSING spells (missing: a Binding failure; source: its repair).
    internal const string Selection = "struct Cell\n    public var value: i32\n    public init(value: i32) => self.value = value\nenum Selection {source}\n" +
        "    Found(ref/Cell during MISSING)\n    Missing\nstruct Pair {left, right}\n    let first: ref/Cell during left\n    let second: ref/Cell during right\n" +
        "    public init(first: ref/Cell during left, second: ref/Cell during right)\n        self.first = first\n        self.second = second\n" +
        "    public func choose(self: ref/Self, useFirst: bool) -> Selection{selection}\n        origin selection.source == self.left and self.right\n" +
        "        if useFirst\n            return .Found(self.first)\n        return .Found(self.second)\nfunc run(useFirst: bool)\n" +
        "    var first = Cell.init(10)\n    var second = Cell.init(20)\n    let pair = Pair.init(first@ref, second@ref)\n    let result = pair.choose(useFirst)\n";

    // R4's i-field forms: D's Field h, whose Type MISSING spells, holds the C a constructor call takes.
    internal const string Fielded = "struct C {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\nstruct D {s}\n" +
        "    public let h: MISSING\n    public init(h: C during s) => self.h = h@move\nfunc f(a: ref/i32) -> ref/i32 during a\n    let l = 5\n" +
        "    let d = D.init(C.init(l@ref))\n    return a\n";

    // X reaches T's B^64 Field through a handle beside a Field whose Type MISSING spells (T's storage height is 65).
    internal const string Beyond = Box + "struct X\n    public var t: Option<rc/T>\n    public var f: MISSING\nstruct T\n    public var x: Option<rc/X>\n" +
        "    public var y: " + Box64 + "\nfunc ft(t: uniq/T, p: raw/i32) => ()\nfunc fx(x: uniq/X, p: raw/i32) => ()\n";

    // HandedItem's caller with a T whose Item holds an exclusive reference.
    private const string HandedItemCaller = "struct W {k, u}\n    origin k outlives u\n    Self is Put<ref/i32 during k>\n    let p: uniq/(ref/i32 during k) during u\n" +
        "    public init(p: uniq/(ref/i32 during k) during u) => self.p = p@move\n    public func put(self: Self, v: ref/i32 during k) => self.p@follow = v\n" +
        "struct C<X>\n    Self is I\n    associate Item is X\n    public init() => ()\nfunc go<X>(x: X, b: uniq/i32 during c)\n    X is Put<ref/i32 during c>\n" +
        "    let o = S<C<X>>.init()\n    o.bad(x@move, b)\nfunc m2(b: uniq/i32 during c, cell: uniq/(ref/i32 during c) during u) => go(W.init(cell), b)\n";

    // PLAN G3285's keys: what `Fa<V>` and `Fb<V>` say of N is V, under associated Types that premises walk.
    private const string TwoKeys = "contract H\n    associate N\n    associate I\n    associate J\n    associate L\ncontract Fa<V>: H\n    Self.(H).N is V\n" +
        "contract Fb<V>: H\n    Self.(H).N is V\n";

    // Two ways into one chain, a step apart, whose Contracts turn their arguments at each level; the levels stand between the two.
    private const string Crossed = "contract Me: H\n    associate Q\n    associate O is H\n    Self.(Me).Q is Option<Self.(H).N>\ncontract Ro";
    private const string CrossedEnd = "<A, B>\n    associate M is Me\n    Self.(Ro<A, B>).M.(Me).O is Fa<A>\n    Self.(Ro<A, B>).M.(H).I is Ro<B, A>\ncontract Pr<A, B>\n    associate X is Ro<A, B>\n    associate Y is Ro<B, A>\n";

    // G2618's holders: a member function calls what the holder's premise hands it, and their callers up to the call.
    private const string PutHolder = "contract Put<E>\n    func put(self: Self, v: E)\nstruct Hk<X, E>\n    X is Put<E>\n    public init() => ()\n" +
        "    public func call(x: X, v: E) -> () => x@move.put(v@move)\n";

    private const string HeldBad = "func bad<T, U>(x: T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n    T is Put<U>\n";
    private const string HandOn = "func go<F, A, B>(f: F, a: A, v: B)\n    F is Callable<(A, B) -> ()>\n    f(a@move, v@move)\n";
    private const string KeepHolder = "contract Keep<E>\n    func put(self: uniq/Self, v: E)\nstruct Hk<X, E>\n    X is Keep<E>\n    public init() => ()\n";
    private const string GetHolder = "contract Get<E, Q>\n    func get(self: ref/Self, v: E) -> Q\nstruct Hk<X, E, Q>\n    X is Get<E, Q>\n    public init() => ()\n" +
        "    public func call(x: ref/X, v: E) -> Q => x.get(v@move)\n";

    private const string PairHolder = PairKeep + "    public func call" + PairBody +
        "    public func bad<T, U>(self: ref/Self, me: s/X, x: uniq/T during d, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n        T is Keep<U>\n";

    private const string PairFieldHolder = PairKeep + "    public func call" + PairFieldBody +
        "    public func bad<T, U>(self: ref/Self, me: s/X, x: uniq/Pr<uniq/T during d>, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n        T is Keep<U>\n";

    private const string PairBody = "(x: s/X, v: E) -> ()\n        var y = x@move\n        y.put(v@move)\n";
    private const string PairFieldBody = "(x: uniq/Pr<s/X>, v: E) -> () => x.a.put(v@move)\n";
    private const string PairKeep = "contract Keep<E>\n    func put(self: uniq/Self, v: E)\nstruct Pr<s/A>\n    public var a: s/A\n    public init(a: s/A) => self.a = a@move\n" +
        "struct Sp<s/X, E>\n    s is owner or uniq\n    X is Keep<E>\n    public init() => ()\n";

    // The holders of G2375's rows: an exclusive layer at a Field (Hd's i64, Hx's Bx) and at a Type argument's Field (Ho).
    private const string Lenders = "struct Hd {b}\n    public var p: uniq/i64 during b\n    public init(p: uniq/i64 during b) => self.p = p\n" +
        "struct Hx {b}\n    public var p: uniq/Bx during b\n    public init(p: uniq/Bx during b) => self.p = p\n" +
        "struct Ho<T>\n    public var o: T\n    public init(o: T) => self.o = o@move\n";

    // Holders of a raw pointer whose dependency a Loan Field of another Type states, and of storage another value owns (PLAN G2594).
    private const string LoanHolders = "struct Wl {a}\n    internal let at: raw/Bx\n    internal let loan: Loan<uniq/i64 during a>\n" +
        "struct Vl {a}\n    internal let at: raw/Bx\n    internal let loan: Loan<ref/i64 during a>\n" +
        "struct Gl {a}\n    internal let peer: ref/Ar during a\n";

    // PLAN G2484's forms: a Contract whose writers take a projection Pl(a, q) by value, in Hd's Field and behind a shared borrow (put and px may
    // keep e in it; po's e has an Origin that it does not name, and ps reaches it for reads only), and the struct Hd that holds one.
    private const string Places = "contract Ln\n    associate Pl(a, q)\n        origin a outlives q\n" +
        "    func put(self: ref/Self during q, p: Self.Pl(a, q), e: ref/i32 during a) -> ()\n        origin a outlives q\n" +
        "    func px(self: ref/Self during q, h: Hd<Self>{s}, e: ref/i32 during a) -> ()\n        origin s.w == a\n        origin s.u == q\n        origin a outlives q\n" +
        "    func po(self: ref/Self during q, p: Self.Pl(a, q), e: ref/i32 during r, x: ref/i32 during a) -> ()\n        origin a outlives q\n" +
        "    func ps(self: ref/Self during q, p: ref/Self.Pl(a, q) during r, e: ref/i32 during a) -> ()\n        origin a outlives q\n        origin q outlives r\n" +
        "struct Hd<F> {w, u}\n    F is Ln\n    origin w outlives u\n    public var p: F.Pl(w, u)\n    public init(p: F.Pl(w, u)) => self.p = p@move\n";

    // A visible forwarder that writes e through the projection in its Hd's Field.
    private const string PlaceHop = "func hop<F>(f: ref/F during u, h: Hd<F>{s}, e: ref/i32 during w) -> ()\n    F is Ln\n    origin s.w == w\n    origin s.u == u\n" +
        "    var hh = h@move\n    f.put(hh.p@move, e)\n";

    private const string Cell = "struct Cell<T> {s}\n    var item: uniq/T during s\n";

    private const string HiddenWritableShapes = "struct Bx<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" +
        "struct Wr<T, E>\n    public var w: (uniq/T, E) -> ()\n    public init(w: (uniq/T, E) -> ()) => self.w = w@move\n" +
        "contract Absorb<E>\n    func absorb(self: uniq/Self, r: E) -> ()\n" +
        "struct H {a}\n    public var data: raw/i32 during self\n    public var peer: ref/i32 during a\n" +
        "    public init(peer: ref/i32 during a)\n        self.data = null\n        self.peer = peer\n" +
        "struct H2\n    public var data: raw/i32 during self\n    public var n: i32\n    public init()\n        self.data = null\n        self.n = 0\n" +
        "contract HoldsR<E>\n    associate Box\ncontract HoldsRC<E>\n    associate Box is Copy\n" +
        "struct Plain\n    public var p: raw/u8\n    public init() => self.p = null\n";

    private const string View = "struct View<T> {source}\n    let data: ref/T during source\n    public init(data: ref/T during source) => self.data = data\n" +
        "    public func read(self: ref/Self) -> ref/T during self.source => self.data\n    public func whole(self: ref/Self) -> ref/Self during self => self\n";

    private const string Slot = "struct Slot<T> {source}\n    var data: ref/T during source\n    public init(data: ref/T during source) => self.data = data\n" +
        "    public func put(self: uniq/Self, value: ref/T during source) => self.data = value\n" +
        "    public func item(self: uniq/Self) -> ref/T during self.source => self.data\n";

    // AnOwningLayersContentIsHeldAtEveryPosition's holders (PLAN G2555's `min-t-i` and the sweep's `CT-min-i`): a struct H whose Field p
    // holds a `during self` layer, its Type and value completed by a row, which its constructor fills with x; an enum H whose Case Full
    // holds one in a Tuple, which `slot` fills, and the match of `mk` reading it.
    private const string OwningStruct = "struct H {a}\n    internal let p: ";

    private const string OwningInit = "\n    public init(x: ref/i32 during a)\n        unsafe\n            let q = Raw.allocate<ref/i32 during a>(1)\n" +
        "            Raw.initialize(q, x)\n            self.p = ";

    private const string OwningEnum = "enum H {a}\n    Empty\n    Full((raw/(ref/i32 during a) during self, i32))\nfunc slot(x: ref/i32 during a) -> H during a\n" +
        "    unsafe\n        let q = Raw.allocate<ref/i32 during a>(1)\n        Raw.initialize(q, x)\n        return .Full((q, 0))\n";

    private const string OwningMatch = "    match s@move\n        .Full(let t) => unsafe => return *(t.0)\n        .Empty => return w\n";

    // A struct whose Field a Type argument supplies (SPEC 5.7 Calls' `Wrap`).
    private const string Wrap = "struct Wrap<E>\n    internal var value: E\n";

    // AResultUntiesOnlyWhereItsOwnValueStatesAnUnreachedOrigin's shapes (G415's probes): holders of a Type argument in their own `during
    // self` content, one beside a Loan and one a Field down, a phantom holder, a holder by value, one Type argument at two positions, and
    // makers of a T, of a callable returning one, of a holder of one and of a Wrap of a holder.
    private const string Unties = Phantom + "    public init() => ()\n" + Wrap +
        "struct PunCell<T>\n    internal var buffer: raw/u8 during self\n    public init()\n        unsafe => self.buffer = Raw.allocate<u8>(16)\n" +
        "struct Outer<T>\n    internal var inner: PunCell<T>\n    public init() => self.inner = PunCell<T>.init()\n" +
        "struct PunCellO<T> {o}\n    internal var buffer: raw/u8 during self\n    internal let keep: Loan<ref/i32 during o>\n    public init(k: ref/i32 during o)\n" +
        "        self.keep = Loan.init(k)\n        unsafe => self.buffer = Raw.allocate<u8>(16)\n" +
        "public struct Buffer<T>\n    internal let data: raw/T during self\n    public init(capacity: isize)\n" +
        "        unsafe => self.data = Raw.allocate<T>(capacity)\n" +
        "struct Hold<T>\n    internal var item: T\nstruct Two<U> {o}\n    internal var r: ref/U during o\n    internal var u: U\n" +
        "func make<T>() -> T => $abort(\"x\")\nfunc mkF<T>() -> (() -> T) => $abort(\"x\")\nfunc mkHold<T>() -> Hold<T> => $abort(\"x\")\n" +
        "func mkWrap<T>() -> Wrap<PunCell<T>> => $abort(\"x\")\n";

    // A holder whose Type states an Origin and holds a u64 by value (the Middle's pins, MirBorrowsTest.Exposed on the one tree).
    private const string MixedHolder = "struct RS {s}\n    public let r: ref/u8 during s\n    public let n: u64\n    public init(r: ref/u8 during s, n: u64)\n" +
        "        self.r = r\n        self.n = n\n";

    // PLAN G571's two uses of an `R` whose Fields reach P's borrow of x, `{write}` where the write goes: the input fold (a call that may store
    // d's borrow in *slot) and the hold fit (a result borrowed through d, of a part R holds by value; SPEC 15.6.4, 15.6.3).
    private const string StoreUse = "func make(x: ref/i32 during q) -> R during q => $abort(\"x\")\nfunc f(dst: uniq/(ref/i32 during q), d: R during q) => ()\n" +
        "func g()\n    var x = 1\n    var y = 2\n    var slot = y@ref\n    var d = make(x@ref)\n    f(slot@uniq, d@move)\n{write}    let k = slot@follow\n";

    private const string ThroughUse = "func make(x: ref/i32 during q) -> R during q => $abort(\"x\")\n" +
        "func entry(d: ref/(R during c) during o) -> ref/(i32, ref/i32 during c) during o => $abort(\"x\")\n" +
        "func g()\n    var x = 1\n    var r = make(x@ref)\n    let k = entry(r@ref)\n{write}    let z = k@follow\n";

    // An object payload that holds a Loan, and a local to lend it.
    private const string Lent = "struct Lent {a}\n    public var r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\n" +
        "var x = 1\n";

    // A struct with an unstated raw Field beside a Loan-carrying one (the design review's S2 and R-B2 probes).
    private const string Hid = "struct Hid {a}\n    public var r: ref/i32 during a\n    public var p: raw/(ref/i32 during a)\n" +
        "    public init(r: ref/i32 during a, p: raw/(ref/i32 during a))\n        self.r = r\n        self.p = p\n";

    // A struct with an unstated raw Field, which a Field holds through an rc or arc handle (the G160-2c review's R2).
    private const string Shared = "struct Bx\n    public var v: raw/i32\n    public init(v: raw/i32) => self.v = v\n";

    // A derived struct whose base stores a Type argument at a Field (P13's U0 review: a supplied raw layer in a base).
    private const string Derived = "open struct BaseW<P>\n    public var v: P\nstruct Der<P> : BaseW<P>\n    public var n: i32\n";

    // A struct whose Field states no Origin for a raw-of-raw pointer (the N2 review's getSR).
    private const string Pp = "struct Pp\n    public var p: raw/(raw/u8)\n    public init(p: raw/(raw/u8)) => self.p = p\n";

    // A struct holding a raw Field by value (D-933's C1 twins: held through an rc, an arc or a Field, `let n` a null pointer).
    private const string Iq = "struct Iq\n    public var q: raw/u8\n    public init(q: raw/u8) => self.q = q\nlet n: raw/u8 = null\n";

    // A user stack of raw items, a user Iterator over them and a LendingIterator-only twin (the N2 designs' userPop, userIter and userLend).
    private const string RawStack = "struct RawStack\n    var items: Array<raw/u8>\n    public init(items: Array<raw/u8>) => self.items = items@move\n" +
        "    public func pop(self: uniq/Self) -> Option<raw/u8> => self.items.pop()\n";

    private const string RawIt = "struct RawIt\n    Self is Iterator\n    associate Iterator.Item is raw/u8\n    var items: Array<raw/u8>\n" +
        "    public init(items: Array<raw/u8>) => self.items = items@move\n    public func next(self: uniq/Self) -> Option<raw/u8> => self.items.pop()\n";

    // G147 ruling 39's rows: a user Iterator's header and `next` with i32 items, or with items lent from its `source` (a raw layer's slot
    // is no use, SPEC 5.7, so `keep` holds `source`), its generic Field, and a generic caller that reaches `next` through `I is Iterator`.
    private const string IntIterator = "    Self is Iterator\n    associate Iterator.Item is i32\n";

    private const string IntNext = "    public func next(self: uniq/Self) -> Option<i32> => .None\n";

    private const string LentIterator = "    Self is Iterator\n    associate Iterator.Item is ref/i32 during source\n    var keep: ref/i32 during source\n";

    private const string LentNext = "    public func next(self: uniq/Self) -> Option<ref/i32 during source> => .None\n";

    private const string PField = "    var p: P\n    public init(p: P) => self.p = p@move\n";

    private const string KeepIn = "    var keepIn: ref/i32 during inner\n";

    private const string KeepNull = "    public init(keepIn: ref/i32 during inner)\n        self.keepIn = keepIn\n        self.p = null\n";

    private const string UseInner = "func use(it: uniq/(It during w), w: ref/i32) -> Option<i32> => nextOf(it)\n";

    private const string NextOf = "func nextOf<I>(it: uniq/I) -> Option<I.(Iterator).Item>\n    I is Iterator\n    return it.next()\n";

    private const string LentUse = "func use(w: ref/i32, it: uniq/(It during w)) -> Option<ref/i32 during w> => nextOf(it)\n";

    private const string RawLend = "struct RawLend\n    Self is LendingIterator\n    associate LendingIterator.LentItem(step) is raw/u8\n    var items: Array<raw/u8>\n" +
        "    public init(items: Array<raw/u8>) => self.items = items@move\n    public func next(self: uniq/Self during step) -> Option<raw/u8> => self.items.pop()\n";

    // A user Type whose `drop` writes through a raw layer it holds (the C3 designs' clearDrop2 forms).
    private const string Writer = "struct Writer\n    public var p: raw/(raw/u8)\n    public var q: raw/u8\n    public init(q: raw/u8)\n" +
        "        self.p = null\n        self.q = q\n    drop\n        unsafe => *self.p = self.q\n";

    // Writer's and Holder's `drop` as a method twin over `self: uniq/Self` with the same body (PLAN G264's design probe d5).
    private const string Flush = "    public func flush(self: uniq/Self)\n        unsafe => *self.p = self.q\n";

    // A struct whose `drop` writes through a borrow Field, with its method twin (the G264 design's HRD).
    private const string Hrd = "struct HRD {a}\n    public var r: uniq/(uniq/i32 during a) during a\n    public init(r: uniq/(uniq/i32 during a) during a) => self.r = r\n" +
        "    drop\n        self.r@follow@follow = 0\n    public func flush(self: uniq/Self)\n        self.r@follow@follow = 0\n";

    // A generic layer whose `drop` writes through its unstated raw Fields, with its method twin.
    private const string Holder = "struct Holder<T>\n    public var item: T\n    public var p: raw/(raw/u8)\n    public var q: raw/u8\n" +
        "    public init(item: T, q: raw/u8)\n        self.item = item@move\n        self.p = null\n        self.q = q\n    drop\n        unsafe => *self.p = self.q\n" + Flush;

    // Callable-bounded values of the erased call `(uniq/P) -> ()`, each called on its part: an open struct, an object handle of it, an
    // abstract part, a Function value (the G264 design's probe d9) and an open struct with no Field (PLAN G1575's NBase).
    private const string ErasedParts = "open struct WB\n    public var p: raw/(raw/u8)\n    public var q: raw/u8\n" +
        "func callWB<F>(x: uniq/WB, f: F)\n    F is Callable<(uniq/WB) -> ()>\n    f(x)\nfunc callOWB<F>(x: uniq/(obj/WB), f: F)\n" +
        "    F is Callable<(uniq/(obj/WB)) -> ()>\n    f(x)\nfunc callT<T, F>(x: uniq/T, f: F)\n    F is Callable<(uniq/T) -> ()>\n    f(x)\n" +
        "func callFn<F>(x: uniq/(() -> ()), f: F)\n    F is Callable<(uniq/(() -> ())) -> ()>\n    f(x)\n" +
        "open struct NB\nfunc callNB<F>(x: uniq/NB, f: F)\n    F is Callable<(uniq/NB) -> ()>\n    f(x)\n";

    // A function whose body relies on its enclosing function's premise c outlives o (y's well-formedness), called while *q is written.
    private const string Enclosing = "func outer(y: ref/(ref/i32 during c) during o, q: uniq/i32 during c) -> i32\n";

    private const string Write = "    let x = q@follow@ref\n";

    // Review B2's setup: Function Type fields with fixed Origins, converted under a premise relating them, and a function applying one.
    private const string Erased = "func second2(y: ref/i32, z: ref/i32 during p) -> ref/i32 during q\n    origin p outlives q\n    return z\n" +
        "func first2(z: ref/i32 during p) -> ref/i32 during q\n    origin p outlives q\n    return z\n" +
        "struct H {a, b}\n    public var g: (ref/i32, ref/i32 during a) -> ref/i32 during b\n    public var k: (ref/i32 during a) -> ref/i32 during b\n" +
        "func make(h: uniq/H{s})\n    origin s.a outlives s.b\n    h.g = second2\n    h.k = first2\n" +
        "func apply(f: ref/((ref/i32 during a) -> ref/i32 during b), x: ref/i32 during a) -> ref/i32 during b => f(x)\n";

    // G810's shapes: S is not punnable (SPEC 5.2), so a `ref/S` formed through b needs an S Place in `*b`; Dim's lengths read as Constants.
    private const string ZeroShapes = "func inspect<T>(value: ref/T) => ()\nstruct S\n    public var v: u8\n" +
        "group Dim\n    public let Zero: isize = 0\n    public let One: isize = 1\n";

    private const string ZeroCall = "    f(t@uniq)\n    inspect(t@ref)\n";

    // A call of K's erased `pick` with an exclusive Reborrow of y and one or two shared borrows.
    private const string PickK = "func g<V>(h: ref/V, o: ref/i32, y: uniq/i32)\n    V is K\n    _ = h.pick(y@follow@uniq, o)";
    private const string PickK3 = "func g<V>(o: ref/i32, x: ref/i32, y: uniq/i32)\n    V is K\n    _ = V.pick(y@follow@uniq, o, x)";

    // Views over one Origin, covariant (D), contravariant (C) and invariant (E), and a maker mk over x, a borrow of f's local n.
    private const string MakerOverX = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" +
        "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
        "struct E {s}\n    public let f: (ref/i32 during s) -> ref/i32 during s\n    public init(f: (ref/i32 during s) -> ref/i32 during s) => self.f = f@move\n" +
        "func f()\n    var n: Array<i32> = [7, 8, 9]\n    let x = n[0]@ref\n    let mk = func [x] ()\n";

    // SPEC 15.6.4, 15.6.1, 15.3.3: a result during an input retains it, a meet retains each operand, a declared `outlives` clause or the
    // well-formedness of a borrowed input makes another input reachable, and an Origin of no output's atoms' closure is not retained. A
    // result naming an abstract part of a borrowed input's referent retains it as Content (step 4). A reachable input is retained by
    // Value only where the result can hold its value or a borrow formed through it: `ref/(ref/i32 during c) during o -> ref/i32 during
    // o` keeps `b`'s Content (`**b` lies past a second shared layer; the owner's 「SPEC 15.6.4 の読み (iii) と (β)」, DECISIONS R4-M154).
    [Theory]
    [InlineData("func f<T>(x: ref/T, y: ref/T) -> ref/T during x => x", "result {0 Value, 1 Content}")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref/i32 => y", "result {0 Value, 1 Value}")]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref/i32 during x => x", "result {0 Value}")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during b\n    origin a outlives b\n    return x", "result {0 Value, 1 Value}")]
    [InlineData("func f(x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during b => y", "result {1 Value}")]
    [InlineData("func f(b: ref/(ref/i32 during c) during o) -> ref/i32 during o => b@follow", "result {0 Content}")]
    [InlineData("func f(b: ref/(ref/i32 during c) during o, x: ref/i32 during c) -> ref/i32 during o => x", "result {0 Content, 1 Value}")]
    [InlineData("func f(x: ref/i32, n: i32) -> i32 => n", "result {1 Value}")] // PLAN G935 (R, the owner's O-359 (a)): an i32 result holds n's value.
    [InlineData("func f<s/T>(value: s/T, count: s/i32) -> s/T\n    s is owner or uniq\n    T is Copy\n    _ = count\n    return value", "result {0 Value}, store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(value: s/T, count: s/i32) -> s/T\n    s is owner or ref\n    T is Copy\n    _ = count\n    return value", "result {0 Value}")]
    public void DeclaredRelationsDecideTheResult(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 15.8.2, 7.7.2, PLAN G553: a Closure over a `var` local reads as one over a `let` binding or a stated Origin: its environment keeps
    // the local region, which reaches the meet of its sources as of the literal, what its signature names, so a source assigned after the
    // capture is neither's. An exclusive capture's result keeps the receiver's own value, a shared one's what a read through the receiver
    // carries, tied.
    [Theory]
    [InlineData("func f(value: uniq/i32 during q)\n    var v = value@move\n    var h = func [v] () => v\n    _ = h()\n", "result {0 Value}")]
    [InlineData("func f(value: uniq/i32 during q)\n    let v = value\n    var h = func [v] () => v\n    _ = h()\n", "result {0 Value}")]
    [InlineData("func f(value: uniq/i32 during q)\n    var v: uniq/i32 during q = value@move\n    var h = func [v] () => v\n    _ = h()\n", "result {0 Value}")]
    [InlineData("func f(value: uniq/i32 during p, other: uniq/i32 during q)\n    var v = value@move\n    var h = func [v] () => v\n    _ = h()\n    v = other@move\n", "result {0 Value}")]
    [InlineData("func f(value: ref/i32 during q)\n    var v = value\n    var h = func [v] () => v\n    _ = h()\n", "result {0 Content}")]
    [InlineData("func f(value: ref/i32 during q)\n    let v = value\n    var h = func [v] () => v\n    _ = h()\n", "result {0 Content}")]
    public void ACapturedLocalRegionReadsAsItsSources(string source, string expected)
        => Assert.Equal([expected], ValueCalls(Bind(source)));

    // PLAN G553: a generic callee's Callable input is such a Closure too: `R` takes the Closure's published result, which reaches its region.
    [Fact]
    public void ACallableInputReadsItsCapturedRegion()
        => Assert.Equal(
            ["result {0 Content}"],
            Calls(
                Bind("func apply<F, R>(f: ref/F) -> R\n    F is Callable<() -> R>\n    return f()\nfunc t()\n    var x: i32 = 1\n    var r = x@ref\n" +
                    "    let get = func [r] () => r\n    let v: ref/i32 during r = apply(get@ref)\n"),
                "apply"));

    // SPEC 15.8.2, 15.6.5, 15.3.6 (DECISIONS R7-M444; PLAN G2538): a `let` region of the maker's body with no candidate (y.s: the `.None`
    // fixes none) is outlived by its sources in that body, which `mk()` runs, so the returned Closure over k keeps what x holds, the
    // receiver's Content: y.s covariant in its holder (D), contravariant (C) or invariant (E), and through a second such region (y2.s, then
    // y.s). On dev 1e155f64c the call kept none of x's Loans.
    [Theory]
    [InlineData("        let b: Option<D{y}> = .None\n        let k: ref/i32 during y.s = x\n")]
    [InlineData("        let b: Option<C{y}> = .None\n        let k: ref/i32 during y.s = x\n")]
    [InlineData("        let b: Option<E{y}> = .None\n        let k: ref/i32 during y.s = x\n")]
    [InlineData("        let b2: Option<C{y2}> = .None\n        let b: Option<D{y}> = .None\n        let k2: ref/i32 during y2.s = x\n        let k: ref/i32 during y.s = k2\n")]
    public void AMakersRegionWithNoValueIsOutlivedByItsSources(string region)
        => Assert.Equal(["result {0 Content}"], ValueCalls(Bind(MakerOverX + region + "        return func [k] () -> i32 => k@follow\n    _ = mk()\n")));

    // SPEC 15.6.4, 15.6.1, 15.3.4: a nested function or closure is read under the premises its body is checked under, its enclosing
    // function's included: an input's well-formedness (c outlives o) there makes `value` reach the result, through a direct call, a
    // Closure called by its declared signature (C8; its parameter after its call receiver at input 0, DECISIONS R4-M148) and an enclosing
    // result's well-formedness alike.
    [Fact]
    public void EnclosingPremisesAreTheBodysPremises()
    {
        var nested = Bind(Enclosing + "    func pass(value: ref/i32 during c) -> ref/i32 during o => value\n" + Write + "    let r = pass(x)\n    q@follow = 5\n    return r@follow\n");
        Assert.Equal("result {0 Value}", Declared(nested, "pass"));
        Assert.Equal(["result {0 Value}"], Calls(nested, "pass"));
        var closure = Bind(Enclosing + "    let k = func (value: ref/i32 during c) -> ref/i32 during o => value\n" + Write + "    let r = k(x)\n    q@follow = 5\n    return r@follow\n");
        Assert.Equal(["result {1 Value}"], ValueCalls(closure));
        var result = Bind("func outer(q: uniq/i32 during c) -> Option<ref/(ref/i32 during c) during o>\n    func pass(value: ref/i32 during c) -> ref/i32 during o => value\n" +
            Write + "    let r = pass(x)\n    q@follow = 5\n    _ = r@follow\n    return .None\n");
        Assert.Equal("result {0 Value}", Declared(result, "pass"));
    }

    // SPEC 15.6.4, 15.6.3: a receiver retained through its referent's Origins only is Content (a read through `self`), through its own
    // outer Origin Value; a constructor's result retains the borrow it stores.
    [Theory]
    [InlineData("init", "result {0 Value}")]
    [InlineData("read", "result {0 Content}")]
    [InlineData("whole", "result {0 Value}")]
    public void ReceiversRetainByTheirLayer(string method, string expected)
        => Assert.Equal(expected, Declared(Bind(View), method));

    // SPEC 15.6.4 (S2-h2), 5.7, 5.2 (PLAN G415; DECISIONS BU-91 as R7-M195 narrows it): storage a value holds through an owning raw layer
    // (`during self` content) holds any Type, so a borrow formed within it, punned to another Type than the pointee's, is a borrow formed
    // through the receiver's layer: `at` keeps the receiver by Value. The pointee of a layer stating no Origin is no storage of the
    // receiver (raw-c B1a), so `at` keeps only a read through `self` there (Content), punned or not.
    [Theory]
    [InlineData("raw/u8 during self", "result {0 Value}")]
    [InlineData("raw/u8", "result {0 Content}")]
    [InlineData("raw/i32", "result {0 Content}")]
    public void ABorrowFormedInRawStorageRetainsTheReceiverOnlyAtAnOwningLayer(string layer, string expected)
    {
        var c = Bind($"struct P\n    internal var buffer: {layer}\n    public func at(self: ref/Self) -> ref/i32\n" +
            "        unsafe => return (*(self.buffer@raw/i32))@ref\n");
        Assert.Equal(expected, Declared(c, "at"));
    }

    // SPEC 15.6.4 ("a borrow the call forms within the argument's storage"), 6.4.5 ("the whole payload, including derived Fields"), 3.3.1: only
    // a Sealed View Target proves the payload complete, so a borrow of any Type may be formed within an object viewed as an open struct,
    // and the result keeps the argument by Value. The reverse is no hold: an erased payload is Owned and retains no argument. Fail-before
    // on 429ace819: each `Value` of a view of Shape was Content.
    [Theory]
    [InlineData("func f(k: objref/Shape) -> ref/i32 => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(k: objuniq/Shape) -> uniq/i32 => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(k: ref/(obj/Shape)) -> Option<ref/i32> => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(k: ref/(rc/Shape)) -> ref/i32 => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(k: ref/(rc/Shape)) -> uniq/i32 => $abort(\"x\")", "result {0 Value}")] // a hidden part may lend by an authority of its own
    [InlineData("func f(k: ref/Array<(obj/Shape, bool)>) -> ref/i32 => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(k: Slice<obj/Shape> during a) -> Slice<i32> during a => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f<s/T>(k: s/Shape during a) -> ref/i32 during a\n    s is objref or uniq\n    return $abort(\"x\")", "result {0 Value}")] // an object view in one case
    [InlineData("func f(d: uniq/(ref/i32 during a), k: objref/Shape during a) => $abort(\"x\")", "store 0: own {0 Content, 1 Value}, reached {}")] // a written slot
    [InlineData("func f(k: objref/Plain) -> ref/i32 => $abort(\"x\")", "result {0 Content}")] // a Sealed Target
    [InlineData("func f(k: ref/Shape) -> ref/i32 => $abort(\"x\")", "result {0 Content}")] // a value borrow refers to a Shape alone
    [InlineData("func f(k: ref/[0 of obj/Shape]) -> ref/i32 => $abort(\"x\")", "result {0 Content}")] // no element
    [InlineData("func f(x: ref/i32 during a) -> (obj/Shape, ref/i64 during a) => $abort(\"x\")", "result {0 Content}")] // an erased payload holds no x
    public void ABorrowWithinAnObjectItsViewDoesNotShowWholeKeepsTheArgument(string function, string expected)
        => Assert.Equal(expected, Declared(Bind("open struct Shape\nstruct Plain\n    public var w: i64\n" + function + "\n"), "f"));

    // SPEC 15.6.2, 15.6.3, 15.6.4: past a shared layer no exclusive borrow is formed, so a position that is exclusive in every admitted case
    // keeps an input reached through one for no part that its Type shows, and not even a read (Content) where nothing a read through it
    // reaches lends (the owner's O-843 (A): "A result's Origin alone makes it retain neither an argument's Loan nor a Loan that a read
    // through the argument carries"; PLAN G2347): raw storage it owns and what an abstract part or a view of an open struct hides may still
    // lend there, by the authority of their own pointers (5.2.1, 5.2.2), the input by Value or, past a second layer, its read (`ref/(ref/Ar)`).
    // A layer is shared or exclusive only where it is so in every admitted case; an rc or arc handle is a shared one (PLAN G2376), while by
    // value it still holds its payload's parts (`k: rc/(Bu during a)`). Fail-before on 429ace819: each shared input beside an exclusive
    // position was Value; on ff7caa359 the non-lending ones were Content; on 659806fc4 each exclusive layer past a counted handle was Value.
    [Theory]
    [InlineData("func f(m: uniq/Bx, k: ref/Bx) -> uniq/i32 => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(k: ref/Bx, m: uniq/Bx) -> uniq/i32 => $abort(\"x\")", "result {1 Value}")] // one Type at both layers, the shared one asked first
    [InlineData("func f(m: uniq/Bx, k: ref/Bx) -> ref/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f(m: uniq/Bx during a, k: ref/Bx during a) -> (uniq/i32 during a, ref/i32 during a) => $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f(m: uniq/Bx, k: ref/(uniq/Bx during c)) -> uniq/i32 => $abort(\"x\")", "result {0 Value}")] // a uniq layer behind a ref
    [InlineData("func f(k: (ref/(uniq/Bx during c) during a, uniq/(uniq/Bx during c) during a)) -> uniq/i32 during a => $abort(\"x\")", "result {0 Value}, store 0: own {0 Content}, reached {}")] // one path by a shared and by an exclusive layer
    [InlineData("func f(m: objuniq/Bx during a, k: objref/Bx during a) -> objuniq/Bx during a => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(m: uniq/Bx, k: ref/(obj/Bx)) -> uniq/i32 => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(m: uniq/i32 during a, k: Slice<i32> during a) -> uniq/i32 during a => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(s: uniq/(uniq/i32 during a), k: ref/Bx during a) => $abort(\"x\")", "store 0: own {0 Content}, reached {}")] // a written slot
    [InlineData("func f(s: uniq/(ref/i32 during a), k: ref/Bx during a) => $abort(\"x\")", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("func f<s/T>(m: uniq/Bx during a, k: s/Bx during a) -> uniq/i32 during a\n    s is ref\n    return $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f<s/T>(m: uniq/Bx during a, k: s/Bx during a) -> uniq/i32 during a\n    s is ref or uniq\n    return $abort(\"x\")", "result {0 Value, 1 Value}")] // exclusive in one case of the source
    [InlineData("func f<s/T>(m: uniq/Bx during a, k: s/Bx during a) -> uniq/i32 during a\n    s is ref or owner\n    return $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f<s/T>(m: uniq/Bx during a, k: s/Bx during a) -> uniq/i32 during a\n    s is ref or raw\n    return $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f<s/T>(m: s/Bx during a, k: ref/Bx during a) -> s/Bx during a\n    s is uniq\n    return $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f<s/T>(m: s/Bx during a, k: ref/Bx during a) -> s/Bx during a\n    s is ref or uniq\n    return $abort(\"x\")", "result {0 Value, 1 Value}")] // shared in one case of the position
    [InlineData("func f<s/T>(m: s/Bx during a, k: ref/Bx during a) -> s/Bx during a\n    s is uniq or owner\n    return $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f<T>(m: uniq/i32, k: ref/T) -> uniq/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")] // what T hides may lend by an authority of its own
    [InlineData("func f(m: uniq/i32, k: ref/Ar) -> uniq/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")] // so may owned raw storage
    [InlineData("func f(k: ref/Ar) -> uniq/Bx => $abort(\"x\")", "result {0 Value}")]
    [InlineData("func f(m: uniq/i32, k: ref/(obj/Ar)) -> uniq/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f(m: uniq/i32 during a, k: ref/(ref/Ar during c) during a) -> uniq/i32 during a => $abort(\"x\")", "result {0 Value, 1 Value}")] // also behind a reference in it (PLAN G2594; Content on 5c6d58142)
    [InlineData("func f(m: uniq/i32, k: objref/Shape) -> uniq/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")] // and what a derived object owns
    [InlineData("func f(m: uniq/i32, k: ref/(obj/Shape)) -> uniq/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f(m: uniq/i32, k: objref/Bx) -> uniq/i32 => $abort(\"x\")", "result {0 Value}")] // a Sealed Target shows its object whole
    [InlineData("func f(m: uniq/i32, k: ref/(rc/Ar)) -> uniq/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")] // past a counted handle the same lenders (PLAN G2341; Content on d05c84789)
    [InlineData("func f(m: uniq/i32, k: uniq/(arc/Ar)) -> uniq/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f(m: uniq/i32, k: ref/Array<(rc/Ar, bool)>) -> uniq/i32 => $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f<T>(m: uniq/i32, k: ref/(rc/T)) -> uniq/i32\n    T is ObjectPayload\n    return $abort(\"x\")", "result {0 Value, 1 Value}")]
    [InlineData("func f(m: uniq/i32, k: ref/(rc/Bx)) -> uniq/i32 => $abort(\"x\")", "result {0 Value}")] // and no part that a Type shows
    [InlineData("func f(m: uniq/i32, k: uniq/(rc/Bx)) -> uniq/i32 => $abort(\"x\")", "result {0 Value}")]
    [InlineData(Bu + "func f(m: uniq/i32 during a, k: uniq/(rc/(Bu during a)) during a) -> uniq/i32 during a => $abort(\"x\")", "result {0 Value}, store 1: own {0 Value, 1 Content}, reached {}")] // an exclusive layer past a counted handle (PLAN G2376)
    [InlineData(Bu + "func f(m: uniq/i32 during a, k: uniq/(arc/(Bu during a)) during a) -> uniq/i32 during a => $abort(\"x\")", "result {0 Value}, store 1: own {0 Value, 1 Content}, reached {}")]
    [InlineData(Bu + "struct Hr {b}\n    public let p: rc/(Bu during b)\n    public init(p: rc/(Bu during b)) => self.p = p@move\nfunc f(m: uniq/i32 during a, k: uniq/(Hr during a) during a) -> uniq/i32 during a => $abort(\"x\")", "result {0 Value}, store 1: own {0 Value, 1 Content}, reached {}")]
    [InlineData(Bu + "func f<s/T>(m: uniq/i32 during a, k: s/(Bu during a) during a) -> uniq/i32 during a\n    s is objref or rc\n    return $abort(\"x\")", "result {0 Value}")] // shared in every case
    [InlineData(Bu + "func f(m: uniq/i32 during a, k: uniq/(Bu during a) during a) -> uniq/i32 during a => $abort(\"x\")", "result {0 Value, 1 Value}, store 1: own {0 Value, 1 Value}, reached {}")] // no handle
    [InlineData(Bu + "func f(m: uniq/i32 during a, k: rc/(Bu during a)) -> uniq/i32 during a => $abort(\"x\")", "result {0 Value, 1 Value}")] // the payload's parts, by value
    [InlineData(Bu + "func f(s: uniq/(uniq/i32 during a), k: uniq/(rc/(Bu during a)) during a) => $abort(\"x\")", "store 0: own {0 Content}, reached {}, store 1: own {0 Content, 1 Content}, reached {}")]
    [InlineData(Bu + "func f(w: uniq/(rc/(Bu during a)) during u) -> rc/(Bu during u) => $abort(\"x\")", "result {0 Content}, store 0: own {0 Content}, reached {}")] // inside a fresh handle's payload
    public void AnExclusivePositionKeepsNoBorrowFormedThroughASharedLayer(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(SharedLayer + function + "\n"), "f"));

    // SPEC 15.6.4, 15.6.5, 3.5.2 (PLAN G2957): a result may keep what a relation of any Semantics case lets it. `Wc` needs the Copy of `s/Q<..>`, which needs `q outlives x` where `s` is
    // `owner`, so a result at `x` may keep the input at `q` (1), but only where the scope admits `owner`: a method that narrows its struct's binder past it has none of the
    // struct's relation, though both numbers of the binder are in it.
    [Theory]
    [InlineData("owner or ref or raw", "1 Value, 2 Value")]
    [InlineData("owner or raw", "1 Value, 2 Value")]
    [InlineData("ref or raw", "2 Value")]
    public void AnOwnerCasesRelationTiesAResultWhereTheScopeAdmitsOwner(string admitted, string kept)
    {
        const string Types = "contract K\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\n" +
            "struct P<X> {z}\n    Self is K\n    public let v: Option<X>\n    public let y: ref/i32 during z\n    public func mk(self: ref/Self) -> Option<ref/X during z>\n        return .None\n" +
            "struct Q<T>\n    Self is Copy when T is K\n    public let n: i32\nstruct Wc<T>\n    T is Copy\n    public let n: i32\n";
        const string Part = "Wc<s/Q<P<ref/i32 during q> during x> during m>";
        const string Inputs = "d: ref/i32 during q, e: ref/i32 during x) -> ref/i32 during x\n";
        Assert.Equal($"result {{0 Content, {kept}}}", Declared(Bind(Types + $"func f<s/T>(y: {Part}, {Inputs}    s is {admitted}\n    return e\n"), "f"));
        Assert.Equal($"result {{{kept}}}", Declared(
            Bind(Types + $"struct S<s/T> {{q, x, m}}\n    s is owner or ref or raw\n    public let y: {Part}\n    public let h: Option<s/T>\n    public func f(n: i32, {Inputs}        s is {admitted}\n        return e\n"), "f"));
    }

    // The same rule at a conjunction pair (DECISIONS R4-M154 Revision 10): every Origin of `f`'s positions a Subst one, `w`'s exclusive
    // layer past a counted handle fits no exclusive position (PLAN G2376), so the call relates no `p > a`; without the handle it does.
    [Theory]
    [InlineData("uniq/(rc/(Bu during a)) during p", "store 0: own {0 Content}, reached {}, store 1: own {1 Content}, reached {}")]
    [InlineData("uniq/(Bu during a) during p", "store 0: own {0 Content} if {0 Value: p > a}, reached {}, store 1: own {1 Content}, reached {}")]
    public void AConjunctionPairKeepsNoBorrowFormedThroughASharedLayer(string w, string expected)
        => Assert.Equal([expected], Calls(Bind(Bu + $"func f<W, X>(w: W, o: uniq/X) => ()\nfunc g(w: {w}, o: uniq/(uniq/i32 during q)) => f(w, o)\n"), "f"));

    // A part Binding did not bind holds any (DECISIONS BU-36), past a shared layer too.
    [Fact]
    public void AnUnboundPartMayLendToAnExclusivePosition()
        => Assert.Equal("result {0 Value, 1 Value}", Declared(MinimalEmissionTest.Analyze("struct Un\n    public var u: Missing\nfunc f(m: uniq/i32, k: ref/Un) -> uniq/i32 => $abort(\"x\")\n"), "f"));

    // SPEC 15.6.4 ("determined at the call by the callable's instantiated signature"; O-843 (A), PLAN G2347): a callee's own Type bound to
    // an exclusive borrow keeps a read through an input, as the concrete callee's position does, only where the input lends one (the attack's
    // `h4/hk-uniq-v`, `hk-opt-v`, `hk-conc-v`, refused before): `x: uniq/T` lends by its write authority and `T = ref/i32` is a read
    // (`hk-gen-u-i`, `hk-ref-i`, refused). The result's row (a call through `x: uniq/T` also writes). Fail-before on ff7caa359: the two
    // generic rows kept `1 Content`.
    [Theory]
    [InlineData("func pl<T>(t: T, x: ref/T) -> T => t@move", "var u = c@uniq\nlet p = pl(a@uniq, u@ref)", "result {0 Value}")]
    [InlineData("func pl<T>(t: T, x: ref/T) -> Option<T> => .Some(t@move)", "var u = c@uniq\nlet p = pl(a@uniq, u@ref)", "result {0 Value}")]
    [InlineData("func pl(t: uniq/i32 during g, x: ref/(uniq/i32 during g)) -> uniq/i32 during g => t", "var u = c@uniq\nlet p = pl(a@uniq, u@ref)", "result {0 Value}")]
    [InlineData("func pl<T>(t: T, x: uniq/T) -> T => t@move", "var u = c@uniq\nlet p = pl(a@uniq, u@uniq)", "result {0 Value, 1 Content}")]
    [InlineData("func pl<T>(t: T, x: ref/T) -> T\n    T is Copy\n    return x@follow", "let u = c@ref\nlet p = pl(a@ref, u@ref)", "result {0 Value, 1 Content}")]
    public void AKeptTypeBoundToAnExclusiveBorrowKeepsAReadOnlyWhereItLends(string callee, string call, string expected)
        => Assert.Equal(expected, Calls(Bind(callee + "\nvar a: i32 = 1\nvar c: i32 = 2\n" + call + "\n"), "pl").Single().Split(", store")[0]);

    // SPEC 15.6.3, 15.6.4, 15.3.5, 5.2 (PLAN G2375): an exclusive position keeps a read through an input only where a Place the read reaches
    // with write authority can be its referent: a part an exclusive layer met there holds by value, or a punned Place where the referent is
    // punnable. So `w`, whose inner exclusive layers reach i64 Places alone (a nested layer, a Field, a Tuple, an Option payload, an array
    // element, three layers, an rc handle), keeps no read in a `uniq/Bx` result; where the inner layer reaches a Bx (or the handle itself),
    // the result keeps `w` (at `during a`, inside w's referent, by a read through a Type argument's Field, Ho's), and a `uniq/i32` keeps a
    // read punned over the i64 or handle bytes. The rows are G2375's `kr-*` and `kr2-*` twins (`keepsread/labels2.tsv`, `labels3.tsv`).
    // Fail-before on 659806fc4: each first-half row kept `0 Content`.
    [Theory]
    [InlineData("w: uniq/(uniq/i64 during b) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")]
    [InlineData("w: uniq/(Hd during b) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")]
    [InlineData("w: uniq/((uniq/i64 during b, i32)) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")]
    [InlineData("w: uniq/(Option<uniq/i64 during b>) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")]
    [InlineData("w: uniq/([1 of uniq/i64 during b]) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")]
    [InlineData("w: uniq/(uniq/(uniq/i64 during c) during b) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")]
    [InlineData("w: uniq/(uniq/(rc/Bx) during b) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")]
    [InlineData("w: uniq/(uniq/Bx during b) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")]
    [InlineData("w: uniq/(Hx during b) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")]
    [InlineData("w: uniq/((uniq/Bx during b, i32)) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")]
    [InlineData("w: uniq/(Option<uniq/Bx during b>) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")]
    [InlineData("w: uniq/([1 of uniq/Bx during b]) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")]
    [InlineData("w: uniq/(uniq/(uniq/Bx during c) during b) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")]
    [InlineData("w: uniq/(Ho<uniq/Bx during a>) during u, y: uniq/Bx during a) -> uniq/Bx during a", "result {0 Content, 1 Value}")]
    [InlineData("w: uniq/(uniq/(rc/Bx) during b) during u, y: uniq/(rc/Bx) during u) -> uniq/(rc/Bx) during u", "result {0 Value, 1 Value}")]
    [InlineData("w: uniq/(uniq/i64 during b) during u, y: uniq/i32 during u) -> uniq/i32 during u", "result {0 Content, 1 Value}")] // a punned Place
    [InlineData("w: uniq/(uniq/(rc/Bx) during b) during u, y: uniq/i32 during u) -> uniq/i32 during u", "result {0 Content, 1 Value}")] // over the handle's bytes
    public void AnExclusivePositionKeepsAReadOnlyWhereALayerCanHoldIt(string signature, string expected)
        => Assert.Equal(expected, Declared(Bind(SharedLayer + Lenders + "func f(" + signature + " => y\n"), "f").Split(", store")[0]);

    // SPEC 15.3.5, 15.6.4 (PLAN G2594): a Loan Field stands for storage whose Places no Type shows, so a borrow of any Type given out during
    // the borrow of its holder, wherever the holder is stored, may be one formed through that borrow: it keeps the holder's borrow (Value), in
    // that borrow's mode, whatever the Loan's mode; so does an owning raw layer, also behind a safe reference or a handle (a lock's guard).
    // Given the holder's own slot Origin it does not (SPEC 5.2.2: the author's). At the Origin of a borrow of the holder that a read through
    // the argument gives whole, an exclusive one (an exchange, an iterator's item) or a shared one (a Copy, also past shared layers), the
    // result keeps what that read gives (Content). Fail-before on 5c6d58142: no row kept `0 Value`; on affdaff2e none `0 Content`; on
    // revision 2 none past a shared borrow.
    [Theory]
    [InlineData("w: uniq/(Wl during a) during u) -> uniq/Bx during u", "result {0 Value}")] // the giver: a Bx is no i64
    [InlineData("w: uniq/(Wl during a) during u) -> ref/Bx during u", "result {0 Value}")]
    [InlineData("w: ref/(Wl during a) during u) -> ref/Bx during u", "result {0 Value}")]
    [InlineData("w: uniq/(Vl during a) during u) -> ref/Bx during u", "result {0 Value}")] // Loan<ref/i64>
    [InlineData("w: uniq/(Option<Wl during a>) during u) -> uniq/Bx during u", "result {0 Value}")] // the holder in a Case payload
    [InlineData("w: uniq/((Wl during a, i32)) during u) -> uniq/Bx during u", "result {0 Value}")] // a Tuple
    [InlineData("w: uniq/([2 of Wl during a]) during u) -> uniq/Bx during u", "result {0 Value}")] // an array
    [InlineData("w: uniq/(Ho<Wl during a>) during u) -> uniq/Bx during u", "result {0 Value}")] // a generic holder
    [InlineData("w: uniq/(obj/(Wl during a)) during u) -> uniq/Bx during u", "result {0 Value}")] // an obj payload
    [InlineData("w: uniq/(Wl during a) during u) -> Option<uniq/Bx during u>", "result {0 Value}")] // the result in a Case payload
    [InlineData("w: uniq/(Wl during a) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")] // the price
    [InlineData("w: uniq/(Wl during a) during t, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")] // its way out: an Origin of its own
    [InlineData("w: ref/(Wl during a) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")] // a shared borrow of the holder, in its own mode
    [InlineData("w: uniq/(Vl during a) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {0 Value, 1 Value}")] // a Loan of either mode
    [InlineData("w: uniq/(Wl during a) during u, y: uniq/Bx during a) -> uniq/Bx during a", "result {1 Value}")] // the holder's slot Origin ties nothing to the holder
    [InlineData("w: Wl during a, y: uniq/Bx during a) -> uniq/Bx during a", "result {1 Value}")] // nor from a holder by value
    [InlineData("it: uniq/(ArrayUniqIterator<Wl during a> during t) during u) -> uniq/Bx during t", "result {0 Content}")] // the holder's borrow, taken whole: what a read gives
    [InlineData("o: uniq/Option<uniq/(Wl during a) during t> during u, y: uniq/Bx during t) -> uniq/Bx during t", "result {0 Content, 1 Value}")] // its price
    [InlineData("h: ref/(uniq/(Wl during a) during t) during u, y: uniq/Bx during t) -> uniq/Bx during t", "result {1 Value}")] // past a shared layer nothing exclusive is taken
    [InlineData("h: ref/(ref/(Wl during a) during t) during u) -> uniq/Bx during t", "result {0 Content}")] // a shared borrow of the holder is Copied out of any layer
    [InlineData("h: uniq/(ref/(Wl during a) during t) during u) -> uniq/Bx during t", "result {0 Content}")]
    [InlineData("h: ref/(ref/(ref/(Wl during a) during t) during v) during u) -> uniq/Bx during t", "result {0 Content}")] // past several shared layers
    [InlineData("it: uniq/(ArrayIterator<Wl during a> during t) during u) -> uniq/Bx during t", "result {0 Content}")]
    [InlineData("h: ref/(ref/(Wl during a) during t) during u, y: uniq/Bx during t) -> uniq/Bx during t", "result {0 Content, 1 Value}")] // its price
    [InlineData("h: ref/(ref/(Wl during a) during t) during u, y: uniq/Bx during s) -> uniq/Bx during s", "result {1 Value}")] // its way out
    [InlineData("h: ref/(ref/(Wl during a) during t) during u, y: uniq/Bx during a) -> uniq/Bx during a", "result {1 Value}")] // the holder's slot Origin, through a borrow held
    [InlineData("w: uniq/(Gl during a) during u) -> uniq/Bx during u", "result {0 Value}")] // an owning raw layer behind a reference: a guard
    [InlineData("w: uniq/(Gl during a) during u) -> ref/Bx during u", "result {0 Value}")]
    [InlineData("w: uniq/(rc/(Gl during a)) during u) -> uniq/Bx during u", "result {0 Value}")] // and behind a handle
    [InlineData("w: uniq/(Gl during a) during t, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")] // its way out
    [InlineData("w: uniq/(ref/Array<i64> during a) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")] // a reference whose Type shows its Places
    [InlineData("w: uniq/(UniqSlice<i64> during a) during u, y: uniq/Bx during u) -> uniq/Bx during u", "result {1 Value}")] // a view's Places are its elements
    public void ALoanFieldTiesABorrowOfAnyTypeToTheBorrowOfItsHolder(string signature, string expected)
        => Assert.Equal(expected, Declared(Bind(SharedLayer + Lenders + LoanHolders + "func f(" + signature + " => $abort(\"x\")\n"), "f").Split(", store")[0]);

    // The same rule at a position (SPEC 5.7 Calls: through `during self` a call may store what the holder's Type admits, an Origin bound):
    // a result whose `during self` storage `x` reaches by its Origin can hold `x`'s own value, so `make` keeps it by Value; without the
    // raw layer, Content (PLAN G415's review B1). Fails on dev a788e14d5: `{0 Content, 1 Value}` with the layer.
    [Theory]
    [InlineData("raw/u8 during self", "null", "result {0 Value, 1 Value}")]
    [InlineData("i32", "0", "result {0 Content, 1 Value}")]
    public void AResultHoldingRawStorageCanHoldAnInputOfAnyType(string buffer, string initial, string expected)
    {
        var c = Bind($"struct H {{a}}\n    public var r: ref/i32 during a\n    public var buffer: {buffer}\n" +
            $"    public init(r: ref/i32 during a)\n        self.r = r\n        self.buffer = {initial}\n" +
            "func make(x: ref/i64 during a, y: ref/i32 during a) -> H during a => H.init(y)\n");
        Assert.Equal(expected, Declared(c, "make"));
    }

    // SPEC 15.6.4 ("a part it holds by value"), 5.7, 15.3.5 (PLAN G2555): an owning raw layer's content is stored content of the value
    // holding the layer wherever the layer sits, a Field, a Tuple or fixed-array element there or a Tuple Case payload, so `mk`, whose
    // result can hold that content's borrow, keeps a by-value `s` by Value, and growing the array the borrow points into conflicts while the
    // result lives; the valid twin uses the result first. The Field is the guard. Fail-before on 4bb46f279: each other position kept `s`
    // only as a read (`0 Content`) and its invalid form was accepted (natively it printed 77 for 5).
    [Theory]
    [InlineData(OwningStruct + "raw/(ref/i32 during a) during self" + OwningInit + "q\n", "H.init(x: arr[0]@ref)", "    unsafe => return *(s.p)\n", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData(OwningStruct + "raw/(ref/i32 during a) during self" + OwningInit + "q\n", "H.init(x: arr[0]@ref)", "    unsafe => return *(s.p)\n", "let k = r@follow\n    arr.append(7)", "")]
    [InlineData(OwningStruct + "(raw/(ref/i32 during a) during self, i32)" + OwningInit + "(q, 0)\n", "H.init(x: arr[0]@ref)", "    unsafe => return *(s.p.0)\n", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData(OwningStruct + "(raw/(ref/i32 during a) during self, i32)" + OwningInit + "(q, 0)\n", "H.init(x: arr[0]@ref)", "    unsafe => return *(s.p.0)\n", "let k = r@follow\n    arr.append(7)", "")]
    [InlineData(OwningStruct + "[1 of raw/(ref/i32 during a) during self]" + OwningInit + "[q]\n", "H.init(x: arr[0]@ref)", "    unsafe => return *(s.p[0])\n", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData(OwningStruct + "[1 of raw/(ref/i32 during a) during self]" + OwningInit + "[q]\n", "H.init(x: arr[0]@ref)", "    unsafe => return *(s.p[0])\n", "let k = r@follow\n    arr.append(7)", "")]
    [InlineData(OwningEnum, "slot(arr[0]@ref)", OwningMatch, "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData(OwningEnum, "slot(arr[0]@ref)", OwningMatch, "let k = r@follow\n    arr.append(7)", "")]
    public void AnOwningLayersContentIsHeldAtEveryPosition(string holder, string value, string read, string use, string records)
    {
        var declarations = holder + "func mk(s: H during a, w: ref/i32 during a) -> ref/i32 during a\n" + read;
        Assert.Equal("result {0 Value, 1 Value}, store 0: own {}, reached {0 Value, 1 Value}", Declared(Bind(declarations), "mk"));
        Assert.Equal(records, MirBorrowsTest.Records(declarations + $"func g()\n    var j: i32 = 9\n    var arr: Array<i32> = [5, 6]\n    let r = mk({value}, j@ref)\n    {use}\npublic func main() => ()\n"));
    }

    // The same rule per holding instance (SPEC 5.2.1 Calls, row 13; PLAN G2555, its review's B1): a `during self` layer admits its holder's
    // Type arguments, Cg's U besides its pointee, so a by-value `s` holding Bg's and Cg's layers, one Type at Bg<X> and Cg<X, Y>, keeps
    // what Cg's admits in either order, as Cg alone does: the walk's state names the holder where its Type holds such a layer (HoldsHolder).
    // `mk` returns `w`. Fail-before on 8aac78f31: the `Bg Cg` rows, Field and Tuple, kept `s` only as a read (`0 Content`; natively 77 for 5,
    // the review's `dd-n-two-F-i`); on 4bb46f279 every Tuple row did.
    [Theory]
    [InlineData("raw/T during self", "Q", "Bg Cg", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData("raw/T during self", "Q", "Bg Cg", "let k = r@follow\n    arr.append(7)", "")]
    [InlineData("raw/T during self", "Q", "Cg Bg", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData("raw/T during self", "Q", "Cg", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData("(raw/T during self, i32)", "(Q, 0)", "Bg Cg", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData("(raw/T during self, i32)", "(Q, 0)", "Bg Cg", "let k = r@follow\n    arr.append(7)", "")]
    [InlineData("(raw/T during self, i32)", "(Q, 0)", "Cg Bg", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    [InlineData("(raw/T during self, i32)", "(Q, 0)", "Cg", "arr.append(7)\n    let k = r@follow", "CallActivationConflict_Kd arr.append(7)")]
    public void WhatAnOwningLayerAdmitsIsItsHoldersInEveryOrder(string field, string value, string order, string use, string records)
    {
        var holders = new Dictionary<string, (string Type, string Value)>
        {
            ["Bg"] = ("Bg<ref/i32 during a>", "Bg<ref/i32>.init(x: j@ref)"), ["Cg"] = ("Cg<ref/i32 during a, ref/i32 during b>", "Cg<ref/i32, ref/i32>.init(x: j@ref, y: arr[0]@ref)"),
        };
        var names = order.Split(' ');
        var (input, argument) = names.Length == 1 ? holders[names[0]] : ($"({string.Join(", ", names.Select(x => holders[x].Type))})", $"({string.Join(", ", names.Select(x => holders[x].Value))})");
        var declarations = $"struct Bg<T>\n    internal let p: {field}\n    public init(x: T)\n        unsafe\n            let q = Raw.allocate<T>(1)\n" +
            $"            Raw.initialize(q, x@move)\n            self.p = {value.Replace("Q", "q", StringComparison.Ordinal)}\nstruct Cg<T, U>\n    internal let p: {field}\n" +
            "    public init(x: T, y: U)\n        unsafe\n            let q = Raw.allocate<U>(1)\n            Raw.initialize(q, y@move)\n" +
            $"            self.p = {value.Replace("Q", "q@raw/T", StringComparison.Ordinal)}\nfunc mk(s: {input}, w: ref/i32 during b) -> ref/i32 during b => w\n";
        Assert.Equal("result {0 Value, 1 Value}", Declared(Bind(declarations), "mk"));
        Assert.Equal(records, MirBorrowsTest.Records(declarations + $"func g()\n    var j: i32 = 9\n    var arr: Array<i32> = [5, 6]\n    let r = mk({argument}, j@ref)\n    {use}\npublic func main() => ()\n"));
    }

    // An owning layer's content is a part the holder holds by value beside the layer (SPEC 5.7; PLAN G2555): its Origin stands in H's Type, so
    // f relates it to slot's at every depth (ANestIsDecidedAtEveryDepth).
    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    public void AnOwningLayersContentIsHeldAtEveryDepth(int levels)
        => Assert.Equal("ComparisonLoanConflict_Kd x = 3", NestRecords(OwningStruct + "raw/(ref/i32 during a) during self" + OwningInit + "q\n", string.Concat(Enumerable.Repeat("(i32, ", levels)) + "H during q" + new string(')', levels)));

    // SPEC 15.6, 15.6.4, 15.3.5: an input written through an exclusive or raw layer, also one an owned aggregate holds (an invariant slot),
    // is an output; another input whose Origin outlives the written positions is stored there, the target's own content too. An exclusive
    // input with no Origin below its layer stores nothing. What lies behind a shared layer reached before a writable slot is only read
    // (SPEC 15.6.2: a shared input, an rc payload held by value), a raw pointer read past it included (SPEC 5.7, 8.11.4 rule 1; the
    // expectation the SPEC revision R4-M95 changed: `ref/(raw/…)` stores nothing); a value stored into a writable slot brings its whole
    // Type, so an Origin below an rc or arc layer there, or below a pair layer admitting only them, is stored (DECISIONS BU-1). A raw
    // input's own pointee retains it as a read through it, never its own value (SPEC 15.6.4 as DECISIONS R4-M116 revised it), as a
    // by-value input's own exclusive referent does (`Cell`'s `item` cannot hold the Cell; DECISIONS R4-M154).
    [Theory]
    [InlineData("func f(dst: uniq/(ref/i32 during q), v: ref/i32 during q) => dst@follow = v", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("func f(dst: uniq/i32, v: ref/i32) => dst@follow = v@follow", "")]
    [InlineData("func f(dst: ref/(ref/i32 during q), v: ref/i32 during q) -> i32 => v@follow", "")]
    [InlineData("func f<T>(dst: uniq/T, value: T) => dst@follow = value@move", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("func f<T>(storage: raw/T, value: T) => ()", "")]
    [InlineData("func f(storage: ref/(raw/(ref/i32 during q)), v: ref/i32 during q) => ()", "")]
    [InlineData(Cell + "func f(dst: Cell<ref/i32 during q>, v: ref/i32 during q) => ()", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(Cell + "func f(dst: ref/Cell<ref/i32 during q>, v: ref/i32 during q) => ()", "")]
    [InlineData(Box + "func f(dst: uniq/(rc/B<ref/i32 during q>), v: rc/B<ref/i32 during q>) => dst@follow = v@move", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(Box + "func f(dst: uniq/(arc/B<ref/i32 during q>), v: ref/i32 during q) => ()", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(Cell + Box + "func f(dst: Cell<rc/B<ref/i32 during q>>, v: rc/B<ref/i32 during q>) => ()", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(Box + "func f<s/T>(dst: uniq/Option<s/B<ref/i32 during q>>, v: ref/i32 during q)\n    s is rc or arc\n    return", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(Cell + "func f(dst: rc/Cell<ref/i32 during q>, v: ref/i32 during q) => ()", "")]
    [InlineData(Box + "func f(dst: ref/(rc/B<ref/i32 during q>), v: rc/B<ref/i32 during q>) => ()", "")]
    [InlineData(Phantom + "func f(dst: uniq/Ph<ref/i32 during q>, v: ref/i32 during q) => ()", "store 0: own {0 Content, 1 Content}, reached {}")]
    [InlineData("func f(dst: uniq/Text.HeapBuffer, p: raw/u8) => ()", "store 0: own {1 Value}, reached {}")]
    [InlineData("func f(dst: uniq/Text.HeapBuffer, v: ref/u8) => ()", "")]
    public void ExclusiveInputsAreStores(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 4.9, 15.6.4 (G416 row 9): `(K, V)` is a Dictionary's stored entry, so a borrow of it or a Slice of them holds within the Dictionary,
    // and clearing it under a live one conflicts; dev's acceptance was the false one. Each valid twin uses it first.
    [Theory]
    [InlineData("-> ref/(i32, i64) during d", "let k = r@follow\n    d.clear()", "result {0 Value}", "")]
    [InlineData("-> ref/(i32, i64) during d", "d.clear()\n    let k = r@follow", "result {0 Value}", "CallActivationConflict_Kd d.clear()")]
    [InlineData("-> Slice<(i32, i64)> during d", "let k = r.length\n    d.clear()", "result {0 Value}", "")]
    [InlineData("-> Slice<(i32, i64)> during d", "d.clear()\n    let k = r.length", "result {0 Value}", "CallActivationConflict_Kd d.clear()")]
    public void ADictionarysEntryHoldsWithinIt(string result, string use, string row, string records)
    {
        var entry = $"func entry(d: ref/Dictionary<i32, i64>) {result} => $abort(\"x\")\n";
        Assert.Equal(row, Declared(Bind(entry), "entry"));
        var form = entry + $"func g()\n    var d: Dictionary<i32, i64> = [:]\n    let r = entry(d@ref)\n    {use}\npublic func main() => ()\n";
        Assert.Equal(records, MirBorrowsTest.Records(form));
    }

    // SPEC 15.6, 15.6.4: the signature and the Type arguments of a call alone say where Loans go, however deep a Type nests. d's innermost borrow
    // and slot's have one Origin, `q`, so x's Loan is in slot after f's call, and `x = 3` conflicts before slot's use. The levels are those
    // about Binding's bound of 32 entries, a Dictionary level counting two (the owner's O-47 (b)), past which its own record of f is the Limit.
    [Theory]
    [InlineData("Dictionary<i32, ", ">", 16)]
    [InlineData("Dictionary<i32, ", ">", 17)]
    [InlineData("Dictionary<i32, ", ">", 32)]
    [InlineData("Dictionary<i32, ", ">", 33)]
    [InlineData("(i32, ", ")", 32)]
    [InlineData("(i32, ", ")", 33)]
    public void ANestIsDecidedAtEveryDepth(string open, string close, int levels)
        => Assert.Equal("ComparisonLoanConflict_Kd x = 3", NestRecords(string.Empty, string.Concat(Enumerable.Repeat(open, levels)) + "ref/i32 during q" + string.Concat(Enumerable.Repeat(close, levels))));

    // PLAN G571 (SPEC 15.6.4): what lies below a part does not depend on the route that meets it first: the input fold, which stops at the
    // bound, enters a part at the shallowest depth it is met at (Enters; `Store`, StoreUse), and the hold fit, which has none (G408B-9 R1),
    // enters each part once (`Through`, ThroughUse). Each Field is P at its depth: `long` 30 Tuple levels down, where P's borrow lies past
    // the bound, `mid` 20 and `short` 0, within it; Field order decides nothing. Each valid twin writes nothing while the borrow is used.
    [Theory]
    [InlineData("long short", "Store", "    x = 3\n", "ComparisonLoanConflict_Kd x = 3")]
    [InlineData("short long", "Store", "    x = 3\n", "ComparisonLoanConflict_Kd x = 3")]
    [InlineData("long short", "Store", "", "")]
    [InlineData("long short", "Through", "    r = make(x@ref)\n", "ComparisonLoanConflict_Kd r = make(x@ref)")]
    [InlineData("short long", "Through", "    r = make(x@ref)\n", "ComparisonLoanConflict_Kd r = make(x@ref)")]
    [InlineData("long mid", "Through", "    r = make(x@ref)\n", "ComparisonLoanConflict_Kd r = make(x@ref)")]
    [InlineData("long short", "Through", "", "")]
    public void APartIsWalkedAtTheShallowestDepthItIsMetAt(string fields, string use, string write, string records)
    {
        var levels = new Dictionary<string, int> { ["long"] = 30, ["mid"] = 20, ["short"] = 0 };
        var shapes = "struct P {s}\n    public var tag: (i32, (i32, (i32, (i32, (i32, ref/i32 during s)))))\nstruct R {s}\n" + string.Concat(fields.Split(' ').Select(
            x => $"    public var {x}: {string.Concat(Enumerable.Repeat("(i32, ", levels[x]))}P during s{new string(')', levels[x])}\n"));
        Assert.Equal(records, MirBorrowsTest.Records(shapes + (use == "Store" ? StoreUse : ThroughUse).Replace("{write}", write, StringComparison.Ordinal) + "public func main() => ()\n"));
    }

    // PLAN G571, the handed-callable walk (TyCtxt.Handed; SPEC 15.6.4: a callable an input holds is handed to the callee's body): `h` holds
    // CB's callable on two routes, `f30` (the Function Type 34 entries down, past HandedBound) and `f0` (4 down); the deep Field first
    // decides nothing. The handed callable takes a raw value, which carries no Loan and reaches no holder (SPEC 5, S1-h18; S2-h5), so
    // `w@raw@raw/i32` stored where t reaches keeps no Loan of y, and y's write while t lives is valid in either order (FIRST A3a; it
    // conflicted until then by 15.6 Addresses, w's address carrying y's Loan), as `zok`'s write of z, which no Loan names (the Middle's
    // C-314 twins). The walk's depth is observed by `f30` alone: a callable met only past HandedBound makes the call's contract the
    // Limit (G408B-17, OwnershipDepthLimit_Kd; SPEC 15.6.4's recorded bound), so a walk that left f0's CB at f30's depth would give
    // "f30 f0" that record (ruling 80; a safe argument cannot restore the CLC, since `(ref/i32) -> T` retains nothing of its input in
    // an abstract T).
    [Theory]
    [InlineData("f30 f0", "bad", "")] // I at A4's text (15.6 Addresses: w's address carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
    [InlineData("f0 f30", "bad", "")] // I at A4's text (15.6 Addresses: w's address carries y's Loan into t); V by S1-h18 and S2-h5, FIRST A3a
    [InlineData("f30 f0", "zok", "")]
    [InlineData("f30", "bad", "OwnershipDepthLimit_Kd useH(t@uniq, w@raw@raw/i32, h@move)")]
    public void AHandedCallableIsFoundAtTheShallowestDepthItIsMetAt(string fields, string body, string records)
    {
        var shapes = "struct CB<T>\n    public var x: (i32, (i32, (raw/u8) -> T))\nstruct H<T>\n" + string.Concat(fields.Split(' ').Select(
            x => $"    public var {x}: {string.Concat(Enumerable.Repeat("(i32, ", x == "f30" ? 30 : 0))}CB<T>{new string(')', x == "f30" ? 30 : 0)}\n"));
        var use = body == "bad"
            ? "    var y: i32 = 1\n    var w: ref/i32 = y@ref\n    useH(t@uniq, w@raw@raw/i32, h@move)\n    y = 5\n    consume(t@move)\n"
            : "    var z: i32 = 1\n    useH(t@uniq, z@raw, h@move)\n    consume(t@move)\n    z = 5\n";
        Assert.Equal(records, MirBorrowsTest.Records(
            shapes + "func consume<T>(x: T) => ()\nfunc useH<T>(dst: uniq/T, p: raw/i32, h: H<T>) => ()\n" +
            $"func {body}<T>(x: T, h: H<T>) -> ()\n    var t = x@move\n" + use + "public func main() => ()\n"));
    }

    // The same of a mixed nest (ANestIsDecidedAtEveryDepth): Dictionaries over Tuples, at 32 entries and past them.
    [Theory]
    [InlineData(1, 31)]
    [InlineData(16, 1)]
    [InlineData(1, 30)]
    [InlineData(16, 0)]
    public void AMixedNestIsDecidedAtEveryDepth(int dictionaries, int tuples)
    {
        var leaf = string.Concat(Enumerable.Repeat("(i32, ", tuples)) + "ref/i32 during q" + new string(')', tuples);
        Assert.Equal("ComparisonLoanConflict_Kd x = 3", NestRecords(string.Empty, string.Concat(Enumerable.Repeat("Dictionary<i32, ", dictionaries)) + leaf + new string('>', dictionaries)));
    }

    // SPEC 15.6.4 (G408B-6, G408B-17): `ref/P during q` can hold neither x nor a borrow formed through it, so slot never carries x's Loan
    // and both twins are valid (pr32Ok, pr32OwnOk). The handed-callable walk (TyCtxt.Handed) meets struct P at part 33 over make's result
    // and over f's input and leaves its stored parts past HandedBound; they are i32, so no part it left can carry a Loan or an address, and
    // no call is the Limit of G408B-9 R3. Rule R (SPEC 15.6.4; DECISIONS Q34): x enters at q, W's slot in dst, so slot has its Loan and
    // the write before slot's last use conflicts, whatever a `ref/P` can hold.
    [Theory]
    [InlineData("    let k = slot.a\n    x = 3\n", "")]
    [InlineData("    x = 3\n    let k = slot.a\n", "ComparisonLoanConflict_Kd x = 3")]
    public void AStructPastTheHandedBoundHoldingNoCallableIsAccepted(string tail, string records)
    {
        var nest = string.Concat(Enumerable.Repeat("(i32, ", 32)) + "ref/P during q" + new string(')', 32);
        Assert.Equal(records, MirBorrowsTest.Records(
            "struct P\n    public var a: i32\n    public init(a: i32)\n        self.a = a\n" +
            "struct W {s}\n    public var a: ref/P during s\n    public init(a: ref/P during s)\n        self.a = a\n" +
            $"func make(x: ref/i32 during q) -> {nest} => $abort(\"x\")\nfunc f(dst: uniq/(W during q), d: {nest}) => ()\n" +
            "func g()\n    var x = 1\n    var pr = P.init(a: 1)\n    var slot = W.init(a: pr@ref)\n    var d = make(x@ref)\n    f(slot@uniq, d@move)\n" +
            tail + "public func main() => ()\n"));
    }

    // SPEC 15.6.4, 15.6.6 (G408B-9 R1, R4 (i)): zz's result may retain d's Loan of x in its `ref/i16` part, its i64 `depth` Tuple levels
    // down, so a use of r after `x = 3` conflicts (zz33Bad, accepted by dev: class 1). Each valid twin uses r first, and r's Type has no
    // destruction that may observe a Loan. Past 32 parts A5's own bound (MirTypes.Bound, R4-M153) records the Limit at `var r` (zz33Ok,
    // the same program as zzp-zz33Ok, and zz34Ok): resource rows for the Middle's RP17. The Middle's unit beside U-B5 (Destruction and
    // AnyPart.Deep answering Deep only where they would enter a part's components) is predicted to accept zz33Ok (Q13 class 3) and keep
    // the limit at zz34Ok.
    [Theory]
    [InlineData(32, "    let k = r.0\n    x = 3\n", "")]
    [InlineData(33, "    let k = r.0\n    x = 3\n", "OwnershipDepthLimit_Kd var r = zz(d@move)")]
    [InlineData(34, "    let k = r.0\n    x = 3\n", "OwnershipDepthLimit_Kd var r = zz(d@move)")]
    [InlineData(33, "    x = 3\n    let k = r.0\n", "ComparisonLoanConflict_Kd x = 3")]
    public void AResultRetainsItsInputsBorrowPastTheBound(int depth, string tail, string records)
    {
        var result = "(ref/i16 during q, " + string.Concat(Enumerable.Repeat("(i32, ", depth - 1)) + "i64" + new string(')', depth);
        Assert.Equal(records, MirBorrowsTest.Records(
            $"func make(x: ref/i32 during q) -> (ref/i32 during q, i64) => $abort(\"x\")\nfunc zz(d: (ref/i32 during q, i64)) -> {result} => $abort(\"x\")\n" +
            "func g()\n    var x = 1\n    var d = make(x@ref)\n    var r = zz(d@move)\n" + tail + "public func main() => ()\n"));
    }

    // SPEC 15.6.4 (G408B-17): zz's result has d's Origin `q`, so r carries x's Loan, whatever d holds beside it: `x = 3` conflicts before r's use
    // (zzIn33Bad) and is valid after it (zzIn33Ok). d's i64 lies 34 entries down, past StorageBound, so zz's own record is Deep; no record of a
    // body rests on it.
    [Theory]
    [InlineData("    x = 3\n    let k = r.0\n", "ComparisonLoanConflict_Kd x = 3")]
    [InlineData("    let k = r.0\n    x = 3\n", "")]
    public void AnInputsPartPastTheBoundDecidesNoRelation(string tail, string records)
    {
        var nest = string.Concat(Enumerable.Repeat("(i32, ", 33)) + "i64" + new string(')', 33);
        var source = $"func make(x: ref/i32 during q) -> (ref/i32 during q, {nest}) => $abort(\"x\")\n" +
            $"func zz(d: (ref/i32 during q, {nest})) -> (ref/i16 during q, i64) => $abort(\"x\")\n" +
            "func g()\n    var x = 1\n    var d = make(x@ref)\n    var r = zz(d@move)\n" + tail + "public func main() => ()\n";
        Assert.StartsWith("deep", Declared(Bind(source), "zz"), StringComparison.Ordinal);
        Assert.Equal(records, MirBorrowsTest.Records(source));
    }

    // SPEC 15.6.4 (G408B-17): zz's result has e's Origin `q`, so r carries x's Loan: `x = 3` conflicts before r's use (zzDecidedBad) and is valid
    // after it (zzDecidedOk). d's part past StorageBound, for which zz's own record is Deep, adds no record.
    [Theory]
    [InlineData("    x = 3\n    let k = r.0\n", "ComparisonLoanConflict_Kd x = 3")]
    [InlineData("    let k = r.0\n    x = 3\n", "")]
    public void ADeepPartBesideADecidedRowAddsNoRecord(string tail, string records)
    {
        var nest = string.Concat(Enumerable.Repeat("(i32, ", 33)) + "i64" + new string(')', 33);
        var source = $"func make(y: ref/bool during q) -> (ref/bool during q, {nest}) => $abort(\"x\")\n" +
            $"func zz(d: (ref/bool during q, {nest}), e: ref/i32 during q) -> (ref/i32 during q, i64) => $abort(\"x\")\n" +
            "func g()\n    var x = 1\n    var y = false\n    var d = make(y@ref)\n    var r = zz(d@move, x@ref)\n" + tail +
            "public func main() => ()\n";
        Assert.StartsWith("deep", Declared(Bind(source), "zz"), StringComparison.Ordinal);
        Assert.Equal(records, MirBorrowsTest.Records(source));
    }

    // SPEC 15.6.4, 15.6.6, IMPL 21.3.2 (G408B-10, G408B-11): beside a growing family, each level a new instance (D0<Box<T>> under D0<T>), the
    // calls are decided by their Origins, and none records a limit: a write before r's later use conflicts (the first and the third row), one
    // after it does not (their twins). What stays is each local's own: the generation limit where it holds the family, and the depth limit
    // where its destruction, which no walk finishes, would decide a write (r holds x's Loan at `x = 3`) or meets a borrow of it (x).
    [Theory]
    [InlineData(
        "struct W {s}\n    public var d: D0<S>\n    public var a: ref/i32 during s\nfunc make(x: ref/i32 during q) -> W during q => $abort(\"x\")\n" +
        "func g()\n    var x = 1\n    var r = make(x@ref)\n    x = 3\n    let k = r.a\n",
        "GenerationResourceLimit_Kd var r = make(x@ref); ComparisonLoanConflict_Kd x = 3")]
    [InlineData(
        "struct W {s}\n    public var d: D0<S>\n    public var a: ref/i32 during s\nfunc make(x: ref/i32 during q) -> W during q => $abort(\"x\")\n" +
        "func g()\n    var x = 1\n    var r = make(x@ref)\n    let k = r.a\n    x = 3\n",
        "GenerationResourceLimit_Kd var r = make(x@ref); OwnershipDepthLimit_Kd var r = make(x@ref)")] // The limit is the destruction walk's own (IMPL 21.3.2), not the call's.
    [InlineData(
        "func make(x: uniq/(D0<S>, i32) during q) -> ref/i32 during q => $abort(\"x\")\n" +
        "func g(v: (D0<S>, i32))\n    var x = v@move\n    var r = make(x@uniq)\n    x.1 = 3\n    let k = r@follow\n",
        "GenerationResourceLimit_Kd var x = v@move; OwnershipDepthLimit_Kd var x = v@move; ComparisonLoanConflict_Kd x.1 = 3")]
    [InlineData(
        "func make(x: uniq/(D0<S>, i32) during q) -> ref/i32 during q => $abort(\"x\")\n" +
        "func g(v: (D0<S>, i32))\n    var x = v@move\n    var r = make(x@uniq)\n    let k = r@follow\n    x.1 = 3\n",
        "GenerationResourceLimit_Kd var x = v@move; OwnershipDepthLimit_Kd var x = v@move")]
    public void ACallBesideAGrowingFamilyRecordsNoLimitOfItsOwn(string form, string records)
        => Assert.Equal(records, MirBorrowsTest.Records(
            "contract C\nstruct Box<T>\n    T is C\n    Self is C\nstruct D0<T>\n    T is C\n    let next: Array<D0<Box<T>>>\nstruct S\n    Self is C\n" +
            form + "public func main() => ()\n"));

    // SPEC 15.3.5, 15.2.3, 15.6.4 (G416 D'): a Field-less generic stores no T, its Type argument a dependency that implies no Loan, so a
    // call stores nothing there: phantomOk is valid and x's write is free; its twin stores T, so storedBad's write conflicts while h lives.
    // Rule R (SPEC 15.6; DECISIONS Q34): a value carries the Loans of "its layers, its slots and its Type arguments .. What a declaration does with a
    // slot or an argument is not asked", so phantomOk's write conflicts too.
    [Theory]
    [InlineData("phantomOk", "func phantomOk()\n    var x = 1\n    var p = Ph<ref/i32>.init()\n    keep(p@uniq, x@ref)\n    x = 3\n    let k = p@ref\n", "ComparisonLoanConflict_Kd x = 3")]
    [InlineData(
        "storedBad",
        "func storedBad()\n    var x = 1\n    var y = 2\n    var h = Hd<ref/i32>.init(y@ref)\n    keepH(h@uniq, x@ref)\n    x = 3\n    let k = h@ref\n",
        "ComparisonLoanConflict_Kd x = 3")]
    public void ATypeArgumentAFieldLessGenericDoesNotStoreKeepsNoLoan(string name, string form, string expected)
        => Assert.Equal(expected, name.Length == 0 ? string.Empty : HoldingRecords(form));

    // Guards of dev's answer at a HeapBuffer, which takes its declared Fields until G-1 judges SPEC 22.9 (G416): a call may store a raw input
    // there as in a raw Field (heapRawKept beside slotBad), and the buffer's own borrow conflicts (heapBytesBad). A raw value carries no
    // Loan (SPEC 5, S1-h18; S2-h5), so the stored `r@follow@raw` keeps no Loan of x and both stores are valid (FIRST A3a; each conflicted
    // at `x = 2` until then: p carried x's Loan, which 5.2.1's retained dependencies kept in the storage).
    [Theory]
    [InlineData("func heapRawKept()\n    var h = Text.heap(8)\n    var x: u8 = 1\n    let r = x@uniq\n    let p = r@follow@raw\n    put(h@uniq, p)\n    x = 2\n    let k = h@ref\n", "")] // I at A4's text (p carries x's Loan, kept in h by 5.2.1's retained dependencies); V by S1-h18 and S2-h5, FIRST A3a
    [InlineData("func slotBad()\n    var s = Slot.init()\n    var x: u8 = 1\n    let r = x@uniq\n    let p = r@follow@raw\n    s.put(p)\n    x = 2\n    let k = s@ref\n", "")] // I at A4's text (p carries x's Loan, kept in s by 5.2.1's retained dependencies); V by S1-h18 and S2-h5, FIRST A3a
    [InlineData("func heapBytesBad()\n    var h = Text.heap(8)\n    let b = h.bytes()\n    h.clear()\n    let n = b.length\n", "CallActivationConflict_Kd h.clear()")]
    public void AHeapBufferHoldsByItsDeclaredFields(string form, string expected)
        => Assert.Equal(expected, HoldingRecords(form));

    // SPEC 15.6.4 (G416 C): Start, End, BufferFull and InvalidUtf8 declare no storage, so no borrow forms within them and a result during one
    // holds no part of it. Dev's false rejection goes; a struct with a Field keeps its conflict.
    // Rule R (SPEC 15.6.4; DECISIONS Q34), "the signature and the Type arguments of the call alone say where Loans go .. whether or not its body
    // does it or could": w stands at dst's Origin, so each row conflicts; the summary's own answer (`row`) stays what it was.
    [Theory]
    [InlineData("End", "-> ref/i32 during dst", "w@follow", "result {0 Content}")]
    [InlineData("End", "-> Slice<i32> during dst", "w.length", "result {0 Content}")]
    [InlineData("Start", "-> ref/i32 during dst", "w@follow", "result {0 Content}")]
    [InlineData("BufferFull", "-> ref/i32 during dst", "w@follow", "result {0 Content}")]
    [InlineData("Text.InvalidUtf8", "-> ref/i32 during dst", "w@follow", "result {0 Content}")]
    [InlineData("Mark", "-> ref/i32 during dst", "w@follow", "result {0 Value}")]
    public void AnEmptyStructHoldsNothing(string type, string result, string use, string row)
    {
        var form = "struct Mark\n    Self is Copy\n    public var n: i32\n    public init() => self.n = 0\n" +
            $"func f(dst: ref/{type}) {result} => $abort(\"x\")\n";
        Assert.Equal(row, Declared(Bind(form), "f"));
        Assert.Equal("ComparisonLoanConflict_Kd v = m", MirBorrowsTest.Records(form + $"func g(m: {type})\n    var v = m\n    let w = f(v@ref)\n    v = m\n    let k = {use}\npublic func main() => ()\n"));
    }

    // SPEC 4.1, 15.6.3, 15.6.4 (G810): a constant length 0 holds no element (HoldFlags.Empty), so `*b` has no S Place and `.0` cannot hold a
    // borrow formed through b: each Ok row's `inspect` is free, after an instantiation or a Constant too, where each twin of length 1 keeps
    // b's exclusive Loan. A view's run is held also when empty (4.8.1), at the Empty part's own level only: rvSliceBad and
    // rvSliceInnerEmptyBad keep the Loan, and vSliceEmptyOk's `[2 of S]` lies in no element.
    // Rule R (SPEC 15.6.2, 15.6.4; DECISIONS Q34): whether a borrow can be formed there is not asked. b's own Origin and the q inside it are one, so t
    // carries an exclusive Loan of itself and is more than the shared reference that "copying or so borrowing" excepts: each Ok row conflicts too.
    [Theory]
    [InlineData("func f(b: uniq/(ref/S during q, [0 of S]) during q) => ()\nfunc zTupOk(x: S, a: [0 of S])\n    var t: (ref/S, [0 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f(b: uniq/(ref/S during q, [1 of S]) during q) => ()\nfunc zTupBad(x: S, a: [1 of S])\n    var t: (ref/S, [1 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f(b: uniq/(ref/S during q, [0 of [2 of S]]) during q) => ()\nfunc zNestOk(x: S, a: [0 of [2 of S]])\n    var t: (ref/S, [0 of [2 of S]]) = (x@ref, a@move)\n")]
    [InlineData("func f(b: uniq/(ref/S during q, [1 of [2 of S]]) during q) => ()\nfunc zNestBad(x: S, a: [1 of [2 of S]])\n    var t: (ref/S, [1 of [2 of S]]) = (x@ref, a@move)\n")]
    [InlineData("func f(b: uniq/(ref/S during q, [2 of [0 of S]]) during q) => ()\nfunc zInnerOk(x: S, a: [2 of [0 of S]])\n    var t: (ref/S, [2 of [0 of S]]) = (x@ref, a@move)\n")]
    [InlineData("func f(b: uniq/(ref/S during q, [2 of [1 of S]]) during q) => ()\nfunc zInnerBad(x: S, a: [2 of [1 of S]])\n    var t: (ref/S, [2 of [1 of S]]) = (x@ref, a@move)\n")]
    [InlineData("func f(b: uniq/(ref/S during q, [(Dim.Zero) of S]) during q) => ()\nfunc zConstOk(x: S, a: [0 of S])\n    var t: (ref/S, [0 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f(b: uniq/(ref/S during q, [(Dim.One) of S]) during q) => ()\nfunc zConstBad(x: S, a: [1 of S])\n    var t: (ref/S, [1 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f<T>(b: uniq/(ref/T during q, [0 of T]) during q) => ()\nfunc zGenOk(x: S, a: [0 of S])\n    var t: (ref/S, [0 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f<T>(b: uniq/(ref/T during q, [1 of T]) during q) => ()\nfunc zGenBad(x: S, a: [1 of S])\n    var t: (ref/S, [1 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f<T>(b: uniq/(ref/S during q, T) during q) => ()\nfunc rvGenTOk(x: S, a: [0 of S])\n    var t: (ref/S, [0 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f<T>(b: uniq/(ref/S during q, T) during q) => ()\nfunc rvGenTBad(x: S, a: [1 of S])\n    var t: (ref/S, [1 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f<length N>(b: uniq/(ref/S during q, [N of S]) during q) => ()\nfunc zLenOk(x: S, a: [0 of S])\n    var t: (ref/S, [0 of S]) = (x@ref, a@move)\n")]
    [InlineData("func f<length N>(b: uniq/(ref/S during q, [N of S]) during q) => ()\nfunc zLenBad(x: S, a: [1 of S])\n    var t: (ref/S, [1 of S]) = (x@ref, a@move)\n")]
    [InlineData("struct H {q}\n    public var r: ref/S during q\n    public var z: [0 of S]\nfunc f(b: uniq/H{h} during q)\n    origin h.q == q\n    _ = 0\nfunc zFieldOk(h: H{p})\n    var t = h@move\n")]
    [InlineData("struct H {q}\n    public var r: ref/S during q\n    public var z: [1 of S]\nfunc f(b: uniq/H{h} during q)\n    origin h.q == q\n    _ = 0\nfunc zFieldBad(h: H{p})\n    var t = h@move\n")]
    [InlineData("func f(b: uniq/(Slice<S> during q, [0 of [2 of S]]) during q) => ()\nfunc vSliceEmptyOk(v: Slice<S>, a: [0 of [2 of S]])\n    var t: (Slice<S>, [0 of [2 of S]]) = (v@move, a@move)\n")]
    [InlineData("func f(b: uniq/(Slice<S> during q, [1 of [2 of S]]) during q) => ()\nfunc vSliceInnerBad(v: Slice<S>, a: [1 of [2 of S]])\n    var t: (Slice<S>, [1 of [2 of S]]) = (v@move, a@move)\n")]
    [InlineData("func f(b: uniq/(Slice<S> during q, [0 of S]) during q) => ()\nfunc rvSliceBad(v: Slice<S>, a: [0 of S])\n    var t: (Slice<S>, [0 of S]) = (v@move, a@move)\n")]
    [InlineData("func f(b: uniq/(Slice<S> during q, [2 of [0 of S]]) during q) => ()\nfunc rvSliceInnerEmptyBad(v: Slice<S>, a: [2 of [0 of S]])\n    var t: (Slice<S>, [2 of [0 of S]]) = (v@move, a@move)\n")]
    public void AZeroLengthArrayHoldsNoPlace(string form)
        => Assert.Equal("ComparisonLoanConflict_Kd t@ref", MirBorrowsTest.Records(ZeroShapes + form + ZeroCall + "public func main() => ()\n"));

    // SPEC 4.3.3 (G810): an Empty element keeps its Loans, so a value a call may store there (zWrite: `b@follow = [0 of s]`) or return
    // (zPass) carries the argument's Loan, and the write of x conflicts while the array lives.
    // zWrite's b and its element share q, so a carries an exclusive Loan of itself too. A Copy value that stores a shared reference and may hold no
    // exclusive one counts as that reference (SPEC 15.6.2), so `a@ref` is free; cCopy's Tuple too, but where e, used later, may write a (cCopyBad).
    // rReserve's second `a@uniq` is no shared Borrow of the reference: a call reservation is an exclusive one that is delayed (SPEC 15.6.7).
    [Theory]
    [InlineData("func f(b: uniq/[0 of ref/i32 during q] during q, s: ref/i32 during q) => ()\nfunc zWriteBad()\n    var x = 1\n    var a: [0 of ref/i32] = []\n    f(a@uniq, x@ref)\n    x = 3\n    inspect(a@ref)\n", "ComparisonLoanConflict_Kd x = 3")]
    [InlineData("func f(b: uniq/[0 of ref/i32 during q] during q, s: ref/i32 during q) => ()\nfunc zWriteOk()\n    var x = 1\n    var a: [0 of ref/i32] = []\n    f(a@uniq, x@ref)\n    inspect(a@ref)\n    x = 3\n", "")]
    [InlineData("func pass(a: [0 of ref/i32 during p]) -> [0 of ref/i32 during p] => a@move\nfunc zPassBad()\n    var x = 1\n    let r = pass([0 of x@ref])\n    x = 2\n    inspect(r@ref)\n", "ComparisonLoanConflict_Kd x = 2")]
    [InlineData("func pass(a: [0 of ref/i32 during p]) -> [0 of ref/i32 during p] => a@move\nfunc zPassOk()\n    var x = 1\n    let r = pass([0 of x@ref])\n    inspect(r@ref)\n    x = 2\n", "")]
    [InlineData("func g(b: uniq/(ref/i32 during q, i32) during q) -> uniq/(ref/i32 during q, i32) during q => b\nfunc cCopyOk()\n    let z = 2\n    var a = (z@ref, 1)\n    let e = g(a@uniq)\n    let c = a\n    inspect(c@ref)\n", "")]
    [InlineData("func g(b: uniq/(ref/i32 during q, i32) during q) -> uniq/(ref/i32 during q, i32) during q => b\nfunc cCopyBad()\n    let z = 2\n    var a = (z@ref, 1)\n    let e = g(a@uniq)\n    let c = a\n    inspect(c@ref)\n    inspect(e)\n", "ComparisonLoanConflict_Kd a")]
    [InlineData("func f(b: uniq/(ref/i32 during q) during q, s: ref/i32 during q) => ()\nfunc rReserveBad()\n    var x = 1\n    let z = 2\n    var a = z@ref\n    f(a@uniq, x@ref)\n    f(a@uniq, x@ref)\n    inspect(a@ref)\n", "ComparisonLoanConflict_Kd a@uniq")]
    public void AZeroLengthArrayKeepsItsElementsLoans(string form, string records)
        => Assert.Equal(records, MirBorrowsTest.Records(ZeroShapes + form + "public func main() => ()\n"));

    // SPEC 15.6.4, 5.2.1 (DECISIONS BU-1): an element appended to an Array brings its whole Type into the receiver's writable storage, so
    // an Origin below an rc or arc element's layer is stored there as one in an owned or obj element is.
    [Fact]
    public void HandleElementsAreStores()
    {
        var c = Bind("struct S {a}\n    public var r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\nvar x = 1\n" +
            "var e: Array<S> = []\ne.append(S.init(r: x@ref))\nvar o: Array<obj/S> = []\no.append(Kimi.Intrinsics.makeObj(S.init(r: x@ref)))\n" +
            "var p: Array<rc/S> = []\np.append(Kimi.Intrinsics.makeRc(S.init(r: x@ref)))\n" +
            "var q: Array<arc/S> = []\nq.append(Kimi.Intrinsics.makeArc(S.init(r: x@ref)))\n");
        Assert.Equal(Enumerable.Repeat("store 0: own {0 Content, 1 Value}, reached {}, referent store 0", 4), Calls(c, "append"));
    }

    // SPEC 15.6.4: a method writing through `uniq/Self` stores an input into the receiver's referent; one reading through it is
    // Content into its result.
    [Theory]
    [InlineData("put", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("item", "result {0 Content}, store 0: own {0 Content}, reached {}")]
    public void ExclusiveReceiversAreStores(string method, string expected)
        => Assert.Equal(expected, Declared(Bind(Slot), method));

    // SPEC 15.3.5: a call whose contract instantiates a growing recursive Type (a Nest<T> stores a Nest<(T, T)>) passes the bound of
    // Binding's storage instantiation, so its retention is the Limit, with no rows (A5 records Unsupported_Kd), as A4's effects are; a
    // repeating recursive Type (a List<T> stores a List<T>) still gives rows.
    [Fact]
    public void GrowingRecursiveContractsAreTheLimit()
    {
        var c = Bind("struct Nest<T>\n    public var value: T\n    public var next: Option<rc/Nest<(T, T)>> = .None\n    public init(value: T) => self.value = value@move\n" +
            "struct List<T>\n    public var value: T\n    public var next: Option<rc/List<T>> = .None\n    public init(value: T) => self.value = value@move\n" +
            "func inspect<T>(value: ref/T) => ()\nvar n = 1\nlet nest = Nest<ref/i32>.init(value: n@ref)\ninspect(nest@ref)\n" +
            "let list = List<ref/i32>.init(value: n@ref)\ninspect(list@ref)\n");
        Assert.Equal(["limit", "result {0 Value}"], Calls(c, "init"));
        Assert.Equal(["limit", string.Empty], Calls(c, "inspect"));
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(static x => x.CallOf()!).First(static x => x.Target.Name == "inspect");
        Assert.Same(c.Types.Retains(call.Target, c.Types.SubstOf(call), null, []), c.Types.Retains(call.Target, c.Types.SubstOf(call), null, []));
        Assert.Throws<InvalidOperationException>(() => c.Types.Retains(call.Target, c.Types.SubstOf(call), null, []).Result);
    }

    // SPEC 4.8.1, 4.8.2, 15.6.4 step 4: a Slice or UniqSlice input is a borrow of its elements, its outer Origin Value and the elements'
    // Origins Content, which a UniqSlice lets the call write: `toArray` keeps the dependencies inside `T` but not the outer borrow, and
    // `appendCopies` stores the elements' only.
    [Fact]
    public void ViewsAreBorrowedInputs()
    {
        var c = Bind("var n = 1\nvar refs: [_ of ref/i32] = [n@ref]\nlet copied = refs.slice().toArray()\nvar all: Array<ref/i32> = []\nall.appendCopies(refs.slice())\n" +
            "func keep(view: Slice<ref/i32 during q>, v: ref/i32 during q) -> Option<ref/i32 during q> => .None\n" +
            "func put(view: UniqSlice<ref/i32 during q>, v: ref/i32 during q) => ()\nfunc first(view: UniqSlice<ref/i32 during q>) -> Option<ref/i32 during q> => .None\n");
        Assert.Equal(["result {0 Content}"], Calls(c, "toArray"));
        Assert.Equal(["store 0: own {0 Content, 1 Content}, reached {}, referent store 0"], Calls(c, "appendCopies"));
        Assert.Equal("result {0 Content, 1 Value}", Declared(c, "keep"));
        Assert.Equal("store 0: own {0 Content, 1 Value}, reached {}", Declared(c, "put"));
        Assert.Equal("result {0 Content}, store 0: own {0 Content}, reached {}", Declared(c, "first"));
    }

    // SPEC 15.6.4 step 4, 8.1.2 (DECISIONS BU-3): a pair layer whose binder admits only borrows is a borrowed input in every admitted
    // case, its slot Value and its target Content, which an admitted exclusive borrow lets the call write, as for a concrete `uniq/T`;
    // the original `s/T` and an application alike; the pair's slot still reaches storage that holds the pair by value. A pair admitting
    // `owner`, raw or an object owner is no borrow in that case, so its target stays Value: a Value source for the result and for the
    // stores into other inputs. In its exclusive cases the call writes through it the referent of the argument's own borrow, which holds
    // other inputs' values (`x`) and other occurrences of its own input (a Tuple's second element) and carries what a read through the
    // argument carries, never the pair value itself (SPEC 15.6.4: the argument's own value is retained only by storage that can hold a
    // value of its Type; DECISIONS BU-49, PLAN G147 (8i), A5 step 2 plan 2c-4): `store 0: own {0 Content}, reached {}`, as the
    // borrow-only twins read, never Value; the owner-only twin writes no caller storage.
    [Theory]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32)\n    s is ref or uniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32)\n    s is uniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32)\n    s is objref or objuniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32)\n    s is ref\n    return", "")]
    [InlineData("func f<s/T>(a: s/Option<T>, b: ref/i32)\n    s is ref or uniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32) -> s/T\n    s is ref or uniq\n    return a", "result {0 Value}, store 0: own {0 Content}, reached {}")]
    [InlineData(
        "func f<s/T>(a: s/T, b: uniq/Array<s/T>)\n    s is ref or uniq\n    return",
        "store 0: own {0 Content, 1 Chain}, reached {}, store 1: own {0 Value, 1 Content}, reached {0 Content, 1 Content}")] // PLAN G935: b's Content read as Chain at a's T storage, a conservative widening (Chain covers Content; an element lies past Array's buffer).
    [InlineData("func f<s/T>(a: s/T, b: ref/i32)\n    s is owner or uniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32)\n    s is uniq or raw\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32)\n    s is objuniq or obj\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32)\n    s is owner\n    return", "")]
    [InlineData("func f<s/T>(a: s/T, x: T)\n    s is owner or uniq\n    T is Copy\n    return", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("func f<s/T>(a: (s/T, T), b: ref/i32)\n    s is owner or uniq\n    T is Copy\n    return", "store 0: own {0 Value}, reached {}")]
    [InlineData("func f<s/T>(a: s/T, b: ref/i32) -> s/T\n    s is owner or uniq\n    T is Copy\n    return a", "result {0 Value}, store 0: own {0 Content}, reached {}")]
    public void BorrowPairLayersAreBorrowedInputs(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // The same rule for every exclusive borrow layer a by-value input holds (DECISIONS BU-49; RetentionWalk): a concrete `uniq` layer and
    // a pair layer admitting one, nested in a Tuple or an Option, borrow-only or owner-admitting, address storage that carries what a read
    // through the input carries, a Tuple's other element's referent included (`*a.1` written into `*a.0`), never the input's own value:
    // `store 0: own {0 Content}, reached {}`, each pair form beside its concrete twin. Through no exclusive layer (`(T, i32)`) the call
    // writes nothing. The referent `ref/i32` can hold neither the layer's borrow nor a borrow formed through it, whatever its Origins, so
    // the input's own value is not retained there, `1 Content`, in an Option and a Tuple as at the top level (the owner's WK decision,
    // DECISIONS R4-M154, superseding BU-49's own-Origin row, which kept `1 Value store 1` with `during q` on both layers).
    [Theory]
    [InlineData("func f(a: ref/i32 during q, b: Option<uniq/(ref/i32 during q) during q>) => ()", "store 1: own {0 Value, 1 Content}, reached {}")]
    [InlineData("func f(a: ref/i32 during q, b: (uniq/(ref/i32 during q) during q, i32)) => ()", "store 1: own {0 Value, 1 Content}, reached {}")]
    [InlineData("func f(a: ref/i32 during q, b: uniq/(ref/i32 during q) during q) => ()", "store 1: own {0 Value, 1 Content}, reached {}")]
    [InlineData("func f(a: ref/i32 during o, b: Option<uniq/(ref/i32 during q) during o>) => ()", "store 1: own {1 Content}, reached {}")]
    [InlineData("func f<s/T>(a: (s/T, i32), b: ref/i32)\n    s is uniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<T>(a: (uniq/T during p, i32), b: ref/i32) => ()", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: Option<s/T>, b: ref/i32)\n    s is uniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<T>(a: Option<uniq/T during p>, b: ref/i32) => ()", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: (s/T, s/T), b: ref/i32)\n    s is uniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(a: (s/T, s/T), b: ref/i32)\n    s is owner or uniq\n    return", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<T>(a: (uniq/T during p, uniq/T during p), b: ref/i32) => ()", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<T>(a: (T, i32), b: ref/i32) => ()", "")]
    public void ExclusiveLayersHeldByValueStoreTheirContent(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // The same at calls over exclusive layers held by value (PLAN G147 (8i)'s programs; A5 step 2 plan 2c-4; DECISIONS BU-49): a generic
    // caller passing its `s/T` by value, directly, as a bare capture of a by-value Closure (owner-or-uniq or uniq-only) or as a result's
    // input, and a Closure capturing `y@uniq`, store other inputs into the referent and what a read through the argument carries, keep
    // the value in the result, and never store the argument's own value in its referent; a pair the callee reads through its exclusive
    // receiver keeps rule G's `0 Content store 0` (DECISIONS R4-M148).
    [Fact]
    public void CallsOverExclusiveLayersHeldByValueStoreTheirContent()
    {
        var c = Bind("func put<U>(slot: uniq/U, y: U) -> () => slot@follow = y@move\nfunc keep<F>(f: F) -> F => f@move\n" +
            "func second<A, B>(a: A, b: B) -> B => b@move\n" +
            "func use<s/T, t/U>(value: s/T, other: s/T, third: t/U, x: T) -> ()\n    s is owner or uniq\n    t is owner or uniq\n" +
            "    T is Copy\n    U is Copy\n    var v = value@move\n    var slot = other@move\n    let h = func [v] () -> ()\n        _ = v@follow\n" +
            "    let kept = keep(h@move)\n    kept()\n    let child = v\n    put(slot@uniq, child@move)\n    _ = slot@follow\n" +
            "    let r = second(x, third@move)\n    _ = r@follow\n" +
            "func useUniq<s/T>(value: s/T) -> ()\n    s is uniq\n    T is Copy\n    var v = value@move\n    let h = func [v] () -> ()\n" +
            "        _ = v@follow\n    let kept = keep(h@move)\n    kept()\n" +
            "func useCaptured<T>(other: T) -> ()\n    T is Copy\n    var y = other\n    let g = func [y@uniq] () -> ()\n        _ = y@follow\n" +
            "    let kept = keep(g@move)\n");
        Assert.Equal(["store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Content}, store 1: own {0 Content, 1 Content}, reached {}"], Calls(c, "put"));
        Assert.Equal(["result {0 Value}, store 0: own {0 Content}, reached {}", "result {0 Value}, store 0: own {0 Content}, reached {}", "result {0 Value}, store 0: own {0 Content}, reached {}"], Calls(c, "keep"));
        Assert.Equal(["result {1 Value}, store 1: own {1 Content}, reached {}"], Calls(c, "second"));
    }

    // The same for a generic caller passing its own `s/T` (A5's case 139c, a non-Copy T): the call's Subst keeps the caller's pair, whose
    // binder admits only borrows, so the call stores only the argument's referent into it; and for an erased callable over such a pair.
    [Fact]
    public void CallsOverBorrowPairLayersAreBorrowedInputs()
    {
        var c = Bind("func inner<s/T>(a: s/T, b: i32) -> ()\n    s is ref or uniq\n    return\nfunc peek<T>(x: ref/T) -> i32 => 1\n" +
            "func use<s/T>(p: s/T, item: T) -> ()\n    s is ref or uniq\n    var x = item@move\n    inner(x@s, peek(x@ref))\n" +
            "func apply<s/T>(g: (s/Option<T>) -> (), x: s/Option<T>) -> ()\n    s is ref or uniq\n    g(x)\n");
        Assert.Equal(["store 0: own {0 Content}, reached {}"], Calls(c, "inner"));
        Assert.Equal(["store 0: own {0 Content}, reached {0 Content}"], ValueCalls(c));
    }

    // SPEC 15.6.4 step 1, 15.3.5 (DECISIONS R4-M36): an abstract carrier may hold borrows its Origins do not show, so an input naming a
    // Type parameter the result names is retained, as is one whose carrier lies below a layer whose Origin the result's outlives; a call
    // instantiating the parameter retains by the instance, an Origin-free one too (PLAN G935, the owner's O-359 (a): a value's Loans are
    // its holder state's, so `pick(3, ..)`'s result keeps 3, which carries nothing).
    [Fact]
    public void AbstractCarriersRetainUnderTheirInstances()
    {
        var c = Bind("func pick<T>(a: T, b: ref/i32) -> T => a@move\nfunc hidden<T>(x: ref/T during p, y: T) -> Option<ref/i32 during p> => .None\n" +
            "var a = 1\nvar b = 2\nlet r = pick(a@ref, b@ref)\nlet n = pick(3, b@ref)\n");
        Assert.Equal("result {0 Value}", Declared(c, "pick"));
        Assert.Equal("result {0 Value, 1 Value}", Declared(c, "hidden"));
        Assert.Equal(["result {0 Value}", "result {0 Value}"], Calls(c, "pick")); // PLAN G935 (R, O-359 (a)): pick's result of its own T holds a, an Origin-free i32 too.
    }

    // SPEC 15.6, design A3 3 (Φ_E): a result Origin tied to no input and not static, or a carrier no input names, is untied, read-only
    // where the position's own layer or a layer above it is shared (SPEC 5.2.1 condition 3; DECISIONS BU-278); a static result is not.
    [Theory]
    [InlineData("func f() -> Option<ref/i32 during s> => .None", "untied read-only")]
    [InlineData("func f(x: ref/i32) -> Option<ref/i32 during s> => .None", "untied read-only")]
    [InlineData("func f() -> Option<uniq/i32 during s> => .None", "untied")]
    [InlineData("func f(n: i32) -> Option<ref/i32> => .None", "")]
    [InlineData("func f<T>() -> Option<T> => .None", "untied")]
    public void UntiedResultsNameNoInput(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 15.6.4 ("the callable's instantiated signature: its public contract"), 15.6 Holders (PLAN G2477): what a local of the calling body
    // stores (R5: lb, stored in t, outlives t's Borrow) is no relation of the callee's contract, also where the callee is the calling body
    // itself: f's signature relates T to V nowhere, so r reaches storage that the body does not own, and m stays lent past its last use, as
    // through any other callee (h). The twin stores the parameter c. Fail-before on edf248bef: f's two -i rows were accepted.
    // Rule R (SPEC 15.6; DECISIONS Q34): the Origins of the call's Type and of r's are "an Origin of its own", so m's Loan is at the one inside r
    // alone, and r is not used after `r@follow = m@ref`: m is free (the -i rows).
    [Theory]
    [InlineData("self-let-i", "f", "let", "m@ref", "")]
    [InlineData("self-var-i", "f", "var", "m@ref", "")]
    [InlineData("non-let-i", "h", "let", "m@ref", "")]
    [InlineData("self-let-v", "f", "let", "c", "")]
    [InlineData("self-var-v", "f", "var", "c", "")]
    public void ALocalsStoredOriginsTieNoRecursiveResult(string form, string callee, string declared, string stored, string records)
    {
        var program = "func h<T, V>(n: i32, b: V, c: ref/i32, p: raw/i32, q: raw/u8) -> T\n    unsafe => return (*(q@raw/T))@move\n" +
            "func f<T, V>(n: i32, b: V, c: ref/i32, p: raw/i32, q: raw/u8) -> T\n    if n == 0\n        unsafe => return (*(q@raw/T))@move\n" +
            $"    var l: i32 = 3\n    var m: i32 = 5\n    unsafe\n        {declared} rb = (*p)@uniq\n        let lb = l@ref\n        let t = lb\n        let tb = t@ref\n" +
            $"        let r: uniq/(ref/i32 during tb) during rb = {callee}<uniq/(ref/i32 during tb) during rb, ref/i32 during lb>(0, lb, c, p, q)\n" +
            $"        r@follow = {stored}\n        m = 6\n        return (*(q@raw/T))@move\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines($"{form} [G2477]", program, records);
    }

    // SPEC 15.6, 5.7 Calls, 5.2.1 condition 3 (DECISIONS BU-278): a call's result is untied only where its own value states a non-static
    // Origin no input reaches, outside a `during self` storage, and read-only past a shared layer, an rc payload included. The holder's own
    // `during self` content unties nothing (O-529 (a)), nor does a phantom Type argument (15.3.5) or a nominal's Origin argument; a
    // by-value position, a callable's occurrence (15.6.4 route 5) and a Type met again Writable after a ReadOnly visit do. A Type argument
    // stating `during static` at the occurrence is static there. rcPastWriteBad (the `rc/Hold<raw/(ref/i32)>` row: z's borrow initialized
    // through the raw layer past the rc payload, then `z = 3`) is V from B1a (S2-h2, S1-h12; RC-F54, M's raw-c ruling 59): `Raw.initialize`
    // holds no owning raw layer, so it keeps `z@ref` nowhere (S2-h2, S1-h11), and `z = 3` after it is undefined behavior by 5.2.1
    // condition 3, not an error. Its `untied read-only` was the hold walk's raw layer past the rc payload, not BU-278's (the result states
    // no Origin), so it goes at B1b (S2-h4; RC-F56): a named V move.
    [Theory]
    [InlineData("PunCell<ref/i32>.init()", "init", "")]
    [InlineData("Outer<ref/i32>.init()", "init", "")]
    [InlineData("mkWrap<ref/i32>()", "mkWrap", "")]
    [InlineData("Ph<ref/i32>.init()", "init", "")]
    [InlineData("Buffer<uniq/i32>.init(capacity: 4)", "init", "")]
    [InlineData("PunCellO<ref/i32>.init(k: a@ref)", "init", "result {0 Value}")]
    [InlineData("mkHold<ref/i32>()", "mkHold", "untied read-only")]
    [InlineData("make<ref/(ref/i32)>()", "make", "untied read-only")]
    [InlineData("make<ref/(uniq/i32)>()", "make", "untied read-only")]
    [InlineData("make<rc/Hold<uniq/i32>>()", "make", "untied read-only")]
    [InlineData("make<rc/Hold<raw/(ref/i32)>>()\n    var z = 1\n    unsafe => Raw.initialize(v.item, z@ref)\n    z = 3", "make", "")] // rcPastWriteBad: V (S2-h2, h4), a named B1b move from `untied read-only`
    [InlineData("make<uniq/(ref/i32)>()", "make", "untied")]
    [InlineData("mkF<uniq/i32>()", "mkF", "untied")]
    [InlineData("make<Two<uniq/i32>>()", "make", "untied")]
    [InlineData("make<ref/i32 during static>()", "make", "")]
    public void AResultUntiesOnlyWhereItsOwnValueStatesAnUnreachedOrigin(string call, string callee, string expected)
        => Assert.Equal(expected, Calls(Bind(Unties + $"func g()\n    var a = 1\n    let v = {call}\n"), callee)[^1]);

    // SPEC 10.8, 15.4.4, 15.6.1 (O-757 (A); owner O-877 3 (A)): a written Type whose Origin slot is omitted owes its declaration's clauses,
    // Two's formation `OwnedOrigins(U) outlives o` included, where the slot is bound (the call's result, the local's Type), never with the
    // slot open: at an explicit Type argument, nested in a holder, a Tuple or a result, with an owned atom or a ref layer's Origin (row
    // 38's family, each V). A written Type whose slots are all bound owes them where it is written, and the call its formation (bound-i, I;
    // bound-v, V).
    [Theory]
    [InlineData("t38a", "func g()\n    var a = 1\n    let v: Two<uniq/i32> = make<Two<uniq/i32>>()\n", "")]
    [InlineData("t38c", "func g()\n    var a = 1\n    let v = mkHold<Two<uniq/i32>>()\n", "")]
    [InlineData("t38d", "func g()\n    var a = 1\n    let v = make<Hold<Two<uniq/i32>>>()\n", "")]
    [InlineData("t38e", "func g()\n    var a = 1\n    let v: Two<uniq/i32> = make()\n", "")]
    [InlineData("t38f", "func g()\n    var a = 1\n    let v = make<Two<ref/i32>>()\n", "")]
    [InlineData("t38g", "func g()\n    var a = 1\n    let v = make<Two<Hold<uniq/i32>>>()\n", "")]
    [InlineData("t38j", "func g()\n    var a = 1\n    let v = make<(Two<uniq/i32>, i32)>()\n", "")]
    [InlineData("bound-i", "func h(p: ref/i32, q: ref/i32)\n    let v = make<Two<ref/i32 during p> during q>()\n", "UnprovenConstraint_Kd: let v = make<Two<ref/i32 during p> during q>() | UnprovenOriginRelation_Kd: let v = make<Two<ref/i32 during p> during q>()")]
    [InlineData("bound-v", "func h(p: ref/i32, q: ref/i32)\n    origin p outlives q\n    let v = make<Two<ref/i32 during p> during q>()\n", "")]
    public void AnOmittedOriginSlotOwesItsClausesWhereItIsBound(string form, string function, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Unties + function + "public func main() => ()\n", records);

    // C8 (DECISIONS R4-M41): a Value call is read over the Callable signature its callee declares, a function item's, a Closure's or a
    // Function Type's, whose per-call Origins are the call's fresh regions; a Function Type input stores no per-call Origin of its own. A
    // Closure's parameters follow its call receiver at input 0 (DECISIONS R4-M148).
    [Fact]
    public void CallableSignaturesRetainByTheirOwnOrigins()
    {
        var c = Bind("func pass(value: ref/i32) -> ref/i32 => value\nfunc apply(f: (ref/i32) -> ref/i32, x: ref/i32) -> ref/i32 => f(x)\n" +
            "func meet(f: (ref/i32, ref/i32) -> ref/i32, x: ref/i32, y: ref/i32) -> ref/i32 => f(x, y)\n" +
            "var a = 1\nlet item = pass\nlet r = item(a@ref)\nlet closure = func (z: ref/i32) -> ref/i32 => z\nlet s = closure(a@ref)\n");
        Assert.Equal("result {1 Value}", Declared(c, "apply"));
        Assert.Equal(["result {0 Value}", "result {0 Value, 1 Value}", "result {0 Value}", "result {1 Value}"], ValueCalls(c));
    }

    // SPEC 15.8.2, 7.7.2 (DECISIONS R4-M126, R4-M148): a Closure's contract has its call receiver at input 0, `R/Env during ρ` over the
    // definition's environment (the calling local's Type names the Origins its initializer infers, so a parameter would reach no binding
    // there), its bindings Fields of the referent: a `var` binding of an Exclusive receiver is written (exchange, varPair: `1 Value store 0`
    // and the receiver's own content, `0 Content store 0`), a `let` one never (letPair), what a captured exclusive reference refers to is
    // (holder); a result naming a binding's Origin is the receiver's content (exchange, shared, through `ref/`); a Consuming receiver is
    // the environment by value, whose bindings are not written (consuming). A Closure captured into another is read as its body sees it,
    // also from a `var` local, whose own Type names its initializer's inferred Origins (nestedGet over get, nestedRemember over remember:
    // BU's review B1). No Closure contract has referent stores (a 4.6-4.9 operation's).
    [Fact]
    public void AClosuresCallReceiverIsInputZero()
    {
        var c = Bind("func use(z: uniq/i32, x: ref/i32, w: uniq/i32) -> i32\n    origin z outlives x\n" +
            "    var state: ref/i32 during x = x\n" +
            "    var exchange = func [var state] (value: ref/i32 during x) -> ref/i32 during x\n        let old = state\n        state = value\n        return old\n" +
            "    _ = exchange(z@follow@ref)\n" +
            "    let r: ref/i32 during x = x\n" +
            "    var letPair = func [r, w] (v: ref/i32 during x) -> i32\n        w@follow = v@follow\n        return r@follow\n    _ = letPair(x)\n" +
            "    var varPair = func [var r, w] (v: ref/i32 during x) -> i32\n        w@follow = v@follow\n        return r@follow\n    _ = varPair(x)\n" +
            "    var holder: ref/i32 during x = x\n" +
            "    var store = func [holder@uniq] (b: ref/i32 during x) -> i32\n        holder@follow = b\n        return 0\n    _ = store(x)\n" +
            "    let n: i32 = 1\n    let consuming = func [n] () -> i32 => n@move\n    _ = consuming()\n" +
            "    let shared = func [r] () => r\n    _ = shared()\n    let viaRef = shared@ref\n    _ = viaRef()\n" +
            "    var get = func [r] () -> ref/i32 during x => r\n    let nestedGet = func [get@move] () -> ref/i32 during x => get()\n" +
            "    _ = nestedGet()\n" +
            "    var remember = func [var r] (value: ref/i32 during x) -> ref/i32 during x\n        let old = r\n        r = value\n        return old\n" +
            "    var nestedRemember = func [var remember@move] (b: ref/i32 during x) -> ref/i32 during x => remember(b)\n" +
            "    _ = nestedRemember(x)\n    return 0\n");
        Assert.Equal(
            ["result {0 Content, 1 Value}, store 0: own {0 Content, 1 Value}, reached {}", string.Empty, "store 0: own {0 Content, 1 Value}, reached {}",
                "store 0: own {}, reached {0 Content, 1 Value}", "result {0 Value}", "result {0 Content}", "result {0 Content}", "result {0 Content}",
                "result {0 Content}", "result {0 Content, 1 Value}, store 0: own {0 Content, 1 Value}, reached {}",
                "result {0 Content, 1 Value}, store 0: own {0 Content, 1 Value}, reached {}"],
            ValueCalls(c));
    }

    // SPEC 15.8.2, 15.6.4 (PLAN G2464): the receiver's storage keeps what f gives from e (`1 Value`), as a `var` binding's declared Type, ref/V, is
    // f's result's; so the result, which may read that storage, is the same before and after. What f gives lies two reads behind the Closure's
    // borrow, "or in turn through a borrow so read", so the result keeps the chain (PLAN G2649; one read, Content, on 79e205953).
    [Fact]
    public void AClosuresStorageKeepsWhatAHandedCallableGives()
        => Assert.Equal(
            ["result {0 Content, 1 Value}", "result {0 Chain, 1 Value}, store 0: own {0 Content, 1 Value}, reached {}"], // f(e) in c's body, then c(z).
            ValueCalls(Bind("func g<V, F>(f: F, z: ref/i32 during w, o: ref/V during w) -> ref/V during w\n    V is Owned\n    F is Callable<(ref/i32) -> ref/V>\n    var s0 = o\n" +
                "    var c = func [f@ref, var s0] (e: ref/i32 during w) -> ref/V during w\n        let old = s0\n        s0 = f(e)\n        return old\n    return c(z)\n")));

    // SPEC 15.8.2, 8.10, 7.7.3, 15.6.4 (DECISIONS R4-M126 D-6, R4-M128, R4-M148; PLAN G2296): one predicate says whether a Value callee's
    // contract has the call receiver input, reading the callee through one Semantics layer: a Closure, borrowed or not, has it, and so has a
    // Callable-bounded value, whose call may write and read storage reached through a Closure's captures; a function item and a Function
    // value do not. The receiver a Closure Type's case admits is its definition's case-free receiver unless that is
    // Shared, else Exclusive where a capture whose bare acquisition Reborrows by case has an exclusive layer as its case component: `value`
    // of `s/T` (s is owner or uniq) Copies in the owner case and Reborrows in the uniq case, directly (marked) or through a nested Closure's
    // bare entry (nested), so the owner view admits Shared and the uniq view Exclusive, and the instance gives Receiver, Exclusive.
    [Fact]
    public void AClosureCalleeHasTheReceiverInputAndItsCaseReceiver()
    {
        var c = Bind("func pass(value: ref/i32) -> ref/i32 => value\nfunc apply(f: (ref/i32) -> ref/i32, x: ref/i32) -> ref/i32 => f(x)\n" +
            "func bounded<F>(g: ref/F, x: ref/i32) -> ref/i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return g(x)\n" +
            "var a = 1\nlet item = pass\n_ = item(a@ref)\nvar k = func (z: ref/i32) -> ref/i32 => z\n_ = k(a@ref)\nlet kr = k@ref\n_ = kr(a@ref)\n" +
            "let ku = k@uniq\n_ = ku(a@ref)\n");
        Assert.Equal(
            [false, true, false, true, true, true],
            KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(x => CallPlan.Of(c.Binding, x, 0)).OfType<CallPlan>()
                .Where(static x => x.Kind == CalleeKind.Value).Select(x => c.Types.HasReceiverInput(x.CalleeType)).ToArray());

        var m = MirBuildTest.Compile("func marked<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n" +
            "    var h = func [value] () -> ()\n        let local = value\n        _ = local\n    h()\n" +
            "func nested<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n" +
            "    var outer = func [value] () -> ()\n        var inner = func [value] () -> ()\n            let local = value\n            _ = local\n        inner()\n" +
            "    outer()\npublic func main() => ()\n");
        var program = m.BuildMir();
        var cases = new MirCases(m.Types);
        string[] receivers = [.. new[] { "marked", "nested" }.SelectMany(name => Receivers(program.Bodies.ToArray().Single(x => x.Key.Decl?.Name == name)))];
        Assert.Equal(["Ref Uniq Uniq", "Ref Uniq Uniq"], receivers);

        IEnumerable<string> Receivers(MirBody body)
        {
            var local = Enumerable.Range(0, body.Locals.Length).First(i => body.Locals[i].Type is { Kind: BoundTypeKind.Closure });
            var views = new List<string>();
            for (var view = 0L; view < MirCases.Count(body); view++)
            {
                cases.Select(body, view);
                views.Add(m.Types.ClosureReceiverIn(cases.Type(body.Locals[local].Type!)).ToString());
            }

            var definition = ClosureDef.Of(body.Locals[local].Type)!;
            views.Add(m.Types.ClosureReceiverIn(definition.EnvironmentType!).ToString());
            yield return string.Join(' ', views);
        }
    }

    // Owner decision 2026-10-17 (DECISIONS R4-M52), SPEC 15.6.4: a callable whose implementation the call cannot see, a Function Type
    // value or a callable Type a contract names, was compared under premises no view reads, so each fixed Origin of its inputs reaches
    // each fixed Origin of its outputs. `make` stores functions returning their last input under `s.a outlives s.b`, so each `r` is `x`:
    // through a field's signature (its own per-call input aside), with no clause in the calling definition, and through `apply`'s
    // callable input, whose body maps `a` to `b`.
    [Theory]
    [InlineData("func use(h: ref/H{s}, q: uniq/i32 during s.a, w: ref/i32) -> i32\n    origin s.a outlives s.b\n    let x = q@follow@ref\n    let r = h.g(w, x)\n    q@follow = 5\n    return r@follow\n", "result {0 Value} | result {1 Value}")]
    [InlineData("func use(h: ref/H{s}, q: uniq/i32 during s.a) -> i32\n    let x = q@follow@ref\n    let r = h.k(x)\n    q@follow = 5\n    return r@follow\n", "result {0 Value} | result {0 Value}")]
    [InlineData("func use(h: ref/H{s}, q: uniq/i32 during s.a) -> i32\n    let x = q@follow@ref\n    let r = apply(h.k@ref, x)\n    q@follow = 5\n    return r@follow\n", "result {0 Value} | apply result {0 Content, 1 Value}")]
    public void ErasedCallablesRelateTheirFixedOrigins(string use, string expected)
    {
        var c = Bind(Erased + use);
        Assert.Equal(expected, string.Join(" | ", ValueCalls(c).Concat(Calls(c, "apply").Select(static x => "apply " + x))));
    }

    // SPEC 15.6.4, 8.15.1 (DECISIONS BU-66; PLAN G2295, class 1, native): the code that an erased call runs knows what each abstract part of
    // its contract is, so its output `ref/{0}` may hold y, an i32, whatever kind of callee gives it, in either direction and through a
    // write: `y = 3` conflicts while r is used, and is valid after its last use.
    // Rule R (SPEC 15.6.4; DECISIONS Q34): the output stands at the input's Origin, and "the signature .. alone" says where the Loan goes: that no
    // instance makes `ref/({0}, i32)` a borrow of an i32 is not asked, so it keeps y too.
    [Theory]
    [InlineData("argument", "contract K<E>\n    func pick(self: ref/Self, e: ref/i32 during q) -> ref/{0} during q\nfunc g<V, U>(h: ref/V)\n    V is K<U>\n", "E", "let r = h.pick(y@ref)")]
    [InlineData("projection", "contract K\n    associate Item\n    func pick(self: ref/Self, e: ref/i32 during q) -> ref/{0} during q\nfunc g<V>(h: ref/V)\n    V is K\n", "Self.Item", "let r = h.pick(y@ref)")]
    [InlineData("self", "contract K\n    func pick(self: ref/Self during q, e: ref/i32 during q) -> ref/{0} during q\nfunc g<V>(h: ref/V)\n    V is K\n", "Self", "let r = h.pick(y@ref)")]
    [InlineData("virtual", "open struct Base<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n    public virtual func pick(self: objref/Self, e: ref/i32 during q) -> ref/{0} during q\n        return $abort(\"no\")\nfunc g<U>(h: objref/Base<U>)\n", "T", "let r = h.pick(y@ref)")]
    [InlineData("virtual item", "open struct Base<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n    public virtual func pick(self: objref/Self, e: ref/i32 during q) -> ref/{0} during q\n        return $abort(\"no\")\nfunc g<U>(h: objref/Base<U>)\n", "T", "let f = Base<U>.pick\n    let r = f(h, y@ref)")]
    [InlineData("function", "func g<U>(f: (ref/i32) -> ref/{0})\n    U is Owned\n", "U", "let r = f(y@ref)")] // `U is Owned` keeps the nested result well-formed (owner O-877 (4)); the bare spelling's records: AnErasedCalleesNestedResultIsWellFormedWhereItOccurs
    [InlineData("bound", "func g<F, U>(f: ref/F)\n    U is Owned\n    F is Callable<(ref/i32) -> ref/{0}>\n", "U", "let r = f(y@ref)")] // as "function"
    [InlineData("write", "contract K<E>\n    func put(self: ref/Self, e: ref/i32 during q, o: uniq/Option<ref/{0} during q>) -> ()\nfunc g<V, U>(h: ref/V)\n    V is K<U>\n", "E", "var r: Option<ref/{1}> = .None\n    h.put(y@ref, r@uniq)")]
    public void AnErasedCalleeKnowsItsAbstractParts(string name, string declarations, string part, string call)
    {
        _ = name;
        string Of(string type, bool held) => MirBorrowsTest.Records(
            $"func see<T>(t: ref/T) => ()\n{declarations.Replace("{0}", type, StringComparison.Ordinal)}    var y = 1\n    {call.Replace("{1}", type.Replace("E", "U", StringComparison.Ordinal), StringComparison.Ordinal)}\n" +
            $"{(held ? "    y = 3\n    see(r@ref)\n" : "    see(r@ref)\n    y = 3\n")}public func main() => ()\n");
        Assert.Equal(("ComparisonLoanConflict_Kd y = 3", string.Empty, "ComparisonLoanConflict_Kd y = 3"), (Of(part, true), Of(part, false), Of($"({part}, i32)", true)));
    }

    // SPEC 15.3.4 Nested signatures, 15.6.1 Well-formedness (owner O-877 (4)): an erased callee's nested result is well-formed where it
    // occurs, for every choice of its per-call Origins, so written without `U is Owned` (AnErasedCalleeKnowsItsAbstractParts' function and
    // bound rows) `ref/U` and `ref/(U, i32)` each record UnprovenOriginRelation_Kd there, g having no premise on U; y's conflict stays, at both
    // (rule R, SPEC 15.6.4; DECISIONS Q34: r stands at the input's Origin, a relation of its own beside the failed one).
    [Theory]
    [InlineData("func g<U>(f: (ref/i32) -> ref/U)\n    var y = 1\n    let r = f(y@ref)\n    y = 3\n    see(r@ref)\n", "UnprovenOriginRelation_Kd ref/U; ComparisonLoanConflict_Kd y = 3")]
    [InlineData("func g<U>(f: (ref/i32) -> ref/U)\n    var y = 1\n    let r = f(y@ref)\n    see(r@ref)\n    y = 3\n", "UnprovenOriginRelation_Kd ref/U")]
    [InlineData("func g<U>(f: (ref/i32) -> ref/(U, i32))\n    var y = 1\n    let r = f(y@ref)\n    y = 3\n    see(r@ref)\n", "UnprovenOriginRelation_Kd ref/(U, i32); ComparisonLoanConflict_Kd y = 3")]
    [InlineData("func g<F, U>(f: ref/F)\n    F is Callable<(ref/i32) -> ref/U>\n    var y = 1\n    let r = f(y@ref)\n    y = 3\n    see(r@ref)\n", "UnprovenOriginRelation_Kd ref/U; ComparisonLoanConflict_Kd y = 3")]
    [InlineData("func g<F, U>(f: ref/F)\n    F is Callable<(ref/i32) -> ref/U>\n    var y = 1\n    let r = f(y@ref)\n    see(r@ref)\n    y = 3\n", "UnprovenOriginRelation_Kd ref/U")]
    [InlineData("func g<F, U>(f: ref/F)\n    F is Callable<(ref/i32) -> ref/(U, i32)>\n    var y = 1\n    let r = f(y@ref)\n    y = 3\n    see(r@ref)\n", "UnprovenOriginRelation_Kd ref/(U, i32); ComparisonLoanConflict_Kd y = 3")]
    public void AnErasedCalleesNestedResultIsWellFormedWhereItOccurs(string declarations, string records)
        => Assert.Equal(records, MirBorrowsTest.Records("func see<T>(t: ref/T) => ()\n" + declarations + "public func main() => ()\n"));

    // The same for a length parameter, the one open term of `[N of i32]` (SPEC 4.4, 8.15.1; PLAN G2295, class 1, native): an instance
    // with N = 2 makes it y's Type, so an erased callee's `ref/[N of i32]` may hold y, also on a virtual of `Base<[N of i32]>` (a deriving
    // `Base<[2 of i32]>` overrides it knowing T). `ref/[N of i64]` keeps y too: its Origin is the input's (rule R, SPEC 15.6.4; DECISIONS Q34).
    [Theory]
    [InlineData("function", "func g<length N>(f: (ref/[2 of i32]) -> ref/{0})\n", "let r = f(y@ref)")]
    [InlineData("bound", "func g<length N, F>(f: ref/F)\n    F is Callable<(ref/[2 of i32]) -> ref/{0}>\n", "let r = f(y@ref)")]
    [InlineData("argument", "contract K<E>\n    func pick(self: ref/Self, e: ref/[2 of i32] during q) -> ref/E during q\nfunc g<length N, V>(h: ref/V)\n    V is K<{0}>\n", "let r = h.pick(y@ref)")]
    [InlineData("projection", "contract K\n    associate Item\n    func pick(self: ref/Self, e: ref/[2 of i32] during q) -> ref/Self.Item during q\nfunc g<length N, V>(h: ref/V)\n    V is K\n    V.(K).Item is {0}\n", "let r = h.pick(y@ref)")]
    [InlineData("virtual", "open struct Base<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n    public virtual func pick(self: objref/Self, e: ref/[2 of i32] during q) -> ref/T during q\n        return $abort(\"no\")\nfunc g<length N>(h: objref/Base<{0}>)\n", "let r = h.pick(y@ref)")]
    [InlineData("virtual item", "open struct Base<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n    public virtual func pick(self: objref/Self, e: ref/[2 of i32] during q) -> ref/T during q\n        return $abort(\"no\")\nfunc g<length N>(h: objref/Base<{0}>)\n", "let f = Base<{0}>.pick\n    let r = f(h, y@ref)")]
    [InlineData("write", "contract K<E>\n    func put(self: ref/Self, e: ref/[2 of i32] during q, o: uniq/Option<ref/E during q>) -> ()\nfunc g<length N, V>(h: ref/V)\n    V is K<{0}>\n", "var r: Option<ref/{0}> = .None\n    h.put(y@ref, r@uniq)")]
    public void AnErasedCalleeKnowsItsAbstractLengths(string name, string declarations, string call)
    {
        _ = name;
        string Of(string type, bool held) => MirBorrowsTest.Records(
            $"func see<T>(t: ref/T) => ()\n{declarations.Replace("{0}", type, StringComparison.Ordinal)}    var y: [2 of i32] = [1, 2]\n    {call.Replace("{0}", type, StringComparison.Ordinal)}\n" +
            $"{(held ? "    y = [3, 4]\n    see(r@ref)\n" : "    see(r@ref)\n    y = [3, 4]\n")}public func main() => ()\n");
        Assert.Equal(("ComparisonLoanConflict_Kd y = [3, 4]", string.Empty, "ComparisonLoanConflict_Kd y = [3, 4]"), (Of("[N of i32]", true), Of("[N of i32]", false), Of("[N of i64]", true)));
    }

    // SPEC 8.13.3, 15.6.4 (PLAN G2295, class 1, native): a call whose open key may still select an explicit specialization runs code that
    // knows its slots, which keeps the original's contract at its key, so it is read as an erased callee: at U = i32 (N = 2) `pick` returns
    // y, also through its Function Item, in a local, a tuple, a function's result or behind `ref/`. A key no specialization can match,
    // `(U, i32)` or the closed 3, keeps y too: the signature gives e and o one Origin (rule R, SPEC 15.6.4; DECISIONS Q34). The specialization that gives `e` (`score`) is the error of its own body, whatever its callers
    // (SPEC 8.13.2, the owner's O-894 (B)).
    [Theory]
    [InlineData("type", "func pick<T>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q => o\nspecialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => e\nfunc g<U>(o: ref/U, p: ref/(U, i32))\n", " = 1", "3", "let r = pick(y@ref, o)", "let r = pick(y@ref, p)", "e")]
    [InlineData("item", "func pick<T>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q => o\nspecialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => e\nfunc g<U>(o: ref/U, p: ref/(U, i32))\n", " = 1", "3", "let f = pick<U>\n    let r = f(y@ref, o)", "let f = pick<(U, i32)>\n    let r = f(y@ref, p)", "e")]
    [InlineData("item in a tuple", "func pick<T>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q => o\nspecialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => e\nfunc g<U>(o: ref/U, p: ref/(U, i32))\n", " = 1", "3", "let t = (pick<U>, 1)\n    let f = t.0\n    let r = f(y@ref, o)", "let t = (pick<(U, i32)>, 1)\n    let f = t.0\n    let r = f(y@ref, p)", "e")]
    [InlineData("item returned", "func pick<T>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q => o\nspecialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => e\nfunc id<F>(f: F) -> F => f@move\nfunc g<U>(o: ref/U, p: ref/(U, i32))\n", " = 1", "3", "let f = id(pick<U>)\n    let r = f(y@ref, o)", "let f = id(pick<(U, i32)>)\n    let r = f(y@ref, p)", "e")]
    [InlineData("ref of an item", "func pick<T>(e: ref/i32 during q, o: ref/T during q) -> ref/T during q => o\nspecialize func pick<i32>(e: ref/i32 during q, o: ref/i32 during q) -> ref/i32 during q => e\nfunc g<U>(o: ref/U, p: ref/(U, i32))\n", " = 1", "3", "let f0 = pick<U>\n    let f = f0@ref\n    let r = f(y@ref, o)", "let f0 = pick<(U, i32)>\n    let f = f0@ref\n    let r = f(y@ref, p)", "e")]
    [InlineData("length", "func pick<length M>(e: ref/[2 of i32] during q, o: ref/[M of i32] during q) -> ref/[M of i32] during q => o\nspecialize func pick<2>(e: ref/[2 of i32] during q, o: ref/[2 of i32] during q) -> ref/[2 of i32] during q => e\nfunc g<length N>(o: ref/[N of i32], p: ref/[3 of i32])\n", ": [2 of i32] = [1, 2]", "[3, 4]", "let r = pick(y@ref, o)", "let r = pick(y@ref, p)", "e")]
    [InlineData("method", "struct Rk\n    public init() => ()\n    public func prefer<T>(self: ref/Self, score: ref/i32 during q, item: ref/T during q) -> ref/T during q => item\n    specialize func prefer<i32>(self: ref/Self, score: ref/i32 during q, item: ref/i32 during q) -> ref/i32 during q => score\nfunc g<U>(k: ref/Rk, o: ref/U, p: ref/(U, i32))\n", " = 1", "3", "let r = k.prefer(y@ref, o)", "let r = k.prefer(y@ref, p)", "score")]
    public void ACallThatMaySelectASpecializationIsErased(string name, string declarations, string value, string written, string call, string apart, string kept)
    {
        _ = name;
        string Of(string at, bool held) => MirBorrowsTest.Records(
            $"func see<T>(t: ref/T) => ()\n{declarations}    var y{value}\n    {at}\n" +
            $"{(held ? $"    y = {written}\n    see(r@ref)\n" : $"    see(r@ref)\n    y = {written}\n")}public func main() => ()\n");
        var specialization = $"IncompatibleContractImplementation_Kd {kept}";
        var both = $"{specialization}; ComparisonLoanConflict_Kd y = {written}";
        Assert.Equal((both, specialization, both), (Of(call, true), Of(call, false), Of(apart, true)));
    }

    // SPEC 8.2.3, 15.6.4 (PLAN G2295): an erased callee's Types are read in the calling definition's view, a Function value's as a
    // requirement's: under `E is Node` its `ref/E` holds no i32, under `E is i32` it holds y.
    // Rule R (SPEC 15.6.4; DECISIONS Q34): the result stands at the input's Origin, whatever E is, so both keep y.
    [Theory]
    [InlineData("type", "struct Node\n    public let id: i32\n    public init(id: i32) => self.id = id\nfunc g<E>(f: (ref/i32) -> ref/E)\n    E is {0}\n", " = 1", "3", "Node", "i32")]
    [InlineData("length", "func g<length N, E>(f: (ref/[2 of i32]) -> ref/E)\n    E is {0}\n", ": [2 of i32] = [1, 2]", "[3, 4]", "[N of i64]", "[N of i32]")]
    public void AnErasedCalleeReadsTheCallersIdentities(string name, string declarations, string value, string written, string apart, string meets)
    {
        _ = name;
        string Of(string type) => MirBorrowsTest.Records(
            $"func see<T>(t: ref/T) => ()\n{declarations.Replace("{0}", type, StringComparison.Ordinal)}    var y{value}\n    let r = f(y@ref)\n    y = {written}\n    see(r@ref)\npublic func main() => ()\n");
        var conflict = $"ComparisonLoanConflict_Kd y = {written}";
        Assert.Equal((conflict, conflict), (Of(apart), Of(meets)));
    }

    // SPEC 15.6.4, 8.2.3 (PLAN G2295; M's label ruling): Fits reads no Contract or capability Constraint, so an abstract part keeps an
    // argument whose Type its Constraint would rule out (a string is no Shape and is not Copy): Refuted never comes from assuming the
    // identity, and an unproven absence of retention never permits access, so the write is an Error by the letter; the way out states the
    // row's Origin. The method's omitted result would name self alone (SPEC 15.4.3 rule 1), so the first form writes both.
    [Theory]
    [InlineData("projection", "contract Shape\n    func area(self: ref/Self) -> i32\ncontract Scene\n    associate Item is Shape\n    func find(self: ref/Self, name: ref/string) -> ref/Self.Item{0}\nfunc g<S>(s: ref/S)\n    S is Scene\n", " during (self and name)", " during self", "let r = s.find(y@ref)")]
    [InlineData("parameter", "func g<T>(xs: ref/Array<T>{0}, f: (ref/Array<T>{0}, ref/string) -> ref/T{0})\n    T is Copy\n", "", " during a", "let r = f(xs, y@ref)")]
    public void AnAbstractPartsConstraintIsNotRead(string name, string declarations, string kept, string stated, string call)
    {
        _ = name;
        string Of(string origin) => MirBorrowsTest.Records(
            $"func see<T>(t: ref/T) => ()\n{declarations.Replace("{0}", origin, StringComparison.Ordinal)}    var y: string = \"a\"\n    {call}\n    y = \"b\"\n    see(r@ref)\npublic func main() => ()\n");
        Assert.Equal(("ComparisonLoanConflict_Kd y = \"b\"", string.Empty), (Of(kept), Of(stated)));
    }

    // The same rule for a Callable bound (SPEC 8.10): a value of a bounded Type parameter is erased (C8), and a callee's bounds are
    // erased callables its body may call: with Origin sets its clauses relate to `x` and the result (which retains `g` without the
    // bound too); with carriers, whose hidden Origins are fixed too (R4-M36), `map`'s result retains `x`, in its contract, through `g`
    // in its body and as a call instantiates it. `g` takes the T by value, so it writes what x's T hides, where it may store a part of
    // x (PLAN G963: `store 1` of map's contract, `store 1` of its body's call); the concrete call (T = `ref/i32`) has no such part.
    // The body's call has g's call receiver at input 0 (SPEC 15.6.4, 8.10; PLAN G2296): its result may hold what g's environment holds
    // (0 Content), and x is input 1. map's own record reads its body's call so: its result and store 1 may hold what g's environment
    // holds beside x (8.10: the result may keep input Origins; 15.8.2: a captured shared reference keeps its external Origin).
    [Fact]
    public void CallableBoundsRelateTheirFixedOrigins()
    {
        var sets = Bind("struct View<T> {source}\n    let data: ref/T during source\n    public init(data: ref/T during source) => self.data = data\n" +
            "func f<F>(g: ref/F, x: View<i32>{xs}) -> View<i32>{rs}\n    F is Callable<(View<i32>{a}) -> View<i32>{b}>\n    origin a.source == xs.source\n" +
            "    origin b.source == rs.source\n    return g(x@move)\n");
        Assert.Equal("result {0 Value, 1 Value}", Declared(sets, "f"));
        Assert.Equal(["result {0 Content, 1 Value}"], ValueCalls(sets));
        var map = Bind("func map<F, T, U>(g: ref/F, x: T) -> U\n    F is Callable<(T) -> U>\n    return g(x@move)\n" +
            "var n = 1\nlet k = func (z: ref/i32) -> ref/i32 => z\nlet r = map(k@ref, n@ref)\n");
        Assert.Equal("result {0 Content, 1 Value}, store 1: own {}, reached {0 Content, 1 Value}", Declared(map, "map"));
        Assert.Equal(["result {0 Content, 1 Value}, store 1: own {}, reached {0 Content, 1 Value}"], ValueCalls(map));
        Assert.Equal(["result {1 Value}"], Calls(map, "map"));
    }

    // SPEC 15.6.4, 15.3.3 (PLAN G2278): an erased callee's own clauses relate its per-call Origins, whatever its implementation is: a
    // requirement's (one it inherits, one over a Type parameter's layer, one that states a meet on either side or a chain, one that
    // relates a storage it writes) and a virtual's, whose clause may name its Type's slot. An input that no clause relates to the output's
    // Origin is not kept: without the clause, with the clause the other way round, or with `b outlives (p and q)` at a result during p.
    // Fail-before on db06c1c12: each row that a clause adds lacked it. The last row needs no clause: its conforming Type's formation may
    // relate `w` and `z` (ALendingErasedCallableKeepsEachFixedInput's rule), so `e`, input 0, is kept.
    [Theory]
    [InlineData("contract K\n    func pick(self: ref/Self, e: uniq/i32 during b, o: ref/i32 during q) -> ref/i32 during q\n        origin b outlives q\n" + PickK, "result {1 Value, 2 Value}")]
    [InlineData("contract K\n    func pick(self: ref/Self, e: uniq/i32 during b, o: ref/i32 during q) -> ref/i32 during q\n" + PickK, "result {2 Value}")]
    [InlineData("contract K\n    func pick(self: ref/Self, e: uniq/i32 during b, o: ref/i32 during q) -> ref/i32 during q\n        origin q outlives b\n" + PickK, "result {2 Value}")]
    [InlineData("contract K\n    func pick(self: ref/Self, e: uniq/i32 during b, o: ref/i32 during q) -> ref/i32 during q\n        origin b == q\n" + PickK, "result {1 Value, 2 Value}")]
    [InlineData("contract P<E>\n    func pick(self: ref/Self, e: uniq/E during b, o: ref/E during q) -> ref/E during q\n        origin b outlives q\ncontract Kid<E>: P<E>\n    func other(self: ref/Self) -> i32\nfunc g<V>(h: ref/V, o: ref/i32, y: uniq/i32)\n    V is Kid<i32>\n    _ = h.pick(y@follow@uniq, o)", "result {1 Value, 2 Value}")]
    [InlineData("contract K\n    func pick(e: uniq/i32 during b, o: ref/i32 during p, x: ref/i32 during q) -> ref/i32 during (p and q)\n        origin b outlives (p and q)\n" + PickK3, "result {0 Value, 1 Value, 2 Value}")]
    [InlineData("contract K\n    func pick(e: uniq/i32 during b, o: ref/i32 during p, x: ref/i32 during q) -> ref/i32 during p\n        origin b outlives (p and q)\n" + PickK3, "result {1 Value}")]
    [InlineData("contract K\n    func pick(e: uniq/i32 during b, o: ref/i32 during p, x: ref/i32 during q) -> ref/i32 during q\n        origin (b and p) outlives q\n" + PickK3, "result {0 Value, 1 Value, 2 Value}")]
    [InlineData("contract K\n    func pick(e: uniq/i32 during b, o: ref/i32 during p, x: ref/i32 during q) -> ref/i32 during q\n        origin b outlives p\n        origin p outlives q\n" + PickK3, "result {0 Value, 1 Value, 2 Value}")]
    [InlineData("contract K\n    func pick(self: ref/Self, e: ref/i32 during b, o: uniq/(ref/i32 during q)) -> ()\n        origin b outlives q\nfunc g<V>(h: ref/V, o: uniq/(ref/i32 during c), y: ref/i32)\n    V is K\n    h.pick(y, o)", "store 2: own {1 Value, 2 Content}, reached {}")]
    [InlineData("open struct Base<T> {a}\n    public let t: T\n    public let k: ref/i32 during a\n    public virtual func pick(self: objref/Self, e: uniq/i32 during b) -> ref/i32 during a\n        origin b outlives a\n        return e@follow@ref\nfunc g<V>(h: objref/Base<V>{x}, y: uniq/i32 during w)\n    origin x.a == w\n    _ = h.pick(y@follow@uniq)", "result {0 Content, 1 Value}")]
    [InlineData("contract K<E, F, G>\n    func pick(e: E, f: ref/F during q) -> ref/i32 during q\nfunc g<V>(o: ref/(ref/i32 during z), y: uniq/i32 during w)\n    origin w outlives z\n    V is K<uniq/i32 during w, ref/i32 during z, ref/(ref/i32 during w) during z>\n    _ = V.pick(y@follow@uniq, o)", "result {0 Value, 1 Content}")]
    public void AnErasedCalleesOwnClausesRelateItsOrigins(string source, string expected)
        => Assert.Equal([expected], Calls(Bind(source + "\n"), "pick"));

    // SPEC 15.6.1, 15.6.4, 8.15.1 (PLAN G2479): the Types that a contract's own where clause names are well formed, so they relate its Origins
    // as `origin q outlives w`, the first row, does: a Contract's argument and a projection's identity. The relation the other way round, and
    // one within a nested signature (its own premise, SPEC 15.3.4), leave `c` out. Fail-before on b4641cfdf: the second and third rows did.
    [Theory]
    [InlineData("", "origin q outlives w", "result {0 Value, 2 Content}")]
    [InlineData("contract Mark<E>\n", "T is Mark<ref/(ref/bool during q) during w>", "result {0 Value, 2 Content}")]
    [InlineData("contract Src\n    associate Item\n", "T is Src\n    T.(Src).Item is ref/(ref/bool during q) during w", "result {0 Value, 2 Content}")]
    [InlineData("contract Mark<E>\n", "T is Mark<ref/(ref/bool during w) during q>", "result {2 Content}")]
    [InlineData("contract Mark<E>\n", "T is Mark<(ref/(ref/bool during q) during w) -> ()>", "result {2 Content}")]
    public void AWhereClausesTypesRelateItsContractsOrigins(string declarations, string clause, string expected)
        => Assert.Equal(expected, Declared(Bind($"{declarations}func g<T>(c: uniq/i32 during q, m: T, d: ref/bool during w) -> ref/i32 during w\n    {clause}\n    return $abort(\"x\")\n"), "g"));

    // The same, as each call instantiates them (`K is Mark<ref/T during w>` gives OwnedOrigins(T) outlives w, here q): a visible callee and a
    // requirement on an abstract Self; then a Type identity and a Type whose declaration states the relation, whose input, as the call
    // instantiates it, relates the caller's Origins alone. Fail-before on b4641cfdf: the borrow (`b`, `c`) was not kept.
    [Theory]
    [InlineData("func g<T, K>(k: K, b: ref/T, d: ref/bool during w) -> ref/i32 during w\n    K is Mark<ref/T during w>\n    return $abort(\"x\")\nfunc u(b: ref/(ref/i32 during q), k: Mk<ref/i32 during q> during w, d: ref/bool during w)\n    origin q outlives w\n    _ = g(k, b, d)", "result {0 Content, 1 Content, 2 Content}")]
    [InlineData("contract R\n    func g<T, K>(self: ref/Self, k: K, b: ref/T, d: ref/bool during w) -> ref/i32 during w\n        K is Mark<ref/T during w>\nfunc u<V>(h: ref/V, b: ref/(ref/i32 during q), k: Mk<ref/i32 during q> during w, d: ref/bool during w)\n    V is R\n    origin q outlives w\n    _ = h.g(k, b, d)", "result {0 Content, 1 Content, 2 Content, 3 Content}")]
    [InlineData("func g<T>(c: uniq/i32 during q, m: Option<T>, d: ref/bool during w) -> ref/i32 during w\n    T is ref/(ref/bool during q) during w\n    return $abort(\"x\")\nfunc u(c: uniq/i32 during q, m: Option<ref/(ref/bool during q) during w>, d: ref/bool during w)\n    origin q outlives w\n    _ = g(c, m@move, d)", "result {0 Value, 1 Content, 2 Content}")]
    [InlineData("struct Rel {x, y}\n    origin x outlives y\n    public var p: Option<(ref/bool during x, ref/bool during y)>\nfunc g<T>(c: uniq/i32 during q, m: Option<T>, d: ref/bool during w) -> ref/i32 during w\n    T is Rel{n}\n    origin n.x == q\n    origin n.y == w\n    return $abort(\"x\")\nfunc u(c: uniq/i32 during q, m: Option<Rel{n}>, d: ref/bool during w)\n    origin n.x == q\n    origin n.y == w\n    _ = g(c, m@move, d)", "result {0 Value, 1 Content, 2 Content}")]
    public void AWhereClausesTypesRelateACallsOrigins(string source, string expected)
    {
        var c = Bind("contract Mark<E>\nstruct Mk<Y> {c}\n    Self is Copy\n    Self is Mark<ref/Y during c>\n    public init() => ()\n" + source + "\n");
        Assert.Equal([expected], ValueCalls(c).Concat(Calls(c, "g")));
    }

    // SPEC 15.6.4, 15.2.3 (PLAN G2411): an abstract part, a projection included, is an occurrence of its owned atom, which the
    // premises relate. Behind a borrow, written by the Type or by a Field alone, an rc payload's included: `Owned` (stated, implied by a
    // Contract, or a projection's by its base) makes it one of `static`, and a Type's well-formedness one above `s`. By value it is a source
    // of it there, but not an Owned one (O-907). None where no premise relates it, where no Type it may be states an Origin (8.2.3, 8.7.4, 8.7.5)
    // and inside a callable's signature. Fail-before on 58e8f2c98: no row named input 0.
    [Theory]
    [InlineData("b: ref/U", "", "result {1 Value}")]
    [InlineData("b: ref/U", "U is Owned", "result {0 Content, 1 Value}")]
    [InlineData("b: ref/U", "U is Own", "result {0 Content, 1 Value}")]
    [InlineData("b: ref/(Option<U>, i32)", "U is Owned", "result {0 Content, 1 Value}")]
    [InlineData("b: ref/C.(K).Item", "C is K", "result {1 Value}")]
    [InlineData("b: ref/C.(K).Item", "C is K\n    C.(K).Item is Owned", "result {0 Content, 1 Value}")]
    [InlineData("b: ref/C.(K).Item", "C is K\n    C is Owned", "result {0 Content, 1 Value}")]
    [InlineData("b: ref/C.(K).Item", "C is K\n    C.(K).Item is PrimitiveInteger", "result {1 Value}")] // what makes the projection Origin-free says nothing of C
    [InlineData("b: R<U> during l", "", "result {1 Value}")]
    [InlineData("b: R<U> during l", "U is Owned", "result {0 Content, 1 Value}")]
    [InlineData("b: R<ref/i32 during static> during l", "", "result {0 Content, 1 Value}")] // its instance, also before
    [InlineData("b: rc/(N<U> during l)", "", "result {1 Value}")]
    [InlineData("b: rc/(N<U> during l)", "U is Owned", "result {0 Content, 1 Value}")]
    [InlineData("b: ref/U, w: Option<R<U> during s>", "", "result {2 Value}")]
    [InlineData("b: ref/U, w: Option<R<U> during s>", "origin s outlives q", "result {0 Content, 1 Value, 2 Value}")]
    [InlineData("b: U, w: Option<R<U> during s>", "origin s outlives q", "result {0 Value, 1 Value, 2 Value}")]
    [InlineData("b: U", "U is Owned", "result {1 Value}")]
    [InlineData("b: ref/U", "U is PrimitiveInteger", "result {1 Value}")]
    [InlineData("b: ref/U", "U is Position", "result {1 Value}")]
    [InlineData("b: ref/U", "U is PositionRange", "result {1 Value}")]
    [InlineData("b: ref/U", "U is Option<i64>\n    U is Owned", "result {1 Value}")]
    [InlineData("b: ref/U", "U is Option<C>\n    C is Owned", "result {0 Content, 1 Value}")]
    [InlineData("b: ref/((U) -> ())", "U is Owned", "result {1 Value}")]
    public void AnAbstractPartIsAnOccurrenceOfItsOwnedOrigins(string inputs, string clauses, string expected)
        => Assert.Equal(expected, Declared(
            Bind("struct R<T> {b}\n    public let d: ref/T during b\nstruct N<T> {b}\n    public let h: Option<R<T> during b>\ncontract K\n    associate Item\ncontract Own\n    Self is Owned\n" +
                $"func g<U, C>({inputs}, x: ref/i32 during q) -> ref/i32 during q\n{(clauses.Length == 0 ? string.Empty : $"    {clauses}\n")}    return x\n"),
            "g"));

    // The same at a call (SPEC 15.6.4, the instantiated signature): an abstract part that the instance brings is what the scope that wrote it
    // states, whatever the callee states: at a direct call, at a function's call of itself, at a requirement on an abstract Self and in a
    // method whose clause states it of its struct's parameter; a Closure's captures and a Function Item are no other case. One that the
    // writer identifies with a constructed Type is walked as that Type (8.2.3; the last two). The twins state nothing, or a closed Contract. Fail-before on 58e8f2c98: each row with `Owned` lacked input 0's Content.
    [Theory]
    [InlineData("func g<V>(b: ref/V, x: ref/i32 during p)\n    V is Owned\n    _ = rd(b, x)", "result {0 Content, 1 Value}")]
    [InlineData("func g<V>(b: ref/V, x: ref/i32 during p)\n    _ = rd(b, x)", "result {1 Value}")]
    [InlineData("func g<U, V>(b: ref/U, x: ref/i32 during q, v: ref/V) -> ref/i32 during q\n    V is Owned\n    return g<V, i32>(v, x, 0@ref)", "result {0 Content, 1 Value}", "g")]
    [InlineData("func g<U, V>(b: ref/U, x: ref/i32 during q, v: ref/V) -> ref/i32 during q\n    return g<V, i32>(v, x, 0@ref)", "result {1 Value}", "g")]
    [InlineData("func g<H, V>(h: ref/H, b: ref/V, x: ref/i32 during p)\n    H is Rq\n    V is Owned\n    _ = h.rq(b, x)", "result {1 Content, 2 Value}", "rq")]
    [InlineData("func g<H, V>(h: ref/H, b: ref/V, x: ref/i32 during p)\n    H is Rq\n    _ = h.rq(b, x)", "result {2 Value}", "rq")]
    [InlineData("struct S<V>\n    public func g<H>(self: ref/Self, h: ref/H, b: ref/V, x: ref/i32 during p)\n        H is Rq\n        V is Owned\n        _ = h.rq(b, x)", "result {1 Content, 2 Value}", "rq")]
    [InlineData("struct S<V>\n    public func g<H>(self: ref/Self, h: ref/H, b: ref/V, x: ref/i32 during p)\n        H is Rq\n        V is PrimitiveInteger\n        _ = h.rq(b, x)", "result {2 Value}", "rq")]
    [InlineData("func g<V>(b: ref/V, x: ref/i32 during p)\n    V is Owned\n    let f = rd<V>\n    _ = f(b, x)", "result {0 Content, 1 Value}")]
    [InlineData("func g<V>(z: V, x: ref/i32 during p)\n    V is Owned\n    let c = func [z@ref] (y: ref/i32 during p) -> ref/i32 during p => y\n    _ = c(x)", "result {0 Content, 1 Value}")]
    [InlineData("func g<V>(z: V, x: ref/i32 during p)\n    let c = func [z@ref] (y: ref/i32 during p) -> ref/i32 during p => y\n    _ = c(x)", "result {1 Value}")]
    [InlineData("func g<V, W>(z: V, x: ref/i32 during p)\n    V is (W, i32)\n    W is PrimitiveInteger\n    V is Owned\n    let c = func [z@ref] (y: ref/i32 during p) -> ref/i32 during p => y\n    _ = c(x)", "result {1 Value}")]
    [InlineData("func g<V>(z: V, x: ref/i32 during p, t: ref/i32 during b, s: ref/i32 during a)\n    V is (ref/i32 during a, ref/i32 during b)\n    origin a outlives p\n    let c = func [z@ref] (y: ref/i32 during p) -> ref/i32 during p => y\n    _ = c(x)", "result {0 Content, 1 Value}")]
    public void ACallsAbstractPartIsWhatItsWriterStates(string source, string expected, string callee = "rd")
    {
        var c = Bind($"contract Rq\n    func rq<U>(self: ref/Self, b: ref/U, x: ref/i32 during q) -> ref/i32 during q\nfunc rd<U>(b: ref/U, x: ref/i32 during q) -> ref/i32 during q => x\n{source}\n");
        Assert.Equal([expected], ValueCalls(c).Concat(Calls(c, callee)));
    }

    // The same for SPEC 15.5's fact (TyCtxt.SharedLending, the rows below): the clause makes `self`, past its shared layer, the input that the
    // result's exclusive position may borrow from. Fail-before on b4641cfdf: the where Type gave no row.
    [Theory]
    [InlineData("origin self outlives w", "result: 0 ref/i32")]
    [InlineData("T is Mark<ref/(ref/bool during self) during w>", "result: 0 ref/i32")]
    [InlineData("T is Mark<ref/(ref/bool during w) during self>", "")]
    public void AWhereClausesTypesRelateALendersOrigins(string clause, string expected)
    {
        var c = MinimalEmissionTest.Analyze("contract Mark<E>\nstruct Cells {a}\n    let cellar: raw/(ref/i32 during a) during self\n    let first: ref/i32 during a\n" +
            $"    func slot<T>(self: ref/Self, m: T, d: ref/bool during w) -> uniq/(ref/i32 during self.a) during w\n        {clause}\n        return $abort(\"x\")\n");
        Assert.Equal(expected, LentRows(c));
    }

    // The same, published (SPEC 15.6.2): `c` is written while the result that may hold its borrow is read; the twins write `c` first.
    [Theory]
    [InlineData("T is Mark<ref/(ref/bool during q) during w>", true, "ComparisonLoanConflict_Kd c@follow = 5")]
    [InlineData("T is Mark<ref/(ref/bool during q) during w>", false, "")]
    [InlineData("origin q outlives w", true, "ComparisonLoanConflict_Kd c@follow = 5")]
    [InlineData("origin q outlives w", false, "")]
    public void AWhereClausesTypesKeepTheResultsLoan(string clause, bool live, string records)
        => Assert.Equal(records, MirBorrowsTest.Records("contract Mark<E>\nstruct Mk<Y> {c}\n    Self is Copy\n    Self is Mark<ref/Y during c>\n    public init() => ()\n" +
            $"func g<T>(c: uniq/i32 during q, m: T, a: ref/bool during q, d: ref/bool during w) -> ref/i32 during w\n    {clause}\n    return c@follow@ref\n" +
            "func u(c: uniq/i32 during q, m: Mk<ref/bool during q> during w, a: ref/bool during q, d: ref/bool during w) -> i32\n    origin q outlives w\n" +
            (live ? string.Empty : "    c@follow = 5\n") + "    let r = g(c, m, a, d)\n" + (live ? "    c@follow = 5\n" : string.Empty) + "    return r@follow\npublic func main() => ()\n"));

    // A call through a Function Item reads its function's clauses and the Types that its where clause names under the Item's substitution, and
    // nothing of the Type that declares it (SPEC 15.6.4; PLAN G2498): `T outlives static` keeps the borrow that `b` holds. Fail-before on
    // edf248bef: the write was accepted.
    [Theory]
    [InlineData("g<ref/i32 during q, Mk<ref/i32 during q> during static>", true)]
    [InlineData("g<ref/i32 during q, Mk<ref/i32 during q> during static>", false)]
    [InlineData("g", true)]
    [InlineData("g", false)]
    public void AnItemsWhereTypesRelateItsCallsOrigins(string callee, bool live)
        => Assert.Equal(live ? "ComparisonLoanConflict_Kd c@follow = 5" : string.Empty, MirBorrowsTest.Records("contract Mark<E>\nstruct Mk<Y> {c}\n    Self is Copy\n    Self is Mark<ref/Y during c>\n    public init() => ()\n" +
            "func g<T, K>(k: K, t: ref/T) -> ref/i32 during static\n    K is Mark<ref/T during static>\n    return $abort(\"x\")\n" +
            "func u(c: uniq/i32 during q, k: Mk<ref/i32 during q> during static) -> i32\n    origin q outlives static\n" + (live ? string.Empty : "    c@follow = 5\n") +
            $"    let b: ref/i32 during q = c@follow@ref\n    let f = {callee}\n    let r = {(callee == "g" ? "g" : "f")}(k, b@ref)\n".Replace("    let f = g\n", string.Empty) +
            (live ? "    c@follow = 5\n" : string.Empty) + "    return r@follow\npublic func main() => ()\n"));

    // SPEC 15.6 Holders ("tied to an argument only where 15.6.4 lets it retain that argument"): such a Type ties nothing, as no value of it is an
    // argument: the result stays untied, so what is stored through it keeps its Loan past the holder, whatever relation the clause gives
    // (M's review of G2479). Fail-before on 3f3866150: the result counted as tied to `x`, and `m.append` was accepted (77 for 5, native).
    // Rule R (SPEC 15.6, 15.6.4; DECISIONS Q34): mk0 chooses a and b per call, and u's own b "only bounds" what s names there, so m's Loan
    // reaches no Origin that lives on past s: both writes are valid. The native's later read is unsafe code's (5.2.2, condition 5 of 5.2.1).
    [Theory]
    [InlineData("k: K", "K is Mark<ref/(ref/i32 during a) during b>", "let k: Mk<ref/i32 during b> during b = Mk<ref/i32 during b>.init()")]
    [InlineData("k: Option<K>", "K is ref/(ref/i32 during a) during b", "let k: Option<ref/(ref/i32 during b) during b> = .None")]
    [InlineData("k: K", "K is Mark<Option<(ref/(ref/i32 during a) during b, bool)>>", "let k: Nk<ref/i32 during b> during b = Nk<ref/i32 during b>.init()")]
    public void AWhereClausesTypesTieNothing(string input, string clause, string argument)
    {
        var declarations = "contract Mark<E>\nstruct Mk<Y> {c}\n    Self is Copy\n    Self is Mark<ref/Y during c>\n    public init() => ()\n" +
            "struct Nk<Y> {c}\n    Self is Copy\n    Self is Mark<Option<(ref/Y during c, bool)>>\n    public init() => ()\n" +
            "struct Sk {a}\n    public var t: uniq/(ref/i32 during a) during a\n    public init(t: uniq/(ref/i32 during a) during a) => self.t = t@move\n" +
            "    public func put(self: uniq/Self, v: ref/i32 during a) => self.t@follow = v\n" +
            $"func mk0<K>(x: ref/i32 during a, {input}) -> Sk during b\n    {clause}\n    return $abort(\"x\")\nfunc eat<T>(t: T) => ()\n";
        foreach (var write in new[] { "m.append(7)", "()" })
        {
            Assert.Equal(string.Empty, MirBorrowsTest.Records(
                $"{declarations}func u(x: ref/i32 during b, m: uniq/Array<i32> during b)\n    {argument}\n    var s = mk0(x, k)\n    s.put(m[0]@ref)\n    eat(s@move)\n    {write}\npublic func main() => ()\n"));
        }
    }

    // SPEC 15.6 Holders, 15.6.1 (PLAN G2498, G2485): the domain of an associated Type that an enclosing declaration applies among a nested
    // signature's inputs (its input, a where Type, its result), or that a Field's nested signature applies (Hf's formation), relates the
    // enclosing Origins in the nested body and ties nothing: the nested result stays untied. One rule for every walk (OriginPremiseRule.Domain).
    // Rule R (SPEC 15.6; DECISIONS Q34): the `b` that the nested result writes "only bounds the value's own one, by variance; that bound passes
    // no Loan", so s keeps m's Loan at an Origin of its own and both writes are valid. The natives of these shapes (g2485/rd/p/ta-*-d-i, 77
    // for 5) read the slot again by a raw pointer: unsafe code that "meets condition 5 of 5.2.1 for every such value" (5.2.2). The last row's
    // Closure holds p at that same b and is called Exclusive, so b is what p's Type names, the body's own: the write conflicts.
    [Theory]
    [InlineData("<X>", ", o: X, h: (Option<X.(KV).View(a, b)>) -> i32", "    X is KV\n", false, false)]
    [InlineData("<X, K>", ", o: X, k: K", "    X is KV\n    K is Mark<(Option<X.(KV).View(a, b)>) -> i32>\n", false, false)]
    [InlineData("<X>", ", o: X", "    X is KV\n    X is Owned\n", true, false)]
    [InlineData("", ", k: Option<Hf<S0>{h}>", "    origin h.q == a\n    origin h.w == b\n", false, false)]
    [InlineData("", ", z: ref/i32 during b, p: uniq/(ref/i32 during b) during b", "", false, true)]
    public void AnEnclosingDomainTiesNothing(string generics, string inputs, string clauses, bool result, bool holds)
    {
        var nested = holds ? "    var mkn = func [p@move, z] (y: ref/i32 during a) -> Sk during b\n        p@follow = z\n" : "    func mkn(y: ref/i32 during a) -> Sk during b\n";
        foreach (var write in new[] { "m.append(7)", "()" })
        {
            Assert.Equal(holds && write != "()" ? "CallActivationConflict_Kd m.append(7)" : string.Empty, MirBorrowsTest.Records(
                $"{Domains}struct Sk {{a}}\n    public var t: uniq/(ref/i32 during a) during a\n    public init(t: uniq/(ref/i32 during a) during a) => self.t = t@move\n" +
                "    public func put(self: uniq/Self, v: ref/i32 during a) => self.t@follow = v\nfunc eat<T>(t: T) => ()\n" +
                $"func u{generics}(x: ref/i32 during a, m: uniq/Array<i32> during b{inputs}){(result ? " -> (Option<X.(KV).View(a, b)>) -> i32" : string.Empty)}\n{clauses}" +
                nested + "        return $abort(\"x\")\n" +
                $"    var s = mkn(x)\n    s.put(m[0]@ref)\n    eat(s@move)\n    {write}\n{(result ? "    return $abort(\"x\")\n" : string.Empty)}public func main() => ()\n"));
        }
    }

    // SPEC 15.5 (PLAN G2498, G2485, G2490): the same domain lends nothing to an exclusive lender: `ww`'s storage holds static borrows only,
    // and its layer lasts the result's position by no domain, of the enclosing declaration's input, a Field's or a Case payload's in it, or
    // a Field's or a Case payload's in the callee's own input; in either declaration order. Fail-before on 7eb649966: each was accepted
    // (natives of the same shapes, g2485/rd/p/lk-*-d-i: 9 for 7; the payloads g2485/m-review/r3/p/lk-own-ed2-i, ln-edom-i).
    [Theory]
    [InlineData("<X>", ", o: X, h: (Option<X.(KV).View(u2, u)>) -> i32", "    X is KV\n", true)]
    [InlineData("", ", m: Option<Hf<S0>{h}>", "    origin h.q == u2\n    origin h.w == u\n", true)]
    [InlineData("", ", m: Option<Hf<S0>{h}>", "    origin h.q == u2\n    origin h.w == u\n", false)]
    [InlineData("", ", m: Option<Ef<S0>{h}>", "    origin h.q == u2\n    origin h.w == u\n", true)]
    [InlineData("", ", m: Option<Ef<S0>{h}>", "    origin h.q == u2\n    origin h.w == u\n", false)]
    public void ADomainLendsNothing(string generics, string inputs, string clauses, bool enclosing)
    {
        const string P = "func p(kk: (rc/Q0, ref/i32 during static), ww: uniq/(ref/i32 during static) during u2, zz: ref/(ref/i32 during a) during u";
        const string Lender = " -> uniq/(ref/i32 during a) during u\n";
        var declarations = "struct Q0\n    public let cellar: raw/(ref/i32 during static) during self\n" + (enclosing
            ? $"func stash{generics}(k: (rc/Q0, ref/i32 during static), w: uniq/(ref/i32 during static) during u2, z: ref/(ref/i32 during a) during u{inputs})\n{clauses}    {P}){Lender}        return $abort(\"x\")\n"
            : $"{P}{inputs}){Lender}{clauses}    return $abort(\"x\")\n") + "public func main() => ()\n";
        foreach (var source in new[] { Domains + declarations, declarations + Domains })
        {
            Assert.StartsWith("UnprovenConstraint_Kd", MirBorrowsTest.Records(source));
        }
    }

    // SPEC 15.6.1, 15.6.4 (PLAN G2498, G2485): the valid twin of the first row above: the nested body assumes the enclosing domain, so `ww`
    // outlives the result's position by u2 outlives u (g2485/rd/p/lk-in-d-v). Refused on 4bb46f279, before the domain was a relation.
    [Fact]
    public void ANestedBodyAssumesAnEnclosingDomain()
    {
        const string Declarations = "func stash<X>(w: uniq/(ref/i32 during a) during u2, z: ref/(ref/i32 during a) during u, o: X, h: (Option<X.(KV).View(u2, u)>) -> i32) -> " +
            "uniq/(ref/i32 during a) during u\n    X is KV\n    func p(ww: uniq/(ref/i32 during a) during u2, zz: ref/(ref/i32 during a) during u) -> " +
            "uniq/(ref/i32 during a) during u\n        return ww\n    return p(w, z)\npublic func main() => ()\n";
        foreach (var source in new[] { Domains + Declarations, Declarations + Domains })
        {
            Assert.Equal(string.Empty, MirBorrowsTest.Records(source));
        }
    }

    // SPEC 15.6.4 (DECISIONS R4-M52 as amended; PLAN G2278): where an output of an erased callable lends, names a per-call Origin, its
    // implementation may relate any two fixed Origins of its inputs, so each input that the result can hold is kept. The last: the bounded
    // callee may keep `x` in its environment, past its call receiver, input 0 (SPEC 15.6.4, 8.10; PLAN G2296; fail-before on ff7caa359:
    // nothing was stored).
    [Theory]
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> ref/i32 during q\nfunc g<V>(h: ref/V, y: uniq/i32 during w)\n    V is K<uniq/i32 during w>\n    _ = h.pick(y@follow@uniq)", "result {0 Value, 1 Value}")] // a requirement
    [InlineData("contract K<E>\n    func pick(self: ref/Self during q, e: E) -> E\nfunc g<V>(h: ref/V, y: ref/i32 during w)\n    V is K<ref/i32 during w>\n    _ = h.pick(y)", "result {0 Content, 1 Value}")] // no output lends: the fixed Origins alone relate
    [InlineData("contract K<E>\n    func pick(e: E, f: ref/i32 during q) -> ref/i32 during q\nfunc g<V>(o: ref/i32, y: uniq/i32 during w)\n    V is K<uniq/i32 during w>\n    _ = V.pick(y@follow@uniq, o)", "result {1 Value}")] // one fixed Origin has nothing to meet
    [InlineData("contract K<E, F>\n    func pick<Q>(e: E, f: ref/F during q, k: ref/Q) -> ref/i32 during q\nfunc g<V>(f: ref/(ref/i32 during v), y: uniq/i32 during w, k: ref/(ref/i32 during u))\n    V is K<uniq/i32 during w, ref/i32 during v>\n    _ = V.pick(y@follow@uniq, f, k)", "result {0 Value, 1 Content}")] // the own Q is opaque
    [InlineData("func g(f: ref/((ref/(ref/i32 during c), Option<uniq/i32 during w>) -> ref/i32), t: ref/(ref/i32 during c), y: uniq/i32 during w)\n    _ = f(t, .Some(y@follow@uniq))", "result {0 Content, 1 Value}")] // a Function value
    [InlineData("contract K<E>\n    func pick(e: ref/i32 during q, o: ref/E during q) -> ref/E during q\nfunc g<V, E>(o: ref/E, y: ref/i32)\n    V is K<E>\n    _ = V.pick(y, o)", "result {0 Value, 1 Value}")] // `E` may be i32 (Fits, PLAN G2295)
    [InlineData("struct Ca {at}\n    public let v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\nfunc g<F>(f: uniq/F, x: Ca during w)\n    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n    f@follow(x@move)", "store 0: own {}, reached {0 Value, 1 Value}")] // PLAN G2296: f's environment, reached through its receiver, may keep `x`
    public void ALendingErasedCallableKeepsEachFixedInput(string source, string expected)
    {
        var c = Bind(source + "\n");
        Assert.Equal([expected], ValueCalls(c).Concat(Calls(c, "pick")));
    }

    // SPEC 15.6.4 ("storage reached through a Closure's captures"), 8.10 (M's ruling on PLAN G2296): a Callable-bounded call reads its
    // environment through its call receiver, input 0, and may write what it captured into the argument it writes (`store 1` keeps input 0):
    // `uniq/F` and F consumed also write into that environment (`store 0`), `ref/F` writes nothing through it; a Function value has no
    // receiver input, its Owned environment holding no Loan. Fail-before on ff7caa359: the three bounded rows, which had no input 0 (`o` was
    // input 0 and kept only its own Content, as the Function value's row does).
    [Theory]
    [InlineData("f: uniq/F", "uniq, ", "f@follow", "store 0: own {}, reached {0 Value, 1 Content}, store 1: own {0 Value, 1 Content}, reached {}")]
    [InlineData("f: ref/F", "", "f", "store 1: own {0 Content, 1 Content}, reached {}")]
    [InlineData("f: F", "owner, ", "f@move", "store 0: own {}, reached {0 Value, 1 Content}, store 1: own {0 Value, 1 Content}, reached {}")]
    [InlineData("f: uniq/((uniq/(Ca during w)) -> ())", null, "f@follow", "store 0: own {0 Content}, reached {}")]
    public void ABoundedCallWritesWhatItsReceiverHoldsIntoItsArgument(string callee, string? receiver, string call, string expected)
    {
        var c = Bind("struct Ca {at}\n    public let v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\n" +
            $"func g{(receiver is null ? string.Empty : "<F>")}({callee}, o: uniq/(Ca during w))\n" +
            (receiver is null ? string.Empty : $"    origin j.at == w\n    F is Callable<{receiver}(uniq/Ca{{j}}) -> ()>\n") + $"    {call}(o@follow@uniq)\n");
        Assert.Equal([expected], ValueCalls(c));
    }

    // SPEC 15.6.4 (β′; DECISIONS R4-M154): the callables a callee's premises and inputs hand its body are erased callables it may call: each
    // requirement of a Contract premise on its subject with the Contract reference's bindings (a builder of Self from a Contract Type
    // argument, a writer through `uniq/Self`, one returning an associated Type) and a Function value in a nominal Field retain `y` in
    // `slot`'s referent beside its own Content (and `m`'s carriers); a requirement whose borrowed input's Origin is its own relates nothing
    // (SPEC 15.3.7). A requirement call on an abstract Self is erased itself: `T.mk(y)`'s result retains `y`, or nothing, untied. Each
    // callable that takes `y: E` (or `r: E`) by value writes what that E hides (PLAN G963: SPEC 15.6.4 route 2 for its own parameter),
    // where it may store a part of its argument (`*r.0 = r.1`) and what it reaches through `uniq/Self`: `store 1` (and `T.mk`'s `store 0`);
    // Holds' slot hides that storage too, its `T.Box` built over E (per carrier, R4-M154 Revision 3). MkE's bound generic premise and Mk's
    // non-generic one reach CallRetention through TyCtxt.RequirementSignatures, the bound reference and the declaration's own reference (selfcall SF-15 item 3 as amended by T).
    // A Function value held in a Field is of a common Function Type, Owned (design-t 14.1 F2: SPEC 15.6.4's hidden-environment sentence),
    // so Maker's m (2) is kept nowhere; wrap is handed only E, so Holds' slot keeps y with no per-carrier fill of its own content.
    [Theory]
    [InlineData("contract MkE<E>\n    func mk(r: E) -> Self\nfunc f<T, E>(slot: uniq/T, y: E) -> ()\n    T is MkE<E>\n    slot@follow = T.mk(y@move)", "store 0: own {0 Content, 1 Value}, reached {}, store 1: own {}, reached {1 Value}", "result {0 Value}, store 0: own {}, reached {0 Value}")]
    [InlineData("contract Absorb<E>\n    func absorb(self: uniq/Self, r: E) -> ()\nfunc f<T, E>(slot: uniq/T, y: E) -> ()\n    T is Absorb<E>\n    slot.absorb(y@move)", "store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Value}, store 1: own {}, reached {0 Content, 1 Value}", "")]
    [InlineData("contract Holds<E>\n    associate Box\n    func wrap(r: E) -> Self.Box\nfunc f<T, E>(slot: uniq/T.Box, y: E) -> ()\n    T is Holds<E>\n    slot@follow = T.wrap(y@move)", "store 0: own {0 Content, 1 Value}, reached {1 Value}, store 1: own {}, reached {1 Value}", "")]
    [InlineData("struct Maker<E, T>\n    public var make: (E) -> T\nfunc f<T, E>(slot: uniq/T, y: E, m: Maker<E, T>) -> ()\n    slot@follow = m.make(y@move)", "store 0: own {0 Content, 1 Value}, reached {}, store 1: own {}, reached {1 Value}", "")]
    [InlineData("contract Mk\n    func mk(r: ref/i32) -> Self\nfunc f<T>(slot: uniq/T, y: ref/i32 during o) -> ()\n    T is Mk\n    slot@follow = T.mk(y)", "store 0: own {0 Content}, reached {}", "untied")]
    public void PremisesAndInputsHandTheirCallables(string function, string expected, string call)
    {
        var c = Bind(function + "\n");
        Assert.Equal((expected, call), (Declared(c, "f"), string.Join(" | ", Calls(c, "mk"))));
    }

    // SPEC 15.6.4 ("through its result or its writes"; PLAN G935, R1.3; the owner's O-359 (a)): storage of the callee's own T keeps an input
    // the premise closure does not decide, an Origin-free one as a raw one, where a callable the contract hands the body takes it: by
    // `mk`'s result in dst's own storage only; by `setN`, a writer through a `uniq/Self` receiver, also where a value of T reaches past
    // its hidden references (the reached rows; fail-before on the unit's prototype 16: neither kept `1 Value`). A `ref/Self` receiver
    // writes nothing, in `*self` or past it (15.6.4 "never through a shared Loan", 5.2.1 condition 3), so `setQ` keeps `p` nowhere
    // (fail-before on prototype 16: `own {0 Content, 1 Value}, reached {1 Value}`, which rejected the valid setQRefParamOk).
    [Theory]
    [InlineData("contract MkN\n    func mk(n: u64) -> Self\nfunc f<T>(dst: uniq/T, v: u64)\n    T is MkN\n    return", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("contract SetN\n    func setN(self: uniq/Self, n: u64)\nfunc f<T>(dst: uniq/T, v: u64)\n    T is SetN\n    return", "store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Value}")]
    [InlineData("contract SetQR\n    func setQ(self: ref/Self, q: raw/u8)\nfunc f<T>(dst: uniq/T, p: raw/u8)\n    T is SetQR\n    return", "store 0: own {0 Content}, reached {}")]
    public void AHandedCallableKeepsAnInputByItsResultOrItsWrites(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 8.2.3 ("identity is closed under replacement inside any Type"), 15.6.4 ("through its result or its writes"; G935's review of
    // 78e4f9829, F's ruling 52): at a call read in the callee's terms, a handed callable's Types are judged under the callee's identity
    // premises (Identical, the one Type test of Filled's Takes, Returns and Writes). With `T is U` a handed `mk: (E) -> U` returns a T, so
    // slot's own storage keeps y (Rb); with `E is D` a writer `set: (uniq/T, D)` takes y (Tb). Without the premise neither keeps y (Rc,
    // Tc), though the call binds both Types alike. Fail-before on 5f22c9b6c: Rb and Tb kept no `1 Value`. Identity is closed under
    // replacement inside any Type, so with `E is D` a writer `set: (uniq/T, B<D>)` takes `y: B<E>` (S1, F's ruling 55; fail-before on
    // a6e0d4be4: no `1 Value`); without the premise it does not (S1c).
    [Theory]
    [InlineData("func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    T is U\n    return\nfunc mku(q: u64) -> u64 => q\nfunc g(x: uniq/u64, v: u64)\n    f(x, v, mku)", true)]
    [InlineData("func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    return\nfunc mku(q: u64) -> u64 => q\nfunc g(x: uniq/u64, v: u64)\n    f(x, v, mku)", false)]
    [InlineData("func f<T, E, D>(slot: uniq/T, y: E, set: (uniq/T, D) -> ()) -> ()\n    E is D\n    return\nfunc wru(s: uniq/u64, q: u64) => ()\nfunc g(x: uniq/u64, v: u64)\n    f(x, v, wru)", true)]
    [InlineData("func f<T, E, D>(slot: uniq/T, y: E, set: (uniq/T, D) -> ()) -> ()\n    return\nfunc wru(s: uniq/u64, q: u64) => ()\nfunc g(x: uniq/u64, v: u64)\n    f(x, v, wru)", false)]
    [InlineData(Box + "func f<T, E, D>(slot: uniq/T, y: B<E>, set: (uniq/T, B<D>) -> ()) -> ()\n    E is D\n    return\nfunc wrb(s: uniq/u64, b: B<u64>) => ()\nfunc g(x: uniq/u64, v: B<u64>)\n    f(x, v@move, wrb)", true)]
    [InlineData(Box + "func f<T, E, D>(slot: uniq/T, y: B<E>, set: (uniq/T, B<D>) -> ()) -> ()\n    return\nfunc wrb(s: uniq/u64, b: B<u64>) => ()\nfunc g(x: uniq/u64, v: B<u64>)\n    f(x, v@move, wrb)", false)]
    public void AHandedCallableIsReadUnderTheCalleesIdentityPremises(string source, bool keepsY)
    {
        var call = Calls(Bind(source + "\n"), "f").Single();
        Assert.True(keepsY == call.Split(", reached")[0].Contains("1 Value", StringComparison.Ordinal), call);
    }

    // SPEC 8.2.3, 15.6.4 (PLAN G2515, G2516; `artifacts/units/g2515/`): a callee's Type identity makes its two sides one Type at a call, read in
    // the view that reads the contract's own Types, so a result or a written storage that it makes a borrow keeps the argument: a projection
    // that the caller's premise makes a reference, a Type with several Origins or an abstract part, and a parameter that only the written Type
    // argument fixes. Each row is refused where the write stands before the last read and accepted after it. Fail-before: every row's first
    // form was accepted (91 for 7, native).
    [Theory]
    [InlineData("func g<D>(c: uniq/i32 during w, d: ref/D) -> D.(HasItem).Item\n    D is HasItem\n    D.(HasItem).Item is ref/i32 during w\n    return c@follow@ref\nfunc use<E>(c: uniq/i32 during w, d: ref/E)\n    E is HasItem\n    E.(HasItem).Item is ref/i32 during w\n    let r = g(c, d)\n", "c@follow = 2")] // rs-val
    [InlineData("contract Nx\n    associate Next is HasItem\nfunc g<D>(c: uniq/i32 during w, d: ref/D) -> D.(Nx).Next.(HasItem).Item\n    D is Nx\n    D.(Nx).Next.(HasItem).Item is ref/i32 during w\n    return c@follow@ref\nfunc use<E>(c: uniq/i32 during w, d: ref/E)\n    E is Nx\n    E.(Nx).Next.(HasItem).Item is ref/i32 during w\n    let r = g(c, d)\n", "c@follow = 2")] // rs-nst
    [InlineData("struct Bx<D>\n    D is HasItem\n    public init() => ()\n    public func get(self: ref/Self, c: uniq/i32 during w) -> D.(HasItem).Item\n        D.(HasItem).Item is ref/i32 during w\n        return c@follow@ref\nfunc use<E>(c: uniq/i32 during w, s: ref/Bx<E>)\n    E is HasItem\n    E.(HasItem).Item is ref/i32 during w\n    let r = s.get(c)\n", "c@follow = 2")] // rs-mth
    [InlineData("func f<D>(k: uniq/(D.(HasItem).Item) during s, v: ref/i32 during a)\n    D is HasItem\n    D.(HasItem).Item is ref/i32 during a\n    k@follow = v\nfunc use<E>(b: uniq/i32 during c, x: E.(HasItem).Item)\n    E is HasItem\n    E.(HasItem).Item is ref/i32 during c\n    var r = x@move\n    f<E>(r@uniq, b@follow@ref)\n", "b@follow = 2")] // wr-val
    [InlineData("func g<U>(c: uniq/i32 during w) -> U\n    U is ref/i32 during w\n    return c@follow@ref\nfunc use<V>(c: uniq/i32 during w)\n    V is ref/i32 during w\n    let r = g<V>(c)\n", "c@follow = 2")] // rx-par
    [InlineData("func f<T, X>(k: uniq/(T) during s, v: ref/i32 during a)\n    T is (X, ref/i32 during a)\n    k@follow.1 = v\nfunc use<W, Y>(b: uniq/i32 during c, x: W)\n    Y is Copy\n    W is (Y, ref/i32 during c)\n    var r = x@move\n    f<W, Y>(r@uniq, b@follow@ref)\n", "b@follow = 2")] // cx-tup
    [InlineData("struct Two<X> {a}\n    public var x: X\n    public var r: ref/i32 during a\n    public init(x: X, r: ref/i32 during a)\n        self.x = x@move\n        self.r = r\nfunc f<T, X>(k: uniq/(T) during s, v: ref/i32 during a)\n    T is (Two<X> during a)\n    k@follow.r = v\nfunc use<W, Y>(b: uniq/i32 during c, x: W)\n    Y is Copy\n    W is (Two<Y> during c)\n    var r = x@move\n    f<W, Y>(r@uniq, b@follow@ref)\n", "b@follow = 2")] // cx-str
    [InlineData("func f<T, X>(k: uniq/(T.(HasItem).Item) during s, v: ref/i32 during a)\n    T is HasItem\n    T.(HasItem).Item is (X, ref/i32 during a)\n    k@follow.1 = v\nfunc use<W, Y>(b: uniq/i32 during c, x: W.(HasItem).Item)\n    Y is Copy\n    W is HasItem\n    W.(HasItem).Item is (Y, ref/i32 during c)\n    var r = x@move\n    f<W, Y>(r@uniq, b@follow@ref)\n", "b@follow = 2")] // cx-prj
    [InlineData("func f<T, X, ZT>(k: uniq/(T) during s, v: ref/i32 during a)\n    T is ZT\n    ZT is (X, ref/i32 during a)\n    k@follow.1 = v\nfunc use<W, Y, ZW>(b: uniq/i32 during c, x: W)\n    Y is Copy\n    W is ZW\n    ZW is (Y, ref/i32 during c)\n    var r = x@move\n    f<W, Y, ZW>(r@uniq, b@follow@ref)\n", "b@follow = 2")] // cx-chn
    [InlineData("func f<T, X>(x: X, v: ref/i32 during a) -> T\n    T is (X, ref/i32 during a)\n    X is Copy\n    return (x, v)\nfunc use<W, Y>(y: Y, c: uniq/i32 during p)\n    W is (Y, ref/i32 during p)\n    Y is Copy\n    let r = f<W, Y>(y, c@follow@ref)\n", "c@follow = 2")] // cx-res
    [InlineData("func f<T>(v: ref/i32 during a, z: ref/i32 during b) -> T\n    T is (ref/i32 during a, ref/i32 during b)\n    return (v, z)\nfunc use(c: uniq/i32 during p, z: ref/i32 during q)\n    let r = f<(ref/i32 during p, ref/i32 during q)>(c@follow@ref, z)\n", "c@follow = 2")] // m2-clo
    [InlineData("func f<T>(v: ref/i32 during a, z: ref/i32 during b) -> T\n    T is (ref/i32 during a, ref/i32 during b)\n    return (v, z)\nfunc use<W>(c: uniq/i32 during p, z: ref/i32 during q)\n    W is (ref/i32 during p, ref/i32 during q)\n    let r = f<W>(c@follow@ref, z)\n", "c@follow = 2")] // m2-par
    [InlineData("func f<T, X, s/Z>(k: uniq/T, v: s/Z during a)\n    s is ref\n    T is (X, s/Z during a)\n    k@follow.1 = v\nfunc use<W, Y>(b: uniq/i32 during c, x: W)\n    W is (Y, ref/i32 during c)\n    Y is Copy\n    var r = x@move\n    f<W, Y, ref/i32 during c>(r@uniq, b@follow@ref)\n", "b@follow = 2")] // cx-sm2
    public void ACalleesIdentityIsOneTypeInTheCallersView(string source, string write)
    {
        const string Prelude = "contract HasItem\n    associate Item\nfunc see<Q>(x: ref/Q) => ()\n";
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", MirBorrowsTest.Records($"{Prelude}{source}    {write}\n    see(r@ref)\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Prelude}{source}    see(r@ref)\n    {write}\npublic func main() => ()\n"));
    }

    // SPEC 8.2.3, 15.6.4 (PLAN G2515): the same identity where the argument reaches the result through a requirement that the contract hands its
    // body (`rs-oth-req`; fail-before, 91 for 7 native) and through what a Type of its where clause needs to be well formed
    // (`b-mark-pj`, G2479's relation: neither unit refuses it alone). Each is accepted without its write.
    [Theory]
    [InlineData("func eat<T>(t: T) => ()\ncontract Src\n    associate Item\ncontract Get<T>\n    T is Src\n    func get(self: ref/Self) -> T.(Src).Item\nfunc g<T, H>(m: H, d: ref/bool during w) -> ref/i32 during w\n    T is Src\n    T.(Src).Item is ref/i32 during w\n    H is Get<T>\n    return m.get()\nfunc use<T, H>(y: uniq/i32 during c, d: ref/bool during c, mk: (ref/i32 during c) -> H)\n    T is Src\n    T.(Src).Item is ref/i32 during c\n    H is Get<T>\n    let v = mk(y@follow@ref)\n    let r = g<T, H>(v@move, d)\n    y@follow = 91\n    eat(r)\npublic func main() => ()\n", "    y@follow = 91\n")] // rs-oth-req
    [InlineData("contract Mark<E>\nstruct Mk<Y> {c}\n    Self is Copy\n    Self is Mark<ref/Y during c>\n    public init() => ()\nfunc idr(x: ref/i32 during p) -> ref/i32 during p => x\ncontract HasItem\n    associate Item\nstruct Ri {a}\n    Self is HasItem\n    associate HasItem.Item is ref/i32 during a\n    public let z: ref/i32 during a\n    public init(z: ref/i32 during a) => self.z = z\nfunc g<T, D>(c: uniq/Array<i32> during q, m: T, dq: ref/bool during q, dw: ref/bool during w, d: ref/D) -> D.(HasItem).Item\n    T is Mark<ref/(ref/bool during q) during w>\n    D is HasItem\n    D.(HasItem).Item is ref/i32 during w\n    return c@follow[0]@ref\nfunc use<E>(c: uniq/Array<i32> during q, dq: ref/bool during q, dw: ref/bool during w, d: ref/E) -> E.(HasItem).Item\n    origin q outlives w\n    E is HasItem\n    E.(HasItem).Item is ref/i32 during w\n    let m: Mk<ref/bool during q> during w = Mk<ref/bool during q>.init()\n    let r = g(c, m, dq, dw, d)\n    c@follow = [1, 2, 3, 4]\n    return r@move\npublic func main() => ()\n", "    c@follow = [1, 2, 3, 4]\n")] // b-mark-pj
    public void ACalleesIdentityMeetsTheRelationsItsContractHands(string source, string write)
    {
        Assert.Equal($"ComparisonLoanConflict_Kd {write.Trim()}", MirBorrowsTest.Records(source));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(source.Replace(write, string.Empty, StringComparison.Ordinal)));
    }

    // SPEC 8.2.3, 15.2.3, 15.6.4 (PLAN G2447; class 1; `artifacts/units/g2447/`): a retention reads each stored part in the view of the scope in
    // whose terms it is written (Binding.InView), so a Field of `T.(HasItem).Item`, which the caller's premise makes a reference, holds what a
    // call or a constructor puts there, and the Origin that only the form names is an occurrence of the value (StoredForms). Each row is refused
    // where the write stands before the last read and accepted after it. Fail-before: every row's first form was accepted.
    [Theory]
    [InlineData("func g<W>(b: uniq/i32 during c, o: ref/i32 during c)\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let h = H<W>.init(b@follow@ref)\n", "h")] // e8-prm, native
    [InlineData("func pick<T>(k: ref/H<T> during q, o: ref/i32 during a) -> ref/i32 during a\n    T is HasItem\n    T.(HasItem).Item is ref/i32 during a\n    return k@follow.x\nfunc g<W>(b: uniq/i32 during c, o: ref/i32 during c)\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let h = H<W>.init(b@follow@ref)\n    let r = pick<W>(h@ref, o)\n", "r")] // e2-prm, native: the argument is o; only the form names its Origin
    [InlineData("func pass<T>(k: ref/H<T> during q) -> T.(HasItem).Item\n    T is HasItem\n    T.(HasItem).Item is Copy\n    return k@follow.x\nfunc g<W>(b: uniq/i32 during c, o: ref/i32 during c)\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let h = H<W>.init(b@follow@ref)\n    let r = pass<W>(h@ref)\n", "r")] // ec-prm, native: pass knows no reference
    [InlineData("func fill<T, U>(h: uniq/H<T>, v: U)\n    T is HasItem\n    T.(HasItem).Item is U\n    h@follow.x = v@move\nfunc run<T, V, F>(h: uniq/H<T>, v: V, f: F)\n    T is HasItem\n    F is Callable<(uniq/H<T>, V) -> ()>\n    f(h@follow@uniq, v@move)\nfunc mid<T, V, F>(h: uniq/H<T>, v: V, f: F)\n    T is HasItem\n    F is Callable<(uniq/H<T>, V) -> ()>\n    run(h@follow@uniq, v@move, f@move)\nfunc g<W>(b: uniq/i32 during c, o: ref/i32 during c)\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    var h = H<W>.init(o)\n    mid(h@uniq, b@follow@ref, fill<W, ref/i32 during c>)\n", "h")] // hi-itm-prm, native: the write is a handed Item's, two callables down (cy-hnd)
    public void AStoredPartIsReadInItsView(string source, string read)
    {
        const string Prelude = "contract HasItem\n    associate Item\nstruct H<T>\n    T is HasItem\n    public var x: T.(HasItem).Item\n    public init(x: T.(HasItem).Item) => self.x = x@move\nfunc see<Q>(x: ref/Q) => ()\n";
        Assert.Equal("ComparisonLoanConflict_Kd b@follow = 2", MirBorrowsTest.Records($"{Prelude}{source}    b@follow = 2\n    see({read}@ref)\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Prelude}{source}    see({read}@ref)\n    b@follow = 2\npublic func main() => ()\n"));
    }

    // The same rule where the form says what the part cannot hold (SPEC 15.6.4; PLAN G2447; class 3), or whose terms it is in: an i32 Field holds
    // no exclusive borrow, so `o` was all that `r` kept (`e1-prm`, refused again by rule R); one Type of two members is each member's own (`tw-a`: m2's
    // premise alone makes the Field a reference); and the called function's own T, which states no identity, stays its own (`ls-inf-prm`, O-360 (a),
    // DECISIONS BU-231: accepted before and after).
    [Theory]
    [InlineData("func pick<T>(k: ref/H<T> during q, o: uniq/i64 during q) -> uniq/i64 during q\n    T is HasItem\n    T.(HasItem).Item is i32\n    return o\nfunc g<W>(h: uniq/H<W>, n: H<W>, o: uniq/i64) -> i64\n    W is HasItem\n    W.(HasItem).Item is i32\n    let r = pick<W>(h@follow@ref, o)\n    h@follow = n@move\n    return r@follow\n", "ComparisonLoanConflict_Kd h@follow = n@move")] // e1-prm-v, I by rule R (SPEC 15.6.4): k and o stand at q, the result's Origin
    [InlineData("struct S<X>\n    func m1(self: ref/Self, b: uniq/i32) -> i32\n        X is HasItem\n        X.(HasItem).Item is i32\n        var h: H<X> = H<X>.init(b@follow)\n        b@follow = 2\n        return h.x\n    func m2(self: ref/Self, b: uniq/i32 during c, y: ref/i32 during c) -> i32\n        X is HasItem\n        X.(HasItem).Item is ref/i32 during c\n        var h: H<X> = H<X>.init(b@follow@ref)\n        b@follow = 3\n        return h.x@follow\n", "ComparisonLoanConflict_Kd b@follow = 3")] // tw-a-i
    [InlineData("func keep<T, U>(h: uniq/H<T>, v: U)\n    T is HasItem\n    return\nfunc g<W>(b: uniq/i32 during c, o: ref/i32 during c) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    var h: H<W> = H<W>.init(o)\n    keep(h@uniq, b@follow@ref)\n    b@follow = 2\n    return h.x@follow\n", "")] // ls-inf-prm-v
    [InlineData("struct S<T>\n    T is HasItem\n    public var x: T.(HasItem).Item\n    public init(x: T.(HasItem).Item) => self.x = x@move\n    public func seek<K>(self: uniq/Self, key: K) => ()\nfunc g<W>(b: uniq/i32 during c, o: ref/i32 during c) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    var h = S<W>.init(o)\n    h@uniq.seek(b@follow@ref)\n    b@follow = 2\n    return h.x@follow\n", "")] // ls-mth-prm: the same through a method: seek relates K to no Origin of S<T>
    public void AStoredPartsFormIsItsScopes(string source, string records)
        => Assert.Equal(records, MirBorrowsTest.Records("contract HasItem\n    associate Item\nstruct H<T>\n    T is HasItem\n    public var x: T.(HasItem).Item\n    public init(x: T.(HasItem).Item) => self.x = x@move\n" + source + "public func main() => ()\n"));

    // SPEC 8.2.3, 15.6.4, 15.8.2 (PLAN G2447): a Closure's signature is read in its use's view as an erased callable's is, so a parameter W that
    // the enclosing premise makes an exclusive reference takes the borrow (`cp-val-par`; fail-before, 2 for 1 native). The storage behind x0
    // is the caller's, so the borrow of b lives as long as c. SPEC 15.6, fourth bullet (rule R; DECISIONS Q34): W "counts as that Type written out, with the
    // names that it writes" (`cp-wr`), so x is lent during c, and "a Loan in a fixed Origin of the body .. is live to the end of the body": the last
    // read of x is refused without the write too. A callable whose header has names of its own (`cp-own`), which a Closure's cannot, lends x for the call alone.
    [Theory]
    [InlineData("let f = func (s: W, v: ref/i32 during c) -> ()", "ComparisonLoanConflict_Kd x@follow@follow")] // cp-val-par
    [InlineData("let f = func (s: uniq/(ref/i32 during c) during c, v: ref/i32 during c) -> ()", "ComparisonLoanConflict_Kd x@follow@follow")] // cp-wr
    [InlineData("func f(s: uniq/(ref/i32 during p) during q, v: ref/i32 during p) -> ()", "")] // cp-own
    public void AClosuresSignatureIsReadInItsUsesView(string callable, string read)
    {
        const string Write = "    b@follow = 2\n";
        var program = "func g<W>(x0: W, b: uniq/i32 during c, o: ref/i32 during c) -> i32\n    W is uniq/(ref/i32 during c) during c\n    var x = x0@move\n" +
            $"    {callable} => s@follow = v\n    f(x@follow@uniq, b@follow@ref)\n{Write}    return x@follow@follow\npublic func main() => ()\n";
        Assert.Equal(read.Length == 0 ? "ComparisonLoanConflict_Kd b@follow = 2" : $"ComparisonLoanConflict_Kd b@follow = 2; {read}", MirBorrowsTest.Records(program));
        Assert.Equal(read, MirBorrowsTest.Records(program.Replace(Write, string.Empty, StringComparison.Ordinal)));
    }

    // The same bullet for a local: a name that its Type writes "only bounds the value's own one", in W's form too, so the borrow of b goes away with t.
    [Theory]
    [InlineData("W")] // eat
    [InlineData("uniq/(ref/i32 during c) during c")] // eat-wr
    public void ALocalsNamesOnlyBoundItsOwnOrigins(string held) => Assert.Equal(string.Empty, MirBorrowsTest.Records(
        "func put(slot: uniq/(Option<uniq/(ref/i32 during a) during q>), v: ref/i32 during a) => ()\nfunc eat<T>(t: T) => ()\nfunc g<W>(b: uniq/i32 during c)\n" +
        $"    W is uniq/(ref/i32 during c) during c\n    var t: Option<{held}> = .None\n    put(t@uniq, b@follow@ref)\n    eat(t@move)\n    b@follow = 2\npublic func main() => ()\n"));

    // SPEC 8.2.3, 15.6.4 step 3 (PLAN G2521; class 1; `artifacts/units/g2521/`): the identities that a callee states give its instance's abstract
    // Types their forms (Binding.CalleeFormsOf), whatever Origins the call solves: h's `T.(Fam).View(o1)` is another application than the caller's
    // `W.(Fam).View(c)`, and h's own clause says what it holds. v may be stored where its Origin is the form's (KEPT is a), and is not where it is
    // another (KEPT is z), though b is written before k is read. Fail-before: every row's first form was accepted (2 for 1, native).
    [Theory]
    [InlineData("func h<T>(k: uniq/(T.(Fam).View(o1)) during q, n: ref/i32 during o1, u: ref/i32 during a, v: ref/i32 during KEPT)\n    T is Fam\n    T.(Fam).View(o1) is ref/i32 during a\n    k@follow = u\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c)\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    var k: W.(Fam).View(c) = s\n    h<W>(k@uniq, s, s, b@follow@ref)\n")] // val
    [InlineData("func h<T>(k: uniq/(HF<T> during o1) during q, n: ref/i32 during o1, u: ref/i32 during a, v: ref/i32 during KEPT)\n    T is Fam\n    T.(Fam).View(o1) is ref/i32 during a\n    k@follow.x = u\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c)\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    var k: HF<W> during c = HF<W>.init(s)\n    h<W>(k@uniq, s, s, b@follow@ref)\n")] // fld, put-fmw
    [InlineData("func h<T, U>(k: uniq/(T.(Fam).View(o1)) during q, n: ref/i32 during o1, y: ref/i32 during z, m: ref/i32 during a, u: U.(Fam).View(a), v: U.(Fam).View(KEPT))\n    T is Fam\n    U is Fam\n    T.(Fam).View(o1) is U.(Fam).View(a)\n    k@follow = u@move\nfunc g<W, X>(s: ref/i32 during c, b: uniq/i32 during c)\n    W is Fam\n    X is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    X.(Fam).View(c) is ref/i32 during c\n    var k: W.(Fam).View(c) = s\n    let p: X.(Fam).View(c) = s\n    let r: X.(Fam).View(c) = b@follow@ref\n    h<W, X>(k@uniq, s, s, s, p, r)\n")] // aba: the form is itself abstract, and the caller knows it
    [InlineData("func st(k: uniq/(ref/i32 during x) during r, v: ref/i32 during x) => k@follow = v\nfunc h<T>(k: uniq/(HF<T> during o1) during q, n: ref/i32 during o1, u: ref/i32 during a, v: ref/i32 during KEPT, set: (uniq/(ref/i32 during a), ref/i32 during a) -> ())\n    T is Fam\n    T.(Fam).View(o1) is ref/i32 during a\n    set(k@follow.x@uniq, u)\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c)\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    var k: HF<W> during c = HF<W>.init(s)\n    h<W>(k@uniq, s, s, b@follow@ref, st)\n")] // hfi: through a callable that h is handed
    [InlineData("struct Op<T>\n    T is Fam\n    Self is Fam\n    associate Fam.View(o) is Option<T.(Fam).View(o)>\n    public init() => ()\nfunc h<T>(k: uniq/(T.(Fam).View(o1)) during q, n: ref/i32 during o1, u: ref/i32 during a, v: ref/i32 during KEPT)\n    T is Fam\n    T.(Fam).View(o1) is Option<ref/i32 during a>\n    k@follow = .Some(u)\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c)\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    var k: Option<W.(Fam).View(c)> = .Some(s)\n    h<Op<W>>(k@uniq, s, s, b@follow@ref)\n")] // im-op: the instance of h's application is constructed, and the part below its constructor takes the form there
    [InlineData("struct Op<T>\n    T is Fam\n    Self is Fam\n    associate Fam.View(o) is Option<T.(Fam).View(o)>\n    public init() => ()\nfunc h<T>(k: uniq/(HF<T> during o1) during q, n: ref/i32 during o1, u: ref/i32 during a, v: ref/i32 during KEPT)\n    T is Fam\n    T.(Fam).View(o1) is Option<ref/i32 during a>\n    k@follow.x = .Some(u)\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c)\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    var k: HF<Op<W>> during c = HF<Op<W>>.init(.Some(s))\n    h<Op<W>>(k@uniq, s, s, b@follow@ref)\n")] // im-fld: the same in a Field of the family
    public void ACalleesOwnIdentityFormsItsStorage(string source)
    {
        string Records(string kept) => MirBorrowsTest.Records("contract Fam\n    associate View(o)\nstruct HF<T> {o}\n    T is Fam\n    public var x: T.(Fam).View(o)\n    public init(x: T.(Fam).View(o)) => self.x = x@move\nfunc see<Q>(x: ref/Q) => ()\n" +
            source.Replace("KEPT", kept, StringComparison.Ordinal) + "    b@follow = 2\n    see(k@ref)\npublic func main() => ()\n");
        Assert.Equal(("ComparisonLoanConflict_Kd b@follow = 2", string.Empty), (Records("a"), Records("z")));
    }

    // SPEC 8.2.3, 15.6.4 step 3 (PLAN G2521; class 1): a callee's identities are those that its Contract premises supply too, at any depth: `T is
    // Ny<X>`, whose Contract states `Self.(Nx).Next is SubF<X>`, makes `T.(Nx).Next.(Fam).View(o3)` X, and no scope lists that fact. Each first
    // program may store b's borrow in k, each second one stores what s lends. Fail-before: every first program was accepted (2 for 5, native).
    [Theory]
    [InlineData("contract Fam\n    associate View(o)\nstruct Im {e}\n    Self is Fam\n    associate Fam.View(o) is ref/i32 during e\ncontract SubF<X>: Fam\n    associate Fam.View(o) is X\nstruct Zq {e}\n    Self is SubF<ref/i32 during e>\n    associate Fam.View(o) is ref/i32 during e\ncontract Nx\n    associate Next is Fam\ncontract Ny<X>: Nx\n    Self.(Nx).Next is SubF<X>\nstruct Zn {e}\n    Self is Ny<ref/i32 during e>\n    associate Nx.Next is Zq during e\nfunc h<T, U>(k: uniq/(U.(Fam).View(o1)) during q, n: ref/i32 during o1, u: T.(Nx).Next.(Fam).View(o3), v: T.(Nx).Next.(Fam).View(o3), n3: ref/i32 during o3)\n    U is Fam\n    T is Ny<U.(Fam).View(o1)>\n    k@follow = v@move\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c) -> i32\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    var k: W.(Fam).View(c) = s\n    h<Zn during c, W>(k@uniq, s, s, b@follow@ref, s)\n    b@follow = 2\n    return k@follow\n", "contract Fam\n    associate View(o)\nstruct Im {e}\n    Self is Fam\n    associate Fam.View(o) is ref/i32 during e\ncontract SubF<X>: Fam\n    associate Fam.View(o) is X\nstruct Zq {e}\n    Self is SubF<ref/i32 during e>\n    associate Fam.View(o) is ref/i32 during e\ncontract Nx\n    associate Next is Fam\ncontract Ny<X>: Nx\n    Self.(Nx).Next is SubF<X>\nstruct Zn {e}\n    Self is Ny<ref/i32 during e>\n    associate Nx.Next is Zq during e\nfunc h<T, U>(k: uniq/(U.(Fam).View(o1)) during q, n: ref/i32 during o1, u: T.(Nx).Next.(Fam).View(o3), v: ref/i32 during z, n3: ref/i32 during o3)\n    U is Fam\n    T is Ny<U.(Fam).View(o1)>\n    k@follow = u@move\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c) -> i32\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    var k: W.(Fam).View(c) = s\n    h<Zn during c, W>(k@uniq, s, s, b@follow@ref, s)\n    b@follow = 2\n    return k@follow\n")] // m-unni: an image stays abstract: only h knows that T's projection and U's are one
    [InlineData("contract Fam\n    associate View(o)\nstruct Im {e}\n    Self is Fam\n    associate Fam.View(o) is ref/i32 during e\ncontract HasI\n    associate Item\ncontract Ith<X>: HasI\n    associate HasI.Item is X\nstruct Zi<T> {e}\n    Self is Ith<ref/i32 during e>\n    associate HasI.Item is ref/i32 during e\ncontract Nx\n    associate Next is HasI\ncontract Ny<X>: Nx\n    Self.(Nx).Next is Ith<X>\nstruct Zn<T> {e}\n    Self is Ny<ref/i32 during e>\n    associate Nx.Next is Zi<T> during e\nfunc h<T>(k: uniq/(T.(Nx).Next.(HasI).Item) during q, n: ref/i32 during o1, u: ref/i32 during a, v: ref/i32 during a)\n    T is Ny<ref/i32 during a>\n    k@follow = v\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c) -> i32\n    var k: ref/i32 during c = s\n    h<Zn<W> during c>(k@uniq, s, s, b@follow@ref)\n    b@follow = 2\n    return k@follow\n", "contract Fam\n    associate View(o)\nstruct Im {e}\n    Self is Fam\n    associate Fam.View(o) is ref/i32 during e\ncontract HasI\n    associate Item\ncontract Ith<X>: HasI\n    associate HasI.Item is X\nstruct Zi<T> {e}\n    Self is Ith<ref/i32 during e>\n    associate HasI.Item is ref/i32 during e\ncontract Nx\n    associate Next is HasI\ncontract Ny<X>: Nx\n    Self.(Nx).Next is Ith<X>\nstruct Zn<T> {e}\n    Self is Ny<ref/i32 during e>\n    associate Nx.Next is Zi<T> during e\nfunc h<T>(k: uniq/(T.(Nx).Next.(HasI).Item) during q, n: ref/i32 during o1, u: ref/i32 during a, v: ref/i32 during z)\n    T is Ny<ref/i32 during a>\n    k@follow = u\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c) -> i32\n    var k: ref/i32 during c = s\n    h<Zn<W> during c>(k@uniq, s, s, b@follow@ref)\n    b@follow = 2\n    return k@follow\n")] // y-niw: a constructed image: h's identity makes a and c one
    public void ASuppliedIdentityFormsACalleesStorage(string stores, string keeps)
    {
        Assert.Equal("ComparisonLoanConflict_Kd b@follow = 2", MirBorrowsTest.Records($"{stores}public func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{keeps}public func main() => ()\n"));
    }

    // SPEC 15.6.4, 8.2.3, 8.3.2 (PLAN G3285, G3397; class 1): two Type parameters that a callee's premises make one "in one step or several" are one
    // at its call, also where neither the signature nor the clauses name the projection that both are: h's result may hold what v lends. A program
    // that reads it before the write is valid. Fail-before: every first program was accepted (natives that read a destroyed Array: `g3285/rv/p/a1-i`, `n8-i`, `fam2/nat-static-i`).
    [Theory]
    [InlineData("Step", "contract Pr<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).I is Fb<B>\nstruct T1<V>\n    Self is Fa<V>\n    Self is Fb<V>\n    associate N is V\n    associate I is i32\n    associate J is i32\n    associate L is i32\nstruct T0<V>\n    Self is Pr<V, V>\n    associate N is V\n    associate I is T1<V>\n    associate J is i32\n    associate L is i32\n", "T.(H).I")] // step: one step, the shortest
    [InlineData("Again", "contract Pr<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).I.(H).I is Fa<A>\n    Self.(H).I.(H).I is Fb<B>\nstruct T2<V>\n    Self is Fa<V>\n    Self is Fb<V>\n    associate N is V\n    associate I is i32\n    associate J is i32\n    associate L is i32\nstruct T1<V>\n    Self is Fa<V>\n    associate N is V\n    associate I is T2<V>\n    associate J is i32\n    associate L is i32\nstruct T0<V>\n    Self is Pr<V, V>\n    associate N is V\n    associate I is T1<V>\n    associate J is i32\n    associate L is i32\n", "T.(H).I.(H).I")] // again: past a link whose Contract the first link has
    [InlineData("Part", "contract Pq<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).I.(H).I is Fa<A>\n    Self.(H).L is Option<Self.(H).I.(H).I>\n    Self.(H).L is Option<Self.(H).J>\n    Self.(H).J is Fb<B>\ncontract Pr<A, B>: H\n    Self.(H).I is Pq<A, B>\nstruct T3<V>\n    Self is Fa<V>\n    Self is Fb<V>\n    associate N is V\n    associate I is i32\n    associate J is i32\n    associate L is i32\nstruct T2<V>\n    Self is Fa<V>\n    associate N is V\n    associate I is T3<V>\n    associate J is i32\n    associate L is i32\nstruct T1<V>\n    Self is Pq<V, V>\n    associate N is V\n    associate I is T2<V>\n    associate J is T3<V>\n    associate L is Option<T3<V>>\nstruct T0<V>\n    Self is Pr<V, V>\n    associate N is V\n    associate I is T1<V>\n    associate J is i32\n    associate L is i32\n", "T.(H).I.(H).I.(H).I")] // part: through a part of two like Types
    [InlineData("Family", "contract Fam\n    associate X(o)\ncontract Pr<A, B>: Fam\n    associate Fam.X(o) is Fa<A>\n    Self.(Fam).X(static) is Fb<B>\nstruct T1<V>\n    Self is Fa<V>\n    Self is Fb<V>\n    associate N is V\n    associate I is i32\n    associate J is i32\n    associate L is i32\nstruct T0<V>\n    Self is Pr<V, V>\n    associate Fam.X(o) is T1<V>\n", "T.(Fam).X(static)")] // family: a clause of a family, at one of its Origins (PLAN G3417)
    public void APremisesSupplyJoinsACalleesParametersAtEveryDepth(string name, string source, string shared)
    {
        string Program(string end) => $"{TwoKeys}{source}func same<Y, A, B>(v: B) -> A\n    Y is Fa<A>\n    Y is Fb<B>\n    return v@move\n" +
            $"func h<T, A, B>(v: B) -> A\n    T is Pr<A, B>\n    return same<{shared}, A, B>(v@move)\nfunc run(y: uniq/i32 during c) -> i32\n" +
            $"    let k = h<T0<ref/i32 during c>, ref/i32 during c, ref/i32 during c>(y@follow@ref)\n{end}public func main()\n    var x: i32 = 7\n    Console.writeLine(\"\\(run(x@uniq))\")\n";
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", MirBorrowsTest.Records(Program("    y@follow = 5\n    return k@follow\n")));
        ScalarEmissionTest.EmitFixture($"PremiseSupply{name}", Program("    let n = k@follow\n    y@follow = 5\n    return n\n"), "7\n");
    }

    // The same rule by the premises alone, whatever h's body says (its body is empty): v may be stored in k where they make Ka and Kb one, and only
    // there (Binding.StatedClasses). A
    // Contract that supplies itself again is an error at its declaration (SPEC 8.3.3), so the deep supplies are chains (ContractChain).
    [Theory]
    [InlineData("contract Pr<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).J is Fb<B>\n", "    T is Pr<Ka, Kb>\n", "")] // two-v: two Types
    [InlineData("contract Ma: H\n    Self.(H).J is i32\ncontract Pr<A, B>: H\n    Self.(H).I is Ma\n    Self.(H).I.(H).I is Ma\n    Self.(H).I is Fa<A>\n    Self.(H).I.(H).I is Fa<B>\n    Self.(H).L is Self.(H).I\n", "    T is Pr<Ka, Kb>\n", "")] // b2-v: a Contract that is said twice joins nothing
    [InlineData("contract Ma: H\n    Self.(H).J is i32\ncontract Pr<A, B>: H\n    Self.(H).I is Ma\n    Self.(H).I.(H).I is Ma\n    Self.(H).I is Fa<A>\n    Self.(H).I.(H).I is Fa<B>\n    Self.(H).L is Self.(H).I\n    Self.(H).L is Self.(H).I.(H).I\n", "    T is Pr<Ka, Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // b2-i: but the clause that names both does
    [InlineData("contract Ro[9]<A, B>: H\n    associate M is Ro<B, A>\n    Self.(H).N is A\n", "    T is Ro<Ka, Kb>\n", "")] // rot-v: a supply that turns its arguments at each level
    [InlineData("contract Ro[9]<A, B>: H\n    associate M is Ro<B, A>\n    Self.(H).N is A\n", "    T is Ro<Ka, Kb>\n    T.(Ro<Ka, Kb>).M.(Ro<Kb, Ka>).M.(Ro<Ka, Kb>).M.(H).N is Ka\n", "ComparisonLoanConflict_Kd y@follow = 5")] // rot-i: and a clause that joins its levels (refused before, too)
    [InlineData("contract Lo[9]<V>: H\n    Self.(H).N is V\n    Self.(H).I is Lo<V>\ncontract Ro[9]<X, Y>: H\n    Self.(H).N is X\n    Self.(H).I is Ro<Y, X>\ncontract Pr<A, B>: H\n    Self.(H).I is Lo<A>\n    Self.(H).I is Ro<A, B>\n", "    T is Pr<Ka, Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // loop-i: two chains at one Type, which meet at the second level
    [InlineData("contract Lo[9]<V>: H\n    Self.(H).N is V\n    Self.(H).I is Lo<V>\ncontract Ro[9]<X, Y>: H\n    Self.(H).N is X\n    Self.(H).I is Ro<Y, X>\ncontract Pr<A, B>: H\n    Self.(H).I is Lo<A>\n    Self.(H).J is Ro<A, B>\n", "    T is Pr<Ka, Kb>\n", "")] // loop-v: the same at two Types
    [InlineData("contract F0<V>\n    associate L is F1<V>\n    associate R is F1<V>\ncontract F1<V>\n    associate L is F2<V>\n    associate R is F2<V>\ncontract F2<V>\n    associate L is F3<V>\n    associate R is F3<V>\ncontract F3<V>\n    associate L is F4<V>\n    associate R is F4<V>\ncontract F4<V>\n    associate L is F5<V>\n    associate R is F5<V>\ncontract F5<V>\n    associate L is F6<V>\n    associate R is F6<V>\ncontract F6<V>\n    associate L is F7<V>\n    associate R is F7<V>\ncontract F7<V>\n    associate L is F8<V>\n    associate R is F8<V>\ncontract F8<V>\n    associate L is F9<V>\n    associate R is F9<V>\ncontract F9<V>\n    associate L is F10<V>\n    associate R is F10<V>\ncontract F10<V>\n    associate L is F11<V>\n    associate R is F11<V>\ncontract F11<V>\n    associate Z\n    Self.(F11<V>).Z is V\ncontract Pr<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).I is Fb<B>\n    Self.(H).J is F0<i32>\n", "    T is Pr<Ka, Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // wide-i: beside 2^12 premises
    [InlineData("contract F0<V>\n    associate L is F1<V>\n    associate R is F1<V>\ncontract F1<V>\n    associate L is F2<V>\n    associate R is F2<V>\ncontract F2<V>\n    associate L is F3<V>\n    associate R is F3<V>\ncontract F3<V>\n    associate L is F4<V>\n    associate R is F4<V>\ncontract F4<V>\n    associate L is F5<V>\n    associate R is F5<V>\ncontract F5<V>\n    associate L is F6<V>\n    associate R is F6<V>\ncontract F6<V>\n    associate L is F7<V>\n    associate R is F7<V>\ncontract F7<V>\n    associate L is F8<V>\n    associate R is F8<V>\ncontract F8<V>\n    associate L is F9<V>\n    associate R is F9<V>\ncontract F9<V>\n    associate L is F10<V>\n    associate R is F10<V>\ncontract F10<V>\n    associate L is F11<V>\n    associate R is F11<V>\ncontract F11<V>\n    associate Z\n    Self.(F11<V>).Z is V\ncontract Pr<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).L is Fb<B>\n    Self.(H).J is F0<i32>\n", "    T is Pr<Ka, Kb>\n", "")] // wide-v
    [InlineData(Crossed + "[6]" + CrossedEnd, "    T is Pr<Ka, Kb>\n", "")] // cross-v: two ways into one chain, a step apart
    [InlineData("contract Ch[9]: H\n    Self.(H).J is Self.(H).I.(H).J\n    Self.(H).I is Ch\ncontract Lo[9]<V>: H\n    Self.(H).N is V\n    Self.(H).I is Lo<V>\ncontract Pr<A, B>: H\n    Self.(H).I is Ch\n    Self.(H).I is Fa<A>\n    Self.(H).I.(H).I is Lo<B>\n", "    T is Pr<Ka, Kb>\n", "")] // tail-v: a head that differs from its later links
    [InlineData("contract Ch[9]: H\n    Self.(H).J is Self.(H).I.(H).J\n    Self.(H).I is Ch\ncontract Lo[9]<V>: H\n    Self.(H).N is V\n    Self.(H).I is Lo<V>\ncontract Pr<A, B>: H\n    Self.(H).I is Ch\n    Self.(H).I is Fa<A>\n    Self.(H).I.(H).I is Lo<B>\n    Self.(H).I.(H).I.(H).I.(H).N is A\n", "    T is Pr<Ka, Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // tail-i
    [InlineData("contract No[9]<V>\n    associate W\n    associate X is No<Self.(No<V>).W>\n    Self.(No<V>).W is V\ncontract Pr<A, B>\n    associate Y is No<A>\n    associate Z is No<B>\n", "    T is Pr<Ka, Kb>\n", "")] // node-v: one Contract spelled anew at each link
    [InlineData("contract No[9]<V>\n    associate W\n    associate X is No<Self.(No<V>).W>\n    Self.(No<V>).W is V\ncontract Pr<A, B>\n    associate Y is No<A>\n    associate Z is No<B>\n    Self.(Pr<A, B>).Y.(No<A>).X.(No<A>).W is B\n", "    T is Pr<Ka, Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // node-i
    [InlineData("contract Sq[9]: H\n    Self.(H).I is Sq\n    Self.(H).I.(H).N is Self.(H).N\ncontract Pr<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).J is Fb<B>\n    Self.(H).I is Sq\n    Self.(H).J is Sq\n", "    T is Pr<Ka, Kb>\n", "")] // seq-v: two sequences are two Types
    [InlineData("contract Sq[9]: H\n    Self.(H).I is Sq\n    Self.(H).I.(H).N is Self.(H).N\ncontract Pr<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).J is Fb<B>\n    Self.(H).I is Sq\n    Self.(H).J is Sq\n    Self.(H).I.(H).I.(H).N is Self.(H).J.(H).I.(H).N\n", "    T is Pr<Ka, Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // seq-i
    [InlineData("", "    T is H\n    T.(H).N is Ka\n    T.(H).J is Callable<(uniq/(T.(H).N)) -> ()>\n", "")] // call-v: a Callable whose quantified input names the projection
    [InlineData("", "    T is H\n    T.(H).N is Ka\n    T.(H).J is Callable<(uniq/(T.(H).N)) -> ()>\n    T.(H).N is Kb\n", "ComparisonLoanConflict_Kd y@follow = 5")] // call-i
    [InlineData("contract Fam\n    associate X(o)\n    associate Y(o)\ncontract Pq<A>: Fam\n    associate Fam.X(o) is Fa<A>\n    associate Fam.Y(o) is H\ncontract Pr<A, B>: Pq<A>\n    Self.(Fam).X(static) is Fb<B>\n", "    T is Pr<Ka, Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // fam-i: a family's clause at one Origin (PLAN G3417)
    [InlineData("contract Fam\n    associate X(o)\n    associate Y(o)\ncontract Pq<A>: Fam\n    associate Fam.X(o) is Fa<A>\n    associate Fam.Y(o) is H\n", "    T is Pq<Ka>\n    T.(Fam).X(static) is Fb<Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // fam-own-i
    [InlineData("contract Fam\n    associate X(o)\n    associate Y(o)\ncontract Pq[9]<A>: Fam\n    associate I is Pq<A>\n    associate Fam.X(o) is Fa<A>\n    associate Fam.Y(o) is H\ncontract Pr<A, B>\n    associate Z is Pq<A>\n    Self.(Pr<A, B>).Z.(Pq<A>).I.(Pq<A>).I.(Fam).X(static) is Fb<B>\n", "    T is Pr<Ka, Kb>\n", "ComparisonLoanConflict_Kd y@follow = 5")] // fam-chain-i: the family below a chain
    [InlineData("contract Fam\n    associate X(o)\n    associate Y(o)\ncontract Pq<A>: Fam\n    associate Fam.X(o) is Fa<A>\n    associate Fam.Y(o) is H\ncontract Pr<A, B>: Pq<A>\n    Self.(Fam).Y(static) is Fb<B>\n", "    T is Pr<Ka, Kb>\n", "")] // fam-v
    [InlineData("contract Fam\n    associate X(o)\n    associate Y(o)\ncontract Pq<A>: Fam\n    associate Fam.X(o) is Fa<A>\n    associate Fam.Y(o) is H\n", "    T is Pq<Ka>\n    T.(Fam).Y(static) is Fb<Kb>\n", "")] // fam-own-v
    [InlineData("contract Fam\n    associate X(o)\n    associate Y(o)\ncontract Pq[9]<A>: Fam\n    associate I is Pq<A>\n    associate Fam.X(o) is Fa<A>\n    associate Fam.Y(o) is H\ncontract Pr<A, B>\n    associate Z is Pq<A>\n    Self.(Pr<A, B>).Z.(Pq<A>).I.(Pq<A>).I.(Fam).Y(static) is Fb<B>\n", "    T is Pr<Ka, Kb>\n", "")] // fam-chain-v
    public void APremisesSupplyJoinsNoMoreThanItSays(string contracts, string premises, string records)
    {
        const string Lent = "ref/i32 during c";
        Assert.Equal(records, MirBorrowsTest.Records(ContractChain.Expand($"{TwoKeys}{contracts}func h<T, Ka, Kb>(k: uniq/Ka, v: Kb) -> ()\n{premises}    ()\n" +
            $"func g<T>(y: uniq/i32 during c, w: {Lent}) -> i32\n{premises.Replace("Ka", Lent, StringComparison.Ordinal).Replace("Kb", Lent, StringComparison.Ordinal)}" +
            $"    var k = w\n    h<T, {Lent}, {Lent}>(k@uniq, y@follow@ref)\n    y@follow = 5\n    return k@follow\npublic func main() => ()\n")));
    }

    // SPEC 15.6.4 (PLAN G3285): `T is Pr<A, B>` with nine levels (cross-v above) supplies thousands of identities, which the callee's one table reads whole.
    // Fail-before: past a budget on them each form was undecided, and each of the first five was Unsupported_Kd; a call that may leave no Loan
    // anywhere rests on no form: only a result that holds a Loan and a place that the callee may write ask for one.
    [Theory]
    [InlineData("func see<T, A, B>(a: ref/A, b: ref/B, r: ref/i32)\n    T is Pr<A, B>\n    return\n", "    see<T, A, B>(a, b, y@ref)\n    y = 2\n", "")]
    [InlineData("func see<T, A, B>(t: ref/T, a: ref/A, b: ref/B, r: ref/i32)\n    T is Pr<A, B>\n    return\n", "    see<T, A, B>(s, a, b, y@ref)\n    y = 2\n", "")]
    [InlineData("func see<T, A, B>(t: ref/T, a: ref/A, b: ref/B, r: ref/i32) -> i32\n    T is Pr<A, B>\n    return r@follow\n", "    let n = see<T, A, B>(s, a, b, y@ref)\n    y = n\n", "")]
    [InlineData("func bump<T, A, B>(t: ref/T, a: ref/A, b: ref/B, r: uniq/i32)\n    T is Pr<A, B>\n    r@follow = 2\n", "    bump<T, A, B>(s, a, b, y@uniq)\n    y = 3\n", "")]
    [InlineData("struct Log\n    public var n: i32\n    public init() => self.n = 0\n    public func add<T, A, B>(self: uniq/Self, t: ref/T, a: ref/A, b: ref/B)\n        T is Pr<A, B>\n        self.n = self.n + 1\n", "    var log = Log.init()\n    log.add<T, A, B>(s, a, b)\n    log.add<T, A, B>(s, a, b)\n", "")]
    [InlineData("func pick<T, A, B>(a: ref/A, b: ref/B, r: ref/i32) -> ref/i32 during r\n    T is Pr<A, B>\n    return r\n", "    let k = pick<T, A, B>(a, b, y@ref)\n    let n = k@follow\n    y = n\n", "")] // its result holds the Loan
    [InlineData("func put<T, A, B>(a: ref/A, b: ref/B, d: uniq/(ref/i32 during o), r: ref/i32 during o)\n    T is Pr<A, B>\n    d@follow = r\n", "    var h = z\n    put<T, A, B>(a, b, h@uniq, y@ref)\n    y = 2\n    let n = h@follow\n", "ComparisonLoanConflict_Kd y = 2")] // invalid
    public void ACallThatMayKeepNothingRestsOnNoUndecidedForm(string callee, string body, string records)
        => Assert.Equal(records, MirBorrowsTest.Records(ContractChain.Expand($"{TwoKeys}{Crossed}[9]{CrossedEnd}{callee}func use<T, A, B>(s: ref/T, a: ref/A, b: ref/B, z: ref/i32)\n    T is Pr<A, B>\n    var y: i32 = 1\n{body}public func main() => ()\n")));

    // SPEC 8.5.3, 15.6.4 (PLAN G3490, G3285): a clause of a family holds at each application, however many parameters the family has and however many
    // Origins the signatures name: the clause is matched with the applications that stand there (Binding.StatedClasses), and nothing is said for each
    // assignment. A further clause at one application makes Ka and Kb one, so h may keep v in k. Fail-before: each valid one was
    // Unsupported_Kd, past a budget on the assignments.
    [Theory]
    [InlineData(3, 15)]
    [InlineData(5, 20)]
    [InlineData(12, 5)]
    public void AFamilysClauseHoldsAtEachApplication(int parameters, int values)
    {
        const string Lent = "ref/i32 during c";
        Assert.Equal(string.Empty, Records(false));
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records(true));

        static string Each(int count, string separator, Func<int, string> part) => string.Join(separator, Enumerable.Range(0, count).Select(part));

        string Records(bool joined)
        {
            var origins = Each(parameters, ", ", static i => $"o{i}");
            string Applied(string origin) => $"T.(Fam).X({Each(parameters, ", ", i => $"{origin}{i % values}")})";
            string Inputs(string origin) => $"x: ref/{Applied(origin)}, " + Each(values, ", ", i => $"q{i}: ref/i32 during {origin}{i}, s{i}: ref/T.(Fam).Z({origin}{i})");
            string Premises(string origin, string own, string other) => $"    T is Pq<{own}>\n{(joined ? $"    {Applied(origin)} is Fb<{other}>\n" : string.Empty)}";
            return MirBorrowsTest.Records($"{TwoKeys}contract Fam\n    associate X({origins})\n    associate Z(o)\ncontract Pq<A>: Fam\n    associate Fam.X({origins}) is Fa<A>\n" +
                $"func h<T, Ka, Kb>(k: uniq/Ka, v: Kb, {Inputs("z")}) -> ()\n{Premises("z", "Ka", "Kb")}    ()\n" +
                $"func g<T>(y: uniq/i32 during c, w: {Lent}, {Inputs("e")}) -> i32\n{Premises("e", Lent, Lent)}    var k = w\n" +
                $"    h<T, {Lent}, {Lent}>(k@uniq, y@follow@ref, x, {Each(values, ", ", static i => $"q{i}, s{i}")})\n    y@follow = 5\n    return k@follow\n" +
                "public func main() => ()\n");
        }
    }

    // SPEC 8.5.3 (PLAN G3435): a clause of a family binds its own name for the family's Origin, in the arguments of its Contract too, so that Buf conforms
    // and use's r names what `lend` borrowed. Fail-before: Buf was refused.
    [Fact]
    public void AClauseOfAFamilyNamesItsOriginInItsContract()
    {
        string Records(string use) => MirBorrowsTest.Records("contract Src<V>\n    func take(self: ref/Self) -> V\ncontract Lnd\n    associate Lent(o)\n" +
            "    func lend(self: uniq/Self during s) -> Self.(Lnd).Lent(s)\n    func change(self: uniq/Self) -> ()\ncontract In: Lnd\n" +
            "    associate Lnd.Lent(o) is Src<ref/i32 during o>\nstruct Lend {h}\n    Self is Src<ref/i32 during h>\n    let r: ref/i32 during h\n" +
            "    public init(r: ref/i32 during h)\n        self.r = r\n    public func take(self: ref/Self) -> ref/i32 during h => self.r\nstruct Buf\n" +
            "    Self is In\n    associate Lnd.Lent(o) is Lend during o\n    var a: i32\n    public init()\n        self.a = 7\n" +
            "    public func lend(self: uniq/Self during s) -> Lend during s => Lend.init(self.a@ref)\n    public func change(self: uniq/Self) -> ()\n" +
            $"        self.a = 100\nfunc use<T>(t: uniq/T) -> i32\n    T is In\n{use}public func main() => ()\n");
        Assert.Equal("ComparisonLoanConflict_Kd t", Records("    let r = t.lend().take()\n    t.change()\n    return r@follow\n"));
        Assert.Equal(string.Empty, Records("    let r = t.lend().take()\n    return r@follow\n"));
    }

    // SPEC 8.2.3, Cycles (PLAN G3435): such a clause may make a family its own attribute, alone or through another family: an application is not read in
    // a form that leads back to it (IdentityClasses.LeadsBack). Before that rule the stack overflowed.
    [Theory]
    [InlineData("    associate Fam.X(o) is Fa<Self.(Fam).X(o)>\n")]
    [InlineData("    associate Fam.X(o) is Fa<Self.(Fam).Y(o)>\n    associate Fam.Y(o) is Fa<Self.(Fam).X(o)>\n")]
    public void AFamilyMayBeItsOwnAttribute(string clauses)
        => Assert.Equal(string.Empty, MirBorrowsTest.Records($"{TwoKeys}contract Fam\n    associate X(o)\n    associate Y(o)\ncontract Pq: Fam\n{clauses}" +
            "func h<T>(q: ref/i32 during a, s: ref/T.(Fam).X(a)) -> ()\n    T is Pq\n    T.(Fam).X(a) is H\n    ()\n" +
            "func g<T>(q: ref/i32 during e, s: ref/T.(Fam).X(e)) -> ()\n    T is Pq\n    T.(Fam).X(e) is H\n    h<T>(q, s)\npublic func main() => ()\n"));

    // SPEC 15.6.4, 8.2.3 (PLAN G3442; class 3): a contract's Type and the caller's may be unlike in a part that a premise gives a form, and only those
    // parts meet everywhere: f's `m: uniq/A` stands at a contract's `uniq/(ref/i32 during c)`, so what x lends may come to A, and what m itself borrows
    // may not. Fail-before: both programs were refused at `var k = w@move`.
    [Theory]
    [InlineData("one<T.(H).I")] // the callee's premises one step away, the caller's two
    [InlineData("two<T")]
    public void OnlyTheUnlikePartsOfTwoTypesMeetEverywhere(string call)
    {
        string Records(string write) => MirBorrowsTest.Records($"{TwoKeys}contract Pr<A, B>: H\n    Self.(H).I is Fa<A>\n    Self.(H).I is Fb<B>\n" +
            "func one<Y, A, B>(m: uniq/A, v: B) -> ()\n    Y is Fa<A>\n    Y is Fb<B>\n    m@follow = v@move\n" +
            "func two<Y, A, B>(m: uniq/A, v: B) -> ()\n    Y is Pr<A, B>\n    one<Y.(H).I, A, B>(m, v@move)\n" +
            "func g<T, A>(y: uniq/i32 during c, w: A) -> A\n    T is Pr<A, ref/i32 during c>\n    var k = w@move\n" +
            $"    let f = func (m: uniq/A, x: ref/i32 during c) => {call}, A, ref/i32 during c>(m, x)\n    f(k@uniq, y@follow@ref)\n{write}    return k@move\n" +
            "public func main() => ()\n");
        Assert.Equal(string.Empty, Records(string.Empty));
        Assert.Equal("ComparisonLoanConflict_Kd y@follow = 5", Records("    y@follow = 5\n"));
    }

    // The same producer ends on a struct that grows in two ways (`gu-ref-v`): it reads no stored part of a Type past its storage's Limit, as the
    // storage walks do (Readable), so the call is their Limit (2^32 Types before).
    [Fact]
    public void ASuppliedIdentityReadsAGrowingStructToItsLimit()
        => Assert.Equal("OwnershipDepthLimit_Kd h<W>(k, b@follow@ref)", MirBorrowsTest.Records("contract Tw\n    associate Item\nstruct NA<U>\n    U is Tw\n    Self is Tw\n    associate Tw.Item is U.(Tw).Item\nstruct NC<U>\n    U is Tw\n    Self is Tw\n    associate Tw.Item is U.(Tw).Item\nstruct Gr<T>\n    T is Tw\n    public let e: T.(Tw).Item\n    let x: Option<obj/Gr<NA<T>>>\n    let y: Option<obj/Gr<NC<T>>>\nfunc h<T>(k: ref/Gr<T> during q, v: ref/i32 during a) -> i32\n    T is Tw\n    T.(Tw).Item is ref/i32 during a\n    return 0\nfunc g<W>(k: ref/Gr<W> during q, b: uniq/i32 during c) -> i32\n    W is Tw\n    W.(Tw).Item is ref/i32 during c\n    let r = h<W>(k, b@follow@ref)\n    b@follow = 2\n    return r\npublic func main() => ()\n"));

    // A call whose instance is past its storage's Limit reads nothing of its declaration, in however many ways the declared Type grows (`3h-w4-v` of
    // `artifacts/units/g2447/r4/review`): the walk of the callables it hands (HandedWork) is bounded by its depth alone, so it was the ways to the
    // power of the levels within the bound.
    [Fact]
    public void AGrowingInstanceIsTheLimitBeforeItsDeclarationIsRead()
    {
        var work = new[] { 2, 3, 4 }.Select(Work).ToArray();
        Assert.True(work[0] == work[1] && work[1] == work[2], string.Join(' ', work));

        static int Work(int ways)
        {
            var each = Enumerable.Range(0, ways);
            var c = MirBuildTest.Compile($"contract Tw\n    associate Item\n{string.Concat(each.Select(static i => $"struct N{i}<U>\n    U is Tw\n    Self is Tw\n    associate Tw.Item is U.(Tw).Item\n"))}struct Gr<T>\n    T is Tw\n    public let e: T.(Tw).Item\n" +
                $"{string.Concat(each.Select(static i => $"    let x{i}: Option<obj/Gr<N{i}<T>>>\n"))}func h<T>(k: ref/Gr<T> during q, v: ref/i32 during a) -> i32\n    T is Tw\n    T.(Tw).Item is ref/i32 during a\n    return 0\n" +
                "func g<W>(k: ref/Gr<W> during q, b: uniq/i32 during c) -> i32\n    W is Tw\n    W.(Tw).Item is ref/i32 during c\n    let r = h<W>(k, b@follow@ref)\n    b@follow = 2\n    return r\npublic func main() => ()\n");
            Assert.Contains(c.BuildMir().Problems.All.ToArray(), static x => x.Code == DiagnosticCode.OwnershipDepthLimit_Kd); // The call's contract is read there.
            return c.Types.HandedWork;
        }
    }

    // The same rule where the family is an exclusive reference handed by value (`byv`), and its bound: h states no identity for its own
    // `T.(Fam).View(o1)`, so it stores nothing there (`nid`, O-360 (a), DECISIONS BU-231: accepted before and after).
    [Theory]
    [InlineData("contract Ln\n    associate Pl(a, q)\n        origin a outlives q\nfunc h<T>(k: T.(Ln).Pl(a, o2), u: ref/i32 during a, v: ref/i32 during a, m: ref/i32 during o2)\n    T is Ln\n    T.(Ln).Pl(a, o2) is uniq/(ref/i32 during a) during o2\n    k@follow = v\nfunc g<W>(p: W.(Ln).Pl(c, d), s: ref/i32 during c, b: uniq/i32 during c, e: ref/i32 during d)\n    W is Ln\n    W.(Ln).Pl(c, d) is uniq/(ref/i32 during c) during d\n    origin c outlives d\n    h<W>(p@move, s, b@follow@ref, e)\n    b@follow = 2\n", "ComparisonLoanConflict_Kd b@follow = 2")] // byv-i
    [InlineData("contract Fam\n    associate View(o)\nfunc h<T>(k: uniq/(T.(Fam).View(o1)) during q, u: ref/i32 during o1, v: ref/i32 during o1)\n    T is Fam\n    ()\nfunc g<W>(s: ref/i32 during c, b: uniq/i32 during c) -> i32\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n    var k: W.(Fam).View(c) = s\n    h<W>(k@uniq, s, b@follow@ref)\n    b@follow = 2\n    return k@follow\n", "ComparisonLoanConflict_Kd b@follow = 2")] // nid-i, I by rule R (SPEC 15.6.4): v enters at o1, an Origin argument of k's own Type
    public void AFamilysFormIsTheCalleesOwn(string source, string records) => Assert.Equal(records, MirBorrowsTest.Records(source + "public func main() => ()\n"));

    // The same rule's cost (PLAN G2447, G2521): a callee of n identities at n Origins, and a struct of n Fields of one family, whose every part
    // the view forms (n = 8, 16, 32, 64): the calls' retention computations, walk steps and closure steps (RetentionWork, TermWalkWork).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CalleeFormsTakeLinearWork(bool fields)
    {
        long Work(int n)
        {
            string Each(Func<int, string> one, string between = "") => string.Join(between, Enumerable.Range(0, n).Select(one));
            var held = fields ? Each(static i => $"    public var x{i}: T.(Fam).View(o)\n") + $"    public init({Each(static i => $"x{i}: T.(Fam).View(o)", ", ")})\n" + Each(static i => $"        self.x{i} = x{i}@move\n")
                : "    public var x0: T.(Fam).View(o)\n    public init(x0: T.(Fam).View(o)) => self.x0 = x0@move\n";
            var callee = fields ? "func h<T>(k: uniq/(HF<T> during o1) during q, v: ref/i32 during a)\n    T is Fam\n    T.(Fam).View(o1) is ref/i32 during a\n    k@follow.x0 = v\n"
                : $"func h<T>({Each(static i => $"k{i}: uniq/(HF<T> during o{i}) during q{i}, v{i}: ref/i32 during a{i}", ", ")})\n    T is Fam\n" + Each(static i => $"    T.(Fam).View(o{i}) is ref/i32 during a{i}\n") + Each(static i => $"    k{i}@follow.x0 = v{i}\n");
            var caller = fields ? $"    var k: HF<W> during c = HF<W>.init({Each(static _ => "s", ", ")})\n    h<W>(k@uniq, b)\n"
                : Each(static i => $"    var k{i}: HF<W> during c = HF<W>.init(s)\n") + $"    h<W>({Each(static i => $"k{i}@uniq, b", ", ")})\n";
            var c = MirBuildTest.Compile($"contract Fam\n    associate View(o)\nstruct HF<T> {{o}}\n    T is Fam\n{held}{callee}func g<W>(s: ref/i32 during c, b: ref/i32 during c)\n    W is Fam\n    W.(Fam).View(c) is ref/i32 during c\n{caller}public func main() => ()\n");
            Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
            Assert.Empty(c.BuildMir().Findings);
            return c.Binding.RetentionWork + c.Binding.TermWalkWork;
        }

        long[] work = [.. new[] { 8, 16, 32, 64 }.Select(Work)];
        Assert.True(work[0] < work[1] && MirBorrowsTest.Grows(work[..3], 2) && MirBorrowsTest.Grows(work[1..], 2), $"work {string.Join(", ", work)}");
    }

    // SPEC 15.2.3, 8.2.3 (PLAN G2515): reading a projection as its form drops none of its relations: its atom stays what its subject bounds
    // (the first three, refused before and after, the last three their valid twins), identical projections relate no Origin arguments
    // (`fa-loc`: r gets nothing) and an identity that the caller alone knows makes a callee's storage hold nothing (`lc2-noT`).
    // SPEC 15.6.4, 15.6 (rule R; DECISIONS Q34): `U is T.(Fam).View(o)` is an identity that proves a Constraint of f, so it passes Loans: v's may
    // come to stand in t, "whether or not its body does it or could". Where t is a parameter of `use` (`fa-dec`), its Origins are fixed there and the
    // Loan is live to the end of the body. `fa-put-i`, the same relations with a requirement that does it, leaves the borrow of b in main's slot.
    [Theory]
    [InlineData("contract HasItem\n    associate Item\nfunc f<T>(k: ref/(ref/i32 during a) during s, t: ref/T during q) -> ref/i32 during q\n    T is HasItem\n    T.(HasItem).Item is ref/i32 during a\n    return $abort(\"x\")\nfunc g<W>(b: uniq/i32 during c, t: ref/W during d) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let v = b@follow@ref\n    let r = f<W>(v@ref, t)\n    b@follow = 2\n    return r@follow\npublic func main() => Console.writeLine(\"ok\")\n", "ComparisonLoanConflict_Kd b@follow = 2")] // ic-prj-i
    [InlineData("contract HasItem\n    associate Item\nfunc f<T>(k: ref/(ref/i32 during a) during s, t: ref/T during q) -> ref/i32 during q\n    T is HasItem\n    T.(HasItem).Item is ref/i32 during a\n    return k@follow\nfunc g<W>(b: uniq/i32 during c, t: ref/W during d) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let v = b@follow@ref\n    let r = f<W>(v@ref, t)\n    b@follow = 2\n    return r@follow\npublic func main() => Console.writeLine(\"ok\")\n", "ComparisonLoanConflict_Kd b@follow = 2")] // im-prj-i
    [InlineData("contract HasItem\n    associate Item\nfunc idr(x: ref/i32 during p) -> ref/i32 during p => x\nfunc g<T, C>(k: ref/i32 during a, t: ref/T during q, f: (ref/i32 during q) -> C) -> C\n    T is HasItem\n    T.(HasItem).Item is ref/i32 during a\n    return f(k)\nfunc use<W>(b: uniq/i32 during c, t: ref/W during d) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let r = g(b@follow@ref, t, idr)\n    b@follow = 2\n    return r@follow\npublic func main() => ()\n", "ComparisonLoanConflict_Kd b@follow = 2")] // c-law-fk-i
    [InlineData("contract Fam\n    associate View(o)\nfunc see<Q>(x: ref/Q) => ()\nfunc f<T, U>(k: uniq/(ref/i32 during q), v: ref/i32 during o, t: Option<U>)\n    T is Fam\n    U is T.(Fam).View(o)\n    U is T.(Fam).View(q)\n    ()\nfunc use<W>(b: uniq/i32 during c, x: ref/i32 during e, t: Option<W.(Fam).View(c)>)\n    W is Fam\n    W.(Fam).View(c) is W.(Fam).View(e)\n    var r: ref/i32 during e = x\n    f<W, W.(Fam).View(c)>(r@uniq, b@follow@ref, t@move)\n    b@follow = 2\n    see(r@ref)\npublic func main() => ()\n", "ComparisonLoanConflict_Kd b@follow = 2")] // fa-dec
    [InlineData("contract Fam\n    associate View(o)\n    func put(self: ref/Self, t: uniq/Self.(Fam).View(o), v: ref/i32 during o) -> ()\nstruct S\n    Self is Fam\n    associate View(o) is uniq/(ref/i32 during o) during o\n    public init() => ()\n    public func put(self: ref/Self, t: uniq/(uniq/(ref/i32 during o) during o), v: ref/i32 during o) -> () => t@follow@follow = v\nfunc f<T, U>(w: ref/T, v: ref/i32 during o, t: U)\n    T is Fam\n    U is T.(Fam).View(o)\n    var m = t@move\n    w.put(m@uniq, v)\nfunc use<W>(w: ref/W, b: uniq/i32 during c, t: W.(Fam).View(c))\n    W is Fam\n    f<W, W.(Fam).View(c)>(w, b@follow@ref, t@move)\n    b@follow = 2\npublic func main()\n    var n = 1\n    var k = 5\n    var slot = k@ref\n    let s = S.init()\n    use(s@ref, n@uniq, slot@uniq)\n    require slot@follow == 1 else => $abort(\"changed\")\n", "ComparisonLoanConflict_Kd b@follow = 2")] // fa-put-i
    [InlineData("contract Fam\n    associate View(o)\nfunc see<Q>(x: ref/Q) => ()\nfunc f<T, U>(k: uniq/(ref/i32 during q), v: ref/i32 during o, t: Option<U>)\n    T is Fam\n    U is T.(Fam).View(o)\n    U is T.(Fam).View(q)\n    ()\nfunc use<W>(b: uniq/i32 during c, x: ref/i32 during e)\n    W is Fam\n    W.(Fam).View(c) is W.(Fam).View(e)\n    let t: Option<W.(Fam).View(c)> = .None\n    var r: ref/i32 during e = x\n    f<W, W.(Fam).View(c)>(r@uniq, b@follow@ref, t@move)\n    b@follow = 2\n    see(r@ref)\npublic func main() => ()\n", "")] // fa-loc
    [InlineData("contract HasItem\n    associate Item\nstruct H<T>\n    T is HasItem\n    public var x: T.(HasItem).Item\n    public init(x: T.(HasItem).Item) => self.x = x@move\nfunc keep<T, U>(h: uniq/H<T>, v: U)\n    T is HasItem\n    return\nfunc g<W>(b: uniq/i32 during c, o: ref/i32 during c) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    var h = H<W>.init(o)\n    keep<W, ref/i32 during c>(h@uniq, b@follow@ref)\n    b@follow = 2\n    return h.x@follow\npublic func main() => Console.writeLine(\"ok\")\n", "")] // lc2-noT-v
    [InlineData("contract HasItem\n    associate Item\nfunc f<T>(k: ref/(ref/i32 during a) during s, t: ref/T during q) -> ref/i32 during q\n    T is HasItem\n    T.(HasItem).Item is ref/i32 during a\n    return $abort(\"x\")\nfunc g<W>(b: uniq/i32 during c, t: ref/W during d) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let v = b@follow@ref\n    let r = f<W>(v@ref, t)\n    let l = r@follow\n    b@follow = 2\n    return l\npublic func main() => Console.writeLine(\"ok\")\n", "")] // ic-prj-v
    [InlineData("contract HasItem\n    associate Item\nfunc f<T>(k: ref/(ref/i32 during a) during s, t: ref/T during q) -> ref/i32 during q\n    T is HasItem\n    T.(HasItem).Item is ref/i32 during a\n    return k@follow\nfunc g<W>(b: uniq/i32 during c, t: ref/W during d) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let v = b@follow@ref\n    let r = f<W>(v@ref, t)\n    let l = r@follow\n    b@follow = 2\n    return l\npublic func main() => Console.writeLine(\"ok\")\n", "")] // im-prj-v
    [InlineData("contract HasItem\n    associate Item\nfunc idr(x: ref/i32 during p) -> ref/i32 during p => x\nfunc g<T, C>(k: ref/i32 during a, t: ref/T during q, f: (ref/i32 during q) -> C) -> C\n    T is HasItem\n    T.(HasItem).Item is ref/i32 during a\n    return f(k)\nfunc use<W>(b: uniq/i32 during c, t: ref/W during d) -> i32\n    W is HasItem\n    W.(HasItem).Item is ref/i32 during c\n    let r = g(b@follow@ref, t, idr)\n    return r@follow\npublic func main() => ()\n", "")] // c-law-fk-v
    public void AProjectionsFormKeepsItsRelations(string source, string records) => Assert.Equal(records, MirBorrowsTest.Records(source));

    // SPEC 5.2.2, 15.6 (rule R; DECISIONS Q34; PLAN G2515): s may lead to storage that no argument names, but "only the Origins of the borrow's Type keep
    // the Loans of a value stored through it": the borrow of `m[0]` is in s's own Origin, which `b` only bounds, also by E's identity, "a premise of the body"
    // that names it. Unsafe code that reads that storage later (`nu-pj-i`: a cellar, 77 for 5 native) answers for what it finds there (SPEC 5.2.1, 5).
    [Fact]
    public void AnIdentityTiesNothing()
    {
        const string Program = "contract HasItem\n    associate Item\nstruct Sk {a}\n    public var t: uniq/(ref/i32 during a) during a\n" +
            "    public init(t: uniq/(ref/i32 during a) during a) => self.t = t@move\n    public func put(self: uniq/Self, v: ref/i32 during a) => self.t@follow = v\n" +
            "func eat<T>(t: T) => ()\nfunc mk<D>(x: ref/i32 during a, d: ref/D) -> D.(HasItem).Item\n    D is HasItem\n    D.(HasItem).Item is Sk during a\n    return $abort(\"x\")\n" +
            "func use<E>(x: ref/i32 during b, m: uniq/Array<i32> during b, d: ref/E)\n    E is HasItem\n    E.(HasItem).Item is Sk during b\n    var s: Sk during b = mk(x, d)\n    s.put(m[0]@ref)\n    eat(s@move)\n";
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Program}    m.append(7)\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Program}public func main() => ()\n"));
    }

    // The same where the result is written as the form of the projection (PLAN G2411): d stands past a shared layer, where nothing is kept.
    [Fact]
    public void AnAbstractPartTiesNothing()
    {
        const string Program = "contract HasItem\n    associate Item\nstruct Sk {a}\n    public var t: uniq/(ref/i32 during a) during a\n" +
            "    public init(t: uniq/(ref/i32 during a) during a) => self.t = t@move\n    public func put(self: uniq/Self, v: ref/i32 during a) => self.t@follow = v\n" +
            "func eat<T>(t: T) => ()\nfunc mk<D>(d: ref/D, n: i32) -> Sk during a\n    D is HasItem\n    D.(HasItem).Item is Sk during a\n    return $abort(\"x\")\n" +
            "func use<E>(m: uniq/Array<i32> during b, d: ref/E)\n    E is HasItem\n    E.(HasItem).Item is Sk during b\n    var s: Sk during b = mk(d, 1)\n    s.put(m[0]@ref)\n    eat(s@move)\n";
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Program}    m.append(7)\npublic func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{Program}public func main() => ()\n"));
    }

    // The same rule's other side (SPEC 15.6.4; PLAN G2515, `c-opt-t`, `c-arr-t`): the new equalities untie nothing either, so `t`, whose
    // exclusive layer the result is, ties it, and the borrow of `b` stored through the result is t's: accepted where `b` is written after the
    // last read of `t`, refused before it. Both are refused where the untie test leaves the whole rule Identity out.
    [Theory]
    [InlineData("Option", "var t: Option<ref/i32 during c> = .None\n    let p = slot<ref/i32 during c>(t@uniq)\n    p@follow = .Some(b@follow@ref)\n")] // c-opt-t
    [InlineData("Array", "var t: Array<ref/i32 during c> = []\n    let p = slot<ref/i32 during c>(t@uniq)\n    p@follow.append(b@follow@ref)\n")] // c-arr-t
    public void AnIdentityUntiesNothing(string container, string body)
    {
        var program = $"func see<Q>(x: ref/Q) => ()\nfunc slot<U>(t: uniq/{container}<ref/i32 during a> during s) -> uniq/{container}<U> during s\n" +
            $"    U is ref/i32 during a\n    return t\nfunc demo(b: uniq/i32 during c)\n    {body}";
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{program}    see(t@ref)\n    b@follow = 2\npublic func main() => ()\n"));
        Assert.Equal("ComparisonLoanConflict_Kd b@follow = 2", MirBorrowsTest.Records($"{program}    b@follow = 2\n    see(t@ref)\npublic func main() => ()\n"));
    }

    // SPEC 3.5, 15.6.4 route 2 (PLAN G2560): a call writes nothing behind a part that the use's premises make Copy, so once the part's own slot is
    // read for the last time the argument is free: an erased callee beside an abstract Copy part (the first two: a requirement, a virtual), a
    // callable called in the body and one handed on, where the Copy is the subject's, an associated Type's or an identity's. The slot itself
    // keeps the argument (the write before the read). Fail-before: every second form was refused.
    [Theory]
    [InlineData("func see<Q>(x: ref/Q) => ()\ncontract Put\n    func put<T, X>(self: ref/Self, k: uniq/T during s, v: ref/i32 during a)\n        T is (X, ref/i32 during a)\nfunc use<M, W, Y>(m: ref/M, b: uniq/i32 during c, x: W)\n    M is Put\n    W is (Y, ref/i32 during c)\n    Y is Copy\n    var r = x@move\n    m.put<W, Y>(r@uniq, b@follow@ref)\n", "    see(r@ref)\n", "b@follow = 2")] // cx-req
    [InlineData("func see<Q>(x: ref/Q) => ()\nopen struct Sv<T, X>\n    public init() => ()\n    public virtual func put(self: objref/Self, k: uniq/T during s, v: ref/i32 during a)\n        T is (X, ref/i32 during a)\n        k@follow.1 = v\nfunc use<W, Y>(m: objref/Sv<W, Y>, b: uniq/i32 during c, x: W)\n    W is (Y, ref/i32 during c)\n    Y is Copy\n    var r = x@move\n    m.put(r@uniq, b@follow@ref)\n", "    see(r@ref)\n", "b@follow = 2")] // cx-vir
    [InlineData("contract HoldsR<E>\n    associate Box is Copy\nfunc f<T>(x: T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> (), rd: (ref/T.Box) -> i32)\n    T is HoldsR<raw/u8>\n    var bx = x\n    set(bx@uniq, y@follow@uniq)\n", "    let l = rd(bx@ref)\n", "y@follow = 5")] // slot-own
    [InlineData("contract HoldsR<E>\n    associate Box is Copy\nfunc f<T>(x: uniq/T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> ())\n    T is HoldsR<raw/u8>\n    set(x, y)\nfunc g<T>(x: T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> (), rd: (ref/T.Box) -> i32)\n    T is HoldsR<raw/u8>\n    var bx = x\n    f<T>(bx@uniq, y@follow@uniq, set@move)\n", "    let l = rd(bx@ref)\n", "y@follow = 5")] // slot-call
    [InlineData("contract HoldsR<E>\n    associate Box\nfunc f<T, U>(x: T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> (), rd: (ref/T.Box) -> i32)\n    T is HoldsR<raw/u8>\n    T.Box is U\n    U is Copy\n    var bx = x\n    set(bx@uniq, y@follow@uniq)\n", "    let l = rd(bx@ref)\n", "y@follow = 5")] // at-id
    public void ACallWritesNothingBehindACopyPart(string source, string read, string write)
    {
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", MirBorrowsTest.Records($"{source}    {write}\n{read}public func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{source}{read}    {write}\npublic func main() => ()\n"));
    }

    // The same rule's bounds (PLAN G2560): each stays refused though the argument is written after the last read. The part itself must be Copy:
    // its subject's Copy (`at-base`, `cp-pj`) or a Copy part beside it (`at-side`) says nothing of it; and a slot behind an exclusive layer is
    // storage the body does not own, Copy or not (`at-unq`, `at-pair`).
    [Theory]
    [InlineData("contract HoldsR<E>\n    associate Box\nfunc f<T>(x: T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> (), rd: (ref/T.Box) -> i32)\n    T is HoldsR<raw/u8>\n    T is Copy\n    var bx = x@move\n    set(bx@uniq, y@follow@uniq)\n    let l = rd(bx@ref)\n", "y@follow = 5")] // at-base
    [InlineData("contract HasItem\n    associate Item\ncontract Put<X, V>\n    func put(self: ref/Self, k: uniq/X, v: V)\nfunc eat<Q>(x: Q) => ()\nfunc use<M, E>(m: ref/M, b: uniq/i32 during c, x: E.(HasItem).Item)\n    E is HasItem\n    E is Copy\n    M is Put<E.(HasItem).Item, ref/i32 during c>\n    var r = x@move\n    m.put(r@uniq, b@follow@ref)\n    eat(r@move)\n", "b@follow = 2")] // cp-pj
    [InlineData("contract HoldsR<E>\n    associate Box is Copy\nfunc f<T, U>(x: (T.Box, U), y: uniq/i32 during q, set: (uniq/(T.Box, U), uniq/i32 during q) -> (), rd: (ref/(T.Box, U)) -> i32)\n    T is HoldsR<raw/u8>\n    var bx = x@move\n    set(bx@uniq, y@follow@uniq)\n    let l = rd(bx@ref)\n", "y@follow = 5")] // at-side
    [InlineData("contract HoldsR<E>\n    associate Box is Copy\nfunc f<T>(x: uniq/T.Box during a, y: uniq/i32 during q, set: (uniq/(uniq/T.Box during a), uniq/i32 during q) -> (), rd: (ref/T.Box) -> i32)\n    T is HoldsR<raw/u8>\n    var bx = x@move\n    set(bx@uniq, y@follow@uniq)\n    let l = rd(bx@follow@ref)\n", "y@follow = 5")] // at-unq
    [InlineData("func f<s/T>(x: s/T during a, y: uniq/i32 during q, set: (uniq/(s/T during a), uniq/i32 during q) -> (), rd: (ref/(s/T during a)) -> i32)\n    s is valueborrow\n    T is Copy\n    var bx = x@move\n    set(bx@uniq, y@follow@uniq)\n    let l = rd(bx@ref)\n", "y@follow = 5")] // at-pair
    public void APartThatIsNotCopyOrASlotBehindALayerKeepsTheArgument(string source, string write)
        => Assert.Equal($"ComparisonLoanConflict_Kd {write}", MirBorrowsTest.Records($"{source}    {write}\npublic func main() => ()\n"));

    // The premise is asked in the scope that wrote the part (SPEC 8.2.3, 8.15.1; PLAN G2606): h's `T is Copy` (`T.Box is Copy`) speaks of its
    // own T, at S<i32> an i32, so what h is handed may write behind bad's T and x keeps b: a Function value (`sc-fv`), a requirement
    // (`sc-rq`), a projection (`sc-pj`), a Function Item (`sc-im`). Each first record was empty on 53e0d7108, the same rule over h's scope.
    // bad's own premise counts where h has none (`sc-cp`). Written before the call, b is kept by nothing.
    [Theory]
    [InlineData("struct S<T>\n    public init() => ()\n    public func h<V, E>(self: ref/Self, x: V, v: E, set: (V, E) -> ())\n        T is Copy\n        set(x@move, v@move)\n    public func bad(self: ref/Self, x: T, b: uniq/Array<i32> during c, set: (T, ref/i32 during c) -> ())\n        let s = S<i32>.init()\n", "        s.h<T, ref/i32 during c>(x@move, b@follow[0]@ref, set@move)\n", "        b@follow = [1, 2, 3, 4]\n", "ComparisonLoanConflict_Kd b@follow = [1, 2, 3, 4]")] // sc-fv
    [InlineData("contract Put<E>\n    func put(self: Self, v: E)\nstruct S<T>\n    public init(z: ref/T) => ()\n    public func h<V, E>(self: ref/Self, x: V, v: E)\n        T is Copy\n        V is Put<E>\n        x@move.put(v@move)\n    public func bad(self: ref/Self, x: T, b: uniq/Array<i32> during c)\n        T is Put<ref/i32 during c>\n        let one: i32 = 1\n        let s = S<i32>.init(one@ref)\n", "        s.h<T, ref/i32 during c>(x@move, b@follow[0]@ref)\n", "        b@follow = [1, 2, 3, 4]\n", "ComparisonLoanConflict_Kd b@follow = [1, 2, 3, 4]")] // sc-rq
    [InlineData("contract Has\n    associate Box\nstruct S<T>\n    T is Has\n    public init() => ()\n    public func h<V, E>(self: ref/Self, x: V.Box, v: E, set: (V.Box, E) -> ())\n        V is Has\n        T.Box is Copy\n        set(x@move, v@move)\n    public func bad<U>(self: ref/Self, x: T.Box, b: uniq/i32 during c, set: (T.Box, ref/i32 during c) -> (), s: ref/S<U>)\n        U is Has\n        U.Box is Copy\n", "        s.h<T, ref/i32 during c>(x@move, b@follow@ref, set@move)\n", "        b@follow = 5\n", "ComparisonLoanConflict_Kd b@follow = 5")] // sc-pj
    [InlineData("contract Put<E>\n    func put(self: Self, v: E)\nstruct Wr<X, E>\n    X is Put<E>\n    public init() => ()\n    public func w(x: X, v: E) => x@move.put(v@move)\nstruct S<T>\n    public init() => ()\n    public func h<V, E, F>(self: ref/Self, x: V, v: E, set: F)\n        T is Copy\n        F is Callable<(V, E) -> ()>\n        set(x@move, v@move)\n    public func bad(self: ref/Self, x: T, b: uniq/i32 during c)\n        T is Put<ref/i32 during c>\n        let s = S<i32>.init()\n        let p = Wr<T, ref/i32 during c>.w\n", "        s.h(x@move, b@follow@ref, p)\n", "        b@follow = 5\n", "ComparisonLoanConflict_Kd b@follow = 5")] // sc-im
    [InlineData("struct S<T>\n    public init() => ()\n    public func h<V, E>(self: ref/Self, x: V, v: E, set: (V, E) -> ())\n        set(x@move, v@move)\n    public func good(self: ref/Self, x: T, b: uniq/i32 during c, set: (T, ref/i32 during c) -> ())\n        T is Copy\n        let s = S<i32>.init()\n", "        s.h<T, ref/i32 during c>(x, b@follow@ref, set@move)\n", "        b@follow = 5\n", "")] // sc-cp
    public void ACopyPremiseIsAskedInTheScopeThatWroteThePart(string source, string call, string write, string after)
    {
        Assert.Equal(after, MirBorrowsTest.Records($"{source}{call}{write}public func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{source}{write}{call}public func main() => ()\n"));
    }

    // Named losses (PLAN G2515; class 3), valid by SPEC 15.6.4: a Tuple may keep an argument whose Origin one of its places names where another
    // place could hold it, with an abstract part (`gv-mx-ex`) or none (`o-mx2-t`). The written Tuple is refused without PLAN G2515 too, and its
    // identity spelling, one Type with it (SPEC 8.2.3), is refused with it. The way out: the argument names no Origin of the Tuple.
    [Theory]
    [InlineData("func see<Q>(x: ref/Q) => ()\nfunc f<T, X>(k: uniq/T, v: ref/i32 during a)\n    T is (X, uniq/i32 during a)\n    X is Copy\n    ()\nfunc use<W, Y>(b: uniq/i32 during c, x: W)\n    W is (Y, uniq/i32 during c)\n    Y is Copy\n    var r = x@move\n    f<W, Y>(r@uniq, b@follow@ref)\n    b@follow = 2\n    see(r@ref)\npublic func main() => ()\n", "func see<Q>(x: ref/Q) => ()\nfunc f<X>(k: uniq/(X, uniq/i32 during a), v: ref/i32 during a)\n    X is Copy\n    ()\nfunc use<Y>(b: uniq/i32 during c, x: (Y, uniq/i32 during c))\n    Y is Copy\n    var r = x@move\n    f<Y>(r@uniq, b@follow@ref)\n    b@follow = 2\n    see(r@ref)\npublic func main() => ()\n", "b@follow = 2")] // gv-mx-ex
    [InlineData("func see<Q>(x: ref/Q) => ()\nfunc f<T>(k: uniq/T, v: ref/i32 during a, z: ref/i32 during e) -> i32\n    T is (ref/i32 during e, uniq/i32 during a)\n    return k@follow.0@follow + v@follow\nfunc demo(n: uniq/i32 during c, b: uniq/i32 during c, z: ref/i32 during d)\n    var t: (ref/i32 during d, uniq/i32 during c) = (z, n@follow@uniq)\n    let r = f(t@uniq, b@follow@ref, z)\n    b@follow = r\n    see(t@ref)\npublic func main() => ()\n", "func see<Q>(x: ref/Q) => ()\nfunc f(k: uniq/(ref/i32 during e, uniq/i32 during a), v: ref/i32 during a, z: ref/i32 during e) -> i32 => k@follow.0@follow + v@follow\nfunc demo(n: uniq/i32 during c, b: uniq/i32 during c, z: ref/i32 during d)\n    var t: (ref/i32 during d, uniq/i32 during c) = (z, n@follow@uniq)\n    let r = f(t@uniq, b@follow@ref, z)\n    b@follow = r\n    see(t@ref)\npublic func main() => ()\n", "b@follow = r")] // o-mx2-t
    public void ATuplesIdentityKeepsWhatItsWrittenTwinKeeps(string identity, string written, string write)
    {
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", MirBorrowsTest.Records(identity));
        Assert.Equal($"ComparisonLoanConflict_Kd {write}", MirBorrowsTest.Records(written));
    }

    // SPEC 8.2.3 ("All Type checking in the scope treats identical Types as one Type"; the meaning does not depend on the spelling of
    // premises), 15.6.4 (PLAN G986): a function's declared record takes its own Types as its premises make them, so it is the record of
    // the twin spelling the identified Types alike: y kept under `T is V` (P1), by a handed `mk: (E) -> U` (Rb) and a writer
    // `set: (uniq/U, E)` (K9's) under `T is U`, inside a nested Type, through a premise giving a nested form and a second premise, and
    // under a method's `V is T`, its own Type identified with its enclosing Type's (the scope chain); under `T is raw/u8` the raw layer
    // t's referent holds (untied). The identity an associated Type's requirement supplies (`associate Item is V`) and a premise on a
    // projection keep y alike.
    // Fail-before on 7c258a4f50: each premised record but the associated Type's kept only `0 Content` (the method's `0 Content, 1 Content`,
    // the raw row `own {0 Content}, reached {0 Content}`).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    // PLAN G1976 (class 1; R7-E5 `same`): `X.(K<V>).Y` and `X.(K<i32>).Y` are one Type under `V is i32`, though no premise names either, so
    // slot and the result keep y (t5, t6; fail-before: neither did).
    // PLAN G1985 (class 1; DECISIONS R7-M306): the same where a Contract argument names an Origin (the KeyedY rows): `X.(K<V>).Y` and
    // `X.(K<ref/i32 during o>).Y` under `V is ref/i32 during o`, also inside a Tuple, beside `origin o == p`, through a premise that names
    // another spelling (`X.(J).W`), under a pair layer and through a supplied Constraint; y's part, its content, the result, and a handed
    // callable's result and write. Fail-before: none kept y. The last row is the kept cost: with nothing relating o and p the two Types
    // are apart by their Origins alone, which both spellings count as one ("decided per argument, never per Origin").
    // PLAN G1985's groups (DECISIONS R7-M306; artifacts/units/g1985/attack.md), one row each past the first above: 2, the Origins one by
    // `outlives` both ways (l1p); 3, an identity supplied two steps down beside them (r1i); 4, the same with no Origin anywhere (x1i);
    // 5, a constructed form two steps down that holds slot's Type (p5i, commit B). Fail-before on dev d18f230c8: none kept y.
    // A handed Function value's own entry (2) is of a common Function Type, Owned (design-t 14.1 F2), so neither spelling keeps it.
    [Theory]
    [InlineData("func f<T, V>(slot: uniq/T, y: V) -> ()\n    T is V\n    return", "func f<T>(slot: uniq/T, y: T) -> ()\n    return", "1 Value")]
    [InlineData("func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> U) -> ()\n    T is U\n    return", "func f<T, U, E>(slot: uniq/T, y: E, mk: (E) -> T) -> ()\n    return", "1 Value")]
    [InlineData("func f<T, U, E>(slot: uniq/T, y: E, set: (uniq/U, E) -> ()) -> ()\n    T is U\n    return", "func f<T, E>(slot: uniq/T, y: E, set: (uniq/T, E) -> ()) -> ()\n    return", "1 Value")]
    [InlineData(Box + "func f<T, V>(slot: uniq/B<T>, y: B<V>) -> ()\n    T is V\n    return", Box + "func f<T>(slot: uniq/B<T>, y: B<T>) -> ()\n    return", "1 Value")]
    [InlineData(Box + "func f<T, V>(slot: uniq/T, y: V) -> ()\n    T is B<V>\n    return", Box + "func f<V>(slot: uniq/B<V>, y: V) -> ()\n    return", "1 Value")]
    [InlineData("func f<T, U, V>(slot: uniq/T, y: V) -> ()\n    T is U\n    U is V\n    return", "func f<T>(slot: uniq/T, y: T) -> ()\n    return", "1 Value")]
    [InlineData(Box + "    public func f<V>(self: ref/Self, slot: uniq/T, y: V) -> ()\n        V is T\n        return", Box + "    public func f(self: ref/Self, slot: uniq/T, y: T) -> ()\n        return", "2 Value")]
    [InlineData("func f<T>(t: uniq/(uniq/T during a))\n    T is raw/u8\n    t@follow@follow = t@follow@raw@raw/u8", "func f(t: uniq/(uniq/(raw/u8) during a))\n    t@follow@follow = t@follow@raw@raw/u8", "")]
    [InlineData("contract HoldsV<V>\n    associate Item is V\nfunc f<I, V>(slot: uniq/I.Item, y: V) -> ()\n    I is HoldsV<V>\n    return", "contract HoldsV<V>\n    associate Item is V\nfunc f<I, V>(slot: uniq/V, y: V) -> ()\n    I is HoldsV<V>\n    return", "1 Value")]
    [InlineData("contract HasItem\n    associate Item\nfunc f<I, V>(slot: uniq/I.Item, y: V) -> ()\n    I is HasItem\n    I.Item is V\n    return", "contract HasItem\n    associate Item\nfunc f<I>(slot: uniq/I.Item, y: I.Item) -> ()\n    I is HasItem\n    return", "1 Value")]
    [InlineData("contract K<B>\n    associate Y\nfunc f<X, V>(slot: uniq/X.(K<V>).Y, y: X.(K<i32>).Y) -> ()\n    X is K<V>\n    X is K<i32>\n    V is i32\n    return", "contract K<B>\n    associate Y\nfunc f<X>(slot: uniq/X.(K<i32>).Y, y: X.(K<i32>).Y) -> ()\n    X is K<i32>\n    return", "1 Value")]
    [InlineData("contract K<B>\n    associate Y\nfunc f<X, V>(y: X.(K<i32>).Y) -> X.(K<V>).Y\n    X is K<V>\n    X is K<i32>\n    V is i32\n    return y@move", "contract K<B>\n    associate Y\nfunc f<X>(y: X.(K<i32>).Y) -> X.(K<i32>).Y\n    X is K<i32>\n    return y@move", "result {0 Value}")]
    [InlineData("contract K1<B>\n    associate A is B\ncontract W<B>\n    associate C is K1<B>\nfunc f<L, V>(slot: uniq/L.(W<V>).C.(K1<V>).A, y: V) -> ()\n    L is W<V>\n    return", "contract K1<B>\n    associate A is B\ncontract W<B>\n    associate C is K1<B>\nfunc f<L, V>(slot: uniq/V, y: V) -> ()\n    L is W<V>\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<V>).Y, y: X.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", KeyedY + "func f<X, V>(slot: uniq/X.(K<ref/i32 during o>).Y, y: X.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<(V, ref/i32 during p)>).Y, y: X.(K<(ref/i32 during o, ref/i32 during p)>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<(V, ref/i32 during p)>\n    X is K<(ref/i32 during o, ref/i32 during p)>\n    V is ref/i32 during o\n    return", KeyedY + "func f<X, V>(slot: uniq/X.(K<(ref/i32 during o, ref/i32 during p)>).Y, y: X.(K<(ref/i32 during o, ref/i32 during p)>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<(V, ref/i32 during p)>\n    X is K<(ref/i32 during o, ref/i32 during p)>\n    V is ref/i32 during o\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<V>).Y, y: X.(K<ref/i32 during p>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    V is ref/i32 during o\n    origin o == p\n    return", KeyedY + "func f<X, V>(slot: uniq/X.(K<ref/i32 during p>).Y, y: X.(K<ref/i32 during p>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    V is ref/i32 during o\n    origin o == p\n    return", "1 Value")]
    [InlineData(KeyedY + "contract J\n    associate W\nfunc f<X>(slot: uniq/X.(J).W, y: X.(K<ref/i32 during p>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    X is J\n    origin o == p\n    X.(K<ref/i32 during o>).Y is X.(J).W\n    return", KeyedY + "contract J\n    associate W\nfunc f<X>(slot: uniq/X.(K<ref/i32 during p>).Y, y: X.(K<ref/i32 during p>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    X is J\n    origin o == p\n    X.(K<ref/i32 during o>).Y is X.(J).W\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, s/U, V>(slot: uniq/X.(K<s/V during o>).Y, y: X.(K<s/(ref/i32 during o) during o>).Y, c: s/U, u: ref/i32 during o) -> ()\n    s is owner or ref\n    X is K<s/V during o>\n    X is K<s/(ref/i32 during o) during o>\n    V is ref/i32 during o\n    return", KeyedY + "func f<X, s/U, V>(slot: uniq/X.(K<s/(ref/i32 during o) during o>).Y, y: X.(K<s/(ref/i32 during o) during o>).Y, c: s/U, u: ref/i32 during o) -> ()\n    s is owner or ref\n    X is K<s/V during o>\n    X is K<s/(ref/i32 during o) during o>\n    V is ref/i32 during o\n    return", "1 Value")]
    [InlineData(KeyedY + "contract HoldsV<B>\n    associate Item is B\nfunc f<X, I>(slot: uniq/X.(K<I.(HoldsV<ref/i32 during o>).Item>).Y, y: X.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> ()\n    I is HoldsV<ref/i32 during o>\n    X is K<I.(HoldsV<ref/i32 during o>).Item>\n    X is K<ref/i32 during o>\n    return", KeyedY + "contract HoldsV<B>\n    associate Item is B\nfunc f<X, I>(slot: uniq/X.(K<ref/i32 during o>).Y, y: X.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> ()\n    I is HoldsV<ref/i32 during o>\n    X is K<I.(HoldsV<ref/i32 during o>).Item>\n    X is K<ref/i32 during o>\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<V>).Y, y: (X.(K<ref/i32 during o>).Y, i32), u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", KeyedY + "func f<X, V>(slot: uniq/X.(K<ref/i32 during o>).Y, y: (X.(K<ref/i32 during o>).Y, i32), u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<V>).Y, y: ref/(X.(K<ref/i32 during o>).Y), u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", KeyedY + "func f<X, V>(slot: uniq/X.(K<ref/i32 during o>).Y, y: ref/(X.(K<ref/i32 during o>).Y), u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", "1 Content")]
    [InlineData(KeyedY + "func f<X, V>(y: X.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> X.(K<V>).Y\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return y@move", KeyedY + "func f<X, V>(y: X.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> X.(K<ref/i32 during o>).Y\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return y@move", "result {0 Value}")]
    [InlineData(KeyedY + "func f<X, V, E>(slot: uniq/X.(K<V>).Y, y: E, mk: (E) -> X.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", KeyedY + "func f<X, V, E>(slot: uniq/X.(K<V>).Y, y: E, mk: (E) -> X.(K<V>).Y, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, V, E>(slot: uniq/X.(K<V>).Y, y: E, set: (uniq/X.(K<ref/i32 during o>).Y, E) -> (), u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", KeyedY + "func f<X, V, E>(slot: uniq/X.(K<V>).Y, y: E, set: (uniq/X.(K<V>).Y, E) -> (), u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<V>).Y, y: X.(K<ref/i32 during p>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    V is ref/i32 during o\n    return", KeyedY + "func f<X, V>(slot: uniq/X.(K<ref/i32 during o>).Y, y: X.(K<ref/i32 during p>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    V is ref/i32 during o\n    return", "1 Value")]
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<V>).Y, y: X.(K<ref/i32 during p>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    V is ref/i32 during o\n    origin o outlives p\n    origin p outlives o\n    return", KeyedY + "func f<X, V>(slot: uniq/X.(K<ref/i32 during p>).Y, y: X.(K<ref/i32 during p>).Y, u: ref/i32 during o, t: ref/i32 during p) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    V is ref/i32 during o\n    origin o outlives p\n    origin p outlives o\n    return", "1 Value")]
    [InlineData(SuppliedTwoDeep + KeyedY + "func f<X>(slot: uniq/" + SL + ", w: ref/X, u: ref/i32 during o, t: ref/i32 during p, y: X.(K<ref/i32 during o>).Y.(Q1).N.(Q0).W) -> ()\n    X is J3\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    X.(K<ref/i32 during o>).Y is Q1\n    X.(K<ref/i32 during p>).Y is R1<" + SL + ">\n    origin o outlives p\n    origin p outlives o\n    return", SuppliedTwoDeep + KeyedY + "func f<X>(slot: uniq/X.(K<ref/i32 during o>).Y.(Q1).N.(Q0).W, w: ref/X, u: ref/i32 during o, t: ref/i32 during p, y: X.(K<ref/i32 during o>).Y.(Q1).N.(Q0).W) -> ()\n    X is J3\n    X is K<ref/i32 during o>\n    X is K<ref/i32 during p>\n    X.(K<ref/i32 during o>).Y is Q1\n    X.(K<ref/i32 during p>).Y is R1<" + SL + ">\n    origin o outlives p\n    origin p outlives o\n    return", "4 Value")]
    [InlineData(SuppliedTwoDeep + "func f<X>(slot: uniq/" + SL + ", w: ref/X, y: " + SM + ") -> ()\n    X is J3 and M3 and Q2\n    X.(Q2).Y is R1<" + SL + ">\n    X.(Q2).Y is R1<" + SM + ">\n    return", SuppliedTwoDeep + "func f<X>(slot: uniq/" + SM + ", w: ref/X, y: " + SM + ") -> ()\n    X is J3 and M3 and Q2\n    X.(Q2).Y is R1<" + SL + ">\n    X.(Q2).Y is R1<" + SM + ">\n    return", "2 Value")]
    [InlineData(SuppliedTwoDeep + "contract JS\n    associate V\nfunc f<X>(slot: uniq/X.(JS).V, w: ref/X, y: " + SM + ") -> ()\n    X is J3 and M3 and Q2 and JS\n    " + SL + " is (X.(JS).V, i32)\n    X.(Q2).Y is R1<" + SL + ">\n    X.(Q2).Y is R1<" + SM + ">\n    return", SuppliedTwoDeep + "contract JS\n    associate V\nfunc f<X>(slot: uniq/X.(JS).V, w: ref/X, y: (X.(JS).V, i32)) -> ()\n    X is J3 and M3 and Q2 and JS\n    " + SL + " is (X.(JS).V, i32)\n    X.(Q2).Y is R1<" + SL + ">\n    X.(Q2).Y is R1<" + SM + ">\n    return", "2 Value")]
    public void AFunctionsDeclaredRecordReadsItsOwnTypesUnderItsPremises(string premised, string spelled, string kept)
    {
        var record = Declared(Bind(premised + "\n"), "f");
        Assert.Equal((Declared(Bind(spelled + "\n"), "f"), true), (record, record.Contains(kept, StringComparison.Ordinal)));
    }

    // SPEC 8.2.3, 15.6.4 (DECISIONS R7-M306): setting Origins aside makes no other Types one: an argument `ref/u8 during o` beside
    // `V is ref/i32 during o`, another associated Type and another subject keep slot free of y, as do a handed callable's result and write.
    // The last two rows are held under PLAN G2395 (the owner's O-867 (A)): design-t 13.1's Abstract entry stands at every abstract place
    // with no Type test, so mk's and set's entries for what their `X.(K<ref/u8 during o>).Y` hides stand at slot's `X.(K<V>).Y` too (an
    // over-retention, refusing more and accepting nothing more). Removal: G2395's unit gives the Abstract entry its hiding part's Type,
    // and both rows return to `store 0: own {0 Content}, reached`.
    [Theory]
    [InlineData(KeyedY + "func f<X, V>(slot: uniq/X.(K<V>).Y, y: X.(K<ref/u8 during o>).Y, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/u8 during o>\n    V is ref/i32 during o\n    return", "store 0: own {0 Content}, reached")]
    [InlineData("contract K<B>\n    associate Y\n    associate Q\nfunc f<X, V>(slot: uniq/X.(K<V>).Y, y: X.(K<ref/i32 during o>).Q, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    return", "store 0: own {0 Content}, reached")]
    [InlineData(KeyedY + "func f<X, Z, V>(slot: uniq/X.(K<V>).Y, y: Z.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    Z is K<ref/i32 during o>\n    return", "store 0: own {0 Content}, reached")]
    [InlineData(KeyedY + "func f<X, V, E>(slot: uniq/X.(K<V>).Y, y: E, mk: (E) -> X.(K<ref/u8 during o>).Y, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/u8 during o>\n    V is ref/i32 during o\n    return", "store 0: own {0 Content, 1 Value}, reached")] // PLAN G2395, O-867 (A)
    [InlineData(KeyedY + "func f<X, V, E>(slot: uniq/X.(K<V>).Y, y: E, set: (uniq/X.(K<ref/u8 during o>).Y, E) -> (), u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n    X is K<ref/u8 during o>\n    V is ref/i32 during o\n    return", "store 0: own {0 Content, 1 Value}, reached")] // PLAN G2395, O-867 (A)
    public void SettingOriginsAsideJoinsNoOtherTypes(string function, string expected)
        => Assert.StartsWith(expected, Declared(Bind(function + "\n"), "f"), StringComparison.Ordinal);

    // DECISIONS R7-M306 (F's ruling 1, item 4): the states the Origins-aside classes drop add no record of their own: a program answers as
    // its twin with slot spelled as y (`spelled`). A conflicting class, of f's premises or only with Origins set aside (two applications of
    // one family bound apart, true in no instance), leaves f uncallable. A class Unproven by its Origins keeps its one record, and the
    // write conflicts as in the twin. Past the closure limit (Z's clause grows) the write conflicts under the premise (fail-before: not)
    // and without it, for both projections are `ref/i32 during a` at SK (rule R, SPEC 15.6.4; PLAN G3192: accepted before).
    [Theory]
    [InlineData("conflict", "struct SK {a}\n    Self is K<ref/i32 during static>\n    associate K<ref/i32 during static>.Y is ref/i32 during a\n    let q: ref/i32 during a\n    public init(q: ref/i32 during a) => self.q = q\n", "func f<X, V>(slot: uniq/X.(K<V>).Y, w: ref/X, v: V, u: ref/i32 during o, y: X.(K<ref/i32 during o>).Y)\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    V is i32\n    ()\n", "func g()\n", "let w = SK.init(z@ref)\n    f(h@uniq, w@ref, st(), st(), y@ref)", "K<ref/i32 during o>", "InvalidConstraint_Kd V is i32; NoApplicableOverload_Kd f(h@uniq, w@ref, st(), st(), y@ref)")]
    [InlineData("aside-conflict", "contract C\n    associate A(c)\nstruct SK {a}\n    Self is C\n    associate C.A(c) is i32\n    Self is K<i32>\n    associate K<i32>.Y is ref/i32 during a\n    Self is K<string>\n    associate K<string>.Y is ref/i32 during a\n    let q: ref/i32 during a\n    public init(q: ref/i32 during a) => self.q = q\n", "func f<X, V>(slot: uniq/X.(K<V>).Y, w: ref/X, v: V, u: ref/i32 during o, t: ref/i32 during p, y: X.(K<i32>).Y)\n    X is C\n    X.(C).A(o) is i32\n    X.(C).A(p) is V\n    X is K<i32>\n    X is K<V>\n    V is string\n    ()\n", "func g()\n", "let w = SK.init(z@ref)\n    f(h@uniq, w@ref, \"s\", st(), st(), y@ref)", "K<string>", "NoApplicableOverload_Kd f(h@uniq, w@ref, \"s\", st(), st(), y@ref)")]
    [InlineData("unproven", "struct SK {a}\n    Self is K<ref/i32 during static>\n    associate K<ref/i32 during static>.Y is ref/i32 during a\n    let q: ref/i32 during a\n    public init(q: ref/i32 during a) => self.q = q\n", "func f<X, V>(slot: uniq/X.(K<V>).Y, w: ref/X, v: V, u: ref/i32 during o, t: ref/i32 during p, y: X.(K<ref/i32 during o>).Y)\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    V is ref/i32 during p\n    ()\n", "func g()\n", "let w = SK.init(z@ref)\n    f(h@uniq, w@ref, st(), st(), st(), y@ref)", "K<ref/i32 during o>", "UnprovenConstraint_Kd V is ref/i32 during p; ComparisonLoanConflict_Kd y = 3")]
    [InlineData("limit", "contract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nstruct SK<Q> {a}\n    Self is K<(ref/i32 during static, Q)>\n    associate K<(ref/i32 during static, Q)>.Y is ref/i32 during a\n    let q: ref/i32 during a\n    public init(q: ref/i32 during a) => self.q = q\n", "func f<X, V, Z>(slot: uniq/X.(K<(V, Z.(Pq).Up)>).Y, w: ref/X, v: V, u: ref/i32 during o, n: ref/Z, up: ref/Z.(Pq).Up, y: X.(K<(ref/i32 during o, Z.(Pq).Up)>).Y)\n    Z is Pq\n    X is K<(V, Z.(Pq).Up)>\n    X is K<(ref/i32 during o, Z.(Pq).Up)>\n    V is ref/i32 during o\n    slot@follow = y@move\n", "func g<Z>(n: ref/Z, up: ref/Z.(Pq).Up)\n    Z is Pq\n", "let w = SK<Z.(Pq).Up>.init(z@ref)\n    f(h@uniq, w@ref, st(), st(), n, up, y@ref)", "K<(ref/i32 during o, Z.(Pq).Up)>", "ComparisonLoanConflict_Kd y = 3")]
    [InlineData("limit-n", "contract Pq[70]\n    associate Next is Pq\n    associate Up\n    Self.(Pq).Up is Self.(Pq).Next.(Pq).Next.(Pq).Up\nstruct SK<Q> {a}\n    Self is K<(ref/i32 during static, Q)>\n    associate K<(ref/i32 during static, Q)>.Y is ref/i32 during a\n    let q: ref/i32 during a\n    public init(q: ref/i32 during a) => self.q = q\n", "func f<X, V, Z>(slot: uniq/X.(K<(V, Z.(Pq).Up)>).Y, w: ref/X, v: V, u: ref/i32 during o, n: ref/Z, up: ref/Z.(Pq).Up, y: X.(K<(ref/i32 during o, Z.(Pq).Up)>).Y)\n    Z is Pq\n    X is K<(V, Z.(Pq).Up)>\n    X is K<(ref/i32 during o, Z.(Pq).Up)>\n    ()\n", "func g<Z>(n: ref/Z, up: ref/Z.(Pq).Up)\n    Z is Pq\n", "let w = SK<Z.(Pq).Up>.init(z@ref)\n    f(h@uniq, w@ref, st(), st(), n, up, y@ref)", "K<(V, Z.(Pq).Up)>", "ComparisonLoanConflict_Kd y = 3")]
    public void AStateTheOriginsAsideClassesDropAddsNoRecord(string name, string holder, string function, string caller, string call, string spelled, string records)
    {
        _ = name;
        var source = ContractChain.Expand(KeyedY + holder + "func st() -> ref/i32 during static => $abort(\"x\")\n" + function + caller +
            $"    var x = 1\n    var y = 2\n    let z = 4\n    var h = x@ref\n    {call}\n    y = 3\n    let k = h@follow\npublic func main() => ()\n");
        var slot = source.IndexOf("K<", source.IndexOf("slot: ", StringComparison.Ordinal), StringComparison.Ordinal);
        var twin = string.Concat(source.AsSpan(0, slot), spelled, source.AsSpan(source.IndexOf(">).Y, w:", slot, StringComparison.Ordinal) + 1));
        Assert.Equal((records, records), (MirBorrowsTest.Records(source), MirBorrowsTest.Records(twin)));
    }

    // SPEC 8.2.3 (equal projections of identical subjects and Contract arguments are identical), 15.6.4 (PLAN G1976, class 1; R7-E5 `same`):
    // a handed `set` that takes `X.(K<i32>).Y` takes f's `y: X.(K<V>).Y` under `V is i32` (t3), and one that takes `B.(K<i32>).Y` takes
    // `y: A.(K<i32>).Y` under `A is B` (t4): no premise names either projection. So h keeps y's Loan, as with one spelling (t3s), and
    // `y = 3` conflicts while h is used. Without the premise `set` cannot take y (t4n: valid). Fail-before: t3 and t4 were accepted.
    // PLAN G1985 (class 1): ci1 is t3 with an argument that names an Origin (`V is ref/i32 during o`; fail-before: accepted), ci1n t3n (accepted until PLAN G3192).
    [Theory]
    [InlineData("t3", "<T, X, V>(slot: uniq/T, x: ref/X, v: V, y: X.(K<V>).Y, set: (uniq/T, X.(K<i32>).Y) -> ())\n    X is K<V>\n    X is K<i32>\n    V is i32\n    set(slot, y@move)\n", "7", "ComparisonLoanConflict_Kd y = 3")]
    [InlineData("t3n", "<T, X, V>(slot: uniq/T, x: ref/X, v: V, y: X.(K<V>).Y, set: (uniq/T, X.(K<i32>).Y) -> ())\n    X is K<V>\n    X is K<i32>\n    ()\n", "7", "ComparisonLoanConflict_Kd y = 3")] // I by rule R (SPEC 15.6.4): at SK the slot's projection and y's are both `ref/i32 during a`
    [InlineData("t3s", "<T, X>(slot: uniq/T, x: ref/X, v: i32, y: X.(K<i32>).Y, set: (uniq/T, X.(K<i32>).Y) -> ())\n    X is K<i32>\n    set(slot, y@move)\n", "7", "ComparisonLoanConflict_Kd y = 3")]
    [InlineData("t4", "<T, A, B>(slot: uniq/T, a: ref/A, b: ref/B, y: A.(K<i32>).Y, set: (uniq/T, B.(K<i32>).Y) -> ())\n    A is K<i32>\n    B is K<i32>\n    A is B\n    set(slot, y@move)\n", "k@ref", "ComparisonLoanConflict_Kd y = 3")]
    [InlineData("t4n", "<T, A, B>(slot: uniq/T, a: ref/A, b: ref/B, y: A.(K<i32>).Y, set: (uniq/T, B.(K<i32>).Y) -> ())\n    A is K<i32>\n    B is K<i32>\n    ()\n", "k@ref", "")]
    [InlineData("ci1", "<T, X, V>(slot: uniq/T, x: ref/X, v: V, u: ref/i32 during o, y: X.(K<V>).Y, set: (uniq/T, X.(K<ref/i32 during o>).Y) -> ())\n    X is K<V>\n    X is K<ref/i32 during o>\n    V is ref/i32 during o\n    set(slot, y@move)\n", "st(), st()", "ComparisonLoanConflict_Kd y = 3")]
    [InlineData("ci1n", "<T, X, V>(slot: uniq/T, x: ref/X, v: V, u: ref/i32 during o, y: X.(K<V>).Y, set: (uniq/T, X.(K<ref/i32 during o>).Y) -> ())\n    X is K<V>\n    X is K<ref/i32 during o>\n    ()\n", "st(), st()", "ComparisonLoanConflict_Kd y = 3")] // I by rule R as t3n: the reference that names an Origin selects the same conformance (PLAN G3192)
    public void AHandedCallableTakesAnInputOfAnIdenticalProjection(string name, string function, string second, string records)
    {
        _ = name;
        Assert.Equal(records, MirBorrowsTest.Records(
            KeyedY + "struct SK {a}\n    Self is K<i32>\n    associate K<i32>.Y is ref/i32 during a\n    Self is K<ref/i32 during static>\n" +
            "    associate K<ref/i32 during static>.Y is ref/i32 during a\n    let q: ref/i32 during a\n    public init(q: ref/i32 during a) => self.q = q\n" +
            "func st() -> ref/i32 during static => $abort(\"x\")\n" + ChainHolder + "func store(h: uniq/(Hd during o), v: ref/i32 during o) => h.r = v\nfunc f" + function +
            $"func g()\n    var x = 1\n    var y = 2\n    let z = 4\n    var h = Hd.init(x@ref)\n    let k = SK.init(z@ref)\n    f(h@uniq, k@ref, {second}, y@ref, store)\n" +
            "    y = 3\n    let r = h.r@follow\npublic func main() => ()\n"));
    }

    // SPEC 15.6.4 ("a value of its Type, of a part it holds by value"; "a callable the instantiated contract hands the callee's body ... may
    // retain the argument there"; PLAN G1080, class 1): a handed callable that takes a part an Origin-free input holds by value, a Field
    // (fd), a Tuple element (tp) or a Case payload (op2), through a callable value an input holds (cv), a Contract requirement (rq4) or a
    // result stored (rs), may retain the input in storage of the callee's own T0, so h keeps y's Loan and `y = 3` conflicts while h is
    // used; written after h's last use it is valid. Fail-before on 754ef1e8d: each conflict was accepted (Takes read y's whole Type only).
    [Theory]
    [InlineData("fd", "func f<S, T0>(slot: uniq/T0, y: B<S>, set: (uniq/T0, S) -> ())\n    set(slot, y.item@move)\n", "x@ref", "B.init(y@ref), store")]
    [InlineData("tp", "func f<S, T0>(slot: uniq/T0, y: (S, i32), set: (uniq/T0, S) -> ())\n    set(slot, y.0@move)\n", "x@ref", "(y@ref, 1), store")]
    [InlineData("op2", "func f<S, T0>(slot: uniq/T0, y: Option<S>, set: (uniq/T0, S) -> ())\n    match y@move\n        .Some(let e) => set(slot, e@move)\n        .None => ()\n", "x@ref", ".Some(y@ref), store")]
    [InlineData("cv", "struct Pt<A, V>\n    public let put: (uniq/A, V) -> ()\n    public init(put: (uniq/A, V) -> ()) => self.put = put@move\nfunc f<S, T0>(slot: uniq/T0, y: B<S>, p: Pt<T0, S>)\n    let put = p.put@move\n    put(slot, y.item@move)\n", "x@ref", "B.init(y@ref), Pt.init(store)")]
    [InlineData("rq4", "contract PutA\n    associate E\n    func put(self: uniq/Self, v: Self.E)\nstruct Hd {o}\n    Self is PutA\n    associate PutA.E is ref/i32 during o\n    public var r: ref/i32 during o\n    public init(r: ref/i32 during o) => self.r = r\n    public func put(self: uniq/Self, v: ref/i32 during o) => self.r = v@move\nfunc f<T0>(slot: uniq/T0, y: B<T0.E>)\n    T0 is PutA\n    slot.put(y.item@move)\n", "Hd.init(x@ref)", "B.init(y@ref)")]
    [InlineData("rs", "func f<S, T0>(slot: uniq/T0, y: B<S>, mk: (S) -> T0)\n    slot@follow = mk(y.item@move)\n", "x@ref", "B.init(y@ref), pass")]
    public void AHandedCallableTakesAPartAnInputHoldsByValue(string name, string function, string holder, string arguments)
    {
        _ = name;
        var read = holder == "x@ref" ? "h@follow" : "h.r@follow";
        string Records(string before, string after) => MirBorrowsTest.Records(
            Box + "func store(h: uniq/(ref/i32 during o), v: ref/i32 during o) => h@follow = v@move\nfunc pass(v: ref/i32 during o) -> ref/i32 during o => v@move\n" +
            function + $"func g()\n    var x = 1\n    var y = 2\n    var h = {holder}\n    f(h@uniq, {arguments})\n{before}    let k = {read}\n{after}public func main() => ()\n");
        Assert.Equal(("ComparisonLoanConflict_Kd y = 3", string.Empty), (Records("    y = 3\n", string.Empty), Records(string.Empty, "    y = 3\n")));
    }

    // SPEC 15.6.4 (PLAN G1080): Takes reads the parts an input holds by value by HiddenKind's walk, each (Type, kind) once (Enters), each
    // against the handed callable's parameters (Occurs), once per (callable, input, reading) (retentionTakes), so f's declared record and
    // g's call of f over an input of n + 1 parts take work linear in n, with one slot and with n slots of n kept Types, whose positions
    // each ask Filled (n = 8 to 64; TermWalkWork); f keeps y in slot0's T0. The parts may lie in an rc handle's payload (PLAN G2082: held
    // by value for retention, the walk enters it once).
    [Fact]
    public void AHandedCallableReadsThePartsAnInputHoldsByValueInLinearWork()
    {
        static long Work(int n, int slots, bool rc)
        {
            var (parts, kept) = (string.Join(", ", Enumerable.Range(0, n).Select(static i => $"A{i}")), Enumerable.Range(0, slots).ToArray());
            var zeros = $"({string.Join(", ", Enumerable.Repeat("0", n + 1))})";
            var c = Bind(
                (rc ? Box : string.Empty) +
                $"func f<S, {string.Join(", ", kept.Select(static i => $"T{i}"))}, {parts}>({string.Join(", ", kept.Select(static i => $"slot{i}: uniq/T{i}"))}, y: {(rc ? $"rc/B<({parts}, S)>" : $"({parts}, S)")}, set: (uniq/T0, S) -> ())\n    return\n" +
                $"func put(s: uniq/i32, z: i32) => ()\nfunc g()\n{string.Concat(kept.Select(static i => $"    var v{i} = 0\n"))}    f({string.Join(", ", kept.Select(static i => $"v{i}@uniq"))}, {(rc ? $"B.init({zeros})@rc" : zeros)}, put)\n");
            Assert.Contains($"store 0: own {{0 Content, {slots} Value", Declared(c, "f"), StringComparison.Ordinal);
            return c.Binding.TermWalkWork;
        }

        foreach (var (slots, rc) in new (Func<int, int>, bool)[] { (static _ => 1, false), (static n => n, false), (static _ => 1, true), (static n => n, true) })
        {
            long[] work = [.. new[] { 8, 16, 32, 64 }.Select(n => Work(n, slots(n), rc))];
            Assert.True(work[0] < work[1] && MirBorrowsTest.Grows(work[..3], 2) && MirBorrowsTest.Grows(work[1..], 2), $"work {string.Join(", ", work)}");
        }
    }

    // SPEC 15.6.4 ("These rules compose through any number of such calls"; PLAN G2301): the records of a handed requirement at a known Self
    // (its own contract, TyCtxt.Record) reach their least fixpoint in two computations per requirement and no Limit: a Contract's
    // requirements hand each other at one Self (its own Self row), one strongly connected set of n = 1, 8, 32 and 40 records, and a chain of
    // 40 refining Contracts, each requirement handing its own and those of the Contracts below it (40 records deep on the stack, each a set
    // of its own; HandedBound counts a declaration's recurrence, not depth), each handed by `look` at M := Tab, whose own computation counts
    // too (RetentionWork).
    [Fact]
    public void AContractsRequirementsReachTheirFixpointInTwoRounds()
    {
        static void Check(int n, bool chain)
        {
            string[] requirements = [.. Enumerable.Range(0, n).Select(static i => $"    func r{i}(self: ref/Self, key: ref/i32) -> ref/i32 during self\n")];
            var contracts = chain ? string.Concat(Enumerable.Range(0, n).Select(i => $"contract C{i}{(i + 1 < n ? $": C{i + 1}" : string.Empty)}\n" + requirements[i]))
                : "contract C0\n" + string.Concat(requirements);
            var c = Bind(contracts + "struct Tab\n    Self is C0\n    public var a: i32\n    public init(a: i32) => self.a = a\n" +
                string.Concat(Enumerable.Range(0, n).Select(static i => $"    public func r{i}(self: ref/Self, key: ref/i32) -> ref/i32 during self => self.a@ref\n")) +
                "func look<M>(m: ref/M during s, k: ref/i32 during s) -> ref/i32 during s\n    M is C0\n    return m.r0(k)\n" +
                "func g() -> i32\n    var t = Tab.init(1)\n    var key: i32 = 3\n    let r = look(t@ref, key@ref)\n    return r@follow\n");
            c.Types.ResetRetentions();
            var before = c.Binding.RetentionWork;
            var retention = Retentions(c, "look").Single().Retention;
            var work = c.Binding.RetentionWork - before;
            Assert.False(retention.IsLimit, $"{n} {chain}");
            Assert.True(work > n && work <= (2 * n) + 1, $"{n} {chain}: {work} computations");
        }

        foreach (var n in new[] { 1, 8, 32, 40 })
        {
            Check(n, chain: false);
        }

        Check(40, chain: true);
    }

    // SPEC 15.6.4 (design-t section 2: a record is a Limit only past HandedBound's recurrence; PLAN G2301): a requirement handed at a known
    // Self past Binding's storage bound (g's `U.tag()` at Wrap^80<i32>, R7-T1's req80) keys its record by that Self and reads no storage of
    // it, so g's record is no Limit (TyCtxt.HandedInstances reads the Self by the substitution alone; fail-before on a8e9a16e5: "limit").
    [Fact]
    public void ARequirementHandedAtASelfPastTheStorageBoundIsNoLimit()
        => Assert.Equal([string.Empty], Calls(Bind(InstanceCollectorTest.DeepSource("req80")), "g"));

    // SPEC 8.3.2 ("Contract refinement"), 8.4.3, 15.6.4 (PLAN G2883): `Self.Elem is Kn` in Src hands `get` of Kn's parent Mark with E the
    // argument at `Self.Elem`, so at S, whose Elem is KK, `elem`'s record reads E at KK. Src's own Self in that argument is not mapped to
    // `get`'s Self again (fail-before on ea3d85eb7: KK.Elem, whose storage is Rejected, a fault).
    [Theory]
    [InlineData("i32", "result {0 Content}")] // No Self: no fault before this unit.
    [InlineData("Self", "result {0 Content}")]
    [InlineData("Option<Self>", "result {0 Content}")]
    [InlineData("ref/i32 during static", "result {0 Content}")] // No Self: no fault before this unit.
    [InlineData("ref/Self during static", "result {0 Chain}")] // KK stands behind a borrow in get's result, a read further than by value. Covers Content; the same Loans for this S.
    public void AHandedRequirementReadsItsReferenceAtItsSubject(string argument, string expected)
    {
        var c = Bind($"contract Mark<E>\n    func get(self: ref/Self) -> (Option<E>, ref/i32 during static)\ncontract Kn : Mark<{argument}>\n    func tag(self: ref/Self) -> i32\n" +
            "struct KK {a}\n    Self is Kn\n    public let v: ref/i32 during static\n    public let w: ref/i32 during a\n" +
            "    public init(v: ref/i32 during static, w: ref/i32 during a)\n        self.v = v\n        self.w = w\n" +
            $"    public func tag(self: ref/Self) -> i32 => 1\n    public func get(self: ref/Self) -> (Option<{argument}>, ref/i32 during static) => (.None, self.v)\n" +
            "contract Src\n    associate Elem is Kn\n    func elem(self: ref/Self) -> Self.Elem\n" +
            "struct S {a}\n    Self is Src\n    associate Elem is KK during a\n    public let v: ref/i32 during static\n    public let w: ref/i32 during a\n" +
            "    public init(v: ref/i32 during static, w: ref/i32 during a)\n        self.v = v\n        self.w = w\n" +
            "    public func elem(self: ref/Self) -> KK during a => KK.init(self.v, self.w)\n" +
            "func pass<M>(m: ref/M) -> ref/i32 during static\n    M is Src\n    let e = m.elem()\n    return e.get().1\n" +
            "func k(n0: ref/i32 during static) -> i32\n    let s: S during static = S.init(n0, n0)\n    let r = pass(s@ref)\n    return r@follow\n");
        Assert.Equal([expected], Calls(c, "pass"));
    }

    // The same where the handed requirement stores (PLAN G2883): `X is Kw<T>` hands `put` of Kw's grandparent Sink with E read at T, so bag may
    // keep what t borrows, and the Loan of c lives while bag is read after the write; nothing is left where bag is read before it. `M is Src`
    // hands `get` of Kn's grandparent beside it, E at Self (fail-before on ea3d85eb7: CheckFaulted_Kd, both rows).
    [Theory]
    [InlineData("    c@follow = [1, 2, 3, 4]\n    return bag.v@follow + r@follow\n", "ComparisonLoanConflict_Kd c@follow = [1, 2, 3, 4]")]
    [InlineData("    let n = bag.v@follow + r@follow\n    c@follow = [1, 2, 3, 4]\n    return n\n", "")]
    public void AHandedAncestorsRequirementStoresAtItsOwnReference(string use, string records)
        => Assert.Equal(records, MirBorrowsTest.Records(
            "contract Mark<E>\n    func get(self: ref/Self) -> (Option<E>, ref/i32 during static)\ncontract Km : Mark<Self>\ncontract Kn : Km\n    func tag(self: ref/Self) -> i32\n" +
            "struct KK {a}\n    Self is Kn\n    public let v: ref/i32 during a\n    public let z: ref/i32 during static\n" +
            "    public init(v: ref/i32 during a, z: ref/i32 during static)\n        self.v = v\n        self.z = z\n" +
            "    public func tag(self: ref/Self) -> i32 => 1\n    public func get(self: ref/Self) -> (Option<KK during a>, ref/i32 during static) => (.None, self.z)\n" +
            "contract Src\n    associate Elem is Kn\n    func elem(self: ref/Self) -> Self.Elem\n" +
            "struct S {a}\n    Self is Src\n    associate Elem is KK during a\n    public let v: ref/i32 during a\n    public let z: ref/i32 during static\n" +
            "    public init(v: ref/i32 during a, z: ref/i32 during static)\n        self.v = v\n        self.z = z\n" +
            "    public func elem(self: ref/Self) -> KK during a => KK.init(self.v, self.z)\n" +
            "contract Sink<E>\n    func put(self: uniq/Self, e: E) -> i32\ncontract Kv<E> : Sink<E>\ncontract Kw<E> : Kv<E>\n" +
            "struct Bag {b}\n    Self is Kw<ref/i32 during b>\n    public var v: ref/i32 during b\n    public init(v: ref/i32 during b) => self.v = v\n" +
            "    public func put(self: uniq/Self, e: ref/i32 during b) -> i32\n        self.v = e\n        return 0\n" +
            "func pass<M, X, T>(m: ref/M, x: uniq/X, t: T) -> ref/i32 during static\n    M is Src\n    X is Kw<T>\n    let e = m.elem()\n    _ = x.put(t@move)\n    return e.get().1\n" +
            "func k0(c: uniq/Array<i32> during q, d: ref/i32 during q, five: ref/i32 during static) -> i32\n    let s: S during static = S.init(five, five)\n" +
            "    var bag: Bag during q = Bag.init(d)\n    let r = pass(s@ref, bag@uniq, c@follow[0]@ref)\n" + use + "public func main() => ()\n"));

    // SPEC 15.6.4, O-840 (A) (design-t section 2, "of a Function value by its own Type"; PLAN G2301): a Callable bound's record, where
    // its instance is a concrete Function Type, is that Type's erased record (its stated result, its per-call Origins with its Binder), not
    // the bound's signature's: F := (Option<ref/i32>, Option<ref/i32>) -> Option<ref/i32 during static> keeps nothing, where the bound's
    // (A, B) -> B over abstract A and B keeps every input wherever it may (BU-66). F still abstract, the record is the bound's, its receiver at
    // input 0 (twins for T2d: ret-hold/t2bfix/p/t2bf-st-*): `ref/F`, since SPEC 8.10's `Callable<S>` means `Callable<ref, S>` and a Shared
    // call only reads it (7.7), so input 0 is Content and no store (design-t 13.2), as the direct `ref/F` rows of
    // ABoundedCallWritesWhatItsReceiverHoldsIntoItsArgument and CallableBoundsRelateTheirFixedOrigins read it (15.6.4).
    [Fact]
    public void AHandedFunctionValueIsRecordedByItsOwnType()
    {
        var c = Bind("func run<A, B, F>(f: F, x: A, s: B) -> B\n    F is Callable<(A, B) -> B>\n    return f(x@move, s@move)\n" +
            "func none(x: Option<ref/i32 during a>, s: Option<ref/i32 during b>) -> Option<ref/i32 during static> => .None\nfunc g() -> i32\n" +
            "    var m: i32 = 1\n    let f: (Option<ref/i32>, Option<ref/i32>) -> Option<ref/i32 during static> = none\n    let r = run(f@move, .Some(m@ref), .None)\n" +
            "    return 0\n");
        var run = Function(c, "run");
        var symbol = run.SymbolOf()!;
        BoundType[] declared = [.. Enumerable.Range(0, Slots(c.Types, symbol)).Select(i => c.Types.Signature(symbol, null, i, out _)!), c.Types.Signature(symbol, null, -1, out _)!];
        var handed = new List<Binding.HandedCallable>();
        Assert.True(c.Binding.HandedSignatures(run, declared, handed, [], []));
        var bound = handed.Single(static x => x.Instance is { Kind: BoundTypeKind.Parameter });
        var value = c.Types.SubstOf(Retentions(c, "run").Single().Call)!.Types.ToArray().Single(static x => x is { Kind: BoundTypeKind.Function })!;
        var view = new Binding.RetentionView(c.Binding.EffectPremises(symbol), []);
        var own = c.Types.RecordOf(bound with { Instance = value }, symbol, view).Record!;
        var abstractF = c.Types.RecordOf(bound, symbol, view).Record!;
        var every = "reached {0 Content, 1 Value, 2 Value}";
        Assert.Equal(string.Empty, Show(own));
        Assert.Equal($"result {{0 Content, 1 Value, 2 Value}}, store 1: own {{}}, {every}, store 2: own {{}}, {every}", Show(abstractF));
    }

    // SPEC 8.2.3, 8.15.1, 15.6.4 route 2 (PLAN G2606; class 1): what a call hands its callee is written in the caller's terms, so a clause of
    // the callee, which speaks of the callee's own T, says nothing of it. bad's `T.Item` may hold an exclusive reference, whatever h's
    // `T.Item is i32` or `T is B` says of S<B> (the Item's Types are formed in no premise of h either, PLAN G2602), so `set` may write v
    // behind x and x keeps the Loan of b; nothing is kept where b is written first.
    // Fail-before on 5c6d58142: the handed Item's record was read under h's premises and the first row accepted (native 91 for 7).
    // The last row of each is the whole valid program, with a T whose Item holds one.
    [Theory]
    [InlineData("T.Item is i32", "", "        b@follow = 5\n", "", "ComparisonLoanConflict_Kd b@follow = 5")]
    [InlineData("T.Item is i32", "        b@follow = 5\n", "", "", "")]
    [InlineData("T.Item is i32", "        b@follow = 5\n", "", HandedItemCaller, "")]
    [InlineData("T is B", "", "        b@follow = 5\n", "", "ComparisonLoanConflict_Kd b@follow = 5")]
    [InlineData("T is B", "        b@follow = 5\n", "", "", "")]
    [InlineData("T is B", "        b@follow = 5\n", "", HandedItemCaller, "")]
    public void AHandedItemIsReadInItsCallersScope(string clause, string before, string after, string caller, string records)
        => Assert.Equal(records, MirBorrowsTest.Records(HandedItem(clause, before, after) + caller + "public func main() => ()\n"));

    // SPEC 15.6.4 ("its public contract with its Type arguments, Origins and other bindings applied"), 8.2.3 (PLAN G2618; class 1,
    // native): what a generic Type's premises hand a member function's body is declared over the Type's X and E, the instance being its
    // substitution, for a call by name as for an Item value of it: `put` may store v behind x, or return it, and the Loan of b lives on where
    // b is written after the call; nothing is kept where b is written first. Each shape reads the function on another path.
    [Theory]
    [InlineData(PutHolder + HeldBad, "    Hk<T, U>.call(x@move, mk(b@follow@ref))\n", "")] // in place
    [InlineData(PutHolder + HeldBad + "    let f = Hk<T, U>.call\n", "    f(x@move, mk(b@follow@ref))\n", "")] // a local
    [InlineData(PutHolder + HeldBad + "    let t = (Hk<T, U>.call, 1)\n", "    (t.0)(x@move, mk(b@follow@ref))\n", "")] // in a Tuple
    [InlineData("enum Bx<F>\n    full(F)\n    none\n" + PutHolder + HeldBad + "    let o = Bx.full(Hk<T, U>.call)\n", "    match o@move\n        .full(let f) => f(x@move, mk(b@follow@ref))\n        .none => ()\n", "")] // in a Case
    [InlineData(PutHolder + HeldBad + "    let a = [Hk<T, U>.call]\n", "    (a[0])(x@move, mk(b@follow@ref))\n", "")] // in an Array
    [InlineData(PutHolder + "func give<F>(f: F) -> F => f@move\n" + HeldBad + "    let g = give(Hk<T, U>.call)\n", "    g(x@move, mk(b@follow@ref))\n", "")] // passed and returned
    [InlineData(PutHolder + HandOn + HeldBad, "    go(Hk<T, U>.call, x@move, mk(b@follow@ref))\n", "")] // handed on under a Callable bound
    [InlineData(PutHolder + "contract Run<A, B>\n    func run(self: ref/Self, a: A, v: B)\nstruct Rn<F, A, B>\n    F is Callable<(A, B) -> ()>\n    Self is Run<A, B>\n    let f: F\n    public init(f: F) => self.f = f@move\n    public func run(self: ref/Self, a: A, v: B) => (self.f)(a@move, v@move)\n" + HeldBad + "    let r = Rn.init(Hk<T, U>.call)\n", "    r.run(x@move, mk(b@follow@ref))\n", "")] // held by a second struct
    [InlineData("contract Put<E>\n    func put(self: Self, v: E)\nstruct Ou<X>\n    public init() => ()\n    public struct Hk<E>\n        X is Put<E>\n        public init() => ()\n        public func call(x: X, v: E) -> () => x@move.put(v@move)\nfunc bad<T, U>(x: T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n    T is Put<U>\n", "    Ou<T>.Hk<U>.call(x@move, mk(b@follow@ref))\n", "")] // a nested generic struct
    [InlineData(KeepHolder + "    public func call(x: uniq/X, v: E) -> () => x.put(v@move)\nfunc bad<T, U>(x: uniq/T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n    T is Keep<U>\n", "    Hk<T, U>.call(x, mk(b@follow@ref))\n", "    _ = x\n")] // uniq/X, a parameter
    [InlineData(KeepHolder + "    public func call(x: uniq/X, v: E) -> () => x.put(v@move)\nfunc bad<T, U>(x: T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n    T is Keep<U>\n    var y = x@move\n", "    Hk<T, U>.call(y@uniq, mk(b@follow@ref))\n", "    _ = y@move\n")] // uniq/X, a local
    [InlineData(GetHolder + "func bad<T, U, V>(x: ref/T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U, use: (V) -> ())\n    T is Get<U, V>\n", "    let r = Hk<T, U, V>.call(x, mk(b@follow@ref))\n", "    use(r@move)\n")] // the result
    [InlineData(GetHolder + "func bad<T, U, V>(x: ref/T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U, use: (V) -> ())\n    U is Copy\n    T is Get<U, V>\n", "    let r = Hk<T, U, V>.call(x, mk(b@follow@ref))\n", "    use(r@move)\n")] // the result, v a Copy value
    [InlineData("contract Put<E>\n    func put(self: Self, v: E)\ncontract Has<E>\n    associate Sub is Put<E>\nstruct Hk<X, E>\n    X is Has<E>\n    public init() => ()\n    public func call(x: X.Sub, v: E) -> () => x@move.put(v@move)\nfunc bad<T, U>(x: T.Sub, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n    T is Has<U>\n", "    Hk<T, U>.call(x@move, mk(b@follow@ref))\n", "")] // X.Sub
    [InlineData("struct Hk<X, E, F>\n    F is Callable<(X, E) -> ()>\n    public init() => ()\n    public func call(f: F, x: X, v: E) -> () => f(x@move, v@move)\nfunc bad<T, U, G>(g: G, x: T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n    G is Callable<(T, U) -> ()>\n", "    Hk<T, U, G>.call(g@move, x@move, mk(b@follow@ref))\n", "")] // a handed F
    [InlineData("contract Put<E>\n    func put(self: uniq/Self, v: E)\nstruct Hk<X, E>\n    E is Put<X>\n    public init() => ()\n    public func call(x: X, v: uniq/E) -> () => v.put(x@move)\nfunc bad<T, U>(x: uniq/T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n    T is Put<U>\n", "    Hk<U, T>.call(mk(b@follow@ref), x)\n", "    _ = x\n")] // the slots swapped
    [InlineData(PutHolder + "struct S<T>\n    public init() => ()\n    public func h<V, E, F>(self: ref/Self, x: V, v: E, set: F)\n        F is Callable<(V, E) -> ()>\n        set(x@move, v@move)\n    public func bad<U>(self: ref/Self, x: T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n        T is Put<U>\n        let s = S<i32>.init()\n        let f = Hk<T, U>.call\n", "        s.h(x@move, mk(b@follow@ref), f)\n", "")] // handed to a member of another instance
    [InlineData(PutHolder + "struct S<T>\n    public init() => ()\n    public func h<V, E, F>(self: ref/Self, x: V, v: E, set: F)\n        T is Copy\n        F is Callable<(V, E) -> ()>\n        set(x@move, v@move)\n    public func bad<U>(self: ref/Self, x: T, b: uniq/i32 during c, mk: (ref/i32 during c) -> U)\n        T is Put<U>\n        let s = S<i32>.init()\n        let f = Hk<T, U>.call\n", "        s.h(x@move, mk(b@follow@ref), f)\n", "")] // the same, the callee's clause `T is Copy`
    [InlineData(PutHolder + "func bad<T>(x: T, b: uniq/i32 during c)\n    T is Put<ref/i32 during c>\n", "    Hk<T, ref/i32 during c>.call(x@move, b@follow@ref)\n", "")] // a borrow at E, natively 921899504 for 7
    [InlineData(PutHolder + HandOn + "func bad<T>(x: T, b: uniq/i32 during c)\n    T is Put<ref/i32 during c>\n", "    go(Hk<T, ref/i32 during c>.call, x@move, b@follow@ref)\n", "")] // the same, handed on
    [InlineData(PairHolder, "        Sp<uniq/T during d, U>.call(x, mk(b@follow@ref))\n", "        _ = x\n")] // a pair slot, in another instance's member
    [InlineData(PairFieldHolder, "        Sp<uniq/T during d, U>.call(x, mk(b@follow@ref))\n", "        _ = x\n")] // the same, a pair slot in a Type argument
    [InlineData("contract Get<E, Q>\n    func get(self: ref/Self, v: E) -> Q\nstruct Hk<X, E, Q, Z>\n    X is Get<E, Q>\n    public init() => ()\n    public func call(f: (Q) -> Z, x: ref/X, v: E) -> Z => f(x.get(v@move))\nfunc bad<T, V, S>(b: uniq/i32 during c, f: (V) -> S, x: ref/T, use: (S) -> ())\n    T is Get<ref/i32 during c, V>\n", "    let r = Hk<T, ref/i32 during c, V, S>.call(f@move, x, b@follow@ref)\n", "    use(r@move)\n")] // a Function parameter over what `get` gives: its result, natively 1429082608 for 7
    [InlineData("contract Get<E, Q>\n    func get(self: ref/Self, v: E) -> Q\nstruct Hk<X, E, Q, Z>\n    X is Get<E, Q>\n    public init() => ()\n    public func call(f: (uniq/Z, Q) -> (), x: ref/X, o: uniq/Z, v: E) -> () => f(o, x.get(v@move))\nfunc bad<T, V, S>(b: uniq/i32 during c, f: (uniq/S, V) -> (), x: ref/T, o: uniq/S)\n    T is Get<ref/i32 during c, V>\n", "    Hk<T, ref/i32 during c, V, S>.call(f@move, x, o, b@follow@ref)\n", "    _ = o\n")] // the same, what it writes
    public void AMemberFunctionKeepsWhatItsHoldersPremisesHandIt(string head, string call, string use)
    {
        var write = call[..^call.TrimStart(' ').Length] + "b@follow = 5\n";
        Assert.Equal("ComparisonLoanConflict_Kd b@follow = 5", MirBorrowsTest.Records(head + call + write + use + "public func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records(head + write + call + use + "public func main() => ()\n"));
    }

    // SPEC 15.6.4, 8.2.3 (PLAN G2618): an Item value of the member function has the member function's own record.
    [Theory]
    [InlineData("contract Do<E>\n    func go(self: Self, v: E)\n", "x: X, v: E", "x@move.go(v@move)", "x: T, v: U", "x@move, v@move", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")]
    [InlineData("contract Do<E>\n    func go(self: uniq/Self, v: E)\n", "x: uniq/X, v: E", "x.go(v@move)", "x: uniq/T, v: U", "x, v@move", "store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Value}, store 1: own {}, reached {0 Content, 1 Value}")]
    [InlineData("contract Do<E>\n    func go(self: ref/Self, v: E) -> E\n", "x: uniq/X, v: E, o: uniq/E", "o@follow = x.go(v@move)", "x: uniq/T, v: U, o: uniq/U", "x, v@move, o", "store 0: own {0 Content}, reached {}, store 1: own {}, reached {0 Content, 1 Value, 2 Content}, store 2: own {0 Content, 1 Value, 2 Content}, reached {0 Content, 1 Value, 2 Content}")]
    public void AMemberFunctionsItemHasItsRecord(string contract, string parameters, string body, string given, string arguments, string expected)
    {
        var c = Bind($"{contract}struct Hk<X, E>\n    X is Do<E>\n    public init() => ()\n    public func f({parameters}) -> () => {body}\nfunc named<T, U>({given})\n    T is Do<U>\n    Hk<T, U>.f({arguments})\n" +
            $"func held<T, U>({given})\n    T is Do<U>\n    let g = Hk<T, U>.f\n    g({arguments})\n");
        Assert.Equal(expected, Show(Assert.Single(Retentions(c, "f")).Retention));
        Assert.Equal([expected], ValueCalls(c));
    }

    // SPEC 15.6.4 ("where the result of such a callable, or a part of it, may be an exclusive borrow formed within an input's storage,
    // that storage keeps whatever the body or a handed callable may write there", O-838 (A)), 15.3.5 (PLAN G2304; T3, design 3.1, 3.2):
    // a slot-like erased `at` handed at `uniq/S` lends s's storage through its result's `uniq` layer, so rc's store 2 keeps v (1 Value)
    // that the body may write there; at `ref/S` the record's input has no writable atom, so it lends nothing.
    [Theory]
    [InlineData("uniq", "store 2: own {1 Value, 2 Value}")]
    [InlineData("ref", "store 2: own {2 Content}")]
    public void ALentLayersReferentIsTheLendingInputsStorage(string layer, string expected)
        => Assert.Contains(expected, Declared(Bind($"func rc<S>(at: ({layer}/S during u) -> uniq/(ref/i32 during a) during u, v: ref/i32 during a, s: uniq/S during u) -> ()\n    origin a outlives u\n    return\n"), "rc"), StringComparison.Ordinal);

    // SPEC 15.6.4 ("These rules compose through any number of such calls"; G2401 design section 3, s-chain and s-caps): Rule E adds no
    // record, walk or round. s-chain-n hands f on through n generic callees (k -> g -> h1 ... hn -> put), each its `uniq/F`; s-caps-n hands
    // on twice (k -> g -> put) one Closure of n `uniq` captures, each writing its own slot. Both are valid (V: nothing is written after),
    // and what rule R does for all the calls written there grows with n at most linearly (n = 8, 16, 32 and 64): the walks for the callables that
    // each contract hands on (HandedWork), and the nodes and relations of the contracts' graphs. A re-walk would grow them with the square of the
    // chain or of the captures. The handed calls composed (MirContracts.Work) stay the same few: only k hands on a callable that it knows. A5's
    // own work over the chain is linear too; over the captures it is not, and is not asserted (PLAN G3203: 2960, 5276, 12020 and 33963).
    [Fact]
    public void AReceiversWritesComposeInLinearWork()
    {
        const string Head = "struct Ca {at}\n    public var v: ref/i32 during at\n    public init(v: ref/i32 during at) => self.v = v\n";
        const string Bound = "    origin j.at == w\n    F is Callable<uniq, (Ca{j}) -> ()>\n";
        int[] sizes = [8, 16, 32, 64];
        foreach (var caps in new[] { false, true })
        {
            var (composed, walked, formed, judged) = (new long[sizes.Length], new long[sizes.Length], new long[sizes.Length], new long[sizes.Length]);
            for (var s = 0; s < sizes.Length; s++)
            {
                var n = sizes[s];
                var source = Head + "func put<F>(f: uniq/F, c: Ca during w) -> ()\n" + Bound + "    f@follow(c@move)\n" + (caps
                    ? "func g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n" + Bound + "    put(f, Ca.init(y@follow[0]@ref))\n" +
                        $"func k(y: uniq/Array<i32> during w, {string.Join(", ", Enumerable.Range(0, n).Select(static i => $"s{i}: uniq/(ref/i32 during w)"))}) -> ()\n" +
                        $"    var f = func [{string.Join(", ", Enumerable.Range(0, n).Select(static i => $"s{i}@move"))}] (x: Ca during w)\n" +
                        string.Concat(Enumerable.Range(0, n).Select(static i => $"        s{i}@follow = x.v\n")) + "    g(y, f@uniq)\n"
                    : string.Concat(Enumerable.Range(1, n).Select(i => $"func h{i}<F>(f: uniq/F, c: Ca during w) -> ()\n" + Bound + $"    {(i < n ? $"h{i + 1}" : "put")}(f, c@move)\n")) +
                        "func g<F>(y: uniq/Array<i32> during w, f: uniq/F) -> ()\n" + Bound + "    h1(f, Ca.init(y@follow[0]@ref))\n" +
                        "func k(y: uniq/Array<i32> during w, s: uniq/(ref/i32 during w)) -> ()\n    var f = func [s@move] (x: Ca during w) => s@follow = x.v\n    g(y, f@uniq)\n") +
                    "public func main() => ()\n";
                var c = MirBuildTest.Compile(source);
                var program = c.BuildMir();
                Assert.Empty(program.Findings);
                var stage = new MirContracts(c.Types);
                foreach (var body in program.Bodies.ToArray().Where(static x => x.Key is { Kind: MirBodyKind.Fn, Decl: not null }))
                {
                    foreach (var call in KotoTree.Walk(body.Key.Decl!.Declaration).OfType<InvocationKoto>().Select(static x => x.CallOf()).OfType<CallPlan>())
                    {
                        var flow = c.Types.Premises(call.Target, c.Types.SubstOf(call), body.Key.Decl, []);
                        Assert.Equal(FlowState.Whole, stage.Flow(program, flow).State);
                        formed[s] += flow.Origins.Length + flow.Rows.ToArray().Sum(static x => (long)BitOperations.PopCount(x));
                    }
                }

                (composed[s], walked[s], judged[s]) = (stage.Work, c.Types.HandedWork, MirBorrowsTest.Measured(source).Work);
            }

            Assert.True(composed[0] > 0 && composed.All(x => x == composed[0]), $"{Shape()}: composed {string.Join(", ", composed)}");
            Assert.All(caps ? [walked, formed] : new[] { walked, formed, judged }, work =>
                Assert.True(work[0] < work[1] && MirBorrowsTest.Grows(work[..3], 2) && MirBorrowsTest.Grows(work[1..], 2), $"{Shape()}: work {string.Join(", ", work)}"));

            string Shape() => caps ? "s-caps" : "s-chain";
        }
    }

    // SPEC 15.6.4 ("of a part it holds by value", "a payload's holder being that of the handle it is reached through", "or a borrow formed
    // through it"), 15.6 Holders (a value read from a part carries every Loan its holder carries), 15.6.2 (a payload step is an own step;
    // PLAN G2082, class 1): a part of an rc or arc handle's payload is held by value for retention, on the handed route (rcp, arc, rr an rc of
    // rc, fld an rc Field, gt a generic S bound to an rc Type), the stored (rcs, rco an Option in the payload), the returned (rcr) and a
    // concrete signature's (rcc), and a shared borrow formed through a borrowed rc payload is formed through its holder (rcb). So h keeps the
    // call's Loan on y (hd) and the write conflicts while h is used; written after h's last use it is valid. Fail-before on 88c14a6dd: each
    // conflict was accepted (rcp and rcc print 3 natively).
    [Theory]
    [InlineData("rcp", "func f<S, T0>(slot: uniq/T0, y: rc/Bx<S>, set: (uniq/T0, S) -> ())\n    S is Copy\n    set(slot, y.v)\n", "    var h = x@ref\n    f(h@uniq, Bx.init(y@ref)@rc, store)\n", "y = 3")]
    [InlineData("arc", "func f<S, T0>(slot: uniq/T0, y: arc/Bx<S>, set: (uniq/T0, S) -> ())\n    S is Copy\n    set(slot, y.v)\n", "    var h = x@ref\n    f(h@uniq, Bx.init(y@ref)@arc, store)\n", "y = 3")]
    [InlineData("rr", "func f<S, T0>(slot: uniq/T0, y: rc/Bx<rc/Bx<S>>, set: (uniq/T0, S) -> ())\n    S is Copy\n    set(slot, y.v.v)\n", "    var h = x@ref\n    f(h@uniq, Bx.init(Bx.init(y@ref)@rc)@rc, store)\n", "y = 3")]
    [InlineData("fld", "func f<S, T0>(slot: uniq/T0, y: Hd<S>, set: (uniq/T0, S) -> ())\n    S is Copy\n    set(slot, y.b.v)\n", "    var h = x@ref\n    f(h@uniq, Hd.init(Bx.init(y@ref)@rc), store)\n", "y = 3")]
    [InlineData("gt", "func set2(h: uniq/(ref/i32 during o), v: rc/Bx<ref/i32 during o>) => h@follow = v.v\nfunc f<S, T0>(slot: uniq/T0, y: S, set: (uniq/T0, S) -> ())\n    set(slot, y@move)\n", "    var h = x@ref\n    f(h@uniq, Bx.init(y@ref)@rc, set2)\n", "y = 3")]
    [InlineData("rcs", "func f<S>(slot: uniq/S, y: rc/Bx<S>)\n    S is Copy\n    slot@follow = y.v\n", "    var h = x@ref\n    f(h@uniq, Bx.init(y@ref)@rc)\n", "y = 3")]
    [InlineData("rco", "func f<S>(slot: uniq/S, y: rc/Bx<Option<S>>)\n    S is Copy\n    match y.v\n        .Some(let e) => slot@follow = e@follow\n        .None => ()\n", "    var h = x@ref\n    let o: Option<ref/i32> = .Some(y@ref)\n    f(h@uniq, Bx.init(o@move)@rc)\n", "y = 3")]
    [InlineData("rcr", "func f<S>(y: rc/Bx<S>) -> S\n    S is Copy\n    return y.v\n", "    let h = f(Bx.init(y@ref)@rc)\n", "y = 3")]
    [InlineData("rcc", "func f(slot: uniq/(ref/i32 during o), y: rc/Bx<ref/i32 during o>) => slot@follow = y.v\n", "    var h = x@ref\n    f(h@uniq, Bx.init(y@ref)@rc)\n", "y = 3")]
    [InlineData("rcb", "func f(slot: uniq/(ref/i32 during a), y: ref/(rc/Bx<i32>) during a) => slot@follow = y@follow.v@ref\n", "    var hd = Bx.init(2)@rc\n    var h = x@ref\n    f(h@uniq, hd@ref)\n", "hd = Bx.init(3)@rc")]
    public void AnRcOrArcPayloadPartIsHeldForRetention(string name, string function, string call, string write)
    {
        _ = name;
        string Records(string before, string after) => MirBorrowsTest.Records(
            RcForms + function + $"func g()\n    var x = 1\n    var y = 2\n{call}{before}    let k = h@follow\n{after}public func main() => ()\n");
        Assert.Equal(($"ComparisonLoanConflict_Kd {write}", string.Empty), (Records($"    {write}\n", string.Empty), Records(string.Empty, $"    {write}\n")));
    }

    // SPEC 15.6.2, 15.6.4 (PLAN G2082): what an rc payload part held by value keeps is the Loans it can carry. A read of y while h keeps a
    // shared Loan on it is valid (rd); an i32 Copied into the payload carries none (rci concrete, rcg generic); a uniq/i32 is no borrow
    // formed through the shared y, and a read through y carries hd's own Loans, not y's (rcx). Each was valid before G2082 too.
    // Rule R (SPEC 15.6.4; DECISIONS Q34): rcx's y stands at a, the Origin of what slot stores, so s has hd's Loan and `hd = ..` conflicts, whatever
    // a `uniq/i32` can hold.
    [Theory]
    [InlineData("rd", "func f<S>(y: rc/Bx<S>) -> S\n    S is Copy\n    return y.v\nfunc g()\n    var y = 2\n    let h = f(Bx.init(y@ref)@rc)\n    let z = y\n    let k = h@follow\n", "")]
    [InlineData("rci", "func f(slot: uniq/i32, y: rc/Bx<i32>) => slot@follow = y.v\nfunc g()\n    var x = 1\n    var y = 2\n    f(x@uniq, Bx.init(y)@rc)\n    y = 3\n    let k = x\n", "")]
    [InlineData("rcg", "func f<S>(slot: uniq/S, y: rc/Bx<S>)\n    S is Copy\n    slot@follow = y.v\nfunc g()\n    var x = 1\n    var y = 2\n    f(x@uniq, Bx.init(y)@rc)\n    y = 3\n    let k = x\n", "")]
    [InlineData("rcx", "func f(slot: uniq/(uniq/i32 during a), y: ref/(rc/Bx<i32>) during a, z: uniq/i32 during a) => slot@follow = z@move\nfunc g()\n    var w = 1\n    var x = 5\n    var hd = Bx.init(2)@rc\n    var s = x@uniq\n    f(s@uniq, hd@ref, w@uniq)\n    hd = Bx.init(3)@rc\n    s@follow = 4\n", "ComparisonLoanConflict_Kd hd = Bx.init(3)@rc")]
    public void AnRcPayloadPartKeepsOnlyTheLoansItCanCarry(string name, string program, string records)
    {
        _ = name;
        Assert.Equal(records, MirBorrowsTest.Records(RcForms + program + "public func main() => ()\n"));
    }

    // SPEC 8.2.3, 15.6.4 (PLAN G986): a call's record reads its instance in the scope of the definition whose abstract Types it names:
    // the calling definition's where the Subst brings them (a requirement call under h's `X is Y` keeps y as its spelled twin's does,
    // `put`'s own `A is B` proven at the call), else the callee's own, where a concrete instance names none and reads alike under either
    // declaration. Neither moves with G986: they pin the two branches of TyCtxt.Retains' choice.
    [Theory]
    [InlineData("contract Put\n    func put<A, B>(self: uniq/Self, slot: uniq/A, y: B)\n        A is B\nfunc h<T, X, Y>(t: uniq/T, slot: uniq/X, y: Y) -> ()\n    T is Put\n    X is Y\n    t.put(slot, y@move)", "contract Put\n    func put<A, B>(self: uniq/Self, slot: uniq/A, y: B)\n        A is B\nfunc h<T, X>(t: uniq/T, slot: uniq/X, y: X) -> ()\n    T is Put\n    t.put(slot, y@move)", "2 Value")]
    [InlineData("func put<T, V>(slot: uniq/T, y: V) -> ()\n    T is V\n    return\nfunc g(x: uniq/u64, v: u64)\n    put(x, v)", "func put<T>(slot: uniq/T, y: T) -> ()\n    return\nfunc g(x: uniq/u64, v: u64)\n    put(x, v)", "1 Value")]
    public void ACallReadsItsInstanceInTheScopeOfTheDefinitionWhoseTypesItNames(string premised, string spelled, string kept)
    {
        var record = string.Join(" | ", Calls(Bind(premised + "\n"), "put"));
        Assert.Equal((string.Join(" | ", Calls(Bind(spelled + "\n"), "put")), true), (record, record.Contains(kept, StringComparison.Ordinal)));
    }

    // SPEC 15.6.4's abstract-storage sentence (the owner's O-360 (a); PLAN G935, the design review's open point 2; class 1 for a binding
    // such as Wn): inside the binding of the callee's kept T the rows are the callee's terms', whatever Type the call binds T to. f's
    // declared record keeps `p` in dst's own storage by `make`'s result (and past T's hidden references by `setQ`, where the contract
    // hands it); the call with T = W gets the same rows for W a struct whose Field's Type no handed signature names (`k`), one of the
    // parameters' Types (`p`, `q`) and a `u64` (`n`), as the call with a caller's own X does. The declared record's `0 Content` is dst's
    // own content at T's carrier, which a binding naming no Origin has no row for. Fail-before on prototype 16: `own {}, reached
    // {1 Value}` for `k`, `own {1 Value}, reached {1 Value}` for `p, q`, and no row at all for `n` (fcd6a5381 too: the invalid
    // mkConcWnBad was accepted with an empty record). Since raw-c B1a (SPEC 15's S2-h2) the holder that a raw Field of W addresses
    // past a layer stating no Origin has no row (before, rule A's `0 Chain, 1 Value Chain`, untied), and dst's own storage keeps the
    // declared rows only (`own {1 Value}`). A call reads the callee's instantiated signature (design-t 13.6 F4; O-840 (A)), so at a W of
    // `u64` only (`n`) the call retains no Origin (15.6.4) and has no record.
    [Theory]
    [InlineData("", "    public var k: raw/(raw/(raw/u8))\n    public init() => self.k = null\n", "reached {}", "store 0: own {1 Value}, reached {}")]
    [InlineData("", "    public var p: raw/(raw/u8)\n    public var q: raw/u8\n    public init()\n        self.p = null\n        self.q = null\n", "reached {}", "store 0: own {1 Value}, reached {}")]
    [InlineData("", "    public var n: u64\n    public init() => self.n = 0\n", "reached {}", "")]
    [InlineData("    func setQ(self: uniq/Self, q: raw/u8)\n", "    public var n: u64\n    public init() => self.n = 0\n    public func setQ(self: uniq/Self, q: raw/u8) => ()\n", "reached {0 Content, 1 Value}", "")]
    public void EveryBindingOfTheKeptTypeGetsTheDeclaredRows(string requirement, string members, string declared, string bound)
    {
        var c = Bind("contract MakeK\n    func make(p: raw/(raw/u8), q: raw/u8) -> Self\n" + requirement + "struct W\n    Self is MakeK\n" + members +
            "    public func make(p: raw/(raw/u8), q: raw/u8) -> Self => W.init()\n" +
            "func f<T>(dst: uniq/T, p: raw/u8)\n    T is MakeK\n    return\n" +
            "func g(q: raw/u8)\n    var x = W.init()\n    f(x@uniq, q)\nfunc h<X>(x: uniq/X, q: raw/u8)\n    X is MakeK\n    f(x, q)\n");
        Assert.Equal($"store 0: own {{0 Content, 1 Value}}, {declared}", Declared(c, "f"));
        Assert.Equal([bound, $"store 0: own {{0 Content, 1 Value}}, {declared}"], Calls(c, "f"));
    }

    // SPEC 8.2.3, 15.6.4 (PLAN G935 c3-2; class 1): a call's record reads the callee's kept Type in its function's view. Under
    // `T is Option<V>` the storage past slot's layers is an Option<V>, which keeps `value: V` (also inside `Box<T>`: the view holds at
    // every depth), and a `value: T` holds a V the V storage keeps; without the premise the storage of T keeps no V. Fail-before on
    // fce0d5078: the three rows with the premise kept nothing past slot's layers (the storage walk kept T against the key walk's View).
    [Theory]
    [InlineData("func f<T, V>(slot: uniq/(uniq/T during a), value: V)\n    T is Option<V>\n    return\nfunc g(spare: raw/u8)\n    var m: Option<raw/u8> = .None\n    var x = m@uniq\n    f(x@uniq, spare)\n", true)]
    [InlineData("func f<T, V>(slot: uniq/(uniq/V during a), value: T)\n    T is Option<V>\n    return\nfunc g(spare: raw/u8)\n    var m: raw/u8 = null\n    var x = m@uniq\n    f(x@uniq, Option.Some(spare))\n", true)]
    [InlineData("struct Box<E>\n    public var item: E\n    public init(item: E) => self.item = item@move\nfunc f<T, V>(slot: uniq/(uniq/Box<T> during a), value: V)\n    T is Option<V>\n    return\nfunc g(spare: raw/u8)\n    var m = Box<Option<raw/u8>>.init(.None)\n    var x = m@uniq\n    f(x@uniq, spare)\n", true)]
    [InlineData("func f<T, V>(slot: uniq/(uniq/T during a), value: V) => ()\nfunc g(spare: raw/u8)\n    var m: Option<raw/u8> = .None\n    var x = m@uniq\n    f(x@uniq, spare)\n", false)]
    public void ACallReadsTheKeptTypeInItsFunctionsView(string source, bool kept)
    {
        var reached = Calls(Bind(source), "f").Single().Split("reached")[1];
        Assert.Equal(kept, reached.Contains("1 Value", StringComparison.Ordinal));
    }

    // SPEC 15.6.4 (route 1; S2-h2), 5.7 Calls ("a Type argument's ... included"), the owner's O-312 (a) (PLAN G935 c3-5; class 1): a
    // holder that a raw layer of the callee's kept binding addresses holds nothing (raw-c B1a: before, F's `raw/(raw/u8)` holder kept the
    // `raw/u8` input); F's `raw/u8` addresses a `u8`, which admits no pointer. The holder an exclusive reference of the binding refers
    // to is reached and has its own entry, read as the input writes it, also through another (SPEC 15.6.4: "a safe reference the binding
    // holds is no such layer, and the routes above apply to it"; PLAN G935 B2; fail-before on 768d6899d: `reached {}`, the referent read as
    // storage of F), never one only a shared Loan names (route 1), and a `u8` referent admits no pointer.
    [Theory]
    [InlineData("var w: raw/u8 = null\n    var t = (w@raw@raw/(raw/u8), z8)", false)]
    [InlineData("var b: u8 = 0\n    var t = (b@raw, z8)", false)]
    [InlineData("var w: raw/u8 = null\n    var t = (w@uniq, z8)", true)]
    [InlineData("var w: raw/u8 = null\n    var w2 = w@uniq\n    var t = (w2@uniq, z8)", true)]
    [InlineData("var w: raw/u8 = null\n    var t = (w@ref, z8)", false)]
    [InlineData("var b: u8 = 0\n    var t = (b@uniq, z8)", false)]
    public void AHolderAKeptBindingAddressesKeepsWhatItAdmits(string tuple, bool kept)
    {
        var c = Bind("func f<F>(t: uniq/(F, u8), v: raw/u8) => ()\nfunc g(spare: raw/u8)\n    let z8: u8 = 0\n    " + tuple + "\n    f(t@uniq, spare)\n");
        Assert.Equal(kept, Calls(c, "f").Single().Split("reached")[1].Contains("1 Value", StringComparison.Ordinal));
    }

    // SPEC 15's S2-h3 (raw-c B1a; PLAN G964): a raw argument retains nothing, however many raw layers it has, and neither does a
    // destruction whose `drop` stores through a raw layer. So no code acts past the holder that a raw layer of the callee's kept binding
    // addresses, and the call has no row: not a generic body, a holder of an Origin-less raw layer of its own (guDeep's `raw/(raw/u8)`),
    // a declaration shown to the call (`f(x: P8, ..)`), a `drop` of a struct of the kept binding (an enclosing one, the kept Type's own,
    // or a generic container's), a Function value the callee's declaration hands its body (row 8), nor a requirement of the callee's
    // premise (row 9, `T is SetQ`). Before B1a each row kept an untie, and rows 3 to 6, 8 and 9 rule A's rows past the holder.
    [Theory]
    [InlineData(Box + "struct Pl\n    public var p: raw/(raw/u8)\n    public init() => self.p = null\nfunc f<T>(x: B<T>, q: raw/u8) => ()\nfunc g(q: raw/u8)\n    var slot: raw/u8 = null\n    var x = Pl.init()\n    x.p = slot@raw\n    f(B.init(item: x@move), q)\n", "")]
    [InlineData(Box + "struct Hd\n    public var r: raw/u8\n    public init() => self.r = null\nstruct P8\n    public var p: raw/Hd\n    public init() => self.p = null\nfunc f<T>(x: B<T>, q: raw/u8) => ()\nfunc g(q: raw/u8)\n    var h = Hd.init()\n    var x = P8.init()\n    x.p = h@raw\n    f(B.init(item: x@move), q)\n", "")]
    [InlineData(Box + "struct Pl3\n    public var p: raw/(raw/(raw/u8))\n    public init() => self.p = null\nfunc f<T>(x: B<T>, q: raw/u8) => ()\nfunc g(q: raw/u8)\n    var slot2: raw/(raw/u8) = null\n    var x = Pl3.init()\n    x.p = slot2@raw\n    f(B.init(item: x@move), q)\n", "")]
    [InlineData("struct Hd\n    public var r: raw/u8\n    public init() => self.r = null\nstruct P8\n    public var p: raw/Hd\n    public init() => self.p = null\nfunc f(x: P8, q: raw/u8) => ()\nfunc g(q: raw/u8)\n    var h = Hd.init()\n    var x = P8.init()\n    x.p = h@raw\n    f(x@move, q)\n", "")]
    [InlineData(Box + "struct Pl\n    public var p: raw/(raw/u8)\n    public init() => self.p = null\nstruct Outer\n    public var w: Pl\n    public var q: raw/u8\n    public init(w: Pl)\n        self.w = w@move\n        self.q = null\n    drop\n        unsafe => *((*self.w.p)@raw/(raw/u8)) = self.q\nfunc f<T>(x: B<T>, q: raw/u8) => ()\nfunc g(q: raw/u8)\n    var slot: raw/u8 = null\n    var pl = Pl.init()\n    pl.p = slot@raw\n    f(B.init(item: Outer.init(w: pl@move)), q)\n", "")]
    [InlineData(Box + "struct Wr\n    public var p: raw/(raw/u8)\n    public var q: raw/u8\n    public init()\n        self.p = null\n        self.q = null\n    drop\n        unsafe => *((*self.p)@raw/(raw/u8)) = self.q\nfunc f<T>(x: B<T>, q: raw/u8) => ()\nfunc g(q: raw/u8)\n    var slot: raw/u8 = null\n    var x = Wr.init()\n    x.p = slot@raw\n    f(B.init(item: x@move), q)\n", "")]
    [InlineData("struct Pl\n    public var p: raw/(raw/u8)\n    public init() => self.p = null\nstruct BD<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n    drop => ()\nfunc f<T>(x: BD<T>, q: raw/u8) => ()\nfunc g(q: raw/u8)\n    var slot: raw/u8 = null\n    var x = Pl.init()\n    x.p = slot@raw\n    f(BD.init(item: x@move), q)\n", "")]
    [InlineData(Box + "struct Pl\n    public var p: raw/(raw/u8)\n    public init() => self.p = null\nfunc put(x: Pl, q: raw/u8)\n    unsafe => *((*x.p)@raw/(raw/u8)) = q\nfunc f<T, E>(x: B<T>, q: E, set: (T, E) -> ()) => ()\nfunc g(q: raw/u8)\n    var slot: raw/u8 = null\n    var pl = Pl.init()\n    pl.p = slot@raw\n    f(B.init(item: pl@move), q, put)\n", "")]
    [InlineData(Box + "contract SetQ\n    func setQ(self: uniq/Self, q: raw/u8)\nstruct PlR\n    Self is SetQ\n    public var p: raw/(raw/u8)\n    public init() => self.p = null\n    public func setQ(self: uniq/Self, q: raw/u8)\n        unsafe => *((*self.p)@raw/(raw/u8)) = q\nfunc f<T>(x: B<T>, q: raw/u8) -> ()\n    T is SetQ\n    return\nfunc g(q: raw/u8)\n    var slot: raw/u8 = null\n    var x = PlR.init()\n    x.p = slot@raw\n    f(B.init(item: x@move), q)\n", "")]
    public void NoCodeRetainsPastAHiddenRawLayer(string source, string expected)
        => Assert.Equal([expected], Calls(Bind(source), "f"));

    // Review r3's B3: an erased callable's carrier output is a fixed Origin its fixed inputs reach, so `mk`'s result `a` retains the
    // View borrowing `*q` (under `v.source == c`, `use`'s result retains `q`), and a generic caller passing its own carriers to `map`
    // retains `a` through the bound `map`'s call instantiates; `g` takes the T by value and writes what it hides (PLAN G963: the
    // generic call's `store 1`, map's body call's `store 1`). Each bounded call has its callee's call receiver at input 0 (SPEC 15.6.4,
    // 8.10; PLAN G2296), whose environment the result may hold (0 Content), and so do the bounded callees' own records (8.10, 15.8.2).
    [Fact]
    public void ErasedCarriersAreFixedOrigins()
    {
        var c = Bind(View + "func use<M, A>(mk: ref/M, q: uniq/i32 during c) -> A\n    M is Callable<(View<i32>{v}) -> A>\n    origin v.source == c\n" +
            "    let a = mk(View<i32>.init(data: q@follow@ref))\n    q@follow = 5\n    return a@move\n");
        Assert.Equal(["result {0 Content, 1 Value}"], ValueCalls(c));
        Assert.Equal("result {0 Content, 1 Value}", Declared(c, "use"));
        var generic = Bind(View + "func map<F, T, U>(g: ref/F, x: T) -> U\n    F is Callable<(T) -> U>\n    return g(x@move)\n" +
            "func use<M, G, A, B>(mk: ref/M, g: ref/G, q: uniq/i32 during c) -> B\n    M is Callable<(View<i32>{v}) -> A>\n    G is Callable<(A) -> B>\n" +
            "    origin v.source == c\n    let a = mk(View<i32>.init(data: q@follow@ref))\n    let r = map(g, a@move)\n    q@follow = 5\n    return r@move\n");
        Assert.Equal(["result {0 Content, 1 Value}, store 1: own {}, reached {0 Content, 1 Value}"], Calls(generic, "map"));
        Assert.Equal(["result {0 Content, 1 Value}, store 1: own {}, reached {0 Content, 1 Value}", "result {0 Content, 1 Value}"], ValueCalls(generic));
    }

    // SPEC 15.6.4, 15.6.3, 8.11.3: a generic callee and a requirement are read under the call's Subst: an Iterator's `next` retains its
    // receiver's referent only (descent), the instance a generic call makes too, and a requirement under an abstract Self keeps the
    // relation its contract declares.
    [Fact]
    public void SubstitutedCalleesRetainByTheirInstance()
    {
        var c = Bind("contract Source\n    func read(self: ref/Self) -> ref/i32 during self\n" +
            "func use<S>(s: ref/S) -> ref/i32 during s\n    S is Source\n    return s.read()\n" +
            "func nextOf<I>(it: uniq/I) -> Option<I.(Iterator).Item>\n    I is Iterator\n    return it.next()\n" +
            "var xs = [1, 2, 3]\nvar it = xs.iterate()\nlet first = it.next()\nlet second = nextOf(it@uniq)\n");
        Assert.Equal(["result {0 Value}"], Calls(c, "read"));
        Assert.Equal(["result {0 Content}, store 0: own {0 Content}, reached {}"], Calls(c, "nextOf"));
        Assert.Equal(["result {0 Content}, store 0: own {0 Content}, reached {0 Content}", "result {0 Content}, store 0: own {0 Content}, reached {}"], Calls(c, "next"));
    }

    // SPEC 15.6.4, 5.7 ("A raw layer retains as §5.7 states: with an Origin, as the borrow that Origin belongs to would"; G147 ruling 39):
    // a raw layer an input holds stating an Origin retains as its borrow twin (`ref/i32` for `raw/i32`) does, never by its raw kind; one
    // stating none retains nothing (SPEC 15's S2-h2, raw-c B1a; before, by what a chain of reads through the input carried). nextOf's
    // handed `next` may fill its abstract `I.Item` (Iterator's `associate LendingIterator.LentItem(step) is Item`, a proven identity), so a
    // raw layer `it` holds in a Field or a Type argument is kept there by that classification (labels F\G147\d933\labels-r39.tsv): the
    // unstated Field and Type argument not at all (B1a: no raw source past a borrow; before, by the chain), beside their borrow twins; the
    // stated Field and Type argument rows went with C1b-2b (S1-h44: a raw layer states no Origin but the owning mark). A
    // `during self` Field layer past `it`'s borrow reads with that borrow's Origin (SPEC 5.7, "Reading a Field"; G147 rulings 44 and 47):
    // stated, it gives no result row, as its holder without the layer does, as does its unstated twin since B1a (fail-before: e0a190260
    // gave the `during self` row `result {0 Chain}` too; labels-r44.tsv). The stated one keeps `reached {0 Content}`: the call may store
    // through the layer (the delta read's O1, a pre-existing loan-conflict cause, rests on it); past the unstated one nothing is reached.
    [Theory]
    [InlineData("struct It {source}\n" + LentIterator + "    var p: ref/i32 during source\n    public init(keep: ref/i32 during source, p: ref/i32 during source)\n        self.keep = keep\n        self.p = p\n" + LentNext + NextOf + LentUse, "result {0 Content}, store 0: own {0 Content}, reached {}")]
    [InlineData("struct It\n" + IntIterator + "    var p: raw/i32\n    public init(p: raw/i32) => self.p = p\n" + IntNext + NextOf + "func use(it: uniq/It) -> Option<i32> => nextOf(it)\n", "")]
    [InlineData("struct It<P>\n" + IntIterator + PField + IntNext + NextOf + "func use(w: ref/i32, it: uniq/It<ref/i32 during w>) -> Option<i32> => nextOf(it)\n", "store 0: own {0 Content}, reached {}")]
    [InlineData("struct It<P>\n" + IntIterator + PField + IntNext + NextOf + "func use(it: uniq/It<raw/i32>) -> Option<i32> => nextOf(it)\n", "")]
    [InlineData("struct It {inner}\n" + IntIterator + KeepIn + "    var p: raw/(ref/i32 during inner) during self\n" + KeepNull + IntNext + NextOf + UseInner, "store 0: own {0 Content}, reached {0 Content}")]
    [InlineData("struct It {inner}\n" + IntIterator + KeepIn + "    var p: raw/(ref/i32 during inner)\n" + KeepNull + IntNext + NextOf + UseInner, "store 0: own {0 Content}, reached {}")]
    [InlineData("struct It {inner}\n" + IntIterator + KeepIn + "    public init(keepIn: ref/i32 during inner) => self.keepIn = keepIn\n" + IntNext + NextOf + UseInner, "store 0: own {0 Content}, reached {}")]
    public void ARawLayerWithAnOriginRetainsThroughItsOrigin(string source, string expected)
        => Assert.Equal([expected], Calls(Bind(source), "nextOf"));

    // DECISIONS R4-M154 (rule 1's All): All joins every entry with its pairs, the Abstract one's too. A `during self` layer whose holder has
    // an Origin argument the Subst brings (`H during o`) lets the call write any value at that Origin, a position in the root's storage and
    // in the Abstract one, so a source whose fit relates two Subst Origins (`p > o`) lists its pair in both, and in All.
    [Fact]
    public void AllJoinsTheAbstractEntrysPairs()
    {
        var c = Bind("struct H {a}\n    public var data: raw/i32 during self\n    public var peer: ref/i32 during a\n" +
            "func f<T, E>(h: uniq/T, y: E) => ()\nfunc g(h: uniq/(H during o), y: uniq/i32 during p) => f(h, y)\n");
        Assert.Equal(["store 0: own {0 Content} if {1 Value: p > o}, reached {0 Content} if {1 Value: p > o}"], Calls(c, "f"));
    }

    // SPEC 22.2.3, 15.6.3, 8.4: a requirement on the caller's abstract Self is read as the caller's premises make its contract: under
    // `I is Iterator`, `next`'s item is `I.Item`, which names no `step`, so it descends from the receiver's referent (Content) and two
    // items stay valid together; with no calling definition the same Subst reads `LentItem(step)`, which retains the receiver Borrow.
    [Fact]
    public void RequirementsReadUnderTheCallersPremises()
    {
        var c = Bind("func nextPair<I>(iterator: uniq/I) -> (Option<I.Item>, Option<I.Item>)\n    I is Iterator\n" +
            "    let first = iterator.next()\n    let second = iterator.next()\n    return (first@move, second@move)\n");
        Assert.Equal(["result {0 Content}, store 0: own {0 Content}, reached {0 Content}", "result {0 Content}, store 0: own {0 Content}, reached {0 Content}"], Calls(c, "next"));
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(static x => x.CallOf()!).First(static x => x.Target.Name == "next");
        Assert.Equal("result {0 Value}, store 0: own {0 Content}, reached {0 Content}", Show(c.Types.Retains(call.Target, c.Types.SubstOf(call), null, [])));
    }

    // SPEC 5.7 Calls, 15.6.4 (D6, D15; design-final §6; S1-h44: a raw layer states no Origin but the owning mark): a raw result layer
    // keeps only a value its layer can hold (SPEC 15's S2-h2, raw-c B1a; before, rule A) and unties nothing (S2-h4, raw-c B1b); a raw
    // parameter layer lets the call write its pointee, where a raw layer nested in storage it addresses holds no Loan, so nothing is kept.
    [Theory]
    [InlineData("func f(x: ref/i32, n: i32) -> raw/i32 => null", "")]
    [InlineData("func f(x: ref/i32, n: isize) -> (raw/u8, isize) => (null, n)", "result {1 Value}")]
    [InlineData("func f(slot: raw/(raw/((raw/u8, u64))), a: ref/u8, value: raw/u8) => ()", "")]
    public void ARawLayerRetainsOnlyWhatItsLayerHolds(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // PLAN's N7 (C-281, joined with C-352; SPEC 15.6.4, 15.6 Holders, 15.3.5): a storage whose Type holds no Loan, no borrow, raw layer,
    // Slice, Function value, abstract part or Type argument that may hold one (MirTypes.HoldsLoans' fact), retains nothing, so Binding
    // publishes no row there (Holding's Free): a Scalar, a Loan-free struct, a fixed array of Scalars, the `u8` past a raw layer and a
    // `u64` past a declaration's own layer's reach; each beside a Loan-holding twin, which keeps its rows.
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("func f(x: uniq/u64, v: ref/i32, p: raw/u8) => ()", "")]
    [InlineData("func f(x: uniq/(ref/i32 during a), v: ref/i32 during a, p: raw/u8) => ()", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("struct S\n    public var n: i32\n    public var m: u8\n    public init() => ()\nfunc f(s: uniq/S, v: ref/i32, p: raw/u8) => ()", "")]
    [InlineData("struct S2 {a}\n    public var r: ref/i32 during a\n    public init(r: ref/i32 during a) => self.r = r\nfunc f(s: uniq/(S2 during b), v: ref/i32 during b, p: raw/u8) => ()", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("func f(a: uniq/[4 of u8], p: raw/u8) => ()", "")]
    [InlineData("func f(a: uniq/[2 of raw/u8], p: raw/u8) => ()", "store 0: own {1 Value}, reached {}")]
    [InlineData("func f(slot: uniq/(raw/u8), p: raw/u8) => ()", "store 0: own {1 Value}, reached {}")]
    [InlineData("struct H {s}\n    var data: raw/u8\n    var q: uniq/u64 during s\n    public init(q: uniq/u64 during s)\n        self.data = null\n        self.q = q\nfunc f(h: uniq/(H during t), p: raw/u8) => ()", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("struct H {s}\n    var data: raw/u8\n    var q: uniq/(ref/i32 during s) during s\n    public init(q: uniq/(ref/i32 during s) during s)\n        self.data = null\n        self.q = q\nfunc f(h: uniq/(H during t), p: raw/u8) => ()", "store 0: own {0 Content, 1 Value}, reached {0 Content}")]
    public void AStorageThatHoldsNoLoanRetainsNothing(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // C-352's C3 (SPEC 5.7 Calls: a parameter's raw layer without an Origin "bounds what the call stores through it to what its pointee
    // Type admits"; 15.6.4: what the call stores there, "also as a part of a value of that layer's pointee Type", is retained "as above"):
    // since raw-c B1a (SPEC 15's S2-h2) t's raw layer stores no row past it, so t's store keeps only what its Origins admit: v fitting `a`
    // and q whose referent names `a` their Content, a `T` the abstract part admits its Value; not v of an unrelated Origin and Type, even
    // two layers deep, nor q whose chain of reads gives a `ref/i32 during c`, nor v past a second layer stating no Origin (the control).
    // Before B1a each kept rule A's rows (Holding's Chained). The
    // re-check's C9 twins: q's chain admitted by `origin c outlives a`, a chain through a Field (`Hd during a` admitted, `during c` not),
    // and an Option payload position (v of another Origin and Type not admitted, v fitting `a` kept by its Value).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("func f(t: uniq/(raw/(ref/i32 during a)), v: ref/i64 during b) => ()", "")]
    [InlineData("func f(t: uniq/(raw/(ref/i32 during a)), v: ref/i32 during a) => ()", "store 0: own {1 Content}, reached {}")]
    [InlineData("func f(t: uniq/(raw/((u64, (u8, ref/i32 during a)))), v: ref/i64 during b) => ()", "")]
    [InlineData("func f(t: uniq/(raw/(ref/i32 during a)), q: ref/(ref/i32 during a) during b) => ()", "store 0: own {1 Content}, reached {}")]
    [InlineData("func f(t: uniq/(raw/(ref/i32 during a)), q: ref/(ref/i32 during c) during b) => ()", "")]
    [InlineData("func f<T>(t: uniq/(raw/((T, u64))), v: T) => ()", "store 0: own {1 Value}, reached {}")]
    [InlineData("func f(t: uniq/(raw/(raw/i32)), v: ref/i64 during b) => ()", "")]
    [InlineData("func f(t: uniq/(raw/(ref/i32 during a)), q: ref/(ref/i32 during c) during b)\n    origin c outlives a\n    return", "store 0: own {1 Content}, reached {}")]
    [InlineData(ChainHolder + "func f(t: uniq/(raw/(ref/i32 during a)), h: ref/(Hd during a) during b) => ()", "store 0: own {1 Content}, reached {}")]
    [InlineData(ChainHolder + "func f(t: uniq/(raw/(ref/i32 during a)), h: ref/(Hd during c) during b) => ()", "")]
    [InlineData("func f(t: uniq/(raw/(Option<ref/i32 during a>)), v: ref/i64 during b) => ()", "")]
    [InlineData("func f(t: uniq/(raw/(Option<ref/i32 during a>)), v: ref/i32 during a) => ()", "store 0: own {1 Content}, reached {}")]
    public void ALoanHoldingStoragePastABoundingLayerKeepsWhatItsOriginsAdmit(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // C-352's C3 (the review's N1; SPEC 23.1.2) since raw-c B1a (SPEC 15's S2-h2): a Rejected part past a raw layer stating no Origin
    // holds nothing, as the repaired program's part does and as DECISIONS BU-36 says ("a part that does not substitute holds nothing").
    // Before B1a, Holding.Any kept rule A's rows whole there, failing closed.
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Fact]
    public void ARejectedPartPastARawLayerHoldsNothing()
    {
        var source = "struct Bad\n    public var m: MISSING\n" +
            "func f(t: uniq/(raw/((ref/i32 during a, Bad))), v: ref/i64 during b) => ()\n" +
            "func g(t: uniq/(raw/((ref/i32 during a, Bad))), v: ref/i64) => f(t, v)\n";
        var rejected = MinimalEmissionTest.Analyze(source.Replace("MISSING", "Missing", StringComparison.Ordinal));
        Assert.False(rejected.Binding.Result.IsComplete);
        Assert.Equal([string.Empty], Calls(rejected, "f"));
        Assert.Equal([string.Empty], Calls(Bind(source.Replace("MISSING", "i32", StringComparison.Ordinal)), "f"));
    }

    // C-352's C3 (the review's N2) since raw-c B1a (SPEC 15's S2-h2): past x's raw layer stating no Origin no input is kept, so y, whose
    // fit there only the call's solved Origins decide (`q > a`), has no row and no pair (before, a Chained storage kept y's chain under the
    // conjunction, DECISIONS R4-M154 Revision 10).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Fact]
    public void PastARawLayerNoPairKeepsAnInput()
    {
        var c = Bind("func f<T, E>(x: T, y: E) => ()\nfunc g(x: uniq/(raw/(ref/i32 during a)) during p, y: ref/i32 during q) => f(x, y)\n");
        Assert.Equal([string.Empty], Calls(c, "f"));
    }

    // C-352's C10 (SPEC 5.7 Calls: "a raw layer without an Origin in an environment binding's Type is one the Closure states in its own
    // Fields, as a declaration does, never one a parameter's Type expression writes"; through it the call may store what a raw layer it
    // writes retains): the storage a call writes past such a layer is storage no Type states (RawReach's hold of no Type in a Closure's
    // environment, `Captured`), which keeps v's own value (the Address join since raw-c B1a): v is kept past q from a `var` binding (the
    // chain's varRefLeafBad), where a bounding reading kept only the receiver's chain, and past a `var` raw binding of the Closure's own
    // (cloVarPtrU8Bad).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    // The first Closure also writes its `var q` binding, so its call is Exclusive (SPEC 7.7.3: the write through q alone leaves it Shared,
    // and a Shared call writes none of its environment).
    [Theory]
    [InlineData("var c = func [n, var q] (v: raw/u8)\n        unsafe => *q = *q\n        q = q\n", "store 0: own {1 Value}, reached {}")]
    [InlineData("let m: raw/u8 = null\n    var c = func [var m] (v: raw/u8)\n        m = v\n", "store 0: own {1 Value}, reached {}")]
    public void AClosureStatesTheRawLayersOfItsEnvironment(string closure, string expected)
    {
        var c = Bind("func h(spare: raw/u8)\n    var x: u8 = 0\n    var w: ref/u8 = x@ref\n    let n: u64 = 3\n    let q: raw/(ref/u8) = w@raw\n    " +
            closure + "    c(spare)\n");
        Assert.Equal([expected], ValueCalls(c));
    }

    // SPEC 5.7 Calls, 15.6.4 (R4-M52): an erased callable's signature is its own scope for its raw layers, also when it has fewer inputs
    // than the contract naming it (U1 read the contract's input count there, out of range).
    [Fact]
    public void AnErasedSignatureIsItsOwnRawScope()
        => Assert.Equal(string.Empty, Declared(Bind("func f(a: i32, b: i32, g: (raw/i32) -> ()) => ()\n"), "f"));

    // SPEC 5.7, 8.11.4 rule 1 (D10): an erased callable's input reached past a shared layer stores nothing through a raw pointer there.
    [Fact]
    public void AnErasedSharedRawInputStoresNothing()
        => Assert.Equal([string.Empty], ValueCalls(Bind("func apply(g: (ref/(raw/(ref/i32 during q)), ref/i32 during q) -> (), s: ref/(raw/(ref/i32 during q)), v: ref/i32 during q) => g(s, v)\n")));

    // SPEC 15.6.4 (A3 E14): an intrinsic's call retains as its library declaration says, as any call does: an object creation its value,
    // clone its handle's payload only (Content), Raw.initialize its value into the raw storage, also a raw pointer's own value (`c01`)
    // into an unstated layer, which unties the storage (R-B2), and the storage a read through it (SPEC 15.6.4 as DECISIONS R4-M116
    // revised it: a pointer is never part of its own pointee);
    // Text.writer, a body since R8-W2 b2-1 whose summary is derived, its destination's Value: Utf8Writer's raw Fields state no Origin
    // (raw-c L1b), so it keeps no chain past them (S2-h2, RC-F70; before, `{0 Value Chain}`, the chain read through HeapBuffer's raw
    // Field, D-933); Raw.slice's result, a fresh anchor, is untied unless its pointee's Origins tie it, and lies within its
    // storage, which it retains (D14, R4-M116 item 4) with a read through it; Raw.allocate's, a raw pointer without an Origin, retains
    // nothing and unties nothing (raw-c B1a, B1b: S2-h2, h4). Raw.initialize<T>(storage: raw/T, value: T)
    // is read in its own terms (PLAN G935, the owner's O-360 (a)): `*storage` is storage of its own T, which holds `value` (Value: the
    // stored value's Loans and addresses), and T's binding's raw layer adds no reach, so a `raw/i32` stored there keeps no Chain rows and
    // unties nothing. A Reading: SPEC 5.2.1 "Retained dependencies" named Raw.initialize under rule A's words (removed by raw-c B1a); the
    // record keeps that sentence's conclusion (the stored value's Loans and addresses), not its Chain rows (RG1 applied to a library
    // intrinsic's own Type parameter; Raw.initialize is on 15.6.4's list of operations whose writes do not compose). A raw input's pointee
    // is its own writable storage, which retains it as a read through it, except where the operation contract stores no value through the
    // input (SPEC 5.2 Placement, 5.6; KimiLibraryCatalog.NoStore, PLAN G780), e.g. Raw.slice's storage: no writable storage there, an
    // unstated layer included (fail-before: rule A's untied store 0 and store 1). D-933 (SPEC 15.7, 15.6.4): `replace` and `exchange` write
    // only their target and place `with`'s value there, so `with` is no output: its raw Field `p` is no layer the call writes, and no
    // target's own value is kept there (fail-before for `replace`: `store 1: own {0 Value Chain, 1 Chain}, ...` with the target's Loans
    // stored through `with`'s raw layer); the target, storage of `replace`'s own T read in its own terms as Raw.initialize's (O-360 (a)),
    // holds the placed value (store 0: Value, the Field raw source of D-933's c1).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData(Lent + "let h = Kimi.Intrinsics.makeObj(Lent.init(r: x@ref))\n", "makeObj", "result {0 Value}")]
    [InlineData(Lent + "let h = Kimi.Intrinsics.makeRc(Lent.init(r: x@ref))\n", "makeRc", "result {0 Value}")]
    [InlineData(Lent + "let h = Kimi.Intrinsics.makeArc(Lent.init(r: x@ref))\n", "makeArc", "result {0 Value}")]
    [InlineData(Lent + "let h = Kimi.Intrinsics.makeRc(Lent.init(r: x@ref))\nlet c = Kimi.Intrinsics.clone(h@ref)\n", "clone", "result {0 Content}")]
    [InlineData("var x = 1\nlet p: raw/(ref/i32) = Raw.allocate(1)\nunsafe => Raw.initialize(p, x@ref)\n", "initialize", "")]
    [InlineData("let slot: raw/(raw/i32) = Raw.allocate(1)\nlet p: raw/i32 = Raw.allocate(1)\nunsafe => Raw.initialize(slot, p)\n", "initialize", "")]
    [InlineData("let p: raw/i32 = Raw.allocate(1)\nunsafe\n    let s = Raw.slice(p, 1)\n", "slice", "result {0 Value}, untied read-only")]
    [InlineData("let p: raw/(ref/i32) = Raw.allocate(1)\nunsafe\n    let s = Raw.slice(p, 1)\n", "slice", "result {0 Value}, untied read-only")] // Safe-layer untie (BU-278); the text ties the Slice to argument 0 (h2, §5.6): open issue.
    [InlineData("let p: raw/(raw/i32) = Raw.allocate(1)\nunsafe\n    let s = Raw.slice(p, 1)\n", "slice", "result {0 Value}, untied read-only")]
    [InlineData("let slot: raw/(raw/(raw/i32)) = Raw.allocate(1)\nlet p: raw/(raw/i32) = Raw.allocate(1)\nunsafe => Raw.initialize(slot, p)\n", "initialize", "")]
    [InlineData(Pp + "let s: raw/Pp = Raw.allocate(1)\nunsafe => Raw.initialize(s, Pp.init(p: null))\n", "initialize", "")] // D-933: a Field's raw layer is a raw source (SPEC 15.6.4 "a Field"; fail-before: no row).
    [InlineData("enum Ep\n    A(raw/u8)\n    B\nlet s: raw/Ep = Raw.allocate(1)\nunsafe => Raw.initialize(s, .A(null))\n", "initialize", "")] // D-933: a Case payload's (fail-before: no row).
    [InlineData(Iq + "struct Vh\n    public var f: Iq\n    public init(f: Iq) => self.f = f@move\nlet s: raw/Vh = Raw.allocate(1)\nunsafe => Raw.initialize(s, Vh.init(f: Iq.init(q: n)))\n", "initialize", "")] // D-933 C1: a Field's Field held by value is a raw source.
    [InlineData(Iq + "struct Rh\n    public var f: rc/Iq\n    public init(f: rc/Iq) => self.f = f@move\nlet s: raw/Rh = Raw.allocate(1)\nunsafe => Raw.initialize(s, Rh.init(f: Kimi.Intrinsics.makeRc(Iq.init(q: n))))\n", "initialize", "")] // D-933 C1: past an rc, a shared layer (SPEC 15.6), none.
    [InlineData(Iq + "let s: raw/(rc/Iq, i32) = Raw.allocate(1)\nunsafe => Raw.initialize(s, (Kimi.Intrinsics.makeRc(Iq.init(q: n)), 1))\n", "initialize", "")] // D-933 C1: the Tuple twin.
    [InlineData(Iq + "struct Ah\n    public var f: arc/Iq\n    public init(f: arc/Iq) => self.f = f@move\nlet s: raw/Ah = Raw.allocate(1)\nunsafe => Raw.initialize(s, Ah.init(f: Kimi.Intrinsics.makeArc(Iq.init(q: n))))\n", "initialize", "")] // D-933 C1: past an arc.
    [InlineData(Iq + "let s: raw/(arc/Iq, i32) = Raw.allocate(1)\nunsafe => Raw.initialize(s, (Kimi.Intrinsics.makeArc(Iq.init(q: n)), 1))\n", "initialize", "")] // D-933 C1: the Tuple twin.
    [InlineData(Iq + "struct Bx<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nstruct Gr<T>\n    public var f: rc/Bx<T>\n    public init(f: rc/Bx<T>) => self.f = f@move\nstruct Og\n    public var g: Gr<raw/u8>\n    public init(g: Gr<raw/u8>) => self.g = g@move\nlet s: raw/Og = Raw.allocate(1)\nunsafe => Raw.initialize(s, Og.init(g: Gr<raw/u8>.init(f: Kimi.Intrinsics.makeRc(Bx<raw/u8>.init(v: n)))))\n", "initialize", "")] // D-933 C1: a Field's Type argument held past an rc.
    [InlineData(Iq + "struct Bx<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nstruct Gr<T>\n    public var f: rc/Bx<T>\n    public init(f: rc/Bx<T>) => self.f = f@move\nlet s: raw/(Gr<raw/u8>, i32) = Raw.allocate(1)\nunsafe => Raw.initialize(s, (Gr<raw/u8>.init(f: Kimi.Intrinsics.makeRc(Bx<raw/u8>.init(v: n))), 1))\n", "initialize", "")] // D-933 C1: the Tuple twin.
    // RC-F70, S2-h2 (raw-c L1b; before `0 Value Chain`): `Utf8Writer.destination` states no Origin, so the result retains nothing past
    // the HeapBuffer it addresses; the buffer's Loan stays through `Utf8Writer.loan`.
    [InlineData("var b = Text.heap(8)\nlet w = Text.writer(b@uniq)\n", "writer", "result {0 Value}")]
    [InlineData("let p: raw/(ref/i32) = Raw.allocate(1)\nunsafe => Raw.release(p)\n", "allocate", "")] // S2-h4: a result raw layer reaches no storage the body does not own, so nothing unties it (raw-c B1b; before, ST-1's untie).
    [InlineData("let p: raw/(ref/i32) = Raw.allocate(1)\nunsafe => Raw.release(p)\n", "release", "")]
    [InlineData("let p: raw/(raw/i32) = Raw.allocate(1)\nunsafe => Raw.release(p)\n", "release", "")]
    [InlineData("let p: raw/u64 = Raw.allocate(1)\nunsafe => _ = Raw.readVolatile(p)\n", "readVolatile", "")] // The owner's C-527 Q1 (a): T is PrimitiveInteger, which can carry no Loan or address, so the result keeps no read through p (it kept "result {0 Content}").
    [InlineData("let p: raw/u64 = Raw.allocate(1)\nunsafe => Raw.writeVolatile(p, 1)\n", "writeVolatile", "")]
    [InlineData(Pp + "var x = Pp.init(p: null)\nKimi.Intrinsics.replace(x@uniq, with: Pp.init(p: null))\n", "replace", "store 0: own {1 Value}, reached {}")]
    [InlineData(Pp + "var x = Pp.init(p: null)\nlet old = Kimi.Intrinsics.exchange(x@uniq, with: Pp.init(p: null))\n", "exchange", "result {0 Chain}, store 0: own {1 Value}, reached {}")] // SPEC 15.7's identity rule: the result is the target's old value (Chain); `with`'s goes to the target; no untie (S2-h4).
    public void IntrinsicsRetainAsTheirDeclarationsSay(string source, string name, string expected)
        => Assert.Equal([expected], Calls(Bind(source), name));

    // G147 (1), G160-3 (SPEC 5.7, 15.6.4, 4.9.6): DictionaryStorage.placeEntry takes the Dictionary's exclusive borrow, so the call stores
    // its key and value in the Dictionary it borrows, and the borrow as a read through it, never its own value (DECISIONS R4-M116): an
    // insertion's published effect. A raw result that states no
    // Origin retains nothing past its layer (raw-c B1a), as `allocate`'s row above shows.
    // DictionaryStorage.grow writes the Handle its `raw/Handle` addresses, whose `buffer` states `self`: through it a call stores what
    // the Handle's Type admits, nothing here, so the handle is no untied store (SPEC 5.7 Calls).
    [Theory]
    [InlineData("DictionaryStorage.placeEntry", "store 0: own {0 Content, 1 Value, 2 Value}, reached {}")]
    [InlineData("DictionaryStorage.grow", "")] // PLAN G935 (R, O-359 (a)): the storage's isize counts hold the isize arguments.
    public void StorageOperationsRetainTheirRawArguments(string path, string expected)
    {
        var c = Bind(string.Empty);
        Assert.Equal(expected, Show(c.Types.OwnRetains(LibrarySource.Symbol(c.Library, path))));
    }

    // SPEC 15's S2-h2 (raw-c B1a; before, OQ-3 and DECISIONS R4-M116: a raw argument retained as a borrowed one): a raw layer is no
    // borrow here, in an argument or in what may retain it, so a raw argument's pointee is no referent and gives no row (`*p`'s result
    // keeps nothing of p), and its own layer states no Origin to give one (S1-h44). Its own value is a Value row only of an output that
    // can hold a value of its Type (R-B4), or of an abstract part where the premises or an erased callable make it one (DECISIONS BU-66:
    // no premise makes Array's `T` a `raw/i32`, so `p` has no row there); never its own pointee (no `head` row into `head`). An unstated
    // layer the call writes in a struct's stored content (Node's `next`) retains no argument (before, rule A).
    [Theory]
    [InlineData("func f(p: raw/(ref/i32 during a)) -> ref/i32 during a\n    unsafe => return *p", "untied read-only")] // Safe-layer untie (BU-278), kept by h4.
    [InlineData(
        "struct Node\n    public var next: raw/Node\n    public init(next: raw/Node) => self.next = next\nfunc f(head: raw/Node, n: raw/Node) => ()",
        "")]
    [InlineData("func f<T>(dst: uniq/Array<T>, p: raw/i32) => ()", "store 0: own {0 Content}, reached {}")]
    public void ARawArgumentIsNoBorrow(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 15.6.4's abstract-Type sentence (DECISIONS BU-66, R4-M154 rules 2 and 3): an abstract part holds a raw argument's own value
    // only where a callable the call may run may retain it there; no premise makes it storage that can hold one
    // (TwoRawLayersOfOneOriginKeepTheirRows). `make`, which `T is MakeW` hands the body, returns a `T` from raw pointers, whatever their
    // pointee (a raw cast keeps the address, SPEC 5.4; G297 fix 1, fails on fd7058a42: `raw/i32` gave no row): f may replace `*dst` with
    // such a T, so dst's own storage keeps `p`. MakeW hands no requirement with a Self receiver, so f's body has no call through a value
    // of T that writes where the T reaches, and the reached storage keeps nothing (SPEC 15.6.4 "through its result or its writes"; the
    // owner's O-360 (a), PLAN G935: `reached {1 Value}` relabelled). MakeQ's `setQ(self: uniq/Self, q: raw/u8)` is such a writer (15.6.4's
    // routes, its `later`), so its reached storage keeps `p` (fail-before on the unit's prototype 15: `reached {0 Content}`);
    // a requirement on an abstract Self is such a callee itself (the owner, 2026-10-30: 「(a) 今の文面に含まれると読み、今の動作のまま進
    // める」), so `T.make`'s result keeps both. A pair layer admitting `raw` is, in that case, a raw layer without an Origin the call
    // writes, which retains nothing past it (raw-c B1a; before, rule A); one admitting only owner and uniq holds what its target `T` holds.
    // `putRaw<s/T>`'s `value` keeps no handle (PLAN G297; fails before: `store 1: own {0 Value, 1 Content}`).
    [Theory]
    [InlineData("func f<T>(dst: uniq/T, p: raw/u8)\n    T is MakeW\n    return", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("func f<T>(dst: uniq/T, p: raw/i32)\n    T is MakeW\n    return", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(
        "contract MakeQ\n    func make(p: raw/(raw/u8), q: raw/u8) -> Self\n    func setQ(self: uniq/Self, q: raw/u8)\nfunc f<T>(dst: uniq/T, p: raw/u8)\n    T is MakeQ\n    return",
        "store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Value}")]
    [InlineData("func f<T>(dst: uniq/T, p: raw/u8) => ()", "store 0: own {0 Content}, reached {}")]
    [InlineData("func f<s/T>(dst: uniq/(s/T), p: raw/i32)\n    s is raw or owner\n    return", "store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Value}")]
    [InlineData("func f<s/T>(dst: uniq/(s/T), p: raw/i32)\n    s is owner or uniq\n    return", "store 0: own {0 Content}, reached {0 Content}")]
    public void AnAbstractPartHoldsARawArgumentWhereThePremisesOrAnErasedCallableMakeItOne(string function, string expected)
        => Assert.Equal(expected, Declared(Bind("contract MakeW\n    func make(p: raw/(raw/u8), q: raw/u8) -> Self\n" + function + "\n"), "f"));

    // PLAN G647 (SPEC 15.6.4's abstract-Type sentence; DECISIONS BU-66, superseded in part by T's entry): the row through 34 projections
    // over T is the row through one. `T.(Chain).Next` is not T without a premise (8.2.3), so make's T result is another Type's storage
    // and dst's projection keeps no raw argument's own value at any depth (design-t 5.3: an abstract part meets only by one Type).
    // A pin, not a regression: the walk (Occurs) once stopped at 32 components, and this pair has the same rows with that count.
    [Theory]
    [InlineData(2)]
    [InlineData(34)]
    public void ACarrierOccursInAnAbstractPartAtAnyDepth(int depth)
    {
        Assert.DoesNotContain("1 Value", Row(1), StringComparison.Ordinal);
        Assert.Equal(Row(1), Row(depth));

        static string Part(int projections) => "T" + string.Concat(Enumerable.Repeat(".(Chain).Next", projections));

        static string Row(int projections)
            => Declared(
                Bind("contract MakeW\n    func make(p: raw/(raw/u8), q: raw/u8) -> Self\ncontract Chain\n    associate Next\n" +
                    $"func f<T>(dst: uniq/{Part(projections)}, p: raw/u8)\n    T is MakeW\n" +
                    string.Concat(Enumerable.Range(0, projections).Select(static i => $"    {Part(i)} is Chain\n")) + "    return\n"),
                "f");
    }

    // The call records of the rule above: a user call of the G297 shape and an erased requirement callee (DECISIONS BU-66).
    [Fact]
    public void AnAbstractPartHoldsARawArgumentAtACall()
    {
        var c = Bind("contract MakeW\n    func make(p: raw/(raw/u8), q: raw/u8) -> Self\nunsafe func putRaw<V>(handle: raw/i32, value: V) => ()\n" +
            "func f<s/T>(x: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    var b: i32 = 0\n    let r = b@uniq\n    unsafe => putRaw(r@follow@raw, x)\n" +
            "func g<T>() -> ()\n    T is MakeW\n    var slot: raw/u8 = null\n    let t = T.make(p: slot@raw, q: slot)\n");
        Assert.Equal(["store 1: own {1 Content}, reached {}"], Calls(c, "putRaw"));
        Assert.Equal(["result {0 Value, 1 Value}, untied"], Calls(c, "make"));
    }

    // PLAN G963 (SPEC 15.6.4: the abstract-Type sentence, route 2; 5.7 Calls; DECISIONS R4-M154 as amended by G963): what a part hides is
    // storage the call may write wherever an input's walk meets the part through no shared layer and outside a callable, a position or
    // not. A by-value abstract input (a bare T, a Field, a Tuple element, an Option payload, a nested Type argument) has the Abstract
    // storage, which a callable the contract hands the body fills where it writes what the part hides (`1 Value`: y): a Function value
    // through `uniq/T`, one in a Field, a requirement with a `uniq/Self` receiver, one that takes the T by value, one through exclusive
    // layers; one past a shared layer (`ref/T` in its slot) writes none of it (no `store 0`), one handed nothing of y keeps no `1`, and
    // with no callable there is no record. A by-value holder's `during self` layer admitting any value at `o` (Q2 (a)) keeps y in what
    // such a value may refer to; one admitting nothing has no record. What a by-value part hides takes rule 3's fill alone, never a hold
    // walk of the part (C-386's F2): a by-value `T.Box` whose Contract argument holds a raw layer (`raw/u8`, a Plain Field), with no
    // callable, has no record (SPEC 15.6.4: a raw layer the abstract Type does not show adds no reach of its own; rule A's record on
    // aefb3194d), and with a writer of the Box handed keeps y, a raw `y` by rule 3, in the Abstract storage alone (the storage the part
    // hides; rows belong to the storage they fill, C-352: x's own value is the callee's, so `own {}`); a Box that the premises make Copy hides
    // nothing a call may write (SPEC 3.5, PLAN G2560), so a by-value one has no record and `uniq/T.Box` the slot's alone. *y keeps the Origin-free H2 (`store
    // 1`) by R (the owner's O-359 (a): its i32 Field fits *y's i32); it keeps nothing of `h: H during o`, whose Type states an Origin: *y is
    // an i32 position, which may retain no Origin of h (the owner's O-435 (a), SPEC 15.6.4 for results and writable storage alike; H's
    // `raw/i32 during self` is a layer with an Origin, F's G935 ruling 79), so it carries none of h's Loans. The rows of A5's verdicts are MirBorrowsTest's
    // AWriterOfWhatAPartHidesKeepsTheArgumentThere. Fails on 0658a2b82: every row but the two without a record (no callable, H2)
    // has no record there (no position for a by-value part). A handed Function value's own entry is of a common Function Type, Owned
    // (design-t 14.1 F2: SPEC 15.6.4's hidden-environment sentence), so no store keeps it (2), and a by-value x keeps what set writes
    // only where the body can form set's slot from it (15.6.4 per argument).
    [Theory]
    [InlineData("func f<T, E>(x: T, y: E, set: (uniq/T, E) -> ())", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T, E>(x: Bx<T>, y: E, set: (uniq/T, E) -> ())", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T, E>(x: (T, i32), y: E, set: (uniq/T, E) -> ())", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T, E>(x: Option<T>, y: E, set: (uniq/T, E) -> ())", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T, E>(x: Bx<Bx<T>>, y: E, set: (uniq/T, E) -> ())", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T, E>(x: T, y: E, h: Wr<T, E>)", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")] // C: h holds a common Function Type, Owned (14.1 F2)
    [InlineData("func f<T, E>(x: T, y: E)\n    T is Absorb<E>", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T, E>(x: T, y: E, set: (T, E) -> ())", "store 0: own {}, reached {0 Value, 1 Value}, store 1: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T, E>(x: T, y: E, set: (uniq/T) -> ())", "store 0: own {}, reached {0 Value}")]
    [InlineData("func f<T, E>(x: T, y: E)", "")]
    [InlineData("func f<T, E>(x: T, y: E, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(uniq/T during a) during u, E) -> ())", "store 0: own {}, reached {1 Value}, store 1: own {}, reached {1 Value}")] // C: ka and ku meet set by Origins only; f cannot form uniq/T during a from x
    [InlineData("func f<T, E>(x: T, y: E, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(ref/T during a) during u, E) -> ())", "store 1: own {}, reached {1 Value}")] // C: as above; past ref/T set writes no T storage
    [InlineData("func f(h: H during o, y: uniq/i32 during o)", "store 0: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f(h: H2, y: uniq/i32 during o)", "store 1: own {0 Value}, reached {}")]
    [InlineData("func f<T>(x: T.Box, y: uniq/i32 during q)\n    T is HoldsR<raw/u8>", "")]
    [InlineData("func f<T>(x: T.Box, y: raw/u8)\n    T is HoldsR<raw/u8>", "")]
    [InlineData("func f<T>(x: T.Box, y: uniq/i32 during q)\n    T is HoldsRC<raw/u8>", "")]
    [InlineData("func f<T>(x: T.Box, y: uniq/i32 during q)\n    T is HoldsR<Plain>", "")]
    [InlineData("func f<T>(x: T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> ())\n    T is HoldsR<raw/u8>", "store 0: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T>(x: T.Box, y: raw/u8, set: (uniq/T.Box, raw/u8) -> ())\n    T is HoldsR<raw/u8>", "store 0: own {}, reached {0 Value, 1 Value}")]
    [InlineData("func f<T>(x: T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> ())\n    T is HoldsRC<raw/u8>", "")] // the part is Copy (PLAN G2560)
    [InlineData("func f<T>(x: uniq/T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> ())\n    T is HoldsR<raw/u8>", "store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Value}")]
    [InlineData("func f<T>(x: uniq/T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> ())\n    T is HoldsRC<raw/u8>", "store 0: own {0 Content, 1 Value}, reached {}")] // its slot stays written
    [InlineData("func f<T>(x: T.Box, y: uniq/i32 during q, set: (uniq/T.Box, uniq/i32 during q) -> ())\n    T is HoldsR<Plain>", "store 0: own {}, reached {0 Value, 1 Value}")]
    public void WhatAPartHidesIsWrittenWhereverAnInputsWalkMeetsIt(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(HiddenWritableShapes + function + "\n    return\n"), "f"));

    // PLAN G935, G993 (SPEC 15.6.4 "through its writes"; DECISIONS BU-1 as narrowed by G993): a handed writer that may store a fresh owning
    // handle in storage it writes writes a value of the handle's payload Type, so `*x`, storage of f's kept T, keeps y (`store 0`) where
    // that payload holds T: a Function value through `uniq/(rc/T)`, a requirement of a Contract premise through `uniq/(rc/Self)`, a fresh
    // `Bx<raw/T>` whose raw layer states no Origin; never past a borrow (`uniq/(ref/T during a)`) or a shared layer (`ref/(rc/Self)`).
    // The rows of A5's verdicts are MirBorrowsTest's
    // AWriterOfAFreshValueOfTheTypeKeepsTheArgumentThere. Fails on f7e5308d3: the rows with a fresh T keep nothing in `*x`.
    // set's own entry is Owned (design-t 14.1 F2), and `*x` leaves the storages set may write where f cannot form their layer from it:
    // `ref/T during a` (15.6.5) and the payload past `raw/T`, which holds nothing (15.6.4's raw sentence).
    // ku (2, `ref/i32 during u`) and set (3, a Function value) are kept nowhere: neither is an Object Target value, handle or borrow
    // (design-t 5.3 (3)'s X side) nor Identical to the fresh handle's payload (case 1), so the handle place holds neither (15.6.4: storage
    // holds an argument only through a part that can hold its Type; M's ruling on the object arm). R2.6 had kept them as dev's over-retention.
    [Theory]
    [InlineData("func f<T, E>(x: uniq/T, y: E, ku: ref/i32 during u, set: (uniq/(rc/T) during u, E) -> ())\n    T is ObjectPayload", "store 0: own {0 Content, 1 Value}, reached {}, store 1: own {}, reached {0 Content, 1 Value}")]
    [InlineData("func f<T, E>(x: uniq/T, y: E, ka: ref/i32 during a, ku: ref/i32 during u, set: (uniq/(ref/T during a) during u, E) -> ())", "store 0: own {0 Content}, reached {}, store 1: own {}, reached {1 Value}")]
    [InlineData("contract PutRc<E>\n    Self is ObjectPayload\n    func put(slot: uniq/(rc/Self), r: E) -> ()\nfunc f<T, E>(x: uniq/T, y: E)\n    T is PutRc<E>", "store 0: own {0 Content, 1 Value}, reached {}, store 1: own {}, reached {0 Content, 1 Value}")]
    [InlineData("contract PutRc<E>\n    Self is ObjectPayload\n    func put(slot: ref/(rc/Self), r: E) -> ()\nfunc f<T, E>(x: uniq/T, y: E)\n    T is PutRc<E>", "store 0: own {0 Content}, reached {}, store 1: own {}, reached {0 Content, 1 Value}")]
    [InlineData("func f<T, E>(x: uniq/T, y: E, ku: ref/i32 during u, set: (uniq/(rc/Bx<raw/T>) during u, E) -> ())\n    T is ObjectPayload", "store 0: own {0 Content}, reached {}, store 1: own {}, reached {1 Value}")]
    public void AWriterOfAFreshValueOfTheTypeWritesItsStorage(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(HiddenWritableShapes + function + "\n    return\n"), "f"));

    // Q2's condition 4 (F's G935 rulings 73 C3, 76 D1; the reviewer's irvC3GrowWriterBad, labelled I first): a handed writer's parameter
    // whose storage is at Binding's Limit (N<T> grows through its raw Field from its first level) leaves the write test undecided, so f's
    // declared retention (no substitution: Instance checks no limit) is the Limit, never a
    // record that drops the write (before: store 0 kept nothing of y).
    [Fact]
    public void AWriteTestAtBindingsLimitIsTheLimit()
    {
        var c = Bind("struct N<X>\n    public var item: X\n    public var next: raw/N<(X, X)>\n" +
            "func f<T, E>(x: uniq/T, y: E, ku: ref/i32 during u, set: (uniq/N<T> during u, E) -> ()) -> ()\n    return\n");
        Assert.Equal("limit", Declared(c, "f"));
    }

    // SPEC 15.6.4 (the owner's O-435 (a); F's G935 rulings 78, 81; labels first in `...\front\notes\G935\r78\labels.txt`): an argument whose
    // Type states an Origin is retained only by a result or storage that as a whole may retain one of its Origins, a raw layer without an
    // Origin included (q's raw/u8 result, kept by Value at its own layer since raw-c B1a; before, rule A); pr's i32 result may retain none,
    // so it keeps nothing of p; an Origin-free input keeps its CanHold-alone row (O-364 (a) (2): f's result keeps v).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("func pr(p: (ref/i32 during a, i32)) -> i32 => p.1", "pr", "")]
    [InlineData("func q(p: (ref/i32 during a, raw/u8)) -> raw/u8 => p.1", "q", "result {0 Value}")]
    [InlineData("func f(v: i32) -> i32 => v", "f", "result {0 Value}")]
    public void AnOriginFreeResultKeepsNoArgumentWhoseTypeStatesAnOrigin(string function, string name, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), name));

    // SPEC 15.6.4 ("one that may retain any other Origin of an argument carries the argument's Loans where it can hold a value of its
    // Type, of a part it holds by value, or a borrow formed through it"; F's G935 ruling 81; labels first in
    // `...\front\notes\G935\r81\labels.txt`): R's Origin test is the result's or written storage's as a whole. mk2's result states s, an
    // Origin of v, so its u64 Err payload keeps v by Value (v.n, a part v holds by value), as mk3's keeps v.1 and putS's `*dst` v.n: the
    // calls of the Middle's pins rvResPartMixedBad, rvResTupMixedBad and rvwPartBuiltBad (MirBorrowsTest.Exposed on the one tree, I by
    // O-364 (a)). The test is the storage's whatever the order its positions are walked in (mk2o's result and putSo's `*dst` have the u64
    // before the Origin's element; F's G935 ruling 83, labels first in `...\front\notes\G935\r83\labels.md`) and reaches a nested position
    // (mk5's u64 in a Tuple in Option's payload). With no position for a part of v nothing is kept of it (mk2i: the exclusive Ok payload holds
    // nothing a read through v.r gives, O-843 (A), PLAN G2347); an Origin-free v keeps
    // CanHold alone (mk2f, O-364 (a) (2)); a result stating only an Origin the contract does not relate to p's keeps nothing of p (prb), and
    // pr's call in F's twin keeps nothing (O-435 (a)). Fails on ddfe08f7c: the three pins' calls keep v by Content only.
    [Theory]
    [InlineData(
        MixedHolder + "func mk2(x: uniq/i32 during s, v: RS during s) -> Result<uniq/i32 during s, u64> => .Err(v.n)\n" +
            "func rvResPartMixedBad(c: bool) -> u64\n    var kk: u8 = 1\n    let s = RS.init(r: kk@ref, n: 3)\n    var a: i32 = 0\n" +
            "    var res = mk2(a@uniq, s@move)\n    if c => res = .Err(5)\n    match res@move\n        .Ok(_) => return 0\n        .Err(let e)\n" +
            "            kk = 2\n            let k = e\n            return 0\n",
        "mk2",
        "result {0 Value, 1 Value}")]
    [InlineData(
        "func mk3(x: uniq/i32 during s, v: (ref/u8 during s, u64)) -> Result<uniq/i32 during s, u64> => .Err(v.1)\n" +
            "func rvResTupMixedBad(c: bool) -> u64\n    var kk: u8 = 1\n    let t: (ref/u8, u64) = (kk@ref, 3)\n    var a: i32 = 0\n" +
            "    var res = mk3(a@uniq, t)\n    if c => res = .Err(5)\n    match res@move\n        .Ok(_) => return 0\n        .Err(let e)\n" +
            "            kk = 2\n            let k = e\n            return 0\n",
        "mk3",
        "result {0 Value, 1 Value}")]
    [InlineData(
        MixedHolder + "func putS(dst: uniq/Result<uniq/i32 during s, u64>, v: RS during s) => ()\n" +
            "func rvwPartBuiltBad() -> u64\n    var kk: u8 = 1\n    let s = RS.init(r: kk@ref, n: 3)\n    var a: i32 = 0\n" +
            "    var res: Result<uniq/i32, u64> = .Ok(a@uniq)\n    putS(res@uniq, s@move)\n    match res@move\n        .Ok(_) => return 0\n" +
            "        .Err(let e)\n            kk = 2\n            let k = e\n            return 0\n",
        "putS",
        "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(
        MixedHolder + "func mk2o(x: uniq/i32 during s, v: RS during s) -> (u64, uniq/i32 during s) => $abort(\"x\")\n" +
            "func g() -> ()\n    var kk: u8 = 1\n    let s = RS.init(r: kk@ref, n: 3)\n    var a: i32 = 0\n    let res = mk2o(a@uniq, s@move)\n",
        "mk2o",
        "result {0 Value, 1 Value}")]
    [InlineData(
        MixedHolder + "func putSo(dst: uniq/(u64, uniq/i32 during s), v: RS during s) => ()\n" +
            "func g() -> ()\n    var kk: u8 = 1\n    let s = RS.init(r: kk@ref, n: 3)\n    var a: i32 = 0\n" +
            "    var res: (u64, uniq/i32) = (1, a@uniq)\n    putSo(res@uniq, s@move)\n",
        "putSo",
        "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(
        MixedHolder + "func mk5(x: uniq/i32 during s, v: RS during s) -> (uniq/i32 during s, Option<(u8, u64)>) => $abort(\"x\")\n" +
            "func g() -> ()\n    var kk: u8 = 1\n    let s = RS.init(r: kk@ref, n: 3)\n    var a: i32 = 0\n    let res = mk5(a@uniq, s@move)\n",
        "mk5",
        "result {0 Value, 1 Value}")]
    [InlineData(
        MixedHolder + "func mk2i(x: uniq/i32 during s, v: RS during s) -> Result<uniq/i32 during s, i8> => .Err(1)\n" +
            "func g() -> ()\n    var kk: u8 = 1\n    let s = RS.init(r: kk@ref, n: 3)\n    var a: i32 = 0\n    let res = mk2i(a@uniq, s@move)\n",
        "mk2i",
        "result {0 Value}")]
    [InlineData(
        "func mk2f(x: uniq/i32 during s, v: (u8, u64)) -> Result<uniq/i32 during s, u64> => .Err(v.1)\n" +
            "func g() -> ()\n    var a: i32 = 0\n    let res = mk2f(a@uniq, (1, 3))\n",
        "mk2f",
        "result {0 Value, 1 Value}")]
    [InlineData(
        "func prb(p: (ref/i32 during a, i32), y: ref/u8 during b) -> (ref/u8 during b, i32) => (y, p.1)\n" +
            "func g() -> ()\n    var x: i32 = 1\n    var z: u8 = 2\n    let t = prb((x@ref, 1), z@ref)\n",
        "prb",
        "result {1 Value}")]
    [InlineData(
        "struct RS {s}\n    public var r: ref/i32 during s\n    public var n: i32\n    public init(r: ref/i32 during s, n: i32)\n" +
            "        self.r = r\n        self.n = n\nfunc pr(p: (ref/i32 during a, i32)) -> i32 => p.1\nfunc r78PrTwinOk() -> i32\n" +
            "    var a: i32 = 1\n    var x: i32 = 2\n    let s = RS.init(r: a@ref, n: 3)\n    let n = s.n\n    let m = pr((x@ref, n))\n" +
            "    a = 2\n    return m\n",
        "pr",
        "")]
    public void AResultOrStorageThatMayRetainAnArgumentsOriginKeepsEveryPartItCanHold(string source, string callee, string expected)
        => Assert.Equal(expected, string.Join(" | ", Calls(Bind(source), callee)));

    // The same at a call: a Closure capturing the caller's T by move and passed by value, with a writer through `uniq/T` handed, keeps the
    // child in what the captured T hides; without the writer nothing. SPEC 15.6.4 reads set's signature as this call instantiates it, so set may write
    // through what is made of c, and c's storage then holds what a read through it gives (`0 Content`, its own already): the body cannot turn
    // an opaque C into `uniq/T` or E (8.2.3), but a function that it calls may (8.13.2, the owner's O-926 (K); DECISIONS R7-M480). set's own
    // entry is of a common Function Type, Owned (15.6.4's hidden-environment sentence; design-t 14.1 F2).
    [Fact]
    public void ACapturedAbstractPartHidesStorageTheCallMayWrite()
    {
        var c = Bind("func f<C, T, E>(c: C, y: E, set: (uniq/T, E) -> ()) -> ()\n    return\n" +
            "func g<T>(value: uniq/i32 during o, other: T, set: (uniq/T, uniq/i32 during o) -> ()) -> ()\n    var v = value@move\n" +
            "    let child: uniq/i32 during o = v\n    let c = func [other@move] () => ()\n    f(c@move, child@move, set@move)\n");
        Assert.Equal(["store 0: own {}, reached {0 Content, 1 Value}"], Calls(c, "f"));
        var unwritten = Bind("func f<C, E>(c: C, y: E) -> ()\n    return\n" +
            "func g<T>(value: uniq/i32 during o, other: T) -> ()\n    var v = value@move\n" +
            "    let child: uniq/i32 during o = v\n    let c = func [other@move] () => ()\n    f(c@move, child@move)\n");
        Assert.Equal([string.Empty], Calls(unwritten, "f"));
    }

    // The rule above at the raw source (DECISIONS BU-66, the owner's Q11 ruling of 2026-11-04): a raw layer an argument holds by value
    // without passing a shared layer, a Tuple element, a Type argument (an Option's payload) or one past an exclusive layer, is retained as
    // a raw argument is, by the argument's own value (R4-M154's grain), so `T.make`'s abstract result keeps it (fails before: no row; the
    // result stays untied until PLAN G264's S0); past an exclusive borrow, not at all (raw-c B1a: no raw source past a borrow; A2's
    // `0 Chain`, before `0 Value`); past a shared layer it is not (SPEC 5.2.1). A concrete nominal's stored Field is BU-66's part B (PLAN).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("Option<raw/u8>", "v", "result {0 Value}, untied")]
    [InlineData("(raw/u8, i32)", "v", "result {0 Value}, untied")]
    [InlineData("Array<raw/u8>", "v@move", "result {0 Value}, untied")]
    [InlineData("uniq/Option<raw/u8>", "v", "untied")]
    [InlineData("ref/(raw/u8)", "v", "untied")]
    public void AnAbstractResultHoldsARawLayerItsArgumentHoldsByValue(string type, string argument, string expected)
        => Assert.Equal([expected], Calls(Bind($"contract MakeO\n    func make(v: {type}) -> Self\nfunc g<T>(v: {type}) -> ()\n    T is MakeO\n    let t = T.make(v: {argument})\n"), "make"));

    // The raw sources through the hold walk's other arms (DECISIONS BU-66 at the raw source), each a sound over-approximation of the
    // wrapped pointer by the argument's own value: the generic wrapper whose handed `make` takes one (rule 3, Fills; its reached storage
    // keeps nothing, since MakeO hands no requirement with a Self receiver: SPEC 15.6.4, the owner's O-360 (a), PLAN G935) and a pair
    // layer admitting `raw`. A lent one keeps no raw argument (raw-c B1a removed R′,
    // which kept the raw arguments) and never a wrapped source (BU's ruling on part A).
    [Theory]
    [InlineData("func f<T>(dst: uniq/T, p: raw/u8)\n    T is MakeO\n    return", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("func f<s/T>(dst: uniq/(s/T), t: (raw/i32, i32))\n    s is raw or owner\n    return", "store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Value}")]
    [InlineData("func f(t: (raw/u8, i32), x: ref/(raw/u8)) -> Option<ref/(raw/u8) during x> => .None", "result {1 Value}")]
    public void TheHoldWalkKeepsARawLayerItsArgumentHoldsByValue(string function, string expected)
        => Assert.Equal(expected, Declared(Bind("contract MakeO\n    func make(v: Option<raw/u8>) -> Self\n" + function + "\n"), "f"));

    // SPEC 15.6 as S2-h4 states it (raw-c B1b; before, the design review's S2 and R-B2, DECISIONS R4-M116 item 5, ST-1's untie): a raw
    // pointer in an unstated Field or Case payload reaches no storage the body does not own, so a result that stores one, at
    // any depth of its stored content (`make`, `Hid.init`, an enum's payload), is not untied and
    // retains only the values its layers can hold (raw-c B1a; before, rule A), and neither is an input whose writable storage stores one
    // (`fill`'s `h`, store 0), where the call may write such a pointer (`h.p = Raw.allocate(1)`). A later `Raw.initialize(h.p, y@ref)`
    // stores through that unstated layer and retains nothing (SPEC 15's S2-h3; before, rule A). A shared input's referent is no writable
    // storage (`look`). The `static` Tuple element and the Field stating a slot went with C1b-2b (S1-h44: a raw layer states only `self`).
    [Fact]
    public void AStoredUnstatedRawLayerUntiesNothing()
    {
        var c = Bind(Hid + "func make(r: ref/i32 during a) -> Hid during a\n    let cell: raw/(ref/i32 during a) = Raw.allocate(1)\n    return Hid.init(r: r, p: cell)\n" +
            "func fill(h: uniq/Hid during a)\n    h.p = Raw.allocate(1)\nfunc look(h: ref/Hid during a) => ()\n" +
            "func hidden()\n    var y: i32 = 1\n    var v: i32 = 2\n    var h = make(v@ref)\n    fill(h@uniq)\n    unsafe => Raw.initialize(h.p, y@ref)\n" +
            "enum E\n    One(raw/u8)\n    Two(i32)\nfunc one() -> E => .Two(1)\n");
        Assert.Equal("result {0 Value}", Declared(c, "make"));
        Assert.Contains("result {0 Value, 1 Value}", Calls(c, "init"));
        Assert.Equal("store 0: own {0 Content}, reached {}", Declared(c, "fill"));
        Assert.Equal(["store 0: own {0 Content}, reached {}"], Calls(c, "fill"));
        Assert.Equal([string.Empty], Calls(c, "initialize"));
        Assert.Equal(string.Empty, Declared(c, "look"));
        Assert.Equal(string.Empty, Declared(c, "one"));
    }

    // SPEC 15.6.4, 5.7 Calls: a raw layer behind a borrow in the result is lent, not written, also where a Type argument supplies it,
    // and a Type argument has no Places of its own (SPEC 15.3.5; G416's D'), so the instantiated constructors plan as the concrete ones:
    // KG<raw/u8>.init's result as K.init's, not untied (the Middle's keeperGenericOk; statedGenericNoUseOk's stated Writer went with
    // C1b-2b, S1-h44). A Type argument a Field holds by value is written (PG<raw/u8>.init keeps `p`'s own value).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Fact]
    public void ATypeArgumentAddsNoLayerTheResultHolds()
    {
        var c = Bind("struct K {s}\n    public var r: uniq/(raw/u8) during s\n    public init(r: uniq/(raw/u8) during s) => self.r = r\n" +
            "struct KG<T> {s}\n    public var r: uniq/T during s\n    public init(r: uniq/T during s) => self.r = r\n" +
            "struct PG<T>\n    public var p: T\n    public init(p: T) => self.p = p@move\n" +
            "func make()\n    var a: raw/u8 = null\n    var b: raw/u8 = null\n" +
            "    let k = K.init(r: a@uniq)\n    let kg = KG.init(r: b@uniq)\n" +
            "    let pg = PG.init(p: a)\n");
        const string Lent = "result {0 Value}";
        Assert.Equal([Lent, Lent, "result {0 Value}"], Calls(c, "init"));
    }

    // SPEC 15.6.4, 5.7 (DECISIONS R4-M116 items 2 and 5, R-B2, BU-30; the G160-2c reviews' B1, R2, R4's F1 and B2): a value a call stores
    // at a writable position brings its whole Type (BU-1), so one walk reaches every layer below a hold, in a held struct's stored content
    // as at a position: an exclusive borrow (`S.r`, written as `s.r@follow = p`), a raw layer stepping Unstated (`R.q`, written
    // by `Raw.initialize(r.q, p)`, formed by `f -> R`), a shared one (`Sh.r`), an rc or arc
    // handle the call forms (`S.x`, alone or in an Option). A raw layer there stepping Unstated keeps only a value it can hold, nothing
    // past it (raw-c B1a; before, rule A), and one stepping Unstated unties nothing (raw-c B1b; before, it untied the output):
    // a direct referent (`uniq/(raw/i32)`) as an Option's payload, an allocated pointer in an rc's payload, a regular
    // recursive Type's own Field. A base is walked as the instance's substitution keeps it (DECISIONS BU-41): a raw layer its Type
    // argument supplies there states no Origin (S1-h44), Unstated as at a Field.
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("struct S {a}\n    public var r: uniq/(raw/i32) during a\nfunc f(s: uniq/S, p: raw/i32)\n    s.r@follow = p", "store 0: own {0 Content, 1 Value}, reached {1 Value}")]
    [InlineData("struct R\n    public var q: raw/(raw/i32)\nfunc f(r: uniq/R, p: raw/i32)\n    unsafe => Raw.initialize(r.q, p)", "store 0: own {1 Value}, reached {}")]
    [InlineData(
        "struct R\n    public var q: raw/(raw/i32)\n    public init(q: raw/(raw/i32)) => self.q = q\nfunc f(p: raw/i32) -> R\n    let cell: raw/(raw/i32) = Raw.allocate(1)\n    return R.init(q: cell)",
        "result {0 Value}")]
    [InlineData("struct Sh {a}\n    public var r: ref/(raw/i32) during a\nfunc f(s: uniq/Sh, p: raw/i32) => ()", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(Shared + "struct S\n    public var x: rc/Bx\nfunc f(s: uniq/S, p: raw/i32)\n    s.x = Bx.init(v: p)@rc", "store 0: own {1 Value}, reached {}")]
    [InlineData(Shared + "struct S\n    public var x: rc/Bx\nfunc f(s: uniq/S)\n    let q: raw/i32 = Raw.allocate(1)\n    s.x = Bx.init(v: q)@rc", "")]
    [InlineData(Shared + "struct S\n    public var x: rc/Bx\n    public init(x: rc/Bx) => self.x = x@move\nfunc f(p: raw/i32) -> S\n    return S.init(x: Bx.init(v: p)@rc)", "result {0 Value}")]
    [InlineData(
        Shared + "struct S\n    public var x: rc/Bx\n    public init(x: rc/Bx) => self.x = x@move\nfunc f() -> S\n    let q: raw/i32 = Raw.allocate(1)\n    return S.init(x: Bx.init(v: q)@rc)",
        "")]
    [InlineData(Shared + "struct S\n    public var x: arc/Bx\nfunc f(s: uniq/S, p: raw/i32)\n    s.x = Bx.init(v: p)@arc", "store 0: own {1 Value}, reached {}")]
    [InlineData(Shared + "struct S\n    public var x: Option<rc/Bx>\nfunc f(s: uniq/S, p: raw/i32) => ()", "store 0: own {1 Value}, reached {}")]
    [InlineData("struct G<T>\n    public var v: T\n    public var next: raw/G<T>\nfunc f(g: uniq/G<raw/i32>, p: raw/i32) => ()", "store 0: own {1 Value}, reached {}")]
    [InlineData("func f(p: uniq/(raw/i32))\n    p@follow = Raw.allocate(1)", "")]
    [InlineData("func f(p: uniq/Option<raw/i32>) => ()", "")]
    [InlineData(
        Derived + "func f(x: uniq/i32, d: uniq/Der<raw/i32>, p: raw/i32) => ()",
        "store 1: own {2 Value}, reached {}")]
    public void OneWalkReachesWhatACallMayWrite(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 15's S2-h2 (raw-c B1a; before, rule A: DECISIONS R4-M131, BU-40): a raw layer without an Origin that the call may write, in
    // its result (a nominal Type's Fields included) or in storage it writes through an argument, holds only the raw sources an argument
    // holds by value, each by Value (a Tuple's, an Option's, a struct's and a raw-of-raw argument's pointer, read through once), never one
    // past a borrow (`r`) or a value past an argument's raw layer (`slot`'s pointee). Before B1a it kept every argument with its chain and
    // every argument but the one written through by its own value.
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("func f(t: (raw/(raw/u8), i32)) -> raw/u8\n    unsafe => return *t.0", "result {0 Value}")]
    [InlineData("func f(o: Option<raw/(raw/u8)>) -> raw/u8 => null", "result {0 Value}")]
    [InlineData(Pp + "func f(s: Pp) -> raw/u8\n    unsafe => return *s.p", "result {0 Value}")]
    [InlineData(Pp + "func f(x: ref/i32, n: i32) -> Pp => Pp.init(p: null)", "")]
    [InlineData("func f(pp: raw/(raw/u8)) -> raw/u8\n    unsafe => return *pp", "result {0 Value}")]
    [InlineData("func f(r: ref/(raw/(raw/u8))) -> raw/u8\n    unsafe => return *r@follow", "")]
    [InlineData("func f(slot: raw/(raw/u8), p: raw/u8) => ()", "")]
    [InlineData(
        "func f(r: ref/i32, k: i32, slot: uniq/(raw/i32)) => ()",
        "")] // PLAN G935 (R; SPEC 5.7 Calls, 15.6.4's composition): the i32 past slot's raw layer admits k, also through the call's own pointer there.
    public void AnUnstatedLayerACallWritesHoldsOnlyWhatItCanHold(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 15.6.4 (DECISIONS BU-52): the storage a call writes through a by-value argument is what the exclusive layers and the raw layers
    // without an Origin it holds refer to, wherever the argument holds them: in a struct's Field, an enum's payload, an Array's element,
    // a Type argument's Field at the instance, or behind a `uniq` Field; a raw layer without an Origin there retains
    // nothing past it (raw-c B1a; before, rule A's rows, untied). Past a shared
    // layer the call writes nothing (SPEC 5.2.1), so a `ref/(raw/u8)` Field gives no row.
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData(Pp + "func f(s: Pp, q: raw/u8)\n    unsafe => *s.p = q", "")]
    [InlineData(Pp + "func f(o: Option<Pp>, q: raw/u8) => ()", "")]
    [InlineData(Pp + "func f(a: Array<Pp>, q: raw/u8) => ()", "")]
    [InlineData(Box + Pp + "func f(b: B<Pp>, q: raw/u8) => ()", "")]
    [InlineData(
        "struct WU {a}\n    public var r: uniq/(raw/u8) during a\nfunc f(x: WU during a, q: raw/u8) => x.r@follow = q",
        "store 0: own {1 Value}, reached {}")]
    [InlineData("struct RU {a}\n    public var r: ref/(raw/u8) during a\nfunc f(x: RU during a, q: raw/u8) => ()", "")]
    public void AByValueArgumentsLayersAreStorageTheCallWrites(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 15.6.4 ("including callee cleanup"), 16.3.1 (DECISIONS BU-52, BU-47): a callee that destroys a by-value argument runs its drop
    // over that argument, which writes only into the storage the call writes through it, so the call's rows include the drop's. Writer's
    // drop stores through its unstated raw Field, which a by-value argument's call writes no storage through, so a consuming call of a
    // Writer, concrete and generic, retains nothing (SPEC 15's S2-h3, raw-c B1a; before, rule A gave it the drop's `0 Chain` row).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Fact]
    public void AConsumingCallRetainsItsArgumentsCleanup()
    {
        var c = Bind(Writer + "func consumeW(x: Writer) => ()\nfunc consume<T>(x: T) => ()\nfunc at(w: Writer, v: Writer)\n    consumeW(w@move)\n    consume(v@move)\n");
        var drop = Show(c.Types.OwnRetains(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.IsDestructor).SymbolOf()!));
        Assert.Equal(string.Empty, drop);
        Assert.Equal([string.Empty, string.Empty], [.. Calls(c, "consumeW"), .. Calls(c, "consume")]);
    }

    // SPEC 15's S2-h2 (raw-c B1a removed R′, which kept the raw arguments; DECISIONS R4-M131, BU-40): a raw layer without an Origin
    // behind a borrow in the result, a Slice's elements included, is lent, not written: it keeps no raw argument and unties nothing. `x`,
    // whose value the result `ref/(raw/u8)` cannot hold, keeps its Content there (DECISIONS R4-M154); a borrowed `t` its Value.
    [Theory]
    [InlineData(
        "func f(p: raw/(raw/u8), x: ref/i32) -> ref/(raw/u8) during x\n    unsafe => return (*p)@ref",
        "result {1 Content}")]
    [InlineData("func f(t: ref/(raw/u8, i32)) -> ref/(raw/u8) during t => t.0@ref", "result {0 Value}")]
    [InlineData("func f(p: raw/u8, t: ref/(raw/u8, i32)) -> Option<ref/(raw/u8) during t> => .None", "result {1 Value}")]
    public void ALentLayerKeepsNoRawArgument(string function, string expected)
        => Assert.Equal(expected, Declared(Bind(function + "\n"), "f"));

    // SPEC 15's S2-h2 and S2-h3 (raw-c B1a removed the transfer narrowing with rule A), 22.2.3, 15.7, 4.9.6: a published operation that
    // transfers values keeps nothing past a raw layer without an Origin, and at such a layer of its own output only a value the layer
    // can hold: an Iterator's `next` (a user Iterator, a LendingIterator-only one, the library's owning adapter), Array's `pop`,
    // Dictionary's `remove` and a user `pop` keep no argument; by SPEC 15.7's identity rule (a target's old value moves, keeping what a
    // read through the target carries), `exchange`'s result keeps its target's Chain and its target `with`'s own value, and each `swap`
    // target keeps the other's Chain; a 4.9 operation's element storage keeps, of its arguments other than the receiver, only the added
    // values (`insert`'s value, `appendAll`'s Array), no index, key, predicate or Slice of copies; construction keeps `repeating`'s own
    // value. `exchange` over a borrow keeps its rows unchanged, not read against 15.7 here: its result's `1 Value` is a pre-existing open
    // issue (RC-F33 item 5). A 4.9
    // operation forms no row and unties nothing at an output it does not write (SPEC 4.9.6's complete published effect; PLAN G255's C4;
    // DECISIONS BU-52): an added `raw/(raw/u8)`'s pointee, a struct's Field and an enum's payload added by value (`append`,
    // `insertOrReplace`) (fail-before: `store 1: own {}, reached {} untied`, an untied pointer for what the added value addresses; before
    // C4, `0 Chain store 1`); `exchange`'s `with` is no output at all (KimiLibraryCatalog.NoStore, SPEC 15.7;
    // IntrinsicsRetainAsTheirDeclarationsSay). A 4.9 operation writes its receiver's store only in the storage the receiver refers to
    // (`referent store 0`, DECISIONS BU-42); construction, `exchange`, `swap`, an Iterator's `next` and a user `trade` or `pop` have no
    // such store. `trade<T>(a: uniq/T, b: uniq/T)`, a user twin of `swap`, follows its declared signature (PLAN G935, the owner's O-360
    // (a); SPEC states rows only for the published operation): a's referent, storage of trade's own T, keeps what a read through b gives, a
    // T (Content); b's own value, a `uniq/T`, is no T, and T's binding's raw layer adds no reach, so no Chain row and no untied store
    // (relabelled from rule A's rows).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("var x: raw/u8 = null\nvar y: raw/u8 = null\nKimi.Intrinsics.swap(x@uniq, y@uniq)\n", "swap", "store 0: own {1 Chain}, reached {}, store 1: own {0 Chain}, reached {}")] // SPEC 15.7's identity rule: each target takes the other's old value (Chain).
    [InlineData(
        "func trade<T>(a: uniq/T, b: uniq/T) => ()\nvar x: raw/u8 = null\nvar y: raw/u8 = null\ntrade(x@uniq, y@uniq)\n",
        "trade",
        "store 0: own {1 Content}, reached {}, store 1: own {0 Content}, reached {}")]
    [InlineData("var x: raw/u8 = null\nlet old = Kimi.Intrinsics.exchange(x@uniq, with: null)\n", "exchange", "result {0 Chain}, store 0: own {1 Value}, reached {}")] // SPEC 15.7's identity rule: the result is the target's old value (Chain); no untie (S2-h4).
    [InlineData("var x: raw/i32 = null\nlet old = Kimi.Intrinsics.exchange(x@uniq, with: null)\n", "exchange", "result {0 Chain}, store 0: own {1 Value}, reached {}")] // SPEC 15.7's identity rule, over `raw/i32`; no untie (S2-h4).
    [InlineData("var a = 1\nvar b = 2\nvar x = a@ref\nlet old = Kimi.Intrinsics.exchange(x@uniq, with: b@ref)\n", "exchange", "result {0 Content, 1 Value}, store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData("var a: Array<raw/u8> = [null]\nlet x = a.pop()\n", "pop", "referent store 0")]
    [InlineData(
        RawStack + "var s = RawStack.init(items: [null])\nlet x = s.pop()\n",
        "pop",
        "referent store 0 | ")]
    [InlineData("var d: Dictionary<i32, raw/u8> = [:]\nlet k = 1\nlet x = d.remove(k@ref)\n", "remove", "referent store 0")]
    [InlineData("var a: Array<raw/u8> = []\na.insert(0, null)\n", "insert", "store 0: own {2 Value}, reached {}, referent store 0")]
    [InlineData("var a: Array<raw/(raw/u8)> = []\nvar h: raw/u8 = null\na.append(h@raw)\n", "append", "store 0: own {1 Value}, reached {}, referent store 0")]
    [InlineData(Pp + "var a: Array<Pp> = []\na.append(Pp.init(p: null))\n", "append", "store 0: own {1 Value}, reached {}, referent store 0")]
    [InlineData(
        "enum E\n    A(raw/(raw/u8))\n    B\nvar d: Dictionary<i32, E> = [:]\nlet old = d.insertOrReplace(1, .A(null))\n",
        "insertOrReplace",
        "result {2 Value}, store 0: own {1 Value, 2 Value}, reached {}, referent store 0")]
    [InlineData(
        "var x: raw/(raw/u8) = null\nlet old = Kimi.Intrinsics.exchange(x@uniq, with: null)\n",
        "exchange",
        "result {0 Chain}, store 0: own {1 Value}, reached {}")] // SPEC 15.7's identity rule: the result is the target's old value (Chain); no untie (S2-h4).
    [InlineData("var a: Array<raw/u8> = []\nvar b: Array<raw/u8> = [null]\na.appendAll(b@move)\n", "appendAll", "store 0: own {1 Value}, reached {}, referent store 0")]
    [InlineData("var a: Array<raw/u8> = []\nlet b: Array<raw/u8> = [null]\na.appendCopies(b.slice())\n", "appendCopies", "referent store 0")]
    [InlineData("var a: Array<raw/u8> = [null]\nvar bias = 1\nlet b = bias@ref\na.sort(by: func (x, y) => b@follow)\n", "sort", "referent store 0")]
    [InlineData("let a = Array<raw/u8>.init(repeating: null, count: 2)\n", "initRepeating", "result {0 Value}")]
    [InlineData("let a = Array<(raw/u8, i32)>.init(repeating: (null, 1), count: 2)\n", "initRepeating", "result {0 Value}")]
    [InlineData("let a = Array<raw/u8>.init(capacity: 2)\n", "initCapacity", "")]
    [InlineData(RawIt + "var it = RawIt.init(items: [null])\nlet x = it.next()\n", "next", "")]
    [InlineData(RawLend + "var it = RawLend.init(items: [null])\nlet x = it.next()\n", "next", "")]
    [InlineData("let a: Array<raw/u8> = [null]\nvar it = Iteration.owning(a@move.intoIterator())\nlet x = it.next()\n", "next", "")]
    [InlineData("let a: Array<raw/u8> = [null]\nvar it = a.iterate()\nlet x = it.next()\n", "next", "result {0 Content}, store 0: own {0 Content}, reached {}")]
    public void TransferOperationsKeepNothingPastARawLayer(string source, string callee, string expected)
        => Assert.Equal(expected, string.Join(" | ", Calls(Bind(source), callee)));

    // SPEC 15's S2-h2 and S2-h3 (raw-c B1a): a raw layer stating no Origin is no borrow, in an argument or in what may retain it, so a
    // call publishes no row from one; a result or storage holds a value through a raw layer only at an owning raw layer's pointee. The
    // first two rows fail until B1a, and their targets are B1d §5's claims written as cells (P1b confirms the exact cells); the other
    // rows hold on A2's head and after B1a. A2-head cells: `next` over raw/u64 "result {0 Content}, store 0: own {0 Chain}, reached
    // {0 Chain} untied"; `take` "store 0: own {0 Chain, 1 Value Chain}, reached {} untied, store 1: own {0 Value Chain, 1 Chain},
    // reached {} untied".
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("var zs: Array<raw/u64> = [null]\nvar it = zs.iterateUniq()\nlet o = it.next()\n", "next", "result {0 Content}, store 0: own {0 Content}, reached {}")] // V: no rule-A row for the receiver, and no untie (S2-h4).
    [InlineData("func take(src: uniq/(raw/u8), dst: uniq/(raw/u8)) => ()\nfunc f(y: uniq/i32)\n    let w = y@follow@ref\n    var a: raw/u8 = w@raw@raw/u8\n    var b: raw/u8 = null\n    take(a@uniq, b@uniq)\n", "take", "")] // V (adv4): no row for src; no sentence retains a raw value past a borrow.
    [InlineData("var zs: Array<u64> = [0]\nvar it = zs.iterateUniq()\nlet o = it.next()\n", "next", "result {0 Content}, store 0: own {0 Content}, reached {}")] // The control: no raw layer.
    [InlineData("func store(slot: uniq/(raw/u8), value: raw/u8) => ()\nfunc f(y: uniq/i32)\n    let w = y@follow@ref\n    var s: raw/u8 = null\n    store(s@uniq, w@raw@raw/u8)\n", "store", "store 0: own {1 Value}, reached {}")] // adv2, I until A3a: Value at slot's referent (B1d §5); rule A's Chains go.
    [InlineData("func get(h: (raw/u8, i32), r: ref/(raw/u8) during a) -> ref/(raw/u8) during a => r\nfunc f(y: uniq/i32)\n    let w = y@follow@ref\n    var cell: raw/u8 = null\n    let res = get((w@raw@raw/u8, 0), cell@ref)\n", "get", "result {1 Value}")] // rc-lent, V: no row for h.
    [InlineData("func pick<T>(p: ref/(ref/T during b)) -> T\n    T is Copy\n    return p@follow@follow@copy\nfunc g()\n    var z: Array<i32> = [1]\n    let a = z@ref\n    let b = a@ref\n    let r = pick<ref/Array<i32>>(p: b@ref)\n", "pick", "result {0 Chain}")] // pick, I: a Chain for p (input 0).
    public void ARawLayerStatingNoOriginPublishesNoRow(string source, string callee, string expected)
        => Assert.Equal(expected, string.Join(" | ", Calls(Bind(source), callee)));

    // SPEC 15.6.4's abstract-storage sentence (PLAN G935 c3-4; the Middle's C-370): an output states whether it was read in the callee's
    // terms (OutputRetention.Kept), the mode TyCtxt.EntryType reads: a callee whose rows its declared signature gives (`trade`); not a
    // published transfer operation, whose rows SPEC states (`swap`), nor a by-value input that is the kept Type itself, read
    // instantiated (`takeT`'s x). Bound to a Scalar, `trade`'s T can carry no Loan or address, so its storages keep no read and its
    // outputs no entry (the owner's C-527 Q1 (a); before it, "0 kept, 1 kept" whatever the binding).
    [Theory]
    [InlineData("func trade<T>(a: uniq/T, b: uniq/T) => ()\nvar x: raw/u8 = null\nvar y: raw/u8 = null\ntrade(x@uniq, y@uniq)\n", "trade", "0 kept, 1 kept")]
    [InlineData("func trade<T>(a: uniq/T, b: uniq/T) => ()\nvar x: u64 = 0\nvar y: u64 = 0\ntrade(x@uniq, y@uniq)\n", "trade", "")]
    [InlineData("var x: raw/u8 = null\nvar y: raw/u8 = null\nKimi.Intrinsics.swap(x@uniq, y@uniq)\n", "swap", "0 shown, 1 shown")]
    [InlineData("func takeT<T>(x: T, value: raw/u8) => ()\nvar c: raw/u8 = null\nvar v: raw/u8 = null\ntakeT(c@uniq, v)\n", "takeT", "0 shown")]
    public void AnOutputStatesWhetherItWasReadInTheCalleesTerms(string source, string callee, string expected)
        => Assert.Equal(expected, string.Join(" | ", Retentions(Bind(source), callee).Select(static x => string.Join(", ", x.Retention.Writes.ToArray().Select(static w => $"{w.Output} {(w.Kept is null ? "shown" : "kept")}")))));

    // SPEC 15.6.4 (PLAN G935 c3-4; the Middle's C-370; F's ruling 25): TyCtxt.EntryType names the Reached entry of the storage at a
    // parameter key: the callee's own kept T where the output was read in its terms (the storage past slot's two layers is storage of
    // f's T, and its entry holds value, a T), the storage's instantiated Type for a callee that writes the Type itself.
    [Theory]
    [InlineData("func f<T>(slot: uniq/(uniq/T during a), value: T) => ()\n", "T")]
    [InlineData("func f(slot: uniq/(uniq/(raw/u8) during a), value: raw/u8) => ()\n", "raw/u8")]
    public void AStoragesEntryIsNamedInTheCalleesTerms(string callee, string expected)
    {
        var c = Bind(callee + "func g(x: uniq/(uniq/(raw/u8) during a), v: raw/u8)\n    f(x, v)\n");
        var (call, retention) = Retentions(c, "f").Single();
        var written = retention.Writes.ToArray().Single(static x => x.Output == 0);
        var input = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "g").Parameters[0].Type.TypeOf()!;
        var key = c.Types.ParameterKey(call.Target, 0, input);
        var into = new List<OwnLayer>();
        for (var i = 0; i < 2; i++)
        {
            into.Clear();
            Assert.True(c.Types.OwnLayers(key, [], into));
            key = into.Single().Past; // Past slot's two layers: the storage value may be kept in.
        }

        var entry = c.Types.EntryType(written, key).Type!;
        Assert.Equal(expected, Binding.DiagnosticTypeName(entry));
        Assert.Contains(written.Reached.ToArray(), x => ReferenceEquals(x.Type, entry) && (x.Retention.Kinds[1] & RetentionKind.Value) != 0);
    }

    // SPEC 15.6.4 (PLAN G935 c3-4; the Middle's C-370): the part of a mixed storage that is the callee's kept T has its own entry,
    // which TyCtxt.EntryType names at a key of T (value's), beside the entry of the storage holding it: `(T, u64)` past slot's
    // layers keeps an input of T in the T entry.
    [Fact]
    public void AMixedStoragesKeptPartHasItsOwnEntry()
    {
        var c = Bind("func f<T>(slot: uniq/(uniq/(T, u64) during a), value: T) => ()\nfunc g(x: uniq/(uniq/(raw/u8, u64) during a), v: raw/u8)\n    f(x, v)\n");
        var (call, retention) = Retentions(c, "f").Single();
        var written = retention.Writes.ToArray().Single(static x => x.Output == 0);
        var inputs = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "g").Parameters;
        var key = c.Types.ParameterKey(call.Target, 0, inputs[0].Type.TypeOf()!);
        var into = new List<OwnLayer>();
        for (var i = 0; i < 2; i++)
        {
            into.Clear();
            Assert.True(c.Types.OwnLayers(key, [], into));
            key = into.Single().Past; // Past slot's two layers: the Tuple.
        }

        var (whole, part) = (c.Types.EntryType(written, key).Type!, c.Types.EntryType(written, c.Types.ParameterKey(call.Target, 1, inputs[1].Type.TypeOf()!)).Type!);
        Assert.Equal("T", Binding.DiagnosticTypeName(part));
        Assert.NotSame(whole, part);
        Assert.Contains(written.Reached.ToArray(), x => ReferenceEquals(x.Type, part) && (x.Retention.Kinds[1] & RetentionKind.Value) != 0);
        Assert.Contains(written.Reached.ToArray(), x => ReferenceEquals(x.Type, whole));
    }

    // OutputRetention's contract (PLAN G935 c3-4, the C-370 design's property (i)): a call has no OutputRetention for an output none
    // of whose storages retains anything: the storage written through p never keeps p's own value, and nothing else is passed.
    [Fact]
    public void AnOutputThatRetainsNothingHasNoRecord()
        => Assert.Equal([string.Empty], Calls(Bind("func f<T>(p: raw/T) => ()\nvar c: u8 = 0\nf(c@raw)\n"), "f"));

    // OutputRetention's contract (PLAN G935 c3-4, the design review's C3; the C-370 design's property (ii)): a kept Type's entry and
    // an instantiated Type's are one entry where the call's Subst names the callee's own Types: f calling itself, with
    // T := T, has one entry for the storage of T, and it holds the T input.
    [Fact]
    public void ACallNamingTheCalleesOwnTypeHasOneEntryForItsStorage()
    {
        var c = Bind("func f<T>(slot: uniq/(uniq/T during a), value: T)\n    f(slot, value@move)\n    return\n");
        var written = Retentions(c, "f").Single().Retention.Writes.ToArray().Single(static x => x.Output == 0);
        Assert.NotNull(written.Kept);
        var entry = Assert.Single(written.Reached.ToArray(), static x => x.Type is { } type && Binding.DiagnosticTypeName(type) == "T");
        Assert.NotEqual(RetentionKind.None, entry.Retention.Kinds[1] & RetentionKind.Value);
    }

    // SPEC 4.9.6, 15.6.4 (DECISIONS BU-42, PLAN G255's C3): an operation of SPEC 4.6 to 4.9 writes the store at its receiver, an
    // exclusive borrow, only in the storage the receiver refers to (CallRetention.ReferentStores, `referent store j`), by declaring
    // identity whatever its element Type: an Array holding no raw layer (`Array<ref/i32>`; `Array<uniq/(ref/i32)>`, whose added input
    // is no store, SPEC 4.9.6, DECISIONS R7-M165: before it, `store 1: own {0 Content, 1 Content}, reached {}`), one whose element's
    // `drop` writes through a raw layer (`Array<Writer>`, `Array<raw/Writer>`: the destruction is the callers' to compose, A5's guard),
    // Array `swap`, a 4.6 to 4.8 operation (Slice
    // `iterateUniq`, UniqSlice `sliceUniq` after Array's and `indexUniq`, ResolvedRange `iterateUniq`, whose contract has no row) and the
    // fixed array's (`sliceUniq`, `iterateUniq`, `tryGetPairUniq`). None where the receiver is no exclusive borrow (Array `slice`, a
    // shared one; `intoIterator`, by value, though its elements' pointees are a store) or the callee no such operation (SliceIterator's
    // `next`). Fail-before: no row prints it. A `sliceUniq` receiver holds its raw elements past its exclusive borrow; the result's raw
    // layer states no Origin, so it keeps the receiver's Value only (the rows below). An iterator holds its raw elements only lent (a
    // Slice's elements; UniqRemainder's `raw/E` and Loan), so `iterateUniq`'s result is not untied (SPEC 15.6.4; its Type argument has
    // no Places, PLAN G935's untied trace).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("var a: Array<ref/i32> = []\nvar x = 1\na.append(x@ref)\n", "append", "store 0: own {0 Content, 1 Value}, reached {}, referent store 0")]
    [InlineData(
        "var a: Array<uniq/(ref/i32)> = []\nvar x = 1\nvar r = x@ref\na.append(r@uniq)\n",
        "append",
        "store 0: own {0 Content, 1 Value}, reached {0 Content, 1 Content}, referent store 0")]
    [InlineData(Writer + "var a: Array<Writer> = []\na.clear()\n", "clear", "referent store 0")]
    [InlineData(Writer + "var a: Array<raw/Writer> = []\na.clear()\n", "clear", "referent store 0")]
    [InlineData("var a: Array<raw/u8> = [null]\na.swap(0, 0)\n", "swap", "referent store 0")]
    [InlineData(
        "let a: Array<raw/u8> = [null]\nvar s = a.slice()\nlet it = s.iterateUniq()\n",
        "iterateUniq",
        "result {0 Content}, store 0: own {0 Content}, reached {}, referent store 0")]
    // RC-F70, S2-h2 (raw-c L1b-u; before `0 Value Chain`): `UniqSlice.storage` states no Origin, so the result retains nothing past
    // its `raw/u8` elements; the array's Loan stays through `UniqSlice.loan`.
    [InlineData(
        "var a: Array<raw/u8> = [null]\nvar s = a.sliceUniq()\nlet t = s.sliceUniq()\n",
        "sliceUniq",
        "result {0 Value}, referent store 0 | result {0 Value}, store 0: own {0 Content}, reached {}, referent store 0")]
    [InlineData(
        "var a: Array<raw/u8> = [null]\nvar s = a.sliceUniq()\nlet t = s.indexUniq(0)\n",
        "indexUniq",
        "result {0 Value}, store 0: own {0 Content}, reached {}, referent store 0")]
    [InlineData("var r = (0..2).resolve(5)\nlet it = r.iterateUniq()\n", "iterateUniq", "referent store 0")]
    // RC-F70, S2-h2 (raw-c L1b-u; before `0 Value Chain`): as above, through `UniqSlice.storage` and `UniqSlice.loan`.
    [InlineData("var f: [2 of raw/u8] = [null, null]\nlet s = f.sliceUniq()\n", "sliceUniq", "result {0 Value}, referent store 0")]
    // RC-F70, S2-h2 (raw-c L1b-u; before `0 Value Chain`): `UniqRemainder.storage` (`ArrayUniqIterator.state`) states no Origin, so
    // the result retains nothing past its `raw/u8` elements; the array's Loan stays through `UniqRemainder.loan`.
    [InlineData(
        "var f: [2 of raw/u8] = [null, null]\nfor _ in f@uniq => _ = 0\n",
        "iterateUniq",
        "result {0 Value}, referent store 0")]
    [InlineData(
        "var f: [2 of raw/u8] = [null, null]\nlet p = f.tryGetPairUniq(first: 0, second: 1)\n",
        "tryGetPairUniq",
        "result {0 Value}, referent store 0")]
    [InlineData("let a: Array<raw/u8> = [null]\nlet s = a.slice()\n", "slice", "result {0 Value}")]
    [InlineData(
        "let a: Array<raw/(raw/u8)> = [null]\nlet it = a@move.intoIterator()\n",
        "intoIterator",
        "result {0 Value}")]
    [InlineData("let a: Array<raw/u8> = [null]\nvar it = a.slice().iterate()\nlet x = it.next()\n", "next", "result {0 Content}, store 0: own {0 Content}, reached {}")]
    public void AnOperationWritesItsBorrowedReceiversStoreOnlyInItsReferent(string source, string callee, string expected)
        => Assert.Equal(expected, string.Join(" | ", Calls(Bind(source), callee)));

    // SPEC 15.6.4, 16.3.1 (DECISIONS BU-47; PLAN G264's U0): a destruction retains as a call of each `drop` it runs, whose `self` is a
    // `uniq/Self` receiver referring to the destroyed layer, so a drop's contract has that receiver at input 0, though it declares no
    // parameter, and retains as its twin, a method over `self: uniq/Self` with the same body, declared and at an instance (the twin's call
    // there): Writer's write through its unstated raw Fields (nothing: no row past them, raw-c B1a, and no untie, raw-c B1b), HRD's
    // through a borrow Field (Content), and the generic `Holder<T>` declared (the receiver's Content, which its T may hold) and at `i32`
    // (none). The receiver has
    // no Value row: no caller names its Origin. Fail-before: no row.
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData(Writer + Flush + "func at(h: uniq/Writer) => h.flush()\n", "", "")]
    [InlineData(Hrd + "func at(h: uniq/HRD) => h.flush()\n", "store 0: own {0 Content}, reached {0 Content}", "store 0: own {0 Content}, reached {0 Content}")]
    [InlineData(Holder + "func at(h: uniq/Holder<i32>) => h.flush()\n", "store 0: own {0 Content}, reached {}", "")]
    public void ADropRetainsAsACallOverItsDestructionReceiver(string source, string declared, string instance)
    {
        var c = Bind(source);
        var drop = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.IsDestructor).SymbolOf()!;
        var at = Function(c, "at").SymbolOf()!;
        var layer = c.Types.Signature(at, null, 0, out _)!.Components[0];
        Assert.Equal((declared, declared), (Show(c.Types.OwnRetains(drop)), Declared(c, "flush")));
        Assert.Equal((instance, instance), (Show(c.Types.Retains(drop, c.Types.Synthesized(drop, layer, [], []), at, [])), Calls(c, "flush").Single()));
    }

    // SPEC 15.6.4, 16.3.1 (DECISIONS BU-47): the library's drops retain over their destruction receivers as their contracts say: the owning
    // iterators store through the raw handles their receivers' storage holds (Content), HeapBuffer's release nothing; none
    // has a Value row. Fail-before: no row.
    [Fact]
    public void LibraryDropsRetainOverTheirReceivers()
    {
        var c = Bind(string.Empty);
        var drops = KotoTree.Walk(c.Library.Kotonoha.RootKoto).OfType<FunctionKoto>().Where(static x => x.IsDestructor)
            .Select(x => $"{x.Parent!.SymbolOf(c)!.Name}: {Show(c.Types.OwnRetains(x.SymbolOf(c)!))}");
        Assert.Equal(
            ["ArrayOwningIterator: store 0: own {0 Content}, reached {}", "DictionaryOwnedRemainder: store 0: own {0 Content}, reached {}", "FixedOwnedRemainder: store 0: own {0 Content}, reached {}", "HeapBuffer: "],
            drops);
    }

    // SPEC 16.3.3, 15.6.4 (DECISIONS BU-47, R4-M52): an erased destruction, of a part whose `drop` the destruction walk cannot see, retains
    // as the erased call `(uniq/P) -> ()` over its destruction receiver, as its twin does, a Callable-bounded value of that signature called
    // on the part: an open struct and an object handle of it through their unstated raw Fields (nothing: no row past them, raw-c B1a,
    // and no untie, raw-c B1b), an abstract part in its generic body by its carrier (Content), a Function value's environment and a
    // Field-less open struct by nothing
    // (R4-M131's open item), each composed at its destruction, memoized per part and scope. The twin's call has its callee's call receiver
    // at input 0 (SPEC 15.6.4, 8.10; PLAN G2296), so the part is its input 1, with the destruction's rows; the receiver `ref/F` states no
    // Origin, so it is an Origin-free source (R), matched wherever F's abstract referent or the part's T can hold it (0 Value).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Fact]
    public void AnErasedDestructionRetainsAsTheErasedCall()
    {
        var c = Bind(ErasedParts);
        string[] expected = [string.Empty, string.Empty, "store 0: own {0 Content}, reached {0 Content}", string.Empty, string.Empty];
        var receiver = "store 0: own {}, reached {0 Value}";
        Assert.Equal([receiver, receiver, "store 0: own {}, reached {0 Value, 1 Content}, store 1: own {0 Value, 1 Content}, reached {0 Value, 1 Content}", receiver, receiver], ValueCalls(c));
        var parts = new[] { "callWB", "callOWB", "callT", "callFn", "callNB" }.Select(x => Function(c, x).SymbolOf()!)
            .Select(x => (Part: c.Types.Signature(x, null, 0, out _)!.Components[0], Definition: x)).ToArray();
        Assert.Equal(expected, parts.Select(x => Show(c.Types.RetainsErasedDestruction(x.Part, x.Definition, []))));
        Assert.All(parts, x => Assert.True(c.Types.RetainsErasedDestruction(x.Part, x.Definition, []).Composes));
        Assert.Same(c.Types.RetainsErasedDestruction(parts[2].Part, parts[2].Definition, []), c.Types.RetainsErasedDestruction(parts[2].Part, parts[2].Definition, []));
    }

    // SPEC 16.3.3, 15.6.4 (DECISIONS R4-M52, BU-47, BU-297): an erased destruction's receiver key (TyCtxt.ErasedReceiverKey) lists, past
    // its receiver borrow, P first as one Abstract part kept as Erase(P), then the records its unmarked twin (DestructionReceiverKey) lists
    // there, their Past keys included; nothing on the unmarked key is Hidden. Fail-before: no ErasedReceiverKey.
    [Theory]
    [InlineData("callWB", "Exclusive shown | Abstract kept, Address shown, Address shown")]
    [InlineData("callNB", "Exclusive shown | Abstract kept")]
    [InlineData("callFn", "Exclusive shown | Abstract kept, Erased shown")]
    [InlineData("callT", "Exclusive shown | Abstract kept, Abstract shown")]
    public void AnErasedReceiverKeyHoldsItsPartAsOneAbstractPart(string function, string expected)
    {
        var c = Bind(ErasedParts);
        var part = c.Types.Signature(Function(c, function).SymbolOf()!, null, 0, out _)!.Components[0];
        var (marked, plain) = (c.Types.ErasedReceiverKey(part), c.Types.DestructionReceiverKey(part));
        var (markedRoot, plainRoot) = (Layers(c, marked), Layers(c, plain));
        var (markedPast, plainPast) = (Layers(c, markedRoot.Single().Past), Layers(c, plainRoot.Single().Past));
        Assert.Equal(expected, $"{Steps(markedRoot)} | {Steps(markedPast)}");
        Assert.Same(c.Types.Erase(part), markedPast[0].Kept);
        Assert.Equal(plainPast, markedPast.Skip(1));
        Assert.DoesNotContain(plainRoot.Concat(plainPast), static x => x.Hidden);
    }

    // SPEC 15.3.5, 15.6.4 (the G160-2c reviews' R1 and R4's B1): a Type whose storage grows through an indirection (a raw pointer, an
    // exclusive borrow, an object handle) has storage no preparation completes (DECISIONS BU-12's limits), so a contract whose hold walk
    // reaches it is CallRetention.Limit, for an input and a result alike, never an unbounded walk.
    [Theory]
    [InlineData("struct G<T>\n    public var v: T\n    public var next: raw/G<(T, T)>\nfunc f(g: uniq/G<i32>, p: raw/i32) => ()")]
    [InlineData("struct G<T>\n    public var next: raw/G<Option<T>>\n    public var v: i32\nfunc f(g: uniq/G<i32>) => ()")]
    [InlineData("struct G<T> {a}\n    public var next: uniq/(G<Option<T>> during a) during a\n    public var v: i32\nfunc f(g: uniq/G<i32>) => ()")]
    [InlineData("struct G<T>\n    public var next: raw/G<Option<T>>\n    public var v: i32\n    public init(v: i32)\n        self.next = null\n        self.v = v\nfunc f() -> G<i32> => G<i32>.init(v: 1)")]
    [InlineData("struct B<T>\n    public var v: T\n    public var next: Option<obj/B<(T, T)>>\nfunc f(g: uniq/B<i32>, p: raw/i32) => ()")]
    public void AGrowingStoredTypeIsALimit(string function)
        => Assert.Equal("limit", Declared(Bind(function + "\n"), "f"));

    // SPEC 23.1.2, 15.6.4 (G240; DECISIONS BU-36): storage whose part Binding did not bind (a Field or Case payload Type that failed,
    // inline, through a handle, in an instance or a Type argument, or an Origin that did not bind) is Rejected storage, no limit: the part
    // holds nothing, and the call keeps the rows that hold whatever it is, its repaired program's (fail-before: CallRetention.Limit). An
    // enum's other Cases are such rows' storage, also inside a struct (G242, DECISIONS BU-37; fail-before: no row).
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData(Handle, "Missing", "i32", "f", "")]
    [InlineData(Bad + "func f(b: uniq/Bad, p: raw/i32) => ()\nfunc g(b: uniq/Bad) => f(b, null)\n", "Missing", "i32", "f", "")]
    [InlineData("enum E\n    A(MISSING)\n    C\nfunc f(e: uniq/E, p: raw/i32) => ()\nfunc g(e: uniq/E) => f(e, null)\n", "Missing", "i32", "f", "")]
    [InlineData("enum E\n    A(MISSING)\n    B(raw/i32)\nfunc f(e: uniq/E, p: raw/i32) => ()\nfunc g(e: uniq/E) => f(e, null)\n", "Missing", "i32", "f", "store 0: own {1 Value}, reached {}")]
    [InlineData("enum E\n    A(MISSING)\n    B(raw/i32)\nstruct H\n    public var e: E\nfunc f(h: uniq/H, p: raw/i32) => ()\nfunc g(h: uniq/H) => f(h, null)\n", "Missing", "i32", "f", "store 0: own {1 Value}, reached {}")]
    [InlineData("struct Bad<T>\n    public var v: T\n    public var m: MISSING\nfunc f<T>(b: uniq/Bad<T>, p: raw/i32) => ()\nfunc g(b: uniq/Bad<i32>) => f(b, null)\n", "Missing", "i32", "f", "")]
    [InlineData("struct Bad<T>\n    public var v: T\n    public var m: MISSING\nfunc id<T>(x: ref/T) -> ref/T during x => x\nfunc g(b: Bad<i32>)\n    let r = id(b@ref)\n", "Missing", "i32", "id", "result {0 Value}")]
    [InlineData("struct Sx\n    public var m: MISSING\n    public var p: raw/i32\nfunc f(s: uniq/Sx, q: raw/i32) => ()\nfunc g(s: uniq/Sx) => f(s, null)\n", "Missing", "i32", "f", "store 0: own {1 Value}, reached {}")]
    [InlineData(Keep2, "Missing", "i32", "keep2", "result {0 Value}")]
    [InlineData(Stash, "Missing", "i32", "stash", "store 0: own {0 Content, 1 Value}, reached {}")]
    [InlineData(Selection, "missing", "source", "choose", "result {0 Content}")]
    [InlineData(Pick, "missing", "s", "choose", "")]
    [InlineData(Fielded, "C{x}\n        origin x.s == zz", "C{x}\n        origin x.s == s", "init", "result {0 Value} | result {0 Value}")]
    [InlineData(Fielded, "Missing", "C{x}\n        origin x.s == s", "init", "result {0 Value} | result {0 Value}")]
    public void RejectedStorageKeepsTheRowsThatHoldWhateverItIs(string source, string failed, string repaired, string callee, string expected)
    {
        var rejected = MinimalEmissionTest.Analyze(source.Replace("MISSING", failed, StringComparison.Ordinal));
        Assert.False(rejected.Binding.Result.IsComplete);
        Assert.Equal(expected, string.Join(" | ", Calls(rejected, callee)));
        Assert.Equal(expected, string.Join(" | ", Calls(Bind(source.Replace("MISSING", repaired, StringComparison.Ordinal)), callee)));
    }

    // SPEC 23.1.1, 15.3.5 (DECISIONS BU-12, BU-36): a genuine limit stays CallRetention.Limit beside a part Binding did not bind, which
    // ends no storage walk, so the limit is met in either Field order and either query order: a Field of height 65 before or after the
    // failed Field, a growing Field beside it, a growing Type in a program failing elsewhere, and X and T, which reach T's Box^64 Field;
    // and growth through an enum's Case beside its failed Case, the repair's limit (G242, DECISIONS BU-37; before: no row, BU-36's
    // residual).
    [Theory]
    [InlineData(Tall, "f")]
    [InlineData("enum E<T>\n    A(Missing)\n    B(rc/E<(T, T)>)\nfunc f(e: uniq/E<i32>, p: raw/i32) => ()\nfunc g(e: uniq/E<i32>) => f(e, null)\n", "f")]
    [InlineData(Box + "struct Bad\n    public var big: " + Box65 + "\n    public var m: Missing\nfunc f(b: uniq/Bad, p: raw/i32) => ()\nfunc g(b: uniq/Bad) => f(b, null)\n", "f")]
    [InlineData(Growing, "f")]
    [InlineData("func inspect<T>(value: ref/T) => ()\nstruct Nest<T>\n    public var value: T\n    public var next: Option<rc/Nest<(T, T)>> = .None\nfunc h(n: ref/Nest<i32>) => inspect(n)\nfunc other() => missing\n", "inspect")]
    [InlineData(Beyond + "func g(t: uniq/T, x: uniq/X)\n    ft(t, null)\n    fx(x, null)\n", "ft fx")]
    [InlineData(Beyond + "func g(t: uniq/T, x: uniq/X)\n    fx(x, null)\n    ft(t, null)\n", "fx ft")]
    public void AGenuineLimitStaysBesideRejectedStorage(string source, string callees)
    {
        var c = MinimalEmissionTest.Analyze(source.Replace("MISSING", "Missing", StringComparison.Ordinal));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.All(callees.Split(' '), x => Assert.Equal(["limit"], Calls(c, x)));
    }

    // DECISIONS BU-37 (G242): the hold walk walks a Case's payloads only where the instance substituted that Case, the part its storage
    // verdict walked, which bounds it: Case A, failed beside two growing payloads, is not walked, so the walk ends with no row (walked by
    // its elements it does not end), while its repair's growth is the limit. The failed Case's other payloads hold nothing, the residual
    // at the element grain (PLAN G242).
    [Fact]
    public async Task AFailedCaseIsWalkedNoFurther()
    {
        const string Source = "enum E<T>\n    A(MISSING, rc/E<(T, T)>, rc/E<Option<T>>)\n    B(i32)\nfunc f(e: uniq/E<i32>, p: raw/i32) => ()\nfunc g(e: uniq/E<i32>) => f(e, null)\n";
        var c = MinimalEmissionTest.Analyze(Source.Replace("MISSING", "Missing", StringComparison.Ordinal));
        var rows = Task.Run(() => Calls(c, "f"), TestContext.Current.CancellationToken);
        Assert.Equal([string.Empty], await rows.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        Assert.Equal(["limit"], Calls(Bind(Source.Replace("MISSING", "i32", StringComparison.Ordinal)), "f"));
    }

    // SPEC 15.6.4, V16 (G243; DECISIONS BU-35): a row depends on the Type at a position and the Type its declaration writes there, not on
    // the route to it through the interned Types, so the hold walk visits each position once per output, storage and way it is held
    // (retentionMet; the untie left its key at raw-c B1b). Chain's Types grow as trees eight wide (8^(n-1) leaves) but are 2n distinct
    // Types, reached through rc handles, Tuples, fixed arrays and enum payloads, raw leaves included, and a result holding them lent and
    // written, which visits each position once as lent and once as written (DECISIONS BU-40); walked as trees they take seconds to
    // minutes, which the bound reports instead of hanging the run.
    // S2-h4 (raw-c B1b): a raw layer stating no Origin or `static`, in a result or in storage a call writes, unties nothing.
    [Theory]
    [InlineData("struct", 11, "")]
    [InlineData("array", 11, "")]
    [InlineData("enum", 11, "")]
    [InlineData("raw", 10, "store 0: own {1 Value}, reached {}")]
    [InlineData("lent", 10, "result {0 Value, 1 Value}")]
    public async Task AHoldWalkVisitsEachPositionOnce(string form, int n, string expected)
    {
        var c = Bind(Chain(form, n));
        var rows = Task.Run(() => Declared(c, "f"), TestContext.Current.CancellationToken);
        Assert.Equal(expected, await rows.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }

    // Every call of the Kimi library and the milestone programs, an intrinsic's included, has a retention under its substitution, for the
    // callee MIR names (a direct base call's implementation, an intrinsic's library declaration), or over its declared Callable signature,
    // whose rows name its inputs: each call's Subst instantiates the contract.
    [Theory]
    [MemberData(nameof(HirColumnsTest.Corpus), MemberType = typeof(HirColumnsTest))]
    public void EveryCorpusCallHasARetention(string name)
    {
        var (c, module) = SemanticSnapshotTest.Bind(name);
        var calls = 0;
        foreach (var node in KotoTree.Walk(module.RootKoto))
        {
            for (var i = 0; CallPlan.Of(c.Binding, node, i) is { } call; i++, calls++)
            {
                var value = call.Kind == CalleeKind.Value;
                var callee = call is { Kind: CalleeKind.Virtual, VirtualIsDirect: true } ? call.VirtualImplementation?.SymbolOf() : call.Target;
                if (callee is null || ReferenceEquals(callee, c.Library.Abort))
                {
                    continue; // The compiler-only $abort has no declaration MIR names (SPEC 17.4).
                }

                var retention = value ? c.Types.Retains(call.CalleeType, call.DeclaredSignature, Definition(c.Binding, node), [])
                    : c.Types.Retains(callee, c.Types.SubstOf(call), Definition(c.Binding, node), []);
                var count = value ? call.DeclaredSignature.Components[0].Components.Count : Slots(c.Types, callee);
                Assert.True(
                    retention.IsLimit || (retention.Result.Kinds.Length == count &&
                        retention.Writes.ToArray().All(x => x.Output >= 0 && x.Output < count && x.Own.Kinds.Length == count && x.All.Kinds.Length == count)),
                    $"{name}: {callee.Name}");
            }
        }

        Assert.True(calls > 0);
    }

    // One value per callee and Type instantiation: calls whose Types are equal and differ in their Origins only share it; another
    // instantiation and the declared contract have their own; a later pass with no edit reuses it (AnEditRecomputesRetentions).
    [Fact]
    public void RetentionsAreMemoizedPerInstantiationUntilAnEdit()
    {
        var c = Bind("func first<T>(x: ref/T, y: ref/T) -> ref/T during x => x\nvar a = 1\nvar b = 2\nvar t = true\n" +
            "let p = first(a@ref, b@ref)\nlet q = first(b@ref, a@ref)\nlet r = first(t@ref, t@ref)\n");
        var calls = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(static x => x.CallOf()!).Where(static x => x.Target.Name == "first").ToArray();
        var retentions = calls.Select(x => c.Types.Retains(x.Target, c.Types.SubstOf(x), null, [])).ToArray();
        Assert.NotSame(c.Types.SubstOf(calls[0]), c.Types.SubstOf(calls[1]));
        Assert.Same(retentions[0], retentions[1]);
        Assert.NotSame(retentions[0], retentions[2]);
        Assert.NotSame(retentions[0], c.Types.OwnRetains(calls[0].Target));
        Assert.Same(c.Types.OwnRetains(calls[0].Target), c.Types.OwnRetains(calls[0].Target));
        c.Binding.Bind(BindingMode.Final);
        Assert.Same(retentions[0], c.Types.Retains(calls[0].Target, c.Types.SubstOf(calls[0]), null, []));
    }

    // R7-N5 B8b (DECISIONS BU-220): a Value callee's retention is one per declared signature and owner, an item's declaration or a
    // Closure's with its context, the owner keyed by its symbol: two calls of one item or of one Closure share it, the two owners of one
    // signature do not, a later pass with no edit reuses each, and an edit revokes them (Binding.Invalidate).
    [Fact]
    public void ValueCalleeRetentionsAreMemoizedPerOwnerUntilAnEdit()
    {
        var c = Bind("func pass(value: ref/i32) -> ref/i32 => value\nvar a = 1\nlet item = pass\nlet r = item(a@ref)\nlet s = item(a@ref)\n" +
            "let closure = func (z: ref/i32) -> ref/i32 => z\nlet t = closure(a@ref)\nlet u = closure(a@ref)\n");
        var retentions = ValueRetentions(c);
        Assert.Equal(4, retentions.Length);
        Assert.Same(retentions[0], retentions[1]);
        Assert.Same(retentions[2], retentions[3]);
        Assert.NotSame(retentions[0], retentions[2]);
        c.Binding.Bind(BindingMode.Final);
        Assert.All(ValueRetentions(c).Zip(retentions), static x => Assert.Same(x.Second, x.First));
        c.InvalidateSourceAnalysis();
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.All(ValueRetentions(c).Zip(retentions), static x => Assert.NotSame(x.Second, x.First));
    }

    // An edit revokes the retentions with the whole source analysis (Binding.Invalidate), also after a pass that did not finish (review
    // 1a2 B1: a Bind that throws leaves no result): replacing a callee's clause between passes changes its call's row.
    [Theory]
    [InlineData("origin a outlives b", "origin b outlives a", "result {0 Value, 1 Value}", "result {1 Value}", false)]
    [InlineData("origin b outlives a", "origin a outlives b", "result {1 Value}", "result {0 Value, 1 Value}", true)]
    public void AnEditRecomputesRetentions(string clause, string edited, string before, string after, bool unfinished)
    {
        var source = $"func f(x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during b\n    {clause}\n    return y\nvar m = 1\nvar n = 2\nlet r = f(m@ref, n@ref)\n";
        var c = Bind(source);
        Assert.Equal([before], Calls(c, "f"));
        if (unfinished)
        {
            typeof(Binding).GetProperty(nameof(Binding.Result))!.SetValue(c.Binding, default(BindingResult)); // As a throwing Bind leaves it.
        }

        var relation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<OriginRelationKoto>().Single();
        var donor = Bind(source.Replace(clause, edited, StringComparison.Ordinal));
        var replacement = KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<OriginRelationKoto>().Single();
        var reader = new TokenReader(replacement.CodeContext, string.Empty, []);
        var placeholder = new OriginRelationKoto(
            ref reader,
            default,
            new CodeBlockKoto(replacement.CodeContext),
            new CodeBlockKoto(replacement.CodeContext),
            equality: true);
        ParseTestHelper.Detach(replacement, placeholder);
        Assert.True(KotoHelper.Replace(relation.Parent!, relation, replacement));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal([after], Calls(c, "f"));
    }

    // A warm rebind that reads every call's retention again, C1 (also under a calling definition's premises) and C8, and a destruction's,
    // a drop's at its instance and an erased one's in a generic body (DECISIONS BU-47) with OwnLayers at its erased receiver key and past
    // its borrow, allocates nothing: an unchanged pass reuses the rows and interns an instance and a destruction receiver again. So does a
    // record its view's identity premise decides with the Origins set aside (kept; DECISIONS R7-M306), and a contract that hands a requirement
    // at a known Self, whose record (TyCtxt.Record) is memoized with it (PLAN G2301), and one whose handed callable lends a projection in a
    // Field (PLAN G2484).
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmRebindReusesRetentions()
    {
        var c = Bind(Erased + "func use(h: ref/H{s}, q: uniq/i32 during s.a) -> i32\n    let x = q@follow@ref\n    let r = apply(h.k@ref, x)\n    return h.k(r)@follow\n" +
            "func first<T>(x: ref/T, y: ref/T) -> ref/T during x => x\nfunc both<T>(v: ref/T) -> ref/T => first(v, v)\n" +
            "var a = 1\nlet p = first(a@ref, a@ref)\n" + Writer + "func gen<T>(x: uniq/T) => ()\n" + KeyedY +
            "func kept<X, V>(slot: uniq/X.(K<V>).Y, y: X.(K<ref/i32 during o>).Y, u: ref/i32 during o) -> ()\n    X is K<V>\n    X is K<ref/i32 during o>\n" +
            "    V is ref/i32 during o\n    return\n" +
            "contract Rec0\n    func rec(self: ref/Self, key: ref/i32) -> ref/i32 during self\nstruct RecTab\n    Self is Rec0\n    public var a: i32\n" +
            "    public init(a: i32) => self.a = a\n    public func rec(self: ref/Self, key: ref/i32) -> ref/i32 during self => self.a@ref\n" +
            "func recLook<M>(m: ref/M during s, k: ref/i32 during s) -> ref/i32 during s\n    M is Rec0\n    return m.rec(k)\n" +
            "func recUse(t: ref/RecTab during s, k: ref/i32 during s) -> ref/i32 during s => recLook(t, k)\n" +
            Places + PlaceHop + "func lentHop<F>(f: ref/F during u, s: uniq/i32 during r, at: (uniq/i32 during r) -> Hd<F>{t}, e: ref/i32 during w) -> ()\n    F is Ln\n" +
            "    origin w outlives u\n    origin r outlives u\n    origin t.w == w\n    origin t.u == u\n    hop(f, at(s@move), e)\n" +
            "func lentUse<F>(f: ref/F during u, s: uniq/i32 during u, at: (uniq/i32 during u) -> Hd<F>{t}, e: ref/i32 during w) -> ()\n    F is Ln\n" +
            "    origin w outlives u\n    origin t.w == w\n    origin t.u == u\n    lentHop(f, s@move, at@move, e)\n");
        Assert.Equal("store 0: own {0 Content, 1 Value}, reached {}", Declared(c, "kept"));
        var kept = Function(c, "kept").SymbolOf()!;
        var calls = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(x => (Node: x, Definition: Definition(c.Binding, x))).ToArray();
        Assert.True(calls.Length >= 4);
        var destructor = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.IsDestructor);
        var drop = destructor.SymbolOf()!;
        var writer = AdtDef.ReceiverType(c.Binding, destructor)!;
        var gen = Function(c, "gen").SymbolOf()!;
        var part = c.Types.Signature(gen, null, 0, out _)!.Components[0];
        var layers = Layers(c, c.Types.ErasedReceiverKey(part));
        layers.AddRange(Layers(c, layers[0].Past)); // Warmed to the measured reads' count.
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            foreach (var (node, definition) in calls)
            {
                var call = CallPlan.Of(c.Binding, node, 0)!;
                _ = call.Kind == CalleeKind.Value ? c.Types.Retains(call.CalleeType, call.DeclaredSignature, definition, [])
                    : c.Types.Retains(call.Target, c.Types.SubstOf(call), definition, []);
            }

            _ = c.Types.Retains(drop, c.Types.Synthesized(drop, writer, [], []), null, []);
            _ = c.Types.RetainsErasedDestruction(part, gen, []);
            _ = c.Types.OwnRetains(kept);
            layers.Clear();
            _ = c.Types.OwnLayers(c.Types.ErasedReceiverKey(part), [], layers);
            _ = c.Types.OwnLayers(layers[0].Past, [], layers);
        }));
    }

    // A retention is immutable: its records are read-only and nothing assigns their fields after construction.
    [Fact]
    public void RetentionsAreImmutable()
    {
        foreach (var record in new[] { typeof(CallRetention), typeof(OutputRetention), typeof(StorageRetention) })
        {
            Assert.All(record.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public), static x => Assert.True(x.IsInitOnly, x.Name));
            Assert.DoesNotContain(record.GetProperties(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public), static x => x.CanWrite);
        }
    }

    // Each output atom closes the premises once, and a closure's work is what it reaches, each node with its incoming premises: n written
    // inputs whose Origins form a chain give n closures, the i-th reaching i + 1 inputs, so the work grows with the n(n+1)/2 rows, within
    // a constant of rows plus closures at 8 and at 32 inputs.
    [Fact]
    public void ClosureWorkStaysWithinTheRows()
    {
        foreach (var size in new[] { 8, 32 })
        {
            var inputs = string.Join(", ", Enumerable.Range(0, size).Select(static i => $"x{i}: uniq/(ref/i32 during a{i})"));
            var clauses = string.Concat(Enumerable.Range(0, size - 1).Select(static i => $"    origin a{i} outlives a{i + 1}\n"));
            var c = Bind($"func f({inputs}) -> i32\n{clauses}    return 0\n");
            var metrics = new OriginProofMetrics();
            c.Binding.OriginProofMetrics = metrics;
            var rows = c.Types.OwnRetains(Function(c, "f").SymbolOf()!).Writes.ToArray().Sum(static x => x.Own.Kinds.ToArray().Zip(x.All.Kinds.ToArray()).Count(static y => (y.First | y.Second) != RetentionKind.None));
            Assert.Equal(size * (size + 1) / 2, rows);
            Assert.Equal((size, 0L), (metrics.Closures, metrics.BoundViolations));
            Assert.True(metrics.Insertions + metrics.Activations <= (2 * rows) + (4 * size), $"{metrics.Insertions + metrics.Activations} for {rows} rows at {size}");
        }
    }

    // SPEC 15.6.4 (PLAN G2264): what a projection stores may be a Borrow at any Origin that the projection names, so a call that may store
    // or return it carries the Loan, through one and two exclusive layers, an Option and a projection of a projection, although no premise relates those Origins to the layers.
    [Theory]
    [InlineData("u1-put-i", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc put<T>(slot: uniq/T.(K).X(s) during b, v: T.(K).X(s), z: ref/i32 during s) -> ()\n    T is K\n    slot@follow = v@move\nfunc g<V>(t: ref/V) -> i32\n    V is K\n    let n: i32 = 1\n    var m: i32 = 7\n    var k: i32 = 0\n    if n == 1\n        var x = t.lend(n@ref)\n        put<V>(x@uniq, t.lend(m@ref), n@ref)\n        m = 5\n        k = x.get()\n    return k\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("u1-put-v", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc put<T>(slot: uniq/T.(K).X(s) during b, v: T.(K).X(s), z: ref/i32 during s) -> ()\n    T is K\n    slot@follow = v@move\nfunc g<V>(t: ref/V) -> i32\n    V is K\n    let n: i32 = 1\n    var m: i32 = 7\n    var k: i32 = 0\n    if n == 1\n        var x = t.lend(n@ref)\n        put<V>(x@uniq, t.lend(m@ref), n@ref)\n        k = x.get()\n    m = 5\n    return k\n", "")]
    [InlineData("uo-put-i", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc put<T>(slot: uniq/Option<T.(K).X(s)> during b, v: T.(K).X(s), z: ref/i32 during s) -> ()\n    T is K\n    slot@follow = .Some(v@move)\nfunc g<V>(t: ref/V) -> i32\n    V is K\n    let n: i32 = 1\n    var m: i32 = 7\n    var k: i32 = 0\n    if n == 1\n        var x = t.lend(n@ref)\n        var o = Option.Some(x@move)\n        put<V>(o@uniq, t.lend(m@ref), n@ref)\n        m = 5\n        k = 1\n    return k\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("uo-put-v", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc put<T>(slot: uniq/Option<T.(K).X(s)> during b, v: T.(K).X(s), z: ref/i32 during s) -> ()\n    T is K\n    slot@follow = .Some(v@move)\nfunc g<V>(t: ref/V) -> i32\n    V is K\n    let n: i32 = 1\n    var m: i32 = 7\n    var k: i32 = 0\n    if n == 1\n        var x = t.lend(n@ref)\n        var o = Option.Some(x@move)\n        put<V>(o@uniq, t.lend(m@ref), n@ref)\n        k = 1\n    m = 5\n    return k\n", "")]
    [InlineData("u1-pick-i", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc pick<T>(slot: uniq/T.(K).X(s) during b, u: ref/i32 during s) -> ref/i32 during b\n    T is K\n    origin s outlives b\n    return u\nfunc g<V>(t: ref/V) -> i32\n    V is K\n    let n: i32 = 1\n    var m: i32 = 7\n    var k: i32 = 0\n    if n == 1\n        var x = t.lend(n@ref)\n        let r = pick<V>(x@uniq, m@ref)\n        m = 5\n        k = r@follow\n    return k\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("u1-pick-v", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc pick<T>(slot: uniq/T.(K).X(s) during b, u: ref/i32 during s) -> ref/i32 during b\n    T is K\n    origin s outlives b\n    return u\nfunc g<V>(t: ref/V) -> i32\n    V is K\n    let n: i32 = 1\n    var m: i32 = 7\n    var k: i32 = 0\n    if n == 1\n        var x = t.lend(n@ref)\n        let r = pick<V>(x@uniq, m@ref)\n        k = r@follow\n    m = 5\n    return k\n", "")]
    [InlineData("nestp-pick-i", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\ncontract C\n    associate N is K\n    func sub(self: ref/Self) -> Self.(C).N\nfunc pick<T>(v: ref/(T.(C).N.(K).X(s)) during q, u: ref/i32 during s) -> ref/i32 during q\n    T is C\n    origin s outlives q\n    return u\nfunc g<V>(t: ref/V) -> i32\n    V is C\n    let n: i32 = 1\n    var m: i32 = 7\n    let w = t.sub()\n    let x = w.lend(n@ref)\n    let r = pick<V>(x@ref, m@ref)\n    m = 5\n    return r@follow\n", "ComparisonLoanConflict_Kd: m = 5")]
    [InlineData("nestp-pick-v", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\ncontract C\n    associate N is K\n    func sub(self: ref/Self) -> Self.(C).N\nfunc pick<T>(v: ref/(T.(C).N.(K).X(s)) during q, u: ref/i32 during s) -> ref/i32 during q\n    T is C\n    origin s outlives q\n    return u\nfunc g<V>(t: ref/V) -> i32\n    V is C\n    let n: i32 = 1\n    var m: i32 = 7\n    let w = t.sub()\n    let x = w.lend(n@ref)\n    let r = pick<V>(x@ref, m@ref)\n    let k = r@follow\n    m = 5\n    return k\n", "")]
    [InlineData("u2p-put-i", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc put<T>(slot: uniq/(uniq/T.(K).X(s) during c) during b, v: T.(K).X(s), z: ref/i32 during s) -> ()\n    T is K\n    slot@follow@follow = v@move\nfunc g<V>(t: ref/V, h: uniq/(uniq/V.(K).X(w) during c) during d, m: uniq/i32 during w) -> i32\n    V is K\n    put<V>(h, t.lend(m@follow@ref), m@follow@ref)\n    m@follow = 5\n    return h@follow@follow.get()\n", "ComparisonLoanConflict_Kd: m@follow = 5")]
    [InlineData("u2p-put-v", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc put<T>(slot: uniq/(uniq/T.(K).X(s) during c) during b, v: T.(K).X(s), z: ref/i32 during s) -> ()\n    T is K\n    slot@follow@follow = v@move\nfunc g<V>(t: ref/V, h: uniq/(uniq/V.(K).X(w) during c) during d, m: uniq/i32 during w) -> i32\n    V is K\n    put<V>(h, t.lend(m@follow@ref), m@follow@ref)\n    return h@follow@follow.get()\n", "")]
    [InlineData("u2p-out-i", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc out<T>(slot: uniq/(uniq/T.(K).X(s) during c) during b, z: ref/i32 during s) -> uniq/T.(K).X(s) during b\n    T is K\n    return slot@follow@follow@uniq\nfunc g<V>(t: ref/V, h: uniq/(uniq/V.(K).X(w) during c) during d, m: uniq/i32 during w) -> i32\n    V is K\n    let z: i32 = 1\n    let r = out<V>(h, m@follow@ref)\n    h@follow@follow = t.lend(m@follow@ref)\n    return r@follow.get()\n", "ComparisonLoanConflict_Kd: h@follow@follow = t.lend(m@follow@ref)")]
    [InlineData("u2p-out-v", "contract R\n    func get(self: ref/Self) -> i32\ncontract K\n    associate X(a) is R\n    func lend(self: ref/Self, u: ref/i32 during a) -> Self.(K).X(a)\nfunc out<T>(slot: uniq/(uniq/T.(K).X(s) during c) during b, z: ref/i32 during s) -> uniq/T.(K).X(s) during b\n    T is K\n    return slot@follow@follow@uniq\nfunc g<V>(t: ref/V, h: uniq/(uniq/V.(K).X(w) during c) during d, m: uniq/i32 during w) -> i32\n    V is K\n    let z: i32 = 1\n    let r = out<V>(h, m@follow@ref)\n    let k = r@follow.get()\n    h@follow@follow = t.lend(m@follow@ref)\n    return k\n", "")]
    public void AProjectionCarriesALoanOfEachOriginItNames(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 15.5 under the owner's O-846 (b) (TyCtxt.SharedLending, the fact's rows): an exclusive position that an input lends only past a shared layer,
    // here raw storage its referent owns (DECISIONS BU-91), is published with that input and the layer's referent, at any depth of the
    // result or of a written output; a position another input lends through no shared layer, and one a Type without raw storage holds
    // (O-843: sharing an Origin alone), are not.
    [Theory]
    [InlineData(true, ") -> uniq/(ref/i32 during self.a) during self", "result: 0 ref/i32")]
    [InlineData(true, ") -> Option<uniq/(ref/i32 during self.a) during self>", "result: 0 ref/i32")]
    [InlineData(true, ", o: uniq/Option<uniq/(ref/i32 during self.a) during self>)", "1: 0 ref/i32")]
    [InlineData(true, ", w: uniq/(ref/i32 during self.a) during u) -> Option<uniq/(ref/i32 during self.a) during (self and u)>", "")]
    [InlineData(true, ", o: uniq/((Option<uniq/(ref/i32 during self.a) during self>, Option<uniq/(ref/i32 during self.a) during self>)) during self)", "")] // o's sibling of the same Type lends each (V under both answers to O-861)
    [InlineData(false, ") -> uniq/(ref/i32 during self.a) during self", "")]
    public void AnExclusivePositionOnlyASharedInputLendsIsPublished(bool raw, string signature, string expected)
    {
        var c = MinimalEmissionTest.Analyze("struct Cells {a}\n" + (raw ? "    let cellar: raw/(ref/i32 during a) during self\n" : string.Empty) + "    let first: ref/i32 during a\n" +
            $"    func slot(self: ref/Self{signature} => $abort(\"x\")\n");
        Assert.Equal(expected, LentRows(c));
    }

    // SPEC 15.2.3 (Unresolved projections: a use's binding of F.Pl(w, u) may name w), 15.6.4 route 2 (PLAN G2484): what a projection hides is
    // storage of its own, so a writer that takes it may keep e (during w) there, and y's write while p's lender may read it is invalid: for an
    // erased requirement and a visible forwarder, for a Field, a payload, a nested struct, a Closure's capture, a virtual, a projection of an
    // associated Type, and storage that a handed callable lends as the projection or in a Field. With z in e's place each is valid.
    // Fail-before on c1058ab64: each invalid row accepted (cells g2484r/r2/p/<form>-i; their natives print 91 on 566f2013d).
    [Theory]
    [InlineData("era-pos", "", "<F>(f: ref/F during u, p: F.Pl(w, u)", "F is Ln", "f.put(p@move, ELEMENT)")]
    [InlineData("vis-pos", "func hop<F>(f: ref/F during u, p: F.Pl(w, u), e: ref/i32 during w) -> ()\n    F is Ln\n    f.put(p@move, e)\n", "<F>(f: ref/F during u, p: F.Pl(w, u)", "F is Ln", "hop(f, p@move, ELEMENT)")]
    [InlineData("era-fld", "", "<F>(f: ref/F during u, p: F.Pl(w, u)", "F is Ln", "f.px(Hd<F>.init(p@move), ELEMENT)")]
    [InlineData("vis-enm", "enum He<F> {w, u}\n    F is Ln\n    origin w outlives u\n    Pa(F.Pl(w, u))\n    No\nfunc hop<F>(f: ref/F during u, h: He<F>{s}, e: ref/i32 during w) -> ()\n    F is Ln\n    origin s.w == w\n    origin s.u == u\n    match h@move\n        .Pa(let r) => f.put(r@move, e)\n        .No => ()\n", "<F>(f: ref/F during u, p: F.Pl(w, u)", "F is Ln", "hop(f, He<F>.Pa(p@move), ELEMENT)")]
    [InlineData("vis-nst", "struct Hn<F> {w, u}\n    F is Ln\n    origin w outlives u\n    public var i: Hd<F>{s}\n        origin s.w == w\n        origin s.u == u\n    public init(i: Hd<F>{s})\n        origin s.w == w\n        origin s.u == u\n        self.i = i@move\nfunc hop<F>(f: ref/F during u, h: Hn<F>{s}, e: ref/i32 during w) -> ()\n    F is Ln\n    origin s.w == w\n    origin s.u == u\n    var hh = h@move\n    f.put(hh.i.p@move, e)\n", "<F>(f: ref/F during u, p: F.Pl(w, u)", "F is Ln", "hop(f, Hn<F>.init(Hd<F>.init(p@move)), ELEMENT)")]
    [InlineData("cap-hnd", "func hop<C, E>(c: C, e: E) -> ()\n    C is Callable<owner, (E) -> ()>\n    c@move(e@move)\n", "<F>(f: ref/F during u, p: F.Pl(w, u)", "F is Ln", "let c = func [f, p@move] (e: ref/i32 during w) -> () => f.put(p@move, e)\n    hop(c@move, ELEMENT)")]
    [InlineData("vir-pos", "open struct Bv<F>\n    F is Ln\n    F is Owned\n    public init() => ()\n    public virtual func vp(self: objref/Self, p: F.Pl(a, q), e: ref/i32 during a, x: ref/i32 during q) -> () => ()\n", "<F>(b: objref/Bv<F>, p: F.Pl(w, u), x: ref/i32 during u", "F is Ln\n    F is Owned", "b.vp(p@move, ELEMENT, x)")]
    [InlineData("vnb-pos", "contract Nb\n    associate It is Ln\nfunc hop<F>(i: ref/F.It during u, p: F.It.Pl(w, u), e: ref/i32 during w) -> ()\n    F is Nb\n    i.put(p@move, e)\n", "<F>(i: ref/F.It during u, p: F.It.Pl(w, u)", "F is Nb", "hop<F>(i, p@move, ELEMENT)")]
    [InlineData("lr-pos-E-hop", "func hop<F, E>(f: ref/F during u, s: uniq/E during r, at: (uniq/E during r) -> F.Pl(w, u), e: ref/i32 during w) -> ()\n    F is Ln\n    origin w outlives u\n    origin r outlives u\n    f.put(at(s@move), e)\n", "<F, E>(f: ref/F during u, s: uniq/E during r, at: (uniq/E during r) -> F.Pl(w, u)", "F is Ln\n    origin w outlives u\n    origin r outlives u", "hop(f, s@move, at@move, ELEMENT)")]
    [InlineData("lr-fld-x-hop", "func hop<F>(f: ref/F during u, s: uniq/(ref/i32 during x) during r, at: (uniq/(ref/i32 during x) during r) -> Hd<F>{t}, e: ref/i32 during w) -> ()\n    F is Ln\n    origin w outlives u\n    origin r outlives u\n    origin t.w == w\n    origin t.u == u\n    var hh = at(s@move)\n    f.put(hh.p@move, e)\n", "<F>(f: ref/F during u, s: uniq/(ref/i32 during x) during r, at: (uniq/(ref/i32 during x) during r) -> Hd<F>{t}", "F is Ln\n    origin w outlives u\n    origin r outlives u\n    origin t.w == w\n    origin t.u == u", "hop(f, s@move, at@move, ELEMENT)")]
    public void WhatAProjectionHidesKeepsWhatAWriterPutsThere(string form, string declarations, string signature, string premises, string call)
    {
        var program = $"{Places}{declarations}func g{signature}, z: ref/i32 during w, y: uniq/Array<i32> during w) -> ()\n    {premises}\n    {call}\n    y@follow = [5, 6]\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", program.Replace("ELEMENT", "y@follow[0]@ref"), "ComparisonLoanConflict_Kd: y@follow = [5, 6]");
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", program.Replace("ELEMENT", "z"), string.Empty);
    }

    // The same storage holds nothing else (SPEC 15.2.3, 15.6.4; PLAN G2484): no value of an Origin that the projection does not name
    // (era-pos-oth; mx3, beside a projection that names it and is `.None`), nothing through a shared borrow of it (esh-vis), and the storage
    // that F itself hides gains no value of a projection's per-call Origin (ab3, ca3's Contract argument, pb).
    [Theory]
    [InlineData("era-pos-oth", Places + "func g<F>(f: ref/F during u, p: F.Pl(w, u), z: ref/i32 during w, y: uniq/Array<i32> during r) -> ()\n    F is Ln\n    f.po(p@move, y@follow[0]@ref, z)\n    y@follow = [5, 6]\n")]
    [InlineData("esh-vis", Places + "func hop<F>(f: ref/F during u, p: ref/F.Pl(w, u) during r, e: ref/i32 during w) -> ()\n    F is Ln\n    origin u outlives r\n    f.ps(p, e)\nfunc g<F>(f: ref/F during u, p: F.Pl(w, u), y: uniq/Array<i32> during w) -> ()\n    F is Ln\n    hop(f, p@ref, y@follow[0]@ref)\n    y@follow = [5, 6]\n")]
    [InlineData("ab3", "contract Ln\n    associate Pl(a, q)\n        origin a outlives q\n    func ab(self: uniq/Self, p: Option<Self.Pl(a, q)>, e: ref/i32 during a, x: ref/i32 during q) -> ()\n        origin a outlives q\nfunc g<F>(f: uniq/F, y: uniq/Array<i32> during w, x: ref/i32 during u) -> ()\n    F is Ln\n    origin w outlives u\n    f.ab(.None, y@follow[0]@ref, x)\n    y@follow = [5, 6]\n")]
    [InlineData("mx3", "contract Ln\n    associate Pl(a, q)\n        origin a outlives q\n    func mix(self: ref/Self, p: Option<Self.Pl(a, q)>, h: Self.Pl(b, r), e: ref/i32 during a, x: ref/i32 during q, t: ref/i32 during b, o: ref/i32 during r) -> ()\n        origin a outlives q\n        origin b outlives r\nfunc g<F>(f: ref/F, h: F.Pl(v, u), y: uniq/Array<i32> during w, x: ref/i32 during u, t: ref/i32 during v) -> ()\n    F is Ln\n    origin w outlives u\n    f.mix(.None, h@move, y@follow[0]@ref, x, t, x)\n    y@follow = [5, 6]\n")]
    [InlineData("ca3", "contract Ku<U>\n    associate Pl(a, q)\n        origin a outlives q\n    func cu(self: ref/Self, p: Option<Self.Pl(a, q)>, u: U, e: ref/i32 during a, x: ref/i32 during q) -> ()\n        origin a outlives q\nfunc g<F, U>(f: ref/F, h: U, y: uniq/Array<i32> during w, x: ref/i32 during u) -> ()\n    F is Ku<U>\n    origin w outlives u\n    f.cu(.None, h@move, y@follow[0]@ref, x)\n    y@follow = [5, 6]\n")]
    [InlineData("pb", "contract Parser\n    associate Cursor(source) for ref/string during source\n    func feed(self: uniq/Self, c: Option<Self.Cursor(source)>, d: ref/string during source) -> ()\n    func done(self: ref/Self) -> i32\nfunc parse<P>(p: uniq/P) -> i32\n    P is Parser\n    var text = \"abc\"\n    p.feed(.None, text@ref)\n    text = \"x\"\n    return p.done()\n")]
    public void WhatAProjectionHidesIsItsOwnStorageAlone(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form + "-v", program + "public func main() => ()\n", string.Empty);

    // The Field form run (cell vis-fld; PLAN G2484): k reads t, which put wrote through the projection in hop's h, after g replaced y's array.
    // Fail-before on c1058ab64: the invalid program accepted (its native prints 91 on 566f2013d).
    [Fact]
    public void AProjectionInAFieldKeepsWhatAForwarderPutsThere()
    {
        const string Rest = "struct Li\n    Self is Ln\n    associate Pl(a, q) is uniq/(ref/i32 during a) during q\n    public init() => ()\n" +
            "    public func put(self: ref/Self during q, p: uniq/(ref/i32 during a) during q, e: ref/i32 during a) -> () => p@follow = e\n" +
            "    public func px(self: ref/Self during q, h: Hd<Li>{s}, e: ref/i32 during a) -> ()\n        origin s.w == a\n        origin s.u == q\n        origin a outlives q\n        ()\n" +
            "    public func po(self: ref/Self during q, p: uniq/(ref/i32 during a) during q, e: ref/i32 during r, x: ref/i32 during a) -> () => ()\n" +
            "    public func ps(self: ref/Self during q, p: ref/(uniq/(ref/i32 during a) during q) during r, e: ref/i32 during a) -> ()\n        origin q outlives r\n        ()\n" +
            "func g<F>(f: ref/F during u, p: F.Pl(w, u), z: ref/i32 during w, y: uniq/Array<i32> during w) -> ()\n    F is Ln\n    hop(f, Hd<F>.init(p@move), ELEMENT)\n    y@follow = [5, 6]\n" +
            "func k(o: ref/i32 during w, z: ref/i32 during w, y: uniq/Array<i32> during w) -> i32\n    var t = o\n    let f = Li.init()\n    g(f@ref, t@uniq, z, y)\n    let b: Array<i32> = [91, 92]\n    return t@follow\n" +
            "public func main()\n    let two: i32 = 2\n    let three: i32 = 3\n    var n: Array<i32> = [7, 8]\n    Console.writeLine(\"\\(k(two@ref, three@ref, n@uniq))\")\n";
        const string Program = Places + PlaceHop + Rest;
        CompilationTestHelper.AssertRecordsAtLines("vis-fld-i", Program.Replace("ELEMENT", "y@follow[0]@ref"), "ComparisonLoanConflict_Kd: y@follow = [5, 6]");
        ScalarEmissionTest.EmitFixture("ProjectionFieldKeeps", Program.Replace("ELEMENT", "z"), "3\n");
    }

    // SPEC 8.2.3, 15.6.4, 15.8.2 (PLAN G2643, the rule of G2447; class 1, native): two Types that a premise of the enclosing function makes one
    // are one in a Closure's contract too, whichever of them its parameter, its result or its capture is written with (Binding.InView): the
    // Loan of b lives on where b is written after the call; nothing is kept where b is written first. Fail-before on d13801783, which read
    // them as written and gave each its own node: each first program was accepted.
    [Theory]
    [InlineData("<X, E, Y>(m: X, ", "Y", "X is Put<E>\n    Y is E\n    let g = func [] (m: X, y: Y) -> () => m@move.put(y@move)\n", "g(m@move, mk(b@follow@ref))\n", "")] // visn-i
    [InlineData("<X, E, Y>(m: X, ", "Y", "X is Put<E>\n    Y is Pr<E>\n    let g = func [] (m: X, y: Y) -> () => m@move.put(y.a@move)\n", "g(m@move, mk(b@follow@ref))\n", "")] // vil-i: the form stores the part
    [InlineData("<X, E, Y, Z>(m: X, ", "Y", "X is Put<E>\n    Y is Z\n    Z is E\n    let g = func [] (m: X, y: Y) -> () => m@move.put(y@move)\n", "g(m@move, mk(b@follow@ref))\n", "")] // a chain
    [InlineData("<X, E, Y>(m: X, ", "Y", "X is Put<E>\n    Y is E\n    let h = Pr.init(func [] (m: X, y: Y) -> () => m@move.put(y@move))\n", "(h.a)(m@move, mk(b@follow@ref))\n", "")] // in a Field
    [InlineData("<X, E, Y>(m: X, ", "Y", "X is Put<E>\n    Y is E\n    let g = func [] (m: X) => func [m@move] (y: Y) -> () => m@move.put(y@move)\n", "(g(m@move))(mk(b@follow@ref))\n", "")] // returned
    [InlineData("<E, Y>(o: uniq/Y during d, ", "E", "Y is E\n    let g = func [] (y: uniq/Y, v: E) -> () => y@follow = v@move\n", "g(o, mk(b@follow@ref))\n", "")] // an exclusive parameter
    [InlineData("<E, Y>(", "Y", "Y is E\n    let g = func [] (y: Y) -> E => y@move\n", "let r = g(mk(b@follow@ref))\n", "_ = r@move\n")] // the result
    [InlineData("<E, Y>(", "E", "Y is E\n    let g = func [] (y: E) -> Y => y@move\n", "let r = g(mk(b@follow@ref))\n", "_ = r@move\n")] // the result written Y
    [InlineData("<X, W>(m: W, ", "ref/i32 during c", "X is Put<ref/i32 during c>\n    W is X\n    let g = func [m@move] (y: ref/i32 during c) -> () => m@move.put(y)\n", "(g@move)(mk(b@follow@ref))\n", "")] // a capture, consumed
    [InlineData("<W>(m: W, ", "ref/i32 during c", "W is uniq/(ref/i32 during c) during c\n    let g = func [m@move] (y: ref/i32 during c) -> () => m@follow = y\n", "(g@move)(mk(b@follow@ref))\n", "")] // a capture that the premise makes a layer
    [InlineData("<X, W>(m: W, ", "ref/i32 during c", "X is Put<ref/i32 during c>\n    W is X\n", "ap(func [m@move] (y: ref/i32 during c) -> () => m@move.put(y), mk(b@follow@ref))\n", "")] // a capture, handed on
    public void AClosuresTypesAreReadInTheViewOfTheirScope(string head, string made, string premises, string call, string use)
    {
        const string Types = "contract Put<E>\n    func put(self: Self, v: E)\nstruct Pr<A>\n    public var a: A\n    public init(a: A) => self.a = a@move\n" +
            "func ap<F, A>(f: F, a: A)\n    F is Callable<owner, (A) -> ()>\n    (f@move)(a@move)\n";
        head = $"{Types}func go{head}b: uniq/i32 during c, mk: (ref/i32 during c) -> {made})\n    {premises}    ";
        Assert.Equal("ComparisonLoanConflict_Kd b@follow = 5", MirBorrowsTest.Records($"{head}{call}    b@follow = 5\n{(use.Length > 0 ? "    " + use : use)}public func main() => ()\n"));
        Assert.Equal(string.Empty, MirBorrowsTest.Records($"{head}b@follow = 5\n    {call}{(use.Length > 0 ? "    " + use : use)}public func main() => ()\n"));
    }

    // A function's own contract, with no call substitution.
    internal static string Declared(Compilation c, string name) => Show(c.Types.OwnRetains(Function(c, name).SymbolOf()!));

    // KV's family, whose domain is `a outlives b`; S0 binds it to i32; Hf's Field and Ef's payload apply it among a nested signature's inputs
    // (PLAN G2498, G2485).
    private const string Domains = "contract Mark<E>\ncontract KV\n    associate View(a, b)\n        origin a outlives b\nstruct S0\n    Self is Copy\n    Self is KV\n" +
        "    associate View(a, b) is i32\n    public init() => ()\nstruct Hf<X> {q, w}\n    X is KV\n    X is Owned\n    public let x: Option<ref/i32 during q>\n" +
        "    public let y: Option<ref/i32 during w>\n    public let f: (Option<X.(KV).View(q, w)>) -> i32\nenum Ef<X> {q, w}\n    X is KV\n    X is Owned\n" +
        "    Val(Option<ref/i32 during q>, Option<ref/i32 during w>, (Option<X.(KV).View(q, w)>) -> i32)\n";

    // The rows of `slot`'s fact, each output's lender and its layer's referent.
    private static string LentRows(Compilation c)
        => string.Join(", ", c.Types.SharedLending(Function(c, "slot").SymbolOf()!).Rows.Select(static x => $"{(x.Output < 0 ? "result" : x.Output)}: {x.Input} {TyCtxt.Name(x.Referent)}"));

    // The records of a call that may store what a `nest` value holds by value, then a write under the stored borrow (SPEC 15.6.4), after
    // the declarations `shapes`.
    private static string NestRecords(string shapes, string nest)
        => MirBorrowsTest.Records(
            shapes + $"func make(x: ref/i32 during q) -> {nest} => $abort(\"x\")\nfunc f(dst: uniq/(ref/i32 during q), d: {nest}) => ()\n" +
            "func g()\n    var x = 1\n    var y = 2\n    var slot = y@ref\n    var d = make(x@ref)\n    f(slot@uniq, d@move)\n    x = 3\n    let k = slot@follow\n" +
            "public func main() => ()\n");

    // The shapes of a storing call, then a form and `main`: its published Error records.
    private static string HoldingRecords(string form)
    {
        var shapes = Phantom + "    public init() => ()\nstruct Hd<T>\n    public var item: T\n    public init(item: T) => self.item = item@move\n" +
            "func keep(slot: uniq/Ph<ref/i32 during a>, value: ref/i32 during a) => ()\n" +
            "func keepH(slot: uniq/Hd<ref/i32 during a>, value: ref/i32 during a) => slot.item = value\n" +
            "func put(dst: uniq/Text.HeapBuffer, p: raw/u8) => ()\n" +
            "struct Slot\n    var data: raw/u8\n    public init() => self.data = null\n    public func put(self: uniq/Self, p: raw/u8) => self.data = p\n";
        return MirBorrowsTest.Records(shapes + form + "public func main() => ()\n");
    }

    // S<T>'s bad hands h, at S<B> whose Item is i32 (`clause`, h's own), an Item over its own `T.Item`, which is no i32; `before` and
    // `after` are bad's lines around the call.
    private static string HandedItem(string clause, string before, string after)
        => "contract I\n    associate Item\nstruct B\n    Self is I\n    associate Item is i32\n    public init() => ()\ncontract Put<E>\n    func put(self: Self, v: E)\n" +
            "struct Wr<X, E>\n    X is Put<E>\n    public init() => ()\n    public func w(x: X, v: E) => x@move.put(v@move)\nstruct S<T>\n    T is I\n    public init() => ()\n" +
            $"    public func h<V, E, F>(self: ref/Self, x: V, v: E, set: F)\n        {clause}\n        F is Callable<(V, E) -> ()>\n        set(x@move, v@move)\n" +
            "    public func bad(self: ref/Self, x: T.Item, b: uniq/i32 during c)\n        T.Item is Put<ref/i32 during c>\n        let s = S<B>.init()\n" +
            $"        let p = Wr<T.Item, ref/i32 during c>.w\n{before}        s.h(x@move, b@follow@ref, p)\n{after}";

    private static Compilation Bind(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        return c;
    }

    // D1 to Dn (structs, or enums whose Case A holds the part), each holding the next through an rc handle at a Type argument eight
    // wide (a Tuple; for `array`, a fixed array and seven), the last holding the argument itself; f's input instantiates D1 at i32, or
    // at `raw/i32` for `raw`; for `lent`, f's result holds D1<raw/i32> behind a borrow and directly (DECISIONS BU-40: each position is
    // walked once lent and once written).
    private static string Chain(string form, int n)
    {
        var argument = form == "array" ? $"([2 of T], {string.Join(", ", Enumerable.Repeat("T", 7))})" : $"({string.Join(", ", Enumerable.Repeat("T", 8))})";
        var types = string.Concat(Enumerable.Range(1, n).Select(i =>
        {
            var part = i < n ? $"rc/D{i + 1}<{argument}>" : form == "array" ? "[2 of T]" : "T";
            return form == "enum" ? $"enum D{i}<T>\n    A({part})\n    B\n" : $"struct D{i}<T>\n    public var x: {part}\n";
        }));
        return types + (form == "lent"
            ? "func f(d: ref/D1<raw/i32>, p: raw/i32) -> (Option<ref/D1<raw/i32> during d>, Option<D1<raw/i32>>) => (.None, .None)\n"
            : $"func f(d: uniq/D1<{(form == "raw" ? "raw/i32" : "i32")}>, p: raw/i32) => ()\n");
    }

    private static FunctionKoto Function(Compilation c, string name)
        => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == name);

    private static int Slots(TyCtxt types, BindingSymbol function)
    {
        _ = types.Signature(function, null, -1, out var count);
        return count;
    }

    // The definition a call's MIR body belongs to: its enclosing function, Closure or accessor; null for top-level statements.
    private static BindingSymbol? Definition(Binding binding, Koto node)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is PropertyAccessorKoto accessor)
            {
                return CallPlan.Accessor(binding, accessor);
            }

            if (current is FunctionKoto function)
            {
                return binding.Semantics.SymbolOf(function);
            }
        }

        return null;
    }

    // Each call of a named callee under its substitution, in its definition, in source order; a loop's entry is its call (SPEC 14.6.2).
    private static string[] Calls(Compilation c, string name) => [.. Retentions(c, name).Select(static x => Show(x.Retention))];

    private static IEnumerable<(CallPlan Call, CallRetention Retention)> Retentions(Compilation c, string name)
        => KotoTree.Walk(c.Kotonoha.RootKoto).Where(static x => x is InvocationKoto or ForKoto).Select(x => (Node: x, Call: CallPlan.Of(c.Binding, x, 0))).Where(x => x.Call is { Kind: not CalleeKind.Value } && x.Call.Target.Name == name)
            .Select(x => (x.Call!, c.Types.Retains(x.Call!.Target, c.Types.SubstOf(x.Call), Definition(c.Binding, x.Node), [])));

    // Each Value call over its declared Callable signature, in its definition, in source order.
    private static string[] ValueCalls(Compilation c) => [.. ValueRetentions(c).Select(Show)];

    // The layers OwnLayers lists at a key.
    private static List<OwnLayer> Layers(Compilation c, PlaceKey key)
    {
        var into = new List<OwnLayer>();
        Assert.True(c.Types.OwnLayers(key, [], into));
        return into;
    }

    // Each layer's step, and whether it is kept (OwnLayer.Kept) or shown.
    private static string Steps(List<OwnLayer> layers) => string.Join(", ", layers.Select(static x => $"{x.Step} {(x.Kept is null ? "shown" : "kept")}"));

    private static CallRetention[] ValueRetentions(Compilation c)
        => KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Select(x => (Node: x, Call: CallPlan.Of(c.Binding, x, 0))).Where(static x => x.Call is { Kind: CalleeKind.Value })
            .Select(x => c.Types.Retains(x.Call!.ReceiverOperation.AdaptedType ?? x.Call.CalleeType, x.Call.DeclaredSignature, Definition(c.Binding, x.Node), [])).ToArray();

    // A retention as the records spell it (DECISIONS R4-M154): `deep` for a Deep contract, the result's kinds and its untie (`untied`, or `untied read-only` for
    // ReadOnly), then per output it writes its root's kinds (own) and those past it (reached, every Reached entry joined), each with its pairs
    // (`if {i Value: longer > shorter}`), and the referent stores (no output's record unties, S2-h4); each input with its kinds.
    private static string Show(CallRetention retention)
    {
        return retention.IsLimit ? "limit" : string.Join(", ", new[] { retention.IsDeep ? "deep" : null, Kinds(retention.Result.Kinds) is { Length: > 0 } result ? $"result {{{result}}}{Pairs(retention.Result)}" : null, Untie(retention.Result.Untie) }
            .Concat(retention.Writes.ToArray().Select(static x => $"store {x.Output}: own {{{Kinds(x.Own.Kinds)}}}{Pairs(x.Own)}, reached {{{Kinds(x.All.Kinds)}}}{Pairs(x.All)}"))
            .Concat(retention.ReferentStores.ToArray().Select(static x => $"referent store {x}")).OfType<string>());

        static string? Untie(RetentionUntie u) => u switch { RetentionUntie.Writable => "untied", RetentionUntie.ReadOnly => "untied read-only", _ => null };

        static string Kinds(ReadOnlySpan<RetentionKind> kinds)
        {
            var parts = new List<string>();
            for (var i = 0; i < kinds.Length; i++)
            {
                if (kinds[i] != RetentionKind.None)
                {
                    parts.Add($"{i} {Flags(kinds[i])}");
                }
            }

            return string.Join(", ", parts);
        }

        static string Flags(RetentionKind kind) => string.Join(' ', new[] { RetentionKind.Value, RetentionKind.Content, RetentionKind.Chain }.Where(x => (kind & x) != 0));

        // A record's pairs: ` if {i Value: longer > shorter, ...}`, the pairs of one conjunction joined by ` & `.
        static string Pairs(StorageRetention record)
            => record.Pairs.IsEmpty ? string.Empty : $" if {{{string.Concat(record.Pairs.ToArray().Select(static (x, i) => $"{(i == 0 ? string.Empty : x.Joined ? " & " : ", ")}{x.Input} Value: {x.Longer.Name} > {x.Shorter.Name}"))}}}";
    }
}
