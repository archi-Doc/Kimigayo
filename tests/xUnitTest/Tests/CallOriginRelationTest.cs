// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 15.6.1, 10.1, 10.3, 10.4: candidate applicability, expected-result filtering and ranking use only the structural part of each
// fit, so the Origin relations of a call never change its selection. The selected candidate's relations are judged after selection at
// their own sources: each argument's fit at the argument, a substituted clause at the first input that names its longer Origin, and
// the result at its destination. A chain between body Origins stays the located Unsupported_Kd limit at the argument.
public partial class CallOriginRelationTest(ITestOutputHelper output)
{
    private const string Main = "public func main() => ()\n";

    private const string PairField = "struct F<s/T> {a}\n    s is owner or ref\n    public let v: s/T during a\n    public init(v: s/T during a) => self.v = v@move\n";

    private const string NeedsStatic = "func needsStatic(x: ref/i32 during static) -> i32 => x@follow\n";

    private const string Refuted = "Return or store an owned value, or a borrow of an input, instead of a borrow of storage that ends with the body";

    private const string Box = "public struct Box<E>\n    public let item: E\n    public init(item: E) => self.item = item@move\n";

    private const string Literal = "func [] (p: Option<ref/(ref/i32 during a) during b>) -> i32 => 0";

    private const string LiteralLet = "    let f: (Option<ref/(ref/i32 during static) during b>, ref/i32 during a) -> ref/i32 during b = func [] (p: Option<ref/(ref/i32 during a) during b>, q: ref/i32 during a) -> ref/i32 during b => q\n";

    private const string LiteralNested = "    let f: (Option<ref/(ref/i32 during static) during b>, (Option<ref/(ref/i32 during a) during b>) -> i32) -> i32 = func [] (p: Option<ref/(ref/i32 during a) during b>, h: (Option<ref/(ref/i32 during static) during b>) -> i32) -> i32 => 0\n";

    private const string Contravariant = "struct C<T>\n    public let call: (T) -> i32\nfunc put(h: C<ref/(ref/i32 during b) during x>, w: ref/i32 during b, y: uniq/(ref/i32 during x))\n    y@follow = w\n";

    // q35: the clause is related with the role `relation`, and its source is `declared`.
    private const string Clause = "func needs(a: ref/i32) -> i32\n    origin a outlives static\n    return 1\n\nfunc caller(p: ref/i32) -> i32 => needs(p)\n";

    // q19: the fresh Origin `o` is fixed to x by the invariant first argument, so the second one does not fit.
    private const string Fresh = "func pair(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o)) -> () => ()\n\nfunc caller(x: ref/i32, y: ref/i32, p: uniq/(ref/i32 during x), q: uniq/(ref/i32 during y)) -> ()\n    pair(p, q)\n";

    // G277 (1)'s callees: a defaulted `w` whose Type is well formed only when `b outlives a`, as a function, a generic one, a method, a
    // constructor, one whose `a` only the default and the result name, and one whose `a` an input also names.
    private const string Defaulted = "w: Option<ref/(ref/i32 during b) during a> = .None";

    private const string Put2 = "func put2(slot: uniq/(ref/i32 during a), v: ref/i32 during b, " + Defaulted + ")\n    slot@follow = v\n";

    private const string GenericPut = "func g<T>(slot: uniq/(ref/i32 during a), x: T, w: Option<ref/T during a> = .None) => ()\n";

    private const string MethodPut = "struct S\n    public init() => ()\n    public func put(self: ref/S, slot: uniq/(ref/i32 during a), v: ref/i32 during b, " +
        Defaulted + ")\n        slot@follow = v\n";

    private const string ConstructorPut = "struct H\n    public init(slot: uniq/(ref/i32 during a), v: ref/i32 during b, " + Defaulted + ")\n        slot@follow = v\n";

    private const string Identity = "func id(x: ref/i32) -> ref/i32 during x => x\n";

    private const string ResultOnly = "func z2(v: ref/i32 during b, " + Defaulted + ") -> ref/i32 during a\n    return v\n";

    private const string SharedInput = "func z5(x: ref/i32 during a, v: ref/i32 during b, " + Defaulted + ") -> ref/i32 during a\n    return v\n";

    // G458's headers: a generic and a plain callable whose own body uses it, `z` passed for `y`, so the callee's k is the caller's j.
    private const string OwnBodyCall = "func f<T>(t: T, y: ref/i32 during k, z: ref/i32 during j) -> (T, ref/i32 during k)\n";

    private const string OwnBodyValue = "func h(y: ref/i32 during k, z: ref/i32 during j) -> ref/i32 during k\n";

    // A getter whose own body reads its Property.
    private const string OwnBodyGetter = "struct S\n    public let n: i32\n    public init(n: i32) => self.n = n\n    public computed view: ref/i32 during self\n" +
        "        get(self: ref/Self) -> ref/i32 during self\n";

    // PLAN G457: a method and a constructor whose own bodies call them with a Type argument naming their own k.
    private const string OwnBodyMethod = "struct Box<T>\n    public let v: i32\n    public init(v: i32) => self.v = v\n" +
        "    public func m<U>(self: ref/Self, u: U, y: ref/i32 during k, z: ref/i32 during j) -> (U, ref/i32 during k)\n";

    private const string OwnBodyConstructor = "struct Box<T>\n    public let v: T\n    public init(v: T, y: ref/i32 during k, z: ref/i32 during j)\n        self.v = v@move\n";

    // An elided input `y` named by the Type argument (its per-call image), and a projection normalized after the Origins are mapped.
    private const string OwnBodyInput = "func h<T>(t: T, y: ref/i32, z: ref/i32 during j) -> (T, ref/i32 during j)\n";

    private const string OwnBodyProjection = "contract Source\n    associate Item\nstruct Cursor {at}\n    Self is Source\n    associate Item is ref/i32 during at\n" +
        "    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\n" +
        "func f<T>(t: T, i: T.(Source).Item, y: ref/i32 during k, z: ref/i32 during j) -> (T.(Source).Item, ref/i32 during k)\n    T is Source\n" +
        "    let c: Cursor during k = Cursor.init(y)\n";

    // A default copying an input's referent, stored by the callee (G277 (1)'s k1).
    private const string Copying = "func put3(slot: uniq/(ref/i32 during a), v: ref/(ref/i32 during b) during c, w: ref/i32 during b = v@follow)\n" +
        "    origin b outlives a\n    slot@follow = w\n";

    // PLAN G1115's callees: a slot behind a borrow layer at both inputs, and an invariant binding beside a covariant one.
    private const string Pick = "func pick<T>(x: ref/T, y: ref/T) -> T => $abort(\"no\")\n";

    private const string PickTwo = Pick + "func two(x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> ";

    private const string PickMethod = "struct S\n    public init() => ()\n    public func pickm<U>(self: ref/Self, x: ref/U, y: ref/U) -> U => $abort(\"no\")\n";

    private const string Inv = "func inv<T>(x: uniq/T, y: ref/T) -> () => ()\nfunc h(x: uniq/(ref/i32 during a), y: ref/(ref/i32 during b)) -> ()\n";

    // G1128 R1.3 (i)'s callees: an Origin `o` invariant at two inputs, beside an input's inner Origin (pairk), a clause over it (pairc), a
    // pair input with an Origin of its own (pairw) and a result over it (pairo) or over an input's per-call Origin (pairr); each `2` with
    // its first two inputs swapped. Their callers fix `o` to x and to y.
    private const string InvO = "func invo(x: uniq/(ref/i32 during o), y: ref/(ref/i32 during o)) -> () => ()\nfunc h(x: uniq/(ref/i32 during a), y: ref/(ref/i32 during b)) -> ()\n";

    private const string PairK = "func pairk(a: uniq/(ref/i32 during o), b: uniq/(ref/(ref/i32 during k) during o)) -> () => ()\n" +
        "func pairk2(b: uniq/(ref/(ref/i32 during k) during o), a: uniq/(ref/i32 during o)) -> () => ()\n" +
        "func caller(x: ref/i32, y: ref/i32, p: uniq/(ref/i32 during x), q: uniq/(ref/(ref/i32 during w) during y)) -> ()\n";

    private const string PairC = "func pairc(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o), c: uniq/(ref/i32 during k)) -> i32\n    origin k outlives o\n    return 0\n" +
        "func pairc2(b: uniq/(ref/i32 during o), a: uniq/(ref/i32 during o), c: uniq/(ref/i32 during k)) -> i32\n    origin k outlives o\n    return 0\n" +
        "func caller(x: ref/i32, y: ref/i32, w: ref/i32, p: uniq/(ref/i32 during x), q: uniq/(ref/i32 during y), r: uniq/(ref/i32 during w)) -> i32\n";

    // PLAN G3122's callees: an Origin `q` invariant at two places, the first of which takes `x` by a clause (put), an input's premise (putw) or a clause through another
    // Origin (putr); same relates the places alone. Their caller has two slots whose Origins are regions of its body, y and z, and one during o, e.
    private const string Places = "func put(x: ref/i32 during p, s: uniq/(ref/i32 during q), t: uniq/(ref/i32 during q)) -> ()\n    origin p outlives q\n    s@follow = x\n" +
        "func putw(x: ref/i32 during p, s: uniq/(ref/i32 during q), t: uniq/(ref/i32 during q), w: Option<ref/(ref/i32 during p) during q>) -> () => s@follow = x\n" +
        "func putr(x: ref/i32 during p, s: uniq/(ref/i32 during q), t: uniq/(ref/i32 during q), u: uniq/(ref/i32 during r)) -> ()\n    origin p outlives r\n    origin r outlives q\n    u@follow = x\n" +
        "func same(s: uniq/(ref/i32 during q), t: uniq/(ref/i32 during q)) -> () => ()\n" +
        "func putc<v/T>(x: ref/i32 during p, s: uniq/(ref/i32 during q), t: Option<uniq/(v/T during q) during r>) -> ()\n    v is owner or ref\n    origin p outlives q\n    s@follow = x\n" +
        "func each<F, A, B>(f: ref/F, a: A, b: B) -> ()\n    F is Callable<(A, B) -> ()>\n    f(a@move, b@move)\n" +
        "func caller(b: ref/i32, o: ref/i32) -> ref/i32 during o\n    var y = o\n    var z = o\n    var e: ref/i32 during o = o\n";

    // A second caller, whose second place stands only where v is ref, and there n1 and n2 prove `a == c`.
    private const string Cased = "    return o\nfunc cased<v/T>(b: ref/i32, y: uniq/(ref/i32 during a), y2: Option<uniq/(v/T during c) during r>, n1: Option<v/(ref/i32 during a) during c>, " +
        "n2: Option<v/(ref/i32 during c) during a>) -> ()\n    v is owner or ref";

    // PLAN G1078 (SPEC 8.6.1, 8.6.4): pairk's and pairc's shapes as a requirement of a generic Contract, which a caller bound twice
    // reaches as one declaration under two candidates; its `n: i32` selects Swap<i32>'s, the other is rejected after its evidence.
    private const string SwapK = "contract Swap<X>\n    func sw(a: uniq/(ref/i32 during o), b: uniq/(ref/(ref/i32 during k) during o), v: X) -> ()\n\n" +
        "func caller<T>(x: ref/i32, y: ref/i32, p: uniq/(ref/i32 during x), q: uniq/(ref/(ref/i32 during w) during y), n: i32) -> ()\n";

    private const string SwapC = "contract Swap<X>\n    func sw(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o), c: uniq/(ref/i32 during k), v: X) -> ()\n        origin k outlives o\n\n" +
        "func caller<T>(x: ref/i32, y: ref/i32, w: ref/i32, p: uniq/(ref/i32 during x), q: uniq/(ref/i32 during y), r: uniq/(ref/i32 during w), n: i32) -> ()\n";

    private const string PairW = "func pairw(a: uniq/(ref/i32 during o), b: (uniq/(ref/i32 during o) during g, ref/(ref/i32 during k) during m), d: uniq/(ref/i32 during m), e: ref/i32 during k) -> () => ()\n" +
        "func pairw2(b: (uniq/(ref/i32 during o) during g, ref/(ref/i32 during k) during m), a: uniq/(ref/i32 during o), d: uniq/(ref/i32 during m), e: ref/i32 during k) -> () => ()\n" +
        "func caller(x: ref/i32, y: ref/i32, z: ref/i32, p: uniq/(ref/i32 during x), q: (uniq/(ref/i32 during y) during v, ref/(ref/i32 during w) during u), s: uniq/(ref/i32 during u), t: ref/i32 during z) -> ()\n";

    private const string PairO = "func pairo(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o)) -> ref/i32 during o => $abort(\"no\")\n" +
        "func pairo2(b: uniq/(ref/i32 during o), a: uniq/(ref/i32 during o)) -> ref/i32 during o => $abort(\"no\")\n" +
        "func pairr(a: uniq/(ref/i32 during o), b: uniq/(ref/i32 during o)) -> ref/i32 during b => $abort(\"no\")\n" +
        "func pairr2(b: uniq/(ref/i32 during o), a: uniq/(ref/i32 during o)) -> ref/i32 during b => $abort(\"no\")\n" +
        "func caller(x: ref/i32, y: ref/i32, p: uniq/(ref/i32 during x), q: uniq/(ref/i32 during y)) -> ";

    // PLAN G2000's callees and caller: `t`'s Origin is `(p and r)`, r the region j1's call opened for the waiting `.None`, so both of a
    // later generic call's bindings hold r; `q` is unrelated to m unless a row states `origin q outlives m`.
    private const string JoinCallees = "func j1(x: ref/i32 during q, y: Option<ref/i32 during q>) -> ref/i32 during q => x\nfunc both(a: ref/i32, b: ref/i32) -> ref/i32 => b\n" +
        "func pick<T>(x: T, y: T) -> T => y@move\nfunc pickw<T>(x: T, y: T, z: Option<T>) -> T => y@move\n";

    private const string JoinCall = JoinCallees + "func f(p: ref/i32, q: ref/i32, n: ref/i32, m: ref/i32) -> ref/i32 during m\n    origin p outlives m\n    origin n outlives m\n";

    private const string JoinRegion = "    let t = j1(p, .None)\n";

    private const string JoinUse = "    let g = func [k] () -> ref/i32 during m => k\n    return g()\n";

    private const string JoinCv = "struct Cv<T>\n    let f: Option<(T) -> i32>\n    public init(x: T) => self.f = .None\n    public func give(self: ref/Self, v: T) -> i32 => 0\n";

    // G1128 R1.1's callees: two contravariant bindings of `T` (app2), its Tuple twin (app2t), a contravariant and a covariant binding
    // (app, app2v), and their callers' Origins `a`, `b` (and `c`, `d`, `e0`).
    private const string App2 = "func app2<T>(g: (T) -> i32, h: (T) -> i32) -> T => $abort(\"no\")\n" +
        "func u(w: ref/i32 during a, x: ref/i32 during b, g: (ref/i32 during a) -> i32, h: (ref/i32 during b) -> i32) -> ";

    private const string App2T = "func app2t<T>(g: (T) -> i32, h: (T) -> i32) -> T => $abort(\"no\")\n" +
        "func u(w1: ref/i32 during a, w2: ref/i32 during b, w3: ref/i32 during c, w4: ref/i32 during d, e: ref/i32 during e0, " +
        "g: ((ref/i32 during a, ref/i32 during c)) -> i32, h: ((ref/i32 during b, ref/i32 during d)) -> i32) -> ";

    private const string AppV = "func app<T>(g: (T) -> i32, v: T) -> T => $abort(\"no\")\nfunc app2v<T>(v: T, g: (T) -> i32) -> T => $abort(\"no\")\n" +
        "func u(w: ref/i32 during a, g: (ref/i32 during a) -> i32, v: ref/i32 during b) -> ";

    // G1128's review twins: `T` covariant through two Function layers (appf's gg) beside a contravariant binding (h), and a slot bound
    // to a Function Type at two arguments (pickv).
    private const string AppF = "func appf<T>(g: ((T) -> i32) -> i32, h: (T) -> i32) -> T => $abort(\"no\")\n" +
        "func u(w: ref/i32 during a, x: ref/i32 during b, gg: ((ref/i32 during a) -> i32) -> i32, h: (ref/i32 during b) -> i32) -> ref/i32 during a\n";

    private const string PickF = "func pickv<T>(x: T, y: T) -> T => $abort(\"no\")\n" +
        "func u(w: ref/i32 during a, w2: ref/i32 during b, g: (ref/i32 during a) -> i32, h: (ref/i32 during b) -> i32) -> ";

    // A slot `T` bound invariantly by `a` and `b` (partners x and y) and covariantly by `r`, whose pattern also bounds it by `o`.
    private const string SlotPko = "func pko<T>(a: uniq/T, b: uniq/T, r: ref/T during o) -> () => ()\n" +
        "func caller(x: ref/i32, y: ref/i32, w: ref/i32, p: uniq/(ref/i32 during x), q: uniq/(ref/i32 during y), r: ref/(ref/i32 during x) during w) -> ()\n";

    // A construction: the enum's `a` is invariant at both payloads, beside its clause `k outlives a`.
    private const string EnumTwo = "enum E {a, u, k}\n    origin k outlives a\n    origin a outlives u\n    Two(uniq/(ref/i32 during a) during u, uniq/(ref/i32 during a) during u, ref/i32 during k)\n\n" +
        "func caller(x: ref/i32, y: ref/i32, w: ref/i32, p: uniq/(ref/i32 during x), q: uniq/(ref/i32 during y)) -> i32\n    origin w outlives y\n";

    // PLAN G1115 (review B1): an argument whose Type stores an Origin only through an identity premise (`T is uniq/Meter during a`).
    private const string OneOf = "func iu<S>(o: uniq/One<S>, key: ref/isize) -> uniq/S during o => $abort(\"no\")\n" +
        "func ir<S>(o: ref/One<S>, key: ref/isize) -> ref/S during o => $abort(\"no\")\n" +
        "struct Meter\n    public var n: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.n += 1\n" +
        "struct One<T>\n    Self is UniqIndexable<isize>\n    associate Element is T\n    var first: T\n    public init(first: T) => self.first = first@move\n" +
        "    public func index(self, key: ref/isize) -> ref/T during self => self.first@ref\n" +
        "    public func indexUniq(self: uniq/Self, key: ref/isize) -> uniq/T during self => self.first@uniq\n" +
        "func g(m: uniq/Meter) => m.bump()\nfunc f<T>(one: uniq/One<T>, w: ref/i32 during a) -> ";

    // PLAN G2044's input Types, well formed only when `a outlives b`: a raw layer over the two Origins, alone, in a Tuple (also nested and
    // second), in a fixed array, and its `Option` twin; and a join of two Tuples with `null` at that layer.
    private const string NullRaw = "raw/(ref/(ref/i32 during a) during b)";

    private const string NullTuple = "(" + NullRaw + ", i32)";

    private const string NullArray = "[1 of " + NullRaw + "]";

    private const string NullJoin = "if c => (null, 1) else => (null, 2)";

    // PLAN G2094's input Types: NullRaw's inner layer as a pair layer, whose s another input fixes, and a pair layer whose s and p two
    // inputs fix, p to the caller's own pair (OwnPair).
    private const string PairRaw = "raw/(s/(ref/i32 during a) during b)";

    private const string OwnPair = "raw/(ref/(s/(p/(ref/i32 during a) during c) during b) during b)";

    // A recursive callee's inputs after its pair input (ARecursiveCallsPremiseIsStatedInTheCalleesPatternTerms): V under s's layer b
    // stores c, and m, md fix c and d invariantly, so a call that passes md for m binds the callee's c to the caller's d.
    private const string CrossedInputs = "u: V, w: raw/(s/(ref/V during c) during b), y: ref/i32 during b, m: uniq/(ref/i32 during c), md: uniq/(ref/i32 during d), pc: ref/i32 during c, pd: ref/i32 during d, n: i32) -> i32\n";

    // A callee whose result `s/(ref/i32 during a) during b` needs `a outlives b`, which w's premise gives its definition
    // (AResultPremiseTheDefinitionProvesAddsNoRecordAtTheCall).
    private const string ResultPair = "func g<s/T>(t: s/T, z: uniq/(ref/i32 during a), w: raw/(ref/(ref/i32 during a) during b), y: uniq/(ref/i32 during b)) -> Option<s/(ref/i32 during a) during b>\n" +
        "    s is ref or uniq\n    return .None\n";

    // A callee whose pair application `s/V during e` an owner binding of s leaves as the slot V below w's layer b
    // (ASlotTheCallsBindingLeavesIsItsSolutionBelowTheLayer).
    private const string OwnerSlot = "func k<s/T, V>(t: s/T, u: V, w: raw/(ref/(s/V during e) during b), y: uniq/(ref/i32 during b)) -> i32\n    s is owner or ref\n    return 0\n";

    // Its caller's header: pa fixes V := `ref/i32 during a`, yb the layer b; `%` is the place of its twin's clause.
    private const string OwnerSlotCaller = "func f(pa: ref/i32 during a, yb: uniq/(ref/i32 during b)) -> i32\n%";

    // A Struct whose layer stores its Origin a, and a callee whose waiting input `Option<s2/U during q>` forms its own layer q over U
    // (AnAnnotatedOriginalIsTheLayerItsCallsBindingForms).
    private const string AnnBox = "struct Bx {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n";
    private const string AnnG = "func g<s2/U>(x: ref/i32 during q, y: Option<s2/U during q>) -> ref/i32 during q\n    s2 is ref\n    return x\n";

    // Callees whose result `Option<s2/U during q>` forms its own layer q over U (ACallsResultPremiseBoundsItsRegionUnderItsBinding).
    private const string AnnR = "func r<s2/U>(x: ref/i32 during q) -> Option<s2/U during q>\n    s2 is ref\n    return .None\n";
    private const string AnnR2 = "func r2<s2/U>(x: ref/i32 during q) -> (ref/i32 during q, Option<s2/U during q>)\n    s2 is ref\n    return (x, .None)\n";

    // s2 applied to the pair target U of r/U: below the layer the application forms, U is a slot.
    private const string AnnG5 = "func g5<s2/W, r/U>(x: ref/i32 during q, d: r/U, y: Option<s2/U during q>) -> ref/i32 during q\n    s2 is ref\n    r is owner or ref\n    return x\n";

    // The caller's header; `$` is the place of its twin's clause, and the call binds t.
    private const string AnnK = "func k(p: ref/i32 during e, o: ref/i32) -> i32\n$";

    // A constructor whose waiting input `Option<s2/U during q>` forms its own layer q over U.
    private const string AnnGc = "struct Gc<s2/U> {q}\n    s2 is ref\n    public let x: ref/i32 during q\n    public init(x: ref/i32 during q, y: Option<s2/U during q>) => self.x = x\n";

    // A Struct whose s its declaring occurrence `P<i32>` binds to owner.
    private const string OwnerOrRefP = "struct P<s/T>\n    s is owner or ref\n    public var t: s/T\n    public init(t: s/T) => self.t = t@move\n";

    // A Struct that holds `uniq/i32 during o` and its maker, by which a callee returns its `uniq/i32 during c` input as `Cell during c`.
    private const string OwnCell = "struct Cell {o}\n    public var v: Option<uniq/i32 during o>\n    public init() => self.v = .None\n" +
        "group U\n    public func mk(x: uniq/i32) -> Cell during x\n        var c = Cell.init()\n        c.v = .Some(x@move)\n        return c@move\n";

    // RS-F4's callees: `q` named by an argument that waits for the solve (`x`) and by a pair layer, so bounded there only where s2 is ref,
    // of an argument typed first (g5) or waiting too (g5w); their caller; the use that needs `n` to outlive the call's `t`; and a caller whose
    // Closure reads `t` (ReadT).
    private const string G5 = "func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n";

    private const string G5W = "func g5w<s2/U>(x: Option<ref/i32 during q>, y: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n";

    // M's rs-6g ruling 08:5x item 4's twins (rs-6g/impl/labels-p5.md): keep's `T is Owned` over g6's result `s2/U during q`, whose slot
    // exists only where s2 is ref, with q's source y only where a2 is ref; the caller's signature, then its body.
    private const string KeepG6 = "func keep<T>(value: T) -> isize\n    T is Owned\n    return 1\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc g6<s2/U, a2/W>(x: Option<ref/i32 during q>, y: a2/W during q) -> s2/U during q\n    s2 is owner or ref\n    a2 is owner or ref\n    return $abort(\"no\")\n";

    private const string KeepG6Call = "    s is owner or ref\n    a is owner or ref\n    let t = g6<s/i32, a/i32>(.Some(one()), z@move)\n    let n = keep(t)\n    return 0\n";

    // M's rs-6g ruling 13:5x's twins (labels rs-6g/rh/labels.md, rs-6g/impl/floor-once/labels-build.md): g5's call region t in a Closure
    // body, p where s is owner and (p and m) where s is ref, read by the returned Closure's input slot.
    private const string Pub3K = G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, v: ref/i32, e: ref/i32) -> ref/i32 during e\n    s is owner or ref\n    origin p outlives e\n    origin m outlives e\n";

    private const string Pub3F = "    let f = func [p, e] (x2: s/i32 during m)\n        let t = g5<s/i32>(.Some(p), x2@move)\n        return func [e, t] (y: ref/i32 during (t and e)) -> ref/i32 during e => y\n    let g = f(z@move)\n    return g(v)\n";

    // x.s of `var h: Option<C{x}>` in f's body, a `var` region with a lower end (k2's w) and no candidate: its caller k, then f's body with
    // x.s as t's argument (XsArgF) or as v's upper bound where s is ref (XsBoundF, over nn's `let l`, which has no candidate).
    private const string XsK = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" + G5 + "func k<s/T>(z: s/i32 during m, w: ref/i32, u: uniq/(ref/i32 during w)) -> i32\n    s is owner or ref\n";

    private const string XsArgF = "    let f = func [] (x2: s/i32 during m)\n        var h: Option<C{x}> = .None\n        let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n        let a: Option<ref/i32 during x.s> = .None\n        let t = g5<s/i32>(a, x2@move)\n        return func [] (y: uniq/(ref/i32 during t)) -> i32 => 0\n    let g = f(z@move)\n    return g(u@move)\n";

    private const string Nn = "func nn() -> ref/i32 during q => $abort(\"no\")\n";

    private const string XsBoundF = "    let f = func [] (x2: s/i32 during m)\n        let l = nn()\n        let t = g5<s/i32>(.Some(l), x2@move)\n        var h: Option<C{x}> = .None\n        let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n        let y0: Option<s/i32 during x.s> = .None\n        var v = t\n        let c = func [v] (y: Option<s/i32 during v>) -> i32 => 0\n        let e = c(y0@move)\n        return func [] (y: uniq/(ref/i32 during v)) -> i32 => 0\n    let g = f(z@move)\n";

    private const string Use1 = "func use1(y: ref/i32) -> i32 => 0\n";

    // A caller over G5 whose `var` b leaves for e, n over m alone (ALaterBoundOfACallsValueIsOneOfTheVarItNamesAloneInACase).
    private const string CasedB = G5 + Use1 + "func k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32, e0: ref/i32 during e) -> ref/i32 during e\n    s is owner or ref\n    origin p outlives e\n    origin n outlives m\n";

    private const string LaterCall = "    var b = p\n    let t = g5<s/i32>(.Some(b), z@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    let r = h(n)\n";

    private const string GivesB = "let c = func [b] () -> ref/i32 during e => b";

    // ACallsRegionThatWaitsIsSolvedAtItsBodysEnd's callees and callers.
    private const string LowOfTwoInputs = Takes + "func low(v: ref/i32 during k, u: ref/i32 during j) -> C{b}\n    origin b.s outlives k\n    origin b.s outlives j\n    return C.init()\n";

    private const string PicksE = Takes + "func tell(e: C during m, x: ref/i32 during m) -> i32 => 1\nfunc pick1(a: C during m) -> C during m => a@move\nfunc pick2(a: C during m, b: C during m) -> C during m => $abort(\"no\")\n" +
        "func f(a: C{p}, b: C{q}, w: ref/i32 during p.s, c: bool) -> i32\n";

    private const string InvariantOrLent = Takes + "func inv<s2/U>(v: s2/U during a, x: Option<ref/i32 during a>, h: C during a) -> ref/i32 during a\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
        "func f<s/T>(v: s/i32 during c, hh: C during h, m: Option<s/(ref/i32 during c) during h>, q0: ref/i32 during q) -> i32\n    s is owner or ref\n    origin q outlives c\n";

    private const string TellsR = "    let h = func [r@move] (z: ref/i32 during w) -> i32 => tell(r@move, z)\n    return h@move(w)\n";

    private const string CallG5 = Use1 + "func k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n";

    private const string NeedsT = "    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n";

    private const string Holds = "contract Holds<X>\nstruct S\n    Self is Holds<ref/i32 during static>\n    public init() => ()\n";

    // A callee whose result stores d's Origin o below q only where s2 is a borrow (`Option<ref/(s2/i32 during o) during q>`, SPEC 15.6.1),
    // a premise of that case alone, and its caller k, which reads the call's q at `h(n)` (RS-6h's K2 twins, artifacts/units/rs-6h/k2/).
    private const string ResB = "func g<s2/U>(b: ref/i32 during q, d: ref/i32 during o) -> (ref/i32 during q, Option<ref/(s2/i32 during o) during q>)\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + ResK;

    private const string ResK = "func k<s/T>(z: s/T, p: ref/i32, d: ref/i32 during a, n: ref/i32) -> i32\n";

    private const string ResI = "func g<s2/U>(b: ref/i32 during q, d: ref/i32 during i) -> (ref/i32 during q, Option<s2/(ref/i32 during i) during q>)\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1;

    private const string NeedsR = "    let r = t.0\n    let h: (ref/i32 during r) -> i32 = use1\n    return h(n)\n";

    private const string CallR = "func k<s/T>(p: ref/i32, z: s/i32 during m, r: ref/i32, n: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    origin m outlives r\n";

    private const string G5C = "struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc p0<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> C during q\n    s2 is owner or ref\n    return C.init()\nfunc f<s/T>(z: s/(ref/i32 during i) during m, r: ref/i32, v: ref/i32 during i) -> ref/i32 during r\n    s is owner or ref\n    origin m outlives r\n";

    private const string ReadT = "    let d = func [t] (w: ref/i32 during (t and r)) -> ref/i32 during r => w\n    return d(n)\n";

    // PLAN G2059 (A)'s callees and callers: q's result read as a Function Type (gw), q in a tuple's layer (g5t, gwt); a caller with a join's
    // condition `b`, z of `s/T` or annotated `during m` (with `n outlives m`).
    private const string GW = "func gw<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> (ref/i32 during q) -> i32\n    s2 is owner or ref\n    return $abort(\"no\")\n";

    private const string G5T = "func g5t<s2/U>(x: (Option<ref/i32 during q>, i32), y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n";

    private const string GWT = "func gwt<s2/U>(x: (Option<ref/i32 during q>, i32), y: s2/U during q) -> (ref/i32 during q) -> i32\n    s2 is owner or ref\n    return $abort(\"no\")\n";

    private const string CallB = Use1 + "func k<s/T>(p: ref/i32, b: bool, z: s/T, n: ref/i32) -> i32\n    s is owner or ref\n";

    private const string CallBM = Use1 + "func k<s/T>(p: ref/i32, b: bool, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n";

    // PLAN G2000 with RS-F4 (F's ruling 12): t is g5's region, p in every case and z's l where s is ref, met by value with n and q.
    private const string JoinG5 = JoinCallees + G5 + "func k1<s/T>(p: ref/i32, z: s/i32 during l, y: s/i32 during l, n: ref/i32, q: ref/i32, m: ref/i32) -> ref/i32 during m\n    s is owner or ref\n    origin p outlives m\n    origin n outlives m\n";

    private const string JoinG5Region = "    let t = g5<s/i32>(.Some(p), z@move)\n";

    // PLAN G2059 with G2043's cycle (artifacts/units/wait-i/impl/p/vc-wait-i_impl_p_cyc*): q and r1 opened without E, q bounded by r1 and
    // equal to u; the solution of q must be its region alone in the value call's one solve, as in a later run.
    private const string CycD = "struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n";

    private const string CycRest = "y: s2/U during q, x2: Option<ref/i32 during r1>, n: Option<ref/i32 during u>, y2: t2/W during r1) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r1 outlives q\n    origin q outlives u\n    origin u outlives q\n    return $abort(\"no\")\n";

    private const string CycKRest = "j: ref/i32, z: s/i32 during m, z2: s/i32 during m2, p: ref/i32) -> ref/i32 during p\n    s is owner or ref\n";

    private const string Cyc = CycD + "func gc<s2/U, t2/W>(x: Option<ref/i32 during q>, " + CycRest + "func k<s/T>(h: ref/i32, " + CycKRest;

    private const string CycRefD = CycD + "func gc<s2/U, t2/W>(x: Option<ref/D during q>, " + CycRest + "func k<s/T>(h: ref/D, " + CycKRest;

    private const string CycOut = "    origin j outlives p\n    origin m outlives p\n    origin m2 outlives p\n";

    private const string CycCall = "    let fv = gc<s/i32, s/i32>\n    let r = fv(.Some(h), z@move, .Some(j), .None, z2@move)\n";

    private const string CycsCall = "    let fv = gc<s/i32, s/i32>\n    let r = fv(.Some(h), z@move, .Some(j), .Some(p), z2@move)\n";

    private const string CycClo = "    let g = func [r] () -> ref/i32 during p => r\n    return g()\n";

    private const string CycErased = "func gce<s2/U, t2/W>(x: Option<() -> ref/i32 during q>, " + CycRest + "func k<s/T>(h: ref/i32, f1: () -> ref/i32 during h, " + CycKRest;

    private const string CycErasedCall = "    let r = gce<s/i32, s/i32>(.Some(f1@move), z@move, .Some(j), .None, z2@move)\n    return r\n";

    [Theory]
    [InlineData(NeedsStatic + "func caller(p: ref/i32) -> i32 => needsStatic(p)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "p", "requires p outlives static, which is not proven", null)]
    [InlineData(NeedsStatic + "func caller() -> i32\n    let local = 3\n    return needsStatic(local)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "local", "requires the borrow local outlives static, which is false", "local")]
    [InlineData(NeedsStatic + "func caller() -> i32\n    let local = 3\n    return needsStatic(local@ref)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "local@ref", "requires the borrow local@ref outlives static, which is false", "local@ref")]
    [InlineData(NeedsStatic + "func caller() -> i32 => needsStatic(5)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "5", "requires the borrow 5 outlives static, which is false", "5")]
    [InlineData(NeedsStatic + "func make() -> i32 => 4\nfunc caller() -> i32 => needsStatic(make())\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "make()", "requires the borrow make() outlives static, which is false", "make()")]
    [InlineData("func takePair(x: (ref/i32 during static, i32)) -> i32 => 1\nfunc caller(p: ref/i32) -> i32 => takePair((p, 1))\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "(p, 1)", "requires p outlives static, which is not proven", null)]
    [InlineData("func store(x: ref/i32, target: uniq/Array<ref/i32 during x>) -> ()\n    let local: i32 = 1\n    target@follow.append(local@ref)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "local@ref", "requires the borrow local@ref outlives x, which is false", "local@ref")]
    public void AnArgumentRelationIsJudgedAfterSelection(string body, string code, string text, string label, string? origin)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        var error = Assert.Single(check.Diagnostics);
        Assert.Equal((code, text, label), (error.Code, Text(source, error.Span), error.Label));
        Assert.Equal(code == nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) ? DiagnosticCategory.Language : DiagnosticCategory.Proof, error.Category);
        var reason = error.Reason!;
        Assert.Equal(["relation", "longer", "shorter", "source", "destination"], reason.Select(static x => x.Name));
        Assert.Equal(("outlives", "fit"), (reason[0].Value, reason[3].Value));
        if (origin is null)
        {
            Assert.Null(error.Related);
        }
        else
        {
            // A5's record relates the borrow that created the Loan as `borrow` beside its `origin` (R6-check H5; H3b T49, as A5 publishes
            // them until A6).
            Assert.Equal([("borrow", origin), ("origin", origin)], error.Related!.Select(x => (x.Role, Text(source, x.Span))));
        }
    }

    // SPEC 8.15.2, 15.6.5 (PLAN G809): a call's solve reads each bound's Semantics cases: `y`'s slot bounds put's `q` only in the `ref`
    // case, where the caller's `x` proves `p outlives q`, so put's `q` is the caller's `q`, valid in each case (rejected before G809);
    // without `x` the relation stays unproven: one record, as before R7-M256 (put's `q`, the call's region, is fixed at its call, so
    // no second record at `y@move`'s fit).
    [Theory]
    [InlineData("x: t/(ref/i32 during p) during q, ", "clean")]
    [InlineData("", "1*UnprovenOriginRelation_Kd")]
    public void ACallsBoundOfABorrowCaseIsMetByAPremiseOfThatCase(string premise, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            "func put<t/U>(q: ref/i32, y: t/U during q, r: ref/i32 during q) -> ref/i32 during q\n    t is owner or ref\n    return r\n" +
            $"func call<t/U>(q: ref/i32, p: ref/i32, {premise}y: t/U during p, r: ref/i32 during q) -> ref/i32 during q\n    t is owner or ref\n    return put(q, y@move, r)\n"));

    // SPEC 8.15.2 (PLAN G809, G834; DECISIONS R7-M256): valid in each Semantics case, as put's `a` there is the meet of the bounds that
    // case has. `a` has `u` in every case and `l1`, `l2` only where t, s is a borrow, which no premise proves to outlive `u`, so it
    // is the call's region, whose value is that meet in each case: accepted. Before R7-M256 the call's one solve for every case left
    // `l1` in its candidate where `s` alone is a borrow, where `w` does not hold: rejected (fail-first).
    [Fact]
    public void ACallInAGenericBodyIsSolvedInEachCase()
        => Assert.Equal("clean", DiagnosticCorpus.RecordProfile(
            "func put<t/U, s/W>(a: ref/i32, b: t/U during a, c: s/W during a) -> s/W during a\n    t is owner or ref\n    s is owner or ref\n    return c@move\n" +
            "func call<t/U, s/W>(u: ref/i32, l1: ref/i32, l2: ref/i32, f: ref/i32, w: t/(ref/i32 during l1) during l2, x2: s/(ref/i32 during l2) during f, " +
            "y2: ref/(ref/i32 during u) during f, a: ref/i32 during u, b: t/U during l1, c: s/W during l2) -> s/W during f\n" +
            "    t is owner or ref\n    s is owner or ref\n    return put(a, b@move, c@move)\n"));

    // SPEC 8.15.2, 15.3.6, 15.6.5 (PLAN G1801 (13); DECISIONS R7-M256): a callee Origin whose limits only some Semantics cases require
    // (`a: s2/U during q` given `s/T during o`, beside `b` given `static`) is the call's region, whose value is that case's meet in each
    // case: `static` where s is owner, `o` where s is ref. So a use needing `static` fails where s is ref (tw-call-body) and one needing
    // `o` holds in both (tw-call-body-v). A callee variable bounded through it (`origin q outlives r`) reads that value in turn (SPEC
    // 15.3.6; R7-M266): tw-call-clause, tw-call-clause-v; tw-cd-two at `v`; a chain of three, tw-cd-three; the clause on a nested call,
    // tw-cd-nest; a reader that is itself opened, adv-two-open; each with its -v twin, and adv-two-diff-v, whose two opened variables
    // read each other's value in turn. tw-cd-two, tw-cd-three, tw-cd-nest and adv-two-open were accepted before R7-M266 (fail-first).
    // A later call reads an earlier opened value through its every-case operands (tw-chain-short-v: `u` proves x3's limit, so pick2's `q` keeps
    // that value where s is owner) and through its earlier regions (tw-chain-keep-v: z's limit holds t1's region, which t2's value
    // names, so pick2's `q` folds nothing; tw-chain-keep, without `y`, keeps its record at `t3`): the guards of R7-M256's rejected
    // linear spellings of E. Each record: its code and the source at its span.
    [Theory]
    // tw-call-body
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pick<s/T>(x@move, p)\n    let w: ref/i32 during static = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // tw-call-body-v
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pick<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-call-clause
    [InlineData("func pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pick2<s/T>(x@move, p)\n    let w: ref/i32 during static = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // tw-call-clause-v
    [InlineData("func pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pick2<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-cd-two
    [InlineData("func pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let t = pick2<s/T>(x@move, p)\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "UnprovenOriginRelation_Kd@v")]
    // tw-cd-two-v
    [InlineData("func pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during static) -> i32\n    s is owner or ref\n    let t = pick2<s/T>(x@move, p)\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "")]
    // tw-cd-three
    [InlineData("func pick3<s2/U>(a: s2/U during q, b: ref/i32 during q, e: ref/i32 during r) -> ref/i32 during w\n    s2 is owner or ref\n    origin q outlives r\n    origin r outlives w\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let t = pick3<s/T>(x@move, p, p)\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "UnprovenOriginRelation_Kd@v")]
    // tw-cd-three-v
    [InlineData("func pick3<s2/U>(a: s2/U during q, b: ref/i32 during q, e: ref/i32 during r) -> ref/i32 during w\n    s2 is owner or ref\n    origin q outlives r\n    origin r outlives w\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during static) -> i32\n    s is owner or ref\n    let t = pick3<s/T>(x@move, p, p)\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "")]
    // tw-cd-nest
    [InlineData("func pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, y: s/T during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let t = pick2<s/T>(x@move, pick2<s/T>(y@move, p))\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "UnprovenOriginRelation_Kd@v")]
    // tw-cd-nest-v
    [InlineData("func pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, y: s/T during o, v: ref/i32 during static) -> i32\n    s is owner or ref\n    let t = pick2<s/T>(x@move, pick2<s/T>(y@move, p))\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "")]
    // adv-two-open
    [InlineData("func pick2b<s2/U>(a: s2/U during q, b: ref/i32 during q, a2: s2/U during r, b2: ref/i32 during r) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, y: s/T during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let t = pick2b<s/T>(x@move, p, y@move, p)\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "UnprovenOriginRelation_Kd@v")]
    // adv-two-diff-v
    [InlineData("func pick2b<s2/U>(a: s2/U during q, b: ref/i32 during q, a2: s2/U during r, b2: ref/i32 during r) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o1, y: s/T during o2) -> i32\n    s is owner or ref\n    let t = pick2b<s/T>(x@move, p, y@move, p)\n    let w: ref/i32 during (o1 and o2) = t\n    return 0\n\n", "")]
    // tw-chain-short-v
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during u, e1: ref/(ref/i32 during u) during d, e2: ref/(ref/i32 during c) during d, y: s/(ref/i32 during o) during u, x1: s/T during c, x2: s/T during c, x3: s/T during o) -> i32\n    s is owner or ref\n    let t1 = pick<s/T>(x1@move, p)\n    let t2 = pick<s/T>(x2@move, t1)\n    let t3 = pick2<s/T>(x3@move, t2)\n    let w: ref/i32 during d = t3\n    return 0\n\n", "")]
    // tw-chain-keep-v
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc mk<s2/U>(a: s2/U during q, b: ref/i32 during q, e: ref/i32 during q) -> s2/U during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during u, po: ref/i32 during o, e1: ref/(ref/i32 during u) during d, e2: ref/(ref/i32 during c) during d, y: s/(ref/i32 during o) during u, x1: s/T during c, x2: s/T during c, x3: s/T during u) -> i32\n    s is owner or ref\n    let t1 = pick<s/T>(x1@move, p)\n    let t2 = pick<s/T>(x2@move, t1)\n    let z = mk<s/T>(x3@move, t1, po)\n    let t3 = pick2<s/T>(z@move, t2)\n    let w: ref/i32 during d = t3\n    return 0\n\n", "")]
    // tw-chain-keep
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc pick2<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc mk<s2/U>(a: s2/U during q, b: ref/i32 during q, e: ref/i32 during q) -> s2/U during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during u, po: ref/i32 during o, e1: ref/(ref/i32 during u) during d, e2: ref/(ref/i32 during c) during d, x1: s/T during c, x2: s/T during c, x3: s/T during u) -> i32\n    s is owner or ref\n    let t1 = pick<s/T>(x1@move, p)\n    let t2 = pick<s/T>(x2@move, t1)\n    let z = mk<s/T>(x3@move, t1, po)\n    let t3 = pick2<s/T>(z@move, t2)\n    let w: ref/i32 during d = t3\n    return 0\n\n", "UnprovenOriginRelation_Kd@t3")]
    // c-case (PLAN G944; SPEC 8.3.2, 8.15.2; the owner's O-670 (a), O-674 (A)): a variable a Constraint of the candidate reads, its
    // Contract reference included, has a value by case as any other, and step five proves the Constraint in each Semantics case at the
    // region's value there, the verdicts combined by Conjunction: valid where each case's obligation is a premise (the -v rows),
    // UnprovenConstraint_Kd at the call where one case's is Unknown (tw-m-cons and its tuple, Box and second-argument forms, accepted
    // before G944: fail-first). Guards: a Contract argument naming no variable of the call, or one with one value in every case.
    // tw-m-cons-v2
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during static>\n    T is Eats<ref/i32 during o>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-r5-tup-v2
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<(ref/i32 during q, i32)>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<(ref/i32 during static, i32)>\n    T is Eats<(ref/i32 during o, i32)>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-r5-box-v2
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nstruct Box<E>\n    public let item: E\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<Box<ref/i32 during q>>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<Box<ref/i32 during static>>\n    T is Eats<Box<ref/i32 during o>>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-r5-fix: the Contract argument names static; q has a value by case
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during static>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during static>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-r5-par: r, which the Constraint reads, has one value; q has one by case
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickr<s2/U>(a: s2/U during q, b: ref/i32 during q, e: ref/i32 during r) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during r>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, e: ref/i32 during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during o>\n    let t = pickr<s/T>(x@move, p, e)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-r6-not-d: `i32 is not Eats<..>` holds whatever q is
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickn<s2/W, U>(a: s2/W during q, b: ref/i32 during q, u: ref/U) -> ref/i32 during q\n    s2 is owner or ref\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32) -> i32\n    s is owner or ref\n    let t = pickn<s/T, i32>(x@move, p, v)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-m-cons-v
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during o, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during o>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-m-cons-x: a Constraint that names no q, which has a value by case, and no proof of the case test reaches the trial
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<i32>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<i32>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-m-cons (G944, class 1): q has a value by case; its Constraint is Unknown where s is owner (static has only the premise o)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during o>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "UnprovenConstraint_Kd@pickc<s/T>(x@move, p")]
    // tw-r5-tup (G944, class 1): as tw-m-cons in a tuple
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<(ref/i32 during q, i32)>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<(ref/i32 during o, i32)>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "UnprovenConstraint_Kd@pickc<s/T>(x@move, p")]
    // tw-r5-box (G944, class 1): as tw-m-cons in a Box argument
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nstruct Box<E>\n    public let item: E\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<Box<ref/i32 during q>>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<Box<ref/i32 during o>>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "UnprovenConstraint_Kd@pickc<s/T>(x@move, p")]
    // tw-r5-two (G944, class 1): as tw-m-cons in a second Contract argument
    [InlineData("contract Eats2<A, B>\n    func eat(self: ref/Self, a: A, b: B) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats2<i32, ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats2<i32, ref/i32 during o>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "UnprovenConstraint_Kd@pickc<s/T>(x@move, p")]
    // tw-r5-two-v2 (G944): its V twin, each case's obligation a premise
    [InlineData("contract Eats2<A, B>\n    func eat(self: ref/Self, a: A, b: B) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats2<i32, ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats2<i32, ref/i32 during static>\n    T is Eats2<i32, ref/i32 during o>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-r6-differ-or-w (G944): tw-r6-differ-or's V twin without the Closure, Proven by Copy in each case
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pick<s2/U, X>(a: s2/U during q, b: ref/i32 during q, x: ref/X) -> ref/i32 during q\n    s2 is owner or ref\n    X is Eats<ref/i32 during q> or Copy\n    return $abort(\"no\")\nfunc k<s/T, Y>(p: ref/i32 during static, x: s/T during o, y: ref/Y) -> i32\n    s is owner or ref\n    Y is Copy\n    let t = pick<s/T, Y>(x@move, p, y)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // A result premise reads the region's value in turn (R7-M266).
    // tw-m-rp-v
    [InlineData("func pickr<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/(ref/i32 during q) during r\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc outer1(v: ref/(ref/i32 during i) during j) -> ref/i32 during j\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pickr<s/T>(x@move, p)\n    let w: ref/i32 during o = outer1(t)\n    return 0\n\n", "")]
    // tw-m-rp: dev's record alone
    [InlineData("func pickr<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/(ref/i32 during q) during r\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc outer1(v: ref/(ref/i32 during i) during j) -> ref/i32 during j\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pickr<s/T>(x@move, p)\n    let w: ref/i32 during static = outer1(t)\n    return 0\n\n", "UnprovenOriginRelation_Kd@outer1(t)")]
    // Fix A: a region with a value by case is fixed at its call, a fixed Origin equal to that value in each case, so a later use at its shorter end
    // is judged (tw-m-loc, tw-m-var: dev's record at `v`), also where a bound is finite
    // (tw-m-fin-v; tw-m-fin, V by 15.6.5's finite end and 15.3.6's meet law). E read through a variable is not tested (tw-m-fin2-i:
    // Refuted only, its SPEC records, since PLAN G1862 classes q by its value, counted under DECISIONS Q13; tw-r5-r13z, valid, is why).
    // A waiting position on the variable (tw-m-wait) and a retained Loan through it (tw-m-loan) keep dev's verdicts, as do
    // tw-m-keepf-v and tw-m-keepf, whose pickf names q inside its Function Type too (unchanged by PLAN G942).
    // tw-m-loc
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during n) -> i32\n    s is owner or ref\n    let t = pick<s/T>(x@move, p)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "UnprovenOriginRelation_Kd@v)")]
    // tw-m-loc-v
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during static) -> i32\n    s is owner or ref\n    let t = pick<s/T>(x@move, p)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // tw-m-var
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during n) -> i32\n    s is owner or ref\n    let t = pick<s/T>(x@move, p)\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "UnprovenOriginRelation_Kd@v")]
    // tw-m-var-v
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during static) -> i32\n    s is owner or ref\n    let t = pick<s/T>(x@move, p)\n    var c: ref/i32 during t = t\n    c = v\n    return 0\n\n", "")]
    // tw-m-fin
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: s/T during o, v: ref/i32 during n) -> i32\n    s is owner or ref\n    let a: i32 = 1\n    let t = pick<s/T>(x@move, a@ref)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // tw-m-fin-v
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: s/T during n, v: ref/i32 during n) -> i32\n    s is owner or ref\n    let a: i32 = 1\n    let t = pick<s/T>(x@move, a@ref)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // tw-m-fin-w
    [InlineData("func pickw<s2/U>(a: s2/U during q, b: ref/i32 during w) -> ref/i32 during q\n    s2 is owner or ref\n    origin w outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: s/T during o, v: ref/i32 during n) -> i32\n    s is owner or ref\n    let a: i32 = 1\n    let t = pickw<s/T>(x@move, a@ref)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // tw-m-fin-v-w
    [InlineData("func pickw<s2/U>(a: s2/U during q, b: ref/i32 during w) -> ref/i32 during q\n    s2 is owner or ref\n    origin w outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: s/T during n, v: ref/i32 during n) -> i32\n    s is owner or ref\n    let a: i32 = 1\n    let t = pickw<s/T>(x@move, a@ref)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // tw-m-fin2
    [InlineData("func pickw<s2/U>(a: s2/U during q, b: ref/i32 during w) -> ref/i32 during q\n    s2 is owner or ref\n    origin w outlives q\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during o) -> i32\n    s is owner or ref\n    let a: i32 = 1\n    let a2: i32 = 2\n    let t = pickw<s/T>(x@move, a@ref)\n    var c: ref/i32 during t = t\n    c = a2@ref\n    return 0\n\n", "")]
    // tw-m-fin2-i
    [InlineData("func pickw<s2/U>(a: s2/U during q, b: ref/i32 during w) -> ref/i32 during q\n    s2 is owner or ref\n    origin w outlives q\n    return $abort(\"no\")\nfunc k<s/T>(x: s/T during o) -> i32\n    s is owner or ref\n    let a: i32 = 1\n    let a2: i32 = 2\n    let t = pickw<s/T>(x@move, a@ref)\n    var c: ref/i32 during t = t\n    c = a2@ref\n    let w2: ref/i32 during o = t\n    return 0\n\n", "UnsatisfiedOriginRelation_Kd@a2@ref|UnsatisfiedOriginRelation_Kd@t|UnsatisfiedOriginRelation_Kd@t")]
    // tw-r5-r13z
    [InlineData("func put<t/U, s/W>(z: ref/i32 during w, b: t/U during q, c: s/W during q) -> s/W during q\n    t is owner or ref\n    s is owner or ref\n    origin w outlives q\n    return c@move\nfunc call<t/U, s/W>(u: ref/i32, l1: ref/i32, l2: ref/i32, f: ref/i32, w: t/(ref/i32 during l1) during l2, x2: s/(ref/i32 during l2) during f, y2: ref/(ref/i32 during u) during f, a: ref/i32 during u, b: t/U during l1, c: s/W during l2) -> s/W during f\n    t is owner or ref\n    s is owner or ref\n    return put(a, b@move, c@move)\n\n", "")]
    // tw-m-wait
    [InlineData("func pickj<s2/U>(a: s2/U during q, b: Option<ref/i32 during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pickj<s/T>(x@move, .Some(p))\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-m-wait-i
    [InlineData("func pickj<s2/U>(a: s2/U during q, b: Option<ref/i32 during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pickj<s/T>(x@move, .Some(p))\n    let w: ref/i32 during static = t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // tw-m-loan-v
    [InlineData("func pickw<s2/U>(a: s2/U during q, b: ref/i32 during w) -> ref/i32 during q\n    s2 is owner or ref\n    origin w outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: s/T during o) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = pickw<s/T>(x@move, a@ref)\n    let n = use1(t)\n    a = 2\n    return n\n\n", "")]
    // tw-m-loan
    [InlineData("func pickw<s2/U>(a: s2/U during q, b: ref/i32 during w) -> ref/i32 during q\n    s2 is owner or ref\n    origin w outlives q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: s/T during o) -> i32\n    s is owner or ref\n    var a: i32 = 1\n    let t = pickw<s/T>(x@move, a@ref)\n    a = 2\n    return use1(t)\n\n", "ComparisonLoanConflict_Kd@a = 2")]
    // tw-m-keepf-v
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: (ref/i32 during q) -> i32) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc mk<s2/U>(a: s2/U during q, b: ref/i32 during q, e: ref/i32 during q) -> s2/U during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during u, po: ref/i32 during o, e1: ref/(ref/i32 during u) during d, e2: ref/(ref/i32 during c) during d, y: s/(ref/i32 during o) during u, x1: s/T during c, x2: s/T during c, x3: s/T during u) -> i32\n    s is owner or ref\n    let t1 = pick<s/T>(x1@move, p)\n    let t2 = pick<s/T>(x2@move, t1)\n    let z = mk<s/T>(x3@move, t1, po)\n    let t3 = pickf<s/T>(z@move, t2, use1)\n    let w: ref/i32 during d = t3\n    return 0\n\n", "")]
    // tw-m-keepf
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: (ref/i32 during q) -> i32) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc mk<s2/U>(a: s2/U during q, b: ref/i32 during q, e: ref/i32 during q) -> s2/U during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during u, po: ref/i32 during o, e1: ref/(ref/i32 during u) during d, e2: ref/(ref/i32 during c) during d, x1: s/T during c, x2: s/T during c, x3: s/T during u) -> i32\n    s is owner or ref\n    let t1 = pick<s/T>(x1@move, p)\n    let t2 = pick<s/T>(x2@move, t1)\n    let z = mk<s/T>(x3@move, t1, po)\n    let t3 = pickf<s/T>(z@move, t2, use1)\n    let w: ref/i32 during d = t3\n    return 0\n\n", "UnprovenOriginRelation_Kd@t3")]
    // PLAN G942 (SPEC 15.3.6, 10.8; 3.8, 10.7): pickf's `q` is named inside its Function Type by the direction of the bound each position
    // gives. A Function input that gives none (use1's own per-call input) or an upper bound (use2's, two layers deep) leaves `q` its other upper
    // bounds, each in its own cases (SPEC 8.15.2): `static` where s is owner, `o` where s is ref. So `o` holds in each case (tw-call-fn-w,
    // tw-call-fn-nest-w), also with a waiting Function result that bounds it (tw-call-fn-wait, beside tw-wait-o's plain waiting part) and with a
    // waiting part that names it only at such an input (tw-call-fn-opt-w, its typed form -w2; tw-opt-j2, without a case). A typed Function value
    // fixed at `o` gives `q` a lower bound, and an invariant variable "uses its upper bounds for the covariant candidate" (15.3.6, Candidate): the
    // same values (tw-call-fn-h2). tw-call-fn-opt and tw-call-fn-hi2 are invalid where s is owner: the Closure's input slot is published as t's
    // Origin (15.8.2), `static` there, and `g(v)` needs `o outlives static`. Both take the located limit at `var t`, whose Origin differs by case at a
    // published slot (DECISIONS R7-M251). Owed: that relation, at `v` (11:14, 10:14).
    // tw-call-fn-w
    [InlineData("func pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: (ref/i32 during q) -> i32) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pickf<s/T>(x@move, p, use1)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-call-fn-nest-w
    [InlineData("func pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: ((ref/i32 during q) -> i32) -> i32) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use2(cb: (ref/i32 during static) -> i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pickf<s/T>(x@move, p, use2)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-call-fn-wait
    [InlineData("func pickh<s2/U>(a: s2/U during q, b: ref/i32 during q, c: Option<() -> ref/i32 during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, h: () -> ref/i32 during o) -> i32\n    s is owner or ref\n    let t = pickh<s/T>(x@move, p, .Some(h@move))\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-wait-o
    [InlineData("func pickw<s2/U>(a: s2/U during q, b: ref/i32 during q, c: Option<ref/i32 during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let t = pickw<s/T>(x@move, p, .Some(v))\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-call-fn-opt
    [InlineData("func pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: Option<(ref/i32 during q) -> i32>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let f = func [p] (x2: s/T during o)\n        var t = pickf<s/T>(x2@move, p, .Some(use1))\n        return func [] (z: ref/i32 during t) -> i32 => 0\n    let g = f(x@move)\n    return g(v)\n\n", "Unsupported_Kd@var t = pickf<s/T>(x")]
    // tw-call-fn-opt-w
    [InlineData("func pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: Option<(ref/i32 during q) -> i32>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    let t = pickf<s/T>(x@move, p, .Some(use1))\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-call-fn-opt-w2
    [InlineData("func pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: Option<(ref/i32 during q) -> i32>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, h: (ref/i32) -> i32) -> i32\n    s is owner or ref\n    let t = pickf<s/T>(x@move, p, .Some(h@move))\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-opt-j2
    [InlineData("func pk(b: ref/i32 during q, h: Option<(ref/i32 during q) -> i32>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32) -> i32\n    let t = pk(p, .Some(use1))\n    let w: ref/i32 during p = t\n    return 0\n\n", "")]
    // tw-call-fn-h2
    [InlineData("func pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: (ref/i32 during q) -> i32) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, h: (ref/i32 during o) -> i32) -> i32\n    s is owner or ref\n    let t = pickf<s/T>(x@move, p, h@move)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-call-fn-hi2
    [InlineData("func pickf<s2/U>(a: s2/U during q, b: ref/i32 during q, h: (ref/i32 during q) -> i32) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o, v: ref/i32 during o, h: (ref/i32 during o) -> i32) -> i32\n    s is owner or ref\n    let f = func [p] (x2: s/T during o, h2: (ref/i32 during o) -> i32)\n        var t = pickf<s/T>(x2@move, p, h2@move)\n        return func [] (z: ref/i32 during t) -> i32 => 0\n    let g = f(x@move, h@move)\n    return g(v)\n\n", "Unsupported_Kd@var t = pickf<s/T>(x")]
    // tw-f-rec-v (F's FC1): a recursive call's argument Origin is the callee's own Origin parameter, a fixed bound in every case (no variable end)
    [InlineData("func pick<s2/U>(a: s2/U during q, b: ref/i32 during q, w: ref/(ref/i32 during x) during q) -> ref/i32 during q\n    s2 is owner or ref\n    let f = func [b, w] (a2: s2/U during x)\n        var t = pick<s2/U>(a2@move, b, w)\n        return func [] (z: ref/i32 during t) -> i32 => 0\n    return b\n\n", "")]
    // G944's step five per Semantics case (SPEC 8.3.2, 8.15.2, 10.1 step 5; the owner's O-674 (A), O-675 (A)): each case's verdict
    // at the call region's value there, combined by Conjunction, so a Refuted case makes the candidate inapplicable and an Unknown one
    // leaves the Constraint unproven, with the cases it was found under in the record; a bound that its own case's premises prove
    // to outlive E leaves the value there. tw-g944-two was accepted and tw-g944-sel-st rejected before G944 (fail-first); tw-g944-wf2-i and
    // tw-g944-wf3 (record changes) and tw-g944-lit and tw-g944-ovl (named narrowings) take the located limit at the written callee.
    // tw-g944-e (G944): the ref case's o has no premise, the owner case's static is one (SPEC 8.3.2). O-757 C1 (o757 ruling 13,
    // counted): the call's per-case read reaches G944's located limit, until G944's per-case rule lands.
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during static>\n    let t = pickc<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "Unsupported_Kd@pickc<s/T>(x@move, p")]
    // tw-g944-not (G944): Refuted where s is ref, Unknown where s is owner: the Conjunction refutes (O-674 (A))
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pickn<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during o>\n    let t = pickn<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "NoApplicableOverload_Kd@pickn<s/T>(x@move, p")]
    // tw-g944-two (G944, class 1): the mixed cases have no premise; O-757 C1 (o757 ruling 13, counted): G944's located limit, as tw-g944-e
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\nfunc pick2<s2/U, t2/W>(a: s2/U during q, b: t2/W during q, c: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\nfunc k<s/T, t/V>(p: ref/i32 during static, x: s/T during l1, y: t/V during l2) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during static>\n    T is Eats<ref/i32 during (l1 and l2)>\n    let r = pick2<s/T, t/V>(x@move, y@move, p)\n    return 0\n\n", "Unsupported_Kd@pick2<s/T, t/V>(x@mo")]
    // tw-g944-sel (G944): the first pickn is Refuted where s is ref, so inapplicable
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc pickn<s2/U>(a: s2/U during q, b: ref/i32 during q, tag: i32 = 0) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during o>\n    let t = pickn<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-g944-sel-st (G944): Refuted where s is owner, inapplicable at the trial (O-674 (A))
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc pickn<s2/U>(a: s2/U during q, b: ref/i32 during q, tag: i32 = 0) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during static>\n    let t = pickn<s/T>(x@move, p)\n    let w: ref/i32 during o = t\n    return 0\n\n", "")]
    // tw-g944-wf (G944): one value in every case; the ref case's premise drops e
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickw<s2/U>(a: ref/(s2/U during q) during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc k<s/T>(x: ref/(s/T during e) during v) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during v>\n    let t = pickw<s/T>(x)\n    let w: ref/i32 during v = t\n    return 0\n\n", "")]
    // tw-g944-wf2 (G944): each case's value a premise, less the bound that its premises make superfluous (O-675 (A))
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickw2<s2/U, t2/W>(a: s2/U during q, b: ref/(t2/W during q) during q) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, y: ref/(t/V during e) during v) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during v>\n    T is Eats<ref/i32 during (v and o)>\n    let r = pickw2<s/T, t/V>(x@move, y)\n    return 0\n\n", "")]
    // tw-g944-wf2-i (G944): Unknown where s is ref (O-674 (A))
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickw2<s2/U, t2/W>(a: s2/U during q, b: ref/(t2/W during q) during q) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, y: ref/(t/V during e) during v) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during v>\n    let r = pickw2<s/T, t/V>(x@move, y)\n    return 0\n\n", "Unsupported_Kd@pickw2<s/T, t/V>(x@m")]
    // tw-g944-trim (G944): a bound that its case's premises prove to outlive E leaves the value
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc put<t2/U, X>(z: ref/i32 during w, b: t2/U during q, x: ref/X) -> ref/i32 during q\n    t2 is owner or ref\n    origin w outlives q\n    X is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc call<t/U, Y>(u: ref/i32, l1: ref/i32, m: t/(ref/i32 during l1) during u, a: ref/i32 during u, b: t/U during l1, y: ref/Y) -> i32\n    t is owner or ref\n    Y is Eats<ref/i32 during u>\n    let r = put(a, b@move, y)\n    return 0\n\n", "")]
    // tw-g944-wf3 (G944): trim's twin, the located limit
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc k<s/T>(p: ref/i32 during e, x: s/T during v, y: ref/(s/i32 during e) during v) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during e>\n    T is Eats<ref/i32 during v>\n    let t = pickc<s/T>(x@move, p)\n    return 0\n\n", "Unsupported_Kd@pickc<s/T>(x@move, p")]
    // tw-g944-wf4 (G944): wf3's guard
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickc<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc k<s/T>(p: ref/i32 during e, x: s/T during v, y: ref/(s/i32 during e) during v) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during e>\n    T is Eats<ref/i32 during (e and v)>\n    let t = pickc<s/T>(x@move, p)\n    return 0\n\n", "")]
    // tw-g944-lit (G944): a Literal argument; the located limit at the written callee (B1)
    [InlineData("contract Eats2<A, B>\n    func eat(self: ref/Self, a: A, b: B) -> i32\n\nfunc pick2<s2/U, t2/W, N>(a: s2/U during q, b: t2/W during q, c: ref/i32 during q, n: N) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    U is Eats2<ref/i32 during q, N>\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(p: ref/i32 during e, x: s/T during l1, w: t/V during l2, y: ref/(s/i32 during l2) during e) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats2<ref/i32 during e, i32>\n    T is Eats2<ref/i32 during (e and l2), i32>\n    T is Eats2<ref/i32 during (e and l1 and l2), i32>\n    let r = pick2(x@move, w@move, p, 1)\n    return 0\n\n", "Unsupported_Kd@pick2(x@move, w@move")]
    // tw-g944-ovl (G944): an overload; the located limit (BU-22's selection rule, a named narrowing)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pick2<s2/U, t2/W>(a: s2/U during q, b: t2/W during q, c: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    return $abort(\"no\")\n\nfunc pick2<s2/U, t2/W>(a: s2/U during q, b: t2/W during q, c: ref/i32 during q, d: i32 = 0) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(p: ref/i32 during e, x: s/T during l1, w: t/V during l2, y: ref/(s/i32 during l2) during e) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during e>\n    T is Eats<ref/i32 during (e and l2)>\n    T is Eats<ref/i32 during (e and l1 and l2)>\n    let r = pick2<s/T, t/V>(x@move, w@move, p)\n    return 0\n\n", "Unsupported_Kd@pick2<s/T, t/V>(x@mo")]
    // tw-g944-chain-cr-own (G944 r1.5): q and r both with a value by case, r reading q in turn (R7-M266); y adds a case's own premise
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pick3<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, d: ref/i32 during r) -> ref/i32 during r\n    s2 is owner or ref\n    t2 is owner or ref\n    origin q outlives r\n    U is Eats<ref/i32 during q>\n    W is Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(p: ref/i32 during static, x: s/T during o, w: t/V during l, y: ref/(s/i32 during l2) during e) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during static>\n    T is Eats<ref/i32 during o>\n    V is Eats<ref/i32 during static>\n    V is Eats<ref/i32 during o>\n    V is Eats<ref/i32 during l>\n    V is Eats<ref/i32 during (o and l)>\n    let z = pick3<s/T, t/V>(x@move, p, w@move, p)\n    return 0\n\n", "")]
    // G944 (SPEC 15.3.6: "Each case keeps its own bounds and the premises of its proofs"; 8.15.2; 10.1): a Constraint that names a call's region is
    // judged in each case at that case's value, never at a meet that is no case's own. Unknown in a case keeps the candidate, whose Constraint is then
    // not proven; Refuted in one gives way to the next. Until RegionSolution's landing II these calls took the located limit. Labels, blind: set
    // 1225-m-rv, where a row names no other.
    // tw-g944-oneway-i (G944): the owner's O-706 program. By O-1048 (D′) (was the located limit under O-710 (a)): where t is owner r reaches nothing
    // and takes no part in q (SPEC 15.3.6, per case), so q is o and the first pickn's `not Eats<o>` is Refuted: the second pickn is selected
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, c: t2/W during r) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, c: t2/W during r, tag: i32 = 0) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, w: t/V during l) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during o>\n    let z = pickn<s/T, t/V>(x@move, w@move)\n    return 0\n\n", "")]
    // tw-g944-oneway-fold-i: q has no value, o, (l3 and l) or (o and l3 and l), never (o and l): Unknown in every case, so no fall back to the second pickn (I .88)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, c: t2/W during r, e: t2/W during q) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, c: t2/W during r, e: t2/W during q, tag: i32 = 0) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, w: t/V during l, w3: t/V during l3) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during (o and l)>\n    let z = pickn<s/T, t/V>(x@move, w@move, w3@move)\n    return 0\n\n", "UnprovenConstraint_Kd@pickn<s/T, t/V>(x@mo")]
    // tw-g944-oneway-fold-v (G944): its V side: dev's one judgment refutes and falls back; the candidate is kept (a named narrowing, O-678 (A)); accepted since c1b-3 commit 2 (each case reads its own bounds of q), at its label
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, c: t2/W during r, e: t2/W during q) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, c: t2/W during r, e: t2/W during q, tag: i32 = 0) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, w: t/V during l, w3: t/V during l3) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during (o and l and l3)>\n    let z = pickn<s/T, t/V>(x@move, w@move, w3@move)\n    return 0\n\n", "")]
    // tw-g944-fold-col-i: the same through a plain column: u is g, (g and o), (g and l3 and l) or (g and o and l3 and l), never (o and l and g) (I .88)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during p, c: t2/W during r, e: t2/W during p, b: ref/i32 during p, d: ref/i32 during u) -> ref/i32 during p\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives u\n    origin p outlives u\n    U is not Eats<ref/i32 during u>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during p, c: t2/W during r, e: t2/W during p, b: ref/i32 during p, d: ref/i32 during u, tag: i32 = 0) -> ref/i32 during p\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives u\n    origin p outlives u\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, w: t/V during l, w3: t/V during l3, y: ref/i32 during g) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during (o and l and g)>\n    let z = pickn<s/T, t/V>(x@move, w@move, w3@move, y, y)\n    return 0\n\n", "UnprovenConstraint_Kd@pickn<s/T, t/V>(x@mo")]
    // tw-g944-fold-chain-i: the same through r -> m -> q: q is g, (o and g), (l3 and l and g) or (o and l3 and l and g) (I .88)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, c: t2/W during r, e: t2/W during q, b: ref/i32 during m) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives m\n    origin m outlives q\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, c: t2/W during r, e: t2/W during q, b: ref/i32 during m, tag: i32 = 0) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives m\n    origin m outlives q\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, w: t/V during l, w3: t/V during l3, y: ref/i32 during g) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during (o and l and g)>\n    let z = pickn<s/T, t/V>(x@move, w@move, w3@move, y)\n    return 0\n\n", "UnprovenConstraint_Kd@pickn<s/T, t/V>(x@mo")]
    // tw-g944-lasso-pos-same-v: r and p are one variable; q is g, (g and o), (g and l and l2) or (g and o and l and l2), each a written premise (V .92)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickp<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, d: t2/W during p) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(h: ref/i32 during g, x: s/T during o, w: t/V during l, w2: t/V during l2) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during g>\n    T is Eats<ref/i32 during (g and o)>\n    T is Eats<ref/i32 during (g and l and l2)>\n    T is Eats<ref/i32 during (g and o and l and l2)>\n    let z = pickp<s/T, t/V>(x@move, h, w@move, w2@move)\n    return 0\n\n", "")]
    // tw-g944-lasso-pos-v (G944): the same with g2 above r
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickp<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, d: t2/W during p, e: ref/i32 during r) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    U is Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(h: ref/i32 during g, x: s/T during o, w: t/V during l, w2: t/V during l2, h2: ref/i32 during g2) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during (g and g2)>\n    T is Eats<ref/i32 during (g and o and g2)>\n    T is Eats<ref/i32 during (g and g2 and l and l2)>\n    T is Eats<ref/i32 during (g and o and g2 and l and l2)>\n    let z = pickp<s/T, t/V>(x@move, h, w@move, w2@move, h2)\n    return 0\n\n", "")]
    // tw-g944-tl-lasso-n-v: q is g or (g and o) where t is owner, both written premises, so the `not` clause is Refuted there and the second pickn is selected (V .90)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, d: t2/W during p) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, d: t2/W during p, tag: i32 = 0) -> ref/i32 during q\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(h: ref/i32 during g, x: s/T during o, w: t/V during l, w2: t/V during l2) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during g>\n    T is Eats<ref/i32 during (g and o)>\n    let z = pickn<s/T, t/V>(x@move, h, w@move, w2@move)\n    return 0\n\n", "")]
    // tw-g944-dep-order-i: r is u where t is owner and (u and l and l2) where t is ref, without g, and no premise states either (I .92)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc picky<U, t2/W>(a: U, b: ref/i32 during q, c: t2/W during r, d: t2/W during p, e: ref/i32 during y) -> ref/i32 during q\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    origin y outlives r\n    U is Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc k<T, t/V>(h: ref/i32 during g, x: T, w: t/V during l, w2: t/V during l2, h2: ref/i32 during u) -> i32\n    t is owner or ref\n    T is Eats<ref/i32 during (g and u)>\n    T is Eats<ref/i32 during (g and u and l and l2)>\n    let z = picky<T, t/V>(x@move, h, w@move, w2@move, h2)\n    return 0\n\n", "UnprovenConstraint_Kd@picky<T, t/V>(x@move")]
    // tw-g944-dep-inc-i: r has no value where t is owner and is l where t is ref: Refuted in no case, so the first pickn stays (I .80)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<U, t2/W>(x: U, b: ref/i32 during q, c: t2/W during r, d1: ref/i32 during m1, d2: ref/i32 during m2) -> ref/i32 during p\n    t2 is owner or ref\n    origin r outlives q\n    origin p outlives r\n    origin p outlives m1\n    origin p outlives m2\n    U is not Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc pickn<U, t2/W>(x: U, b: ref/i32 during q, c: t2/W during r, d1: ref/i32 during m1, d2: ref/i32 during m2, tag: i32 = 0) -> ref/i32 during p\n    t2 is owner or ref\n    origin r outlives q\n    origin p outlives r\n    return $abort(\"no\")\n\nfunc k<T, t/V>(h: ref/i32 during g, x: T, w: t/V during l, ha: ref/i32 during a1, hb: ref/i32 during b1) -> i32\n    t is owner or ref\n    T is Eats<ref/i32 during g>\n    let z = pickn<T, t/V>(x@move, h, w@move, ha, hb)\n    return 0\n\n", "UnprovenConstraint_Kd@pickn<T, t/V>(x@move")]
    // RS-F4: p's lower bounds r, m1 and m2 share its reading cycle, so p gives r nothing and r is dep-inc-i's: f4-dep-cmp-i's clause has no premise
    // at l (I .86); f4-dep-inc-v's is proven whatever r is (V .88)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<U, t2/W>(x: U, b: ref/i32 during q, c: t2/W during r, d1: ref/i32 during m1, d2: ref/i32 during m2) -> ref/i32 during p\n    t2 is owner or ref\n    origin r outlives q\n    origin p outlives r\n    origin p outlives m1\n    origin p outlives m2\n    U is Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc pickn<U, t2/W>(x: U, b: ref/i32 during q, c: t2/W during r, d1: ref/i32 during m1, d2: ref/i32 during m2, tag: i32 = 0) -> ref/i32 during p\n    t2 is owner or ref\n    origin r outlives q\n    origin p outlives r\n    return $abort(\"no\")\n\nfunc k<T, t/V>(h: ref/i32 during g, x: T, w: t/V during l, ha: ref/i32 during a1, hb: ref/i32 during b1) -> i32\n    t is owner or ref\n    origin ha outlives hb\n    T is Eats<ref/i32 during a1>\n    T is Eats<ref/i32 during (a1 and l)>\n    let z = pickn<T, t/V>(x@move, h, w@move, ha, hb)\n    return 0\n\n", "UnprovenConstraint_Kd@pickn<T, t/V>(x@move")]
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<U, t2/W>(x: U, b: ref/i32 during q, c: t2/W during r, d1: ref/i32 during m1, d2: ref/i32 during m2) -> ref/i32 during p\n    t2 is owner or ref\n    origin r outlives q\n    origin p outlives r\n    origin p outlives m1\n    origin p outlives m2\n    U is Eats<ref/i32 during r> or Copy\n    return $abort(\"no\")\n\nfunc pickn<U, t2/W>(x: U, b: ref/i32 during q, c: t2/W during r, d1: ref/i32 during m1, d2: ref/i32 during m2, tag: i32 = 0) -> ref/i32 during p\n    t2 is owner or ref\n    origin r outlives q\n    origin p outlives r\n    return $abort(\"no\")\n\nfunc k<T, t/V>(h: ref/i32 during g, x: T, w: t/V during l, ha: ref/i32 during a1, hb: ref/i32 during b1) -> i32\n    t is owner or ref\n    T is Copy\n    let z = pickn<T, t/V>(x@move, h, w@move, ha, hb)\n    return 0\n\n", "")]
    // tw-g944-fold-order-i: r is (u and m) or (u and m and l), proven; q is (g and u and m) with o and with l and l3 in their cases, never a premise's meet: Unknown (I .88)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, e: t2/W during q, d: ref/i32 during y, f: ref/i32 during p) -> ref/i32 during r\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    origin y outlives r\n    U is Eats<ref/i32 during r>\n    U is not Eats<ref/i32 during q>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, e: t2/W during q, d: ref/i32 during y, f: ref/i32 during p, tag: i32 = 0) -> ref/i32 during r\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    origin y outlives r\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, h: ref/i32 during g, w: t/V during l, w3: t/V during l3, h2: ref/i32 during u, h4: ref/i32 during m) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during (u and m)>\n    T is Eats<ref/i32 during (u and m and l)>\n    T is Eats<ref/i32 during (g and u and m and l and o)>\n    let z = pickn<s/T, t/V>(x@move, h, w@move, w3@move, h2, h4)\n    return 0\n\n", "UnprovenConstraint_Kd@pickn<s/T, t/V>(x@mo")]
    // tw-g944-fold-order-v: r and p are one variable, (u and m) or (u and m and l), both written premises (V .92)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, e: t2/W during q, d: ref/i32 during y, f: ref/i32 during p) -> ref/i32 during r\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    origin y outlives r\n    U is Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, e: t2/W during q, d: ref/i32 during y, f: ref/i32 during p, tag: i32 = 0) -> ref/i32 during r\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    origin y outlives r\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, h: ref/i32 during g, w: t/V during l, w3: t/V during l3, h2: ref/i32 during u, h4: ref/i32 during m) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during (u and m)>\n    T is Eats<ref/i32 during (u and m and l)>\n    let z = pickn<s/T, t/V>(x@move, h, w@move, w3@move, h2, h4)\n    return 0\n\n", "")]
    // tw-g944-dep-same-v: the same with y at g: (g and m) or (g and m and l), both written premises (V .92)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, e: t2/W during q, d: ref/i32 during y, f: ref/i32 during p) -> ref/i32 during r\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    origin y outlives r\n    U is Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc pickn<s2/U, t2/W>(a: s2/U during q, b: ref/i32 during q, c: t2/W during r, e: t2/W during q, d: ref/i32 during y, f: ref/i32 during p, tag: i32 = 0) -> ref/i32 during r\n    s2 is owner or ref\n    t2 is owner or ref\n    origin r outlives q\n    origin r outlives p\n    origin p outlives r\n    origin y outlives r\n    return $abort(\"no\")\n\nfunc k<s/T, t/V>(x: s/T during o, h: ref/i32 during g, w: t/V during l, w3: t/V during l3, h4: ref/i32 during m) -> i32\n    s is owner or ref\n    t is owner or ref\n    T is Eats<ref/i32 during (g and m)>\n    T is Eats<ref/i32 during (g and m and l)>\n    let z = pickn<s/T, t/V>(x@move, h, w@move, w3@move, h, h4)\n    return 0\n\n", "")]
    // tw-g944-dep-res-v (G944): p, named only by the result, is at no position (PLAN G1862), so its lower bound is no departure and the call
    // is read per case: accepted, a widening from dev's UnprovenConstraint_Kd (M's ruling 42)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickr<U, t2/W>(a: U, c: t2/W during r) -> ref/i32 during p\n    t2 is owner or ref\n    origin p outlives r\n    U is Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc k<T, t/V>(h: ref/i32 during g, x: T, w: t/V during l) -> i32\n    t is owner or ref\n    T is Eats<ref/i32 during g>\n    T is Eats<ref/i32 during (g and l)>\n    let z: ref/i32 during g = pickr<T, t/V>(x@move, w@move)\n    return 0\n\n", "")]
    // tw-g944-dep-over-i: p, at no position, has no candidate (15.3.6's "instead": r and m lead nowhere below it), so it gives r nothing, r is l where t
    // is ref, and `T is Eats<l>` follows from no premise (I .84, set 1225-m-yy)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickr<U, t2/W>(a: U, b: ref/i32 during m, c: t2/W during r) -> ref/i32 during p\n    t2 is owner or ref\n    origin p outlives r\n    origin p outlives m\n    U is Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc k<T, t/V>(h: ref/i32 during g, x: T, w: t/V during l) -> i32\n    t is owner or ref\n    T is Eats<ref/i32 during g>\n    T is Eats<ref/i32 during (g and l)>\n    let z = pickr<T, t/V>(x@move, h, w@move)\n    return 0\n\n", "UnprovenConstraint_Kd@pickr<T, t/V>(x@move")]
    // tw-g944-dep-over-n-i: dep-over-i under a `not` clause: Unknown there, never Refuted, so the first pickr stays (I .83, set 1225-m-yy)
    [InlineData("contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickr<U, t2/W>(a: U, b: ref/i32 during m, c: t2/W during r) -> ref/i32 during p\n    t2 is owner or ref\n    origin p outlives r\n    origin p outlives m\n    U is not Eats<ref/i32 during r>\n    return $abort(\"no\")\n\nfunc pickr<U, t2/W>(a: U, b: ref/i32 during m, c: t2/W during r, tag: i32 = 0) -> ref/i32 during p\n    t2 is owner or ref\n    origin p outlives r\n    origin p outlives m\n    return $abort(\"no\")\n\nfunc k<T, t/V>(h: ref/i32 during g, x: T, w: t/V during l) -> i32\n    t is owner or ref\n    T is Eats<ref/i32 during (g and l)>\n    let z = pickr<T, t/V>(x@move, h, w@move)\n    return 0\n\n", "UnprovenConstraint_Kd@pickr<T, t/V>(x@move")]
    // SPEC 15.3.6 ("What is only checked", "No candidate": a region is "never replaced by `static`"), 10.1: a Constraint gives the region it names no bound. con-ty-v: w bounds a0 in every case. con-ty-i:
    // where s is owner a0 has no candidate, and S is no Holds of it; con-ty2-i: in the one case. con-fn-i: where s is ref a0 is a, and `a outlives c` is not given. Labels, blind: .92, .68, .68, .92 (f-1225do).
    [InlineData(Holds + "func g<s2/U, F>(v: s2/U during a0, f: F, w: ref/i32 during a0) -> i32\n    s2 is owner or ref\n    F is Holds<ref/i32 during a0>\n    return 0\nfunc h<s/T>(v: s/i32 during static, w: ref/i32 during static) -> i32\n    s is owner or ref\n    return g(v@move, S.init(), w)\n", "")]
    [InlineData(Holds + "func g<s2/U, F>(v: s2/U during a0, f: F) -> i32\n    s2 is owner or ref\n    F is Holds<ref/i32 during a0>\n    return 0\nfunc h<s/T>(v: s/i32 during static) -> i32\n    s is owner or ref\n    return g(v@move, S.init())\n", "UnprovenConstraint_Kd@g(v@move, S.init())")]
    [InlineData(Holds + "func g<F>(v: Option<ref/i32 during a0>, f: F) -> i32\n    F is Holds<ref/i32 during a0>\n    return 0\nfunc h() -> i32\n    let e: Option<ref/i32> = .None\n    return g(e, S.init())\n", "UnprovenConstraint_Kd@g(e, S.init())")]
    [InlineData("func g<s2/U, F>(v: s2/U during a0, f: F) -> i32\n    s2 is owner or ref\n    F is (ref/i32 during a0) -> i32\n    return 0\nfunc h<s/T>(v: s/i32 during a, n: ref/i32 during c, f: (ref/i32 during c) -> i32) -> i32\n    s is owner or ref\n    return g(v@move, f@move)\n", "UnprovenConstraint_Kd@g(v@move, f@move)")]
    // RS-F4 (SPEC 15.3.6, 8.15.2, 15.4.4; DECISIONS R7-M256 as amended): a variable that a waiting argument (`.Some(p)`) bounds too has
    // in each case the bounds of that case alone, `z`'s m only where s is ref: where s is owner
    // t is p alone. Before, every case had m, so a program that needs p there was accepted through m (the -i rows not marked
    // guard: fail-first) and a valid one that does not need m there was rejected (f4-lo-v, f4-ncase-v, r-clb2-v, r-thr-v: fail-first).
    // q13-r5f-i, q13-r5u-v (the bound a `var`'s region), f4-np-i (no premise on n), f4-np-v
    [InlineData(G5 + CallG5 + "    origin n outlives m\n    let t = g5<s/i32>(.Some(p), z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5 + CallG5 + "    origin n outlives m\n    origin n outlives p\n    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(p), lv@move)\n" + NeedsT, "")]
    [InlineData(G5 + CallG5 + "    let t = g5<s/i32>(.Some(p), z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5 + CallG5 + "    origin n outlives p\n    let t = g5<s/i32>(.Some(p), z@move)\n" + NeedsT, "")]
    // r-vars, r-free: in every case t's one bound is a `var`'s region with the candidate p (`.Some(lvp)`), or a call's region without a candidate
    // (`.Some(nn())`). Where s is owner t is that region, from which the body's relations lead to no fixed Origin, so `h(n)` asks nothing. Where s is
    // ref m bounds t too: t is (lvp's region and m), and "an operand that is an inferred region with a candidate also gives that candidate as a
    // choice" (SPEC 15.6.5), so n must outlive (p and m); or t is m alone, for a region without a candidate "gives the candidate nothing" (15.3.6,
    // What a bound gives). `n outlives m` proves both (-v); without it both are Unknown (-i). mv-fvw-v: lvp's shape where every argument waits.
    // r-vcw-v and its value call: `.Some(p)` bounds t by the fixed Origin p in every case (PLAN G1921), so `e = .Some(nz@move)` needs nn to outlive
    // t's value, Unknown at `nz@move` (SPEC 15.3.6, 15.6.5; I by a blind label, artifacts/units/rs-f3/c2b/attack3/state.md)
    // r-vars-i, r-vars-v
    [InlineData(G5 + CallG5 + "    var lvp = p\n    let t = g5<s/i32>(.Some(lvp), z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5 + CallG5 + "    origin n outlives m\n    var lvp = p\n    let t = g5<s/i32>(.Some(lvp), z@move)\n" + NeedsT, "")]
    // r4-vars-out-i, r4-vars-c-i (I; brief c1b-3 r4, labels-r2.md "## r4"): r-vars-i's region read against c, where t's candidate p is
    // checked against c (`.Some(t)` at `during c`), and in a Closure that carries t (`c outlives t`, no premise); both Unknown
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32 during c) -> i32\n    s is owner or ref\n    var lvp = p\n    let t = g5<s/i32>(.Some(lvp), z@move)\n    let e: Option<ref/i32 during c> = .Some(t)\n    return 0\n", "UnprovenOriginRelation_Kd@t)|UnprovenOriginRelation_Kd@t)")]
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32 during c) -> i32\n    s is owner or ref\n    var lvp = p\n    let t = g5<s/i32>(.Some(lvp), z@move)\n    let h = func [t@move] (y: ref/i32 during c) -> ref/i32 during t => y\n    return 0\n", "UnprovenOriginRelation_Kd@y")]
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, nz: s/i32 during nn) -> i32\n    s is owner or ref\n    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(p), lv@move)\n    var e: Option<s/i32 during t> = .None\n    e = .Some(nz@move)\n    return 0\n", "UnprovenOriginRelation_Kd@nz@move)")]
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, nz: s/i32 during nn) -> i32\n    s is owner or ref\n    var lv: s/i32 = z@move\n    let fv = g5<s/i32>\n    let t = fv(.Some(p), lv@move)\n    var e: Option<s/i32 during t> = .None\n    e = .Some(nz@move)\n    return 0\n", "UnprovenOriginRelation_Kd@nz@move)")]
    // r-free-i, r-free-v
    [InlineData("func nn() -> ref/i32 during q => $abort(\"no\")\n" + G5 + CallG5 + "    let t = g5<s/i32>(.Some(nn()), z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func nn() -> ref/i32 during q => $abort(\"no\")\n" + G5 + CallG5 + "    origin n outlives m\n    let t = g5<s/i32>(.Some(nn()), z@move)\n" + NeedsT, "")]
    // r4-free-c-i (I; brief c1b-3 r4): r-free-i's region read in a Closure that carries t (`c outlives t`, no premise): Unknown
    [InlineData("func nn() -> ref/i32 during q => $abort(\"no\")\n" + G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32 during c) -> i32\n    s is owner or ref\n    let t = g5<s/i32>(.Some(nn()), z@move)\n    let h = func [t@move] (y: ref/i32 during c) -> ref/i32 during t => y\n    return 0\n", "UnprovenOriginRelation_Kd@y")]
    // mv-fvw-v
    [InlineData(G5W + CallG5 + "    origin n outlives m\n    var b = p\n    let t = g5w<s/i32>(.Some(b), .Some(z@move))\n" + NeedsT, "")]
    // The region read through a Closure, where an accepted program returned `n` during r with nothing between them: the call's value (np), a limit
    // whose own region is the every-case bound (w-chain), no every-case bound (r-none: the region has no candidate where s is owner, so the
    // Closure has no premise; where s is ref its candidate m is a choice at `d(n)`, n outlives (m and r), a record of its own: SPEC 15.6.5,
    // O-728 (A), 23.1.2), the same named by the input's well-formedness in a `let` (cn-app2-i) and a `var` (cn-var2-i): in both, where s is
    // owner the call's region, and so t's slot, has no bound and no candidate (15.3.6), so the Closure has no premise for it and `x.s outlives
    // r` is Unknown at w, one record (15.6.5; the `var`'s was the located limit until RS-7f c1b-1's 526509187; label rs-7/c1b-r4/review/labels-r7.md)
    // In both the call puts a varying s at p0's split-reading slot, the located limit of its own (PLAN G2158; counted, DECISIONS Q13).
    [InlineData(G5 + CallR + "    origin p outlives r\n    let t = g5<s/i32>(.Some(p), z@move)\n" + ReadT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5 + CallR + "    origin p outlives r\n    origin n outlives p\n    let t = g5<s/i32>(.Some(p), z@move)\n" + ReadT, "")]
    // w-chain since c1b-3 commit 2 (C): p1's q, bounded only where u is ref, opens, so where u is owner a's region has no bound and t is
    // read as in r-none: one more record, at w (Q13, counted; I either way)
    [InlineData("func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\n" + G5 + "func k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32, r: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    u is owner or ref\n    origin m outlives r\n    origin o outlives r\n    let a = p1<u/i32>(y@move)\n    let t = g5<s/i32>(.Some(a), z@move)\n" + ReadT, "UnprovenOriginRelation_Kd@w|UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5 + CallR + "    let t = g5<s/i32>(.None, z@move)\n" + ReadT, "UnprovenOriginRelation_Kd@w|UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5C + "    let t = p0<s/(ref/i32 during i)>(.None, z@move)\n    let g = func [t@move] (w: ref/i32 during (t.s and r)) -> ref/i32 during r => w\n    return g(v)\n", "Unsupported_Kd@p0<s/(ref/i32 during|UnprovenOriginRelation_Kd@w")]
    [InlineData(G5C + "    var t: C{x} = p0<s/(ref/i32 during i)>(.None, z@move)\n    let g = func [t@move] (w: ref/i32 during (x.s and r)) -> ref/i32 during r => w\n    return g(v)\n", "Unsupported_Kd@p0<s/(ref/i32 during|UnprovenOriginRelation_Kd@w")]
    // f4-vr5f-i, f4-vr5f-v: a value call; r-late2-i: two waiting arguments
    [InlineData(G5 + CallG5 + "    origin n outlives m\n    let g = g5<s/i32>\n    let t = g(.Some(p), z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5 + CallG5 + "    origin n outlives p\n    let g = g5<s/i32>\n    let t = g(.Some(p), z@move)\n" + NeedsT, "")]
    [InlineData("func g82<s2/U>(x: Option<ref/i32 during q>, w: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/i32, z: s/i32 during m, d: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = g82<s/i32>(.Some(p), .Some(d), z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    // f4-ncase-i, f4-ncase-v: an every-case bound (d) beside both, kept by the second run, which the completed `.Some(p)` enters; before, -i
    // had a record at `.Some(p)` alone, and no other
    [InlineData("func g7<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q, w: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/i32, z: s/i32 during m, d: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = g7<s/i32>(.Some(p), z@move, d)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func g7<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q, w: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, d: ref/i32) -> i32\n    s is owner or ref\n    let t = g7<s/i32>(.Some(p), z@move, d)\n    return 0\n", "")]
    // r-clb2-v, r-thr-v: the every-case bound through a clause `origin r outlives q`, r of an argument or of a limit only some cases require
    [InlineData("func gq<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q, w: ref/i32 during r) -> ref/i32 during q\n    s2 is owner or ref\n    origin r outlives q\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/i32, z: s/i32 during m, d: ref/i32, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let t = gq<s/i32>(.Some(p), z@move, d)\n" + NeedsT, "")]
    [InlineData("func g3<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q, w: s2/U during r) -> ref/i32 during q\n    s2 is owner or ref\n    origin r outlives q\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/i32, z: s/i32 during m, z2: s/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let t = g3<s/i32>(.Some(p), z@move, z2@move)\n" + NeedsT, "")]
    // f4-lo-v (`m outlives w` is required only where s is ref, where e is well formed), f4-lo-i (guard)
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, e: Option<s/(ref/i32 during m) during w>) -> i32\n    s is owner or ref\n    origin p outlives w\n    let t = g5<s/i32>(.Some(p), z@move)\n    let u: ref/i32 during w = t\n    return 0\n", "")]
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, w: ref/i32) -> i32\n    s is owner or ref\n    origin p outlives w\n    let t = g5<s/i32>(.Some(p), z@move)\n    let u: ref/i32 during w = t\n    return 0\n", "UnprovenOriginRelation_Kd@t")]
    // f4-exp2-v, f4-exp2-i: an expected result gives a lower bound, no candidate, so -i keeps its record at the result and loses one at `p`
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, w: ref/i32) -> ref/i32 during w\n    s is owner or ref\n    origin p outlives w\n    origin m outlives w\n    return g5<s/i32 during m>(.Some(p), z@move)\n", "")]
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, w: ref/i32) -> ref/i32 during w\n    s is owner or ref\n    origin m outlives w\n    return g5<s/i32 during m>(.Some(p), z@move)\n", "UnprovenOriginRelation_Kd@g5<s/i32 during m>(.")]
    // A waiting argument whose own well-formedness bounds c again: the second run keeps the region's spelling (r-wfp2-v, r-wfr2-v, r-k3dc-v:
    // guards; r-wfr2-i: accepted before)
    [InlineData("func keepn<s2/U>(x: Option<ref/(ref/i32 during i) during c>, y: s2/U during c) -> i32\n    s2 is owner or ref\n    return 0\nfunc k<s/T>(p: ref/(ref/i32 during pi) during po, z: s/i32 during m) -> i32\n    s is owner or ref\n    let r = keepn<s/i32>(.Some(p), z@move)\n    return 0\n", "")]
    [InlineData("func keepr<s2/U>(x: Option<ref/(ref/i32 during i) during c>, y: s2/U during c) -> ref/i32 during c\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/(ref/i32 during pi) during po, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives po\n    let t = keepr<s/i32>(.Some(p), z@move)\n" + NeedsT, "")]
    [InlineData("func keepr<s2/U>(x: Option<ref/(ref/i32 during i) during c>, y: s2/U during c) -> ref/i32 during c\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(p: ref/(ref/i32 during pi) during po, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = keepr<s/i32>(.Some(p), z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func keep<s2/U>(x: Option<ref/(ref/i32 during i) during c>, y: s2/U during c) -> i32\n    s2 is owner or ref\n    return 0\nfunc k<s/T>(p: ref/i32, z0: s/i32 during m) -> i32\n    s is owner or ref\n    var a = p\n    let f = func [a] (q2: s/i32 during m) -> i32\n        let r = keep<s/i32>(.Some(a@ref), q2@move)\n        return 0\n    return 0\n", "")]
    // r-fn2-i (accepted before) and f4-fn2-v: the result of a Function Type argument bounds the callee's Origin as a typed argument does, by rows of the body
    // (SPEC 10.7, 15.6.1, 15.6.4 step 3; CollectFitBounds); the located limit stood at the argument until Q-1589 (R7-M256, a narrowing). In r-fn2-i q is
    // p's Origin where s is owner, which n is not known to outlive; f4-fn2-v asks nothing of q. `U is Owned` makes y's result Type well-formed where
    // it is written (15.3.4); without it both declarations are refused there.
    [InlineData("func gf2<s2/U>(x: Option<ref/i32 during q>, y: () -> s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Owned\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z0: s/i32 during m, g: () -> s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = gf2<s/i32>(.Some(p), g@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func gf<s2/U>(x: Option<ref/i32 during q>, y: () -> s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Owned\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: ref/i32 during m, h: () -> s/i32 during m) -> i32\n    s is owner or ref\n    let t = gf<s/i32>(.Some(p), h@move)\n    return 0\n", "")]
    // An input's well-formedness that exists only where s is ref (`i outlives q` of `x: s2/(ref/i32 during i) during q`) is a limit of that
    // case too: g-wf-i, and f4-wf2-i, where z's own Origin m outlives p and i's value alone shortens q (both accepted before); f4-wfcyc-i:
    // `origin q outlives i` makes q and i one variable there
    [InlineData("func wf<s2/U>(x: s2/(ref/i32 during i) during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/(ref/i32 during a) during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives a\n    let t = wf<s/i32>(z@move, p)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func wf<s2/U>(x: s2/(ref/i32 during i) during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/(ref/i32 during a) during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let t = wf<s/i32>(z@move, p)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("func wf2<s2/U>(x: s2/(ref/i32 during i) during q, b: ref/i32 during q, c: ref/i32 during i) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/(ref/i32 during a) during m, c0: ref/i32 during c, n: ref/i32) -> i32\n    s is owner or ref\n    origin m outlives p\n    origin n outlives c\n    let t = wf2<s/i32>(z@move, p, c0)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func wf2<s2/U>(x: s2/(ref/i32 during i) during q, b: ref/i32 during q, c: ref/i32 during i) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/(ref/i32 during a) during m, c0: ref/i32 during c, n: ref/i32) -> i32\n    s is owner or ref\n    origin m outlives p\n    origin n outlives p\n    let t = wf2<s/i32>(z@move, p, c0)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("func wy<s2/U>(x: s2/(ref/i32 during i) during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    origin q outlives i\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/(ref/i32 during a) during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives a\n    let t = wy<s/i32>(z@move, p)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func wy<s2/U>(x: s2/(ref/i32 during i) during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    origin q outlives i\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/(ref/i32 during a) during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    let t = wy<s/i32>(z@move, p)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // A result premise only some cases require (ResB's `o outlives q` where s2 is a borrow) bounds q there alone too
    // (RS-6h c3 part 4), so where s is owner q is p and `h(n)` needs `n outlives p`: k2-or-resb-call-i and its value call
    // k2-or-resb-val-i (accepted before: q was `p and o` in every case), as with `s is owner` alone (k2-own-resb-call-i, a guard);
    // k2-or-resb-call-v (`n outlives p`) and k2-ref-resb-call-v (`s is ref`: q = `p and o` in its one case) are accepted
    [InlineData(ResB + "    s is owner or ref\n    origin n outlives a\n    let t = g<s/i32>(p, d)\n" + NeedsR, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(ResB + "    s is owner or ref\n    origin n outlives a\n    let f = g<s/i32>\n    let t = f(p, d)\n" + NeedsR, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(ResB + "    s is owner\n    origin n outlives a\n    let t = g<s/i32>(p, d)\n" + NeedsR, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(ResB + "    s is owner or ref\n    origin n outlives p\n    let t = g<s/i32>(p, d)\n" + NeedsR, "")]
    [InlineData(ResB + "    s is ref\n    origin n outlives a\n    let t = g<s/i32>(p, d)\n" + NeedsR, "")]
    // The same premise from a pair layer of the result (ResI's `Option<s2/(ref/i32 during i) during q>`), which the definition assumes as an
    // input's (PLAN G1945): g-rp-i, its value call and its method at `h(n)`, g-rp-v and the value call with `s is ref` accepted (before:
    // UnprovenOriginRelation_Kd at g's result Type alone, rp's record that hid g-rp-i's owner case)
    [InlineData(ResI + ResK + "    s is owner or ref\n    origin n outlives a\n    let t = g<s/i32>(p, d)\n" + NeedsR, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(ResI + ResK + "    s is owner or ref\n    origin n outlives p\n    let t = g<s/i32>(p, d)\n" + NeedsR, "")]
    [InlineData(ResI + ResK + "    s is owner or ref\n    origin n outlives a\n    let f = g<s/i32>\n    let t = f(p, d)\n" + NeedsR, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(ResI + ResK + "    s is ref\n    origin n outlives a\n    let f = g<s/i32>\n    let t = f(p, d)\n" + NeedsR, "")]
    [InlineData("struct M\n    public init() => ()\n    public func g<s2/U>(self: ref/Self, b: ref/i32 during q, d: ref/i32 during i) -> (ref/i32 during q, Option<s2/(ref/i32 during i) during q>)\n        s2 is owner or ref\n        return $abort(\"no\")\n" + Use1 + "func k<s/T>(z: s/T, w: ref/M during static, p: ref/i32, d: ref/i32 during a, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives a\n    let t = w.g<s/i32>(p, d)\n" + NeedsR, "UnprovenOriginRelation_Kd@n)")]
    // guards: f4-ww-i, f4-ww-v (both arguments wait), f4-ref-i (a function reference that does not wait)
    [InlineData(G5W + CallG5 + "    origin n outlives m\n    let t = g5w<s/i32>(.Some(p), .Some(z@move))\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5W + CallG5 + "    origin n outlives p\n    let t = g5w<s/i32>(.Some(p), .Some(z@move))\n" + NeedsT, "")]
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc g5r<s2/U>(x: () -> ref/i32 during q, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = g5r<s/i32>(one, z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    // PLAN G2059 (A) (artifacts/units/wait-i/vc/cause.md): a value call's q, bounded in every case only by its waiting part, read by a later
    // relation; before, the fold made z's limit q's E, so its region was Opened, left free by FixCallRegions, and `n` recorded on it, not
    // judged (accepted). e-join2-i's value call (a join), rv3-wait-vc-i (the result a Function Type), and with `z: s/i32 during m` beside
    // f4-vr5f-i: a join, a tuple, the result; each -v twin with `n outlives p`
    [InlineData(G5 + CallB + "    let fv = g5<s/T>\n    let t = fv(if b => .Some(p) else => .None, z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5 + CallB + "    origin n outlives p\n    let fv = g5<s/T>\n    let t = fv(if b => .Some(p) else => .None, z@move)\n" + NeedsT, "")]
    [InlineData(GW + CallB + "    let fv = gw<s/T>\n    let t = fv(.Some(p), z@move)\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData(GW + CallB + "    origin n outlives p\n    let fv = gw<s/T>\n    let t = fv(.Some(p), z@move)\n    return t(n)\n", "")]
    [InlineData(G5 + CallBM + "    let fv = g5<s/i32>\n    let t = fv(if b => .Some(p) else => .None, z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5 + CallBM + "    origin n outlives p\n    let fv = g5<s/i32>\n    let t = fv(if b => .Some(p) else => .None, z@move)\n" + NeedsT, "")]
    [InlineData(GW + CallBM + "    let fv = gw<s/i32>\n    let t = fv(if b => .Some(p) else => .None, z@move)\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData(GW + CallBM + "    origin n outlives p\n    let fv = gw<s/i32>\n    let t = fv(if b => .Some(p) else => .None, z@move)\n    return t(n)\n", "")]
    [InlineData(GW + CallBM + "    let fv = gw<s/i32>\n    let t = fv(.Some(p), z@move)\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData(GW + CallBM + "    origin n outlives p\n    let fv = gw<s/i32>\n    let t = fv(.Some(p), z@move)\n    return t(n)\n", "")]
    [InlineData(G5T + CallBM + "    let fv = g5t<s/i32>\n    let t = fv((.Some(p), 1), z@move)\n" + NeedsT, "UnprovenOriginRelation_Kd@n)")]
    [InlineData(G5T + CallBM + "    origin n outlives p\n    let fv = g5t<s/i32>\n    let t = fv((.Some(p), 1), z@move)\n" + NeedsT, "")]
    [InlineData(GWT + CallBM + "    let fv = gwt<s/i32>\n    let t = fv((.Some(p), 1), z@move)\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData(GWT + CallBM + "    origin n outlives p\n    let fv = gwt<s/i32>\n    let t = fv((.Some(p), 1), z@move)\n    return t(n)\n", "")]
    // the twelve value-call forms of G2043's cycle programs (cyc, cycs: n a .None or p; ref, refd: x of ref/D, h.s related or not), V; before,
    // q's solution was `(q's region and r1's)`, a spelling with no opening, so the waiting part's fit at h never reached q's region (UOR at h)
    [InlineData(Cyc + "    origin h outlives p\n" + CycOut + CycCall + CycClo, "")]
    [InlineData(CycRefD + "    origin h outlives p\n" + CycOut + "    origin h.s outlives p\n" + CycCall + CycClo, "")]
    [InlineData(CycRefD + "    origin h outlives p\n" + CycOut + CycCall + CycClo, "")]
    [InlineData(Cyc + "    origin h outlives p\n" + CycOut + CycCall + "    return r\n", "")]
    [InlineData(CycRefD + "    origin h outlives p\n" + CycOut + "    origin h.s outlives p\n" + CycCall + "    return r\n", "")]
    [InlineData(CycRefD + "    origin h outlives p\n" + CycOut + CycCall + "    return r\n", "")]
    [InlineData(Cyc + "    origin h outlives p\n" + CycOut + CycsCall + CycClo, "")]
    [InlineData(CycRefD + "    origin h outlives p\n" + CycOut + "    origin h.s outlives p\n" + CycsCall + CycClo, "")]
    [InlineData(CycRefD + "    origin h outlives p\n" + CycOut + CycsCall + CycClo, "")]
    [InlineData(Cyc + "    origin h outlives p\n" + CycOut + CycsCall + "    return r\n", "")]
    [InlineData(CycRefD + "    origin h outlives p\n" + CycOut + "    origin h.s outlives p\n" + CycsCall + "    return r\n", "")]
    [InlineData(CycRefD + "    origin h outlives p\n" + CycOut + CycsCall + "    return r\n", "")]
    // their I twins without `h outlives p`: one record, at the reading of r, inside the Closure body too: r's Origin is the one value of q's
    // and u's regions, which the clauses make one variable (SPEC 15.3.6; blind .93, 1225ef)
    [InlineData(Cyc + CycOut + CycCall + CycClo, "UnprovenOriginRelation_Kd@r")]
    [InlineData(Cyc + CycOut + CycCall + "    return r\n", "UnprovenOriginRelation_Kd@r")]
    // the direct form: a direct call's opening run is a first solve too, and its waiting part (the erased Function value f1) completes at
    // that run's spelling; before, `(q's region and r1's)`, with no opening (Unsupported_Kd at `.Some(f1@move)`); its I twin, one record
    [InlineData(CycErased + "    origin h outlives p\n" + CycOut + CycErasedCall, "")]
    [InlineData(CycErased + CycOut + CycErasedCall, "UnprovenOriginRelation_Kd@r")]
    // vi-own-i (RS-6g c1's review B1; rs-6g ruling 03:0x B2): an Owned judgment reads the call region of its own body at the owner case's
    // up-set (StaticOrigin's ValueIn), where the call-fixed column is unfloored and gives the region itself, a fixed Origin read as that
    // region: `T is Owned` fails at keep's call, as before the column (a stack overflow on 4c93567c3).
    [InlineData("func keep<T>(value: T) -> isize\n    T is Owned\n    return 1\n" + G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, x0: s/T during static, t0: ref/i32) -> i32\n    s is owner or ref\n    origin p outlives t0\n    origin m outlives t0\n    let f = func [p, z@move] (x2: s/T during static)\n        var lv: s/i32 = z@move\n        let t = g5<s/i32>(.Some(p), lv@move)\n        let n = keep(t)\n        return t\n    let g = f@move(x0@move)\n    let h: ref/i32 during t0 = g\n    return 0\n", "UnprovenConstraint_Kd@keep(t)")]
    // q1-slot-v, q1-slot-st-v, q1-slot-i (M's rs-6g ruling 08:5x item 4; labels rs-6g/impl/labels-p5.md): t's Owned slot exists only where s
    // is ref, so the judgment's least pattern is s's, whose up-set read of g6's call region proves m, absent there, in the case where it
    // appears (s and a): V where hm's premise makes m `static` in the slot's cases alone, or m is `static` outright; I with no premise.
    [InlineData(KeepG6 + "func k<s/T, a/V>(z: a/i32 during m, hm: Option<s/(ref/i32 during m) during static>) -> i32\n" + KeepG6Call, "")]
    [InlineData(KeepG6 + "func k<s/T, a/V>(z: a/i32 during static) -> i32\n" + KeepG6Call, "")]
    [InlineData(KeepG6 + "func k<s/T, a/V>(z: a/i32 during m) -> i32\n" + KeepG6Call, "UnprovenConstraint_Kd@keep(t)")]
    // pub3-v, pub3-i (M's rs-6g ruling 13:5x): t is a meet operand of the slot (t and e), one Origin e in every case; t's floor over the
    // up-set is proven once, at Weakest, against the slot's value (`m outlives (p and e)`), so -v is accepted and -i keeps its record at
    // `g(v)` (before, the call-fixed column's own floor, `m outlives p`, set the located limit at t).
    // lwc-v, lwc-i: an invariant slot names t whole, whose argument's Origin is x.s, w by its lower bound, so t is w where s is owner and (w and m) where
    // s is ref (SPEC 15.3.6, 15.8.2). With `m outlives w` (-v) both are w. -i is invalid where s is ref and takes the located limit at `let t`, whose
    // Origin differs by case at a published slot (DECISIONS R7-M251). Owed: `m outlives w`, at `u@move` (16:14).
    // n1-v, n1-i (the floor-once review's N1; labels rs-6g/impl/floor-once/n1/labels.md): an invariant
    // slot names v whole, whose least-case meet is t alone, unfloored over the up-set (l, a `let` with no candidate, and m where s is ref),
    // and whose entries read x.s's lower bounds where s is ref: v's value differs by case (l where s is owner, (l and m and x.s) where ref), so the
    // invariant slot has no one Origin: R7-M251's located limit at `var v` (O-656 (A); the owner's O-1068 (A), G2601's strictness), on which
    // -i's record at `g(u@move)` rests (DECISIONS Q13). Before G2601, LowerWithoutCandidate's walk ended at t's `every`, l, with no limit.
    [InlineData(Pub3K + "    origin v outlives e\n" + Pub3F, "")]
    [InlineData(Pub3K + Pub3F, "UnprovenOriginRelation_Kd@v)")]
    [InlineData(XsK + "    origin m outlives w\n" + XsArgF, "")]
    [InlineData(XsK + XsArgF, "Unsupported_Kd@let t = g5<s/i32>(a,")]
    [InlineData(Nn + XsK + XsBoundF + "    return 0\n", "Unsupported_Kd@var v = t")]
    [InlineData(Nn + XsK + XsBoundF + "    return g(u@move)\n", "Unsupported_Kd@var v = t")]
    // RS-7f c1b-3 commit 2 (PLAN G1957 C2; B's C4 rows, artifacts/units/g834/a2-anchor/read-b/review.md; labels g834/labels.md,
    // g834/read-b/review.md, g834/a2-anchor/design.md, before their cells): a variable whose upper bounds stand only in some cases is
    // fixed at its call with each bound under its case, so a case without one reads no candidate there (SPEC 8.15.2, 15.3.6, 15.4.4,
    // 15.6.5). rc-own-m3a-i (accepted by commit 1 alone, whose w slot exists in no case and so bounds nothing), f4-cc-i and r-2b-i: where s
    // is ref the use needs the bound's Origin, Unknown at it (before: every case had the bound), each beside its V twin with the
    // premise. own-i and ownvar-i: where s is owner t has no candidate, so `A is Owned` is Unknown at own(t); ownc-v (`s is ref`) holds.
    // Guards that commit 1 (a slot no admitted case has gives no bound) moved to their labels: rc-own-o-i (I; `m outlives b` Unknown),
    // rc-own-o-v (`static` in the one case) and rc-own-retb-v (no bound: an inferred region, so `return r` holds).
    [InlineData("func g6<s2/U, s3/V>(a: Option<s2/U during q>, b: Option<s3/V during q>) -> ref/i32 during q\n    s2 is owner or ref\n    s3 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T, t/W>(x: s/T during o, w: Option<t/i32 during a>, v: ref/i32 during n) -> i32\n    s is owner or ref\n    t is owner\n    let r = g6<s/T, t/i32>(.Some(x@move), w@move)\n    let h: (ref/i32 during r) -> i32 = use1\n    return h(v)\n", "UnprovenOriginRelation_Kd@v)")]
    [InlineData("func g6<s2/U, s3/V>(a: Option<s2/U during q>, b: Option<s3/V during q>) -> ref/i32 during q\n    s2 is owner or ref\n    s3 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T, t/W>(x: s/T during o, w: Option<t/i32 during a>, v: ref/i32 during n) -> i32\n    s is owner or ref\n    t is owner\n    origin n outlives o\n    let r = g6<s/T, t/i32>(.Some(x@move), w@move)\n    let h: (ref/i32 during r) -> i32 = use1\n    return h(v)\n", "")]
    [InlineData("func mk<s/T>(n: ref/i32 during q, x: Option<s/T during q>) -> ref/i32 during q\n    s is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<t/U>(n: ref/i32 during b, x: Option<t/i32 during a>, v: ref/i32 during m) -> i32\n    t is owner\n    origin m outlives a\n    let r = mk<t/i32>(n, x@move)\n    let h: (ref/i32 during r) -> i32 = use1\n    return h(v)\n", "UnprovenOriginRelation_Kd@v)")]
    [InlineData("func mk<s/T>(n: ref/i32 during q, x: Option<s/T during q>) -> ref/i32 during q\n    s is owner or ref\n    return $abort(\"no\")\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc k<t/U>(n: ref/i32 during static, x: Option<t/i32 during a>) -> i32\n    t is owner\n    let r = mk<t/i32>(n, x@move)\n    need(r)\n    return 0\n", "")]
    [InlineData("func mk1<s/T>(x: Option<s/T during q>) -> ref/i32 during q\n    s is owner or ref\n    return $abort(\"no\")\nfunc k<t/U>(x: Option<t/i32 during a>, w: ref/i32 during b) -> ref/i32 during b\n    t is owner\n    let r = mk1<t/i32>(x@move)\n    return r\n", "")]
    [InlineData("func g5c<s2/U>(x: Option<s2/U during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(z1: s/i32 during o, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    let t = g5c<s/i32>(.Some(z1@move), z@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func g5c<s2/U>(x: Option<s2/U during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T>(z1: s/i32 during o, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives o\n    origin n outlives m\n    let t = g5c<s/i32>(.Some(z1@move), z@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("func p2<s1/U1, s2/U2>(a: s1/U1 during q, b: s2/U2 during q) -> ref/i32 during q\n    s1 is owner or ref\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin n outlives m\n    let t = p2<s/i32, u/i32>(z@move, y@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    [InlineData("func p2<s1/U1, s2/U2>(a: s1/U1 during q, b: s2/U2 during q) -> ref/i32 during q\n    s1 is owner or ref\n    s2 is owner or ref\n    return $abort(\"no\")\n" + Use1 + "func k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32) -> i32\n    s is owner or ref\n    u is owner or ref\n    origin n outlives m\n    origin n outlives o\n    let t = p2<s/i32, u/i32>(z@move, y@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    [InlineData("func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc own<A>(x: A) -> i32\n    A is Owned\n    return 0\nfunc k<s/T>(z: s/i32 during static) -> i32\n    s is owner or ref\n    let t = p1<s/i32>(z@move)\n    return own(t)\n", "UnprovenConstraint_Kd@own(t)")]
    [InlineData("func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc own<A>(x: A) -> i32\n    A is Owned\n    return 0\nfunc k<s/T>(z: s/i32 during static) -> i32\n    s is owner or ref\n    var t = p1<s/i32>(z@move)\n    return own(t)\n", "UnprovenConstraint_Kd@own(t)")]
    [InlineData("func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc own<A>(x: A) -> i32\n    A is Owned\n    return 0\nfunc k<s/T>(z: s/i32 during static) -> i32\n    s is ref\n    let t = p1<s/i32>(z@move)\n    return own(t)\n", "")]
    public void ACallsOriginWithLimitsOnlySomeCasesRequireIsReadPerCase(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 8.15, 23.1.1 (PLAN G944; DIAGNOSTICS "Semantics cases"): a Constraint step five leaves unproven only in some Semantics cases
    // names them in its Note and relates their bindings (tw-g944-mask). Where s is ref the call has Origin premises of its own and rests on
    // the located limit (PLAN G1933); where s is owner `U is Copy` is unproven without it, so the record is that requirement's (SPEC 8.3.3
    // Limits: "`P and Q`, with `P` resting on the limit and `Q` Unknown independently of it, is Unknown, an unproven requirement").
    [Fact]
    public void AConstraintUnprovenInSomeCasesNamesThem()
    {
        var source = "contract Eats<A>\n    func eat(self: ref/Self, a: A) -> i32\n\nfunc pickm<s2/U>(a: s2/U during q, b: ref/i32 during q) -> ref/i32 during q\n    s2 is owner or ref\n    U is Eats<ref/i32 during q>\n    U is Copy\n    return $abort(\"no\")\n\nfunc k<s/T>(p: ref/i32 during static, x: s/T during o) -> i32\n    s is owner or ref\n    T is Eats<ref/i32 during static>\n    let t = pickm<s/T>(x@move, p)\n    return 0\n\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenConstraint_Kd), "pickm<s/T>(x@move, p)"), (error.Code, Text(source, error.Span)));
        Assert.Equal("Call pickm requires U is Copy; this condition cannot be proven for T; found under the Semantics case s = owner (SPEC 8.15)", error.Note);
        Assert.Contains(("declaration", "s/T", "the Semantics binding s"), error.Related!.Select(x => (x.Role, Text(source, x.Span), x.Label)));
    }

    // SPEC 15.6.1: every failed chain is reported, each at the argument that does not fit.
    [Fact]
    public void EveryFailingArgumentIsItsOwnRecord()
    {
        var source = "func both(x: ref/i32 during static, y: ref/i32 during static) -> i32 => 1\nfunc caller(p: ref/i32, q: ref/i32) -> i32 => both(p, q)\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal([("p", "requires p outlives static, which is not proven"), ("q", "requires q outlives static, which is not proven")], errors.Select(x => (Text(source, x.Span), x.Label)));
    }

    // SPEC 15.6.4 step 3, 15.3.6, 10.8 (PLAN G1115): an input's well-formedness over a slot's solution bounds the per-call Origin of the
    // layer above it, so `pick(x, y)` with `T = ref/i32 during (a and b)` (the covariant meet) or an invariant binding beside a longer
    // covariant one is valid, and an invalid twin keeps only its own failure, never a well-formedness record against the argument's own
    // outer Origin (`b outlives x`). Every premise bounds, whatever the argument's own Type keeps: `iu(one, 0)` under `T is uniq/Meter
    // during a` takes `a` from OwnedOrigins(One<T>) into o's per-call Origin, `(one and a)`, as its receiver twin `one.indexUniq(0)` does.
    [Theory]
    [InlineData(PickTwo + "i32\n    let r = pick(x, y)\n    return 0\n", "clean")]
    [InlineData(PickTwo + "i32\n    let r = pick(y, x)\n    return 0\n", "clean")]
    [InlineData(PickTwo + "ref/i32 during (a and b)\n    return pick(x, y)\n", "clean")]
    [InlineData(PickTwo + "ref/i32 during a\n    return pick(x, y)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(PickTwo + "ref/i32 during a\n    return pick(y, x)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("func pick1<T>(x: ref/T, y: T) -> T => $abort(\"no\")\nfunc two(x: ref/(ref/i32 during a), y: ref/i32 during b) -> i32\n    let r = pick1(x, y)\n    return 0\n", "clean")]
    [InlineData(Pick + "func two(o: Option<ref/i32 during a>, p: ref/(Option<ref/i32 during b>)) -> i32\n    let r = pick(o, p)\n    return 0\n", "clean")]
    [InlineData(Pick + "func two(c: bool, x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> i32\n    let r = pick(if c => x else => x, y)\n    return 0\n", "clean")]
    [InlineData(PickMethod + "func two(s: ref/S, x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> i32\n    let r = s.pickm(x, y)\n    return 0\n", "clean")]
    [InlineData(Inv + "    origin b outlives a\n    inv(x, y)\n", "clean")]
    [InlineData(Inv + "    inv(x, y)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("func inv2<T>(y: ref/T, x: uniq/T) -> () => ()\nfunc h(x: uniq/(ref/i32 during a), y: ref/(ref/i32 during b)) -> ()\n    inv2(y, x)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("func inv3<T>(x: uniq/T, z: uniq/T) -> () => ()\nfunc h(x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during b)) -> ()\n    inv3(x, z)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(OneOf + "i32\n    T is uniq/Meter during a\n    let e = iu(one, 0)\n    return 0\n", "clean")]
    [InlineData(OneOf + "i32\n    T is uniq/Meter during a\n    let e = ir(one, 0)\n    return 0\n", "clean")]
    [InlineData(OneOf + "i32\n    T is uniq/Meter during a\n    g(iu(one, 0)@follow)\n    return 0\n", "clean")]
    [InlineData(OneOf + "ref/T during w\n    T is uniq/Meter during a\n    return ir(one, 0)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(OneOf + "uniq/T during w\n    T is uniq/Meter during a\n    return iu(one, 0)\n", "1*UnprovenOriginRelation_Kd")]
    // R7-C3 (F's C2 ruling 307 (2); SPEC 8.2.3, 15.6.1): Type identity decides the structure, the Origin relation the Origins. Under the
    // identity premise the result's Type is T's, so an Origin difference stays the relation's record (`during a`: `(one and a)` needs
    // `one outlives a`), it holds under `origin a outlives one`, and only a structure that differs is a Type mismatch. R7-O1 H: the
    // mismatch's outer layer is a position of its own, `(one and a)` into `one`, which A5 judges at the value (SPEC 23.1.2); the premise
    // below proves it.
    [InlineData(OneOf + "ref/T during a\n    T is uniq/Meter during a\n    return ir(one, 0)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(OneOf + "ref/T during one\n    T is uniq/Meter during a\n    origin a outlives one\n    return ir(one, 0)\n", "clean")]
    [InlineData(OneOf + "ref/i32 during one\n    T is uniq/Meter during a\n    let r = ir(one, 0)\n    return r\n", "1*TypeMismatch_Kd")]
    // O-757 C1 2b (SPEC 15.6.1, 8.2.3): `uniq/One<T>` is well formed only where OwnedOrigins(T) outlives `one`, and the identity puts `a`
    // among them, so `a outlives one` needs no clause; the same use without the identity, or at `during w`, is unproven.
    [InlineData(OneOf + "ref/T during one\n    T is uniq/Meter during a\n    let r = ir(one, 0)\n    return r\n", "clean")]
    [InlineData(OneOf + "ref/T during w\n    T is uniq/Meter during a\n    let r = ir(one, 0)\n    return r\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(OneOf + "i32\n    T is uniq/Meter during a\n    let v: Option<ref/i32 during one> = .Some(w)\n    return 0\n", "clean")]
    [InlineData(OneOf + "i32\n    let v: Option<ref/i32 during one> = .Some(w)\n    return 0\n", "1*UnprovenOriginRelation_Kd")]
    // R7-C3 (F's C2 ruling 315; SPEC 8.2.3, 15.6.1): the walk's root pair is formed once, at its intake, and published with its parts,
    // so CheckTypeUse's decomposition reads the pair the walk walked: a Closure's input under the identity premise fits the argument's
    // structure and keeps only the Origin relation's record (fail-before: CheckFaulted_Kd; dev a585b50a5 adds NoApplicableOverload_Kd at
    // the call), as the twin without the premise does on every side.
    [InlineData(OneOf + "i32\n    T is uniq/Meter during a\n    let k = func (x: ref/T during w) -> i32 => 0\n    return k(ir(one, 0))\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(OneOf + "i32\n    let k = func (x: ref/T during w) -> i32 => 0\n    return k(ir(one, 0))\n", "1*UnprovenOriginRelation_Kd")]
    // R7-C3 (F's C2 ruling 316, the Middle's C6; SPEC 8.2.3, 15.6.1): a call of a Function value whose input names a premise-identified
    // Type is accepted where its no-premise twin is: the identity changes no structure, and `origin a outlives one` makes the input well
    // formed (fail-before: dev a585b50a5 rejected it with a false NoApplicableOverload_Kd at the call; 23be30ee3 gave CheckFaulted_Kd).
    [InlineData(OneOf + "i32\n    T is uniq/Meter during a\n    origin a outlives one\n    let k = func (x: ref/T during one) -> i32 => 0\n    return k(ir(one, 0))\n", "clean")]
    public void AnInputsWellFormednessOverASlotsSolutionBoundsItsLayer(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 15.6.1: a contextual payload that fits its expected payload Type only structurally is an Origin relation at the payload,
    // whether the expected enum comes from a selected parameter or an annotation, never a Type mismatch: A5's one record at the borrowed
    // payload (R7-O1 H; its twin at the same span, R6-check H5, R4-M108, H3b T50, went with Binding's record).
    [Theory]
    [InlineData("func needs(o: Option<ref/i32 during static>) -> i32 => 1\nfunc caller(p: ref/i32) -> i32\n    let local: i32 = 3\n    return needs(.Some(local@ref)) + needs(.Some(p))\n")]
    [InlineData("func caller(p: ref/i32) -> i32\n    let local: i32 = 3\n    let o: Option<ref/i32 during static> = .Some(local@ref)\n    let q: Option<ref/i32 during static> = .Some(p)\n    return 1\n")]
    public void AContextualPayloadRelationIsJudgedAtThePayload(string body)
    {
        var source = body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        var borrow = (nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "local@ref", "requires the borrow local@ref outlives static, which is false");
        Assert.Equal(
            [borrow, (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "p", "requires p outlives static, which is not proven")],
            errors.Select(x => (x.Code, Text(source, x.Span), x.Label)));
        Assert.All(errors, static x => Assert.Equal(("fit", "ref/i32 during static"), (x.Reason![3].Value, x.Reason[4].Value)));
    }

    // SPEC 23.1: at an inner position of a Borrow argument, the failing Origin is the stored Borrow, not the argument's own one: the
    // record names that Borrow and relates it, and the destination shows only the Origin at the failed position. A shorter end that an
    // equality fixed to another argument's stored Borrow is shown and related the same way, and never written as `during` a borrow.
    [Theory]
    [InlineData("func needs(x: uniq/(ref/i32 during static)) -> () => ()\nfunc g() -> i32\n    let local: i32 = 1\n    var y = local@ref\n    needs(y@uniq)\n    return 1\n", "y@uniq", "requires the borrow local@ref outlives static, which is false", "uniq/(ref/i32 during static)")]
    [InlineData("func needs(x: ref/Option<ref/i32 during static>) -> i32 => 1\nfunc g() -> i32\n    let local: i32 = 1\n    let o: Option<ref/i32> = .Some(local@ref)\n    return needs(o@ref)\n", "o@ref", "requires the borrow local@ref outlives static, which is false", "ref/Option<ref/i32 during static>")]
    [InlineData("func assign<T>(a: uniq/T, b: uniq/T) -> () => ()\nfunc g(p: ref/i32) -> ref/i32 during p\n    var x = p\n    let local: i32 = 1\n    var y = local@ref\n    assign(x@uniq, y@uniq)\n    return x\n", "x", "requires the borrow local@ref outlives p, which is false", "ref/i32 during p")]
    [InlineData("func assign<T>(a: uniq/T, b: uniq/T) -> () => ()\nfunc h(p: ref/i32) -> ref/i32 during p\n    var x = p\n    let local: i32 = 1\n    var y = local@ref\n    assign(y@uniq, x@uniq)\n    return x\n", "x", "requires the borrow local@ref outlives p, which is false", "ref/i32 during p")]
    public void AnInnerBorrowIsNamedAndRelated(string body, string text, string label, string destination)
    {
        var source = body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), text, label), (error.Code, Text(source, error.Span), error.Label));
        Assert.Equal(("fit", destination), (error.Reason![3].Value, error.Reason[4].Value));
        Assert.Contains(error.Related!, x => x.Role == "origin" && (Text(source, x.Span) == "local@ref" || Text(source, x.Span) == "local"));
    }

    // A valid counterpart: the stored value's Origin fits the inner position, so the call is accepted. (The exclusive forms with a
    // fitting stored reference meet the existing CallActivationConflict_Kd limit of ownership, as on the base.)
    [Fact]
    public void AnInnerBorrowThatFitsIsAccepted()
    {
        var valid = DiagnosticCorpus.Check("func needs(x: ref/Option<ref/i32 during p>, p: ref/i32) -> i32 => 1\nfunc g(p: ref/i32) -> i32\n    let o: Option<ref/i32 during p> = .Some(p)\n    return needs(o@ref, p)\n" + Main);
        Assert.True(valid.Accepted, string.Join("\n", valid.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 10.4 step 2, 15.6.1: Function-typed parameters are compared by their structural part too, so a generic candidate whose
    // substituted result Origin is static is not better than the nongeneric one, and step 3 prefers the nongeneric candidate (it
    // selected the generic one, printing 1).
    [Fact]
    public void FunctionTypedParametersRankByStructure()
        => ScalarEmissionTest.EmitFixture("CallOriginRelationFunctionRank", "func make<T>(action: (ref/i32) -> T) -> i32 => 1\nfunc make(action: (ref/i32) -> ref/i32) -> i32 => 2\nfunc pickStatic(n: ref/i32) -> ref/i32 during static => $abort(\"never\")\nrequire make(pickStatic) == 2 else => $abort(\"ranked\")", string.Empty);

    // SPEC 23.1: a declared relation relates its clause. The owner's O-835 (A) (SPEC 15.3.6): needs' clause makes the call's `a`
    // `static`, so the one record is p's fit to it, which names its destination and relates the clause that fixed it.
    [Fact]
    public void ADeclaredRelationRelatesItsClause()
    {
        var source = Clause + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "p", "requires p outlives static, which is not proven"), (error.Code, Text(source, error.Span), error.Label));
        Assert.Equal("fit", error.Reason![3].Value);
        Assert.Equal(["relation", "longer", "shorter", "source", "destination"], error.Reason.Select(static x => x.Name));
        var related = Assert.Single(error.Related!);
        Assert.Equal(("relation", "origin a outlives static"), (related.Role, Text(source, related.Span)));
    }

    // SPEC 15.4.3 rule 1, 23.1 (DECISIONS R7-M406): f's result omits its Origin, which is x's pair Origin `o`; SS's clause puts it above
    // `static`, so p's fit relates that clause, as the fit to a written Origin does. `o` is no variable of the solve (IsOwnVariable).
    [Fact]
    public void AFitToAPairsOriginRelatesTheClauseThatFixedIt()
    {
        const string source = "struct SS {a}\n    origin a outlives static\n    public let d: ref/i32 during a\nstruct Inv<T>\n    public let f: (T) -> T\nfunc f<s/T>(x: s/T, y: Inv<s/T>) -> Option<SS>\n    s is ref\n    return .None\nfunc g<k/V>(p: k/V during q, c: Inv<k/V during static>) -> i32\n    k is ref\n    let r = f(p, c@move)\n    return 0\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics, static x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "p"), (error.Code, Text(source, error.Span)));
        Assert.Equal([("relation", "origin a outlives static")], (error.Related ?? []).Select(x => (x.Role, Text(source, x.Span))));
    }

    // SPEC 23.1, 15.3.6 (the owner's O-835 (A)): a construction's fit to a slot that its Type's clause made `static` relates that clause,
    // as a call's does (ADeclaredRelationRelatesItsClause): a struct's constructor, positional and named, and its own clause (Pl). An enum
    // Case's payload fit relates none yet (null: class 4, PLAN row pending).
    [Theory]
    [InlineData("struct Hold {s}\n    origin s outlives static\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\nfunc f(r: ref/i32) -> ()\n    let h = Hold.init(r)\n", "r", "origin s outlives static")]
    [InlineData("struct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\nfunc f(p: ref/i32) -> ()\n    let t = T.init(x: p)\n", "p", "origin a outlives static")]
    [InlineData("struct Pl {s}\n    public let p: ref/i32 during s\n    public init(p: ref/i32 during s)\n        origin s outlives static\n        self.p = p\nfunc f(r: ref/i32) -> ()\n    let h = Pl.init(r)\n", "r", "origin s outlives static")]
    [InlineData("enum E {a}\n    origin a outlives static\n    One(ref/i32 during a)\nfunc f(r: ref/i32) -> ()\n    let e = E.One(r)\n", "r", null)]
    public void AConstructionsFitRelatesTheClauseThatFixedItsSlot(string body, string at, string? clause)
    {
        var source = body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics, static x => x.Severity == DiagnosticSeverity.Error);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), at), (error.Code, Text(source, error.Span)));
        Assert.Equal(clause is null ? [] : [("relation", clause)], (error.Related ?? []).Select(x => (x.Role, Text(source, x.Span))));
    }

    // SPEC 15.6.1, 15.6.4 step 3, 23.1.2 (R7-O1 b1; G1128 R1.3 (i), G147 rulings 22 and 23 with the Middle's word of 2026-11-21): the
    // fresh Origin's `==` is the record, at the second input, relating the input that fixed it. That input's well-formedness reads `o` at
    // its fixed partners (DECISIONS R7-M617, amending BU-241) and repeats nothing: o's value bounds the input's own Origin as any bound does
    // (15.3.6; PLAN G3104).
    [Fact]
    public void AFreshEqualityRelatesTheInputThatFixedIt()
    {
        var source = Fresh + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        var unproven = nameof(DiagnosticCode.UnprovenOriginRelation_Kd);
        Assert.Equal([(unproven, "q", "requires y == x, which is not proven")], errors.Select(x => (x.Code, Text(source, x.Span), x.Label)));
        var error = errors[0];
        Assert.Equal("==", error.Reason![0].Value);
        var related = Assert.Single(error.Related!);
        Assert.Equal(("relation", "p"), (related.Role, Text(source, related.Span)));
    }

    // SPEC 15.3.6, 15.6.1, 23.1.2 (G1128 R1.3 (i); G147 rulings 22, 23, 26; DECISIONS Q13, BU-241 as R7-M617 amends it): an Origin
    // invariant at two inputs whose fixed partners are not proven equal gives the partners' `==`. The solve holds its representative,
    // runs its fixed point again over the other variables and publishes the failure (OriginInference.Marked); each clause and input
    // premise of the call that reads it reads its fixed partners in its place, never the stand-in, in either argument order. An input's
    // Origin that o bounds is shortened by it as by any bound (15.3.6; PLAN G3104), so the input's premise repeats the failed equality at
    // no input; pairc's `w outlives x` beside `origin w outlives y`, a clause over o, still does (a dependent record, Q13; PLAN's class-4
    // row). One that fails at the partners whatever the equality, pairc's clause `k outlives o` without a
    // premise on w (`w outlives x`, `w outlives y`), is an independent failure (SPEC 23.1.2), reported; so is pairw's `z outlives u`.
    // Valid controls: `origin b outlives a`, and a construction whose partners are equal. The same holds at a requirement that a group
    // offers as two candidates (SwapK, SwapC; PLAN G1078): each candidate's solve state is its own, so the rejected candidate's solve
    // leaves the winner's published failure in place, whichever candidate is tried last.
    [Theory]
    [InlineData(InvO + "    invo(x, y)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(InvO + "    origin b outlives a\n    invo(x, y)\n", "clean")]
    [InlineData("func inv3o(x: uniq/(ref/i32 during o), z: uniq/(ref/i32 during o)) -> () => ()\nfunc h(x: uniq/(ref/i32 during a), z: uniq/(ref/i32 during b)) -> ()\n    inv3o(x, z)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(PairK + "    pairk(p, q)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(PairK + "    pairk2(q, p)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(PairC + "    return pairc(p, q, r)\n", "3*UnprovenOriginRelation_Kd")]
    [InlineData(PairC + "    return pairc2(q, p, r)\n", "3*UnprovenOriginRelation_Kd")]
    [InlineData(PairC + "    origin w outlives y\n    return pairc(p, q, r)\n", "2*UnprovenOriginRelation_Kd")]
    [InlineData(PairC + "    origin w outlives y\n    return pairc2(q, p, r)\n", "2*UnprovenOriginRelation_Kd")]
    [InlineData(PairW + "    pairw(p, q@move, s, t)\n", "2*UnprovenOriginRelation_Kd")]
    [InlineData(PairW + "    pairw2(q@move, p, s, t)\n", "2*UnprovenOriginRelation_Kd")]
    [InlineData(PairW + "    origin z outlives u\n    pairw(p, q@move, s, t)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(EnumTwo + "    origin x == y\n    let e = E.Two(p, q, w)\n    return 0\n", "clean")]
    [InlineData(SwapK + "    T is Swap<i32>\n    T is Swap<i64>\n    T.sw(p, q, n)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(SwapK + "    T is Swap<i64>\n    T is Swap<i32>\n    T.sw(p, q, n)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(SwapC + "    T is Swap<i32>\n    T is Swap<i64>\n    T.sw(p, q, r, n)\n", "3*UnprovenOriginRelation_Kd")]
    [InlineData(SwapK + "    T is Swap<i32>\n    T is Swap<i64>\n    origin x == y\n    origin w outlives x\n    T.sw(p, q, n)\n", "clean")]
    public void AFailedEqualityIsTheRecordItsReadersRestOn(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 15.6.1, 15.6.5, 23.1.2 (PLAN G3122): an equality with a region of the body at an end is no failed one at the call: it bounds the region, A5 judges it with every
    // bound recorded and accepts it here, so the call owes its clauses and premises, over either place. Taken as failed, they were dropped with no record, and safe code
    // read a freed value (O0 and O2). A comparison reads the call's region as its value, in either order, and proves the equality (each; labels, blind: .90, .91, 1225dx). Nor is one
    // that is proven in the cases that have its place (Cased; SPEC 8.15.2): it leaves no record, so the clause is asked.
    [Theory]
    [InlineData("    put(b, y@uniq, z@uniq)\n    return y\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    put(b, y@uniq, z@uniq)\n    return z\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    put(b, y@uniq, z@uniq)\n    return o\n", "clean")]
    [InlineData("    put(o, y@uniq, z@uniq)\n    return y\n", "clean")]
    [InlineData("    putw(b, y@uniq, z@uniq, .None)\n    return y\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    putw(o, y@uniq, z@uniq, .None)\n    return y\n", "clean")]
    [InlineData("    var u = o\n    putr(b, y@uniq, z@uniq, u@uniq)\n    return u\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    var u = o\n    putr(o, y@uniq, z@uniq, u@uniq)\n    return u\n", "clean")]
    [InlineData("    put(b, e@uniq, z@uniq)\n    return o\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    put(b, z@uniq, e@uniq)\n    return o\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData("    put(o, z@uniq, e@uniq)\n    return z\n", "clean")]
    [InlineData("    each(same@ref, e@uniq, z@uniq)\n    return o\n", "clean")] // SPEC 15.6.4: the call's region "is read as the value the call fixed", also by a comparison
    [InlineData("    each(same@ref, z@uniq, e@uniq)\n    return o\n", "clean")] // SPEC 15.6.4: the call's region "is read as the value the call fixed", also by a comparison
    [InlineData("    each(same@ref, y@uniq, z@uniq)\n    return o\n", "clean")] // SPEC 15.6.4: the call's region "is read as the value the call fixed", also by a comparison
    [InlineData(Cased + "\n    putc(b, y, y2@move)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(Cased + "\n    origin b outlives a\n    putc(b, y, y2@move)\n", "clean")]
    public void AnEqualityThatARegionTakesIsNoFailure(string call, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(Places + call));

    // SPEC 10.8 (as revised; the owner's O-450 (a), O-451 (a)), 15.3.5, 15.3.6 (G1128): a slot's Origins are variables of the call's one
    // solve, each bounded by every binding at its composed polarity, so a slot bound at contravariant positions takes 15.3.6's lower
    // bound that outlives the other (app2 under `a outlives b`: `a`), a Tuple slot is solved per Origin, and a slot bound at both
    // polarities is invariant with the covariant candidate (app's `b`), whatever the argument order. Each was rejected while Infer merged
    // the bindings' Origins into one meet; their invalid twins keep one record, the relation their labels name.
    [Theory]
    [InlineData(App2 + "i32\n    origin a outlives b\n    let r = app2(g@move, h@move)\n    return 0\n", "clean")]
    [InlineData(App2 + "ref/i32 during a\n    origin a outlives b\n    return app2(g@move, h@move)\n", "clean")]
    [InlineData(App2 + "ref/i32 during b\n    origin a outlives b\n    return app2(g@move, h@move)\n", "clean")]
    [InlineData(App2T + "(ref/i32 during a, ref/i32 during d)\n    origin a outlives b\n    origin d outlives c\n    return app2t(g@move, h@move)\n", "clean")]
    [InlineData(App2T + "(ref/i32 during e0, ref/i32 during d)\n    origin a outlives b\n    origin d outlives c\n    return app2t(g@move, h@move)\n", "1*UnprovenOriginRelation_Kd")]
    [InlineData(AppV + "ref/i32 during b\n    origin b outlives a\n    return app(g@move, v)\n", "clean")]
    [InlineData(AppV + "ref/i32 during b\n    origin b outlives a\n    return app2v(v, g@move)\n", "clean")]
    [InlineData(AppV + "i32\n    let r = app(g@move, v)\n    return 0\n", "1*UnprovenOriginContract_Kd")]
    public void ASlotsOriginsAreVariablesOfTheCallsSolve(string source, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // SPEC 15.3.6 ("No candidate"), 15.3.5, 10.8: E's Origin stands at a contravariant place, so p and q, which nothing orders, give T's Origin no
    // value. It has none; it does not wait for one: a, which T's Type bounds in `ref/T during a`, is r, and F's Constraint holds. A result that needs
    // T's Origin to be p fails alone.
    [Theory]
    [InlineData("slot-none-v", "i32", "0", "i32", "")]
    [InlineData("slot-out-i", "T", "y@move", "E during p", "UnprovenOriginRelation_Kd: return mk(x, y@move, f@move)")]
    public void ASlotsOriginWithoutAValueWaitsForNone(string form, string result, string value, string returned, string records)
    {
        var source =
            "struct E {s}\n    public let call: Option<(ref/i32 during s) -> i32>\n    public init(call: Option<(ref/i32 during s) -> i32>) => self.call = call@move\n" +
            $"func mk<T, F>(x: ref/T during a, y: T, f: F) -> {result}\n    F is (ref/i32 during a) -> i32\n    return {value}\n" +
            $"func h(x: ref/(E during p) during r, y: E during q, f: (ref/i32 during r) -> i32) -> {returned}\n    return mk(x, y@move, f@move)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // SPEC 15.6.1 ("equal to several fixed Origins, those must be equal"), 15.3.6's invariant row: q, which cell's region and cp's fixed w bound
    // from both sides, is w whatever the argument order, and the region, equal to it, is checked against it (own), so a nested body reads j.s
    // as w. With cell's argument first q was that region, and each -v but pc and pcc was UnprovenOriginRelation_Kd. Two fixed Origins that
    // are not equal fail at the call in either order (two). A region of an enclosing body is fixed in a nested one (15.6.5; reg).
    [Theory]
    [InlineData("cp-v", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk2(cell@uniq, cp)\n    let k = func [w] () -> ref/i32 during j.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pc-v", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk2(cp, cell@uniq)\n    let k = func [w] () -> ref/i32 during j.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ccp-v", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk3(cell@uniq, cell2@uniq, cp)\n    let k = func [w] () -> ref/i32 during j.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("cpc-v", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk3(cell@uniq, cp, cell2@uniq)\n    let k = func [w] () -> ref/i32 during j.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("pcc-v", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk3(cp, cell@uniq, cell2@uniq)\n    let k = func [w] () -> ref/i32 during j.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("cp-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk2(cell@uniq, cp)\n    let k = func [one] () -> ref/i32 during j.s => one\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [one] () -> ref/i32 during j.s => one")]
    [InlineData("pc-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk2(cp, cell@uniq)\n    let k = func [one] () -> ref/i32 during j.s => one\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [one] () -> ref/i32 during j.s => one")]
    [InlineData("ccp-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk3(cell@uniq, cell2@uniq, cp)\n    let k = func [one] () -> ref/i32 during j.s => one\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [one] () -> ref/i32 during j.s => one")]
    [InlineData("cp-own-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk2(cell@uniq, cp)\n    cell = .Some(one)\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let b: J{j} = mk2(cell@uniq, cp)")]
    [InlineData("pc-own-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk2(cp, cell@uniq)\n    cell = .Some(one)\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let b: J{j} = mk2(cp, cell@uniq)")]
    [InlineData("twoc12-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk3(cell@uniq, cp, dp)\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let b: J{j} = mk3(cell@uniq, cp, dp)")]
    [InlineData("twoc21-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc mk3(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>, s3: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32, cp: uniq/Option<ref/i32 during w>, dp: uniq/Option<ref/i32 during one>) -> i32\n    var cell: Option<ref/i32> = .None\n    var cell2: Option<ref/i32> = .None\n    let b: J{j} = mk3(cell@uniq, dp, cp)\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let b: J{j} = mk3(cell@uniq, dp, cp)")]
    [InlineData("reg-ce-v", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(p: ref/i32, z: ref/i32) -> i32\n    var a = p\n    let d = func [a, z] (t: uniq/Option<ref/i32 during a>, w2: ref/i32 during a) -> i32\n        var c: Option<ref/i32> = .None\n        let b: J{j} = mk2(c@uniq, t)\n        let k = func [w2] () -> ref/i32 during j.s => w2\n        return 0\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("reg-ec-v", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(p: ref/i32, z: ref/i32) -> i32\n    var a = p\n    let d = func [a, z] (t: uniq/Option<ref/i32 during a>, w2: ref/i32 during a) -> i32\n        var c: Option<ref/i32> = .None\n        let b: J{j} = mk2(t, c@uniq)\n        let k = func [w2] () -> ref/i32 during j.s => w2\n        return 0\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("reg-ce-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(p: ref/i32, z: ref/i32) -> i32\n    var a = p\n    let d = func [a, z] (t: uniq/Option<ref/i32 during a>, w2: ref/i32 during a) -> i32\n        var c: Option<ref/i32> = .None\n        let b: J{j} = mk2(c@uniq, t)\n        let k = func [z] () -> ref/i32 during j.s => z\n        return 0\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [z] () -> ref/i32 during j.s => z")]
    [InlineData("reg-ec-i", "struct J {s}\n    public let n: i32\n    public init() => self.n = 1\nfunc mk2(s1: uniq/Option<ref/i32 during q>, s2: uniq/Option<ref/i32 during q>) -> J during q => $abort(\"no\")\nfunc f(p: ref/i32, z: ref/i32) -> i32\n    var a = p\n    let d = func [a, z] (t: uniq/Option<ref/i32 during a>, w2: ref/i32 during a) -> i32\n        var c: Option<ref/i32> = .None\n        let b: J{j} = mk2(t, c@uniq)\n        let k = func [z] () -> ref/i32 during j.s => z\n        return 0\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let k = func [z] () -> ref/i32 during j.s => z")]
    public void AFixedOriginAmongAnInvariantVariablesEqualsIsItsValue(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.3.6's invariant row, 15.3.7: where f's Function Type is compared with swap, q is equal to r's region (s) and to t, the meet of b and that
    // region (k, and p with the result). The region alone is q's value whatever the order of the inputs, and that b outlives it is the row by which
    // the write through s is judged (i). With the meet as the value, r@uniq's Type would owe that b outlives its borrow. Refused before: ksp.
    [Theory]
    [InlineData("ksp-v", "k: (ref/i32 during q) -> ref/i32 during q, s: uniq/(ref/i32 during q), p: ref/i32 during q", "(ref/i32 during t) -> ref/i32 during t, uniq/S, ref/i32 during t", "id, s@move, x", "", "")]
    [InlineData("skp-v", "s: uniq/(ref/i32 during q), k: (ref/i32 during q) -> ref/i32 during q, p: ref/i32 during q", "uniq/S, (ref/i32 during t) -> ref/i32 during t, ref/i32 during t", "s@move, id, x", "", "")]
    [InlineData("ksp-i", "k: (ref/i32 during q) -> ref/i32 during q, s: uniq/(ref/i32 during q), p: ref/i32 during q", "(ref/i32 during t) -> ref/i32 during t, uniq/S, ref/i32 during t", "id, s@move, x", "    b@follow = 5\n", "ComparisonLoanConflict_Kd: b@follow = 5")]
    public void ARegionAmongAnInvariantVariablesEqualsIsItsValueBeforeAMeetThatHoldsIt(string form, string inputs, string required, string arguments, string later, string records)
    {
        var program = "func see<T>(t: ref/T) => ()\nfunc id(y: ref/i32) -> ref/i32 during y => y\n" +
            $"func swap({inputs}) -> ref/i32 during q\n    let old = s@follow\n    s@follow = p\n    return k(old)\n" +
            $"func f<S>(x: ref/i32 during t, s: uniq/S, put: ({required}) -> ref/i32 during t)\n    _ = put({arguments})\n" +
            $"func g(b: uniq/i32, o: ref/i32)\n    var r = o\n    f(b@follow@ref, r@uniq, swap)\n{later}    see(r@ref)\npublic func main() => ()";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 10.8 (as revised), 15.3.5, 15.3.6 (G1128's review twins and guards, labelled before any run): a slot bound covariantly
    // through two Function layers beside a contravariant binding is invariant with the covariant candidate `a` (r-f2b), two
    // contravariant payloads of a construction take the lower bound that outlives the other (r-con2), and a slot bound to a Function
    // Type is solved whatever the argument order (r-fs-sw); their invalid twins report the one relation their labels name, never a meet.
    // The guards keep dev's acceptance: a written Origin (c1k-ret-a), a contravariant and a covariant binding returned at the lower
    // one (e9-ret-a), one contravariant binding (p1-one) and an Origin-free slot (p4-int).
    [Theory]
    [InlineData(AppF + "    origin a outlives b\n    return appf(gg@move, h@move)\n", null)]
    [InlineData(AppF + "    origin b outlives a\n    return appf(gg@move, h@move)\n", "requires a outlives b")]
    [InlineData(
        "enum Sk2<T>\n    Two((T) -> i32, (T) -> i32)\n\nfunc u(w: ref/i32 during a, x: ref/i32 during b, g: (ref/i32 during a) -> i32, " +
        "h: (ref/i32 during b) -> i32) -> i32\n    origin a outlives b\n    let e = Sk2.Two(g@move, h@move)\n    return 0\n",
        null)]
    [InlineData(PickF + "i32\n    origin a outlives b\n    let r = pickv(h@move, g@move)\n    return 0\n", null)]
    [InlineData(PickF + "(ref/i32 during b) -> i32\n    origin a outlives b\n    return pickv(h@move, g@move)\n", "requires b outlives a")]
    [InlineData(
        "func app2k(g: (ref/i32 during k) -> i32, h: (ref/i32 during k) -> i32) -> ref/i32 during k => $abort(\"no\")\n" +
        "func u(w: ref/i32 during a, x: ref/i32 during b, g: (ref/i32 during a) -> i32, h: (ref/i32 during b) -> i32) -> ref/i32 during a\n" +
        "    origin a outlives b\n    return app2k(g@move, h@move)\n",
        null)]
    [InlineData(AppV + "ref/i32 during a\n    origin b outlives a\n    return app(g@move, v)\n", null)]
    [InlineData(
        "func app1<T>(g: (T) -> i32) -> T => $abort(\"no\")\nfunc u(w: ref/i32 during a, g: (ref/i32 during a) -> i32) -> ref/i32 during a\n" +
        "    return app1(g@move)\n",
        null)]
    [InlineData(
        "func app1<T>(g: (T) -> i32) -> T => $abort(\"no\")\nfunc takeInt(n: i32) -> i32 => n\nfunc u() -> i32\n    let r = app1(takeInt)\n" +
        "    return 0\n",
        null)]
    public void ASlotsBindingsMeetAtTheirOwnPolarities(string source, string? relation)
    {
        var records = DiagnosticCorpus.Check(source, "Library").Diagnostics;
        if (relation is null)
        {
            Assert.Empty(records);
            return;
        }

        var record = Assert.Single(records);
        Assert.Equal(nameof(DiagnosticCode.UnprovenOriginContract_Kd), record.Code);
        Assert.Contains(relation, record.Label);
    }

    // SPEC 15.6.1, 23.1.2 (G1128 R1.3 (i); G147 ruling 29; PLAN: a dependent record of a failed equality outside the solve's readers):
    // the result's fit at its destination, over `o` or over a per-call Origin the solve formed from `o`, and a construction Type's clause
    // proof read the substituted value, not the solve's published failure, as does an argument's covariant fit over a slot's invariant
    // Origin (pko's `r` beside `T`'s two invariant partners), so whether their dependent record is reported depends on the argument
    // order. Each order reports the independent `==`; the count is not pinned until that issue is decided.
    [Theory]
    [InlineData(PairO + "ref/i32 during y\n    return pairo(p, q)\n")]
    [InlineData(PairO + "ref/i32 during y\n    return pairo2(q, p)\n")]
    [InlineData(PairO + "ref/i32 during q\n    return pairr(p, q)\n")]
    [InlineData(PairO + "ref/i32 during q\n    return pairr2(q, p)\n")]
    [InlineData(EnumTwo + "    let e = E.Two(p, q, w)\n    return 0\n")]
    [InlineData(EnumTwo + "    let e = E.Two(q, p, w)\n    return 0\n")]
    [InlineData(SlotPko + "    pko(p, q, r)\n")]
    [InlineData(SlotPko + "    pko(q, p, r)\n")]
    public void AFailedEqualityIsReportedInEitherOrder(string source)
    {
        var equality = Assert.Single(DiagnosticCorpus.Check(source + Main).Diagnostics, static x => x.Reason is [{ Value: "==" }, ..]);
        Assert.Equal(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), equality.Code);
    }

    // SPEC 10.3, 15.6.1: an expected result never filters by Origins; the result's relation is one record at its destination, and a
    // meet at its longer end names the failing operand (SPEC 15.3.6). A constructor call whose local's clause fixes its slot is that
    // record at the call (it was NoApplicableOverload_Kd at the call, and a fact-less UnprovenConstraint_Kd before local slots were
    // judged by variance). A local annotation's fit is A5's at its initializer (H11b D5, R7-O1 H), and a returned call's record is A5's
    // one at the call (its twin at the return statement, H0b §5.4, R4-M108, H3b T50, went with Binding's record there).
    [Theory]
    [InlineData("struct H {s}\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\n\nfunc f(a: ref/i32, b: ref/i32) -> i32\n    let h: H{x} = H.init(a)\n        origin x.s == b\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "H.init(a)", "requires a outlives b, which is not proven", null)]
    [InlineData("func take(x: ref/i32) -> ref/i32 during x => x\nfunc f(x: ref/i32) -> ref/i32 during x\n    let local: i32 = 5\n    return take(local)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "take(local)", "requires the borrow local outlives x, which is false", "local")]
    [InlineData("func two(a: ref/i32, b: ref/i32) -> ref/i32 during b\n    origin a outlives b\n    return a\nfunc caller(p: ref/i32, q: ref/i32) -> ref/i32 during q => two(p, q)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "two(p, q)", "requires p outlives q, which is not proven", null)]
    [InlineData("func first<T>(a: T, b: T) -> T => a@move\nfunc caller(p: ref/i32, q: ref/i32) -> ref/i32 during p => first(p, q)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "first(p, q)", "requires q outlives p, which is not proven", null)]
    [InlineData("func id(a: ref/i32) -> ref/i32 during a => a\nfunc caller(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    let r: ref/i32 during p = id(q)\n    return r\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "id(q)", "requires q outlives p, which is not proven", null)]
    // A join's fit is recorded at the source that supplies its longer end (R7-O1 H, D5's Site for a join).
    [InlineData("func id(a: ref/i32) -> ref/i32 during a => a\nfunc caller(p: ref/i32, q: ref/i32, c: bool) -> ref/i32 during p\n    return if c => p else => id(q)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "id(q)", "requires q outlives p, which is not proven", null)]
    [InlineData("func id(a: ref/i32) -> ref/i32 during a => a\nfunc keep(x: ref/i32 during static) -> i32 => 1\nfunc caller(q: ref/i32) -> i32 => keep(id(q))\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "id(q)", "requires q outlives static, which is not proven", null)]
    [InlineData("func pick2(a: ref/i32, b: ref/i32) -> ref/i32 during b => b\nfunc f(p: ref/i32) -> ref/i32 during p\n    let short = 2\n    return pick2($abort(\"x\"), short@ref)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "pick2($abort(\"x\"), short@ref)", "requires the borrow short@ref outlives p, which is false", "short@ref")]
    [InlineData(OwnBodyCall + "    let p: (i32, ref/i32 during k) = f<i32>(1, z, z)\n    return (t@move, y)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "f<i32>(1, z, z)", "requires j outlives k, which is not proven", null)]
    [InlineData(OwnBodyValue + "    let g = h\n    let p: ref/i32 during k = g(z, z)\n    return y\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "g(z, z)", "requires j outlives k, which is not proven", null)]
    [InlineData(OwnBodyValue + "    let e: (ref/i32 during j, ref/i32 during j) -> ref/i32 during k = h\n    return y\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd), "h", "the result requires j outlives k, which is not proven", null)]
    [InlineData(OwnBodyCall + "    let e: (i32, ref/i32 during j, ref/i32 during j) -> (i32, ref/i32 during k) = f<i32>\n    return (t@move, y)\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd), "f<i32>", "the result requires j outlives k, which is not proven", null)]
    [InlineData(OwnBodyGetter + "            let v: ref/i32 during static = self.view\n            return self.n@ref\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "self.view", "requires self outlives static, which is not proven", null)]
    [InlineData("enum Holder {at}\n    Some(ref/i32 during at)\n    Empty\n    public func remake(self: ref/Self, v: ref/i32) -> Holder during at => .Some(v)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "v", "requires v outlives self.at, which is not proven", null)]
    [InlineData(OwnBodyCall + "    let p: (ref/i32 during j, ref/i32 during j) = f<ref/i32 during k>(y, z, z)\n    return (t@move, y)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "f<ref/i32 during k>(y, z, z)", "requires k outlives j, which is not proven", null)]
    [InlineData(OwnBodyConstructor + "        let b: Box<ref/i32 during j> = Box<ref/i32 during k>.init(y, z, z)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Box<ref/i32 during k>.init(y, z, z)", "requires k outlives j, which is not proven", null)]
    [InlineData(OwnBodyCall + "    let p: (ref/i32 during j, ref/i32 during j) = f(y, z, z)\n    return (t@move, y)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "f(y, z, z)", "requires k outlives j, which is not proven", null)]
    [InlineData(OwnBodyMethod + "        let p: (ref/i32 during j, ref/i32 during j) = self.m<ref/i32 during k>(y, z, z)\n        return (u@move, y)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "self.m<ref/i32 during k>(y, z, z)", "requires k outlives j, which is not proven", null)]
    [InlineData(OwnBodyInput + "    let p: (ref/i32 during j, ref/i32 during j) = h<ref/i32 during y>(y, z, z)\n    return (t@move, z)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h<ref/i32 during y>(y, z, z)", "requires y outlives j, which is not proven", null)]
    public void TheResultRelationIsJudgedAtItsDestination(string body, string code, string text, string label, string? origin)
    {
        var source = body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal([(code, text, label)], errors.Select(x => (x.Code, Text(source, x.Span), x.Label)));
        if (origin is not null)
        {
            // A5's record relates the borrow that created the Loan, where it finds one, beside the origin (DIAGNOSTICS; R7-O1 H).
            (string, string)[] related = code == nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) ? [("borrow", origin), ("origin", origin)] : [("origin", origin)];
            Assert.All(errors, x => Assert.Equal(related, x.Related!.Select(y => (y.Role, Text(source, y.Span)))));
        }
    }

    // SPEC 10.4 step 2, 15.6.1: Origin bindings never rank candidates, so a candidate whose Origin relation fails is still selected.
    [Fact]
    public void SelectionIgnoresOriginParts()
    {
        var literal = "func h(x: ref/i32 during static, y: i32) -> i32 => 1\nfunc h(x: ref/i32, y: i64) -> i32 => 2\nfunc caller(p: ref/i32) -> i32 => h(p, 1)\nfunc staticCaller(p: ref/i32 during static) -> i32 => h(p, 1)\n" + Main;
        Assert.Equal([nameof(DiagnosticCode.AmbiguousBinding_Kd), nameof(DiagnosticCode.AmbiguousBinding_Kd)], DiagnosticCorpus.Check(literal).Diagnostics.Select(static x => x.Code));

        // The nongeneric candidate wins by step 3; its relation is then Unproven (it was the generic one, printing 2).
        var generic = "func k(x: ref/i32 during static, y: i32) -> i32 => 1\nfunc k<T>(x: ref/i32, y: T) -> i32 => 2\nfunc caller(p: ref/i32) -> i32 => k(p, 1@i32)\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(generic).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "p"), (error.Code, Text(generic, error.Span)));
    }

    [Theory]
    [InlineData("Ranked", "func m<T>(x: ref/i32 during static, y: T) -> i32 => 1\nfunc m(x: ref/i32, y: i32) -> i32 => 2\nfunc caller(p: ref/i32) -> i32 => m(p, 1@i32)\nlet v: i32 = 5\nrequire caller(v@ref) == 2 else => $abort(\"ranked\")")]
    [InlineData("Explicit", "func k(x: ref/i32 during static, y: i32) -> i32 => 1\nfunc k<T>(x: ref/i32, y: T) -> i32 => 2\nfunc localCaller(p: ref/i32) -> i32 => k<i32>(p, 1)\nlet v: i32 = 5\nrequire localCaller(v@ref) == 2 else => $abort(\"explicit\")")]
    public void AStructuralSelectionRuns(string name, string source)
        => ScalarEmissionTest.EmitFixture("CallOriginRelation" + name, source, string.Empty);

    // SPEC 15.6.5: selected call contracts constrain the local region and retain potential stored Loans.
    // The same contract is accepted while all sources live and rejected at destruction when one escapes its scope.
    [Theory]
    [InlineData("func put(anchor: ref/i32, target: uniq/(ref/i32 during anchor)) -> () => ()\nfunc f() -> ()\n    let a = 1\n    let c = 3\n    var slot: ref/i32 = c@ref\n    put(a@ref, slot@uniq)\n    Console.writeLine(\"\\(slot@follow)\")\n", "a@ref")]
    [InlineData("func put<T>(target: uniq/T, value: T) -> () => ()\nfunc f() -> ()\n    let a = 1\n    let b = 2\n    var slot = a@ref\n    put(slot@uniq, b@ref)\n    Console.writeLine(\"\\(slot@follow)\")\n", "b@ref")]
    [InlineData("func put<T>(target: uniq/T, value: T) -> () => ()\nfunc f() -> ()\n    let a = 1\n    var slot = a@ref\n    if true\n        let b = 2\n        put(slot@uniq, b@ref)\n    Console.writeLine(\"\\(slot@follow)\")\n", "b@ref")]
    [InlineData("func put(target: uniq/(ref/i32 during o), value: ref/i32 during o) -> () => ()\nfunc g(x: ref/i32) -> i32\n    let local = 1\n    var slot = local@ref\n    put(slot@uniq, x)\n    return slot@follow\n", "x")]
    public void CallsThatStoreIntoBodyOriginsKeepTheirLoans(string body, string text)
    {
        var source = body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        if (body.Contains("    if true", StringComparison.Ordinal))
        {
            // A5's record is at the destroyed local's declaration (R6-check H5, DECISIONS R5-M185; H3b T44), relates the stored borrow
            // and the holder `slot`, whose next use lies past the `if` block, at its declaration (DIAGNOSTICS A6's `Store` witness; the
            // U-T2 amendment of DECISIONS R4-M57), and has no Note ("`b` is destroyed here"; T49, until A6 publishes it).
            var error = Assert.Single(errors);
            Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "let b = 2", (string?)null), (error.Code, Text(source, error.Span), error.Note));
            Assert.Equal(
                [("borrow", text, "borrow that created the loan"), ("loan", "var slot = a@ref", "value retaining the conflicting loan")],
                error.Related!.Select(x => (x.Role, Text(source, x.Span), x.Label)));
        }
        else
        {
            Assert.Empty(errors);
            var c = MinimalEmissionTest.Analyze(source);
            Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        }

        Assert.Contains(text, source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("func two(a: ref/i32, b: ref/i32) -> ref/i32 during b\n    origin a outlives b\n    return a\nfunc caller(p: ref/i32, q: ref/i32) -> i32 => two(p, q)@follow\n")]
    [InlineData("func needs(a: ref/i32) -> i32\n    origin a outlives static\n    return 1\nfunc staticCaller(p: ref/i32 during static) -> i32 => needs(p)\n")]
    [InlineData("struct S\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func takes(self: ref/Self, x: ref/i32 during self) -> i32 => 1\n    public func view(self: ref/Self) -> ref/i32 during self => self.n@ref\nfunc viaReceiver(s: ref/S, x: ref/i32) -> i32 => s.takes(x)\nfunc viaReceiverOk(s: ref/S, x: ref/i32) -> i32\n    origin x outlives s\n    return s.takes(x)\nfunc viaReceiverSame(s: ref/S, x: ref/i32 during s) -> i32 => s.takes(x)\nfunc viaResult(s: ref/S) -> ref/i32 during s => s.view()\n")]
    public void AProvenCallRelationIsAccepted(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 15.6.1: Constraints whose proof involves Origins, such as Owned, still take part in applicability.
    [Fact]
    public void ConstraintsKeepTakingPartInApplicability()
    {
        var source = "func hold<T>(x: T, n: i32) -> i32\n    T is Owned\n    return 1\n\nfunc hold<T>(x: T, n: i64) -> i32 => 2\n\nfunc caller(p: ref/i32) -> i32 => hold(p, 1)\n\nfunc staticCaller(p: ref/i32 during static) -> i32 => hold(p, 1)\n" + Main;
        // SPEC 10.1 (DECISIONS: G572 U2a): an unproven candidate is compared as though applicable, so with neither strictly best the call is
        // ambiguous, as its Proven twin is (Q13: the first call was UnprovenConstraint_Kd by the deferral).
        Assert.Equal([nameof(DiagnosticCode.AmbiguousBinding_Kd), nameof(DiagnosticCode.AmbiguousBinding_Kd)], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
    }

    // SPEC 23.3: the console, the language server and JSON carry the call relation with its related location (Fresh's record relating
    // the input, its `==`: AFreshEqualityRelatesTheInputThatFixedIt).
    [Theory]
    [InlineData(Clause, "relation", "origin a outlives static")]
    [InlineData(Fresh, "relation", "p")]
    public void EveryOutputCarriesTheCallRelation(string body, string role, string related)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        var record = Assert.Single(check.Diagnostics, x => x.Related?.Any(r => r.Role == role) == true);
        var result = new DiagnosticResult(check.Diagnostics, check.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        Assert.Contains("UnprovenOriginRelation_Kd", console.Text, StringComparison.Ordinal);
        Assert.Contains($" = {role}: ", console.Text, StringComparison.Ordinal);
        Assert.Equal(related, Text(body + Main, record.Related![0].Span));

        var identity = SourceIdentity.FromPath(check.Sources[record.Source].Path);
        var index = Array.IndexOf(check.Diagnostics, record);
        var placed = WorkspaceCheck.Place(check, [identity], identity, false)[identity];
        Assert.Equal(check.Diagnostics.Length, placed.Length);
        var plain = placed[index];
        Assert.Equal((record.Code, record.Display!.Range), (plain.Code, plain.Range));
        var withRelated = WorkspaceCheck.Place(check, [identity], identity, true)[identity][index];
        Assert.Equal(record.Related![0].Range, Assert.Single(withRelated.RelatedInformation!).Location.Range);

        var json = JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Equal(result, JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.DiagnosticResult));
    }

    // SPEC 15.3.7, 15.6.4 step 3: the call proves its inputs' instantiated Types well formed. Where `c` cannot shorten, being fixed by
    // the invariant third input, the input whose Type is not well formed is the record, with the shared Origin's Borrow related.
    [Theory]
    [InlineData("    f(m@ref, q, w)\n")]
    [InlineData("    let h = f\n    h(m@ref, q, w)\n")]
    public void AnInputsWellFormednessIsJudgedAtThatInput(string call)
    {
        var source = Box + "func f(x: ref/i32 during a, y: ref/Box<ref/i32 during a> during c, z: uniq/(ref/i32 during c)) -> ()\n    z@follow = x\n" +
            "func g(q: ref/Box<ref/i32 during s> during t, w: uniq/(ref/i32 during t)) -> ()\n    let m: i32 = 5\n" + call + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "q", "requires the borrow m@ref outlives t, which is false"), (error.Code, Text(source, error.Span), error.Label));
        Assert.Equal("wellFormed", error.Reason![3].Value);
        Assert.Equal(["relation", "longer", "shorter", "source"], error.Reason.Select(static x => x.Name));

        // A5's record relates the shared Origin's Borrow as `borrow` beside `origin` (R6-check H5; H3b T49, until A6).
        Assert.Equal([("borrow", "m@ref"), ("origin", "m@ref")], error.Related!.Select(x => (x.Role, Text(source, x.Span))));
    }

    // SPEC 5.7, 10.5.1, 15.6.1, 15.6.4 step 3 (PLAN G2044): a literal takes its position's Type and proves no relation of it, so the call
    // proves its input's Type well formed wherever `null` stands (alone, in parentheses, in a Tuple or an array, in control flow whose
    // results are such parts) and at every call form (a Closure, a function value, an Item, a named function, a method, a deferred
    // generic call), as it does for `.None`. Before, the literal was read as typed evidence, and what the body returned or stored by that
    // premise left without its Loan. A named call's and an Item's solve shortens the result, which fails at its destination; an exclusive
    // input fixes b (m, h.m, d). The value call `i` records its one failure at the call, as the named call `n` does (PLAN G1921: the
    // second record at `null`, through the call's region that is now fixed there, went with it). The review's jtup-i, cftup-clo-i and
    // app-join-i's `launder` are the row `k(x, NullJoin)`. A literal at a borrow of the raw input materializes a temporary, which stores
    // its position's Type and proves nothing either (PLAN G2095's review p-nb-i, p-nbf-i: `ref/NullRaw`).
    [Theory]
    [InlineData(NullRaw, "k(x, null)", "null")]
    [InlineData(NullRaw, "k(x, (null))", "(null)")]
    [InlineData(NullRaw, "k(x, if c => null else => null)", "if c => null else => null")]
    [InlineData(NullTuple, "k(x, (null, 1))", "(null, 1)")]
    [InlineData("Option<ref/(ref/i32 during a) during b>", "k(x, .None)", ".None")]
    [InlineData(NullRaw, "g(x, null)", "null")]
    [InlineData(NullRaw, "i(x, null, y)", "i(x, null, y)")]
    [InlineData(NullRaw, "n(x, null, y)", "n(x, null, y)")]
    [InlineData(NullRaw, "stored(m(x, null, u), y)", "null")]
    [InlineData(NullRaw, "stored(h.m(x, null, u), y)", "null")]
    [InlineData(NullRaw, "stored(take(d(x, null, u, .None)), y)", "null")]
    [InlineData(NullArray, "k(x, [null])", "[null]")]
    [InlineData(NullTuple, "k(x, " + NullJoin + ")", NullJoin)]
    [InlineData(NullTuple, "k(x, if c => ((null), 1) else => return y)", "if c => ((null), 1) else => return y")]
    [InlineData(NullArray, "k(x, if c => [null] else => [null])", "if c => [null] else => [null]")]
    [InlineData("((" + NullRaw + ", i32), i32)", "k(x, ((" + NullJoin + "), 3))", "((" + NullJoin + "), 3)")]
    [InlineData("(i32, " + NullRaw + ")", "k(x, if c => (1, null) else => (2, null))", "if c => (1, null) else => (2, null)")]
    [InlineData(NullTuple, "g(x, " + NullJoin + ")", NullJoin)]
    [InlineData(NullTuple, "i(x, " + NullJoin + ", y)", "i(x, " + NullJoin + ", y)")]
    [InlineData(NullTuple, "r(x, " + NullJoin + ")", "r(x, " + NullJoin + ")")]
    [InlineData(NullTuple, "stored(m(x, " + NullJoin + ", u), y)", NullJoin)]
    [InlineData(NullArray, "stored(m(x, if c => [null] else => [null], u), y)", "if c => [null] else => [null]")]
    [InlineData(NullTuple, "stored(h.m(x, " + NullJoin + ", u), y)", NullJoin)]
    [InlineData("ref/(" + NullRaw + ")", "stored(m(x, null, u), y)", "null")]
    [InlineData("ref/(" + NullRaw + ")", "stored(m(x, if c => null else => null, u), y)", "if c => null else => null")]
    public void ANullArgumentsInputIsProvenAtTheCall(string input, string call, params string[] records)
    {
        string Source(string clause) =>
            $"func n(z: ref/i32 during a, w: {input}, y: ref/i32 during b) -> ref/i32 during b => z\n" +
            $"func r(z: ref/i32 during a, w: {input}) -> ref/i32 during b => z\n" +
            $"func m(z: ref/i32 during a, w: {input}, u: uniq/(ref/i32 during b)) -> ()\n    u@follow = z\n" +
            $"func d<T>(z: ref/i32 during a, w: {input}, u: uniq/(ref/i32 during b), e: Option<T>) -> Option<T>\n    u@follow = z\n    return e@move\n" +
            $"struct H\n    public init() => ()\n    public func m(self: ref/Self, z: ref/i32 during a, w: {input}, u: uniq/(ref/i32 during b)) -> ()\n        u@follow = z\n" +
            "func stored(done: (), y: ref/i32) -> ref/i32 => y\nfunc take(p: Option<i32>) -> () => ()\n" +
            $"func f(x: ref/i32 during a, y: ref/i32 during b, c: bool, h: ref/H, u: uniq/(ref/i32 during b), g: (ref/i32 during a, {input}) -> ref/i32 during b) -> ref/i32 during b\n" + clause +
            $"    let k = func [] (z: ref/i32 during a, w: {input}) -> ref/i32 during b => z\n    let i = n\n    return {call}\n" + Main;
        var source = Source(string.Empty);
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(records.Select(static x => (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), x)), errors.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source("    origin a outlives b\n")).Diagnostics);
    }

    // SPEC 8.1.2, 15.6.4 step 3 (PLAN G2094): a pair layer `s/(ref/i32 during a) during b` whose s another input fixes (`q@uniq`, `q@ref`,
    // a receiver) is the layer that binding forms there, and the call proves it as one written so (G2044): `null` alone, in a Tuple or in
    // control flow, `.None`, a default, the layer below another, a result-only b, the owner-or-uniq binder fixed to uniq, the owner-or-ref
    // binder fixed to ref (n), a call's result beside the callee's clause (g), and an owner binding over the caller's pair application (h),
    // whose formed Type has the pattern's shape: its slot `a`, not the pattern's `b`, is stored below the layer b. Before, the premise walk
    // met the application beside the Type it formed and proved nothing (or the pattern's slot), so the callee returned z without its Loan.
    [Theory]
    [InlineData(PairRaw, "ref or uniq", "k(x, q@uniq, null, y)")]
    [InlineData(PairRaw, "ref or uniq", "k(x, q@ref, null, y)")]
    [InlineData("(" + PairRaw + ", i32)", "ref or uniq", "k(x, q@uniq, (null, 1), y)")]
    [InlineData(PairRaw, "ref or uniq", "k(x, q@uniq, if c => null else => null, y)")]
    [InlineData("Option<" + PairRaw + ">", "ref or uniq", "k(x, q@uniq, .None, y)")]
    [InlineData("raw/(ref/(s/(ref/i32 during a) during b) during b)", "ref or uniq", "k(x, q@uniq, null, y)")]
    [InlineData("raw/(ref/(s/(ref/i32 during a) during c) during b)", "owner or uniq", "k(x, q@uniq, null, y)")]
    [InlineData(PairRaw, "ref or uniq", "d(x, q@uniq, y)")]
    [InlineData(PairRaw, "ref or uniq", "r(x, q@uniq, null)")]
    [InlineData(PairRaw, "ref or uniq", "P.init(q@uniq).m(x, null, y)")]
    [InlineData(PairRaw, "ref or uniq", "n(x, q@ref, null, y)")]
    [InlineData(PairRaw, "ref or uniq", "g(x, q@uniq, y).1")]
    [InlineData(PairRaw, "ref or uniq", "h(x, q, v@move, null, y)")]
    public void APairLayerFormedAtTheCallIsProvenThere(string input, string admitted, string call)
    {
        string Source(string clause) =>
            $"func k<s/T>(z: ref/i32 during a, t: s/T, w: {input}, y: ref/i32 during b) -> ref/i32 during b\n    s is {admitted}\n    return z\n" +
            $"func d<s/T>(z: ref/i32 during a, t: s/T, y: ref/i32 during b, w: {PairRaw} = null) -> ref/i32 during b\n    s is ref or uniq\n    return z\n" +
            $"func r<s/T>(z: ref/i32 during a, t: s/T, w: {PairRaw}) -> ref/i32 during b\n    s is ref or uniq\n    return z\n" +
            "struct P<s/T>\n    public var t: s/T\n    public init(t: s/T) => self.t = t@move\n" +
            $"    public func m(self, z: ref/i32 during a, w: {PairRaw}, y: ref/i32 during b) -> ref/i32 during b\n        s is ref or uniq\n        return z\n" +
            $"func n<s/T>(z: ref/i32 during a, t: s/T, w: {PairRaw}, y: ref/i32 during b) -> ref/i32 during b\n    s is owner or ref\n    return y\n" +
            $"func g<s/T>(z: ref/i32 during a, t: s/T, y: ref/i32 during b) -> ({PairRaw}, ref/i32 during b)\n    s is ref or uniq\n    origin a outlives b\n    return (null, y)\n" +
            "func h<s/T, p/W>(z: ref/i32 during a, t: s/T, v: p/W, w: raw/(ref/(s/(p/(ref/i32 during e) during a) during b) during b), y: ref/i32 during b) -> ref/i32 during b\n" +
            "    s is owner or uniq\n    p is ref or uniq\n    return z\n" +
            "func f<r/V>(x: ref/i32 during a, y: ref/i32 during b, c: bool, v: r/V) -> ref/i32 during b\n    r is ref or uniq\n" + clause + $"    var q = 1\n    return {call}\n" + Main;
        var source = Source(string.Empty);
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal([(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), call)], errors.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source("    origin a outlives b\n")).Diagnostics);
    }

    // SPEC 8.1.2, 15.6.4 step 3 (PLAN G2094): a pair application `p/(ref/i32 during a) during c` that the call binds to an application of
    // the caller's own pair of the same binder s (`OwnPair` under s := owner, p := the caller's s: a recursive call, a method of the same
    // Struct called from another, a method called on a value the caller made) is the Type that binding forms there, whose slot c the
    // callee returns as `Cell during b`; the call proves `c outlives b` as for any other binding. Each program's `%` line is the caller's
    // clause, indented as `indent`.
    [Theory]
    [InlineData(
        "func k<s/T, p/W>(z: uniq/i32 during a, t: s/T, v: p/W, w: " + OwnPair + ", y: ref/i32 during b, e: uniq/i32 during c, n: i32) -> Cell during b\n" +
        "    s is owner or uniq\n    p is owner or uniq\n%\n    if n > 0\n        var q = 1\n        return k(z@move, q, t@move, null, y, e@move, n - 1)\n    return U.mk(z@move)\n",
        "    ",
        "k(z@move, q, t@move, null, y, e@move, n - 1)")]
    [InlineData(
        "struct P<s/T>\n    public var t: s/T\n    public init(t: s/T) => self.t = t@move\n" +
        "    public func k<p/W>(self, z: uniq/i32 during a, v: p/W, w: " + OwnPair + ", y: ref/i32 during b, e: uniq/i32 during c) -> Cell during b\n" +
        "        s is owner or uniq\n        p is owner or uniq\n        return U.mk(z@move)\n" +
        "    public func m(self, z: uniq/i32 during a, y: ref/i32 during b, e: uniq/i32 during c, v: s/T) -> Cell during b\n" +
        "        s is owner or uniq\n%\n        origin a outlives b\n        var q = 1\n        let o = P.init(q)\n        return o.k(z@move, v@move, null, y, e@move)\n",
        "        ",
        "o.k(z@move, v@move, null, y, e@move)")]
    [InlineData(
        "struct P<s/T>\n    public var t: s/T\n    public init(t: s/T) => self.t = t@move\n" +
        "    public func m<p/W>(self, u: uniq/i32 during c, v: p/W, w: " + OwnPair + ", y: ref/i32 during b) -> Cell during b\n" +
        "        s is owner or uniq\n        p is ref or uniq\n        return U.mk(u@move)\n" +
        "    public func m2(self, x: uniq/i32 during c, z: s/T, y: ref/i32 during b) -> Cell during b\n" +
        "        s is ref or uniq\n%\n        var q = 1\n        return P.init(q).m(x@move, z@move, null, y)\n",
        "        ",
        "P.init(q).m(x@move, z@move, null, y)")]
    public void APairApplicationOfTheCallersOwnPairIsProvenThere(string program, string indent, string call)
    {
        string Source(string clause) => OwnCell + program.Replace("%\n", clause) + Main;
        var source = Source(string.Empty);
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal([(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), call)], errors.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source(indent + "origin c outlives b\n")).Diagnostics);
    }

    // SPEC 15.6.1, 15.6.4 step 3 (PLAN G2094): a Type slot V inside a pair application at a Signature position (`null`, in control
    // flow, at a temporary) is the formed Type's, walked over its solution `ref/i32 during e` (the typed input r): the call proves both
    // relations of e and a to the layer b, one record each, the one of e alone where the caller states `a outlives b`. Before, the walk
    // met the application beside its Type at the use and proved neither, so the callee returned z without its Loan.
    [Theory]
    [InlineData("raw/(s/(ref/V during a) during b)", "null")]
    [InlineData("raw/(s/(ref/V during a) during b)", "if c => null else => null")]
    [InlineData("ref/(raw/(s/(ref/V during a) during b))", "null")]
    public void ATypeSlotInsideAPairApplicationIsProvenAtTheCall(string input, string argument)
    {
        var call = $"k(x@move, q@uniq, r, {argument}, y)";
        string Source(string clause) => OwnCell +
            $"func k<s/T, V>(z: uniq/i32 during a, t: s/T, u: V, w: {input}, y: ref/i32 during b) -> Cell during b\n    s is ref or uniq\n    return U.mk(z@move)\n" +
            "func f(x: uniq/i32 during a, r: ref/i32 during e, y: ref/i32 during b) -> Cell during b\n" + clause + $"    var q = 1\n    let c = q > 0\n    return {call}\n" + Main;
        var source = Source(string.Empty);
        var unproven = (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), call);
        Assert.Equal([unproven, unproven], DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));
        source = Source("    origin a outlives b\n");
        Assert.Equal([unproven], DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source("    origin a outlives b\n    origin e outlives a\n")).Diagnostics);
    }

    // SPEC 15.3.6, 15.6.4, 23.1.2 (PLAN G2094; DECISIONS Q13, BU-241 as R7-M617 amends it): a is fixed to c and to d at invariant
    // inputs, so `d == c` fails, and `a outlives b` at `null` reads a, the failed equality's variable, at its fixed partners: at a pair
    // layer as at a plain one, the call reports x's outlives and the equality at their places and, at `null`, `c outlives b` and
    // `d outlives b`, which fail whatever the equality (independent, SPEC 23.1.2), since the premise walk keeps the pattern's Origins at a pair application
    // (WellFormedPremise's contract).
    [Theory]
    [InlineData(PairRaw, "null")]
    [InlineData(PairRaw, "if q > 0 => null else => null")]
    [InlineData("raw/(ref/(ref/i32 during a) during b)", "null")]
    public void APremiseOverAFailedEqualityRestsOnItAtAPairLayer(string input, string argument)
    {
        string Source(string clause) => OwnCell +
            $"func k<s/T>(z: uniq/i32 during a, e1: uniq/(ref/i32 during a), e2: uniq/(ref/i32 during a), t: s/T, w: {input}, y: ref/i32 during b) -> Cell during b\n" +
            "    s is ref or uniq\n    return U.mk(z@move)\n" +
            "func f(x: uniq/i32 during a, m1: uniq/(ref/i32 during c), m2: uniq/(ref/i32 during d), y: ref/i32 during b) -> Cell during b\n" + clause +
            $"    var q = 1\n    return k(x@move, m1@move, m2@move, q@uniq, {argument}, y)\n" + Main;
        var source = Source(string.Empty);
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        var unproven = nameof(DiagnosticCode.UnprovenOriginRelation_Kd);
        Assert.Equal([(unproven, "x@move"), (unproven, "m2@move"), (unproven, argument), (unproven, argument)], errors.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source("    origin c == d\n    origin c == a\n    origin a outlives b\n")).Diagnostics);
    }

    // SPEC 10.1 step 5, 15.6.4, 23.1.2 (PLAN G2106; DECISIONS Q13, BU-241 as R7-M617 amends it): v.a is fixed to c and to d at
    // invariant inputs, so `c == d` fails at m2, and P's clause `v.a outlives v.b` at q reads v.a, the failed equality's variable, at
    // its fixed partners, since a clause premise states its ends in the callee pattern's terms, as a layer's does (WellFormedPremise's
    // contract). v.a's value c bounds v.b, so v.b is `c and q.b` (15.3.6; PLAN G3104): the call reports the equality and, at q,
    // `d outlives (c and q.b)`, half of it again (a dependent record, Q13): with `c == d` stated alone the program is valid.
    [Fact]
    public void AClausePremiseOverAFailedEqualityRestsOnIt()
    {
        string Source(string clauses) =>
            "struct P {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n" +
            "    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
            "func k(q: P{v}, e1: uniq/(ref/i32 during v.a), e2: uniq/(ref/i32 during v.a), y: ref/i32 during v.b) -> i32\n    return 0\n" +
            "func f(q: P{w}, m1: uniq/(ref/i32 during c), m2: uniq/(ref/i32 during d), y: ref/i32 during w.b) -> i32\n" + clauses +
            "    return k(q@move, m1@move, m2@move, y)\n" + Main;
        var source = Source("    origin w.a outlives c\n    origin w.a outlives d\n");
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        var unproven = nameof(DiagnosticCode.UnprovenOriginRelation_Kd);
        Assert.Equal([(unproven, "q@move"), (unproven, "m2@move")], errors.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source("    origin c == d\n    origin w.a outlives c\n    origin c outlives w.b\n")).Diagnostics);
        Assert.Empty(DiagnosticCorpus.Check(Source("    origin c == d\n    origin w.a outlives c\n    origin w.a outlives d\n")).Diagnostics);

        // v.b fixed at w.b by an exclusive input, no meet: `c outlives w.b` and `d outlives w.b` fail whatever the equality (independent).
        string Fixed(string clauses) => Source(clauses).Replace("y: ref/i32 during v.b", "y: uniq/(ref/i32 during v.b)").Replace("y: ref/i32 during w.b", "y: uniq/(ref/i32 during w.b)").Replace(", y)\n", ", y@move)\n");
        source = Fixed("    origin w.a outlives c\n    origin w.a outlives d\n");
        Assert.Equal([(unproven, "q@move"), (unproven, "q@move"), (unproven, "m2@move")], DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Fixed("    origin c == d\n    origin w.a outlives c\n    origin c outlives w.b\n")).Diagnostics);
    }

    // SPEC 15.6.4 step 3 (PLAN G2094): at a recursive call V := `ref/i32 during c` (the caller's c) and the callee's c := the caller's d
    // (m's invariant fit), so w stores the caller's c below the callee's c: `c outlives d` at `null`, one record. The premise is stated in
    // the callee pattern's own terms (none inside V's solution) and checked in the use's, so the caller's c and the callee's c, one
    // object, never meet in one comparison: k states nothing, k states c and d outlive b, s := a local's uniq borrow, a method of
    // `P<s/T>` calling itself on self. Each program's `%` is the place of its twin's clause `c == d`, indented as `indent` (accepted).
    [Theory]
    [InlineData("func k<s/T, V>(t: s/T, " + CrossedInputs + "    s is ref or uniq\n%    if n > 0\n        return k(t@move, pc, null, y, md@move, m@move, pd, pc, n - 1)\n    return 0\n", "    ")]
    [InlineData(
        "func k<s/T, V>(t: s/T, " + CrossedInputs + "    s is ref or uniq\n    origin c outlives b\n    origin d outlives b\n%" +
        "    if n > 0\n        return k(t@move, pc, null, y, md@move, m@move, pd, pc, n - 1)\n    return 0\n",
        "    ")]
    [InlineData(
        "func k<s/T, V>(t: s/T, " + CrossedInputs + "    s is ref or uniq\n    origin c outlives b\n    origin d outlives b\n%" +
        "    if n > 0\n        var q = 1\n        return k(q@uniq, pc, null, y, md@move, m@move, pd, pc, n - 1)\n    return 0\n",
        "    ")]
    [InlineData(
        "struct P<s/T>\n    public var t: s/T\n    public init(t: s/T) => self.t = t@move\n    public func m<V>(self, " + CrossedInputs +
        "        s is ref or uniq\n        origin c outlives b\n        origin d outlives b\n%        if n > 0\n            return self.m(pc, null, y, md@move, m@move, pd, pc, n - 1)\n        return 0\n",
        "        ")]
    public void ARecursiveCallsPremiseIsStatedInTheCalleesPatternTerms(string program, string indent)
    {
        string Source(string clause) => program.Replace("%", clause) + Main;
        var source = Source(string.Empty);
        Assert.Equal([(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "null")], DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source(indent + "origin c == d\n")).Diagnostics);
    }

    // SPEC 15.3.7, 15.6.4 step 3 (PLAN G2094): w at `null` needs `a outlives b`, unproven (one record); g's result premise for
    // `s/(ref/i32 during a) during b` is the same relation, which g's definition proves from w's premise, so the call adds no second
    // record: g's definition is asked in its own pattern terms. s := a local's uniq borrow, the caller's pair r, and a recursive call that
    // swaps a and b. Each program's `%` is the place of its twin's clause (accepted).
    [Theory]
    [InlineData(ResultPair + "func f(zz: uniq/(ref/i32 during a), yy: uniq/(ref/i32 during b)) -> i32\n%    var q = 1\n    let o = g(q@uniq, zz@move, null, yy@move)\n    return 0\n", "    origin a outlives b\n")]
    [InlineData(
        ResultPair + "func f<r/X>(v: r/X, zz: uniq/(ref/i32 during a), yy: uniq/(ref/i32 during b)) -> i32\n    r is ref or uniq\n%    let o = g(v@move, zz@move, null, yy@move)\n    return 0\n",
        "    origin a outlives b\n")]
    [InlineData(
        "func g<s/T>(t: s/T, z: uniq/(ref/i32 during a), w: raw/(ref/(ref/i32 during a) during b), y: uniq/(ref/i32 during b), n: i32) -> Option<s/(ref/i32 during a) during b>\n" +
        "    s is ref or uniq\n%    if n > 0\n        let o = g(t@move, y@move, null, z@move, n - 1)\n    return .None\n",
        "    origin a == b\n")]
    public void AResultPremiseTheDefinitionProvesAddsNoRecordAtTheCall(string program, string clause)
    {
        string Source(string twin) => program.Replace("%", twin) + Main;
        var source = Source(string.Empty);
        Assert.Equal([(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "null")], DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source(clause)).Diagnostics);
    }

    // SPEC 8.1.2, 15.6.4 step 3 (PLAN G2094): the walk applies the call's binding first, then the structure, so a slot the binding leaves
    // (an owner binding of `s/V during e` is V, formed in turn) is its solution `ref/i32 during a`, walked below the layer: `a outlives b`
    // at w's argument, one record (in recursion `c outlives d`, the callee's c := the caller's d). s := owner by 7, by P<i32>'s declaring
    // occurrence, by a caller's PrimitiveInteger X; an array child; recursion; an owner, a ref or a caller's pair over the owner (dev asked
    // none of the nested ref forms). Each program's `%` is the place of its twin's clause (accepted).
    [Theory]
    [InlineData(OwnerSlot + OwnerSlotCaller + "    let z = 7\n    return k(z, pa, null, yb@move)\n", "    origin a outlives b\n", "null")]
    [InlineData(
        OwnerOrRefP + "    public func m<V>(self, u: V, w: raw/(ref/(s/V during e) during b), y: uniq/(ref/i32 during b)) -> i32\n        return 0\n" +
        OwnerSlotCaller + "    let p = P.init(7)\n    return p.m(pa, null, yb@move)\n",
        "    origin a outlives b\n",
        "null")]
    [InlineData(
        "func k<s/T, V>(t: s/T, u: V, w: [1 of raw/(ref/(s/V during e) during b)], y: uniq/(ref/i32 during b)) -> i32\n    s is owner or ref\n    return 0\n" +
        OwnerSlotCaller + "    let z = 7\n    return k(z, pa, [null], yb@move)\n",
        "    origin a outlives b\n",
        "[null]")]
    [InlineData(
        "func k<s/T, V>(t: s/T, u: V, w: raw/(ref/(s/V during e) during c), m: uniq/(ref/i32 during c), md: uniq/(ref/i32 during d), pc: ref/i32 during c, pd: ref/i32 during d, n: i32) -> i32\n" +
        "    s is owner or ref\n%    if n > 0\n        let z = 7\n        return k(z, pc, null, md@move, m@move, pd, pc, n - 1)\n    return 0\n",
        "    origin c == d\n",
        "null")]
    [InlineData(
        "func k<s/T, r/X, V>(t: s/T, x: r/X, u: V, w: raw/(ref/(s/(r/V during e2) during e) during b), y: uniq/(ref/i32 during b)) -> i32\n" +
        "    s is owner or ref\n    r is owner or ref\n    return 0\n" + OwnerSlotCaller + "    var q = 1\n    let z = 7\n    return k(z, z, pa, null, yb@move)\n",
        "    origin a outlives b\n",
        "null")]
    [InlineData(
        "func k<s/T, r/X, V>(t: s/T, x: r/X, u: V, w: raw/(s/(r/V during e) during b), y: uniq/(ref/i32 during b)) -> i32\n" +
        "    s is owner or ref\n    r is owner or ref\n    return 0\n" + OwnerSlotCaller + "    var q = 1\n    let z = 7\n    return k(q@ref, z, pa, null, yb@move)\n",
        "    origin a outlives b\n",
        "null")]
    [InlineData(
        OwnerOrRefP + "    public func m<r/X, V>(self, x: r/X, u: V, w: raw/(r/(s/V during e) during b), y: uniq/(ref/i32 during b)) -> i32\n        r is owner or ref\n        return 0\n" +
        OwnerSlotCaller + "    let p = P.init(7)\n    var q = 1\n    return p.m(q@ref, pa, null, yb@move)\n",
        "    origin a outlives b\n",
        "null")]
    [InlineData(
        "func k<s/T, r/X, V>(t: s/T, x: r/X, u: V, w: raw/(r/(s/V during e) during c), m: uniq/(ref/i32 during c), md: uniq/(ref/i32 during d), pc: ref/i32 during c, pd: ref/i32 during d, n: i32) -> i32\n" +
        "    s is owner or ref\n    r is owner or ref\n%    if n > 0\n        let z = 7\n        return k(z, pc, pc, null, md@move, m@move, pd, pc, n - 1)\n    return 0\n",
        "    origin c == d\n",
        "null")]
    [InlineData(
        "func k<s/T, r/X, V>(t: s/T, x: r/X, u: V, w: raw/(s/(r/V during e) during b), y: uniq/(ref/i32 during b)) -> i32\n" +
        "    s is owner or ref or uniq\n    r is owner or ref\n    return 0\n" +
        "func f<q/Y>(v: q/Y, pa: ref/i32 during a, yb: uniq/(ref/i32 during b)) -> i32\n    q is ref or uniq\n%    let z = 7\n    return k(v@move, z, pa, null, yb@move)\n",
        "    origin a outlives b\n",
        "null")]
    [InlineData(
        OwnerSlot + "func f<X>(x: X, pa: ref/i32 during a, yb: uniq/(ref/i32 during b)) -> i32\n    X is PrimitiveInteger\n%    return k(x@move, pa, null, yb@move)\n",
        "    origin a outlives b\n",
        "null")]
    public void ASlotTheCallsBindingLeavesIsItsSolutionBelowTheLayer(string program, string clause, string at)
    {
        string Source(string twin) => program.Replace("%", twin) + Main;
        var source = Source(string.Empty);
        Assert.Equal([(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), at)], DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source(clause)).Diagnostics);
    }

    // SPEC 8.1.2, 15.6.4 step 3, 15.3.6 (PLAN G2130): `s2/U during q` forms its own layer q over the binding's target, as `s2/U during q`
    // of another U does, and a pair target below a formed layer is a slot whose solution is walked, so the call proves `o outlives q'` at a
    // waiting or default position: q' = `e and o`. Its use at e is one record (`o outlives e`), none with `origin o outlives e` (`$`),
    // and `let u: ref/i32 during t = o` holds (on dev q' kept no o: the first rejected, the last accepted). The forms: Option, Array, a
    // nested Option, a default, an application to a pair target (concrete, and the caller's pair), a Container method, a constructor.
    [Theory]
    [InlineData(AnnBox + AnnG + AnnK + "    let t = g<ref/(Bx during o) during o>(p, .None)\n")]
    [InlineData(AnnBox + "func ga<s2/U>(x: ref/i32 during q, y: Array<s2/U during q>) -> ref/i32 during q\n    s2 is ref\n    return x\n" + AnnK + "    let t = ga<ref/(Bx during o) during o>(p, [])\n")]
    [InlineData(AnnBox + "func gn<s2/U>(x: ref/i32 during q, y: Option<Option<s2/U during q>>) -> ref/i32 during q\n    s2 is ref\n    return x\n" + AnnK + "    let t = gn<ref/(Bx during o) during o>(p, .None)\n")]
    [InlineData(AnnBox + "func gd<s2/U>(x: ref/i32 during q, y: Option<s2/U during q> = .None) -> ref/i32 during q\n    s2 is ref\n    return x\n" + AnnK + "    let t = gd<ref/(Bx during o) during o>(p)\n")]
    [InlineData(AnnBox + AnnG5 + AnnK + "    let t = g5<ref/i32 during e, Bx during o>(p, Bx.init(o), .None)\n")]
    [InlineData(AnnBox + AnnG5 + "func k<s/T>(e0: s/T, p: ref/i32 during e, o: ref/i32) -> i32\n    s is ref\n$    let t = g5<s/T, Bx during o>(p, Bx.init(o), .None)\n")]
    [InlineData(AnnBox + "struct H<s2/U>\n    s2 is ref\n    public init() => ()\n    public func run(self: ref/Self, x: ref/i32 during q, y: Option<s2/U during q>) -> ref/i32 during q => x\n" + AnnK + "    let h = H<ref/(Bx during o) during o>.init()\n    let t = h.run(p, .None)\n")]
    [InlineData(AnnBox + AnnGc + AnnK + "    let g = Gc<ref/(Bx during o) during o>.init(p, .None)\n    let t = g.x\n")]
    public void AnAnnotatedOriginalIsTheLayerItsCallsBindingForms(string program)
    {
        string Source(string clause, string tail) => program.Replace("$", clause) + tail + Main;
        const string use = "    let w: ref/i32 during e = t\n    return 0\n";
        var invalid = Source(string.Empty, use);
        Assert.Equal([(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "t")], DiagnosticCorpus.Check(invalid).Diagnostics.Select(x => (x.Code, Text(invalid, x.Span))));
        Assert.Empty(DiagnosticCorpus.Check(Source("    origin o outlives e\n", use)).Diagnostics);
        Assert.Empty(DiagnosticCorpus.Check(Source(string.Empty, "    let u: ref/i32 during t = o\n    return 0\n")).Diagnostics);
    }

    // SPEC 8.1.2, 8.15.2, 15.6.1 (PLAN G2130): the same layer in a Closure body under its enclosing binder's case (a record in s's ref case);
    // an annotated original at an Evidence position keeps its argument's Origin (no record); an owner binding forms no layer (no record).
    // gz2's call also puts a varying s at gz2's split-reading slot: the located limit of its own (PLAN G2158; counted, DECISIONS Q13).
    [Theory]
    [InlineData(
        "func gz2<s2/U>(x: ref/i32 during q, d: s2/U, y: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
        "func k<s/T>(p: ref/i32 during e, d: s/(ref/i32 during o), oo: ref/i32 during o) -> i32\n    s is owner or ref\n    let c = func [p, d] () -> ref/i32 during e => gz2(p, d, .None)\n    return 0\n",
        "UnprovenOriginRelation_Kd@gz2(p, d, .None)|Unsupported_Kd@gz2(p, d, .None)")]
    [InlineData(
        AnnBox + "func ge<s2/U>(x: ref/i32 during q, y: s2/U during q) -> ref/i32 during q\n    s2 is ref\n    return x\n" +
        "func k(p: ref/i32 during e, o: ref/i32, b: ref/(Bx during o) during e) -> ref/i32 during e\n    let t = ge<ref/(Bx during o) during o>(p, b)\n    return t\n",
        "")]
    [InlineData(
        AnnBox + "func go<s2/U>(x: ref/i32 during q, y: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return x\n" +
        "func k(p: ref/i32 during e, o: ref/i32) -> ref/i32 during e\n    let t = go<Bx during o>(p, .None)\n    return t\n",
        "")]
    public void AnAnnotatedOriginalIsJudgedInEveryCaseAndPosition(string program, string records)
    {
        var source = program + Main;
        Assert.Equal(records, string.Join("|", DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 15.6.4 step 3, 15.3.6, 10.5.3 (PLAN G2130): a call's result premise over a slot's solution (`o outlives q'` for
    // `Option<ref/U during q>`, a pair-free layer, an annotated original, a member's, a value call's, a recursive call's) bounds the call's
    // region as it obliges it: q' = `e and o`, so a call whose result nothing else uses holds, and a use of q' at e is the use's record (on
    // dev the solve read no binding: a record at the call; a value call obliged nothing). One candidate of an overload stays applicable.
    // It bounds q' only in its Condition's cases (SPEC 15.6.5, RS-6h c3): with V := `s/T`, take's result stores the pair's Origin below
    // c' only where s is a borrow, so where s is owner it bounds nothing (cause A's value-call form; with the Condition dropped, UOR at return).
    [Theory]
    [InlineData(AnnBox + "func rn<U>(x: ref/i32 during q) -> Option<ref/U during q>\n    return .None\n" + "func k(p: ref/i32 during e, o: ref/i32) -> i32\n    let t = rn<Bx during o>(p)\n    return 0\n", "")]
    [InlineData(AnnBox + AnnR + "func k(p: ref/i32 during e, o: ref/i32) -> i32\n    let t = r<ref/(Bx during o) during o>(p)\n    return 0\n", "")]
    [InlineData(AnnBox + AnnR2 + "func k(p: ref/i32 during e, o: ref/i32) -> ref/i32 during e\n    let t = r2<ref/(Bx during o) during o>(p)\n    let w = t.0\n    return w\n", "UnprovenOriginRelation_Kd@w")]
    [InlineData(AnnBox + "struct HM<U>\n    public init() => ()\n    public func r(self: ref/Self, x: ref/i32 during q) -> Option<ref/U during q> => .None\n" + "func k(p: ref/i32 during e, o: ref/i32) -> i32\n    let h = HM<Bx during o>.init()\n    let t = h.r(p)\n    return 0\n", "")]
    [InlineData(AnnBox + AnnR + "func k(p: ref/i32 during e, o: ref/i32) -> i32\n    let f = r<ref/(Bx during o) during o>\n    let t = f(p)\n    return 0\n", "")]
    [InlineData(AnnBox + AnnR2 + "func k(p: ref/i32 during e, o: ref/i32) -> ref/i32 during e\n    let f = r2<ref/(Bx during o) during o>\n    let t = f(p)\n    let w = t.0\n    return w\n", "UnprovenOriginRelation_Kd@w")]
    [InlineData(
        AnnBox + "func gr<s2/U>(out: uniq/(ref/i32 during q), x: ref/i32 during q) -> Option<s2/U during q>\n    s2 is ref\n    return .None\n" +
        "func k(slot: uniq/(ref/i32 during e), p: ref/i32 during e, o: ref/i32) -> i32\n    let f = gr<ref/(Bx during o) during o>\n    let t = f(slot, p)\n    return 0\n",
        "UnprovenOriginRelation_Kd@f(slot, p)")]
    [InlineData("func rq<T>(x: ref/i32 during q, d: ref/i32 during b, n: i32) -> Option<ref/T during q>\n    let t = rq<ref/i32 during b>(x, d, n)\n    return .None\n", "")]
    [InlineData(
        AnnBox + "func rs<s2/U>(x: ref/i32 during q, n: i32) -> Option<s2/U during q>\n    s2 is ref\n    return .None\n" +
        "func rs<s2/U>(x: ref/i32 during q, n: bool) -> Option<s2/U during q>\n    s2 is ref\n    return .None\n" +
        "func k(p: ref/i32 during e, o: ref/i32) -> i32\n    let t = rs<ref/(Bx during o) during o>(p, 1)\n    return 0\n",
        "")]
    [InlineData(
        "struct Cell<V>\n    public let v: V\n    public init(v: V) => self.v = v@move\n    public func get(self: ref/Self) -> ref/V during self\n        return $abort(\"no\")\n" +
        "func take<V>(c: ref/Cell<V>) -> ref/V during c\n    return $abort(\"no\")\n" +
        "func n<s/T>(c: ref/Cell<s/T>) -> ref/T during c\n    s is value or valueborrow\n    let f = take<s/T>\n    return f(c)@follow@ref\n",
        "")]
    public void ACallsResultPremiseBoundsItsRegionUnderItsBinding(string program, string records)
    {
        var source = program + Main;
        Assert.Equal(records, string.Join("|", DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 15.6.4 step 3: an Origin shared with an input's inner position bounds the call's solution, so the result over it is shortened
    // to the borrow and fails at its destination (PLAN G85: these programs read a dead local before): A5's one record at the call (R7-O1
    // H; its twin at the return statement, R6-check H5, R4-M108, H3b T50, went with Binding's record there).
    [Theory]
    [InlineData("func f(x: ref/i32 during a, y: ref/Box<ref/i32 during a> during c) -> ref/i32 during c\n    return x\n", "", "f(m@ref, q)")]
    [InlineData("func f(x: ref/i32 during a, y: ref/Box<ref/i32 during a> during c) -> ref/i32 during c\n    return x\n", "    let h = f\n", "h(m@ref, q)")]
    [InlineData("func f<s/T>(x: s/T during a, y: ref/Box<s/T during a> during c) -> ref/T during c\n    s is ref\n    return x@follow@ref\n", "", "f(m@ref, q)")]
    public void ASharedInputOriginBoundsTheResult(string callee, string prefix, string call)
    {
        var source = Box + callee + "func g(q: ref/Box<ref/i32 during s> during t) -> ref/i32 during t\n    let m: i32 = 5\n" + prefix + "    return " + call + "\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        const string Label = "requires the borrow m@ref outlives t, which is false";
        Assert.Equal(
            [(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), call, Label)],
            errors.Select(x => (x.Code, Text(source, x.Span), x.Label)));
        Assert.All(errors, static x => Assert.Equal("fit", x.Reason![3].Value));
    }

    // The valid twins: a shared Origin that every input supplies, an owner instance whose pair slot does not exist, a generic caller
    // whose own input premise proves the shortened result, and a conformance whose requirement shares the Origin too.
    [Theory]
    [InlineData("func f(x: ref/i32 during a, y: ref/Box<ref/i32 during a> during c) -> ref/i32 during c\n    return x\nfunc g() -> i32\n    let n: i32 = 3\n    let b = Box.init(n@ref)\n    return f(n@ref, b@ref)@follow\n")]
    [InlineData("func f<s/T>(x: s/T during a, y: ref/Box<s/T during a> during c, z: ref/i32 during a) -> i32\n    s is owner or ref\n    return 1\nfunc g(q: ref/Box<i32>) -> i32\n    let m: i32 = 5\n    let k: i32 = 6\n    return f(k, q, m@ref)\n")]
    [InlineData("func f<E>(x: ref/E during a, y: ref/Box<ref/E during a> during c) -> ref/E during c\n    return x\nfunc g<E>(q: ref/Box<ref/E during s> during t, v: ref/E during s) -> ref/E during t\n    return f(v, q)\n")]
    [InlineData("contract Picker\n    func pick(self: ref/Self, x: ref/i32 during p, y: ref/Box<ref/i32 during p> during r) -> ref/i32 during r\nstruct Chooser\n    Self is Picker\n    public init() => ()\n    public func pick(self: ref/Self, x: ref/i32 during a, y: ref/Box<ref/i32 during a> during c) -> ref/i32 during c => x\n")]
    public void AWellFormedInstanceIsAccepted(string body)
    {
        var check = DiagnosticCorpus.Check(Box + body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 15.3.7: a whole-contract comparison proves the implementation's instantiated inputs well formed wherever its solve replaced a
    // required Origin, here one the required contract keeps apart from the shared one: a Function Item argument, a conversion and a
    // conformance witness.
    [Theory]
    [InlineData("func apply(h: (ref/i32, ref/Box<ref/i32 during s> during t) -> ref/i32 during t, y: ref/Box<ref/i32 during s> during t) -> ref/i32 during t\n    let m: i32 = 5\n    return h(m@ref, y)\nfunc g(q: ref/Box<ref/i32 during s> during t) -> ref/i32 during t => apply(f, q)\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData("func g(q: ref/Box<ref/i32 during s> during t) -> ref/i32 during t\n    let h: (ref/i32, ref/Box<ref/i32 during s> during t) -> ref/i32 during t = f\n    let m: i32 = 5\n    return h(m@ref, q)\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData("contract Picker\n    func pick(self: ref/Self, x: ref/i32 during p, y: ref/Box<ref/i32 during q> during r) -> ref/i32 during r\nstruct Chooser\n    Self is Picker\n    public init() => ()\n    public func pick(self: ref/Self, x: ref/i32 during a, y: ref/Box<ref/i32 during a> during c) -> ref/i32 during c => x\n", nameof(DiagnosticCode.IncompatibleContractImplementation_Kd))]
    public void AComparisonProvesTheImplementationsInputs(string body, string code)
    {
        var source = Box + "func f(x: ref/i32 during a, y: ref/Box<ref/i32 during a> during c) -> ref/i32 during c\n    return x\n" + body + Main;
        Assert.Equal([code], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
    }

    // SPEC 15.3.7, 15.6.1 ("none proves itself"; PLAN G2224): an anonymous function's inputs are premises of its body alone, so the conversion
    // made at its literal proves them from outside: at a let, a call argument (alone, in a literal argument, as a join's result and of a value
    // call, whose required input is the function's own where the call's other arguments fix its Origins) and a nested comparison, and where a
    // region of the body is an end (region: the row bounds it, and the return needs `a outlives b`; local: no chain through a local's region
    // proves it, 15.6.1). Inside the body they hold: for a conversion there (body), a Callable proof (proof, whose use is the enclosing
    // literal) and a named function converted in its own body (named). Labels from SPEC before the runs:
    // `artifacts/units/root-relations/rr1c1/labels.md`. Fail first: every `-i` row but proof-i was accepted.
    public static TheoryData<string, string, string> LiteralConversions => new()
    {
        { "let-i", "func k(z: ref/i32 during a, b: ref/i32) -> ref/i32 during b\n" + LiteralLet + "    return f(.None, z)\n", "UnprovenOriginContract_Kd: " + LiteralLet.Trim() },
        { "let-v", "func k(z: ref/i32 during a, b: ref/i32) -> ref/i32 during b\n    origin a outlives b\n" + LiteralLet + "    return f(.None, z)\n", string.Empty },
        { "argument-i", "func pass(f: (Option<ref/(ref/i32 during static) during d>) -> i32, y: ref/i32 during d) -> i32 => 0\nfunc k(z: ref/i32 during a, b: ref/i32) -> i32\n    return pass(" + Literal + ", b)\n", "UnprovenOriginContract_Kd: return pass(" + Literal + ", b)" },
        { "argument-v", LiteralAt("f: @", "run(" + Literal + ", a, b)", "u"), string.Empty },
        { "tuple-i", LiteralAt("f: (@, i32)", "run((" + Literal + ", 1), a, b)", "static"), "UnprovenOriginContract_Kd: return run((" + Literal + ", 1), a, b)" },
        { "tuple-v", LiteralAt("f: (@, i32)", "run((" + Literal + ", 1), a, b)", "u"), string.Empty },
        { "join-v", LiteralAt("f: @", "run(if a@follow == 1 => " + Literal + " else => " + Literal + ", a, b)", "u"), string.Empty },
        { "value-call-i", LiteralAt("f: @", "h(" + Literal + ", a, b)", "static"), "UnprovenOriginContract_Kd: return h(" + Literal + ", a, b)" },
        { "value-call-v", LiteralAt("f: @", "h(" + Literal + ", a, b)", "u"), string.Empty },
        { "local-i", "func k(a: ref/i32, b: ref/i32) -> i32\n    let f: (Option<ref/ref/i32>) -> i32 = " + Literal + "\n    return 0\n", "UnprovenOriginContract_Kd: let f: (Option<ref/ref/i32>) -> i32 = " + Literal },
        { "nested-i", "func k(a: ref/i32, b: ref/i32) -> i32\n" + LiteralNested + "    return 0\n", "UnprovenOriginContract_Kd: " + LiteralNested.Trim() },
        { "nested-v", "func k(a: ref/i32, b: ref/i32) -> i32\n    let f: ((ref/(ref/i32 during a) during b) -> i32) -> i32 = func [] (h: (ref/(ref/i32 during a) during b) -> i32) -> i32 => 0\n    return 0\n", string.Empty },
        { "body-i", "func k(a: ref/i32, b: ref/i32) -> i32\n    let h = func [] (n: i32) -> i32\n        let f: (Option<ref/(ref/i32 during static) during b>) -> i32 = " + Literal + "\n        return 0\n    return 0\n", "UnprovenOriginContract_Kd: let f: (Option<ref/(ref/i32 during static) during b>) -> i32 = " + Literal },
        { "body-v", "func k(a: ref/i32, b: ref/i32) -> i32\n    let h = func [] (w: Option<ref/(ref/i32 during a) during b>) -> i32\n        let f: (Option<ref/(ref/i32 during static) during b>) -> i32 = " + Literal + "\n        return 0\n    return 0\n", string.Empty },
        { "proof-i", LiteralProof(string.Empty), "UnprovenConstraint_Kd: return need(" + Literal + ", g@move)" },
        { "proof-v", LiteralProof("w: Option<ref/(ref/i32 during a) during b>, "), string.Empty },
        { "named-v", "func g(p: Option<ref/(ref/i32 during a) during b>, q: ref/i32 during a, z: ref/i32 during b) -> i32\n    let f: (Option<ref/(ref/i32 during static) during b>, ref/i32 during a, ref/i32 during b) -> i32 = g\n    return 0\n", string.Empty },
        { "region-i", LiteralRegion(string.Empty), "UnprovenOriginRelation_Kd: return t.y" },
        { "region-v", LiteralRegion("    origin a outlives b\n"), string.Empty },
    };

    [Theory]
    [MemberData(nameof(LiteralConversions))]
    public void ALiteralsConversionReadsNoPremiseOfItsOwn(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.3.5, 15.3.7, 15.6.4 step 3 (PLAN G2228): at a contravariant position the fit makes the instantiated layer's Origin outlive the
    // argument's, so what the argument stores below its layer proves nothing of the instantiated one: a call, a conversion and a
    // conformance state the relation, and the argument's is evidence where the layer keeps its Origin (same). A slot's solution is
    // read below a part that writes no Origin itself (slot), and the argument that has it states it (slot-own). Labels as above. Fail
    // first: every `-i` row was accepted.
    public static TheoryData<string, string, string> ContravariantArguments => new()
    {
        { "call-i", Contravariant + "func outer(h: C<ref/(ref/i32 during b) during o>, w: ref/i32 during b, y: uniq/(ref/i32 during e))\n    origin e outlives o\n    put(h@move, w, y)\n", "UnprovenOriginRelation_Kd: put(h@move, w, y)" },
        { "call-v", Contravariant + "func outer(h: C<ref/(ref/i32 during b) during o>, w: ref/i32 during b, y: uniq/(ref/i32 during e))\n    origin e outlives o\n    origin b outlives e\n    put(h@move, w, y)\n", string.Empty },
        { "same-v", Contravariant + "func outer(h: C<ref/(ref/i32 during b) during o>, w: ref/i32 during b, y: uniq/(ref/i32 during o))\n    put(h@move, w, y)\n", string.Empty },
        { "conversion-i", Contravariant + ContravariantLet(string.Empty), "UnprovenOriginContract_Kd: let f: (C<ref/(ref/i32 during b) during o>, ref/i32 during b, uniq/(ref/i32 during e)) -> () = put" },
        { "conversion-v", Contravariant + ContravariantLet("    origin b outlives e\n"), string.Empty },
        { "conformance-i", ContravariantConformance(string.Empty), "IncompatibleContractImplementation_Kd: Self is Put" },
        { "conformance-v", ContravariantConformance("        origin b outlives e\n"), string.Empty },
        { "slot-i", Contravariant + ContravariantSlot(string.Empty), "UnprovenOriginRelation_Kd: let w = pick(func [] (p: ref/(ref/i32 during b) during e) -> i32 => 0, s)" },
        { "slot-v", Contravariant + ContravariantSlot("    origin b outlives e\n"), string.Empty },
        { "slot-own-v", Contravariant + "func both<T>(x: C<T>, y: C<T>) -> Option<T> => .None\nfunc outer(s: C<ref/(ref/i32 during b) during o>, t: C<ref/(ref/i32 during b) during e>)\n    origin e outlives o\n    let w = both(s@move, t@move)\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(ContravariantArguments))]
    public void AContravariantArgumentProvesNothingOfItsInstantiatedLayer(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.6.4 steps 2 and 3, 15.3.6, 15.3.7 (PLAN G2224): an anonymous function written as an argument waits for its call, which solves
    // the Origins that its position names with the bounds of every waiting part (run's u and v, a region of the call beside a and b): what
    // its conversion owes on that region proves its later conditions (result, both; a outlives the meet, which outlives e), a relation
    // that the region itself does not satisfy stays the call's (region-i, finite-i), and one that no premise gives the conversion's
    // (bound-i). At one layer the conversion needs no more (layer). Labels from SPEC before the runs:
    // `artifacts/units/root-relations/rr1c1/labels.md`, blocks 24 to 27. Fail first: result-v was rejected.
    // many-v (SPEC 15.3.6: `c outlives a` proves `c outlives (a and b)`) asks result-v's question after eight more inputs, each a
    // Function Type of its own. Each takes two premise environments, its comparison's and its requirement's alone, so together the sixteen
    // that a session holds (Binding's OriginPremiseSession.Kept): the comparison's own is formed again, by the request for the meet's
    // operand, and still reads what the conversion owes. Fail first: 54f71d873a rejected it. A larger Kept needs more inputs.
    public static TheoryData<string, string, string> LiteralArguments => new()
    {
        { "result-v", "func run(g: (Option<ref/(ref/i32 during u) during v>) -> Option<ref/(ref/i32 during u) during v>, x: ref/i32 during u, y: ref/i32 during v) -> i32 => 0\nfunc k(a: ref/i32, b: ref/i32) -> i32 => run(func [] (w: Option<ref/(ref/i32 during a) during b>) => w, a, b)\n", string.Empty },
        { "many-v", ResultAfterSignatures(8), string.Empty },
        { "both-v", LiteralArgument("    origin b outlives e\n    origin d outlives e\n", ".Some(d)"), string.Empty },
        { "region-i", LiteralArgument("    origin b outlives e\n", ".Some(d)"), "UnprovenOriginRelation_Kd: " + LiteralCall(".Some(d)") },
        { "bound-i", LiteralArgument("    origin d outlives e\n", ".Some(d)"), "UnprovenOriginContract_Kd: " + LiteralCall(".Some(d)") },
        { "finite-i", LiteralArgument("    origin b outlives e\n    let z: i32 = 1\n", ".Some(z@ref)"), "UnsatisfiedOriginRelation_Kd: " + LiteralCall(".Some(z@ref)") },
        { "layer-v", "func run(g: (ref/i32 during u) -> i32, x: ref/i32 during u, o: Option<ref/i32 during u>) -> i32 => 0\nfunc k(a: ref/i32, c: ref/i32, d: ref/i32) -> i32\n    origin a outlives c\n    origin d outlives c\n    return run(func [] (w: ref/i32 during c) -> i32 => 0, a, .Some(d))\n", string.Empty },
    };

    [Theory]
    [MemberData(nameof(LiteralArguments))]
    public void ALiteralArgumentsConversionReadsWhatItOwesOnTheCallsRegion(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.6.4 step 3, 7.2.3, 10.1.1 (DECISIONS BU-51): a slot that a default fills is an input too, so its instantiated Type's
    // well-formedness bounds the call's solution and is judged at the call, every position. A Finite end at a fixed one is Unsatisfied, two
    // fixed ends Unproven, a result the premise shortens fails its own fit at its destination, and local ends are a Loan conflict where
    // the borrowed local is destroyed. Each was accepted before (PLAN G277 (1)). z2's `a`, which only the default and the result name,
    // is solved by the default's premise (DECISIONS BU-99, superseding BU-51's region for it), so its record is the result's fit, as
    // z5's, A5's one record at the call (R7-O1 H; the return statement's re-record, a dependent twin, PLAN G430, R4-M108, went with
    // Binding's record).
    [Theory]
    [InlineData(Put2 + "func bad(p: uniq/(ref/i32 during q)) -> i32\n    let short = 2\n    let sr = short@ref\n    put2(p, sr)\n    return 0\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "put2(p, sr)", "wellFormed")]
    [InlineData(Put2 + "func bad(p: uniq/(ref/i32 during q), sr: ref/i32 during r) -> i32\n    put2(p, sr)\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "put2(p, sr)", "wellFormed")]
    [InlineData(GenericPut + "func bad(p: uniq/(ref/i32 during q)) -> i32\n    let short = 2\n    g(p, short@ref)\n    return 0\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "g(p, short@ref)", "wellFormed")]
    [InlineData(MethodPut + "func bad(p: uniq/(ref/i32 during q)) -> i32\n    let s = S.init()\n    let short = 2\n    s.put(p, short@ref)\n    return 0\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "s.put(p, short@ref)", "wellFormed")]
    [InlineData(ConstructorPut + "func bad(p: uniq/(ref/i32 during q)) -> i32\n    let short = 2\n    let h = H.init(p, short@ref)\n    return 0\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "H.init(p, short@ref)", "wellFormed")]
    [InlineData(ResultOnly + "func bad(p: ref/i32) -> ref/i32 during p\n    let short = 2\n    return z2(short@ref)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "z2(short@ref)", "fit")]
    [InlineData(SharedInput + "func bad(p: ref/i32 during q) -> ref/i32 during q\n    let short = 2\n    return z5(p, short@ref)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "z5(p, short@ref)", "fit")]
    [InlineData(Put2 + "func outer() -> i32\n    let long = 1\n    var keep = long@ref\n    if true\n        let short = 2\n        put2(keep@uniq, short@ref)\n    return keep@follow\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "let short = 2", null)]
    public void ADefaultedInputsWellFormednessIsJudgedAtTheCall(string body, string code, string text, string? source)
    {
        // Since H5 A5 records the Loan conflict at the destroyed local's declaration (H3b T44).
        var program = body + Main;
        var errors = DiagnosticCorpus.Check(program).Diagnostics;
        Assert.Equal([(code, text)], errors.Select(x => (x.Code, Text(program, x.Span))));
        if (source is not null)
        {
            Assert.All(errors, x => Assert.Equal(source, x.Reason![3].Value));
        }
    }

    // The valid twins: inputs that make every default's Type well formed (an equal Origin, a clause, a longer local), an Origin that only
    // defaults, or only a default and the result, name (a region of the call; r2ok and r2d were a false UnprovenConstraint_Kd before), a
    // result the premise shortens read inside the body, a default copying an input's referent, and an omitted base clause's base call.
    [Theory]
    [InlineData(Put2 + "func ok(p: uniq/(ref/i32 during q), sr: ref/i32 during q) -> i32\n    put2(p, sr)\n    return 0\n")]
    [InlineData(Put2 + "func ok(p: uniq/(ref/i32 during q), sr: ref/i32 during r) -> i32\n    origin r outlives q\n    put2(p, sr)\n    return 0\n")]
    [InlineData(Put2 + "func outer() -> i32\n    let long = 1\n    let other = 3\n    var keep = long@ref\n    if true\n        put2(keep@uniq, other@ref)\n    return keep@follow\n")]
    [InlineData(GenericPut + "func ok(p: uniq/(ref/i32 during q), r: ref/i32 during q) -> i32\n    g(p, r)\n    return 0\n")]
    [InlineData(MethodPut + "func outer() -> i32\n    let s = S.init()\n    let long = 1\n    let other = 3\n    var keep = long@ref\n    if true\n        s.put(keep@uniq, other@ref)\n    return keep@follow\n")]
    [InlineData(ConstructorPut + "func outer() -> i32\n    let long = 1\n    let other = 3\n    var keep = long@ref\n    if true\n        let h = H.init(keep@uniq, other@ref)\n    return keep@follow\n")]
    [InlineData(ResultOnly + "func ok(p: ref/i32) -> ref/i32 during p\n    return z2(p)\n")]
    [InlineData(ResultOnly + "func free() -> i32\n    let x = 1\n    let r = z2(x@ref)\n    return r@follow\n")]
    [InlineData(ResultOnly + "func free() -> i32\n    let x = 1\n    let n = z2(x@ref)@follow\n    return n\n")]
    [InlineData("func z0(" + Defaulted + ") => ()\nfunc free() -> i32\n    z0()\n    return 0\n")]
    [InlineData(SharedInput + "func ok(p: ref/i32 during q) -> i32\n    let short = 2\n    let r = z5(p, short@ref)\n    return r@follow\n")]
    [InlineData(Copying + "func outer() -> i32\n    var x = 1\n    let y = 2\n    var keep = y@ref\n    let inner = x@ref\n    put3(keep@uniq, inner@ref)\n    let n = keep@follow\n    x = 5\n    return n\n")]
    [InlineData("public open struct B\n    public init(" + Defaulted + ") => ()\npublic struct D : B\n    public init(x: i32) => ()\nfunc use() -> i32\n    let d = D.init(1)\n    return 0\n")]
    public void AWellFormedDefaultIsAccepted(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 3.8, 10.8, 15.3.6, 15.6.4 steps 1 and 3 (PLAN G410): a Never argument fits its parameter and supplies no Origin, so the input
    // Origin its parameter elides, which the result names, has no candidate and is a region of the call, as a named Origin is: valid
    // after `$abort`, a transfer and a value call (UnprovenConstraint_Kd at the named calls, Unsupported_Kd at the value call before),
    // and so are the twins with a real argument. So are an omitted Never default (SPEC 7.2.3: no evidence), an aggregate input
    // (`s.source`), a Contract requirement, a Closure, and value calls through a Function Type, a Callable bound and an erased value,
    // whose binder's per-call inputs are its call's regions too (Unsupported_Kd before). The invalid twin, whose real argument still
    // bounds the result, is TheResultRelationIsJudgedAtItsDestination's pick2 row.
    [Theory]
    [InlineData("func g(x: ref/i32 = $abort(\"d\")) -> ref/i32 during x => x\nfunc f() -> i32\n    let r = g()\n    return r@follow\n")]
    [InlineData("func fs(s: Slice<i32>) -> Slice<i32> during s.source => s\nfunc f() -> i32\n    let r = fs($abort(\"x\"))\n    return 0\n")]
    [InlineData("contract Getter\n    func get(self: ref/Self, x: ref/i32) -> ref/i32 during x\nfunc use<T>(t: ref/T) -> i32\n    T is Getter\n    let r = t.get($abort(\"x\"))\n    return 0\n")]
    [InlineData("func f() -> i32\n    let c = func [] (x: ref/i32) -> ref/i32 during x => x\n    let r = c($abort(\"x\"))\n    return 0\n")]
    [InlineData("func h(g: (ref/i32) -> ref/i32) -> i32\n    let r = g($abort(\"x\"))\n    return 0\n")]
    [InlineData("func h(g: (ref/i32) -> ref/i32) -> i32\n    let v: i32 = 1\n    let r = g(v)\n    return r@follow\n")]
    [InlineData("func app<F>(f: ref/F) -> i32\n    F is Callable<(ref/i32) -> ref/i32>\n    let r = f($abort(\"x\"))\n    return 0\n")]
    [InlineData("func app<F>(f: ref/F) -> i32\n    F is Callable<(ref/i32) -> ref/i32>\n    let v: i32 = 1\n    let r = f(v)\n    return r@follow\n")]
    [InlineData(Identity + "func f() -> i32\n    let g: (ref/i32) -> ref/i32 = id\n    let r = g($abort(\"x\"))\n    return 0\n")]
    [InlineData(Identity + "func f() -> i32\n    let r = id($abort(\"x\"))\n    return 0\n")]
    [InlineData(Identity + "func f() -> i32\n    let r = id(do => return 7)\n    return 0\n")]
    [InlineData("func pick(a: ref/i32, b: ref/i32) -> ref/i32 during a => a\nfunc f() -> i32\n    let v: i32 = 1\n    let r = pick($abort(\"x\"), v)\n    return 0\n")]
    [InlineData(Identity + "func f() -> i32\n    let r = id($abort(\"x\"))\n    return r@follow\n")]
    [InlineData(Identity + "func f() -> i32\n    let g = id\n    let r = g($abort(\"x\"))\n    return 0\n")]
    [InlineData(Identity + "func f() -> i32\n    let v: i32 = 1\n    let r = id(v)\n    return r@follow\n")]
    [InlineData(Identity + "func f() -> i32\n    let v: i32 = 1\n    let g = id\n    let r = g(v)\n    return r@follow\n")]
    public void ANeverArgumentLeavesItsInputOriginARegionOfTheCall(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 8.15.1, 8.15.3, 15.3.4, 15.3.6, 7.7.4 (PLAN G458): in a callable's own body its Origins are the caller's, and a call, an erasure,
    // a value call or a Property read of it instantiates them as from any other body, though each image is then one of its own atoms:
    // valid as from another function (UnprovenConstraint_Kd at the call before G410, InternalInvariant_Kd at the erasure, TypeMismatch_Kd
    // at the generic erasure, Unsupported_Kd at the value call and the getter's read before). The invalid twins, and a Case construction
    // in its enum's own method, are TheResultRelationIsJudgedAtItsDestination's rows. A Type
    // argument naming the callee's own Origin or input is mapped once, with the callee's Origins and inputs, and normalized after them (PLAN
    // G457: two or three UnprovenOriginRelation_Kd before).
    [Theory]
    [InlineData(OwnBodyCall + "    let p: (i32, ref/i32 during j) = f<i32>(1, z, z)\n    return (t@move, y)\n")]
    [InlineData(OwnBodyValue + "    let e: (ref/i32 during j, ref/i32 during j) -> ref/i32 during j = h\n    return y\n")]
    [InlineData(OwnBodyCall + "    let e: (i32, ref/i32 during j, ref/i32 during j) -> (i32, ref/i32 during j) = f<i32>\n    return (t@move, y)\n")]
    [InlineData(OwnBodyValue + "    let g = h\n    let p: ref/i32 during j = g(z, z)\n    return y\n")]
    [InlineData(OwnBodyGetter + "            let v: ref/i32 during self = self.view\n            return self.n@ref\n")]
    [InlineData(OwnBodyCall + "    let p: (ref/i32 during k, ref/i32 during j) = f<ref/i32 during k>(y, z, z)\n    return (t@move, y)\n")]
    [InlineData(OwnBodyCall + "    let p: (ref/i32 during k, ref/i32 during j) = f(y, z, z)\n    return (t@move, y)\n")]
    [InlineData(OwnBodyMethod + "        let p: (ref/i32 during k, ref/i32 during j) = self.m<ref/i32 during k>(y, z, z)\n        return (u@move, y)\n")]
    [InlineData(OwnBodyConstructor + "        let b: Box<ref/i32 during k> = Box<ref/i32 during k>.init(y, z, z)\n")]
    [InlineData(OwnBodyInput + "    let p: (ref/i32 during y, ref/i32 during j) = h<ref/i32 during y>(y, z, z)\n    return (t@move, z)\n")]
    [InlineData(OwnBodyProjection + "    let p: (ref/i32 during k, ref/i32 during j) = f<Cursor during k>(c@move, y, z, z)\n    return (i@move, y)\n")]
    public void ACallableUsedInItsOwnBodyIsJudgedAsFromAnotherBody(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 7.2.3 (PLAN G410): a default is checked at its declaration and is no evidence, so an omitted one leaves its input a region of
    // the call, and the call has no failure of its own: the declaration's record stands alone (dev added a spurious
    // UnprovenConstraint_Kd at `g(v)`; nothing independent is lost).
    [Fact]
    public void AnOmittedDefaultFailsOnlyAtItsDeclaration()
    {
        var source = "func g(a: ref/i32, x: ref/i32 = a) -> ref/i32 during x => x\nfunc f() -> i32\n    let v: i32 = 1\n    let r = g(v)\n    return r@follow\n" + Main;
        Assert.Equal([(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "a")], DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmRelationFreeOverloadSelectionAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("func pick(x: ref/i32, y: i32) -> i32 => 1\nfunc pick(x: ref/i32, y: i64) -> i32 => 2\nfunc view(a: ref/i32, b: ref/i32) -> ref/i32 during a => a\nlet v: i32 = 3\nlet w: i32 = 4\nrequire pick(v@ref, 1@i32) + pick(w@ref, 2@i64) + view(v@ref, w@ref)@follow == 6 else => $abort(\"warm\")");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // PLAN G647 (SPEC 15.6.1, 15.6.4): an Origin relation is judged at every nested position of the related Types, past the 32 and 64
    // components the relation walks once counted. x and y differ in their innermost Origin (c, d) alone: x returned as its own Type is
    // accepted, and as y's Type needs c: d, unproven, at the returned expression: directly, through a call's result, through a generic
    // identity and through an annotated local. The identity's valid form holds x by value, which the storage height limit (64, DECISIONS
    // BU-12) refuses past 64 layers, so only its invalid twin is read there; the call's valid twin is read at 33 alone (15 seconds at 67:
    // the Origin proof's work, PLAN G647's design section 7).
    [Theory]
    [InlineData("deep", 33, true)]
    [InlineData("deep", 67, true)]
    [InlineData("call", 33, true)]
    [InlineData("call", 67, false)]
    [InlineData("let", 33, true)]
    [InlineData("let", 67, true)]
    [InlineData("id", 33, true)]
    [InlineData("id", 64, true)]
    [InlineData("id", 67, false)]
    public void ARelationIsJudgedAtEveryNestedLayer(string form, int layers, bool valid)
    {
        var (c, d) = (TypeDagScalingTest.RefLayers(layers, "i32", "c"), TypeDagScalingTest.RefLayers(layers, "i32", "d"));
        foreach (var result in valid ? new[] { c, d } : [d])
        {
            var (declarations, body, at) = form switch
            {
                "deep" => (string.Empty, "    return x\n", "x"),
                "call" => ($"func first(x: {c}, y: {d}) -> {c}\n    return x\n", "    return first(x, y)\n", "first(x, y)"),
                "id" => ("func id<T>(v: T) -> T\n    return v@move\n", "    return id(x)\n", "id(x)"),
                _ => (string.Empty, $"    let v: {result} = x\n    return v\n", "x"), // At the initializer (H11b D5, R7-O1 H).
            };
            var source = declarations + $"func f(x: {c}, y: {d}) -> {result}\n" + body + Main;
            var records = DiagnosticCorpus.Check(source).Diagnostics;
            if (ReferenceEquals(result, c))
            {
                Assert.Empty(records.Select(static x => x.Code));
            }
            else
            {
                var record = Assert.Single(records);
                Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), at), (record.Code, Text(source, record.Span)));
            }
        }
    }

    // J2 (SPEC 10.5.1, 10.8, 15.3.6, 15.2.2; the owner's O-358 (a) and O-362 (a); PLAN G936): a callee variable that covariant evidence
    // binds and a waiting argument also names, a Type argument's Origin at a covariant position or a written Origin parameter, is a region
    // of the call that both bound, T = ref/i32 during (R_a and R_b): over two `var` captures in a Closure (rc3v; rc5v in an array literal,
    // tp1 in a Tuple literal), the arguments swapped (j2b), two evidence (e2v, e2m) or two waiting arguments (w2v), the result kept (k1v)
    // or nested as evidence (k2v), two unrelated inputs (j2p), with a second overload (ov1), a written Origin parameter (o2v, o4v), and
    // the body chain and Loans that the old relation hid (k4v, l1v: Unsupported_Kd before). A Function Type T keeps its contravariant
    // Origin (fn1v: the contravariant row's candidate p, F's ruling 3), and a slot a Constraint reads keeps the evidence's binding (rv17
    // `T is Owned`, rv28 `F is Callable<() -> T>`, rv34; O-368 (a)). Rejected (UnprovenOriginRelation_Kd at the waiting part) on dev
    // 45c9fab40 and G913 7b652b1f3, but fn1v, rv17, rv28 and rv34. Inside a Function Type a position names a variable by the direction
    // of the bound it gives (PLAN G942; SPEC 15.3.6, 10.8; a typed Function value fits by subtyping, 3.8, 10.7): a waiting typed Function
    // value's covariant result bounds k too, k = (p and q) (rv25, its Type-slot form rv26, an annotated local rv08: UnprovenOriginContract_Kd
    // at h@move before G942), and h9h (hole9_ok with `d` and `e` also named inside `h`'s Function Type, MirOriginsTest's limit row before
    // G942) opens them as hole9_ok does. An erased Function Item whose own per-call Origin solves to k gives k no bound
    // (tw-call-fn-nobound: `id`), so the waiting `.Some(p)` alone bounds it: k = p.
    [Theory]
    // rc3v
    [InlineData("func same3<T>(x: Option<ref/T during c>, y: ref/T during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        same3(.Some(a@ref), b@ref)\n    f()\n    return 0\n")]
    // rc5v
    [InlineData("func same5<T>(x: [2 of Option<ref/T during c>], y: ref/T during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        same5([.Some(a@ref), .None], b@ref)\n    f()\n    return 0\n")]
    // tp1
    [InlineData("func tup<T>(x: (Option<ref/T during c>, i32), y: ref/T during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        tup((.Some(a@ref), 1), b@ref)\n    f()\n    return 0\n")]
    // j2b
    [InlineData("func same3s<T>(y: ref/T during c, x: Option<ref/T during c>) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        same3s(b@ref, .Some(a@ref))\n    f()\n    return 0\n")]
    // e2v
    [InlineData("func same3e<T>(x: Option<ref/T during c>, y: ref/T during c, z: ref/T during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var d = p\n    let f = func [a, b, d] () -> ()\n        same3e(.Some(a@ref), b@ref, d@ref)\n    f()\n    return 0\n")]
    // e2m
    [InlineData("func same3m<T>(y: ref/T during c, x: Option<ref/T during c>, z: ref/T during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var d = p\n    let f = func [a, b, d] () -> ()\n        same3m(b@ref, .Some(a@ref), d@ref)\n    f()\n    return 0\n")]
    // w2v
    [InlineData("func same3t<T>(x: Option<ref/T during c>, y: ref/T during c, z: Option<ref/T during c>) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var d = p\n    let f = func [a, b, d] () -> ()\n        same3t(.Some(a@ref), b@ref, .Some(d@ref))\n    f()\n    return 0\n")]
    // k1v
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        let r = keep(.Some(a@ref), b@ref)\n    f()\n    return 0\n")]
    // k2v
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc id<V>(v: V) -> V => v@move\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        let r = id(keep(.Some(a@ref), b@ref))\n    f()\n    return 0\n")]
    // j2p
    [InlineData("func same3<T>(x: Option<ref/T during c>, y: ref/T during c) => ()\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let a = p\n    let b = q\n    same3(.Some(a@ref), b@ref)\n    return 0\n")]
    // ov1
    [InlineData("func pick<T>(x: Option<ref/T during c>, y: ref/T during c) -> i32 => 1\nfunc pick<T>(x: Option<ref/T during c>, y: ref/T during c, z: i32) -> i32 => 2\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        let n = pick(.Some(a@ref), b@ref)\n    f()\n    return 0\n")]
    // o2v
    [InlineData("func w2(x: Option<ref/(ref/i32 during k) during c>, y: ref/(ref/i32 during k) during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        w2(.Some(a@ref), b@ref)\n    f()\n    return 0\n")]
    // o4v
    [InlineData("func w4(x: Option<ref/i32 during c>, y: ref/i32 during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    let f = func [a, b] () -> ()\n        w4(.Some(a), b)\n    f()\n    return 0\n")]
    // k4v
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    let a = p\n    let b = p\n    return keep(.Some(a@ref), b@ref)\n")]
    // l1v
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use() -> i32\n    var x = 5\n    var y = 6\n    let a = x@ref\n    let b = y@ref\n    let r = keep(.Some(a@ref), b@ref)\n    let s = r\n    y = 7\n    return 0\n")]
    // fn1v
    [InlineData("func fun<T>(x: Option<T>, y: T) => ()\nfunc use(p: ref/i32) -> i32\n    let g: (ref/i32 during p) -> () = func (v) => ()\n    let h: (ref/i32 during p) -> () = func (v) => ()\n    fun(.Some(h@move), g@move)\n    return 0\n")]
    // hole9_ok (MirOriginsTest's, valid, the owner's (i)): `d`, named by the evidence x and the waiting w, is a region of the call
    [InlineData("func mk(p: Option<ref/(ref/i32 during a) during b>, u: Option<ref/(ref/i32 during e) during a>, w: Option<ref/(ref/i32 during d) during b>, y: ref/i32 during b, z: ref/i32 during e, x: ref/i32 during (a and d), g: (ref/i32 during b) -> i32, f: (ref/i32 during a, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref/i32 during static) -> i32\n    let short = 2\n    let sr = short@ref\n    return mk(if c => .None else => .None, if c => .None else => .None, if c => .None else => .None, s, s, s, func [] (t: ref/i32) => 0, func [s] (v, c2) => mk(if c2 => .None else => .None, if c2 => .None else => .None, if c2 => .None else => .None, s, s, v, func [] (t: ref/i32 during static) => 0, func [] (v2, c3) => 0))\n")]
    // h9h
    [InlineData("func mk(p: Option<ref/(ref/i32 during a) during b>, u: Option<ref/(ref/i32 during e) during a>, w: Option<ref/(ref/i32 during d) during b>, y: ref/i32 during b, z: ref/i32 during e, x: ref/i32 during (a and d), g: (ref/i32 during b) -> i32, f: (ref/i32 during a, bool) -> i32, h: (ref/i32 during d, ref/i32 during e) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref/i32 during static) -> i32\n    let short = 2\n    let sr = short@ref\n    return mk(if c => .None else => .None, if c => .None else => .None, if c => .None else => .None, s, s, s, func [] (t: ref/i32) => 0, func [s] (v, c2) => mk(if c2 => .None else => .None, if c2 => .None else => .None, if c2 => .None else => .None, s, s, v, func [] (t: ref/i32 during static) => 0, func [] (v2, c3) => 0, func [] (t2: ref/i32, t4: ref/i32) => 0), func [] (t3: ref/i32, t5: ref/i32) => 0)\n")]
    // rv17
    [InlineData("func keepO<T>(x: Option<T>, y: T) -> i32\n    T is Owned\n    return 0\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc use() -> i32\n    return keepO(.Some(one()), one())\n")]
    // rv28
    [InlineData("func app4<T, F>(g: ref/F, y: T, x: Option<T>) -> i32\n    F is Callable<() -> T>\n    return 0\nfunc use(q: ref/i32) -> i32\n    return app4(func [q] () => q, q, .Some(q))\n")]
    // rv34
    [InlineData("func app4<T, F>(g: ref/F, y: T, x: Option<T>) -> i32\n    F is Callable<() -> T>\n    return 0\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc use() -> i32\n    return app4(one, one(), .Some(one()))\n")]
    // rv25
    [InlineData("func fw(x: Option<() -> ref/i32 during k>, y: ref/i32 during k) => ()\nfunc use(p: ref/i32, q: ref/i32, h: () -> ref/i32 during p) -> i32\n    fw(.Some(h@move), q)\n    return 0\n")]
    // rv26
    [InlineData("func fun<T>(x: Option<() -> T>, y: T) => ()\nfunc use(p: ref/i32, q: ref/i32, h: () -> ref/i32 during p) -> i32\n    fun(.Some(h@move), q)\n    return 0\n")]
    // rv08
    [InlineData("func fw(x: Option<() -> ref/i32 during k>, y: ref/i32 during k) => ()\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let h: () -> ref/i32 during p = func () => $abort(\"no\")\n    fw(.Some(h@move), q)\n    return 0\n")]
    // tw-call-fn-nobound
    [InlineData("func fw4(x: Option<ref/i32 during k>, h: (ref/i32 during k) -> ref/i32 during k) => ()\nfunc id(y: ref/i32) -> ref/i32 => y\nfunc use(p: ref/i32) -> i32\n    fw4(.Some(p), id)\n    return 0\n")]
    // k3d (PLAN G1127 R1; D-882's cw_k3d): the evidence `q`'s inner Origin is an anonymous function parameter's omitted nested Origin,
    // fixed in the Closure body (SPEC 15 Nested signatures), so it opens as rc3v's capture does: T = `ref/i32 during (i and region)`.
    // k3i below is its invalid twin, the result returned `during q`.
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let f = func [a] (q: ref/(ref/i32)) -> i32\n        let r = keep(.Some(a@ref), q)\n        return 0\n    return 0\n")]
    // A join argument whose sources wait (PLAN G1127 R2; SPEC 10.5.1: each source is classified as it would be as that argument): its
    // Evidence root is read through its Signature leaves, so T and c open as for one leading-dot Case. j1, j5 (a match), j8 (`a
    // outlives b` stated: valid under either reading, it failed on the per-call c alone) and j10 (in a Closure); j7, j13 below.
    // j1
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc two(flag: bool, x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> i32\n    let r = keep(if flag => .Some(x) else => .None, y)\n    return 0\n")]
    // j5
    [InlineData("func keepr<T>(y: ref/T during c, x: Option<ref/T during c>) -> T => $abort(\"no\")\nfunc two(flag: bool, x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> i32\n    let r = keepr(y, match flag\n        true => .Some(x)\n        false => .None\n    )\n    return 0\n")]
    // j8
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc two(flag: bool, x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> i32\n    origin a outlives b\n    let r = keep(if flag => .Some(x) else => .None, y)\n    return 0\n")]
    // ja2 (the Middle's RP17 C2, its label): a joined payload borrowing a local beside a local's evidence, the local written after the
    // result's last use; the base gave BU-156's located Unsupported_Kd at the payload (T unopened, the payload misfit by Origins alone).
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc sink(v: ref/i32) -> i32 => 0\nfunc run(flag: bool) -> i32\n    var m: i32 = 1\n    var n: i32 = 2\n    let pm = m@ref\n    let pn = n@ref\n    let r = keep(if flag => .Some(pm@ref) else => .None, pn@ref)\n    let k = sink(r)\n    m = 5\n    return k\n")]
    // j10
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc two(flag: bool, x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> i32\n    let f = func [flag, x, y] () -> i32\n        let r = keep(if flag => .Some(x) else => .None, y)\n        return 0\n    return 0\n")]
    public void AWaitingArgumentAlsoBoundsTheVariableItsEvidenceBinds(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // J2's invalid twins keep every other bound of the region: a use it cannot outlive (k3i, k4i, k5i, o2i, o3i, o4i: the record moves
    // to the call, whose result needs it), an invariant evidence binding (u1i, o2u) or waiting position (w1i, o2w), a Loan of either
    // operand (l1i, l2i: ComparisonLoanConflict_Kd at the write, Unsupported_Kd before), a Function Type T's contravariant Origin without
    // a candidate (fn1i), T named by a Callable Constraint, outside the rule (af2), and a slot `T is Owned` reads, which keeps the
    // evidence's binding (rv18; O-368 (a)). Each record: its code and the source at its span. Since PLAN G942 a variable named inside a
    // Function Type opens too (rv25's rule above): rv09 (rv08's result returned `during q`, so `p outlives q`, Unknown, SPEC 15.6.5) has
    // its one record at the result (one UnprovenOriginContract_Kd at h@move before G942). Where the call fixes its region (PLAN G1921),
    // the waiting fit holds against its value (15.3.6: `x outlives (x and y)`), so k3i, o2i, o3i, o4i and rv09 lose the second record at
    // the waiting part that SPEC does not give (rule W (2)); af1 and af1i (invalid by 7.7.4: the Closure's environment `a` is not Owned)
    // keep SPEC's UnprovenConstraint_Kd, and the Closure's `a`, now judged against T's opened region, is the located Unsupported_Kd
    // where UnprovenOriginRelation_Kd stood before: a Language record replaced by the limit on an invalid program, counted (DECISIONS Q13).
    [Theory]
    // k3i
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let f = func [a] (q: ref/(ref/i32)) -> ref/i32 during q\n        return keep(.Some(a@ref), q)\n    return 0\n", "UnprovenOriginRelation_Kd@keep(.Some(a@ref), q")]
    // k4i
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    let a = p\n    let b = q\n    return keep(.Some(a@ref), b@ref)\n", "UnprovenOriginRelation_Kd@keep(.Some(a@ref), b")]
    // k5i
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    var a = p\n    var b = q\n    let f = func [a, b] () -> ()\n        let r = keep(.Some(a@ref), b@ref)\n    f()\n    return keep(.Some(a@ref), b@ref)\n", "UnprovenOriginRelation_Kd@keep(.Some(a@ref), b")]
    // o2i
    [InlineData("func w2r(x: Option<ref/(ref/i32 during k) during c>, y: ref/(ref/i32 during k) during c) -> ref/i32 during k => $abort(\"no\")\nfunc use(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    let a = q\n    let b = p\n    return w2r(.Some(a@ref), b@ref)\n", "UnprovenOriginRelation_Kd@w2r(.Some(a@ref), b@")]
    // o3i
    [InlineData("func w2k(x: Option<ref/(ref/i32 during k) during c>, y: ref/(ref/i32 during k) during c) -> ref/i32 during k => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var a = p\n    let f = func [a] (q: ref/(ref/i32)) -> ref/i32 during q\n        return w2k(.Some(a@ref), q)\n    return 0\n", "UnprovenOriginRelation_Kd@w2k(.Some(a@ref), q)")]
    // o4i
    [InlineData("func w4r(x: Option<ref/i32 during c>, y: ref/i32 during c) -> ref/i32 during c => $abort(\"no\")\nfunc use(p: ref/i32, q: ref/i32) -> ref/i32 during p\n    let a = q\n    let b = p\n    return w4r(.Some(a), b)\n", "UnprovenOriginRelation_Kd@w4r(.Some(a), b)")]
    // u1i
    [InlineData("func same3u<T>(x: Option<ref/T during c>, y: uniq/T during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var f = func [a, var b] () -> ()\n        same3u(.Some(a@ref), b@uniq)\n    f()\n    return 0\n", "")] // R7-O2 A1: valid (a and b are carried, each read at its candidate p; D-868, O-443 (a))
    // o2u
    [InlineData("func w2u(x: Option<ref/(ref/i32 during k) during c>, y: uniq/(ref/i32 during k) during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var f = func [a, var b] () -> ()\n        w2u(.Some(a@ref), b@uniq)\n    f()\n    return 0\n", "")] // R7-O2 A1: valid (a and b are carried, each read at its candidate p; D-868, O-443 (a))
    // w1i
    [InlineData("func same3w<T>(x: Option<uniq/T during c>, y: ref/T during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var f = func [var a, b] () -> ()\n        same3w(.Some(a@uniq), b@ref)\n    f()\n    return 0\n", "")] // R7-O2 A1: valid (a and b are carried, each read at its candidate p; D-868, O-443 (a))
    // o2w
    [InlineData("func w2w(x: Option<uniq/(ref/i32 during k) during c>, y: ref/(ref/i32 during k) during c) => ()\nfunc use(p: ref/i32) -> i32\n    var a = p\n    var b = p\n    var f = func [var a, b] () -> ()\n        w2w(.Some(a@uniq), b@ref)\n    f()\n    return 0\n", "")] // R7-O2 A1: valid (a and b are carried, each read at its candidate p; D-868, O-443 (a))
    // l1i
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use() -> i32\n    var x = 5\n    var y = 6\n    let a = x@ref\n    let b = y@ref\n    let r = keep(.Some(a@ref), b@ref)\n    y = 7\n    let s = r\n    return 0\n", "ComparisonLoanConflict_Kd@y = 7")]
    // l2i
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc use() -> i32\n    var x = 5\n    var y = 6\n    let a = x@ref\n    let b = y@ref\n    let r = keep(.Some(a@ref), b@ref)\n    x = 7\n    let s = r\n    return 0\n", "ComparisonLoanConflict_Kd@x = 7")]
    // fn1i
    [InlineData("func fun<T>(x: Option<T>, y: T) => ()\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref/i32 during p) -> () = func (v) => ()\n    let h: (ref/i32 during q) -> () = func (v) => ()\n    fun(.Some(h@move), g@move)\n    return 0\n", "UnprovenOriginContract_Kd@h@move), g@move)")]
    // af2
    [InlineData("func app<T, F>(g: F, y: T) -> i32\n    F is Callable<() -> T>\n    return 0\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let a = p\n    return app(func [a] () => a, q)\n", "UnprovenOriginRelation_Kd@a, q)")]
    // f4i, f5i (PLAN G1127 R1's Fill, the invalid twins of ALocalInputOriginIsNeverFilledByAnotherArgument's rows): the meet returned
    // `during b` needs `i outlives b` once, at the returned value.
    [InlineData("func pick3<T>(x: T, y: T) -> T => $abort(\"no\")\nfunc use(p: ref/(ref/i32 during b)) -> i32\n    let f = func [p] (q: ref/(ref/i32)) -> ref/i32 during b\n        let r = pick3(q, p)\n        return r@follow\n    return 0\n", "UnprovenOriginRelation_Kd@r@follow")]
    [InlineData("func pick3<T>(x: T, y: T) -> T => $abort(\"no\")\nfunc use(p: ref/(ref/i32 during b)) -> i32\n    let f = func [p] (q: ref/(ref/i32)) -> ref/i32 during b\n        let r = pick3(p, q)\n        return r@follow\n    return 0\n", "UnprovenOriginRelation_Kd@r@follow")]
    // j7 (PLAN G1127 R2, j1's invalid twin): the result returned `during b` needs `a outlives b` once (the region lies between b and a);
    // the call records it once (G1115's S3: SPEC counts one), the payload's second record gone with PLAN G1921.
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc two(flag: bool, x: ref/(ref/i32 during a), y: ref/(ref/i32 during b)) -> ref/i32 during b\n    return keep(if flag => .Some(x) else => .None, y)\n", "UnprovenOriginRelation_Kd@keep(if flag => .Som")]
    // ja1 (the Middle's RP17 C2, ja2's invalid twin): `m = 5` while r, carrying the payload's Loan on m through the opened region, is
    // used: A5's conflict at the write (the base: BU-156's located Unsupported_Kd at the payload).
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc sink(v: ref/i32) -> i32 => 0\nfunc run(flag: bool) -> i32\n    var m: i32 = 1\n    var n: i32 = 2\n    let pm = m@ref\n    let pn = n@ref\n    let r = keep(if flag => .Some(pm@ref) else => .None, pn@ref)\n    m = 5\n    return sink(r)\n", "ComparisonLoanConflict_Kd@m = 5")]
    // j13 (R2's structure twin): a waiting source of another structure fails its check at the one candidate's Type (SPEC 10.5.1; PLAN
    // G924 AF-3b, design R1.7): the call's NoApplicableOverload_Kd, with the source's reason, whatever the region.
    [InlineData("func keep<T>(x: Option<ref/T during c>, y: ref/T during c) -> T => $abort(\"no\")\nfunc two(flag: bool, y: ref/(ref/i32 during b), n: ref/(i64)) -> i32\n    let r = keep(if flag => .Some(n) else => .None, y)\n    return 0\n", "NoApplicableOverload_Kd@keep(if flag => .Som")]
    // rv18
    [InlineData("func keepO<T>(x: Option<T>, y: T) -> i32\n    T is Owned\n    return 0\nfunc one() -> ref/i32 during static => $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    return keepO(.Some(p), one())\n", "UnprovenOriginRelation_Kd@p), one())")]
    // rv09
    [InlineData("func fwr(x: Option<() -> ref/i32 during k>, y: ref/i32 during k) -> ref/i32 during k => $abort(\"no\")\nfunc use(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    let h: () -> ref/i32 during p = func () => $abort(\"no\")\n    return fwr(.Some(h@move), q)\n", "UnprovenOriginRelation_Kd@fwr(.Some(h@move), q")]
    // af1
    [InlineData("func app<T>(g: () -> T, y: T) => ()\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let a = p\n    app(func [a] () => a, q)\n    return 0\n", "UnprovenConstraint_Kd@func [a] () => a, q)|Unsupported_Kd@a, q)")]
    // af1i
    [InlineData("func appr<T>(g: () -> T, y: T) -> T => $abort(\"no\")\nfunc use(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    let a = p\n    return appr(func [a] () => a, q)\n", "UnprovenConstraint_Kd@func [a] () => a, q)|Unsupported_Kd@a, q)")]
    // rv-slot-fn (valid: T's Origin at its Function result, covariant, is (p and q); PLAN G942's remaining slot form, class 3): a Type
    // slot whose solution is a Function Type keeps the evidence's binding (OpenSlotOrigins), as before G942.
    [InlineData("func fun<T>(x: Option<T>, y: T) => ()\nfunc use(p: ref/i32, q: ref/i32, h: () -> ref/i32 during p, g: () -> ref/i32 during q) -> i32\n    fun(.Some(h@move), g@move)\n    return 0\n", "UnprovenOriginContract_Kd@h@move), g@move)")]
    // PLAN G2352 (SPEC 15.3.4 Nested signatures, 15.6.5; DECISIONS BU-28): the waiting Closure's body is bound against the call's
    // solution `(b1 and region)`, a meet of enclosing atoms, fixed in that body, so the Closure's return relation never bounds the call's
    // region: x-pc-i, some-pc-i (f's per-call input returned `during b`, which no input of f gives) and nest-pc-i (the call in a Closure)
    // have their UnprovenOriginRelation_Kd at the returned value (CheckFaulted_Kd before); x-nam-v and nest-out-v (`ref/i32 during b`)
    // are their valid twins.
    // x-pc-i
    [InlineData("func run4(x: ref/i32 during b, f: (ref/i32) -> ref/i32 during b) -> i32 => 0\nfunc use(b: ref/i32 during b1) -> i32\n    return run4(b, func [] (x) => x)\n", "UnprovenOriginRelation_Kd@x)")]
    // some-pc-i
    [InlineData("func run4(x: ref/i32 during b, f: (ref/i32) -> Option<ref/i32 during b>) -> i32 => 0\nfunc use(b: ref/i32 during b1) -> i32\n    return run4(b, func [] (x) => .Some(x))\n", "UnprovenOriginRelation_Kd@x))")]
    // nest-pc-i
    [InlineData("func run4(x: ref/i32 during b, f: (ref/i32) -> ref/i32 during b) -> i32 => 0\nfunc use(b: ref/i32 during b1) -> i32\n    let g = func [b] () -> i32\n        return run4(b, func [] (x) => x)\n    return g()\n", "UnprovenOriginRelation_Kd@x)")]
    // x-nam-v
    [InlineData("func run4(x: ref/i32 during b, f: (ref/i32 during b) -> ref/i32 during b) -> i32 => 0\nfunc use(b: ref/i32 during b1) -> i32\n    return run4(b, func [] (x) => x)\n", "")]
    // nest-out-v
    [InlineData("func run4(x: ref/i32 during b, f: (ref/i32 during b) -> ref/i32 during b) -> i32 => 0\nfunc use(b: ref/i32 during b1) -> i32\n    let g = func [b] () -> i32\n        return run4(b, func [] (x) => x)\n    return g()\n", "")]
    // PLAN G2352 with SPEC 10.8 (Solving; DECISIONS BU-223 D1c): a fit formed in the waiting Closure's body whose longer end the use
    // classes (here the solution of a, `(b1 and region)`) still bounds the call's solution, so b lies within b1 and the return `during b2`
    // keeps its record: y-ab1-ret-i at the call, and q-id-ret-i through a `let` and `id(z)` at the returned r. In the Closure's body a and
    // b are read as the values the call fixed (SPEC 15.6.5), so `z`'s `a outlives b` is a link of the call's one chain b1 -> a -> b -> b2,
    // no record of its own (PLAN G2514: the blind label, one record each; two more at `z` before). y-ab1-ret-v (`origin b1 outlives b2`)
    // is their valid twin.
    // y-ab1-ret-i
    [InlineData("func runab1(x: ref/i32 during a, y: ref/i32 during b, f: (ref/i32 during a) -> ref/i32 during b) -> ref/i32 during b => f(x)\nfunc use(p: ref/i32 during b1, q: ref/i32 during b2) -> ref/i32 during b2\n    return runab1(p, q, func [] (z) => z)\n", "UnprovenOriginRelation_Kd@runab1(p, q, func []")]
    // q-id-ret-i
    [InlineData("func runab1(x: ref/i32 during a, y: ref/i32 during b, f: (ref/i32 during a) -> ref/i32 during b) -> ref/i32 during b => f(x)\nfunc id(z: ref/i32 during k) -> ref/i32 during k => z\nfunc use(p: ref/i32 during b1, q: ref/i32 during b2) -> ref/i32 during b2\n    let r = runab1(p, q, func [] (z) => id(z))\n    return r\n", "UnprovenOriginRelation_Kd@r")]
    // y-ab1-ret-v
    [InlineData("func runab1(x: ref/i32 during a, y: ref/i32 during b, f: (ref/i32 during a) -> ref/i32 during b) -> ref/i32 during b => f(x)\nfunc use(p: ref/i32 during b1, q: ref/i32 during b2) -> ref/i32 during b2\n    origin b1 outlives b2\n    return runab1(p, q, func [] (z) => z)\n", "")]
    // The body whose call owns the solution decides, the innermost that roots one of its operands, not a body further out: t-jn2-i
    // (the call in a `let` Closure g, its y evidence a local of use) keeps the one record at its call, t-dd-i (a waiting Closure inside
    // the waiting Closure) the one record at the inner call (PLAN G2514: the blind label, one record each; the records at `z` before).
    // t-jn2-i
    [InlineData("func runab1(x: ref/i32 during a, y: ref/i32 during b, f: (ref/i32 during a) -> ref/i32 during b) -> ref/i32 during b => f(x)\nfunc use(q: ref/i32 during b2) -> i32\n    let v1: i32 = 1\n    let c1 = v1@ref\n    let c2 = q\n    let g = func [c1, c2] () -> ref/i32 during b2\n        return runab1(c1, c2, func [] (z) => z)\n    return g()@follow\n", "UnprovenOriginRelation_Kd@runab1(c1, c2, func ")]
    // t-dd-i
    [InlineData("func runab1(x: ref/i32 during a, y: ref/i32 during b, f: (ref/i32 during a) -> ref/i32 during b) -> ref/i32 during b => f(x)\nfunc runx(x: ref/i32 during b, y: ref/i32 during c, f: (ref/i32 during b, ref/i32 during c) -> ref/i32 during c) -> ref/i32 during c => f(x, y)\nfunc use(p: ref/i32 during b1, q: ref/i32 during b2) -> ref/i32 during b2\n    return runx(p, q, func [] (x, y) => runab1(x, y, func [] (z) => z))\n", "UnprovenOriginRelation_Kd@runab1(x, y, func []")]
    // t3-i (t-dd-i one waiting runx level deeper: the outer call region read in turn through the inner one's value, one record)
    [InlineData("func runab1(x: ref/i32 during a, y: ref/i32 during b, f: (ref/i32 during a) -> ref/i32 during b) -> ref/i32 during b => f(x)\nfunc runx(x: ref/i32 during b, y: ref/i32 during c, f: (ref/i32 during b, ref/i32 during c) -> ref/i32 during c) -> ref/i32 during c => f(x, y)\nfunc use(p: ref/i32 during b1, q: ref/i32 during b2) -> ref/i32 during b2\n    return runx(p, q, func [] (x, y) => runx(x, y, func [] (x2, y2) => runab1(x2, y2, func [] (z) => z)))\n", "UnprovenOriginRelation_Kd@runab1(x2, y2, func ")]
    // PLAN G2801 (SPEC 15.2.2, 15.6.5, 23.1.2): a meet holds each Origin once, as the premise graph has it. A waiting body's call value names
    // an enclosing call's waited region beside its evidence, `(E and region)`, which reads as one Origin once that call fixes the region:
    // one failed requirement, one record (t-dd-i; t3-i, where an operand's read value is a meet whose operands are read in turn; wst-i,
    // whose z read a as `(b1 and a)`: two records before, at the same place; the blind label, one record each). Two distinct Origins in a
    // meet keep one record each (choose2-i).
    // wst-i
    [InlineData("func runab1(x: ref/i32 during a, y: uniq/(ref/i32 during b), f: (ref/i32 during a) -> ref/i32 during b) -> i32\n    y@follow = f(x)\n    return 0\nfunc use(p: ref/i32 during b1, q: uniq/(ref/i32 during b2)) -> i32\n    return runab1(p, q, func [] (z) => z)\n", "UnprovenOriginRelation_Kd@z)")]
    // choose2-i
    [InlineData("func choose(x: ref/i32, y: ref/i32) -> ref/i32 => x\nfunc use(p: ref/i32 during b1, q: ref/i32 during b2, r: ref/i32 during b3) -> ref/i32 during b3\n    return choose(p, q)\n", "UnprovenOriginRelation_Kd@choose(p, q)|UnprovenOriginRelation_Kd@choose(p, q)")]
    public void AWaitedVariableKeepsItsOtherBounds(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // PLAN G1127 R1's Fill (the code review's B1): an anonymous function parameter's omitted nested Origin is fixed in the Closure body
    // (SPEC 15 Nested signatures), so another argument's Origin never fills it at an open position (FillOpenOrigins fills only a
    // stand-in): the two covariant bindings of `pick3<T>(x: T, y: T)` meet in either order (SPEC 10.8: traversal order never chooses), as
    // their named twin's do. f4, f5; f4i and f5i above are their invalid twins.
    [Theory]
    // f4
    [InlineData("func pick3<T>(x: T, y: T) -> T => $abort(\"no\")\nfunc use(p: ref/(ref/i32 during b)) -> i32\n    let f = func [p] (q: ref/(ref/i32)) -> i32\n        let r = pick3(q, p)\n        return 0\n    return 0\n")]
    // f5
    [InlineData("func pick3<T>(x: T, y: T) -> T => $abort(\"no\")\nfunc use(p: ref/(ref/i32 during b)) -> i32\n    let f = func [p] (q: ref/(ref/i32)) -> i32\n        let r = pick3(p, q)\n        return 0\n    return 0\n")]
    public void ALocalInputOriginIsNeverFilledByAnotherArgument(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 10.8, 15.3.6 (PLAN G2343): a region that an argument's own call has fixed is no open position, so the Origin of an argument before
    // it never replaces it: T's Origin is the meet of both, whatever the order and the place, and the Borrow of m stays in the result, which
    // each twin reads after m is written. Nor is the region of a call that still forms around a Closure (cb's k), fixed in its body (15.6.5).
    [Theory]
    [InlineData("first", "", "last(p, pick(p, .Some(m@ref)))")]
    [InlineData("reversed", "", "last(pick(p, .Some(m@ref)), p)")]
    [InlineData("parameter", "", "last(b, pick(p, .Some(m@ref)))")]
    [InlineData("three", "", "last3(p, pick(p, .Some(m@ref)), p)")]
    [InlineData("three-last", "", "last3(p, p, pick(p, .Some(m@ref)))")]
    [InlineData("let", "    let x = p\n    let y = pick(p, .Some(m@ref))\n", "last(x, y)")]
    [InlineData("option", "    let o: Option<ref/i32> = .Some(pick(p, .Some(m@ref)))\n", "lasto(p, o)")]
    [InlineData("array", "", "lasta(p, [pick(p, .Some(m@ref))])")]
    [InlineData("closure-input", "", "lastf(p, pick(p, .Some(m@ref)), func (r) => r@follow)")]
    [InlineData("enclosing", "", "cb(p, func [p] (e) => last(p, e), .Some(m@ref))")]
    [InlineData("enclosing-call", "", "cb(p, func [p] (e) => last(p, pick(e, .None)), .Some(m@ref))")]
    public void ARegionItsCallFixedIsNeverFilledByAnotherArgument(string form, string before, string value)
    {
        const string Head = "func pick(d: ref/i32 during k, own: Option<ref/i32 during k>) -> ref/i32 during k\n    return match own\n        .Some(let r) => r\n        .None => d\n" +
            "func last<T>(a: T, b: T) -> T => b@move\nfunc last3<T>(a: T, b: T, c: T) -> T => b@move\nfunc lasto<T>(a: T, b: Option<T>) -> T => a@move\nfunc lasta<T>(a: T, b: Array<T>) -> T => a@move\n" +
            "func lastf<T>(a: T, b: T, f: (T) -> i32) -> T => b@move\n" +
            "func cb(a: ref/i32 during k, f: (ref/i32 during k) -> ref/i32 during k, x: Option<ref/i32 during k>) -> ref/i32 during k\n    return match x\n        .Some(let v) => f(v)\n        .None => f(a)\n" +
            "func use(p: ref/i32 during static, b: ref/i32) -> i32\n    var m: i32 = 3\n";
        var bound = Head + before + $"    let r = {value}\n";
        CompilationTestHelper.AssertRecordsAtLines(form, bound + "    let w = r@follow\n    m = 5\n    return w\n" + Main, string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", bound + "    m = 5\n    return r@follow\n" + Main, "ComparisonLoanConflict_Kd: m = 5");
    }

    // R7-O3 O3-B (F's rulings O3-10, O3-17 to O3-19; SPEC 15.3.4, 15.6.4 step 1, 15.3.6, 10.2 row 2): a callee Origin that only a
    // classified composite's waiting part names (a join's, a Case's, a Tuple or array literal's) is opened to the call's own region by
    // the solve, after the trial that fitted the composite at the parameter; the composite's value Type is derived again from the completed
    // parameter Type (ExpectedValueType, ValueAtParameter), so its parts never relate the callee's own atom in the caller's body. The base
    // gave A5's located Unsupported_Kd (O3-B's c1: UnprovenOriginRelation_Kd) on the first 19; the last five (a call in the callee's own
    // body whose images are the callee's atoms) pin that nothing is substituted twice (G2's B1, the delta read of 11-24).
    [Theory]
    // s11g_jroot_someshort_same: W-338's G-O program: a join beside a waiting `.None`
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: Option<ref/i32 during s>) -> i32 => 0\n    let short = 2\n    return f(if c => .Some(short@ref) else => .None)\n    return 0\n")]
    // s11g_jroot_someshort_same_ok: W-338's G-O program (`.Some(r)`)
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: Option<ref/i32 during s>) -> i32 => 0\n    let short = 2\n    return f(if c => .Some(r) else => .None)\n    return 0\n")]
    // s11g_tuple_someshort: W-338's G-O program: a Tuple literal
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: (Option<ref/i32 during s>, i32)) -> i32 => 0\n    let short = 2\n    return f((.Some(short@ref), 1))\n    return 0\n")]
    // s11g_tuple_someshort_ok: W-338's G-O program (`.Some(r)`)
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: (Option<ref/i32 during s>, i32)) -> i32 => 0\n    let short = 2\n    return f((.Some(r), 1))\n    return 0\n")]
    // t_case_short: a Case join
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: Option<ref/i32 during s>) -> i32 => 0\n    let short = 2\n    return f(match c\n        true => .Some(short@ref)\n        false => .None\n    )\n")]
    // t_case_r: a Case join (`.Some(r)`)
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: Option<ref/i32 during s>) -> i32 => 0\n    let short = 2\n    return f(match c\n        true => .Some(r)\n        false => .None\n    )\n")]
    // t_top_join_short: a top-level callee
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc f(w: Option<ref/i32 during s>) -> i32 => 0\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    let short = 2\n    return f(if c => .Some(short@ref) else => .None)\n")]
    // t_top_tuple_short: a top-level callee, a Tuple literal
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc f(w: (Option<ref/i32 during s>, i32)) -> i32 => 0\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    let short = 2\n    return f((.Some(short@ref), 1))\n")]
    // t_ret_local: the result relates `s`, kept in a local
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: Option<ref/i32 during s>) -> Option<ref/i32 during s> => w\n    let short = 2\n    let o = f(if c => .Some(short@ref) else => .None)\n    return 0\n")]
    // t_arr_short: an array literal
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: [2 of Option<ref/i32 during s>]) -> i32 => 0\n    let short = 2\n    return f([.Some(short@ref), .None])\n")]
    // t_jmk_short: a waiting generic call in the join
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: Option<ref/i32 during s>) -> i32 => 0\n    let short = 2\n    return f(if c => .Some(short@ref) else => mkNone())\n")]
    // t_reftuple_short: a Tuple literal at `ref/U`: the borrowed owner temporary
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: ref/(Option<ref/i32 during s>, i32)) -> i32 => 0\n    let short = 2\n    return f((.Some(short@ref), 1))\n")]
    // t_jtuple_short: a join of Tuple literals
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: (Option<ref/i32 during s>, i32)) -> i32 => 0\n    let short = 2\n    return f(if c => (.Some(short@ref), 1) else => (.None, 2))\n")]
    // t_jtuple_r: a join of Tuple literals (`.Some(r)`)
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: (Option<ref/i32 during s>, i32)) -> i32 => 0\n    let short = 2\n    return f(if c => (.Some(r), 1) else => (.None, 2))\n")]
    // x_nested_generic: a nested generic callee
    [InlineData("func k(r: ref/i32, c: bool) -> i32\n    func f<T>(x: ref/T, w: Option<ref/T during s>) -> i32 => 0\n    let short = 2\n    return f(r, if c => .Some(short@ref) else => .None)\n")]
    // x_method_recv: a method's receiver beside the join
    [InlineData("struct H\n    public let v: i32\n    public func m(self: ref/Self, w: Option<ref/i32 during s>) -> i32 => 0\n\nfunc k(h: ref/H, c: bool) -> i32\n    let short = 2\n    return h.m(if c => .Some(short@ref) else => .None)\n")]
    // x_closure_arg: a Closure argument beside the join
    [InlineData("func k(r: ref/i32, c: bool) -> i32\n    func f(g: (i32) -> i32, w: Option<ref/i32 during s>) -> i32 => 0\n    let short = 2\n    return f(func [] (x: i32) -> i32 => x, if c => .Some(short@ref) else => .None)\n")]
    // x_closure_s: a Closure whose Function Type names `s`
    [InlineData("func k(r: ref/i32, c: bool) -> i32\n    func f(g: (ref/i32 during s) -> i32, w: Option<ref/i32 during s>) -> i32 => 0\n    let short = 2\n    return f(func [] (x: ref/i32) -> i32 => 0, if c => .Some(short@ref) else => .None)\n")]
    // x_join3: an else-if chain
    [InlineData("func k(r: ref/i32, c: bool, d: bool) -> i32\n    func f(w: Option<ref/i32 during s>) -> i32 => 0\n    let short = 2\n    return f(if c => .Some(short@ref) else if d => .Some(r) else => .None)\n")]
    // x_swap_or_tuple: swapped Origins in f's own body, a Tuple literal (G2's B1: accepted on the base)
    [InlineData("func f(a: ref/i32 during s, b: ref/i32 during t, w: (ref/i32 during s, i32), n: i32) -> i32\n    if n > 0 => return f(b, a, (b, 1), n - 1)\n    return 0\n")]
    // x_swap_or_arr: swapped Origins in f's own body, an array literal (B1)
    [InlineData("func f(a: ref/i32 during s, b: ref/i32 during t, w: [1 of ref/i32 during s], n: i32) -> i32\n    if n > 0 => return f(b, a, [b], n - 1)\n    return 0\n")]
    // x_swap_or_nested: the swap inside a nested callee's own body (B1)
    [InlineData("func k(r: ref/i32, q: ref/i32) -> i32\n    func f(a: ref/i32 during s, b: ref/i32 during t, w: (ref/i32 during s, i32), n: i32) -> i32\n        if n > 0 => return f(b, a, (b, 1), n - 1)\n        return 0\n    return f(r, q, (r, 1), 3)\n")]
    // x_swap_ty_tuple2: swapped Type slots in g's own body, a Tuple literal (B1)
    [InlineData("func g<T, U>(x: ref/T during a, y: ref/U during b, w: (ref/U during b, ref/T during a, i32), n: i32) -> i32\n    if n > 0 => return g(y, x, (x, y, 1), n - 1)\n    return 0\n")]
    // x_swap_ty_join2: swapped Type slots in g's own body, a join (B1)
    [InlineData("func g<T, U>(x: ref/T during a, y: ref/U during b, w: Option<(ref/U during b, ref/T during a)>, c: bool, n: i32) -> i32\n    if n > 0 => return g(y, x, if c => .Some((x, y)) else => .None, c, n - 1)\n    return 0\n")]
    public void ACalleeOriginOnlyAWaitingCompositeNamesIsTheCallsOwnRegion(string body)
    {
        var check = DiagnosticCorpus.Check(body + Main);
        Assert.True(check.Accepted, string.Join("\n", check.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // Their invalid twins (SPEC 15.6.4, 15.6.1): the call's region holds `short`'s Loan and the result is returned at `during r`, so each keeps
    // the unsatisfied relation's record, alone: the failed relation passes no Loan (15.6.5; rule R, PLAN G3008). Since PLAN G441 `s` is the
    // call's region although only a waiting part names it, so the payload fits and the relation's record stands at the result's use, the
    // call, where the payload had it before (counted, DECISIONS Q13).
    [Theory]
    // t_ret_escape: a join whose `s` holds `short`'s Loan, returned at `during r`
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> Option<ref/i32 during r>\n    func f(w: Option<ref/i32 during s>) -> Option<ref/i32 during s> => w\n    let short = 2\n    return f(if c => .Some(short@ref) else => .None)\n", "UnsatisfiedOriginRelation_Kd@f(if c => .Some(shor")]
    // i_join_escape_none: the same, f returning `.None`
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> Option<ref/i32 during r>\n    func f(w: Option<ref/i32 during s>) -> Option<ref/i32 during s> => .None\n    let short = 2\n    return f(if c => .Some(short@ref) else => .None)\n", "UnsatisfiedOriginRelation_Kd@f(if c => .Some(shor")]
    // i_tuple_escape: the same through a Tuple literal
    [InlineData("func stop() -> Never => $abort(\"stop\")\nfunc mkNone<T>() -> Option<T> => .None\nfunc k(r: ref/i32, c: bool, d: bool) -> Option<ref/i32 during r>\n    func f(w: (Option<ref/i32 during s>, i32)) -> Option<ref/i32 during s> => .None\n    let short = 2\n    return f((.Some(short@ref), 1))\n", "UnsatisfiedOriginRelation_Kd@f((.Some(short@ref),")]
    // x_join3_escape: the same through an else-if chain
    [InlineData("func k(r: ref/i32, c: bool, d: bool) -> Option<ref/i32 during r>\n    func f(w: Option<ref/i32 during s>) -> Option<ref/i32 during s> => w\n    let short = 2\n    return f(if c => .Some(short@ref) else if d => .Some(r) else => .None)\n", "UnsatisfiedOriginRelation_Kd@f(if c => .Some(shor")]
    // x_reftuple_escape: the same through a borrowed owner temporary at `ref/U`
    [InlineData("func k(r: ref/i32, c: bool) -> ref/i32 during r\n    func f(w: ref/(ref/i32 during s, i32)) -> ref/i32 during s => w.0\n    let short = 2\n    return f((short@ref, 1))\n", "UnsatisfiedOriginRelation_Kd@f((short@ref, 1))")]
    // x_reftuple_waitescape: the same with a waiting `.Some(short@ref)` in the temporary
    [InlineData("func k(r: ref/i32, c: bool) -> Option<ref/i32 during r>\n    func f(w: ref/(Option<ref/i32 during s>, i32)) -> Option<ref/i32 during s> => w.0\n    let short = 2\n    return f((.Some(short@ref), 1))\n", "UnsatisfiedOriginRelation_Kd@f((.Some(short@ref),")]
    public void ACallsRegionHoldingALocalLoanKeepsItsRecords(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 15.3.6, 15.4.4 and 15.6.5's Closure sentence (PLAN G1544, G450): `let k = constant()` fixes k's region to the call's region
    // for `s`, on which no bound is recorded in the body, so `s` has no candidate and a Closure body that carries k's region reads that
    // region as a fixed Origin with no premise, judged there: g239-a's `during static` result is Unknown at `k` (the nested-body limit's
    // Unsupported_Kd at `k` before), and g239-i's `during k` result holds (k's region is a fixed Origin equal to its value, which outlives
    // itself). g239-j's `.None` gives none0's `k` no bound either, so its `during static` result is Unknown at `k` too.
    [Theory]
    // g239-a
    [InlineData("func constant() -> ref/i32 during s => $abort(\"never\")\nfunc f() -> i32\n    let k = constant()\n    let g = func () -> ref/i32 during static => k\n    return 0\n", "UnprovenOriginRelation_Kd@k")]
    // g239-i
    [InlineData("func constant() -> ref/i32 during s => $abort(\"never\")\nfunc f() -> i32\n    let k = constant()\n    let g = func () -> ref/i32 during k => k\n    return 0\n", "")]
    // g239-j
    [InlineData("func none0(x: Option<ref/i32 during k>) -> ref/i32 during k => $abort(\"never\")\nfunc f() -> i32\n    let k = none0(.None)\n    let g = func () -> ref/i32 during static => k\n    return 0\n", "UnprovenOriginRelation_Kd@k")]
    public void ACallRegionALetDeclarationFixesIsAFixedOriginWithNoPremiseInAClosure(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 15.3.6 and 15.6.5's Closure sentence (DECISIONS R7-M357, PLAN G2133): a call region its `let` or `var` fixes at the call (q) is
    // read in turn in a Closure that carries t's region, at its shorter end alone: its value, the meet of its call's upper bounds in the
    // case, outlives it, so `p outlives T` holds with q's bound p (UnprovenOriginRelation_Kd before). The paths: depth 1 and 2, `var`, a
    // later use in the body, E.init's slots (`let`, `var`), pair binders (clo-r5f), a method call and a Function Item value call; each I
    // twin keeps its records but clo-r5f-i: with a pair binder in scope q is no one value in every case (LocalRegion.OneValueInEveryCase:
    // a call's region keeps every binder, PLAN G2514's rule D), so the view's row 6 marks it EnclosingUnread and the failing chain is the
    // located limit (the Middle's ruling p-4074, D landing after RS-7f c1b-2). nc-v (no carried value names u's q, but u is a `let` local whose region is a fixed Origin equal to its
    // candidate p in e: SPEC 15.6.5; PLAN G2514, V by the blind label, refused before) is valid; lowlate-i (a lower row: no edge) and
    // hd-g2app-i (q's longer end, its missing `var` bound: RS-6b B3) stay rejected. Labelled from SPEC before any build's output (artifacts/units/g2133/labels.md,
    // rs-6b/labels.md, rs-6i/labels.md). The value is q's candidate (PLAN G2164; the owner's O-766 (B)): a later use's bound on a raw
    // anchor (u1 on A: qa-s-i, through a `var` region vr-call-i) or on the region of a Borrow past a stored reference, whose candidate is
    // that reference's Origin y (SPEC 15.6.3; PLAN G672: ns-call-i, through two calls mt-call2-i), is no part of it, so `u1 outlives q`
    // fails at e (and b0's u1 must outlive y in f, recorded at b0); vr-call-v (the bound on the `var` region itself, O-422 (a)), ns-call-v
    // and mt-call2-v (`origin u1 outlives y`) stay valid (artifacts/units/g2164/labels.md, g2163/sweep-b/labels.md).
    [Theory]
    // d1-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    let t = g4(.Some(p))\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "")]
    // d1-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32, r: ref/i32) -> i32\n    let t = g4(.Some(r))\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "UnprovenOriginRelation_Kd@z")]
    // d2-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    let t = g4(.Some(p))\n    let e2 = func [t] () -> i32\n        let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n        return 0\n    return 0\n", "")]
    // d2-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32, r: ref/i32) -> i32\n    let t = g4(.Some(r))\n    let e2 = func [t] () -> i32\n        let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@z")]
    // var-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    var t = g4(.Some(p))\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "")]
    // var-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32, r: ref/i32) -> i32\n    var t = g4(.Some(r))\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "UnprovenOriginRelation_Kd@z")]
    // later-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32, r: ref/i32) -> i32\n    origin r outlives p\n    let t = g4(.Some(p))\n    let m: ref/i32 during t = r\n    let e = func [t] (z: ref/i32 during r) -> ref/i32 during t => z\n    return 0\n", "")]
    // later-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32, r: ref/i32) -> i32\n    let t = g4(.Some(p))\n    let m: ref/i32 during t = r\n    let e = func [t] (z: ref/i32 during r) -> ref/i32 during t => z\n    return 0\n", "UnprovenOriginRelation_Kd@r|UnprovenOriginRelation_Kd@z")]
    // rel-let-both-slot-v
    [InlineData("struct E {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f<s/T>(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    s is owner or ref\n    origin y outlives x\n    let own: i32 = 7\n    let t = E.init(p: .Some(y), q: .Some(x))\n    var b: (Option<s/i32 during t.a>, Option<s/i32 during t.b>) = (.None, .None)\n    let k = func [b@move] (z: Option<s/i32 during t.a>) -> Option<s/i32 during t.b> => z@move\n    return x\n", "")]
    // rel-let-both-slotd-v
    [InlineData("struct E {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f<s/T>(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    s is owner or ref\n    origin y outlives x\n    let own: i32 = 7\n    let t = E.init(p: .Some(y), q: .Some(x))\n    var b: (Option<s/i32 during t.a>, Option<s/i32 during t.b>) = (.None, .None)\n    let k = func [b@move] (z: Option<s/i32 during y>) -> Option<s/i32 during t.b> => z@move\n    return x\n", "")]
    // slote-i
    [InlineData("struct E {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f<s/T>(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    s is owner or ref\n    origin y outlives x\n    let own: i32 = 7\n    let t = E.init(p: .Some(y), q: .Some(x))\n    var b: (Option<s/i32 during t.a>, Option<s/i32 during t.b>) = (.None, .None)\n    let k = func [b@move] (z: Option<s/i32 during x>) -> Option<s/i32 during t.a> => z@move\n    return x\n", "UnprovenOriginRelation_Kd@z@move")]
    // rel-var-both-slotd-v
    [InlineData("struct E {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f<s/T>(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    s is owner or ref\n    origin y outlives x\n    let own: i32 = 7\n    var t = E.init(p: .Some(y), q: .Some(x))\n    var b: (Option<s/i32 during t.a>, Option<s/i32 during t.b>) = (.None, .None)\n    let k = func [b@move] (z: Option<s/i32 during y>) -> Option<s/i32 during t.b> => z@move\n    return x\n", "")]
    // slote-var-i
    [InlineData("struct E {a, b}\n    Self is Copy\n    origin a outlives b\n    public let p: Option<ref/i32 during a>\n    public let q: Option<ref/i32 during b>\n    public init(p: Option<ref/i32 during a>, q: Option<ref/i32 during b>)\n        self.p = p\n        self.q = q\nfunc f<s/T>(x: ref/i32, y: ref/i32) -> ref/i32 during x\n    s is owner or ref\n    origin y outlives x\n    let own: i32 = 7\n    var t = E.init(p: .Some(y), q: .Some(x))\n    var b: (Option<s/i32 during t.a>, Option<s/i32 during t.b>) = (.None, .None)\n    let k = func [b@move] (z: Option<s/i32 during x>) -> Option<s/i32 during t.a> => z@move\n    return x\n", "UnprovenOriginRelation_Kd@z@move")]
    // clo-r5f-v
    [InlineData("func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    origin n outlives p\n    let t = g5<s/i32>(.Some(p), z@move)\n    let d = func [t@move] (v: ref/i32 during n) -> i32\n        let u: ref/i32 during t = v\n        return 0\n    return 0\n", "")]
    // clo-r5f-i
    [InlineData("func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives m\n    let t = g5<s/i32>(.Some(p), z@move)\n    let d = func [t@move] (v: ref/i32 during n) -> i32\n        let u: ref/i32 during t = v\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd@v")]
    // meth-v
    [InlineData("struct H {a}\n    Self is Copy\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n    public func pick(self: ref/Self, x: Option<ref/i32 during q>) -> ref/i32 during q\n        return $abort(\"no\")\nfunc use(p: ref/i32, o: ref/i32) -> i32\n    let h = H.init(v: o)\n    let t = h.pick(.Some(p))\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "")]
    // meth-i
    [InlineData("struct H {a}\n    Self is Copy\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\n    public func pick(self: ref/Self, x: Option<ref/i32 during q>) -> ref/i32 during q\n        return $abort(\"no\")\nfunc use(p: ref/i32, o: ref/i32) -> i32\n    let h = H.init(v: o)\n    let t = h.pick(.Some(o))\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "UnprovenOriginRelation_Kd@z")]
    // fi-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    let h = g4\n    let t = h(.Some(p))\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "")]
    // fi-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32, r: ref/i32) -> i32\n    let h = g4\n    let t = h(.Some(r))\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "UnprovenOriginRelation_Kd@z")]
    // nc-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32) -> i32\n    let t = g4(.Some(p))\n    let u = g4(.Some(p))\n    let e = func [t] (z: ref/i32 during t) -> ref/i32 during u => z\n    return 0\n", "")]
    // lowlate-i
    [InlineData("func gl(x: (ref/i32 during q) -> i32) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use(p: ref/i32, r: ref/i32) -> i32\n    let t = gl(func (y: ref/i32 during r) -> i32 => 0)\n    let m: ref/i32 during t = p\n    let e = func [t] (z: ref/i32 during p) -> ref/i32 during t => z\n    return 0\n", "UnprovenOriginRelation_Kd@p|UnprovenOriginRelation_Kd@z")]
    // hd-g2app-i
    [InlineData("func g2(x: Option<ref/i32 during q>, y: Option<ref/i32 during q>) -> ref/i32 during q\n    match x\n        .Some(let e) => return e\n        .None => return $abort(\"no\")\nfunc f(p: ref/i32, c: ref/i32, n: ref/i32, e: ref/i32) -> ref/i32 during e\n    origin p outlives e\n    origin c outlives e\n    var b = p\n    let t = g2(.Some(b), .Some(c))\n    let u: ref/i32 during t = n\n    let g = func [u] () -> ref/i32 during e => u\n    return g()\n", "UnprovenOriginRelation_Kd@n")]
    // qa-s-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc f(w: ref/i32, u1: ref/i32, y: ref/i32, p: raw/i32) -> i32\n    origin u1 outlives w\n    unsafe\n        let u = (*p)@ref\n        let b0: Option<ref/(ref/i32 during u1) during u> = .None\n        let t = g4(.Some(u))\n        let e = func [t] (z: ref/i32 during u1) -> ref/i32 during t => z\n    return 0\n", "UnprovenOriginRelation_Kd@z")]
    // vr-call-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc f(u1: ref/i32, p: raw/i32) -> i32\n    unsafe\n        let u = (*p)@ref\n        let b0: Option<ref/(ref/i32 during u1) during u> = .None\n        var v = u\n        let t = g4(.Some(v))\n        let e = func [t] (z: ref/i32 during u1) -> ref/i32 during t => z\n    return 0\n", "UnprovenOriginRelation_Kd@z")]
    // vr-call-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc f(u1: ref/i32, p: raw/i32) -> i32\n    unsafe\n        let u = (*p)@ref\n        var v = u\n        let b1: Option<ref/(ref/i32 during u1) during v> = .None\n        let t = g4(.Some(v))\n        let e = func [t] (z: ref/i32 during u1) -> ref/i32 during t => z\n    return 0\n", "")]
    // ns-call-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> i32\n    unsafe\n        let u = (*p).r.0@ref\n        let b0: Option<ref/(ref/i32 during u1) during u> = .None\n        let v = g4(.Some(u))\n        let e = func [v] (z: ref/i32 during u1) -> ref/i32 during v => z\n    return 0\n", "UnprovenOriginRelation_Kd@ref/(ref/i32 during |UnprovenOriginRelation_Kd@z")]
    // ns-call-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> i32\n    origin u1 outlives y\n    unsafe\n        let u = (*p).r.0@ref\n        let b0: Option<ref/(ref/i32 during u1) during u> = .None\n        let v = g4(.Some(u))\n        let e = func [v] (z: ref/i32 during u1) -> ref/i32 during v => z\n    return 0\n", "")]
    // mt-call2-i
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> i32\n    unsafe\n        let u = (*p).r.0@ref\n        let b0: Option<ref/(ref/i32 during u1) during u> = .None\n        let v = g4(.Some(u))\n        let v2 = g4(.Some(v))\n        let e = func [v2] (z: ref/i32 during u1) -> ref/i32 during v2 => z\n    return 0\n", "UnprovenOriginRelation_Kd@ref/(ref/i32 during |UnprovenOriginRelation_Kd@z")]
    // mt-call2-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nstruct X {s}\n    public let r: ref/(i32, i32) during s\n    public init(r: ref/(i32, i32) during s) => self.r = r\nfunc f(u1: ref/i32, y: ref/i32, p: raw/(X during y)) -> i32\n    origin u1 outlives y\n    unsafe\n        let u = (*p).r.0@ref\n        let b0: Option<ref/(ref/i32 during u1) during u> = .None\n        let v = g4(.Some(u))\n        let v2 = g4(.Some(v))\n        let e = func [v2] (z: ref/i32 during u1) -> ref/i32 during v2 => z\n    return 0\n", "")]
    public void AnEnclosingCallRegionFixedAtItsCallIsOutlivedByItsValueInAClosure(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 15.3.6, 15.4.4 and 15.6.5's Closure sentence (PLAN G2191): a region whose value is the meet of its sources present in the case is
    // a call's region alone (fixed at its call or open), so no later use's bound on a met `let`, `var` or anchor enters a call's value, and
    // a `var` operand of a chain end is read by its value, never by the sources of its own row. The walk's other half, reading a met
    // region whose value is published as that value, is measured inert: no row here observes it (the twins p1b-i and p1b-v agree with the
    // base). Each I program was accepted before; x-uqa-o, la-uqa, va-uqa, vc2-uqa, vk2-uqa, vp1b-uqa, lp1b-uqa and r33-uqa are native leaks
    // (a Closure's result held a borrowed element the caller then replaced). Labelled from SPEC before any build's output
    // (artifacts/units/rs-7/attack-p2x/labels.md, rs-7/impl-7f/prep-c1b/r2/labels.md, g2164x/labels.md, g2199/attack/labels.md,
    // g2191/claim-vp1b/attack/labels.md, g2191/{attack-r12,review-b,grid,evidence}/labels.md). Guards: vp1b-v, r06-v, r33-v, lv-v, lv-i (V
    // by a blind label, M's G2191 ruling 34.7) and G1982's clw-i and clw-v (a walk with no end). rv-rc-v and rv-rcg-v are V and rejected
    // here: a `let` slot valued in some cases alone is read as itself, never by its recorded bounds, so a relation required only in its
    // valued cases fails (a named narrowing: owner O-678 naming pending, rs-7 ruling 40; still refused, PLAN G2132).
    [Theory]
    // x-uqa-o
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f<s/T>(y: ref/i32, q: ref/i32, a1: uniq/Array<i32>, z: s/T during m) -> i32\n    s is owner\n    origin a1 outlives q\n    var h: Option<C{x}> = .None\n    let b: (Option<D{u}>, Option<s/(ref/i32 during q) during u.s>) = (.None, .None)\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let two: i32 = 2\n    let five: i32 = 5\n    let v = f(a, two@ref, hh@uniq, five)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // la-uqa
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc g4(x: Option<ref/i32 during q>) -> Option<ref/i32 during q>\n    return x\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // va-uqa
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc g4(x: Option<ref/i32 during q>) -> Option<ref/i32 during q>\n    return x\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var m: Option<D{v}> = .None\n    let g0: Option<ref/(ref/i32 during u.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // vc2-uqa: the call is asked too (DECISIONS Q13, counted)
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc g4(x: Option<ref/i32 during q>, z: ref/i32 during q) -> ref/i32 during q\n    return z\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let t: Option<ref/i32 during u.s> = .None\n    var m = g4(t, y)\n    let e1: Option<ref/(ref/i32 during x.s) during (m and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@t, y)|UnprovenOriginRelation_Kd@w")]
    // vk2-uqa: the call is asked too (DECISIONS Q13, counted)
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc g4(x: Option<ref/i32 during q>, z: ref/i32 during q) -> ref/i32 during q\n    return z\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let k = func (z: ref/i32 during y) -> ref/i32 during (u.s and y) => z\n    var m = k(y)\n    let e1: Option<ref/(ref/i32 during x.s) during (m and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@k(y)|UnprovenOriginRelation_Kd@w")]
    // vp1b-uqa
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc g4(x: Option<ref/i32 during q>) -> Option<ref/i32 during q>\n    return x\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let b2: Option<D{u2}> = b@move\n    var m: Option<D{v}> = .None\n    let g0: Option<ref/(ref/i32 during u2.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u2.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // lp1b-uqa
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc g4(x: Option<ref/i32 during q>) -> Option<ref/i32 during q>\n    return x\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let b2: Option<D{u2}> = b@move\n    let g1: Option<ref/(ref/i32 during a1) during u2.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u2.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // r33-uqa
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    var m: Option<D{v}> = .None\n    let g0: Option<ref/(ref/i32 during vl.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during vl.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // n-ceil-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // n-meet-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32, z: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let g1: Option<ref/(ref/i32 during (a1 and z)) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during (a1 and z)) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w|UnprovenOriginRelation_Kd@w")]
    // p2-ceil-x-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(y: ref/i32, q: ref/i32, a1: ref/i32) -> i32\n    s is owner or ref\n    origin a1 outlives q\n    var h: Option<C{x}> = .None\n    let b: (Option<D{u}>, Option<s/(ref/i32 during q) during u.s>) = (.None, .None)\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // rv-nest-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> i32\n        let k = func [] (z: ref/i32 during x.s) -> i32 => 0\n        return k(w)\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w)")]
    // rv-anc-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32, p: raw/i32) -> i32\n    var h: Option<C{x}> = .None\n    unsafe\n        let u = (*p)@ref\n        let g1: Option<ref/(ref/i32 during a1) during u> = .None\n        let e1: Option<ref/(ref/i32 during x.s) during (u and y)> = .None\n        let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // rv-rcg-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(y: ref/i32, q: ref/i32, a1: ref/i32) -> i32\n    s is owner or ref\n    var h: Option<C{x}> = .None\n    let b: (Option<D{u}>, Option<s/(ref/i32 during q) during u.s>) = (.None, .None)\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: s/i32 during a1) -> s/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // n-callend-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc g5() -> ref/i32 during q\n    return $abort(\"no\")\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let t = g5()\n    let b1: Option<ref/(ref/i32 during a1) during t> = .None\n    let s = g4(.Some(t))\n    let e1: Option<ref/(ref/i32 during x.s) during s> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // vp1b-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let b2: Option<D{u2}> = b@move\n    var m: Option<D{v}> = .None\n    let g0: Option<ref/(ref/i32 during u2.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u2.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // vp1b-i: INVALID, blind .80: v.s leads to no fixed Origin, so (v.s and y) gives x.s nothing
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let b2: Option<D{u2}> = b@move\n    var m: Option<D{v}> = .None\n    let g0: Option<ref/(ref/i32 during u2.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u2.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // r06-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    var m2: Option<D{v2}> = .None\n    let h2: Option<ref/(ref/i32 during vl.s) during v2.s> = .None\n    var m1: Option<D{v1}> = .None\n    let h1: Option<ref/(ref/i32 during v2.s) during v1.s> = .None\n    let ts: Option<ref/i32 during v1.s> = .None\n    let c = func [ts@move] () => g4(ts@move)\n    let s = c@move()\n    let g1: Option<ref/(ref/i32 during a1) during vl.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    return r@follow\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // r06-i: INVALID, blind .77: the same of s
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    var m2: Option<D{v2}> = .None\n    let h2: Option<ref/(ref/i32 during vl.s) during v2.s> = .None\n    var m1: Option<D{v1}> = .None\n    let h1: Option<ref/(ref/i32 during v2.s) during v1.s> = .None\n    let ts: Option<ref/i32 during v1.s> = .None\n    let c = func [ts@move] () => g4(ts@move)\n    let s = c@move()\n    let g1: Option<ref/(ref/i32 during a1) during vl.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    let r = d(y)\n    a1@follow = [7, 8, 9]\n    return r@follow\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // r33-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    var m: Option<D{v}> = .None\n    let g0: Option<ref/(ref/i32 during vl.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during vl.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // r33-i: INVALID, blind .79: the same of v.s
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    var m: Option<D{v}> = .None\n    let g0: Option<ref/(ref/i32 during vl.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during vl.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // lv-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    var m: Option<D{v}> = .None\n    let b: Option<D{u}> = .None\n    var w0: Option<D{v0}> = .None\n    let g00: Option<ref/(ref/i32 during u.s) during v0.s> = .None\n    let b2: Option<D{u2}> = w0@move\n    let g1: Option<ref/(ref/i32 during a1) during u2.s> = .None\n    let g0: Option<ref/(ref/i32 during u2.s) during v.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "")]
    // lv-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    var m: Option<D{v}> = .None\n    let b: Option<D{u}> = .None\n    var w0: Option<D{v0}> = .None\n    let g00: Option<ref/(ref/i32 during u.s) during v0.s> = .None\n    let b2: Option<D{u2}> = w0@move\n    let g1: Option<ref/(ref/i32 during a1) during u2.s> = .None\n    let g0: Option<ref/(ref/i32 during u2.s) during v.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "")]
    // clw-i
    [InlineData("func f(x: ref/i32) -> Option<ref/i32 during static>\n    let g = func [x] ()\n        var o: Option<ref/i32> = .None\n        var w = func [o@uniq, x] () => o@follow = .Some(x)\n        w()\n        return o\n    return g()\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@x)|UnprovenOriginRelation_Kd@g()")]
    // clw-v
    [InlineData("func f(x: ref/i32) -> Option<ref/i32 during x>\n    let g = func [x] ()\n        var o: Option<ref/i32> = .None\n        var w = func [o@uniq, x] () => o@follow = .Some(x)\n        w()\n        return o\n    return g()\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@x)")]
    // call-rest-i: clw-i without its other failure
    [InlineData("func f(x: ref/i32) -> Option<ref/i32 during static>\n    let g = func [x] ()\n        var o: Option<ref/i32> = .None\n        o = .Some(x)\n        return o\n    return g()\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@g()")]
    // call-rest-v: clw-v without its failure
    [InlineData("func f(x: ref/i32) -> Option<ref/i32 during x>\n    let g = func [x] ()\n        var o: Option<ref/i32> = .None\n        o = .Some(x)\n        return o\n    return g()\n\npublic func main() => ()\n", "")]
    // rv-rc-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(y: ref/i32, q: ref/i32, a1: ref/i32) -> i32\n    s is owner or ref\n    origin a1 outlives q\n    var h: Option<C{x}> = .None\n    let b: (Option<D{u}>, Option<s/(ref/i32 during q) during u.s>) = (.None, .None)\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: s/i32 during a1) -> s/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // rv-rcg-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(y: ref/i32, q: ref/i32, a1: ref/i32) -> i32\n    s is owner or ref\n    origin a1 outlives q\n    var h: Option<C{x}> = .None\n    let b: (Option<D{u}>, Option<s/(ref/i32 during q) during u.s>) = (.None, .None)\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (u.s and y)> = .None\n    let d = func [h@move] (w: s/i32 during a1) -> s/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    public void ACallRegionsValueTakesNoLaterBoundOfARegionItMeets(string source, string records)
    {
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 15.3.6 ("a meet once for each choice of its operands"), 15.6.5 ("a meet with an operand that has no choice gives none"; PLAN G2458): a
    // meet end of a `var` region, an operand of which is a region that reads its lower bounds and has no candidate, is no bound of it: what the
    // operand's own chains reach stands in its place, none where they reach none. Labelled from SPEC before any build's output
    // (artifacts/units/g2199/u1/review-r7/labels.md), each the located limit before G2458.
    // - lowv, lowvd (native leaks in the uqa form), t9a-i: v.s gives no choice, so there is no meet and x.s has no candidate (the file labels
    //   lowv-v and lowvd-v are older than that reading); t9a-v: x.s outlives x.s.
    // - r27, r15: x.s is (u.s and y); y outlives it, a1 does not. c33q-ii-v: (a1 and y) is y by the premise, and outlives (z and y); c33q-hop-v:
    //   x.s outlives x.s.
    // - c34, the last four: k.s has upper bounds alone, so m.s has no candidate, and an argument is then not known to outlive the region itself
    //   (15.8.2, the owner's O-824 (A)).
    [Theory]
    // lowv-uqa
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var m: Option<C{v}> = .None\n    let g0: Option<ref/(ref/i32 during u.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // lowvd-uqa
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    var m: Option<C{v}> = .None\n    let g0: Option<ref/(ref/i32 during a1) during v.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    let r = d(a1@follow[0]@ref)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // lowv-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var m: Option<C{v}> = .None\n    let g0: Option<ref/(ref/i32 during u.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // lowvd-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    var m: Option<C{v}> = .None\n    let g0: Option<ref/(ref/i32 during a1) during v.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // lowv-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var m: Option<C{v}> = .None\n    let g0: Option<ref/(ref/i32 during u.s) during v.s> = .None\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // lowvd-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc clobber(a: i32) -> i32\n    var b: i32 = a * 3\n    var c: i32 = b + 1000\n    return b + c\nfunc f(y: ref/i32, a1: uniq/Array<i32>) -> i32\n    var h: Option<C{x}> = .None\n    var m: Option<C{v}> = .None\n    let g0: Option<ref/(ref/i32 during a1) during v.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    let r = d(y)\n    a1@follow = [7, 8, 9]\n    let other: Array<i32> = [4, 5, 6]\n    Console.writeLine(\"in f \\(r@follow) \\(other[0])\")\n    return r@follow\nfunc ownCase(a: ref/i32) -> i32\n    var hh: Array<i32> = [1, 2, 3]\n    let v = f(a, hh@uniq)\n    return v * 1000 + hh[0]\npublic func main()\n    let one: i32 = 1\n    let o = ownCase(one@ref)\n    let x2: i32 = clobber(12)\n    Console.writeLine(\"own \\(o) \\(x2)\")\n", "UnprovenOriginRelation_Kd@w")]
    // t9a-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    var m: Option<C{v}> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let e2: Option<ref/(ref/i32 during x.s) during (v.s and y and z)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // t9a-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    var m: Option<C{v}> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let e2: Option<ref/(ref/i32 during x.s) during (v.s and y and z)> = .None\n    let d = func [h@move] (w: ref/i32 during x.s) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "")]
    // r27-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    let ts: Option<ref/i32 during vl.s> = .None\n    let s = g4(ts)\n    let g1: Option<ref/(ref/i32 during a1) during vl.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // r27-i: INVALID, blind .79: s is read as vl.s, which leads to no fixed Origin
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    let ts: Option<ref/i32 during vl.s> = .None\n    let s = g4(ts)\n    let g1: Option<ref/(ref/i32 during a1) during vl.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // r15-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    let bl: Option<C{w}> = ml@move\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (w.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during a1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // r15-i: INVALID, blind .79: w.s is read as vl.s, which leads to none
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    var ml: Option<C{vl}> = .None\n    let gl: Option<ref/(ref/i32 during vl.s) during u.s> = .None\n    let bl: Option<C{w}> = ml@move\n    let g1: Option<ref/(ref/i32 during a1) during u.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (w.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w")]
    // c33q-ii-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32) -> i32\n    origin a1 outlives y\n    var h: Option<C{x}> = .None\n    var m: Option<C{v}> = .None\n    let g0: Option<ref/(ref/i32 during v.s) during a1> = .None\n    let g2: Option<ref/(ref/i32 during v.s) during z> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "")]
    // c33q-hop-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f(y: ref/i32, z: ref/i32, a1: ref/i32) -> i32\n    var h: Option<C{x}> = .None\n    var m1: Option<C{v1}> = .None\n    var m2: Option<C{v2}> = .None\n    let g: Option<ref/(ref/i32 during v1.s) during v2.s> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (v1.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during x.s) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "")]
    // c34-pn-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n\nfunc k<s/T>(x: ref/i32, hb: C, hy: C, x0: s/T during static) -> i32\n    s is owner or ref\n    let f = func [hb@move, hy@move] (x2: s/T during static)\n        var kk: Option<C{k}> = .None\n        let u1: Option<s/(ref/i32 during hb.s) during k.s> = .None\n        var mm: Option<C{m}> = .None\n        let e1: Option<ref/(ref/i32 during m.s) during (k.s and hy.s)> = .None\n        return func [] (z: ref/i32 during m.s) -> i32 => 0\n    let g = f@move(x0@move)\n    let r = g(x)\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@x)")]
    // c34-pn-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n\nfunc k<s/T>(x: ref/i32, hb: C, hy: C, x0: s/T during static) -> i32\n    s is owner or ref\n    origin x outlives hy.s\n    let f = func [hb@move, hy@move] (x2: s/T during static)\n        var kk: Option<C{k}> = .None\n        let u1: Option<s/(ref/i32 during hb.s) during k.s> = .None\n        var mm: Option<C{m}> = .None\n        let e1: Option<ref/(ref/i32 during m.s) during (k.s and hy.s)> = .None\n        return func [] (z: ref/i32 during m.s) -> i32 => 0\n    let g = f@move(x0@move)\n    let r = g(x)\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@x)")]
    // c34-pu-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n\nfunc k<s/T>(x: ref/i32, ha: C, hb: C, hy: C, x0: s/T during static) -> i32\n    s is owner or ref\n    origin ha.s outlives hb.s\n    origin x outlives hy.s\n    let f = func [ha@move, hb@move, hy@move] (x2: s/T during static)\n        var kk: Option<C{k}> = .None\n        let u0: Option<ref/(ref/i32 during ha.s) during k.s> = .None\n        let u1: Option<s/(ref/i32 during hb.s) during k.s> = .None\n        var mm: Option<C{m}> = .None\n        let e1: Option<ref/(ref/i32 during m.s) during (k.s and hy.s)> = .None\n        return func [] (z: ref/i32 during m.s) -> i32 => 0\n    let g = f@move(x0@move)\n    let r = g(x)\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@x)")]
    // c34-pui-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n\nfunc k<s/T>(x: ref/i32, ha: C, hb: C, hy: C, x0: s/T during static) -> i32\n    s is owner or ref\n    origin ha.s outlives hb.s\n    origin x outlives hy.s\n    let f = func [ha@move, hb@move, hy@move] (x2: s/T during static)\n        var kk: Option<C{k}> = .None\n        let u0: Option<ref/(ref/i32 during ha.s) during k.s> = .None\n        let u1: Option<s/(ref/i32 during hb.s) during k.s> = .None\n        var mm: Option<C{m}> = .None\n        let e1: Option<ref/(ref/i32 during m.s) during (k.s and hy.s)> = .None\n        return func [] (v: uniq/(ref/i32 during m.s)) -> i32 => 0\n    let g = f@move(x0@move)\n    var m0: ref/i32 = x\n    let r = g(m0@uniq)\n    return 0\n\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@m0@uniq)")]
    public void AnOperandWithNoChoiceGivesNoMeet(string source, string records)
    {
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 15.3.6, 8.15.2, 15.2.2 (RS-6a c3-3; PLAN G2191): the other end of a request over several cases is the region's end at the least case, where it is proven,
    // read in each case, to outlive that case's end; else the request has none, and no end of another case stands for it. Labelled from SPEC before any
    // build's output (artifacts/units/rs-6a/c3-3/prep-r24.md, review-f/labels.md, review-1219/labels_d.tsv).
    // - fb: x.s is z where s is owner, and u.s, a `let` region without a candidate, where it is ref; that u.s outlives z is a relation of f, no premise of d.
    // - c33c-xm, c33c-2b: x.s is (ha and y), and (tt and y) where s (or t) is ref; q0 outlives each in its own case, by hq's Type where the binder is ref,
    //   so each case proves it by its own end. Without hq (c33-xm-i, c33r-2b-i) it fails where that binder is ref, without `q0 outlives ha` (c33c-xm-i) where s is
    //   owner, and the record names that case alone.
    [Theory]
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct I {s}\n    public let v: (ref/i32 during s) -> ref/i32 during s\n    public init(v: (ref/i32 during s) -> ref/i32 during s) => self.v = v@move\nfunc f<s/T>(y: ref/i32, z: ref/i32, a1: ref/i32, w1: ref/i32, x0: s/T) -> i32\n    s is owner or ref\n    var h: Option<C{x}> = .None\n    let b: Option<D{u}> = .None\n    let q1: Option<ref/(ref/i32 during u.s) during z> = .None\n    let q2: Option<ref/(ref/i32 during x.s) during z> = .None\n    let q3: Option<s/(ref/i32 during x.s) during u.s> = .None\n    let d = func [h@move] (w: ref/i32 during u.s) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@w: ")] // fb-i (it fails in both cases)
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(q0: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, hq: Option<s/(ref/i32 during q0) during tt>) -> i32\n    s is owner or ref\n    origin tt outlives ha\n    origin q0 outlives ha\n    var kk: Option<C{k}> = .None\n    var h: Option<C{x}> = .None\n    let a0: Option<ref/(ref/i32 during k.s) during ha> = .None\n    let a1: Option<s/(ref/i32 during k.s) during tt> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (k.s and y)> = .None\n    let d = func [h@move] (z: ref/i32 during q0) -> ref/i32 during x.s => z\n    return 0\npublic func main() => ()\n", "")] // c33c-xm-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(q0: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, w0: ref/i32, hq: Option<s/(ref/i32 during q0) during tt>) -> i32\n    s is owner or ref\n    origin tt outlives ha\n    origin q0 outlives w0\n    var kk: Option<C{k}> = .None\n    var h: Option<C{x}> = .None\n    let a0: Option<ref/(ref/i32 during k.s) during ha> = .None\n    let a1: Option<s/(ref/i32 during k.s) during tt> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (k.s and y)> = .None\n    let d = func [h@move] (z: ref/i32 during q0) -> ref/i32 during x.s => z\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@z: Found under the Semantics case s = owner (SPEC 8.15)")] // c33c-xm-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(q0: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    origin tt outlives ha\n    origin q0 outlives ha\n    var kk: Option<C{k}> = .None\n    var h: Option<C{x}> = .None\n    let a0: Option<ref/(ref/i32 during k.s) during ha> = .None\n    let a1: Option<s/(ref/i32 during k.s) during tt> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (k.s and y)> = .None\n    let d = func [h@move] (z: ref/i32 during q0) -> ref/i32 during x.s => z\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@z: Found under the Semantics case s = ref (SPEC 8.15)")] // c33-xm-i
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(q0: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, g1: ref/i32, hq: Option<t/(ref/i32 during q0) during tt>) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin tt outlives ha\n    origin ha outlives g1\n    origin y outlives g1\n    origin q0 outlives ha\n    var kk: Option<C{k}> = .None\n    var h: Option<C{x}> = .None\n    let a0: Option<ref/(ref/i32 during k.s) during ha> = .None\n    let a1: Option<t/(ref/i32 during k.s) during tt> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (k.s and y)> = .None\n    let e2: Option<s/(ref/i32 during x.s) during g1> = .None\n    let d = func [h@move] (z0: ref/i32 during q0) -> ref/i32 during x.s => z0\n    return 0\npublic func main() => ()\n", "")] // c33c-2b-v
    [InlineData("struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T, t/U>(q0: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, g1: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin tt outlives ha\n    origin ha outlives g1\n    origin y outlives g1\n    origin q0 outlives ha\n    var kk: Option<C{k}> = .None\n    var h: Option<C{x}> = .None\n    let a0: Option<ref/(ref/i32 during k.s) during ha> = .None\n    let a1: Option<t/(ref/i32 during k.s) during tt> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (k.s and y)> = .None\n    let e2: Option<s/(ref/i32 during x.s) during g1> = .None\n    let d = func [h@move] (z0: ref/i32 during q0) -> ref/i32 during x.s => z0\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd@z0: Found under the Semantics cases t = ref (SPEC 8.15)")] // c33r-2b-i
    public void ARequestsOtherEndIsItsExactCeilingAlone(string source, string records)
        => Assert.Equal(records, string.Join("|", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code}@{At(source, x.Span)}: {x.Note}")));

    // PLAN G1862 commit 2 (DECISIONS R7-M278; SPEC 10.8, 15.3.6, 7.7.4): a call's expected result is evidence for its callee's Origins
    // on both call forms, a named call and a value call of a Function Item (which keeps its contract, 7.7.4), and a result reverses the
    // bound: the destination `Callback during n` at the result's contravariant slot gives q the upper bound n beside the waiting part's
    // w, so q = (w and n) and every fit holds. Labelled from SPEC before any build's output (artifacts/units/g1862/twins/LABELS.md):
    // vres-n-v, vres-e-v and vres-p-v were rejected before (UnprovenOriginRelation_Kd at the declaration); vres-v and vres-ref-v (the
    // destination `ref/(Callback during n)`, an owner temporary, 10.2.2 item 2) are their guards.
    [Theory]
    // g1862-vres-v
    [InlineData("struct Callback {input}\n    let call: (ref/i32 during input) -> i32\nfunc mk(x: Option<ref/i32 during q>) -> Callback during q\n    return $abort(\"no\")\nfunc k(w: ref/i32, n: ref/i32) -> i32\n    let g = mk\n    let cb: Callback during n = g(.Some(w))\n    return 0\n\n", "")]
    // g1862-vres-ref-v
    [InlineData("struct Callback {input}\n    let call: (ref/i32 during input) -> i32\nfunc mk(x: Option<ref/i32 during q>) -> Callback during q\n    return $abort(\"no\")\nfunc k(w: ref/i32, n: ref/i32) -> i32\n    let g = mk\n    let cb: ref/(Callback during n) = g(.Some(w))\n    return 0\n\n", "")]
    // g1862-vres-n-v
    [InlineData("struct Callback {input}\n    let call: (ref/i32 during input) -> i32\nfunc mk(x: Option<ref/i32 during q>) -> Callback during q\n    return $abort(\"no\")\nfunc k(w: ref/i32, n: ref/i32) -> i32\n    let cb: Callback during n = mk(.Some(w))\n    return 0\n\n", "")]
    // g1862-vres-e-v
    [InlineData("struct Callback {input}\n    let call: (ref/i32 during input) -> i32\nfunc mk(x: ref/i32 during q) -> Callback during q\n    return $abort(\"no\")\nfunc k(w: ref/i32, n: ref/i32) -> i32\n    let g = mk\n    let cb: Callback during n = g(w)\n    return 0\n\n", "")]
    // g1862-vres-p-v
    [InlineData("struct Callback {input}\n    let call: (ref/i32 during input) -> i32\nfunc mk4(x: Option<ref/i32 during q>, y: ref/i32 during q) -> Callback during q\n    return $abort(\"no\")\nfunc k(w: ref/i32, p: ref/i32, n: ref/i32) -> i32\n    let cb: Callback during n = mk4(.Some(w), p)\n    return 0\n\n", "")]
    public void AnExpectedResultBoundsTheCalleesOriginsOnBothCallForms(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // PLAN G1862 commit 3 (DECISIONS R7-M278; SPEC 10.8, 10.8.1, 15.3.6, 15.4.4, 15.6.5): a call's open region with an upper bound
    // recorded at its call is fixed at the call, and a later relation over it is judged against its value, the meet of the call's bounds:
    // `let t = g4(.Some(w))` reads q = w, so `h(v)` at `(ref/i32 during t) -> i32` needs `n outlives w`, Unknown at `v` (bu104), and
    // holds with `v: ref/i32 during w` (bu104-v). A region with no bound at its call stays a local region (DECISIONS BU-104). The forms:
    // a construction's own slot (ctor), an annotated outer region (ann, ann-y), a Borrow of a local (loc), a Closure capture (nest,
    // clo-v) and a callee that is a call's result (callee-v2); each I row beside its V twin. A region its call opened beside its evidence
    // candidate E is fixed there too, E a bound in every case, with every waiting fit in its value (PLAN G1921): adv-contra-j2 and
    // order-nc (artifacts/units/g1862/twins/), w-par, w-var, w-varr (`.Some(p)`, `.Some(b)`, `.Some(b@ref)` with `var b = p` beside p:
    // q = p, n unrelated; artifacts/units/g1921p/p/), fc-ce, fc-cf, fc-nv (g1921p/d2/p/) and G537's 24 c-d-*-wt-n (a waiting part beside
    // a Function value, a generic or a nested argument: artifacts/units/g537/m-consent/p/), each I row with SPEC's record at the use and
    // its V twin. One with only lower bounds (contra-v, contra-late-v) and one whose upper bounds at its call all exist in some cases only
    // (m3a-case-v: q's one bound, the waiting part's o, is the ref case's, so in the owner case q has no candidate, 15.3.6) are not fixed
    // yet: their I twins wait for PLAN G1922; m3a-case, read per case since RS-7f c1b-3 commit 2, is refused (UnprovenOriginRelation_Kd
    // at v). Labelled from SPEC before any build's output (g1862/twins/LABELS.md; the -i and -v suffixes).
    [Theory]
    // adv-contra-j2-v
    [InlineData("func f7(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> ref/i32 during c\n    origin q outlives c\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32, v: ref/i32 during w) -> i32\n    origin p outlives d\n    let t = f7(.Some(w), p, d)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // g1862-bu104
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, v: ref/i32 during n) -> i32\n    let t = g4(.Some(w))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "UnprovenOriginRelation_Kd@v)")]
    // g1862-bu104-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, v: ref/i32 during w) -> i32\n    let t = g4(.Some(w))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // g1862-order-nc-v
    [InlineData("func f(x: Option<ref/i32 during q>, y: ref/i32 during q) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, p: ref/i32, v: ref/i32 during w) -> i32\n    let g = f\n    let t = g(.Some(w), p)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // g1862-ctor
    [InlineData("struct Holder {a}\n    public let x: Option<ref/i32 during a>\n    public init(x: Option<ref/i32 during a>) => self.x = x\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, v: ref/i32 during n) -> i32\n    let t = Holder.init(.Some(w))\n    let h: (ref/i32 during t.a) -> i32 = use1\n    return h(v)\n\n", "UnprovenOriginRelation_Kd@v)")]
    // g1862-ctor-v
    [InlineData("struct Holder {a}\n    public let x: Option<ref/i32 during a>\n    public init(x: Option<ref/i32 during a>) => self.x = x\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, v: ref/i32 during w) -> i32\n    let t = Holder.init(.Some(w))\n    let h: (ref/i32 during t.a) -> i32 = use1\n    return h(v)\n\n", "")]
    // g1862-contra-v
    [InlineData("struct Callback {input}\n    let call: (ref/i32 during input) -> i32\nfunc g6(x: Option<Callback during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(c: Callback during w, v: ref/i32 during w) -> i32\n    let t = g6(.Some(c@move))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // g1862-contra-late-v
    [InlineData("struct Callback {input}\n    let call: (ref/i32 during input) -> i32\nfunc g6(x: Option<Callback during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc k(c: Callback during w, n: ref/i32) -> i32\n    let t = g6(.Some(c@move))\n    let u: ref/i32 during w = t\n    return 0\n\n", "")]
    // m3a-case (RS-7f c1b-3 commit 2: q's one bound is the ref case's o, so where s is ref h(v) needs `n outlives o`: Unknown)
    [InlineData("func g5<s2/U>(a: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: s/T during o, v: ref/i32 during n) -> i32\n    s is owner or ref\n    let t = g5<s/T>(.Some(x@move))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "UnprovenOriginRelation_Kd@v)")]
    // m3a-case-v
    [InlineData("func g5<s2/U>(a: Option<s2/U during q>) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: s/T during o, v: ref/i32 during o) -> i32\n    s is owner or ref\n    let t = g5<s/T>(.Some(x@move))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // g1862-callee-v2
    [InlineData("struct Callback {input}\n    let call: (ref/i32 during input) -> i32\nfunc mk5(x: Option<ref/i32 during q>) -> (ref/i32 during q) -> Callback during q\n    return $abort(\"no\")\nfunc k(w: ref/i32, n: ref/i32) -> i32\n    let cb: Callback during n = mk5(.None)(w)\n    return 0\n\n", "")]
    // g1862-ann
    [InlineData("func pick<s/T>(x: s/T during b) -> ref/i32 during b\n    s is ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, v: ref/i32 during n) -> i32\n    let t = pick(w)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "UnprovenOriginRelation_Kd@v)")]
    // g1862-ann-v
    [InlineData("func pick<s/T>(x: s/T during b) -> ref/i32 during b\n    s is ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, v: ref/i32 during w) -> i32\n    let t = pick(w)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // g1862-ann-y
    [InlineData("func pick3<s/T>(x: s/T during b, y: Option<s/T>) -> s/T\n    s is ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, w2: ref/i32, v: ref/i32 during n) -> i32\n    let t = pick3(w, .Some(w2))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "UnprovenOriginRelation_Kd@v)")]
    // g1862-ann-y-v
    [InlineData("func pick3<s/T>(x: s/T during b, y: Option<s/T>) -> s/T\n    s is ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, w2: ref/i32, v: ref/i32 during w2) -> i32\n    let t = pick3(w, .Some(w2))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // g1862-loc-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(n: ref/i32) -> i32\n    let a: i32 = 1\n    let t = g4(.Some(a@ref))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n\n", "")]
    // g1862-loc-v0
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc k(n: ref/i32) -> i32\n    let a: i32 = 1\n    let t = g4(.Some(a@ref))\n    return 0\n\n", "")]
    // g1862-loc
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(n: ref/i32) -> i32\n    let a: i32 = 1\n    let t = g4(.Some(a@ref))\n    let u: ref/i32 during n = t\n    return 0\n\n", "UnsatisfiedOriginRelation_Kd@t")]
    // g1862-nest
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc k(w: ref/i32, n: ref/i32) -> i32\n    var t = g4(.Some(w))\n    let c = func [t] () -> ref/i32 during n => t\n    return 0\n\n", "UnprovenOriginRelation_Kd@t")]
    // g1862-nest-v
    [InlineData("func g4(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc k(w: ref/i32) -> i32\n    var t = g4(.Some(w))\n    let c = func [t] () -> ref/i32 during w => t\n    return 0\n\n", "")]
    // g1862-clo-v
    [InlineData("func f9(x: Option<ref/i32 during q>, cb: (ref/i32 during q) -> i32) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, v: ref/i32 during w) -> i32\n    let t = f9(.Some(w), func [] (y) -> i32 => use1(y))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "")]
    // adv-contra-j2
    [InlineData("func f7(x: Option<ref/i32 during q>, y: ref/i32 during q, z: ref/i32 during c) -> ref/i32 during c\n    origin q outlives c\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, p: ref/i32, d: ref/i32, v: ref/i32 during n) -> i32\n    origin p outlives d\n    let t = f7(.Some(w), p, d)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "UnprovenOriginRelation_Kd@v)")]
    // g1862-order-nc
    [InlineData("func f(x: Option<ref/i32 during q>, y: ref/i32 during q) -> ref/i32 during q\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(w: ref/i32, p: ref/i32, v: ref/i32 during n) -> i32\n    let g = f\n    let t = g(.Some(w), p)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(v)\n\n", "UnprovenOriginRelation_Kd@v)")]
    // w-par-d-i
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(p, .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // w-par-d-v
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    origin n outlives p\n    let t = g(p, .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // w-par-vc-i
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let fv = g\n    let t = fv(p, .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // w-par-vc-v
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    origin n outlives p\n    let fv = g\n    let t = fv(p, .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // w-var-d-i
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    var b = p\n    let t = g(p, .Some(b))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // w-var-d-v
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    origin n outlives p\n    var b = p\n    let t = g(p, .Some(b))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // w-var-vc-i
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    var b = p\n    let fv = g\n    let t = fv(p, .Some(b))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // w-var-vc-v
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    origin n outlives p\n    var b = p\n    let fv = g\n    let t = fv(p, .Some(b))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // w-varr-d-i
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    var b = p\n    let t = g(p, .Some(b@ref))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // w-varr-d-v
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    origin n outlives p\n    var b = p\n    let t = g(p, .Some(b@ref))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // w-varr-vc-i
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    var b = p\n    let fv = g\n    let t = fv(p, .Some(b@ref))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // w-varr-vc-v
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    origin n outlives p\n    var b = p\n    let fv = g\n    let t = fv(p, .Some(b@ref))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // fc-ce-d-i
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t1 = g(p, .Some(p))\n    let t = g(t1, .Some(t1))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // fc-ce-d-v
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    origin n outlives p\n    let t1 = g(p, .Some(p))\n    let t = g(t1, .Some(t1))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // fc-cf-d-i
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    var b = p\n    let t1 = g(p, .Some(b))\n    let t = g(t1, .Some(t1))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // fc-cf-d-v
    [InlineData("func g(x: ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    origin n outlives p\n    var b = p\n    let t1 = g(p, .Some(b))\n    let t = g(t1, .Some(t1))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // fc-nv-vc-i
    [InlineData("func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, z2: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    var lv: s/i32 = z@move\n    let fv = g5<s/i32>\n    let t = fv(.Some(p), lv@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // fc-nv-vc-v
    [InlineData("func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, z2: s/i32 during m, n: ref/i32) -> i32\n    s is owner or ref\n    origin n outlives p\n    var lv: s/i32 = z@move\n    let fv = g5<s/i32>\n    let t = fv(.Some(p), lv@move)\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "")]
    // c-d-fi-root-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: () -> ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(one, .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-fi-root-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: () -> ref/i32 during q, w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(one, .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-fi-tup-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: (() -> ref/i32 during q, i32), w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g((one, 1), .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-fi-tup-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: (() -> ref/i32 during q, i32), w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g((one, 1), .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-fi-nest-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: ((i32, () -> ref/i32 during q), i32), w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(((1, one), 2), .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-fi-nest-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: ((i32, () -> ref/i32 during q), i32), w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(((1, one), 2), .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-gi-root-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: () -> ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(oneT<i32>, .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-gi-root-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: () -> ref/i32 during q, w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(oneT<i32>, .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-gi-tup-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: (() -> ref/i32 during q, i32), w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g((oneT<i32>, 1), .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-gi-tup-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: (() -> ref/i32 during q, i32), w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g((oneT<i32>, 1), .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-gi-nest-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: ((i32, () -> ref/i32 during q), i32), w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(((1, oneT<i32>), 2), .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-gi-nest-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: ((i32, () -> ref/i32 during q), i32), w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let t = g(((1, oneT<i32>), 2), .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-nf-root-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: () -> ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    func onep() -> ref/i32 during p => $abort(\"no\")\n    let t = g(onep, .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-nf-root-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: () -> ref/i32 during q, w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    func onep() -> ref/i32 during p => $abort(\"no\")\n    let t = g(onep, .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-nf-tup-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: (() -> ref/i32 during q, i32), w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    func onep() -> ref/i32 during p => $abort(\"no\")\n    let t = g((onep, 1), .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-nf-tup-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: (() -> ref/i32 during q, i32), w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    func onep() -> ref/i32 during p => $abort(\"no\")\n    let t = g((onep, 1), .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-nf-nest-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: ((i32, () -> ref/i32 during q), i32), w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    func onep() -> ref/i32 during p => $abort(\"no\")\n    let t = g(((1, onep), 2), .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-nf-nest-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: ((i32, () -> ref/i32 during q), i32), w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    func onep() -> ref/i32 during p => $abort(\"no\")\n    let t = g(((1, onep), 2), .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-cl-root-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: () -> ref/i32 during q, w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let c = func [] () -> ref/i32 during static => $abort(\"no\")\n    let t = g(c, .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-cl-root-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: () -> ref/i32 during q, w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let c = func [] () -> ref/i32 during static => $abort(\"no\")\n    let t = g(c, .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-cl-tup-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: (() -> ref/i32 during q, i32), w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let c = func [] () -> ref/i32 during static => $abort(\"no\")\n    let t = g((c, 1), .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-cl-tup-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: (() -> ref/i32 during q, i32), w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let c = func [] () -> ref/i32 during static => $abort(\"no\")\n    let t = g((c, 1), .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-cl-nest-wt-n-fn-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: ((i32, () -> ref/i32 during q), i32), w: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let c = func [] () -> ref/i32 during static => $abort(\"no\")\n    let t = g(((1, c), 2), .Some(p))\n    let h: (ref/i32 during t) -> i32 = use1\n    return h(n)\n", "UnprovenOriginRelation_Kd@n)")]
    // c-d-cl-nest-wt-n-res-i
    [InlineData("func one() -> ref/i32 during static => $abort(\"no\")\nfunc oneT<T>() -> ref/T during static => $abort(\"no\")\nfunc use1(y: ref/i32) -> i32 => 0\nfunc g(x: ((i32, () -> ref/i32 during q), i32), w: Option<ref/i32 during q>) -> (ref/i32 during q) -> i32 => $abort(\"no\")\nfunc k(p: ref/i32, n: ref/i32) -> i32\n    let c = func [] () -> ref/i32 during static => $abort(\"no\")\n    let t = g(((1, c), 2), .Some(p))\n    return t(n)\n", "UnprovenOriginRelation_Kd@n)")]
    public void ACallRegionBoundedAtItsCallIsFixedThere(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // PLAN G2000 (DECISIONS R7-M315; SPEC 10.8, 15.3.6): each Origin of a generic call's Type argument is a variable that every binding
    // bounds, so its covariant candidate is the meet of all of them, whatever region another call opened they hold: T here is
    // `(p and n and q)`, and a Closure that returns it during m needs `q outlives m`, Unknown at the use. Accepted before (fail-first on
    // a360d8ee6): a position whose every binding was such a meet took no variable, T kept the first argument's Origin and q was lost, so a
    // function returned a borrow of q's dead storage. Closed where every binding of the slot is covariant and the slot step opens it.
    // -i: q unrelated to m; -v and -r, its valid twins: `q outlives m`, or T only read in its own body. The joined value as two arguments,
    // a waiting argument, a struct's Origin, a constructor's, a Case's, a pair slot's and a raw borrow's; fnres-v, its T a Function Type
    // with the meet at its result, was the located limit. The guards cov2-v to pc2-v join two regions of one value, at a covariant, an
    // invariant and a contravariant T, the last two through the parameter's own Type too. An invariant T whose two bindings differ
    // (inv-i, PLAN G2006) fails at the second one, as r is read as its candidate p (DECISIONS R7-M302); inv-v, its twin: `origin q == n`.
    // Some rows state SPEC's records in forms rejected at the argument that does not fit the T kept at one argument (PLAN G1921);
    // recv-i and copy-i stay Explicit until PLAN G2006 closes, the others run: a contravariant or invariant T (conc-i, red3-i), a Case construction's waiting payload (enuw-i; PLAN G2007), a T that the
    // receiver fixes (recv-i), one that a written callback header binds too (key-i) and a waiting argument beside a Constraint that reads T
    // (copy-i).
    [Theory]
    // g2000-two-i
    [InlineData(JoinCall + JoinRegion + "    let k = pick(both(t, n), both(t, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    // g2000-two-v
    [InlineData(JoinCall + "    origin q outlives m\n" + JoinRegion + "    let k = pick(both(t, n), both(t, q))\n" + JoinUse, "")]
    // g2000-two-r
    [InlineData(JoinCall + JoinRegion + "    let k = pick(both(t, n), both(t, q))\n    let v: i32 = k@follow\n    return m\n", "")]
    // g2000-inl-i
    [InlineData(JoinCall + JoinRegion + "    let k = pick(both(j1(p, .None), n), both(j1(p, .None), q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    // g2000-waits-i
    [InlineData(JoinCall + JoinRegion + "    let k = pickw(both(t, n), n, .Some(both(t, q)))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    // g2000-waits-v
    [InlineData(JoinCall + "    origin q outlives m\n" + JoinRegion + "    let k = pickw(both(t, n), n, .Some(both(t, q)))\n" + JoinUse, "")]
    // g2000-waits-r
    [InlineData(JoinCall + JoinRegion + "    let k = pickw(both(t, n), n, .Some(both(t, q)))\n    let v: i32 = k@follow\n    return m\n", "")]
    // g2000-waitq-i
    [InlineData(JoinCall + JoinRegion + "    let k = pickw(both(t, n), both(t, n), .Some(q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    // g2000-str-i
    [InlineData("struct W {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" + JoinCall + JoinRegion + "    let k = pick(W.init(v: both(t, n)), W.init(v: both(t, q)))\n    let g = func [k@move] () -> ref/i32 during m => k.v\n    return g()\n", "UnprovenOriginRelation_Kd@k.v")]
    // g2000-ctorw-i
    [InlineData("struct C2<T>\n    public let x: T\n    public let y: Option<T>\n    public init(x: T, y: Option<T>)\n        self.x = x@move\n        self.y = y@move\n" + JoinCall + JoinRegion + "    let k = C2.init(both(t, n), .Some(both(t, q)))\n    let g = func [k@move] () -> ref/i32 during m => k.x\n    return g()\n", "UnprovenOriginRelation_Kd@k.x")]
    // g2000-enu-i
    [InlineData("enum E2<T>\n    Both(T, T)\n" + JoinCall + JoinRegion + "    let k = E2.Both(both(t, n), both(t, q))\n    let g = func [k@move] () -> ref/i32 during m\n        return match k\n            .Both(let a, let b) => b\n    return g()\n", "UnprovenOriginRelation_Kd@b")]
    // g2000-pair-i
    [InlineData("func pp<s/T>(x: s/T, y: s/T) -> s/T => y@move\n" + JoinCall + JoinRegion + "    let k = pp(both(t, n), both(t, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    // g2000-rawd-i
    [InlineData(JoinCallees + "func r(o: raw/i32, o2: raw/i32, q: ref/i32, n: ref/i32, m: ref/i32) -> ref/i32 during m\n    origin n outlives m\n    unsafe\n        let a = (*o)@ref\n        let k = pick(both(a, n), both(a, q))\n        return k\n", "UnprovenOriginRelation_Kd@k")]
    // g2000-waitraw-i (no record at `both(a, q)`: q is an operand of T, so that fit holds)
    [InlineData(JoinCallees + "func r(o: raw/i32, o2: raw/i32, q: ref/i32, n: ref/i32, m: ref/i32) -> ref/i32 during m\n    origin n outlives m\n    unsafe\n        let a = (*o)@ref\n        let k = pickw(both(a, n), n, .Some(both(a, q)))\n        return k\n", "UnprovenOriginRelation_Kd@k")]
    // g2000-fnres-v
    [InlineData("func mkf(x: ref/i32 during o) -> (() -> ref/i32 during o) => $abort(\"no\")\n" + JoinCall + "    origin q outlives m\n" + JoinRegion + "    let j = pick(mkf(both(t, n)), mkf(both(t, q)))\n    let g = func [j@move] () -> ref/i32 during m => j()\n    return g()\n", "")]
    // g2000-fnres-i
    [InlineData("func mkf(x: ref/i32 during o) -> (() -> ref/i32 during o) => $abort(\"no\")\n" + JoinCall + JoinRegion + "    let j = pick(mkf(both(t, n)), mkf(both(t, q)))\n    let g = func [j@move] () -> ref/i32 during m => j()\n    return g()\n", "UnprovenOriginRelation_Kd@j()")]
    // g2000-cov2-v
    [InlineData(JoinCall + JoinRegion + "    let u = j1(p, .None)\n    let k = pick(t, u)\n" + JoinUse, "")]
    // g2000-inv2-v
    [InlineData("struct Iv<T>\n    let f: Option<(T) -> T>\n    public init(x: T) => self.f = .None\n" + JoinCall + JoinRegion + "    let u = j1(p, .None)\n    let k = pick(Iv.init(t), Iv.init(u))\n    return m\n", "")]
    // g2000-conc2-v
    [InlineData(JoinCv + JoinCall + JoinRegion + "    let u = j1(p, .None)\n    let k = pick(Cv.init(t), Cv.init(u))\n    let g = func [k@move] (y: ref/i32 during p) -> i32 => k.give(y)\n    let v = g(p)\n    return m\n", "")]
    // g2000-conc2m-v
    [InlineData(JoinCv + JoinCall + "    origin n outlives p\n" + JoinRegion + "    let u = j1(p, .None)\n    let k = pick(Cv.init(both(t, n)), Cv.init(both(u, n)))\n    let g = func [k@move] (y: ref/i32 during p) -> i32 => k.give(y)\n    let v = g(p)\n    return m\n", "")]
    // g2000-pc2-v
    [InlineData(JoinCv + "func pickc<T>(x: Cv<T>, y: Cv<T>) -> Cv<T> => y@move\n" + JoinCall + JoinRegion + "    let u = j1(p, .None)\n    let k = pickc(Cv.init(t), Cv.init(u))\n    let g = func [k@move] (y: ref/i32 during p) -> i32 => k.give(y)\n    let v = g(p)\n    return m\n", "")]
    // g2000-inv-i (PLAN G2006)
    [InlineData("struct Iv<T>\n    let f: Option<(T) -> T>\n    public init(x: T) => self.f = .None\n" + JoinCall + JoinRegion + "    let k = pick(Iv.init(both(t, n)), Iv.init(both(t, q)))\n    return m\n", "UnprovenOriginRelation_Kd@Iv.init(both(t, q)))|UnprovenOriginRelation_Kd@Iv.init(both(t, q)))")]
    // g2000-inv-v
    [InlineData("struct Iv<T>\n    let f: Option<(T) -> T>\n    public init(x: T) => self.f = .None\n" + JoinCall + "    origin q == n\n" + JoinRegion + "    let k = pick(Iv.init(both(t, n)), Iv.init(both(t, q)))\n    return m\n", "")]
    // g2000-conc-i (PLAN G2006)
    [InlineData(JoinCv + JoinCall + JoinRegion + "    let k = pick(Cv.init(both(t, n)), Cv.init(both(t, q)))\n    let g = func [k@move] (y: ref/i32 during n) -> i32 => k.give(y)\n    let v = g(n)\n    return m\n", "UnprovenOriginRelation_Kd@k.give(y)")]
    // g2000-red3-i (PLAN G2006)
    [InlineData("func red3<T>(x: T, y: T, f: (T, T) -> T) -> T => f(x@move, y@move)\n" + JoinCall + JoinRegion + "    let k = red3(both(t, n), both(t, q), both)\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    // g2000-enuw-i (PLAN G2007)
    [InlineData("enum E3<T>\n    Both(T, Option<T>)\n" + JoinCall + JoinRegion + "    let k = E3.Both(both(t, n), .Some(both(t, q)))\n    let g = func [k@move] () -> ref/i32 during m\n        return match k\n            .Both(let a, _) => a\n    return g()\n", "UnprovenOriginRelation_Kd@a")]
    // g2000-recv-i (PLAN G2006)
    [InlineData("struct Bx<T>\n    T is Copy\n    public let v: T\n    public init(v: T) => self.v = v\n    public func alt(self: ref/Self, o: T) -> T => o\n" + JoinCall + JoinRegion + "    let b = Bx.init(both(t, n))\n    let k = b.alt(both(t, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k", Explicit = true)] // PLAN G2006
    // g2000-key-i (PLAN G2006)
    [InlineData("func thi<T>(x: T, g: (T) -> i32, y: T) -> T => y@move\n" + JoinCall + JoinRegion + "    let k = thi(both(t, n), func (x: ref/i32) -> i32 => x@follow, both(t, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    // g2000-copy-i (PLAN G2006)
    [InlineData("func wc<T>(x: Option<T>, y: T) -> T\n    T is Copy\n    return y\n" + JoinCall + JoinRegion + "    let k = wc(.Some(both(t, q)), both(t, n))\n" + JoinUse, "UnprovenOriginRelation_Kd@k", Explicit = true)] // PLAN G2006
    // PLAN G2000 with RS-F4 (F's ruling 12, G2000's consent C1): t, g5's region with a limit only `s is ref` has, met by value with n and q;
    // RS-F4 alone rejected the -v forms (c01, e01 to e03, e05, e06, e10), each -i keeps one record at k (c01b-i: one, two before)
    [InlineData(JoinG5 + "    origin l outlives m\n    origin q outlives m\n" + JoinG5Region + "    let k = pick(both(t, n), both(t, q))\n" + JoinUse, "")]
    [InlineData(JoinG5 + "    origin l outlives m\n" + JoinG5Region + "    let k = pick(both(t, n), both(t, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    [InlineData(JoinG5 + "    origin q outlives m\n" + JoinG5Region + "    let k = pick(both(t, n), both(t, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    [InlineData("func pick3<T>(x: T, y: T, z: T) -> T => z@move\n" + JoinG5 + "    origin l outlives m\n    origin q outlives m\n" + JoinG5Region + "    let k = pick3(t, both(t, n), both(t, q))\n" + JoinUse, "")]
    [InlineData("func pick3<T>(x: T, y: T, z: T) -> T => z@move\n" + JoinG5 + "    origin l outlives m\n" + JoinG5Region + "    let k = pick3(t, both(t, n), both(t, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    [InlineData("func some<T>(x: T) -> Option<T> => .Some(x@move)\nfunc orElse<T>(x: Option<T>, y: T) -> T => y@move\n" + JoinG5 + "    origin l outlives m\n    origin q outlives m\n" + JoinG5Region + "    let k = orElse(some(both(t, n)), both(t, q))\n" + JoinUse, "")]
    [InlineData("func some<T>(x: T) -> Option<T> => .Some(x@move)\nfunc orElse<T>(x: Option<T>, y: T) -> T => y@move\n" + JoinG5 + "    origin l outlives m\n" + JoinG5Region + "    let k = orElse(some(both(t, n)), both(t, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    [InlineData(JoinG5 + "    origin l outlives m\n    origin q outlives m\n" + JoinG5Region + "    let k = pick(both(t, q), both(t, n))\n" + JoinUse, "")]
    [InlineData(JoinG5 + "    origin l outlives m\n" + JoinG5Region + "    let k = pick(both(t, q), both(t, n))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    [InlineData(JoinG5 + "    origin l outlives m\n    origin q outlives m\n" + JoinG5Region + "    let u = g5<s/i32>(.Some(n), y@move)\n    let k = pick(both(t, n), both(u, q))\n" + JoinUse, "")]
    [InlineData(JoinG5 + "    origin l outlives m\n" + JoinG5Region + "    let u = g5<s/i32>(.Some(n), y@move)\n    let k = pick(both(t, n), both(u, q))\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    [InlineData("struct Rel {a, b}\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n" + JoinG5 + "    origin l outlives m\n    origin q outlives m\n" + JoinG5Region + "    let r = pick(Rel.init(v: both(t, n), w: both(t, n)), Rel.init(v: both(t, q), w: both(t, q)))\n    let k = r.w\n" + JoinUse, "")]
    [InlineData("struct Rel {a, b}\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n" + JoinG5 + "    origin l outlives m\n" + JoinG5Region + "    let r = pick(Rel.init(v: both(t, n), w: both(t, n)), Rel.init(v: both(t, q), w: both(t, q)))\n    let k = r.w\n" + JoinUse, "UnprovenOriginRelation_Kd@k")]
    [InlineData(JoinG5 + "    origin l outlives m\n" + JoinG5Region + "    let k = pickw(both(t, n), both(t, q), .Some(t))\n    let v: i32 = k@follow\n    return m\n", "")]
    public void AGenericCallMeetsEveryBindingThatHoldsAnotherCallsRegion(string body, string records)
    {
        var source = body + Main;
        var check = DiagnosticCorpus.Check(source);
        Assert.Equal(records, string.Join("|", check.Diagnostics.Select(x => x.Code + "@" + At(source, x.Span))));
    }

    // SPEC 8.1.1, 8.1.2, 15.6.4 (PLAN G2467): an owner layer has no outer Origin, so under the caller's `t is owner` the callee's
    // `t/(ref/i64 during c) during b` at the caller's t is `ref/i64 during c`: c relates the argument and the result, b nothing.
    [Theory]
    [InlineData("lk-nx-v", "struct G<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func nx(self: ref/Self, x: t/(ref/i64 during c) during b) -> t/(ref/i64 during c) during b => x@move\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q>, z: ref/i64 during d) -> ref/i64 during d\n        t is owner\n        let s: ref/i64 = z\n        return h.nx(s@ref)@follow\n", "clean")] // V: another instance's member, which borrows: the caller's `ref/(ref/i64)` is its two layers
    [InlineData("lk-id-i", "struct G<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func id(self: ref/Self, x: t/i64 during b) -> t/i64 during b => x@move\n    public func go(self: ref/Self, h: ref/G<ref/i32 during q>, z: ref/i64 during d) -> ref/i64 during d\n        t is owner\n        let n: i64 = 7\n        return h.id(n@ref)\n", "1*UnsatisfiedOriginRelation_Kd")] // I: the result is n's
    [InlineData("me-v", "struct S<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func inn(self: ref/Self, x: t/(ref/i64 during c) during b) -> t/(ref/i64 during c) during b => x@move\n    public func f(self: ref/Self, x: ref/i64 during p, z: ref/i64 during q) -> ref/i64 during p\n        t is owner\n        return self.inn(x)\n", "clean")] // V, fail-first: its own instance, where the layer is `ref/i64 during p`
    [InlineData("me-i", "struct S<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func inn(self: ref/Self, x: t/(ref/i64 during c) during b) -> t/(ref/i64 during c) during b => x@move\n    public func f(self: ref/Self, x: ref/i64 during p, z: ref/i64 during q) -> ref/i64 during q\n        t is owner\n        return self.inn(x)\n", "1*UnprovenOriginRelation_Kd")] // I: p is not q
    [InlineData("in-S-exp-v", "group M\n    public func g<s/T>(x: s/(ref/i32 during c) during b, k: s/T, y: ref/i32 during b) -> ref/i32 during c\n        s is owner or ref\n        return x@follow\nstruct S<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func f(self: ref/Self, x: ref/i32 during p, k: t/Y, y: ref/i32 during q) -> ref/i32 during p\n        t is owner\n        return M.g<t/Y>(x, k@move, y)\n", "clean")] // V, fail-first
    [InlineData("in-S-exp-i", "group M\n    public func g<s/T>(x: s/(ref/i32 during c) during b, k: s/T, y: ref/i32 during b) -> ref/i32 during c\n        s is owner or ref\n        return x@follow\nstruct S<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    public func f(self: ref/Self, x: ref/i32 during p, k: t/Y, y: ref/i32 during q) -> ref/i32 during q\n        t is owner\n        return M.g<t/Y>(x, k@move, y)\n", "1*UnprovenOriginRelation_Kd")] // I
    public void AnOwnerLayersOuterOriginRelatesNothing(string id, string program, string records)
        => Assert.Equal((id, records), (id, DiagnosticCorpus.RecordProfile(program)));

    // SPEC 8.1.1, 8.15.2 (PLAN G2467): under `t is owner` a pair slot's argument `t/V` is V, so the slot splits at V: `s/T during a` of
    // `F<t/(ref/i32 during c)>` is `ref/i32 during a` and lends for a alone, wherever the part is read, `s/i64` borrows as V does, and T is
    // V's own target in every relation that the Type's formation or its conformance states.
    [Theory]
    [InlineData("field", PairField + "func get<t/Y>(p: F<t/(ref/i32 during c)>{x}, k: t/Y) -> t/(ref/i32 during @@)\n    t is owner\n    return p.v@move\n", "x.a", "c", "p.v@move")]
    [InlineData("uniq", "struct F<s/T> {a}\n    s is owner or uniq\n    public let v: s/T during a\n    public init(v: s/T during a) => self.v = v@move\nfunc get<t/Y>(p: F<t/(uniq/i32 during c)>{x}, k: t/Y) -> t/(uniq/i32 during @@)\n    t is owner\n    return p.v@move\n", "x.a", "c", "p.v@move")]
    [InlineData("two", PairField + "func get<t/Y, u/Z>(p: F<t/(u/Z during c)>{x}, k: t/Y, j: u/Z during e) -> t/(u/Z during @@)\n    t is owner\n    u is ref\n    return p.v@move\n", "x.a", "c", "p.v@move")]
    [InlineData("nested", PairField + "struct N<s/T> {a}\n    s is owner or ref\n    public let f: F<s/T>{n}\n        origin n.a == a\n    public init(f: F<s/T>{n})\n        origin n.a == a\n        self.f = f@move\nfunc get<t/Y>(p: N<t/(ref/i32 during c)>{x}, k: t/Y) -> t/(ref/i32 during @@)\n    t is owner\n    return p.f.v@move\n", "x.a", "c", "p.f.v@move")]
    [InlineData("payload", "enum E<s/T> {a}\n    s is owner or ref\n    Some(s/T during a)\n    Empty\nfunc get<t/Y>(p: E<t/(ref/i32 during c)>{x}, w: t/(ref/i32 during @@), k: t/Y) -> t/(ref/i32 during @@)\n    t is owner\n    match p\n        .Some(let v) => return v@follow\n        .Empty => return w@move\n", "x.a", "c", "v@follow")]
    [InlineData("call", PairField + "func opened<s/T>(p: F<s/T>{x}) -> s/T during x.a\n    s is owner or ref\n    return p.v@move\nfunc get<t/Y>(p: F<t/(ref/i32 during c)>{x}, k: t/Y) -> t/(ref/i32 during @@)\n    t is owner\n    return opened(p@move)\n", "x.a", "c", "opened(p@move)")]
    [InlineData("lent", PairField + "func give<s/T>(p: ref/F<s/T>{x}) -> s/T during x.a\n    s is ref\n    return p.v\nfunc get<t/Y>(p: ref/F<t/(ref/i32 during c)>{x}, k: t/Y) -> ref/i32 during @@\n    t is owner\n    return give(p)\n", "x.a", "c", "give(p)")]
    [InlineData("item", PairField + "func m<t/Y>(p: F<t/(ref/i32 during c)>{x}, k: t/Y) -> t/(ref/i32 during x.a)\n    t is owner\n    return p.v\nfunc get(p: F<ref/i32 during c>{x}) -> ref/i32 during @@\n    let f = m<i32>\n    return f(p@move, 5)\n", "x.a", "c", "f(p@move, 5)")]
    [InlineData("write", PairField + "func put<t/Y>(p: F<t/(ref/i32 during c)>{x}, o: uniq/(ref/i32 during @@) during m, k: t/Y) -> ()\n    t is owner\n    o@follow = p.v@move\n", "x.a", "c", "p.v@move")]
    [InlineData("member", PairField + "contract Get\n    func get(self: ref/Self) -> i32\nstruct G<t/Y>\n    t is owner or ref\n    public let y: t/Y\n    public init(y: t/Y) => self.y = y@move\n    Self is Get when t is owner\n        public func get(self: ref/Self) -> i32 => 5\n        public func far(self: ref/Self, p: F<t/(ref/i32 during c)>{x}) -> ref/i32 during @@ => p.v\n", "x.a", "c", "p.v")]
    [InlineData("other-target", "struct M<s/T> {a}\n    s is ref\n    public let n: s/i64 during a\n    public let v: s/T during a\n    public init(n: s/i64 during a, v: s/T during a)\n        self.n = n@move\n        self.v = v@move\nfunc get<t/Y>(p: M<t/(ref/i32 during c)>{x}, k: t/Y) -> ref/i64 during @@\n    t is owner\n    return p.n\n", "x.a", "c", "p.n")]
    [InlineData("formation", "struct H<t/X>\n    t is ref or uniq\n    public var y: Option<ref/X during static>\n    public init() => self.y = .None\nfunc mk<s/T>(z: s/T, w: ref/i32 during o) -> (Option<H<s/(ref/i32 during o)>>, ref/i32 during o) -> ref/i32 during @@\n    s is owner\n    T is Owned\n    return func [] (d, v) => v\n", "o", "static", "v")]
    [InlineData("condition", "contract Peek\n    associate Item\nstruct H<t/X>\n    t is ref or uniq\n    Self is Peek\n    associate Peek.Item is Option<t/Option<X> during static>\n    public var y: Option<t/X>\n    public init() => self.y = .None\nstruct W<M>\n    M is Peek\n    public var m: Option<M>\n    public init() => self.m = .None\nfunc mk<s/T>(z: s/T, w: ref/i32 during o) -> (Option<W<H<s/(ref/i32 during o)>>>, ref/i32 during o) -> ref/i32 during @@\n    s is owner\n    T is Owned\n    return func [] (d, v) => v\n", "o", "static", "v")]
    public void APairSlotSplitsAtAnOwnerLayersTarget(string id, string program, string lent, string claimed, string at)
    {
        Assert.Equal((id, "clean"), (id, DiagnosticCorpus.RecordProfile(program.Replace("@@", lent, StringComparison.Ordinal))));
        var leak = program.Replace("@@", claimed, StringComparison.Ordinal) + Main;
        Assert.Equal((id, "UnprovenOriginRelation_Kd " + at), (id, string.Join("; ", DiagnosticCorpus.Check(leak).Diagnostics.Select(x => $"{x.Code} {leak.Substring(x.Span!.Value.Start, x.Span.Value.Length)}"))));
    }

    private static string LiteralAt(string parameter, string call, string stored)
        => $"func run({parameter.Replace("@", $"(Option<ref/(ref/i32 during {stored}) during v>) -> i32", StringComparison.Ordinal)}, x: ref/i32 during u, y: ref/i32 during v) -> i32 => 0\n" +
            $"func k(a: ref/i32, b: ref/i32) -> i32\n{(call[0] == 'h' ? "    let h = run\n" : string.Empty)}    return {call}\n";

    private static string LiteralProof(string input)
        => "func need<F, G>(f: F, g: G) -> i32\n    F is Callable<(G) -> i32>\n    return f(g@move)\n" +
            $"func k(a: ref/i32, b: ref/i32) -> i32\n    let h = func [] ({input}g: Option<ref/(ref/i32 during static) during b>) -> i32\n        return need({Literal}, g@move)\n    return 0\n";

    private static string LiteralRegion(string clause)
        => "struct D {a, b}\n    origin a outlives b\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public init(x: ref/i32 during a, y: ref/i32 during b)\n        self.x = x\n        self.y = y\n" +
            "func k(p: ref/i32 during c, q: ref/i32 during b, z: ref/i32 during a) -> ref/i32 during b\n    origin c outlives b\n" + clause +
            "    var t = D.init(p, q)\n    let f: (Option<ref/(ref/i32 during static) during t.b>) -> i32 = func [] (u: Option<ref/(ref/i32 during a) during t.b>) -> i32 => 0\n    return t.y\n";

    private static string ContravariantLet(string clause)
        => "func outer(v: ref/i32 during b, o: ref/i32, e: ref/i32) -> i32\n    origin e outlives o\n" + clause +
            "    let f: (C<ref/(ref/i32 during b) during o>, ref/i32 during b, uniq/(ref/i32 during e)) -> () = put\n    return 0\n";

    private static string ContravariantSlot(string clause)
        => "func pick<T>(f: (T) -> i32, s: ref/C<T>) -> Option<T> => .None\nfunc outer(s: ref/C<ref/(ref/i32 during b) during o>, e: ref/i32)\n    origin e outlives o\n" + clause +
            "    let w = pick(func [] (p: ref/(ref/i32 during b) during e) -> i32 => 0, s)\n";

    private static string ContravariantConformance(string clause)
        => "struct C<T>\n    public let call: (T) -> i32\ncontract Put\n    func put(h: C<ref/(ref/i32 during b) during o>, w: ref/i32 during b, y: uniq/(ref/i32 during e))\n        origin e outlives o\n" + clause +
            "struct S\n    Self is Put\n    public func put(h: C<ref/(ref/i32 during b) during x>, w: ref/i32 during b, y: uniq/(ref/i32 during x))\n        y@follow = w\n";

    private static string LiteralCall(string waiting) => $"return run(func [] (w: Option<ref/(ref/i32 during a) during e>) -> i32 => 0, {waiting}, a, b)";

    private static string LiteralArgument(string body, string waiting)
        => "func run(g: (Option<ref/(ref/i32 during u) during v>) -> i32, o: Option<ref/i32 during v>, x: ref/i32 during u, y: ref/i32 during v) -> i32 => 0\n" +
            $"func k(a: ref/i32, b: ref/i32, d: ref/i32, e: ref/i32) -> i32\n{body}    {LiteralCall(waiting)}\n";

    // LiteralArguments' result-v, whose literal takes `count` more inputs, each a Function Type of its own, and then a meet at its shorter end.
    private static string ResultAfterSignatures(int count)
    {
        return $"func run(g: (Option<ref/(ref/i32 during u) during v>, {Signatures(string.Empty, "u", "v")}ref/i32 during t) -> Option<ref/(ref/i32 during u) during v>, x: ref/i32 during u, y: ref/i32 during v, z: ref/i32 during t) -> i32 => 0\n" +
            "func k(a: ref/i32, b: ref/i32, c: ref/i32) -> i32\n    origin c outlives a\n" +
            $"    return run(func [] (w: Option<ref/(ref/i32 during a) during b>, {Signatures("h", "a", "b")}m: ref/i32 during (a and b)) => w, a, b, c)\n";

        string Signatures(string name, string inner, string outer)
            => string.Concat(Enumerable.Range(1, count).Select(i => $"{(name.Length == 0 ? name : $"{name}{i}: ")}(ref/(ref/[{i} of i64] during {inner}) during {outer}) -> i32, "));
    }

    // The source from a span's start to the end of its line, at most 20 characters.
    private static string At(string source, SourceSpan? span)
    {
        var start = span?.Start ?? 0;
        var end = source.IndexOf('\n', start);
        return span is null ? string.Empty : source[start..Math.Min(end < 0 ? source.Length : end, start + 20)];
    }

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
