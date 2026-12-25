// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 15.6.1, 15.6.4 step 3: the Types that a call instantiates are well formed at the call, a value call of a Function Item (PLAN G2226) and a
// projection that the call binds (PLAN G2227), the owned atom it holds (PLAN G2863) and a Function Type that it infers (PLAN G3121) included.
public partial class ResultPremiseTest
{
    // A value that a leak would read after its drop.
    internal const string MarkedV = "struct V\n    public var n: i32\n    public init(n: i32) => self.n = n\n    drop => self.n = 91\n";

    // A Conv whose two regions idc leaves open.
    internal const string Convs = MarkedV + "struct C {s}\n    public let call: Option<(ref/V during s) -> i32>\n    public init() => self.call = .None\n" +
        "struct Conv {i, o}\n    public let call: (ref/V during i) -> ref/V during o\n    public init(call: (ref/V during i) -> ref/V during o) => self.call = call@move\n" +
        "func idc() -> Conv{k}\n    origin k.i outlives k.o\n    return Conv.init(func [] (y: ref/V) -> ref/V during y => y)\n";

    // A Conv from a0, which wz bounds in every case and wa where s2 is a borrow, down to m.s; its caller f reads the Conv at wy, and `#` is f's relations.
    internal const string ConvSink = "func sink<s2/U>(wz: ref/V during a0, wa: s2/U during a0, wb: Conv{h}, wd: C{m}) -> Conv{r}\n    s2 is owner or ref\n";

    internal const string ConvEnds = "    origin a0 outlives m.s\n    origin r.i == a0\n    origin r.o == m.s\n";

    internal const string ConvCaller = "func f<s/T>(wz: ref/V during z, wy: ref/V during y, wa: s/i32 during a, wm: Option<s/(ref/i32 during a) during c.s>, wd: C{c}) -> ref/V during c.s\n    s is owner or ref\n    origin z outlives c.s\n#";

    internal const string ConvCall = "    let gc = idc()\n    let k = sink(wz, wa@move, gc@move, wd@move)\n";

    internal const string ConvRead = "    let g = k.call@ref\n    return g@follow(wy)\n";

    // A result Type whose formation needs its argument's Copy: of `Q<P<ref/V during q0> during a0>`, so `q0 outlives a0`, in the case where it is an owner.
    internal const string CopyRes = ConditionalConformanceBindingTest.CopyTypes + ResOpen + "    T is Copy\n" + ResRest;

    internal const string CopySink = "Res<s2/Q<P<ref/V during q0> during a0> during a0>{r}\n    s2 is owner or ref\n";

    internal const string ConvResult = "    let c = idc()\n    return Res.init(c.call@move)\n";

    private const string Ends = "struct D {m, n}\n    origin m outlives n\n    public let x: ref/i32 during m\n    public let y: ref/i32 during n\n";

    private const string MakeEnds = "func mk(x: uniq/(ref/i32 during p), y: uniq/(ref/i32 during q)) -> Option<D{r}>\n    origin r.m == p\n    origin r.n == q\n    return .None\n";

    private const string Projected = "contract Source\n    associate Item\nstruct S {c}\n    Self is Source\n    associate Item is ref/i32 during c\n    public let q: ref/i32 during c\n    public init(q: ref/i32 during c) => self.q = q\n";

    private const string Family = "contract K\n    associate X(step)\nstruct S {c}\n    Self is K\n    associate X(step) is ref/i32 during (step and c)\n    public let q: ref/i32 during c\n    public init(q: ref/i32 during c) => self.q = q\n";

    private const string OuterS = "func outer(s: ref/(S during b), x: ref/i32 during b, y: uniq/(ref/i32 during e))\n#\n";

    private const string Chain = nameof(DiagnosticCode.UnprovenOriginRelation_Kd) + ": ";

    private const string SinkTw = Convs + "struct Tw {q, x}\n    origin q outlives x\n    public let a: Option<ref/V during q>\n    public let b: Option<ref/V during x>\n" +
        "func sink(wz: ref/V during q0, wa: ref/i32 during a0, wb: Conv{h}) -> Option<Tw{w}>\n    origin w.q == q0\n    origin w.x == a0\n    origin h.o == a0\n    return .None\n";

    private const string TakeTw = SinkTw + "func f(wz: ref/V during z, wa: ref/i32 during a) -> Option<ref/V during a>\n#    let gc = idc()\n    let k = sink(wz, wa, gc@move)\n    match k\n        .Some(let t) => return t.b\n        .None => return .None\n";

    private const string ResOpen = "struct Res<T> {i, o}\n";

    private const string ResRest = "    public let t: Option<T>\n    public let call: (ref/V during i) -> ref/V during o\n    public init(call: (ref/V during i) -> ref/V during o)\n        self.t = .None\n        self.call = call@move\n";

    private const string SinkRes = Convs + ResOpen + ResRest +
        "func sink(wz: ref/V during q0, wb: Conv{h}, wd: C{m}) -> Res<ref/(ref/V during q0) during a0>{r}\n    origin h.o == a0\n    origin a0 outlives m.s\n    origin r.i == a0\n    origin r.o == m.s\n    let c = idc()\n    return Res.init(c.call@move)\n" +
        "func f(wz: ref/V during z, wy: ref/V during y, wd: C{c}) -> ref/V during c.s\n    origin z outlives c.s\n#    let gc = idc()\n    let k = sink(wz, gc@move, wd@move)\n    let g = k.call@ref\n    return g@follow(wy)\n";

    private const string SourceItem = "contract Source\n    associate Item\n";

    // PLAN G2863: Sq's Item is its Type argument, S2's its first, Sx's a Borrow of its Origin; Keep's one input holds the Type that a Constraint names.
    private const string KeepPrelude = "contract Sr\n    associate Item\nstruct Ph<T>\n    public init() => ()\nstruct Sq<U>\n    Self is Sr\n    associate Item is U\nstruct S2<U, V>\n    Self is Sr\n    associate Item is U\nstruct Sx {b}\n    Self is Sr\n    associate Item is ref/i32 during b\ncontract Keep<X>\n    func size(self: ref/Self) -> i32\nstruct H<Y> {c}\n    Self is Keep<ref/Y during c>\n    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n";

    private const string NeedKeep = "func need<T, K>(k: ref/K, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    K is Keep<ref/(T.(Sr).Item) during z>\n    return p\n";

    // PLAN G2871: a call's subject W whose identity premise makes `W.(Sr).Item` U's or a fixed Borrow (Hd's A is a chain's first link); each need names the projection
    // in one position of the callee.
    private const string ChainContract = "contract Hd\n    associate A\n";

    private const string NeedNone = "func need<T>(w: Option<ref/(T.(Sr).Item) during z>, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    return p\n";

    private const string NeedResult = "func need<T>(p: ref/i32 during z) -> (ref/i32 during z, Option<ref/(T.(Sr).Item) during z>)\n    T is Sr\n    return (p, .None)\n";

    private const string NeedStatic = "func need<T, K>(k: ref/K, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    K is Keep<ref/(T.(Sr).Item) during static>\n    return p\n";

    private const string ChainIsSr = "    T is Hd\n    T.(Hd).A is Sr\n";

    private const string CarrySq = "func carry<W, U>(k: Ph<W>, p: ref/i32 during e#) -> ref/i32 during e\n    W is Sq<U>\n";

    private const string CarrySx = "func carry<W>(k: Ph<W>, o: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during e\n#    W is Sx during c\n";

    private const string CarryHd = "func carry<V, U>(k: Ph<V>, p: ref/i32 during e#) -> ref/i32 during e\n    V is Hd\n    V.(Hd).A is Sq<U>\n";

    private const string UAtE = ", w8: Option<ref/U during e>";

    private const string COutlivesE = "    origin c outlives e\n";

    private const string NeedOne = "func one<T>(w: Ph<ref/T during z>, p: ref/i32 during z) -> ref/i32 during z => p\n";

    private const string PickItem = "func pick<T>(t: ref/T, y: uniq/(ref/i32 during z)) -> Option<ref/T.(Source).Item during z>\n    T is Source\n    return .None\n";

    private const string TakeAt = "func take(w: Option<ref/(ref/i32 during c) during z>, x: ref/i32 during c, y: uniq/(ref/i32 during z))\n    y@follow = x\n";

    private const string OuterU = "func outer<U>(s: ref/U during o, x: ref/i32 during b, y: uniq/(ref/i32 during e))\n";

    private const string ItemIdentity = "    U is Source\n    U.(Source).Item is ref/i32 during b\n";

    private const string OuterE = "func outer<U>(s: ref/U during o, y: uniq/(ref/i32 during e))\n";

    private const string SinkAt = "func sink<V>(w: Option<ref/V during z>, y: uniq/(ref/i32 during z))\n    return\n";

    private const string SinkInput = "func sinkq<T>(t: ref/T, y: uniq/(ref/i32 during z), w: Option<ref/T.(Source).Item during z>)\n    T is Source\n    return\n";

    private const string PickG = "func pickg<T>(g: ref/(G<T> during d)) -> Option<ref/T.(Source).Item during d>\n    T is Source\n    return .None\n";

    private const string ItemGetter = "struct G<T> {d}\n    T is Source\n";

    private const string ItemGetterBy = "    public let n: i32\n    public init(t: ref/T, r: uniq/(ref/i32 during d)) => self.n = 0\n";

    private const string ItemGetterIt = "    public computed it: Option<ref/T.(Source).Item during d>\n        get() -> Option<ref/T.(Source).Item during d> => .None\n";

    private const string ItemMethod = "    public func it(self: ref/Self) -> Option<ref/T.(Source).Item during d> => .None\n";

    private const string ItemLocals = SourceItem + PickItem + TakeAt + SinkAt + SinkInput + ItemGetter + ItemGetterBy + ItemMethod + PickG + OuterE;

    private const string ItemReceivers = SourceItem + PickItem + TakeAt + ItemGetter + ItemGetterBy + ItemMethod +
        "    public computed sv: Option<ref/T.(Source).Item during d>\n        get() -> Option<ref/T.(Source).Item during d> => .None\n        set(value: Option<ref/T.(Source).Item during d>) -> ()\n            return\n" +
        PickG + "func pickt<T>(g: ref/(G<T> during d)) -> Option<ref/T during d>\n    T is Source\n    return .None\n" + SinkAt + OuterE;

    private const string GetterNoIdentity = SourceItem + PickItem + TakeAt + ItemGetter + ItemGetterBy + ItemGetterIt + SinkAt + OuterE + "#\n    U is Source\n    let k = G.init(s, y)\n    let w = k.it\n    sink(w@move, y)\n";

    private const string Pk = "func pk(self: ref/Self, y: uniq/(ref/i32 during z)) -> Option<ref/Self.Item during z>";

    private const string LendSr = "contract Lend\n    func lend(self: ref/Self, w: Option<ref/Self during x>) -> ref/i32 during x\ncontract Sr\n    associate Item\n";

    private const string LowSr = LendSr + "    func low(x: Self.Item, w: Option<ref/Self.Item during k>) -> ref/i32 during k\nstruct Ph<T>\n    public init() => ()\n";

    private const string LowSp = LowSr + "struct Sp<s/U>\n    s is owner\n    U is Lend\n    Self is Sr\n    associate Item is s/U\n    public func low(x: s/U, w: Option<ref/(s/U) during k>) -> ref/i32 during k => x.lend(.None)\n";

    private const string PickLow = "func pick<T>(w: Ph<ref/(T.(Sr).Item) during z>, v: T.(Sr).Item, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    return T.low(v@move, .None)\n";

    private const string CarryOwner = "func carry<s/U>(o: s/U, p: ref/i32 during e#) -> ref/i32 during e\n    s is owner\n    U is Lend\n";

    private const string NeedItem = "func need<T>(w: Ph<ref/(T.(Sr).Item) during z>, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    return p\n";

    private const string NeedSlot = "func need<T>(w: Ph<ref/T during z>, p: ref/i32 during z) -> ref/i32 during z\n    // The slot form, line for line.\n    return p\n";

    private const string W8 = ", w8: Option<ref/(s/U) during e>";

    // SPEC 15.3.7, 15.6.4 step 3 (PLAN G2227): a comparison's solve takes the bound of every row that it owes, a projection's or a slot's layer
    // included. bound-bare-v and slot-bare-v (formerly bound-i, slot-i) are valid by SPEC 10.8 sentence 2 (O-854 (I); PLAN G2342): pick's instantiation bounds R's
    // outer Origin by its own premises (z <= B's Origin <= e, z <= b), so the Callable bound is proven; slot-use-i returns that R where it
    // must outlive v, which no premise gives.
    public static TheoryData<string, string, string> ComparedBoundRows => new()
    {
        { "bound-v", Projected + "func pick<T>(t: ref/T, y: ref/i32 during z) -> Option<ref/T.(Source).Item during z>\n    T is Source\n    return .None\nfunc app<F, A, B, R>(f: ref/F, a: ref/A, y: B, r: Option<R>) -> i32\n    F is Callable<(ref/A, B) -> R>\n    return 0\nfunc k(s: ref/(S during b), y: ref/i32 during e, v: ref/i32) -> i32\n    origin b outlives v\n    origin e outlives v\n    let g = pick<S during b>\n    let w: Option<Option<ref/(ref/i32 during v) during v>> = .None\n    return app(g@ref, s, y, w)\n", string.Empty },
        { "bound-bare-v", Projected + "func pick<T>(t: ref/T, y: ref/i32 during z) -> Option<ref/T.(Source).Item during z>\n    T is Source\n    return .None\nfunc app<F, A, B, R>(f: ref/F, a: ref/A, y: B, r: Option<R>) -> i32\n    F is Callable<(ref/A, B) -> R>\n    return 0\nfunc k(s: ref/(S during b), y: ref/i32 during e, v: ref/i32) -> i32\n    origin b outlives v\n    let g = pick<S during b>\n    let w: Option<Option<ref/(ref/i32 during v) during v>> = .None\n    return app(g@ref, s, y, w)\n", string.Empty },
        { "fixed-v", Projected + "func pick<T>(t: ref/T, y: uniq/(ref/i32 during z)) -> Option<ref/T.(Source).Item during z>\n    T is Source\n    return .None\nfunc app<F, A, B, R>(f: ref/F, a: ref/A, y: B, r: Option<R>) -> i32\n    F is Callable<(ref/A, B) -> R>\n    return 0\nfunc k(s: ref/(S during b), y: uniq/(ref/i32 during e), v: ref/i32) -> i32\n    origin b outlives v\n    origin e outlives v\n    origin b outlives e\n    let g = pick<S during b>\n    let w: Option<Option<ref/(ref/i32 during v) during v>> = .None\n    return app(g@ref, s, y, w)\n", string.Empty },
        { "fixed-i", Projected + "func pick<T>(t: ref/T, y: uniq/(ref/i32 during z)) -> Option<ref/T.(Source).Item during z>\n    T is Source\n    return .None\nfunc app<F, A, B, R>(f: ref/F, a: ref/A, y: B, r: Option<R>) -> i32\n    F is Callable<(ref/A, B) -> R>\n    return 0\nfunc k(s: ref/(S during b), y: uniq/(ref/i32 during e), v: ref/i32) -> i32\n    origin b outlives v\n    origin e outlives v\n    let g = pick<S during b>\n    let w: Option<Option<ref/(ref/i32 during v) during v>> = .None\n    return app(g@ref, s, y, w)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": return app(g@ref, s, y, w)" },
        { "inherited-v", Projected + "contract Maker\n    func mk(self: ref/Self, y: uniq/(ref/i32 during z)) -> Option<ref/(ref/i32 during self) during self>\n        origin z outlives self\nopen struct Base<T>\n    T is Source\n    public let t: T\n    public init(t: T) => self.t = t@move\n    public func mk(self: ref/Self, y: uniq/(ref/i32 during z)) -> Option<ref/T.(Source).Item during z>\n        return .None\nstruct Derived: Base<S during static>\n    Self is Maker\n    public init(t: S during static) : base(t@move) => ()\n", string.Empty },
        { "inherited-i", Projected + "contract Maker\n    func mk(self: ref/Self, y: uniq/(ref/i32 during z)) -> Option<ref/(ref/i32 during self) during self>\n        origin z outlives self\nopen struct Base<T>\n    T is Source\n    public let t: T\n    public init(t: T) => self.t = t@move\n    public func mk(self: ref/Self, y: uniq/(ref/i32 during z)) -> Option<ref/T.(Source).Item during z>\n        return .None\nstruct Derived {b}: Base<S during b>\n    Self is Maker\n    public init(t: S during b) : base(t@move) => ()\n", nameof(DiagnosticCode.IncompatibleContractImplementation_Kd) + ": Self is Maker" },
        { "conforming-v", Projected + "contract Maker\n    func mk(self: ref/Self) -> Option<ref/(ref/i32 during self) during self>\nopen struct Base<T> {d}\n    T is Source\n    public let t: T\n    public let w: ref/i32 during d\n    public init(t: T, w: ref/i32 during d)\n        self.t = t@move\n        self.w = w\n    public func mk(self: ref/Self) -> Option<ref/T.(Source).Item during d>\n        return .None\nstruct Derived {b, d}: Base<S during b>{h}\n    origin h.d == d\n    origin b outlives d\n    Self is Maker\n    public init(t: S during b, w: ref/i32 during d) : base(t@move, w) => ()\n", string.Empty },
        { "conforming-i", Projected + "contract Maker\n    func mk(self: ref/Self) -> Option<ref/(ref/i32 during self) during self>\nopen struct Base<T> {d}\n    T is Source\n    public let t: T\n    public let w: ref/i32 during d\n    public init(t: T, w: ref/i32 during d)\n        self.t = t@move\n        self.w = w\n    public func mk(self: ref/Self) -> Option<ref/T.(Source).Item during d>\n        return .None\nstruct Derived {b, d}: Base<S during b>{h}\n    origin h.d == d\n    Self is Maker\n    public init(t: S during b, w: ref/i32 during d) : base(t@move, w) => ()\n", nameof(DiagnosticCode.IncompatibleContractImplementation_Kd) + ": Self is Maker" },
        { "slot-v", "func pick<T>(t: ref/T, y: ref/i32 during z) -> Option<ref/T during z> => .None\nfunc app<F, A, B, R>(f: ref/F, a: ref/A, y: B, r: Option<R>) -> i32\n    F is Callable<(ref/A, B) -> R>\n    return 0\nfunc k(s: ref/(ref/i32 during b), y: ref/i32 during e, v: ref/i32) -> i32\n    origin b outlives v\n    origin e outlives v\n    let g = pick<ref/i32 during b>\n    let w: Option<Option<ref/(ref/i32 during v) during v>> = .None\n    return app(g@ref, s, y, w)\n", string.Empty },
        { "slot-bare-v", "func pick<T>(t: ref/T, y: ref/i32 during z) -> Option<ref/T during z> => .None\nfunc app<F, A, B, R>(f: ref/F, a: ref/A, y: B, r: Option<R>) -> i32\n    F is Callable<(ref/A, B) -> R>\n    return 0\nfunc k(s: ref/(ref/i32 during b), y: ref/i32 during e, v: ref/i32) -> i32\n    origin b outlives v\n    let g = pick<ref/i32 during b>\n    let w: Option<Option<ref/(ref/i32 during v) during v>> = .None\n    return app(g@ref, s, y, w)\n", string.Empty },
        { "slot-use-i", "func pick<T>(t: ref/T, y: ref/i32 during z) -> Option<ref/T during z> => .None\nfunc app<F, A, B, R>(f: ref/F, a: ref/A, y: B, r: Option<R>) -> Option<R>\n    F is Callable<(ref/A, B) -> R>\n    return .None\nfunc k(s: ref/(ref/i32 during b), y: ref/i32 during e, v: ref/i32) -> Option<Option<ref/(ref/i32 during v) during v>>\n    origin b outlives v\n    let g = pick<ref/i32 during b>\n    let w: Option<Option<ref/(ref/i32 during v) during v>> = .None\n    return app(g@ref, s, y, w)\n", Chain + "return app(g@ref, s, y, w)" },

        // PLAN G3121: the join keeps the input that gives its result `b outlives e`, so the call owes nothing (inferred-function owes it).
        { "inferred-v", Joining + "func ij(o: Option<ref/(ref/i32 during m) during n>, k: ref/i32) -> Option<ref/(ref/i32 during m) during n> => o\nfunc outer(x: ref/i32 during b, y: ref/i32 during e)\n    let f: (Option<ref/(ref/i32 during b) during e>, ref/i32 during b) -> Option<ref/(ref/i32 during b) during e> = ij\n    let g: (Option<ref/(ref/i32 during b) during e>, ref/i32 during static) -> Option<ref/(ref/i32 during b) during e> = ij\n    let h = tw(f@move, g@move)\n", string.Empty },

        // The way out where the join is refused and its value is never called (known losses `joint3/find6/q/*-v`): the Type argument written at the call.
        { "written-v", Joining + "func outer(x: ref/i32 during b)\n    let f: (Option<ref/(ref/i32 during b) during static>) -> Option<ref/(ref/i32 during b) during static> = Fs.io\n" + JoinedG + "    let h = tw<(Option<ref/(ref/i32 during b) during static>) -> Option<ref/(ref/i32 during b) during static>>(f@move, g@move)\n", string.Empty },
    };

    // PLAN G3121: two function values under one Type parameter, whose join takes `static` inputs and gives the result of `f`.
    private const string Joining = "func tw<F>(a: F, b: F) -> F => a@move\ngroup Fs\n    public func io(o: Option<ref/(ref/i32 during m) during n>) -> Option<ref/(ref/i32 during m) during n> => o\n";

    // The same with a declared clause in place of the layer: `n` stands in an input, so the join takes it from `g`, and `m` from `f`.
    private const string JoinedClause = "struct D {m, n}\n    origin m outlives n\n    public let x: ref/i32 during m\n    public let y: (ref/i32 during n) -> i32\nstruct Two<F>\n    public let f: F\n    public init(a: F, b: F) => self.f = a@move\n" +
        "func tw<F>(a: F, b: F) -> F => a@move\nfunc outer(x: ref/i32 during b, y: ref/i32 during e, f: () -> Option<D{p}>, g: () -> Option<D{r}>)\n#\n    origin e == static\n    origin p.m == b\n    origin p.n == b\n    origin r.m == e\n    origin r.n == e\n";

    private const string JoinedF = "func outer(x: ref/i32 during b, y: ref/i32 during e)\n#\n    let f: (Option<ref/(ref/i32 during b) during e>) -> Option<ref/(ref/i32 during b) during e> = Fs.io\n";

    private const string JoinedG = "    let g: (Option<ref/(ref/i32 during static) during static>) -> Option<ref/(ref/i32 during static) during static> = Fs.io\n";

    // Each row is invalid with its one record, and valid with `origin b outlives e` at its clause line `#`.
    public static TheoryData<string, string, string> CallTypeRows => new()
    {
        // A value call of a Function Item owes its result Type as the named call does (PLAN G2226), with the same record, wherever the Item is
        // held; a Function Type's and a Closure's result is judged where it is written.
        { "item-clause", Ends + MakeEnds + "func outer(x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during e))\n#\n    let g = mk\n    let w = g(x, y)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": let w = g(x, y)" },
        { "item-named", Ends + MakeEnds + "func outer(x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during e))\n#\n    let w = mk(x, y)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": let w = mk(x, y)" },
        { "item-field", Ends + MakeEnds + "struct H<F>\n    public let f: F\n    public init(f: F) => self.f = f@move\nfunc outer(x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during e))\n#\n    let h = H.init(mk)\n    let w = h.f(x, y)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": let w = h.f(x, y)" },
        { "item-generic", Ends + "func mg<T>(t: ref/T, x: uniq/(ref/i32 during p), y: uniq/(ref/i32 during q)) -> Option<D{r}>\n    origin r.m == p\n    origin r.n == q\n    return .None\nfunc outer(i: ref/i32, x: uniq/(ref/i32 during b), y: uniq/(ref/i32 during e))\n#\n    let g = mg<i32>\n    let w = g(i, x, y)\n", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": let w = g(i, x, y)" },
        { "function-type", Ends + "func outer(f: () -> Option<D{s}>, x: ref/i32 during b, y: ref/i32 during e)\n    origin s.m == b\n    origin s.n == e\n#\n    let w = f()\n", Chain + "func outer(f: () -> Option<D{s}>, x: ref/i32 during b, y: ref/i32 during e)" },
        { "closure", "func outer(x: ref/i32 during b, y: ref/i32 during e)\n#\n    let g = func [] () -> Option<ref/(ref/i32 during b) during e> => .None\n    let w = g()\n", Chain + "let g = func [] () -> Option<ref/(ref/i32 during b) during e> => .None" },

        // A projection whose subject the call binds to a constructed Type is its binding (PLAN G2227), at a result, a waiting and a typed input and a method.
        { "projection-result", Projected + "func pick<T>(t: ref/T, y: uniq/(ref/i32 during z)) -> Option<ref/T.(Source).Item during z>\n    T is Source\n    return .None\n" + OuterS + "    let w = pick(s, y)\n", Chain + "let w = pick(s, y)" },
        { "projection-waiting", Projected + "func pick<T>(t: ref/T, o: Option<ref/T.(Source).Item during z>, y: uniq/(ref/i32 during z)) -> i32\n    T is Source\n    return 0\n" + OuterS + "    let n = pick(s, .None, y)\n", Chain + "let n = pick(s, .None, y)" },
        { "projection-typed", Projected + "func pick<T>(t: ref/T, v: ref/T.(Source).Item during z, y: uniq/(ref/i32 during z)) -> i32\n    T is Source\n    return 0\nfunc outer(s: ref/(S during b), v: ref/(ref/i32 during b2) during m, x: ref/i32 during b, y: uniq/(ref/i32 during e))\n    origin b2 outlives b\n    origin m outlives e\n#\n    let n = pick(s, v, y)\n", Chain + "let n = pick(s, v, y)" },
        { "projection-inferred", "contract Source\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct S {a}\n    Self is Source\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\n    public func mk(self: ref/Self) -> ref/i32 during a => self.x\nfunc pick<T>(t: ref/T, y: uniq/(ref/i32 during z)) -> Option<ref/T.(Source).Item during z>\n    T is Source\n    return .None\nfunc outer(x: ref/i32 during b, y: uniq/(ref/i32 during e))\n#\n    let s: S{t} = S.init(x)\n        origin t.a == b\n    let w = pick(s@ref, y)\n", Chain + "let w = pick(s@ref, y)" },
        { "projection-argument", "contract Source\n    associate Item(step) is ref/i32 during step\nstruct S\n    Self is Source\n    associate Item(step) is ref/i32 during step\n    public init() => ()\nfunc pick<T>(w: Option<ref/T.(Source).Item(y) during z>, a: ref/i32 during z, y: ref/i32) -> ref/i32 during z\n    T is Source\n    return a\nfunc outer(p: ref/i32 during e, o: ref/i32 during b) -> ref/i32 during e\n#\n    return pick<S>(.None, p, o)\n", Chain + "return pick<S>(.None, p, o)" },
        // The caller's Origin has the callee's name; the two are two Origins.
        { "projection-same-name", "contract Source\n    associate Item(step) is ref/i32 during step\nstruct S\n    Self is Source\n    associate Item(step) is ref/i32 during step\n    public init() => ()\nfunc pick<T>(w: Option<ref/T.(Source).Item(b) during z>, a: ref/i32 during z, b: ref/i32) -> ref/i32 during z\n    T is Source\n    return a\nfunc outer(p: ref/i32 during e, b: ref/i32) -> ref/i32 during e\n#\n    return pick<S>(.None, p, b)\n", Chain + "return pick<S>(.None, p, b)" },
        { "projection-identity", Projected + "func pick<T>(w: Option<ref/T.(Source).Item during z>, a: ref/i32 during z, y: ref/i32) -> ref/i32 during z\n    T is Source\n    T.(Source).Item is ref/i32 during y\n    return a\nfunc outer(p: ref/i32 during e, o: ref/i32 during b) -> ref/i32 during e\n#\n    return pick<S during b>(.None, p, o)\n", Chain + "return pick<S during b>(.None, p, o)" },
        { "projection-method", Projected + "struct W<I>\n    I is Source\n    public let i: I\n    public init(i: I) => self.i = i@move\n    public func at(self: ref/Self, y: uniq/(ref/i32 during z)) -> Option<ref/I.(Source).Item during z>\n        return .None\nfunc outer(s: ref/W<S during b>, x: ref/i32 during b, y: uniq/(ref/i32 during e))\n#\n    let w = s.at(y)\n", Chain + "let w = s.at(y)" },

        // SPEC 8.2.3, 15.2.3 (PLAN G2227's abstract half): under an identity premise the projection over an abstract subject is `ref/i32 during b`,
        // so the call owes `b outlives e` at a named call, a method, a requirement, a Closure body and a value call of a Function Item, and under
        // a subject identical with a constructed Type (sb-iv). Fail first on dev: every row was accepted (the native `g2227b/p/j-absid-n2`).
        { "abstract-identity", SourceItem + PickItem + TakeAt + OuterU + "#\n" + ItemIdentity + "    let w = pick(s, y)\n    take(w@move, x, y)\n", Chain + "let w = pick(s, y)" },
        { "abstract-method", SourceItem + PickItem + TakeAt + "struct W<T>\n    T is Source\n    public let n: i32\n    public init(t: ref/T) => self.n = 0\n    public func none(self: ref/Self, y: uniq/(ref/i32 during z)) -> (i32, Option<ref/T.(Source).Item during z>) => (0, .None)\n" + OuterU + "#\n" + ItemIdentity + "    let k = W.init(s)\n    let w = k.none(y).1\n    take(w@move, x, y)\n", Chain + "let w = k.none(y).1" },
        { "abstract-requirement", SourceItem + "    " + Pk + "\n" + TakeAt + OuterU + "#\n" + ItemIdentity + "    let w = s.pk(y)\n    take(w@move, x, y)\n", Chain + "let w = s.pk(y)" },
        { "abstract-closure", SourceItem + PickItem + TakeAt + OuterU + "#\n" + ItemIdentity + "    let c9 = func (s2: ref/U during o, x2: ref/i32 during b, y2: uniq/(ref/i32 during e)) -> () => take(pick(s2, y2), x2, y2)\n    c9(s, x, y)\n", Chain + "let c9 = func (s2: ref/U during o, x2: ref/i32 during b, y2: uniq/(ref/i32 during e)) -> () => take(pick(s2, y2), x2, y2)" },
        { "abstract-item", SourceItem + PickItem + TakeAt + OuterU + "#\n" + ItemIdentity + "    let g = pick<U>\n    let w = g(s, y)\n    take(w@move, x, y)\n", Chain + "let w = g(s, y)" },
        // PLAN G2422: a getter's result layer at the receiver's region over an abstract subject, its end read as its published value.
        { "getter-identity", SourceItem + PickItem + TakeAt + ItemGetter + "    public let r: ref/i32 during d\n    public init(t: ref/T, r: ref/i32 during d) => self.r = r\n" + ItemGetterIt + OuterU + "#\n" + ItemIdentity + "    let k = G.init(s, y@follow)\n    let w = k.it\n    take(w@move, x, y)\n", Chain + "let w = k.it" },
        { "getter-identity-pinned", SourceItem + PickItem + TakeAt + ItemGetter + ItemGetterBy + ItemGetterIt + OuterU + "#\n" + ItemIdentity + "    let k = G.init(s, y)\n    let w = k.it\n    take(w@move, x, y)\n", Chain + "let w = k.it" },
        { "abstract-subject-item", SourceItem + "    " + Pk + "\nstruct W<X>\n    Self is Source\n    associate Item is X\n    public let n: i32\n    public init() => self.n = 0\n    public " + Pk + " => .None\n" + PickItem + TakeAt + OuterU + "#\n    U is W<ref/i32 during b>\n    let g = pick<U>\n    let w = g(s, y)\n    take(w@move, x, y)\n", Chain + "let w = g(s, y)" },

        // PLAN G2422: a local's region over an abstract subject's projection; fail first (natives `g2227b/build/nat/*-absid-n-*`).
        { "local-let-identity", SourceItem + PickItem + TakeAt + ItemGetter + ItemGetterBy + ItemMethod + PickG + OuterU + "#\n" + ItemIdentity + "    let w: Option<ref/U.(Source).Item> = .None\n    take(w@move, x, y)\n", Chain + "take(w@move, x, y)" },
        { "local-var-identity", SourceItem + PickItem + TakeAt + ItemGetter + ItemGetterBy + ItemMethod + PickG + OuterU + "#\n" + ItemIdentity + "    var w: Option<ref/U.(Source).Item> = .None\n    take(w@move, x, y)\n", Chain + "take(w@move, x, y)" },

        // SPEC 15.3.4, 15.3.5, 15.6.4 step 3 (PLAN G3121): the join loses the input that gave its result `b outlives e`, so the call that inferred the
        // Function Type owes it, a construction and a value that a conformance gives included. Fail first: all but the last were accepted, and the
        // native `joint3/attack3/p/zu-pla-i` returned a freed local's value. The last is refused where `f` loses its input, as before.
        { "inferred-function", Joining + JoinedF + JoinedG + "    let h = tw(f@move, g@move)\n", Chain + "let h = tw(f@move, g@move)" },
        { "inferred-clause", JoinedClause + "    let h = tw(f@move, g@move)\n", Chain + "let h = tw(f@move, g@move)" },
        { "inferred-clause-construction", JoinedClause + "    let h = Two.init(f@move, g@move)\n", Chain + "let h = Two.init(f@move, g@move)" },
        { "inferred-order", Joining + JoinedF + JoinedG + "    let h = tw(g@move, f@move)\n", Chain + "let h = tw(g@move, f@move)" },
        { "inferred-closure", Joining + JoinedF + JoinedG.Replace("Fs.io", "func [] (o) => .None", StringComparison.Ordinal) + "    let h = tw(f@move, g@move)\n", Chain + "let h = tw(f@move, g@move)" },
        { "inferred-construction", Joining + "struct Two<F>\n    public let f: F\n    public init(a: F, b: F) => self.f = a@move\n" + JoinedF + JoinedG + "    let h = Two.init(f@move, g@move)\n", Chain + "let h = Two.init(f@move, g@move)" },
        { "inferred-case", Joining + "enum Pair<F>\n    Both(F, F)\n" + JoinedF + JoinedG + "    let h = Pair.Both(f@move, g@move)\n", Chain + "let h = Pair.Both(f@move, g@move)" },
        { "inferred-conformance", Joining + "contract Pa\n    associate L\n    func gl(self: ref/Self) -> Self.L\ncontract Ca<E>: Pa\n    associate Pa.L is (Option<E>) -> Option<E>\nstruct Sc {a, c}\n    Self is Ca<ref/(ref/i32 during a) during c>\n    public let r: ref/i32 during a\n    public let w: ref/i32 during c\n    public func gl(self: ref/Self) -> Self.(Pa).L => Fs.io\nfunc tp<T>(t: ref/T) -> T.(Pa).L\n    T is Pa\n    return t.gl()\nfunc outer(s: ref/Sc{p}, x: ref/i32 during b, y: ref/i32 during e)\n    origin p.a == b\n    origin p.c == e\n#\n    let f = tp(s)\n" + JoinedG + "    let h = tw(f@move, g@move)\n", Chain + "let h = tw(f@move, g@move)" },
        { "inferred-input", Joining + "func ia(o: Option<ref/(ref/i32 during m) during n>) -> Option<ref/i32 during m> => .None\nfunc outer(x: ref/i32 during b, y: ref/i32 during e)\n#\n    let f: (Option<ref/(ref/i32 during b) during e>) -> Option<ref/i32 during b> = ia\n    let g: (Option<ref/(ref/i32 during static) during static>) -> Option<ref/i32 during static> = ia\n    let h = tw(f@move, g@move)\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd) + ": let h = tw(f@move, g@move)" },
    };

    // SPEC 8.5.4, 15.2.3: a family's binding may meet its parameter with the subject's Origin, and the projection's own Origin argument in it is the
    // callee's until the solve gives it: the layer's Origin takes every operand as a bound, so the calls are valid (meet-use returns at e what g
    // and h outlive, and meet-use-i lacks `g outlives e`).
    public static TheoryData<string, string, string> FamilyRows => new()
    {
        { "meet-in", Family + "func f<P>(t: Option<ref/P.(K).X(y) during b>, a: ref/i32 during b, y: ref/i32) -> i32\n    P is K\n    return 0\nfunc k(p: ref/i32 during e, o: ref/i32 during g, r: ref/i32 during h) -> i32\n    return f<S during h>(.None, p, o)\n", string.Empty },
        { "meet-two", "contract K\n    associate X(a, b)\nstruct S\n    Self is K\n    associate X(a, b) is ref/i32 during (a and b)\n    public init() => ()\nfunc f<P>(t: Option<ref/P.(K).X(y, z) during w>, v: ref/i32 during w, y: ref/i32, z: ref/i32) -> i32\n    P is K\n    return 0\nfunc k(p: ref/i32 during e, o: ref/i32 during g, r: ref/i32 during h) -> i32\n    return f<S>(.None, p, o, r)\n", string.Empty },
        { "meet-res", Family + "func f<P>(a: ref/i32 during b, y: ref/i32) -> Option<ref/P.(K).X(y) during b>\n    P is K\n    return .None\nfunc k(p: ref/i32 during e, o: ref/i32 during g, r: ref/i32 during h) -> i32\n    let w = f<S during h>(p, o)\n    return 0\n", string.Empty },
        { "meet-use", Family + "func f<P>(t: Option<ref/P.(K).X(y) during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return a\nfunc k(p: ref/i32 during e, o: ref/i32 during g, r: ref/i32 during h) -> ref/i32 during e\n    origin g outlives e\n    origin h outlives e\n    return f<S during h>(.None, p, o)\n", string.Empty },
        { "meet-use-i", Family + "func f<P>(t: Option<ref/P.(K).X(y) during b>, a: ref/i32 during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return a\nfunc k(p: ref/i32 during e, o: ref/i32 during g, r: ref/i32 during h) -> ref/i32 during e\n    origin h outlives e\n    return f<S during h>(.None, p, o)\n", Chain + "return f<S during h>(.None, p, o)" },

        // PLAN G2306, a known loss: this call is valid and is to have no record. In a recursive call the caller's Origin y, which the subject
        // brings, is the object that the projection names, so it is read as the callee's and the caller's bound is missing.
        { "recursive-lost", "contract K\n    associate X(step)\nstruct S {c}\n    Self is K\n    associate X(step) is (ref/i32 during step, ref/i32 during c)\n    public let q: ref/i32 during c\n    public init(q: ref/i32 during c) => self.q = q\nfunc f<P>(s: P, a: ref/i32 during b, y: ref/i32, g: ref/i32, h: ref/i32, n: i32) -> Option<ref/P.(K).X(y) during b>\n    P is K\n    if n == 0\n        return .None\n    let w = f<S during y>(S.init(y), g, h, g, h, n - 1)\n    return .None\n", Chain + "let w = f<S during y>(S.init(y), g, h, g, h, n - 1)" },
    };

    [Theory]
    [MemberData(nameof(CallTypeRows))]
    public void ACallOwesTheTypesItInstantiates(string form, string program, string records)
    {
        var invalid = program.Replace("#\n", string.Empty, StringComparison.Ordinal) + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, invalid, records);
        Assert.Single(DiagnosticCorpus.Check(invalid).Diagnostics);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", program.Replace("#\n", "    origin b outlives e\n", StringComparison.Ordinal) + Main, string.Empty);
    }

    [Theory]
    [MemberData(nameof(FamilyRows))]
    public void AFamilysOriginArgumentBoundsTheCall(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    [Theory]
    [MemberData(nameof(ComparedBoundRows))]
    public void AComparisonBoundsWhatItOwes(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // A projection whose binding is the caller's pair (PLAN G2227): its outer Origin is stored in the borrow cases (SPEC 15.6.5).
    [Theory]
    [InlineData("s/U", Chain + "let w = pick(t, y)")]
    [InlineData("ref/(s/U) during e", "")]
    public void AProjectionBoundToAPairOwesItsOuterOrigin(string premise, string records)
    {
        var program = "contract Source\n    associate Item\nstruct P<s/U>\n    s is owner or ref\n    Self is Source\n    associate Item is s/U\n    public let n: i32\n    public init(n: i32) => self.n = n\n" +
            "func pick<T>(t: ref/T, y: uniq/(ref/i32 during z)) -> Option<ref/T.(Source).Item during z>\n    T is Source\n    return .None\n" +
            "func outer<s/U>(t: ref/P<s/U>, v: " + premise + ", y: uniq/(ref/i32 during e))\n    s is owner or ref\n    let w = pick(t, y)\n" + Main;
        CompilationTestHelper.AssertRecordsAtLines(premise, program, records);
    }

    // What a call does not owe: a relation between regions that its uses meet (item-locals), and a projection over an abstract subject beyond
    // what SPEC 15.2.3's forward implication gives: OwnedOrigins(T) outlives o, so the projection's Origin b does (O-810 (A)).
    [Theory]
    [InlineData("item-locals", Ends + MakeEnds + "func outer()\n    let one: i32 = 1\n    var sx: ref/i32 = one@ref\n    var sy: ref/i32 = one@ref\n    let g = mk\n    let w = g(sx@uniq, sy@uniq)\n")]
    [InlineData("projection-abstract", "contract Source\n    associate Item\n    func peek(self: ref/Self) -> ref/Self.Item\nfunc take(w: ref/(ref/i32 during c) during z, x: ref/i32 during c, y: uniq/(ref/i32 during z))\n    y@follow = x\nfunc g<T>(t: ref/T during o, x: ref/i32 during b, y: uniq/(ref/i32 during o))\n    T is Source\n    T.(Source).Item is ref/i32 during b\n    take(t.peek(), x, y)\n")]
    [InlineData("abstract-forward", SourceItem + PickItem + TakeAt + OuterU + "    origin o outlives e\n" + ItemIdentity + "    let w = pick(s, y)\n    take(w@move, x, y)\n")]
    public void ACallOwesNoMoreOfItsTypes(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, string.Empty);

    // SPEC 15.6.4 step 3, 15.3.6 (PLAN G2973; O-761 (a)): a relation of the solve with an end that has no value, here a region of the Conv that idc left open, is a chain that A5 judges, and the
    // result's premises still bound the call. clause: Tw's `q outlives x` shortens a0 to (z and a), so the call is well formed (-v) and what its result holds does not last a (-i), but where z
    // does (-w). layer: `ref/(ref/V during q0) during a0` shortens a0 to z, so g takes only what outlives z.
    [Theory]
    [InlineData("clause-v", SinkTw + "func f(wz: ref/V during z, wa: ref/i32 during a) -> i32\n    let gc = idc()\n    let k = sink(wz, wa, gc@move)\n    return 7\n", "", "")]
    [InlineData("clause-i", TakeTw, "", Chain + ".Some(let t) => return t.b")]
    [InlineData("clause-w", TakeTw, "    origin z outlives a\n", "")]
    [InlineData("layer-i", SinkRes, "    origin y outlives c.s\n", Chain + "return g@follow(wy)")]
    [InlineData("layer-v", SinkRes, "    origin y outlives z\n", "")]
    public void ARelationWithAnOpenEndDropsNoResultPremise(string form, string program, string relation, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", relation, StringComparison.Ordinal) + Main, records);

    // PLAN G2422: a read over an abstract subject owes OwnedOrigins(U.(Source).Item) outlives e at the receiver's region, whose published value
    // the judge reads, each with its record, and is valid with `origin o outlives e` at `#` (SPEC 15.2.3's forward implication). Fail first
    // on G2227b's first commit: both accepted (the native `g2227b/p/gt2-absid-n` read a dead frame).
    public static TheoryData<string, string, string> AtomRows => new()
    {
        { "getter-no-identity", GetterNoIdentity, Chain + "let w = k.it" },
        { "method-let-receiver", ItemLocals + "#\n    U is Source\n    let k = G.init(s, y)\n    let w = k.it()\n    sink(w@move, y)\n", Chain + "let w = k.it()" },
    };

    [Theory]
    [MemberData(nameof(AtomRows))]
    public void AReadOwesItsProjectionsAtomAtItsRegion(string form, string program, string records)
    {
        var invalid = program.Replace("#\n", string.Empty, StringComparison.Ordinal) + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, invalid, records);
        Assert.Single(DiagnosticCorpus.Check(invalid).Diagnostics);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", program.Replace("#\n", "    origin o outlives e\n", StringComparison.Ordinal) + Main, string.Empty);
    }

    // PLAN G2422 (a projection's atom at a region): a warm rebind publishes the cold records, for the getter's record and for letom-o-v
    // (AssociatedCapabilityOriginTest), whose annotated region has no value.
    [Theory]
    [InlineData("getter-no-identity", GetterNoIdentity, 1)]
    [InlineData("letom-o-v", "contract K\n    associate X(step)\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    origin y outlives b\n    let r: ref/P.(K).X(y) = t\n    return r\n", 0)]
    public void AWarmRebindReadsTheColdRegionValues(string form, string program, int count)
    {
        var c = MinimalEmissionTest.Analyze(program.Replace("#\n", string.Empty, StringComparison.Ordinal) + Main);
        var cold = string.Join(";", CompilationTestHelper.PublishedErrors(c).Select(static x => $"{x.Code}@{x.Span.Start}"));
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        Assert.Equal((form, cold), (form, string.Join(";", CompilationTestHelper.PublishedErrors(c).Select(static x => $"{x.Code}@{x.Span.Start}"))));
        Assert.Equal((form, count), (form, cold.Length == 0 ? 0 : cold.Split(';').Length));
    }

    // SPEC 15.2.3, "Neither implication holds in reverse": the projection's Origin b outlives e, which gives nothing of OwnedOrigins(U)
    // (abstract-reverse). The other rows owe OwnedOrigins(U.(Source).Item) outlives e, unproven, by SPEC 15.6.1: an annotated local, `let` or
    // `var`, and a method or a named call over a `var` receiver's region (PLAN G2422; fail first).
    [Theory]
    [InlineData("abstract-reverse", SourceItem + PickItem + TakeAt + "func pickT<T>(t: ref/T, y: uniq/(ref/i32 during z)) -> Option<ref/T during z>\n    return .None\n" + OuterU + "    origin b outlives e\n" + ItemIdentity + "    let w = pickT(s, y)\n", Chain + "let w = pickT(s, y)")]
    [InlineData("local-let", ItemLocals + "    U is Source\n    let w: Option<ref/U.(Source).Item> = .None\n    sink(w@move, y)\n", Chain + "sink(w@move, y)")]
    [InlineData("local-var", ItemLocals + "    U is Source\n    var w: Option<ref/U.(Source).Item> = .None\n    sink(w@move, y)\n", Chain + "sink(w@move, y)")]
    [InlineData("method-var-receiver", ItemReceivers + "    U is Source\n    var k = G.init(s, y)\n    let w = k.it()\n    sink(w@move, y)\n", Chain + "var k = G.init(s, y) | " + Chain + "sink(w@move, y)")]
    [InlineData("function-var-receiver", ItemReceivers + "    U is Source\n    var k = G.init(s, y)\n    let w = pickg(k@ref)\n    sink(w@move, y)\n", Chain + "var k = G.init(s, y) | " + Chain + "sink(w@move, y)")]
    [InlineData("method-var-receiver-identity", SourceItem + PickItem + TakeAt + ItemGetter + ItemGetterBy + ItemMethod + PickG + OuterU + ItemIdentity + "    var k = G.init(s, y)\n    let w = k.it()\n    take(w@move, x, y)\n", Chain + "var k = G.init(s, y) | " + Chain + "take(w@move, x, y)")]
    [InlineData("function-var-receiver-identity", SourceItem + PickItem + TakeAt + ItemGetter + ItemGetterBy + ItemMethod + PickG + OuterU + ItemIdentity + "    var k = G.init(s, y)\n    let w = pickg(k@ref)\n    take(w@move, x, y)\n", Chain + "var k = G.init(s, y) | " + Chain + "take(w@move, x, y)")]
    public void AnAbstractSubjectsProjectionAtACall(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // SPEC 15.6.1, 15.6.4 step 3, 15.2.3 (PLAN G2863): below a borrow layer a call owes the owned atom of every abstract Type that the layer
    // holds, read in a bound projection's binding (the routes `U/g2863/p/<route>-i`, whose natives read dead storage; a pair's binder `rc`,
    // `arc`, `obj`; a requirement; a projection nested in the binding) or in a held Function Type (a slot's solution, a binding, and an
    // unresolved projection naming the callee's per-call Origin `y`). Each row is invalid with its record at the call, and valid with `#`
    // replaced: a premise that the atom outlives e. Fail first on dev d19ea490d: every invalid row was accepted.
    public static TheoryData<string, string, string, string> HeldAtomRows => new()
    {
        { "plain-option", LendSr + "struct Sq<U>\n    Self is Sr\n    associate Item is U\nfunc pick<T>(w: Option<ref/(T.(Sr).Item) during z>, v: T.(Sr).Item, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    T.(Sr).Item is Lend\n    return v.lend(.None)\nfunc carry<U>(o: U, p: ref/i32 during e#) -> ref/i32 during e\n    U is Lend\n    return pick<Sq<U>>(.None, o@move, p)\n", ", w8: Option<ref/U during e>", "return pick<Sq<U>>(.None, o@move, p)" },
        { "owner-pair", LowSp + PickLow + CarryOwner + "    return pick<Sp<s/U>>(Ph.init(), o@move, p)\n", W8, "return pick<Sp<s/U>>(Ph.init(), o@move, p)" },
        { "plain-ph", LowSr + "struct Sq<U>\n    U is Lend\n    Self is Sr\n    associate Item is U\n    public func low(x: U, w: Option<ref/(U) during k>) -> ref/i32 during k => x.lend(.None)\n" + PickLow + "func carry<U>(o: U, p: ref/i32 during e#) -> ref/i32 during e\n    U is Lend\n    return pick<Sq<U>>(Ph.init(), o@move, p)\n", ", w8: Option<ref/(U) during e>", "return pick<Sq<U>>(Ph.init(), o@move, p)" },
        { "result", LowSp + "func pick<T>(v: T.(Sr).Item, p: ref/i32 during z) -> (ref/i32 during z, Option<ref/(T.(Sr).Item) during z>)\n    T is Sr\n    return (T.low(v@move, .None), .None)\n" + CarryOwner + "    return pick<Sp<s/U>>(o@move, p).0\n", W8, "return pick<Sp<s/U>>(o@move, p).0" },
        { "method", LowSp + "struct M\n    public init() => ()\n    public func pick<T>(self: ref/Self, w: Ph<ref/(T.(Sr).Item) during z>, v: T.(Sr).Item, p: ref/i32 during z) -> ref/i32 during z\n        T is Sr\n        return T.low(v@move, .None)\n" + CarryOwner + "    return M.init().pick<Sp<s/U>>(Ph.init(), o@move, p)\n", W8, "return M.init().pick<Sp<s/U>>(Ph.init(), o@move, p)" },
        { "generic-init", LowSp + "struct H<T> {z}\n    T is Sr\n    public let r: ref/i32 during z\n    public init(w: Ph<ref/(T.(Sr).Item) during z>, v: T.(Sr).Item, p: ref/i32 during z)\n        self.r = T.low(v@move, .None)\n" + CarryOwner + "    return H<Sp<s/U>>.init(Ph.init(), o@move, p).r\n", W8, "return H<Sp<s/U>>.init(Ph.init(), o@move, p).r" },
        { "closure", LowSp + PickLow + CarryOwner + "    let f = func [p] (q: s/U) -> ref/i32 during e => pick<Sp<s/U>>(Ph.init(), q@move, p)\n    return f(o@move)\n", W8, "let f = func [p] (q: s/U) -> ref/i32 during e => pick<Sp<s/U>>(Ph.init(), q@move, p)" },
        { "objuniq", LowSp + "struct Ob<T>\n    public let x: T\n    public init(x: T) => self.x = x@move\nfunc pick<T>(w: Ph<objuniq/Ob<T.(Sr).Item> during z>, v: T.(Sr).Item, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    return T.low(v@move, .None)\n" + CarryOwner + "    return pick<Sp<s/U>>(Ph.init(), o@move, p)\n", W8, "return pick<Sp<s/U>>(Ph.init(), o@move, p)" },
        { "binder-rc", Carried("rc", "s/U", NeedItem, "Sp<s/U>"), W8, "return need<Sp<s/U>>(Ph.init(), p)" },
        { "binder-arc", Carried("arc", "s/U", NeedItem, "Sp<s/U>"), W8, "return need<Sp<s/U>>(Ph.init(), p)" },
        { "binder-obj", Carried("obj", "s/U", NeedItem, "Sp<s/U>"), W8, "return need<Sp<s/U>>(Ph.init(), p)" },
        { "requirement", LendSr + "struct Ph<T>\n    public init() => ()\nstruct Sp<s/U>\n    s is owner\n    U is Lend\n    Self is Sr\n    associate Item is s/U\ncontract K2<T>\n    T is Sr\n    func need(w: Ph<ref/(T.(Sr).Item) during z>, p: ref/i32 during z) -> ref/i32 during z\nfunc carry<C, s/U>(o: s/U, p: ref/i32 during e#) -> ref/i32 during e\n    s is owner\n    U is Lend\n    C is K2<Sp<s/U>>\n    return C.need(Ph.init(), p)\n", W8, "return C.need(Ph.init(), p)" },
        { "nested", "contract Sr\n    associate Item\ncontract Src\n    associate Item\nstruct Ph<T>\n    public init() => ()\nstruct Bt<U>\n    public init() => ()\nstruct Sq<U>\n    Self is Sr\n    associate Item is Bt<U>\n" + NeedItem + "func carry<T>(p: ref/i32 during e#) -> ref/i32 during e\n    T is Src\n    return need<Sq<T.(Src).Item>>(Ph.init(), p)\n", ", w8: Option<ref/(T.(Src).Item) during e>", "return need<Sq<T.(Src).Item>>(Ph.init(), p)" },
        { "held-slot", Carried("owner", "s/U", NeedSlot, "(s/U) -> i32"), W8, "return need<(s/U) -> i32>(Ph.init(), p)" },
        { "held-binding", Carried("owner", "(s/U) -> i32", NeedItem, "Sp<s/U>"), W8, "return need<Sp<s/U>>(Ph.init(), p)" },
        { "held-per-call", "contract K\n    associate View(a)\nstruct Ph<T>\n    public init() => ()\nfunc need<T>(w: Ph<ref/((T.(K).View(y)) -> i32) during z>, y: ref/i32, p: ref/i32 during z) -> ref/i32 during z\n    T is K\n    return p\nfunc carry<P>(t: ref/P during e, q: ref/i32#, p: ref/i32 during e) -> ref/i32 during e\n    P is K\n    return need<P>(Ph.init(), q, p)\n", " during e", "return need<P>(Ph.init(), q, p)" },
    };

    [Theory]
    [MemberData(nameof(HeldAtomRows))]
    public void ACallOwesTheAtomOfEveryAbstractTypeItsLayerHolds(string form, string program, string valid, string call)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", string.Empty, StringComparison.Ordinal) + Main, Chain + call);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", program.Replace("#", valid, StringComparison.Ordinal) + Main, string.Empty);
    }

    // SPEC 8.2.3, 15.6.1, 15.3.3, 15.3.7 (PLAN G2863): the Type that a Constraint names is a premise of its definition, and owed by each use, as the
    // Type its projections denote: written `Sq<U>.(Sr).Item` or through a subject identical with `Sq<U>`, in a function, a struct, a named function of
    // a body, a requirement and its implementation, by a conformance or by an identity. `#`: what gives the relation, absent in the invalid half,
    // whose one record is at `invalid`; a row without it is valid alone. Fail first on 8e04482a7, but for `owed`, which fails on dev 155c7149c; dev
    // refuses the valid programs of the rows `-slot`, `-local`, `-fixed` and `requirement*` too.
    public static TheoryData<string, string, string, string> StatedTypeRows => new()
    {
        { "where", NeedItem + "func carry<U, K>(k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n    K is Keep<ref/(Sq<U>.(Sr).Item) during e>\n    return need<Sq<U>>(Ph.init(), p)\n", string.Empty, string.Empty },
        { "where-where", NeedKeep + "func carry<U, K>(k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n    K is Keep<ref/(Sq<U>.(Sr).Item) during e>\n    return need<Sq<U>, K>(k, p)\n", string.Empty, string.Empty },
        { "where-slot", NeedOne + "func carry<U, K>(k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n    K is Keep<ref/(Sq<U>.(Sr).Item) during e>\n    return one<U>(Ph.init(), p)\n", string.Empty, string.Empty },
        { "where-local", "func carry<U, K>(k: ref/K, p: ref/i32 during e) -> i32\n    K is Keep<ref/(Sq<U>.(Sr).Item) during e>\n    let w: Option<ref/U during e> = .None\n    return 0\n", string.Empty, string.Empty },
        { "where-held", NeedItem + "func carry<U, K>(k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n    K is Keep<ref/((Sq<U>.(Sr).Item) -> i32) during e>\n    return need<Sq<U>>(Ph.init(), p)\n", string.Empty, string.Empty },
        { "identity", NeedItem + "func carry<U, X>(x: ref/X, p: ref/i32 during e) -> ref/i32 during e\n    X is Ph<ref/(Sq<U>.(Sr).Item) during e>\n    return need<Sq<U>>(Ph.init(), p)\n", string.Empty, string.Empty },
        { "identity-slot", NeedOne + "func carry<U, X>(x: ref/X, p: ref/i32 during e) -> ref/i32 during e\n    X is Ph<ref/(Sq<U>.(Sr).Item) during e>\n    return one<U>(Ph.init(), p)\n", string.Empty, string.Empty },
        { "struct", NeedItem + "struct C<U, K> {e}\n    K is Keep<ref/(Sq<U>.(Sr).Item) during e>\n    public func go(self: ref/Self, p: ref/i32 during e) -> ref/i32 during e => need<Sq<U>>(Ph.init(), p)\n", string.Empty, string.Empty },
        { "struct-slot", NeedOne + "struct C<U, K> {e}\n    K is Keep<ref/(Sq<U>.(Sr).Item) during e>\n    public func go(self: ref/Self, p: ref/i32 during e) -> ref/i32 during e => one<U>(Ph.init(), p)\n", string.Empty, string.Empty },
        { "nested-function", NeedItem + "func outer(p: ref/i32 during a) -> i32\n    func carry<U, K>(k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n        K is Keep<ref/(Sq<U>.(Sr).Item) during e>\n        return need<Sq<U>>(Ph.init(), p)\n    return 0\n", string.Empty, string.Empty },
        { "subject-named-alone", NeedItem + "func carry<U, V, K>(k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n    K is Keep<ref/(S2<#>.(Sr).Item) during e>\n    return need<Sq<U>>(Ph.init(), p)\n", "U, V|V, U", "return need<Sq<U>>(Ph.init(), p)" },
        { "subject-identity", NeedItem + "func carry<W, U, V, K>(k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n    W is Sq<#>\n    K is Keep<ref/(W.(Sr).Item) during e>\n    return need<Sq<U>>(Ph.init(), p)\n", "U|V", "return need<Sq<U>>(Ph.init(), p)" },
        { "where-fixed", "func owe<K>(k: ref/K, q: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during e\n    K is Keep<ref/((Sx during c).(Sr).Item) during e>\n    return q\nfunc mid(q: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during e\n#    return owe<H<ref/i32 during c> during e>(H<ref/i32 during c>.init()@ref, q, p)\n", "    origin c outlives e\n|", "return owe<H<ref/i32 during c> during e>(H<ref/i32 during c>.init()@ref, q, p)" },
        { "identity-fixed", "func owe<W, K>(w: Ph<W>, k: ref/K, q: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during e\n    W is Sx during c\n    K is Keep<ref/(W.(Sr).Item) during e>\n    return q\nfunc mid(q: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during e\n#    return owe<Sx during c, H<ref/i32 during c> during e>(Ph.init(), H<ref/i32 during c>.init()@ref, q, p)\n", "    origin c outlives e\n|", "return owe<Sx during c, H<ref/i32 during c> during e>(Ph.init(), H<ref/i32 during c>.init()@ref, q, p)" },
        { "requirement", "contract Rq\n    func run<U, K>(self: ref/Self, k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n        K is Keep<ref/(Sq<U>.(Sr).Item) during e>\nstruct Im\n    Self is Rq\n    public func run<U, K>(self: ref/Self, k: ref/K, p: ref/i32 during e) -> ref/i32 during e\n        K is Keep<ref/U during e>\n        return p\n", string.Empty, string.Empty },
        { "requirement-fixed", "contract Rq\n    func run<K>(self: ref/Self, k: ref/K, q: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during e\n        K is Keep<ref/((Sx during c).(Sr).Item) during e>\nstruct Im\n    Self is Rq\n    public func run<K>(self: ref/Self, k: ref/K, q: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during e\n        K is Keep<ref/((Sx during c).(Sr).Item) during e>\n        return q\nfunc mid<R>(r: ref/R, q: ref/i32 during c, p: ref/i32 during e) -> ref/i32 during e\n#    R is Rq\n    return r.run<H<ref/i32 during c> during e>(H<ref/i32 during c>.init()@ref, q, p)\n", "    origin c outlives e\n|", "return r.run<H<ref/i32 during c> during e>(H<ref/i32 during c>.init()@ref, q, p)" },
        // SPEC 8.6.1: the conformance publishes the condition of its reference; the second row is the section's example over a projection.
        { "conformance-reference", "struct Cf {b, c}\n    Self is Keep<ref/((Sx during b).(Sr).Item) during c>\n    public func size(self: ref/Self) -> i32 => 0\n", string.Empty, string.Empty },
        { "conformance-example", "struct S {a, b}\n    Self is Keep<ref/((Sx during a).(Sr).Item) during b>\n    public let x: ref/i32 during a\n    public let y: ref/i32 during b\n    public func size(self: ref/Self) -> i32 => 0\n    public func plain(self: ref/Self) -> i32 => 1\nfunc member(p: ref/i32, q: ref/i32, s: ref/S{t}) -> i32\n    origin t.a == p\n    origin t.b == q\n    return s.plain()\n", string.Empty, string.Empty },
        // A caller's body that a nested signature demands before its callee's clauses are published.
        { "early-body-identity", "contract Into\n    func into(self: ref/Self, w: Option<ref/Self during x>, x: ref/i32) -> ref/i32 during x\nfunc k<X, A>(w0: ref/Ph<X>, a: ref/A, q: ref/i32#) -> ref/i32 during q\n    A is Into\n    X is Sq<A>\n    let r = h<X, A, H<A> during q>(H<A>.init()@ref, w0, a, q)\n    func inner<V>(v: V) -> i32\n        V is (ref/i32 during r)\n        return 0\n    func h<W, U, K>(kk: ref/K, w: ref/Ph<W>, u: ref/U, y: ref/i32) -> ref/i32 during y\n        U is Into\n        W is Sq<U>\n        K is Keep<ref/(W.(Sr).Item) during y>\n        return u.into(.None, y)\n    return r\n", ", w8: Option<ref/A during q>|", "let r = h<X, A, H<A> during q>(H<A>.init()@ref, w0, a, q)" },
        { "early-body-constraint", "contract Into\n    func into(self: ref/Self, w: Option<ref/Self during x>, x: ref/i32) -> ref/i32 during x\nfunc k<X, A>(w0: ref/Ph<X>, a: ref/A, q: ref/i32#) -> ref/i32 during q\n    A is Into\n    X is Sq<A>\n    let r = h<A, H<A> during q>(H<A>.init()@ref, a, q)\n    func inner<V>(v: V) -> i32\n        V is (ref/i32 during r)\n        return 0\n    func h<U, K>(kk: ref/K, u: ref/U, y: ref/i32) -> ref/i32 during y\n        U is Into\n        K is Keep<ref/(Sq<U>.(Sr).Item) during y>\n        return u.into(.None, y)\n    return r\n", ", w8: Option<ref/A during q>|", "let r = h<A, H<A> during q>(H<A>.init()@ref, a, q)" },
        // A callee published for such a body before the function around it has bound its own clause (review of the merge of G2863 and G2869).
        { "early-callee-around", "func top(p: ref/i32) -> i32\n    let m = p\n    func f<W, U, M>(k: Ph<W>, o: ref/U, q: M, e: ref/i32#) -> ref/i32 during e\n        W is Sr\n        M is (ref/i32 during m)\n        W is Sq<Sq<U>.(Sr).Item>\n        W.(Sr).Item is U\n        let one: i32 = 1\n        let s = one@ref\n        let loc = g<H<W.(Sr).Item> during s>(H<W.(Sr).Item>.init()@ref, s)\n        func inner<N>(n: N) -> i32\n            N is (ref/i32 during loc)\n            return 0\n        func g<K>(kk: ref/K, y: ref/i32) -> ref/i32 during y\n            K is Keep<ref/(W.(Sr).Item) during y>\n            return y\n        return g<H<U> during e>(H<U>.init()@ref, e)\n    return 0\n", ", w8: Option<ref/U during e>|", "return g<H<U> during e>(H<U>.init()@ref, e)" },
        { "early-callee-clause", "func top(p: ref/i32) -> i32\n    let m = p\n    func f<W, U, M>(k: Ph<W>, o: ref/U, q: M, e: ref/i32, w8: Option<ref/U during e>) -> ref/i32 during e\n        W is Sr\n        M is (ref/i32 during m)\n        W is Sq<Sq<U>.(Sr).Item>\n        let one: i32 = 1\n        let s = one@ref\n        let loc = g<H<W.(Sr).Item> during s>(H<W.(Sr).Item>.init()@ref, s)\n        func inner<N>(n: N) -> i32\n            N is (ref/i32 during loc)\n            return 0\n        func g<K>(kk: ref/K, y: ref/i32) -> ref/i32 during y\n            K is Keep<ref/(W.(Sr).Item) during y>\n            return y\n        return g<H<U> during e>(H<U>.init()@ref, e)\n    return 0\n", string.Empty, string.Empty },
        { "owed", NeedKeep + "func carry<U>(k: Ph<U>, p: ref/i32 during e#) -> ref/i32 during e\n    let h: H<U> during e = H<U>.init()\n    return need<Sq<U>, H<U> during e>(h@ref, p)\n", ", w8: Option<ref/U during e>|", "return need<Sq<U>, H<U> during e>(h@ref, p)" },
    };

    [Theory]
    [MemberData(nameof(StatedTypeRows))]
    public void AConstraintsTypeIsReadAsItsProjectionsDenote(string form, string program, string halves, string invalid)
    {
        var bar = halves.IndexOf('|', StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines(form, Grouped(program.Replace("#", bar < 0 ? string.Empty : halves[..bar], StringComparison.Ordinal)), string.Empty);
        if (bar >= 0)
        {
            CompilationTestHelper.AssertRecordsAtLines(form + "-i", Grouped(program.Replace("#", halves[(bar + 1)..], StringComparison.Ordinal)), Chain + invalid);
        }
    }

    // SPEC 8.2.3, 15.6.1, 15.6.4 step 3 (PLAN G2871): under an identity premise that makes a call's subject a constructed Type, the callee's projection over
    // it is its binding, and each use owes that binding's Origins: at an input, a default, a Tuple's position, a where Type (a call's and a Function
    // Item's), a result, a getter and a constructor, inside a Tuple and a held Function Type, and with an Origin argument. The subject is identical
    // with `Sq<U>`, a Borrow's Sx, a pair's Sp, a projection, a chain's root or through another parameter. Each row is invalid with its record at the
    // call, and valid with `#` replaced: what gives the relation. Fail first on dev 396dfce4e: every invalid row was accepted (natives
    // `g2871/p/<row>-i`, but for wcs, wis, tpl, fnh and org, which print nothing).
    public static TheoryData<string, string, string, string> IdentitySubjectRows => new()
    {
        { "sq-arg", NeedNone + CarrySq + "    return need<W>(.None, p)\n", UAtE, "return need<W>(.None, p)" },
        { "fx-arg", NeedNone + CarrySx + "    return need<W>(.None, p)\n", COutlivesE, "return need<W>(.None, p)" },
        { "pr-arg", "struct Sp<s/U>\n    s is owner\n    Self is Sr\n    associate Item is s/U\n" + NeedNone + "func carry<W, s/U>(k: Ph<W>, p: ref/i32 during e#) -> ref/i32 during e\n    s is owner\n    W is Sp<s/U>\n    return need<W>(.None, p)\n", W8, "return need<W>(.None, p)" },
        { "pj-arg", ChainContract + NeedNone + CarryHd + "    return need<V.(Hd).A>(.None, p)\n", UAtE, "return need<V.(Hd).A>(.None, p)" },
        { "pc-arg", ChainContract + "func need<T>(w: Option<ref/(T.(Hd).A.(Sr).Item) during z>, p: ref/i32 during z) -> ref/i32 during z\n" + ChainIsSr + "    return p\n" + CarryHd + "    return need<V>(.None, p)\n", UAtE, "return need<V>(.None, p)" },
        { "dr-arg", ChainContract + NeedNone + "func carry<V, W, U>(k: Ph<(V, W)>, p: ref/i32 during e#) -> ref/i32 during e\n    V is Hd\n    W is V.(Hd).A\n    V.(Hd).A is Sq<U>\n    return need<W>(.None, p)\n", UAtE, "return need<W>(.None, p)" },
        { "sq-dfl", "func need<T>(p: ref/i32 during z, w: Option<ref/(T.(Sr).Item) during z> = .None) -> ref/i32 during z\n    T is Sr\n    return p\n" + CarrySq + "    return need<W>(p)\n", UAtE, "return need<W>(p)" },
        { "sq-tup", "func need<T>(t: (Option<ref/(T.(Sr).Item) during z>, ref/i32 during z)) -> ref/i32 during z\n    T is Sr\n    return t.1\n" + CarrySq + "    return need<W>((.None, p))\n", UAtE, "return need<W>((.None, p))" },
        { "sq-wh", NeedKeep + CarrySq + "    let h: H<U> during e = H<U>.init()\n    return need<W, H<U> during e>(h@ref, p)\n", UAtE, "return need<W, H<U> during e>(h@ref, p)" },
        { "wcs", NeedStatic + "func carry<W, U>(k: Ph<W>, h: ref/(H<U> during static), p: ref/i32 during e) -> ref/i32 during e\n    W is Sq<U>\n#    return need<W, H<U> during static>(h, p)\n", "    U is Owned\n", "return need<W, H<U> during static>(h, p)" },
        { "wis", NeedStatic + "func carry<W, U>(k: Ph<W>, h: ref/(H<U> during static), p: ref/i32 during e) -> ref/i32 during e\n    W is Sq<U>\n#    let g = need<W, H<U> during static>\n    return g(h, p)\n", "    U is Owned\n", "let g = need<W, H<U> during static>" },
        { "fx-res", NeedResult + CarrySx + "    return need<W>(p).0\n", COutlivesE, "return need<W>(p).0" },
        { "fx-ivr", NeedResult + CarrySx + "    let g = need<W>\n    return g(p).0\n", COutlivesE, "return g(p).0" },
        { "pc-get", ChainContract + "struct Gt<T> {z}\n" + ChainIsSr + "    public let r: ref/i32 during z\n    public init(r: ref/i32 during z) => self.r = r\n    public computed it: (ref/i32 during z, Option<ref/(T.(Hd).A.(Sr).Item) during z>)\n        get() -> (ref/i32 during z, Option<ref/(T.(Hd).A.(Sr).Item) during z>) => (self.r, .None)\n" + CarryHd + "    let x = Gt<V>.init(p)\n    return x.it.0\n", UAtE, "return x.it.0" },
        { "pc-ctr", ChainContract + "struct Ct<T> {z}\n" + ChainIsSr + "    public let r: ref/i32 during z\n    public init(w: Option<ref/(T.(Hd).A.(Sr).Item) during z>, p: ref/i32 during z) => self.r = p\n" + CarryHd + "    let x = Ct<V>.init(.None, p)\n    return x.r\n", UAtE, "let x = Ct<V>.init(.None, p)" },
        { "tpl", "func need<T>(w: Option<ref/((i32, T.(Sr).Item)) during z>, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    return p\n" + CarrySq + "    return need<W>(.None, p)\n", UAtE, "return need<W>(.None, p)" },
        { "fnh", "func need<T>(w: Option<ref/((T.(Sr).Item) -> i32) during z>, p: ref/i32 during z) -> ref/i32 during z\n    T is Sr\n    return p\n" + CarrySq + "    return need<W>(.None, p)\n", UAtE, "return need<W>(.None, p)" },
        { "org", "contract Sv\n    associate View(a)\nstruct Sz<U>\n    Self is Sv\n    associate View(a) is (U, ref/i32 during a)\nfunc need<T>(w: Option<ref/(T.(Sv).View(z)) during z>, p: ref/i32 during z) -> ref/i32 during z\n    T is Sv\n    return p\nfunc carry<W, U>(k: Ph<W>, p: ref/i32 during e#) -> ref/i32 during e\n    W is Sz<U>\n    return need<W>(.None, p)\n", UAtE, "return need<W>(.None, p)" },
    };

    [Theory]
    [MemberData(nameof(IdentitySubjectRows))]
    public void AUseOwesTheBindingOfItsProjectionOverAnIdenticalSubject(string form, string program, string valid, string call)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, Grouped(program.Replace("#", string.Empty, StringComparison.Ordinal)), Chain + call);
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", Grouped(program.Replace("#", valid, StringComparison.Ordinal)), string.Empty);
    }

    // SPEC 8.2.3, 15.6.1 (PLAN G2871 on G2863): the premise is read in the form that the obligation is: a where Type that names the projection gives
    // the call's relation, in a function and in a struct, and so does an identity whose own argument is the projection.
    [Theory]
    [InlineData("qw-w-v", NeedNone + "func carry<W, U, K>(k: Ph<W>, h: ref/K, p: ref/i32 during e) -> ref/i32 during e\n    W is Sq<U>\n    K is Keep<ref/(W.(Sr).Item) during e>\n    return need<W>(.None, p)\n")]
    [InlineData("qw-swh-v", NeedNone + "struct Co<W, U, K> {e}\n    W is Sq<U>\n    K is Keep<ref/(W.(Sr).Item) during e>\n    public let r: ref/i32 during e\n    public init(r: ref/i32 during e) => self.r = r\n    public func go(self: ref/Self) -> ref/i32 during e => need<W>(.None, self.r)\n")]
    [InlineData("cyc-v", NeedNone + "func carry<W>(k: Ph<W>, p: ref/i32 during e, w8: Option<ref/W during e>) -> ref/i32 during e\n    W is Sq<W.(Sr).Item>\n    return need<W>(.None, p)\n")]
    public void APremiseOverAnIdenticalSubjectGivesTheCallsRelation(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, Grouped(program), string.Empty);

    // SPEC 15.6.1, 15.3.7, 15.2.3 (PLAN G2863; review of 8e04482a7): the owned atom of an abstract Type in a held signature is owed in a whole-contract
    // comparison (its code is the comparison's), and in the result Type of a call whose T an identity premise binds. Fail first on dev 155c7149c.
    [Fact]
    public void AHeldAtomIsOwedInAComparisonAndUnderAnIdentity()
    {
        CompilationTestHelper.AssertRecordsAtLines(
            "comparison", "func layer<U>(anchor: ref/i32 during s, sink: (Option<ref/((U) -> i32) during s>) -> ()) -> i32\n    let g: (Option<ref/((U) -> i32)>) -> () = sink@move\n    return 0\n" + Main, nameof(DiagnosticCode.UnprovenOriginContract_Kd) + ": let g: (Option<ref/((U) -> i32)>) -> () = sink@move");
        CompilationTestHelper.AssertRecordsAtLines(
            "identity-result", KeepPrelude + "func need<T>(p: ref/i32 during z) -> (ref/i32 during z, Option<ref/(T.(Sr).Item) during z>)\n    T is Sr\n    return (p, .None)\nfunc carry<W, U>(k: Ph<W>, o: U, p: ref/i32 during e) -> ref/i32 during e\n    W is Sq<U>\n    return need<W>(p).0\n" + Main, Chain + "return need<W>(p).0");
    }

    // SPEC 8.2.3, 15.3.7, 15.6.1 (PLAN G2871): a whole-contract comparison of a Function Item owes that binding too, by the comparison's own code. Fail first
    // on dev 396dfce4e: accepted.
    [Theory]
    [InlineData("cp-fix-i", "", nameof(DiagnosticCode.UnprovenConstraint_Kd) + ": return app(g@ref, s, y, w)")]
    [InlineData("cp-fix-v", "    origin b outlives e\n", "")]
    public void AComparisonOwesTheBindingOfItsProjectionOverAnIdenticalSubject(string form, string relation, string records)
        => CompilationTestHelper.AssertRecordsAtLines(
            form, "contract Source\n    associate Item\n" + PickItem + "func app<F, A, B, R>(f: ref/F, a: ref/A, y: B, r: Option<R>) -> i32\n    F is Callable<(ref/A, B) -> R>\n    return 0\nfunc k<T>(s: ref/T during b2, y: uniq/(ref/i32 during e), x: ref/i32 during b, v: ref/i32) -> i32\n" + relation + "    origin b outlives v\n    origin e outlives v\n    T is Source\n    T.(Source).Item is ref/i32 during b\n    let g = pick<T>\n    let w: Option<Option<ref/(ref/i32 during v) during v>> = .None\n    return app(g@ref, s, y, w)\n" + Main, records);

    // SPEC 15.6.1, 23.1.2 (PLAN G2863): a projection that the call binds to the caller's pair reports what the same Type reports as a slot's
    // solution, record for record: the atom's relation in every case and the slot's in a borrow case. Fail first on dev d19ea490d: `owner`
    // 0 against 1, `owner or ref` 1 against 2.
    [Theory]
    [InlineData("owner")]
    [InlineData("ref")]
    [InlineData("owner or ref")]
    public void ABoundProjectionReportsAsItsSlotSolution(string binder)
    {
        var slot = Records(Carried(binder, "s/U", NeedSlot, "s/U"));
        Assert.NotEqual(string.Empty, slot);
        Assert.Equal((binder, slot), (binder, Records(Carried(binder, "s/U", NeedItem, "Sp<s/U>"))));

        static string Records(string program)
        {
            var source = program.Replace("#", string.Empty, StringComparison.Ordinal) + Main;
            return string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {source.AsSpan(0, x.Span!.Value.Start).Count('\n') + 1}").Order(StringComparer.Ordinal));
        }
    }

    // SPEC 15.6.4 step 3, 15.3.6 ("Each case keeps its own bounds and the premises of its proofs"), 8.15.2: a0 has wa's `a` where s is a borrow alone, and in every case what the call's own Types
    // state of it, `q0 outlives a0` (z's): the layer of an input that got `.None` (input), the result's layer (result), the Copy that the result's Type needs where s2 is an owner, its own layer where not
    // (copy). So where s is an owner a0 is z, and wy needs `y outlives z`; `y outlives c.s` does not serve. Labels, blind: input .88, .89 / .87, .91 (1225-m-rv, -qx, -qz), copy .78 / .80 (-rc), result-i .94, .91 (-qp, -qx).
    // result-v: VALID by Middle's ruling of 12-24 05:20; its one INVALID word (.75, -qp) takes a layer's premise for no bound, against K's ruling of 12-23 on O-761 (a), and the program spelled out has VALID .83 to .93.
    [Theory]
    [InlineData("input-v", Convs + "func sink<s2/U>(wz: ref/V during w0, wo: Option<ref/(ref/V during w0) during a0>, wa: s2/U during a0, wd: C{m}) -> Conv{r}\n    s2 is owner or ref\n" + ConvEnds + "    return idc()\n" + ConvCaller + "    let k = sink(wz, .None, wa@move, wd@move)\n" + ConvRead, "    origin y outlives a\n    origin y outlives c.s\n    origin y outlives z\n", "")]
    [InlineData("input-i", Convs + "func sink<s2/U>(wz: ref/V during w0, wo: Option<ref/(ref/V during w0) during a0>, wa: s2/U during a0, wd: C{m}) -> Conv{r}\n    s2 is owner or ref\n" + ConvEnds + "    return idc()\n" + ConvCaller + "    let k = sink(wz, .None, wa@move, wd@move)\n" + ConvRead, "    origin y outlives a\n    origin y outlives c.s\n", "UnprovenOriginRelation_Kd: return g@follow(wy)")]
    [InlineData("result-v", Convs + ResOpen + ResRest + "func sink<s2/U>(wz: ref/V during q0, wa: s2/U during a0, wb: Conv{h}, wd: C{m}) -> Res<ref/(ref/V during q0) during a0>{r}\n    s2 is owner or ref\n    origin h.o == a0\n" + ConvEnds + ConvResult + ConvCaller + ConvCall + ConvRead, "    origin y outlives z\n", "")]
    [InlineData("result-i", Convs + ResOpen + ResRest + "func sink<s2/U>(wz: ref/V during q0, wa: s2/U during a0, wb: Conv{h}, wd: C{m}) -> Res<ref/(ref/V during q0) during a0>{r}\n    s2 is owner or ref\n    origin h.o == a0\n" + ConvEnds + ConvResult + ConvCaller + ConvCall + ConvRead, "    origin y outlives c.s\n    origin y outlives a\n", "UnprovenOriginRelation_Kd: return g@follow(wy)")]
    [InlineData("copy-v", Convs + CopyRes + "func sink<s2/U>(wz: ref/V during q0, wa: s2/U during a0, wd: C{m}) -> " + CopySink + ConvEnds + ConvResult + ConvCaller + "    let k = sink(wz, wa@move, wd@move)\n" + ConvRead, "    origin y outlives a\n    origin y outlives z\n", "")]
    [InlineData("copy-i", Convs + CopyRes + "func sink<s2/U>(wz: ref/V during q0, wa: s2/U during a0, wd: C{m}) -> " + CopySink + ConvEnds + ConvResult + ConvCaller + "    let k = sink(wz, wa@move, wd@move)\n" + ConvRead, "    origin y outlives a\n    origin y outlives c.s\n", "UnprovenOriginRelation_Kd: return g@follow(wy)")]
    public void APremiseOfACallsTypesBoundsARegionInEachCase(string form, string program, string given, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program.Replace("#", given, StringComparison.Ordinal) + Main, records);

    // KeepPrelude and `program` in one group: a member's body reads the functions beside its Type.
    private static string Grouped(string program) => "group P0\n    " + (KeepPrelude + program).TrimEnd('\n').Replace("\n", "\n    ", StringComparison.Ordinal) + "\n" + Main;

    // A generic `carry` over the pair `s/U` (binder `binder`) whose call binds `need`'s T to `subject`, with Sp's Item `item`.
    private static string Carried(string binder, string item, string need, string subject)
        => LendSr + "struct Ph<T>\n    public init() => ()\nstruct Sp<s/U>\n    s is " + binder + "\n    U is Lend\n    Self is Sr\n    associate Item is " + item + "\n    public init() => ()\n" + need +
            "func carry<s/U>(o: s/U, p: ref/i32 during e#) -> ref/i32 during e\n    s is " + binder + "\n    U is Lend\n    return need<" + subject + ">(Ph.init(), p)\n";
}
