// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class LocalRegionInferenceTest
{
    // The relations of a local's Type.
    private const string OverType = LocalOriginClauseTest.OverType;
    private const string EqlType = LocalOriginClauseTest.EqlType;

    // C holds a function whose input is `{s}`, a contravariant slot.
    private const string CallC = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n";

    // A Type that is exact in its Origin, filled by its constructor or later, and two functions that relate two of it.
    private const string Exact = "struct Kept {origin s}\n    public var first: Option<ref{s}/i32>\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(first: Option<ref{s}/i32>)\n        self.first = first\n        self.call = .None\n" +
        "    public func put(self: uniq/Self, value: ref{s}/i32) => self.first = .Some(value)\nfunc made(value: ref/i32) -> Kept{value} => Kept.init(.Some(value))\n" +
        "func same {origin s} (a: ref/Kept{s}, b: ref/Kept{s}) => ()\nfunc longer(a: ref/Kept, b: ref/Kept) -> ()\n    a.s outlives b.s\n    ()\npublic func main() => ()\n";

    // Two slots of one Type parameter, and the same with the first through an object, so that the Origins of two arguments are one variable.
    private const string TwoSlots = "struct S2<T>\n    public let p: Option<T>\n    public let q: Option<T>\n    public init(p: Option<T>, q: Option<T>)\n        self.p = p@move\n        self.q = q@move\n";
    private const string LinkedSlots = "struct N<T>\n    public let p: Option<obj/N<T>>\n    public let q: Option<T>\n    public init(p: Option<obj/N<T>>, q: Option<T>)\n        self.p = p@move\n        self.q = q@move\n";

    // A covariant slot (View), a contravariant one (Sink) and a Type parameter at an input (Reader).
    private const string SinkReader = "struct View<T> {origin source}\n    public let data: ref{source}/T\nstruct Sink<T> {origin input}\n    public let call: (View<T>{input}) -> ()\nstruct Reader<T>\n    public let call: (T) -> i32\n";

    // A slot that a call bounds by a borrowed Place, whose region is then the slot (mk), and the Place read out (un).
    private const string JoinedJ = "struct J {origin s}\n    public let n: i32\n    public init() => self.n = 1\nfunc un {origin q} (o: Option<ref{q}/i32>) -> ref{q}/i32\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc mk {origin q} (slot: uniq/Option<ref{q}/i32>, x: ref{q}/i32) -> J{q} => $abort(\"no\")\n";

    // hq leads to v0's region v through the local w0 that takes v0: a region p that v outlives is at the published result of f.
    private const string Lead = "struct Inv {origin s}\n    public var f: Option<(ref{s}/i32) -> (ref{s}/i32)>\n    public init() => self.f = .None\n" + ViewD +
        "func k(y: ref/i32, ha: ref/i32, hq: ref/i32) -> i32\n    y outlives hq\n    hq outlives ha\n    let f = func [] ()\n        let v0: Inv{origin v} = Inv.init()\n        var pp: Option<D{origin p}> = .None\n" +
        "        let e1: Option<ref{p}/ref{v}/i32> = .None\n";

    // w0 takes v0's exclusive Borrow in an array hole; Store writes y through w0 into v0, which g returns at hb: valid only where y outlives hb.
    private const string Held = ViewD + "func k(y: ref/i32, hb: ref/i32) -> ref{hb}/i32\n";
    private const string HeldD = "    var v0: D{origin v} = D.init(hb)\n";
    private const string Store = "    match w0[0]@uniq\n        .Some(let u) => u@follow@follow = D.init(y)\n        .None => ()\n    let g = func [v0@move] () -> ref{hb}/i32 => v0.v\n    return g()\n";

    // What o, p and xs lend is `{q}`, and each is read through a layer of its own.
    private const string Lends = "func f {origin q} (o: Option<ref{q}/i32>, p: ref/ref{q}/i32, xs: ref/Array<ref{q}/i32>, b: ref/i32, c: bool) -> ";
    private const string Arms = "        .Some(let v) => v\n        .None => b\n";

    // SPEC 15.3.6, 15.4.4 (PLAN G2813, init-regions): every Origin that a local's initializer infers is a region of the local, whose bounds its
    // declaration's one close solves with the annotation's: the relations of its Types among them, an Origin without a bound none of them, and
    // no region a bound of itself. Its row holds each position that the declaration places it at, in the local's Type and in every Type
    // written in the initializer, in the Semantics cases that have it. A `-v` row is valid and an `-i` row is refused at the line the SPEC
    // names.
    // Fail first (refused before): every `-v` row but tw2-cyc-v and tw2-cycr-v (PLAN G2654's), rk1-v, rk3-v, rr-name-v and ra-loan-v;
    // and it-qce-i, r13-inv-i, rk3-i, rr-name-i, letfelval-i and pc-same-i, whose records move or go; the wt-fail rows guard the close. Of the ad rows
    // all but ad-exclusive-v, ad-exclusive-i and ad-name-v: ad-name-i was accepted, and the other `-i` ones had a second record. Labels:
    // `artifacts/units/g2813/`, `g2780/`, `rg-crash/`, `init-regions/` (design.md 5.3, 5.4; review/), `rs-7/c2/land/letclose.md`.
    public static TheoryData<string, string, string> InitializerRegionRows => new()
    {
        // a relation of the local's Type joins the bounds that the initializer gives, in the one close (SPEC 15.3.6; PLAN G2813).
        { "g99-attc-v", ViewD + "func f(z: ref/i32) -> i32\n    let e0: Option<D{z}> = .None\n    let b: Option<D{origin y}> = e0@move\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "g99-attc-i", ViewD + "func f(w: ref/i32, z: ref/i32) -> i32\n    let e0: Option<D{z}> = .None\n    let b: Option<D{origin y}> = e0@move\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{w}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{w}/i32> => t" },
        { "g13-meet-v", ViewD + "func f(w: ref/i32, z: ref/i32) -> i32\n    let e0: Option<D{w and z}> = .None\n    let b: Option<D{origin y}> = e0@move\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{w and z}/i32> => t\n    return 0\n", string.Empty },
        { "g13-meet-i", ViewD + "func f(w: ref/i32, z: ref/i32) -> i32\n    let e0: Option<D{w and z}> = .None\n    let b: Option<D{origin y}> = e0@move\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{z}/i32> => t" },
        { "g13-fit-v", ViewD + OverType + "func f(w: ref/i32, z: ref/i32) -> i32\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<Over{a: z, b: y}>) = (.None, .Some(w), .None)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{w and z}/i32> => t\n    return 0\n", string.Empty },
        { "g13-arg-v", ViewD + "func size<T>(v: T) -> i32 => 0\nfunc f(z: ref/i32) -> i32\n    let hy: (Option<D{origin y}>, Option<ref{y}/i32>) = (.None, .Some(z))\n    let b = size(hy@move)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "g13-two-v", ViewD + "func f(z: ref/i32) -> i32\n    let e0: (Option<D{origin u}>, Option<ref{u}/i32>) = (.None, .Some(z))\n    let b: Option<D{origin y}> = e0.0@move\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "g13-two-i", ViewD + "func f(w: ref/i32, z: ref/i32) -> i32\n    let e0: (Option<D{origin u}>, Option<ref{u}/i32>) = (.None, .Some(z))\n    let b: Option<D{origin y}> = e0.0@move\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{w}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{w}/i32> => t" },
        { "r13-cyc-v", ViewD + OverType + "func f(z: ref/i32) -> i32\n    let b: (Option<D{origin y}>, Option<D{origin u}>, Option<ref{u}/i32>, Option<Over{a: u, b: y}>, Option<Over{a: y, b: u}>) = (.None, .None, .Some(z), .None, .None)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "r13-cyc-i", ViewD + OverType + "func f(w: ref/i32, z: ref/i32) -> i32\n    let b: (Option<D{origin y}>, Option<D{origin u}>, Option<ref{u}/i32>, Option<Over{a: u, b: y}>, Option<Over{a: y, b: u}>) = (.None, .None, .Some(z), .None, .None)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{w}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{w}/i32> => t" },
        { "r13-inv-v", CallC + "func f(hr: C, z: ref/i32) -> i32\n    z outlives hr.s\n    let b: (Option<C{origin x}>, Option<ref{x}/i32>) = (.Some(hr@move), .Some(z))\n    let d = func [b@move] (w: ref{x}/i32) -> ref{z}/i32 => w\n    return 0\n", string.Empty },
        { "r13-inv-i", CallC + "func f(hr: C, z: ref/i32) -> i32\n    let b: (Option<C{origin x}>, Option<ref{x}/i32>) = (.Some(hr@move), .Some(z))\n    let d = func [b@move] (w: ref{x}/i32) -> ref{z}/i32 => w\n    return 0\n", "UnprovenOriginRelation_Kd: let b: (Option<C{origin x}>, Option<ref{x}/i32>) = (.Some(hr@move), .Some(z))" },
        { "ir-both-v", CallC + OverType + "func f(hr: C, z: ref/i32) -> i32\n    let b: (Option<C{origin y}>, Option<ref{y}/i32>, Option<Over{a: hr.s, b: y}>) = (.Some(hr@move), .None, .None)\n    let d = func [b@move] (w: ref{hr.s}/i32) -> ref{y}/i32 => w\n    return 0\n", string.Empty },
        { "ir-both-i", CallC + OverType + "func f(hr: C, z: ref/i32) -> i32\n    let b: (Option<C{origin y}>, Option<ref{y}/i32>, Option<Over{a: hr.s, b: y}>) = (.Some(hr@move), .None, .None)\n    let d = func [b@move] (w: ref{z}/i32) -> ref{y}/i32 => w\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [b@move] (w: ref{z}/i32) -> ref{y}/i32 => w" },
        { "it-qce-v", OverType + "enum E {origin s}\n    Item(ref{s}/i32)\nfunc f(w: ref/i32, z: ref/i32) -> i32\n    let b: (Option<E{origin y}>, Option<Over{a: z, b: y}>) = (.Some(.Item(w)), .None)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{w and z}/i32> => t\n    return 0\n", string.Empty },
        { "it-qce-i", OverType + "enum E {origin s}\n    Item(ref{s}/i32)\nfunc f(w: ref/i32, z: ref/i32) -> i32\n    let b: (Option<E{origin y}>, Option<Over{a: z, b: y}>) = (.Some(.Item(w)), .None)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{w}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{w}/i32> => t" },
        // an Origin without a bound is no bound of another (PLAN G2780 E).
        { "g80-arr-v", "struct SA<T>\n    public let p: Array<T>\n    public let q: Option<T>\n    public init(p: Array<T>, q: Option<T>)\n        self.p = p@move\n        self.q = q@move\nfunc f(z: ref/i32) -> i32\n    let a = SA<ref/i32>.init(Array<ref/i32>.init(capacity: 0), .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", string.Empty },
        { "g80-arr-i", "struct SA<T>\n    public let p: Array<T>\n    public let q: Option<T>\n    public init(p: Array<T>, q: Option<T>)\n        self.p = p@move\n        self.q = q@move\nfunc f(z: ref/i32, w: ref/i32) -> i32\n    let a = SA<ref/i32>.init(Array<ref/i32>.init(repeating: w, count: 1), .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [a@move] () -> Option<ref{z}/i32> => a.q" },
        { "g80-call-v", TwoSlots + "func mk<T>() -> Option<T> => .None\nfunc f(z: ref/i32) -> i32\n    let a = S2<ref/i32>.init(mk<ref/i32>(), .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", string.Empty },
        { "g80-call-i", TwoSlots + "func mk1<T>(t: T) -> Option<T> => .Some(t@move)\nfunc f(z: ref/i32, w: ref/i32) -> i32\n    let a = S2<ref/i32>.init(mk1<ref/i32>(w), .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [a@move] () -> Option<ref{z}/i32> => a.q" },
        { "g80-ord-v", TwoSlots + "func f(z: ref/i32) -> i32\n    let a = S2<ref/i32>.init(.Some(z), Option<ref/i32>.None)\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.p\n    let r = k()\n    return 0\n", string.Empty },
        { "g80-ord-i", TwoSlots + "func f(z: ref/i32, w: ref/i32) -> i32\n    let a = S2<ref/i32>.init(.Some(z), Option<ref/i32>.Some(w))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.p\n    let r = k()\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [a@move] () -> Option<ref{z}/i32> => a.p" },
        { "g80-two-v", "struct S3<T>\n    public let p: Option<T>\n    public let q: Option<T>\n    public let r: Option<T>\n    public init(p: Option<T>, q: Option<T>, r: Option<T>)\n        self.p = p@move\n        self.q = q@move\n        self.r = r@move\nfunc f(z: ref/i32) -> i32\n    let a = S3<ref/i32>.init(Option<ref/i32>.None, Option<ref/i32>.None, .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.r\n    let r = k()\n    return 0\n", string.Empty },
        { "rb-cycin-v", LinkedSlots + "func f(z: ref/i32) -> i32\n    let a = N<ref/i32>.init(.Some(N<ref/i32>.init(.None, Option<ref/i32>.Some(z))@obj), Option<ref/i32>.None)\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", string.Empty },
        { "rb-cycin-i", LinkedSlots + "func f(z: ref/i32, w: ref/i32) -> i32\n    let a = N<ref/i32>.init(.Some(N<ref/i32>.init(.None, Option<ref/i32>.Some(w))@obj), Option<ref/i32>.None)\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [a@move] () -> Option<ref{z}/i32> => a.q" },
        { "rb-loop-v", TwoSlots + "func f(z: ref/i32) -> i32\n    var out: Option<ref{z}/i32> = .None\n    var i: i32 = 0\n    while i < 2\n        let a = S2<ref/i32>.init(Option<ref/i32>.None, .Some(z))\n        let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n        out = k()\n        i += 1\n    return 0\n", string.Empty },
        { "rb-loop-i", TwoSlots + "func f(z: ref/i32) -> i32\n    var out: Option<ref{z}/i32> = .None\n    var i: i32 = 0\n    while i < 2\n        var x: i32 = i\n        let a = S2<ref/i32>.init(Option<ref/i32>.Some(x@ref), .Some(z))\n        let k = func [a@move] () -> Option<ref{z}/i32> => a.p\n        out = k()\n        i += 1\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [a@move] () -> Option<ref{z}/i32> => a.p" },
        { "rb-nest-v", TwoSlots + "func first<T>(s: S2<T>) -> Option<T> => .None\nfunc f(z: ref/i32) -> i32\n    let a = S2<ref/i32>.init(first<ref/i32>(S2<ref/i32>.init(Option<ref/i32>.None, Option<ref/i32>.None)), .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", string.Empty },
        { "rb-nest-i", TwoSlots + "func first<T>(s: S2<T>) -> Option<T> => .None\nfunc f(z: ref/i32, w: ref/i32) -> i32\n    let a = S2<ref/i32>.init(first<ref/i32>(S2<ref/i32>.init(Option<ref/i32>.None, Option<ref/i32>.Some(w))), .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.p\n    let r = k()\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [a@move] () -> Option<ref{z}/i32> => a.p" },
        { "cap-cyc-v", LinkedSlots + "func f(z: ref/i32) -> i32\n    let a = N<ref/i32>.init(.Some(N<ref/i32>.init(.None, Option<ref/i32>.None)@obj), .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", string.Empty },
        { "cap-cyc-i", LinkedSlots + "func f(z: ref/i32) -> i32\n    let a = N<ref/i32>.init(.Some(N<ref/i32>.init(.None, Option<ref/i32>.None)@obj), .Some(z))\n    let k = func [a@move] () -> Option<ref{static}/i32> => a.q\n    let r = k()\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [a@move] () -> Option<ref{static}/i32> => a.q" },
        // the row rule: every Type written in the declaration places the Origin (15.3.6, 15.4.4). Each name of tw2-cyc-v and tw2-cycr-v is fixed at a
        // local of its own, so they ask no ring of the two.
        { "tw2-cyc-v", ViewD + EqlType + "func f<s/T> {origin a} (w: s{a}/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let hy: (Option<D{origin y}>, Option<Eql{a: y, b: a and z}>) = (.Some(D.init(z)), .None)\n    let hx: (Option<Option<D{origin x}>>, Option<Eql{a: x, b: a and z}>) = (.Some(hy.0@move), .None)\n    let b = (hx.0@move, Option<ref{x}/i32>.Some(z), Option<Option<s{y}/i32>>.Some(Option<s{x}/i32>.None), Option<s{y}/i32>.Some(w))\n    return 0\n", string.Empty },
        { "tw2-cyc-i", ViewD + "func f<s/T>(w: s/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let hy: Option<D{origin y}> = .Some(D.init(z))\n    let hx: Option<Option<D{origin x}>> = .Some(hy@move)\n    let b = (hx@move, Option<ref{x}/i32>.Some(z), Option<Option<s{y}/i32>>.Some(Option<s{x}/i32>.None), Option<s{y}/i32>.Some(w), Option<ref{static}/ref{x}/i32>.None)\n    return 0\n", "UnprovenOriginRelation_Kd: let b = (hx@move, Option<ref{x}/i32>.Some(z), Option<Option<s{y}/i32>>.Some(Option<s{x}/i32>.None), Option<s{y}/i32>.Some(w), Option<ref{static}/ref{x}/i32>.None)" }, // PLAN G2870: two of the four are a copy at the tuple.
        { "tw2-cycr-v", ViewD + EqlType + "func f<s/T> {origin a} (w: s{a}/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let hy: (Option<D{origin y}>, Option<Eql{a: y, b: a and z}>) = (.Some(D.init(z)), .None)\n    let hx: (Option<Option<D{origin x}>>, Option<Eql{a: x, b: a and z}>) = (.Some(hy.0@move), .None)\n    let b = (Option<s{y}/i32>.Some(w), Option<Option<s{y}/i32>>.Some(Option<s{x}/i32>.None), Option<ref{x}/i32>.Some(z), hx.0@move)\n    return 0\n", string.Empty },
        // rk1-v is valid by 15.6.5: a region without a candidate is an inner node of its own body's chains; rk1n-i asks the same of a nested body,
        // where it is fixed with no premise.
        { "rk1-v", ViewD + OverType + "func f(z: ref/i32) -> i32\n    let hy: (Option<D{origin y}>, Option<Over{a: y, b: z}>) = (.None, .None)\n    let b = Option<Option<D>>.Some(hy.0@move)\n    return 0\n", string.Empty },
        { "rk1n-v", ViewD + "func f(z: ref/i32) -> i32\n    let hy: (Option<D{origin y}>, Option<ref{y}/i32>) = (.None, .Some(z))\n    let b = Option<Option<D>>.Some(hy.0@move)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "rk1n-i", ViewD + OverType + "func f(z: ref/i32) -> i32\n    let hy: (Option<D{origin y}>, Option<Over{a: y, b: z}>) = (.None, .None)\n    let b = Option<Option<D>>.Some(hy.0@move)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{z}/i32> => t" },
        { "rk3-v", CallC + "func size<T>(v: T) -> i32 => 0\nfunc f {origin c} (w: ref/i32, z: ref{c}/i32, h: C{c}) -> i32\n    w outlives c\n    let hy: Option<C{origin y}> = .Some(h@move)\n    let b = (size(hy@move), Option<ref{y}/i32>.None)\n    let g: Option<ref{y}/ref{w}/i32> = .None\n    return 0\n", string.Empty },
        { "rk3-i", CallC + "func size<T>(v: T) -> i32 => 0\nfunc f {origin c} (w: ref/i32, z: ref{c}/i32, h: C{c}) -> i32\n    let hy: Option<C{origin y}> = .Some(h@move)\n    let b = (size(hy@move), Option<ref{y}/i32>.None)\n    let g: Option<ref{y}/ref{w}/i32> = .None\n    return 0\n", "UnprovenOriginRelation_Kd: let g: Option<ref{y}/ref{w}/i32> = .None" },
        { "rr-name-v", ViewD + CallC + "func size<T>(v: T) -> i32 => 0\nfunc f {origin c} (z: ref{c}/i32, h: C{c}) -> i32\n    let hy: (Option<D{origin y}>, Option<(ref{y}/i32) -> i32>, Option<C{y}>) = (.None, .None, .Some(h@move))\n    let b = size(hy@move)\n    return 0\n", string.Empty },
        { "rr-name-i", ViewD + CallC + "func size<T>(v: T) -> i32 => 0\nfunc f {origin c} (w: ref/i32, z: ref{c}/i32, h: C{c}) -> i32\n    let hy: (Option<D{origin y}>, Option<(ref{y}/i32) -> i32>, Option<C{y}>) = (.None, .None, .Some(h@move))\n    let b = size(hy@move)\n    let g: Option<ref{y}/ref{w}/i32> = .None\n    return 0\n", "UnprovenOriginRelation_Kd: let g: Option<ref{y}/ref{w}/i32> = .None" },
        { "rr-name2-v", ViewD + CallC + "func size<T>(v: T) -> i32 => 0\nfunc f {origin c} (z: ref{c}/i32, h: C{c}) -> i32\n    let hy: (Option<D{origin y}>, Option<(ref{y}/i32) -> i32>, Option<C{y}>) = (.None, .None, .Some(h@move))\n    let b = size(hy@move)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{c}/i32> => t\n    return 0\n", string.Empty },
        { "rr-name2-i", ViewD + CallC + "func size<T>(v: T) -> i32 => 0\nfunc f {origin c} (w: ref/i32, z: ref{c}/i32, h: C{c}) -> i32\n    let hy: (Option<D{origin y}>, Option<(ref{y}/i32) -> i32>, Option<C{y}>) = (.None, .None, .Some(h@move))\n    let b = size(hy@move)\n    let t: Option<ref{y}/i32> = .None\n    let k = func [t] () -> Option<ref{w}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{w}/i32> => t" },
        // the alias rule: no region is a bound of itself (15.3.6).
        { "g13-con-v", CallC + "func f(z: ref/i32) -> i32\n    let e0: Option<C{z}> = .None\n    let b: Option<C{origin y}> = e0@move\n    let d = func [b@move] (w: ref{z}/i32) -> ref{y}/i32 => w\n    return 0\n", string.Empty },
        { "g13-con-i", CallC + "func f(q: ref/i32, z: ref/i32) -> i32\n    let e0: Option<C{z}> = .None\n    let b: Option<C{origin y}> = e0@move\n    let d = func [b@move] (w: ref{q}/i32) -> ref{y}/i32 => w\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [b@move] (w: ref{q}/i32) -> ref{y}/i32 => w" },
        { "g13-conf-v", CallC + "func f(hr: C, z: ref/i32) -> i32\n    let b: Option<C{origin y}> = .Some(hr@move)\n    let d = func [b@move] (w: ref{hr.s}/i32) -> ref{y}/i32 => w\n    return 0\n", string.Empty },
        { "g13-conf-i", CallC + "func f(hr: C, z: ref/i32) -> i32\n    let b: Option<C{origin y}> = .Some(hr@move)\n    let d = func [b@move] (w: ref{z}/i32) -> ref{y}/i32 => w\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [b@move] (w: ref{z}/i32) -> ref{y}/i32 => w" },
        { "r13-invl-v", CallC + "func f {origin c} (q: ref/i32, z: ref{c}/i32, h: C{c}) -> i32\n    let b: (Option<C{origin x}>, Option<ref{x}/i32>) = (.Some(h@move), .None)\n    let d = func [b@move] (w: ref{c}/i32) -> ref{x}/i32 => w\n    return 0\n", string.Empty },
        { "r13-invl-i", CallC + "func f {origin c} (q: ref/i32, z: ref{c}/i32, h: C{c}) -> i32\n    let b: (Option<C{origin x}>, Option<ref{x}/i32>) = (.Some(h@move), .None)\n    let d = func [b@move] (w: ref{q}/i32) -> ref{x}/i32 => w\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [b@move] (w: ref{q}/i32) -> ref{x}/i32 => w" },
        { "ra-loan-v", "func pass {origin o} (d: Option<ref{o}/i32>) -> Option<ref{o}/i32> => d\nfunc f() -> i32\n    var n: i32 = 1\n    let b = pass(Option<ref/i32>.Some(n@ref))\n    let r = b\n    n = 2\n    return 0\n", string.Empty },
        { "ra-loan-i", "func pass {origin o} (d: Option<ref{o}/i32>) -> Option<ref{o}/i32> => d\nfunc f() -> i32\n    var n: i32 = 1\n    let b = pass(Option<ref/i32>.Some(n@ref))\n    n = 2\n    let r = b\n    return 0\n", "ComparisonLoanConflict_Kd: n = 2" },
        // an initializer's fit at an annotation (RS-7f c2, cause 2).
        { "let-lim-v", SinkReader + OverType + "func demo<s/T> {origin a} (x: View<i32>, anchor: ref{a}/i32, sink: Sink<i32>{a}, r0: ref/i32) -> Sink<i32>{r0}\n    s is owner\n    x.source outlives a\n    r0 outlives x.source\n    let b: (View<i32>{origin w}, Sink<i32>{origin k}, Option<Reader<s{k}/View<i32>{w}>>, Option<Over{a: k, b: w}>) = (x@move, sink@move, .None, .None)\n    return b.1@move\n", string.Empty },
        { "letfelval-v", SinkReader + OverType + "func demo<s/T>(x: View<i32>, hk: Sink<i32>, t0: ref/i32) -> i32\n    s is owner\n    x.source outlives t0\n    x.source outlives hk.input\n    hk.input outlives t0\n    let b: (View<i32>{origin w}, Sink<i32>{origin k}, Option<Reader<s{k}/View<i32>{w}>>, Option<Over{a: k, b: w}>) = (x@move, hk@move, .None, .None)\n    let d = func [b@move] (z: ref{w}/i32) -> ref{t0}/i32 => z\n    return 0\n", string.Empty },
        { "letfelval-i", SinkReader + OverType + "func demo<s/T>(x: View<i32>, hk: Sink<i32>, t0: ref/i32) -> i32\n    s is owner\n    x.source outlives t0\n    x.source outlives hk.input\n    let b: (View<i32>{origin w}, Sink<i32>{origin k}, Option<Reader<s{k}/View<i32>{w}>>, Option<Over{a: k, b: w}>) = (x@move, hk@move, .None, .None)\n    let d = func [b@move] (z: ref{w}/i32) -> ref{t0}/i32 => z\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [b@move] (z: ref{w}/i32) -> ref{t0}/i32 => z" },
        // an annotation over the initializer: the bounds that both omit are handed over once, each end read as its declaration resolves it (15.4.4).
        { "g80-ann-v", TwoSlots + "func f(z: ref/i32) -> i32\n    let a: S2<ref/i32> = S2<ref/i32>.init(Option<ref/i32>.None, .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", string.Empty },
        { "g80-ann-i", TwoSlots + "func f(z: ref/i32, w: ref/i32) -> i32\n    let a: S2<ref/i32> = S2<ref/i32>.init(Option<ref/i32>.Some(w), .Some(z))\n    let k = func [a@move] () -> Option<ref{z}/i32> => a.q\n    let r = k()\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [a@move] () -> Option<ref{z}/i32> => a.q" },
        { "han-v", ViewD + "func f(z: ref/i32, u: ref/i32) -> i32\n    let a: Option<D{origin x}> = Option<D>.Some(D.init(z))\n    let e = func [a@move] (w: ref{x}/i32) -> ref{z}/i32 => w\n    return 0\n", string.Empty },
        { "han-i", ViewD + "func f(z: ref/i32, u: ref/i32) -> i32\n    let a: Option<D{origin x}> = Option<D>.Some(D.init(z))\n    let e = func [a@move] (w: ref{x}/i32) -> ref{u}/i32 => w\n    return 0\n", "UnprovenOriginRelation_Kd: let e = func [a@move] (w: ref{x}/i32) -> ref{u}/i32 => w" },
        { "nosrc-opt-v", ViewD + "func tk<V> {origin a} (y: ref{a}/i32, g: (ref{a}/i32) -> V) -> V => g(y)\nfunc m(p: ref/i32, x2: ref/i32) -> i32\n    x2 outlives p\n    let b: Option<D{origin y}> = tk<Option<D>>(p, func [] (x: ref{p}/i32) => .Some(D.init(x)))\n    let k: ref{y}/i32 = x2\n    return 1\n", string.Empty },
        { "nosrc-opt-i", ViewD + "func tk<V> {origin a} (y: ref{a}/i32, g: (ref{a}/i32) -> V) -> V => g(y)\nfunc m(p: ref/i32, x2: ref/i32) -> i32\n    let b: Option<D{origin y}> = tk<Option<D>>(p, func [] (x: ref{p}/i32) => .Some(D.init(x)))\n    let k: ref{y}/i32 = x2\n    return 1\n", "UnprovenOriginRelation_Kd: let k: ref{y}/i32 = x2" },
        // ... and where it bounds another region, a `var` borrowed in a branch at the annotation's Type, that region's own bound is read as the slot,
        // so its candidate, which a nested body reads, is w (15.3.6, 15.6.5; PLAN G834-a3-2): each -v was UnprovenOriginRelation_Kd before.
        { "jt-if-v", JoinedJ + "func f(one: ref/i32, w: ref/i32) -> ref{w}/i32\n    var cell: Option<ref/i32> = .None\n    let b: J{origin j} = if one@follow > 0 => mk(cell@uniq, w) else => mk(cell@uniq, w)\n    let k = func [b@move] (x: ref{j}/i32) -> ref{w}/i32 => x\n    return k(un(cell))\n", string.Empty },
        { "jt-if-i", JoinedJ + "func f(one: ref/i32, w: ref/i32) -> ref{w}/i32\n    var cell: Option<ref/i32> = .None\n    let b: J{origin j} = if one@follow > 0 => mk(cell@uniq, w) else => mk(cell@uniq, one)\n    let k = func [b@move] (x: ref{j}/i32) -> ref{w}/i32 => x\n    return k(un(cell))\n", "UnprovenOriginRelation_Kd: let k = func [b@move] (x: ref{j}/i32) -> ref{w}/i32 => x" },
        { "jt-one-v", JoinedJ + "func f(one: ref/i32, w: ref/i32) -> ref{w}/i32\n    var cell: Option<ref/i32> = .None\n    let b: J{origin j} = if one@follow > 0 => mk(cell@uniq, w) else => $abort(\"no\")\n    let k = func [b@move] (x: ref{j}/i32) -> ref{w}/i32 => x\n    return k(un(cell))\n", string.Empty },
        { "jt-match-v", JoinedJ + "func f(one: ref/i32, w: ref/i32) -> ref{w}/i32\n    var cell: Option<ref/i32> = .None\n    let b: J{origin j} = match one@follow\n        0 => mk(cell@uniq, w)\n        _ => mk(cell@uniq, w)\n    let k = func [b@move] (x: ref{j}/i32) -> ref{w}/i32 => x\n    return k(un(cell))\n", string.Empty },
        { "jt-cell-v", JoinedJ + "func f(one: ref/i32, w: ref/i32) -> ref{w}/i32\n    var cell: Option<ref/i32> = .None\n    let b: J{origin j} = if one@follow > 0 => mk(cell@uniq, w) else => mk(cell@uniq, w)\n    let k = func [cell] () -> ref{w}/i32 => un(cell)\n    return k()\n", string.Empty },
        { "jt-cell-i", JoinedJ + "func f(one: ref/i32, w: ref/i32) -> ref{w}/i32\n    var cell: Option<ref/i32> = .None\n    let b: J{origin j} = if one@follow > 0 => mk(cell@uniq, one) else => mk(cell@uniq, w)\n    let k = func [cell] () -> ref{w}/i32 => un(cell)\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [cell] () -> ref{w}/i32 => un(cell)" },
        { "jl-low-v", JoinedJ + OverType + "func mk1 {origin q} (slot: uniq/Option<ref{q}/i32>) -> J{q} => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32) -> ref{w}/i32\n    var cell: Option<ref/i32> = .None\n    let b: (J{origin j}, Option<Over{a: j, b: w}>) = ((if one@follow > 0 => mk1(cell@uniq) else => mk1(cell@uniq)), .None)\n    let k = func [cell] () -> ref{w}/i32 => un(cell)\n    return k()\n", string.Empty },
        { "jl-low-i", JoinedJ + OverType + "func mk1 {origin q} (slot: uniq/Option<ref{q}/i32>) -> J{q} => $abort(\"no\")\nfunc f(one: ref/i32, w: ref/i32) -> ref{w}/i32\n    var cell: Option<ref/i32> = .None\n    let b: (J{origin j}, Option<Over{a: j, b: one}>) = ((if one@follow > 0 => mk1(cell@uniq) else => mk1(cell@uniq)), .None)\n    let k = func [cell] () -> ref{w}/i32 => un(cell)\n    return k()\n", "UnprovenOriginRelation_Kd: let k = func [cell] () -> ref{w}/i32 => un(cell)" },
        // a slot that a set of the initializer names is one variable at each place, no merged paths of the Type (15.4.4; DECISIONS R8-M56).
        // Both slots have the candidate w: lim-two's by the payload, lim-nones' by the value y0.
        { "lim-two-v", ViewD + OverType + "func f(one: ref/i32, w: ref/i32) -> i32\n    w outlives one\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<ref{y}/i32>, Option<Over{a: w, b: y}>) = (.None, .None, .Some(w), .None)\n    let t1: ref{y}/i32 = w\n    let h2: Option<ref{y}/i32> = .None\n    let k2 = func [h2] (r: ref{t1}/i32) -> ref{y}/i32 => r\n    let t2 = k2(t1)\n    return 0\n", string.Empty },
        { "lim-nones-v", ViewD + "func f(one: ref/i32, w: ref/i32) -> i32\n    w outlives one\n    let y0: Option<D{w}> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<ref{y}/i32>) = (y0@move, .None, .None)\n    let t1: ref{y}/i32 = w\n    let h2: Option<ref{y}/i32> = .None\n    let k2 = func [h2] (r: ref{t1}/i32) -> ref{y}/i32 => r\n    let t2 = k2(t1)\n    return 0\n", string.Empty },
        { "lim-paren-v", ViewD + "func f(one: ref/i32, w: ref/i32) -> i32\n    let b: (D{origin y}, Option<ref{y}/i32>, Option<ref{y}/i32>) = (D.init(w), .None, .Some(w))\n    let t1: ref{y}/i32 = w\n    let k2 = func [] (r: ref{t1}/i32) -> ref{y}/i32 => r\n    return k2(w)@follow\n", string.Empty },
        { "lim-two-i", ViewD + "func un {origin q} (o: Option<ref{q}/i32>) -> ref{q}/i32\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc f(one: ref/i32, w: ref/i32) -> ref{one}/i32\n    w outlives one\n    let short: i32 = 7\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<ref{y}/i32>) = (.None, .Some(short@ref), .Some(w))\n    let t1: ref{y}/i32 = w\n    let k2 = func [] (r: ref{t1}/i32) -> ref{y}/i32 => r\n    return k2(un(b.1))\n", "UnsatisfiedOriginRelation_Kd: return k2(un(b.1))" },
        { "lim-write-i", ViewD + "func un {origin q} (o: Option<ref{q}/i32>) -> ref{q}/i32\n    return match o@move\n        .Some(let r) => r\n        .None => $abort(\"none\")\nfunc f(one: ref/i32, w: ref/i32) -> i32\n    w outlives one\n    var x: i32 = 1\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<ref{y}/i32>) = (.None, .Some(x@ref), .Some(w))\n    let t1: ref{y}/i32 = w\n    let k2 = func [] (r: ref{t1}/i32) -> ref{y}/i32 => r\n    let t2 = k2(un(b.1))\n    x = 2\n    return t2@follow\n", "ComparisonLoanConflict_Kd: x = 2" },
        // an Origin of a written Type that failed rests on that Type, where another source of the initializer gives it a Type (23.1.2): the one
        // failure is reported at Missing, with the call resting on it.
        { "wt-fail-i", ViewD + "func size<T>(v: T) -> i32 => 0\nfunc none<T>() -> i32 => 0\nfunc f(k: i32) -> i32\n    let b = if k == 1 => 1 else => size(Option<(D, Missing)>.None)\n    return b\n", "UnresolvedBinding_Kd: let b = if k == 1 => 1 else => size(Option<(D, Missing)>.None)" },
        { "wt-fail-use-i", ViewD + "func size<T>(v: T) -> i32 => 0\nfunc none<T>() -> i32 => 0\nfunc f(k: i32) -> i32\n    let h: Option<(D{origin x}, Missing)> = .None\n    let b = if k == 1 => 1 else => size(h@move)\n    let t: Option<ref{x}/i32> = .None\n    return b\n", "UnresolvedBinding_Kd: let h: Option<(D{origin x}, Missing)> = .None" },
        { "wt-fail-ctl-i", ViewD + "func size<T>(v: T) -> i32 => 0\nfunc none<T>() -> i32 => 0\nfunc f(k: i32) -> i32\n    let b = size(Option<(D, Missing)>.None)\n    return b\n", "UnresolvedBinding_Kd: let b = size(Option<(D, Missing)>.None)" },
        { "wt-fail-omit-i", ViewD + "func size<T>(v: T) -> i32 => 0\nfunc none<T>() -> i32 => 0\nfunc f(k: i32) -> i32\n    let b = if k == 1 => 1 else => none<(D, Missing)>()\n    return b\n", "UnresolvedBinding_Kd: let b = if k == 1 => 1 else => none<(D, Missing)>()" },
        { "wt-fail-rel-i", ViewD + "func size<T>(v: T) -> i32 => 0\nfunc none<T>() -> i32 => 0\nfunc f(k: i32, z: ref/i32) -> i32\n    let h: Option<(D{origin x}, Missing)> = .None\n    let b = if k == 1 => 1 else => size(h@move)\n    let b0: Option<ref{x}/ref{z}/i32> = .None\n    return b\n", "UnresolvedBinding_Kd: let h: Option<(D{origin x}, Missing)> = .None" },
        // a slot of the same declaration is no bound where it reaches nothing in every admitted case, not in some (15.3.6).
        { "pc-same-ord-v", ViewD + OverType + "func f<s/T>(v: s/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let b: (Option<D{origin x}>, Option<D{origin u}>, Option<s{u}/i32>, Option<Over{a: u, b: x}>) = (.Some(D.init(z)), .None, .Some(v), .None)\n    return 0\n", string.Empty },
        { "pc-same-ann-v", ViewD + OverType + "func f<s/T>(v: s/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let b: (Option<D{origin u}>, Option<s{u}/i32>, Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.None, .Some(v), .Some(D.init(z)), .None)\n    return 0\n", string.Empty },
        { "pc-earlier-v", ViewD + OverType + "func f<s/T>(v: s/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let a0: (Option<D{origin u}>, Option<s{u}/i32>) = (.None, .Some(v))\n    let b: (Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.Some(D.init(z)), .None)\n    return 0\n", string.Empty },
        { "pc-same-i", ViewD + OverType + "func f<s/T>(v: s/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let b: (Option<D{origin u}>, Option<s{u}/i32>, Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.None, .Some(v), .Some(D.init(z)), .None)\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{z}/i32> => t" },
        // nor is one that reaches only regions of earlier `let` locals without a candidate, in every case or in the one where it has a value, nor such a
        // region itself (direct), nor a slot of an earlier declaration that has it (earlier): each gives nothing (15.3.6; the owner's O-1106 no. 2, PLAN G2973).
        { "ro-case-v", ViewD + OverType + "func f<s/T>(v: s/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let e: Option<s/i32> = .None\n    let b: (Option<D{origin u}>, Option<s{u}/i32>, Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.None, e@move, .Some(D.init(z)), .None)\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "ro-case-ord-v", ViewD + OverType + "func f<s/T>(v: s/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let e: Option<s/i32> = .None\n    let b: (Option<D{origin x}>, Option<s{u}/i32>, Option<D{origin u}>, Option<Over{a: u, b: x}>) = (.Some(D.init(z)), e@move, .None, .None)\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "ro-case-i", ViewD + OverType + "func f<s/T>(v: s/i32, z: ref/i32) -> i32\n    s is owner or ref\n    let e: Option<s/i32> = .Some(v@move)\n    let b: (Option<D{origin u}>, Option<s{u}/i32>, Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.None, e@move, .Some(D.init(z)), .None)\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{z}/i32> => t" },
        { "ro-every-v", ViewD + OverType + "func f(z: ref/i32) -> i32\n    let e: Option<ref/i32> = .None\n    let b: (Option<D{origin u}>, Option<ref{u}/i32>, Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.None, e, .Some(D.init(z)), .None)\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "ro-chain-v", ViewD + OverType + "func f(z: ref/i32) -> i32\n    let e: Option<ref/i32> = .None\n    let e2 = e\n    let b: (Option<D{origin u}>, Option<ref{u}/i32>, Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.None, e2, .Some(D.init(z)), .None)\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "ro-loan-i", ViewD + OverType + "func f(z: ref/i32) -> i32\n    let short: i32 = 7\n    let e: Option<ref/i32> = .Some(short@ref)\n    let b: (Option<D{origin u}>, Option<ref{u}/i32>, Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.None, e, .Some(D.init(z)), .None)\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", "UnprovenOriginRelation_Kd: let k = func [t] () -> Option<ref{z}/i32> => t" },
        { "ro-direct-v", ViewD + "func f(z: ref/i32) -> i32\n    let e: Option<ref/i32> = .None\n    let b: (Option<ref{x}/i32>, Option<D{origin x}>) = (e, .Some(D.init(z)))\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        { "ro-earlier-v", ViewD + OverType + "func f(z: ref/i32) -> i32\n    let e: Option<ref/i32> = .None\n    let a0: (Option<D{origin u}>, Option<ref{u}/i32>) = (.None, e)\n    let b: (Option<D{origin x}>, Option<Over{a: u, b: x}>) = (.Some(D.init(z)), .None)\n    let t: Option<ref{x}/i32> = .None\n    let k = func [t] () -> Option<ref{z}/i32> => t\n    return 0\n", string.Empty },
        // a slot whose positions vary by case and that has a value in some cases alone is read at the value of each case (PLAN G2760).
        { "r13-pcu-v", CallC + OverType + "func f<s/T>(hr: C, z: ref/i32) -> i32\n    s is owner or ref\n    z outlives hr.s\n    let b: (Option<C{origin x}>, Option<s{x}/i32>, Option<Over{a: z, b: x}>) = (.Some(hr@move), .None, .None)\n    let d = func [b@move] (w: ref{x}/i32) -> ref{hr.s and z}/i32 => w\n    return 0\n", string.Empty },
        { "r13-pcu-i", CallC + OverType + "func f<s/T>(hr: C, z: ref/i32) -> i32\n    s is owner or ref\n    z outlives hr.s\n    let b: (Option<C{origin x}>, Option<s{x}/i32>, Option<Over{a: z, b: x}>) = (.Some(hr@move), .None, .None)\n    let d = func [b@move] (w: ref{x}/i32) -> ref{z}/i32 => w\n    return 0\n", "UnprovenOriginRelation_Kd: let d = func [b@move] (w: ref{x}/i32) -> ref{z}/i32 => w" },
        // the fit of a value to an annotation is formed over the Origins that the annotation omits, and bounds both of its ends: v and w are one
        // variable, so hq leads to v and to p as it does where v's relation names v itself (15.3.6, 15.8.2; `init-regions/stack-f/fix2.md`).
        { "lead-some-v", Lead + "        let e0: Option<ref{p}/ref{ha}/i32> = .None\n        var w0: Option<Inv{origin w}> = .Some(v0@move)\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] () -> i32 => 7\n    let g = f@move()\n    return g()\n", string.Empty },
        { "lead-nest-v", Lead + "        let e0: Option<ref{p}/ref{ha}/i32> = .None\n        var w0: Option<Option<Inv{origin w}>> = .Some(.Some(v0@move))\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] () -> i32 => 7\n    let g = f@move()\n    return g()\n", string.Empty },
        { "lead-if-v", Lead + "        let e0: Option<ref{p}/ref{ha}/i32> = .None\n        var w0: Option<Inv{origin w}> = if true => .Some(v0@move) else => .None\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] () -> i32 => 7\n    let g = f@move()\n    return g()\n", string.Empty },
        { "lead-arg-v", Lead + "        var w0: Option<Inv{origin w}> = .Some(v0@move)\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] (a: ref{p}/i32) -> i32 => a@follow\n    let g = f@move()\n    return g(y)\n", string.Empty },
        { "lead-var-v", Lead.Replace("let v0", "var v0", StringComparison.Ordinal) + "        var w0: Option<Inv{origin w}> = .Some(v0@move)\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] (a: ref{p}/i32) -> i32 => a@follow\n    let g = f@move()\n    return g(y)\n", string.Empty },
        { "lead-var-i", Lead.Replace("let v0", "var v0", StringComparison.Ordinal) + "        var w0: Option<Inv{origin w}> = .Some(v0@move)\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] (a: ref{p}/i32) -> i32 => a@follow\n    let g = f@move()\n    return g(ha)\n", "UnprovenOriginRelation_Kd: return g(ha)" },
        { "lead-arg-i", Lead + "        var w0: Option<Inv{origin w}> = .Some(v0@move)\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] (a: ref{p}/i32) -> i32 => a@follow\n    let g = f@move()\n    return g(ha)\n", "UnprovenOriginRelation_Kd: return g(ha)" },

        // the rows of an array hole's elements, bound before the annotation is, are rows of the declaration as well (4.3.1, 15.4.4; `init-regions/stack-f/fix3.md`): y, stored
        // through w0, reaches v0, whose region is returned at hb; and hq leads through ww to v.
        { "hole-one-i", Held + HeldD + "    var w0: [1 of _] = [Option<uniq/D>.Some(v0@uniq)]\n" + Store, "UnprovenOriginRelation_Kd: let g = func [v0@move] () -> ref{hb}/i32 => v0.v" },
        { "hole-label-i", Held + HeldD + "    var w0: [_ of [_ of _]] = [[Option<uniq/D>.Some(v0@uniq)]]\n" + Store.Replace("w0[0]", "w0[0][0]", StringComparison.Ordinal), "UnprovenOriginRelation_Kd: let g = func [v0@move] () -> ref{hb}/i32 => v0.v" },
        { "hole-label-v", Held + "    y outlives hb\n" + HeldD + "    var w0: [_ of _] = [Option<uniq/D>.Some(v0@uniq)]\n" + Store, string.Empty },
        { "hole-lead-v", "func pick<T>(a: T, b: T) -> T => a@move\n" + Lead.Replace("Inv{origin v} = Inv.init()", "Option<Inv{origin v}> = .None", StringComparison.Ordinal) + "        let hw: Option<Inv{origin w}> = .None\n        var ww: [_ of _] = [pick(v0@move, Option<Inv{w}>.None)]\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] (a: ref{p}/i32) -> i32 => a@follow\n    let g = f@move()\n    return g(y)\n", string.Empty },
        { "hole-lead-var-v", Lead.Replace("Inv{origin v} = Inv.init()", "Option<Inv{origin v}> = .None", StringComparison.Ordinal).Replace("let v0", "var v0", StringComparison.Ordinal) + "        let hw: Option<Inv{origin w}> = .None\n        var ww: [_ of _] = [Option<Option<Inv{w}>>.Some(v0@move)]\n        let e8: Option<ref{w}/ref{hq}/i32> = .None\n        return func [e1@move] (a: ref{p}/i32) -> i32 => a@follow\n    let g = f@move()\n    return g(y)\n", string.Empty },

        // the elements' common Type names a meet of their Origins, each a region of w in w's Type too (15.3.6): y, stored through w[0], reaches v0 (a leak
        // of safe code before: freed memory was read); and an inner local's declaration in an element.
        { "hole-two-i", "func sm<T>(t: T) -> T => t@move\nfunc k(y: ref/i32, hb: ref/i32) -> ref{hb}/i32\n    var v0 = hb\n    var v1 = hb\n    let w: [_ of _] = [sm<uniq/(ref/i32)>(v0@uniq), sm<uniq/(ref/i32)>(v1@uniq)]\n    w[0]@follow = y\n    return v0\n", "UnprovenOriginRelation_Kd: return v0" },
        { "hole-two-v", "func sm<T>(t: T) -> T => t@move\nfunc k(y: ref/i32, hb: ref/i32) -> ref{hb}/i32\n    y outlives hb\n    var v0 = hb\n    var v1 = hb\n    let w: [_ of _] = [sm<uniq/(ref/i32)>(v0@uniq), sm<uniq/(ref/i32)>(v1@uniq)]\n    w[0]@follow = y\n    return v0\n", string.Empty },
        { "hole-do-i", Held + HeldD + "    var w0: [_ of _] = label b: do\n        var t: Option<uniq/D{origin m}> = Option<uniq/D>.Some(v0@uniq)\n        exit to b [t@move]\n" + Store, "UnprovenOriginRelation_Kd: let g = func [v0@move] () -> ref{hb}/i32 => v0.v" },
        { "hole-do-v", Held + "    y outlives hb\n" + HeldD + "    var w0: [_ of _] = label b: do\n        var t: Option<uniq/D{origin m}> = Option<uniq/D>.Some(v0@uniq)\n        exit to b [t@move]\n" + Store, string.Empty },

        // a fit whose structure fails bounds nothing (SPEC 15.6.1, 10.2 One shared reference through layers; PLAN G1344): a source that then adapts gives the local what it
        // copies, never the layer around it, and one that does not gives a Type mismatch alone. ad-exclusive's layers meet (10.2), so the layer around is a bound of its own.
        // Labels: `artifacts/units/matchlocal/labels.txt`, `labels-b.txt`.
        { "ad-match-v", Lends + "ref{q and b}/i32\n    let t: ref/i32 = match o\n" + Arms + "    return t\n", string.Empty },
        { "ad-match-i", Lends + "ref{q}/i32\n    let t: ref/i32 = match o\n" + Arms + "    return t\n", "UnprovenOriginRelation_Kd: return t" },
        { "ad-alone-v", Lends + "ref{q}/i32\n    let t: ref/i32 = match o\n        .Some(let v) => v\n        .None => $abort(\"none\")\n    return t\n", string.Empty },
        { "ad-alone-i", Lends + "ref{b}/i32\n    let t: ref/i32 = match o\n        .Some(let v) => v\n        .None => $abort(\"none\")\n    return t\n", "UnprovenOriginRelation_Kd: return t" },
        { "ad-if-v", Lends + "ref{q and b}/i32\n    let t: ref/i32 = if c => p else => b\n    return t\n", string.Empty },
        { "ad-if-i", Lends + "ref{q}/i32\n    let t: ref/i32 = if c => p else => b\n    return t\n", "UnprovenOriginRelation_Kd: return t" },
        { "ad-yield-v", Lends + "ref{q and b}/i32\n    let t: ref/i32 = if c\n        yield p\n    else => b\n    return t\n", string.Empty },
        { "ad-yield-i", Lends + "ref{q}/i32\n    let t: ref/i32 = if c\n        yield p\n    else => b\n    return t\n", "UnprovenOriginRelation_Kd: return t" },
        { "ad-loop-v", Lends + "ref{q and b}/i32\n    for x in xs\n        let t: ref/i32 = if x > 0 => x else => b\n        return t\n    return $abort(\"none\")\n", string.Empty },
        { "ad-loop-i", Lends + "ref{q}/i32\n    for x in xs\n        let t: ref/i32 = if x > 0 => x else => b\n        return t\n    return $abort(\"none\")\n", "UnprovenOriginRelation_Kd: return t" },
        { "ad-payload-v", Lends + "Option<ref{q and b}/i32>\n    let t: Option<ref/i32> = .Some(if c => p else => b)\n    return t\n", string.Empty },
        { "ad-payload-i", Lends + "Option<ref{q}/i32>\n    let t: Option<ref/i32> = .Some(if c => p else => b)\n    return t\n", "UnprovenOriginRelation_Kd: return t" },
        { "ad-closure-v", Lends + "ref{q and b}/i32\n    let t: ref/i32 = match o\n" + Arms + "    let g = func [t] () -> ref{q and b}/i32 => t\n    return g()\n", string.Empty },
        { "ad-closure-i", Lends + "ref{q}/i32\n    let t: ref/i32 = match o\n" + Arms + "    let g = func [t] () -> ref{q}/i32 => t\n    return g()\n", "UnprovenOriginRelation_Kd: let g = func [t] () -> ref{q}/i32 => t" },
        { "ad-pair-v", "func f<s/T> {origin q} (o: Option<s{q}/T>, k: ref{q}/T, b: ref/T) -> ref{q and b}/T\n    s is ref\n    let t: ref/T = match o\n" + Arms + "    return t\n", string.Empty },
        { "ad-pair-i", "func f<s/T> {origin q} (o: Option<s{q}/T>, k: ref{q}/T, b: ref/T) -> ref{q}/T\n    s is ref\n    let t: ref/T = match o\n" + Arms + "    return t\n", "UnprovenOriginRelation_Kd: return t" },
        { "ad-exclusive-v", "func f {origin q} (u: ref/uniq{q}/i32, k: ref{q}/i32, c: bool) -> ref{u}/i32\n    let t: ref/i32 = if c => u else => k\n    return t\n", string.Empty },
        { "ad-exclusive-i", "func f {origin q} (u: ref/uniq{q}/i32, k: ref{q}/i32, c: bool) -> ref{q}/i32\n    let t: ref/i32 = if c => u else => k\n    return t\n", "UnprovenOriginRelation_Kd: return t" },
        { "ad-name-v", "func f {origin q} (o: Option<ref{q}/i32>, b: ref{q}/i32) -> i32\n    let near: i32 = 3\n    let t: ref/i32 = match o\n" + Arms + "    let e: ref{t}/i32 = b\n    return e@follow + t@follow\n", string.Empty },
        { "ad-name-i", "func f {origin q} (o: Option<ref{q}/i32>, b: ref{q}/i32) -> i32\n    let near: i32 = 3\n    let t: ref/i32 = match o\n" + Arms + "    let e: ref{t}/i32 = near@ref\n    return e@follow + t@follow\n", "UnsatisfiedOriginRelation_Kd: let e: ref{t}/i32 = near@ref" },
        { "ad-mismatch-i", "func f(s: ref/string, b: ref/i32, c: bool) -> ref{b}/i32\n    let t: ref/i32 = if c => s else => b\n    return t\n", "TypeMismatch_Kd: let t: ref/i32 = if c => s else => b" },
        { "ad-part-i", "func f(s: (ref/i32, i32), b: ref/i32) -> ref{b}/i32\n    let t: (ref/i32, i64) = s\n    return t.0\n", "TypeMismatch_Kd: let t: (ref/i32, i64) = s" },
    };

    [Theory]
    [MemberData(nameof(InitializerRegionRows))]
    public void AnInitializersOriginIsARegionOfItsLocal(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + MainDeclaration, records);

    // The ad rows' locals with a living main: what they hand out is read after the option and the array that lent it have gone.
    [Fact]
    public void ALocalOfAdaptedSourcesHandsOutWhatTheyLend()
    {
        var source = "func near {origin q} (o: Option<ref{q}/i32>, b: ref/i32) -> ref{q and b}/i32\n    let t: ref/i32 = match o\n" + Arms + "    return t\n" +
            "func first {origin q} (xs: ref/Array<ref{q}/i32>, b: ref/i32) -> ref{q and b}/i32\n    for x in xs\n        let t: ref/i32 = if x > 5 => x else => b\n        return t\n    return b\n" +
            "func use() -> i32\n    let x: i32 = 7\n    let y: i32 = 20\n    var sum: i32 = 0\n    var kept: ref/i32 = y@ref\n    if true\n        let o: Option<ref/i32> = .Some(x@ref)\n        kept = near(o, y)\n    sum += kept@follow\n" +
            "    if true\n        let xs: Array<ref/i32> = [x@ref]\n        kept = first(xs, y)\n    sum += kept@follow\n    return sum * 100 + near(.None, y)@follow\nConsole.writeLine(\"\\(use())\")\n";
        ScalarEmissionTest.EmitFixture("LocalRegionAdaptedSources", source, "1420\n");
    }

    // A warm rebind of unannotated `let`s whose initializers infer Origins with relations in their Types, bounded by each other and named by several
    // written Types, allocates nothing: the regions, their rows and the close's members are reused.
    // Not covered: `Option<Over{a: c, b: x}>` in d's Type, an own relation beside a bound of x, allocates a list per rebind (PLAN G3860).
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void AWarmRebindOfAnInitializersRegionsDoesNotAllocate()
    {
        var c = MinimalEmissionTest.Analyze(ViewD + OverType + "func f(w: ref/i32, z: ref/i32) -> i32\n" +
            "    let b: (Option<D{origin y}>, Option<D{origin u}>, Option<ref{u}/i32>, Option<Over{a: u, b: y}>, Option<Over{a: y, b: u}>) = (.None, .None, .Some(z), .None, .None)\n" +
            "    let d: (Option<D{origin x}>, Option<ref{x}/i32>) = (.Some(D.init(w)), .Some(z))\n    return 0\n" + MainDeclaration);
        var valid = c.Bind().IsComplete;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // tri's result and own3's are a meet of the Origins of two other arguments; own3's second one is a slot of its parameter's own Type.
    private const string MeetOfTwo = CopyD + "func tri {origin a, origin b} (x: Option<ref{a}/i32>, y: Option<ref{b}/i32>, z: Option<ref{a and b}/i32>) -> Option<ref{a and b}/i32> => z\n" +
        "func own3 {origin a, origin m} (y: Option<ref{a}/i32>, x: (Option<D{m}>, Option<ref{m}/i32>, Option<ref{a and m}/i32>)) -> Option<ref{a and m}/i32> => x.2\n" +
        "func got {origin a} (x: Option<ref{a}/i32>) -> ref{a}/i32\n    match x\n        .Some(let z) => return z\n        .None => return $abort(\"none\")\n";

    // c hands out as `{e}` what is `{d}`, read as d's candidate: p alone, or p and n.
    private const string HandsOut = "    let q: Option<ref{d}/i32> = .None\n    let c = func [q] (z: ref{d}/i32) -> ref{e}/i32 => z\n";
    private const string Lent = "func k<s/T>(p: ref/i32, m0: s/T, n: ref/i32, e: ref/i32) -> ref{e}/i32\n    s is owner or ref\n    p outlives e\n";
    private const string OverD = "    var d = p\n    let a0: Option<ref{d}/i32> = .None\n    let a1: Option<ref{d}/i32> = .None\n";

    // SPEC 15.3.6, 15.6.5, 15.4.4 (PLAN G3166): `n outlives (d and r)` bounds what the meet is once r has its value. Where r is a region of the same declaration, or of the same call, it has none
    // when the relation is formed, and with the value d the meet is d, so n is a bound of d and c needs `n outlives e`: without it n came out as `{e}`, and freed memory was read. m is named
    // by a layer of its own local (own-layer) or stands beside another slot of it (own-two); the call's region has it from its arguments
    // (call, call-own, a local function's in call-local), a call in a condition and in a loop.
    // Labels: blind, `artifacts/units/f-blind-1225gg/notes.md` (.73 to .93), the author's for own-two, call-cond and call-loop.
    [Theory]
    [InlineData("own", "    let x: (Option<D{origin m}>, Option<ref{m}/i32>, Option<ref{d and m}/i32>) = (.None, a0, .Some(n))\n" + HandsOut + "    return c(got(x.2))\n")]
    [InlineData("own-two", "    let x: (Option<D{origin m}>, Option<D{origin k}>, Option<ref{m}/i32>, Option<ref{k}/i32>, Option<ref{m and k}/i32>) = (.None, .None, a0, a1, .Some(n))\n" + HandsOut + "    return c(got(x.4))\n")]
    [InlineData("own-layer", "    let x: (Option<D{origin m}>, Option<ref{m}/i32>, Option<ref{d and m}/ref{n}/i32>) = (.None, a0, .None)\n" + HandsOut + "    return c(d)\n")]
    [InlineData("call", "    let r = tri(a0, a1, .Some(n))\n" + HandsOut + "    return c(got(r))\n")]
    [InlineData("call-own", "    let r = own3(a1, (.None, a0, .Some(n)))\n" + HandsOut + "    return c(got(r))\n")]
    [InlineData("call-local", "    func jn {origin a, origin m} (y: Option<ref{a}/i32>, x: (Option<D{m}>, Option<ref{m}/i32>, Option<ref{a and m}/i32>)) -> Option<ref{a and m}/i32> => x.2\n    let r = jn(a1, (.None, a0, .Some(n)))\n" + HandsOut + "    return c(got(r))\n")]
    [InlineData("call-cond", HandsOut + "    match tri(a0, a1, .Some(n))\n        .Some(_) => d = p\n        .None => ()\n    return c(d)\n")]
    [InlineData("call-loop", HandsOut + "    var i = 0\n    while i < 2\n        let r = tri(a0, a1, .Some(n))\n        d = got(r)\n        i += 1\n    return c(d)\n")]
    public void ABoundOfAMeetIsReadAgainWhereItsRegionGetsAValue(string form, string body)
    {
        var program = MeetOfTwo + Lent + "#" + OverD + body + MainDeclaration;
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", program.Replace("#", string.Empty, StringComparison.Ordinal), "UnprovenOriginRelation_Kd: let c = func [q] (z: ref{d}/i32) -> ref{e}/i32 => z");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", program.Replace("#", "    n outlives e\n", StringComparison.Ordinal), string.Empty);
    }

    // The same where m has the value d where s is ref alone (own-case), and where d has no bound of its own, a slot of a local without a value (own-give; rejected before, PLAN G3166): the meet
    // gives it n, so c is proven by `n outlives e` alone. Labels: blind, the same notes (.75 to .93).
    [Theory]
    [InlineData("own-case", "s", "    var d = p\n    let a0: Option<s{d}/i32> = .None\n", "d", "z@follow@s")]
    [InlineData("own-give", "ref", "    var w0: Option<D{origin w}> = .None\n    let a0: Option<ref{w}/i32> = .None\n", "w", "z")]
    public void ABoundOfAMeetIsReadAgainInEachCaseAndAlone(string form, string layer, string local, string region, string read)
    {
        var close = $"let c = func [q] (z: ref{{{region} and m}}/i32) -> {layer}{{e}}/i32 => {read}";
        var program = MeetOfTwo + Lent.Replace("-> ref{e}/i32", $"-> {layer}{{e}}/i32", StringComparison.Ordinal) + "#" + local +
            $"    let x: (Option<D{{origin m}}>, Option<{layer}{{m}}/i32>, Option<ref{{{region} and m}}/i32>) = (.None, a0@move, .Some(n))\n    let q: Option<ref{{{region} and m}}/i32> = .None\n    {close}\n    return c(got(x.2))\n" + MainDeclaration;
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", program.Replace("#", string.Empty, StringComparison.Ordinal), $"UnprovenOriginRelation_Kd: {close}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", program.Replace("#", "    n outlives e\n", StringComparison.Ordinal), string.Empty);
    }

    // own-give with a living main (PLAN G3166): n, the one bound of w, comes only through the meet, and what is handed out by it is read after the block that lent the other argument. Rejected before.
    // Its closed leak is refused above, as `own-i`: without `n outlives e`, n lent by a block came out as `{e}`, and `after drop 91` was read from freed memory at O0 and O2.
    [Fact]
    public void AMeetThatAloneBoundsARegionHandsOutItsValue()
    {
        var source = MeetOfTwo + Lent + "    n outlives e\n    var w0: Option<D{origin w}> = .None\n    let a0: Option<ref{w}/i32> = .None\n" +
            "    let x: (Option<D{origin m}>, Option<ref{m}/i32>, Option<ref{w and m}/i32>) = (.None, a0, .Some(n))\n" +
            "    let q: Option<ref{w}/i32> = .None\n    let c = func [q] (z: ref{w}/i32) -> ref{e}/i32 => z\n    return c(got(x.2))\n" +
            "func use() -> i32\n    let ok: i32 = 7\n    var keep: ref/i32 = ok@ref\n    if true\n        let gone: Array<i32> = [1, 2, 3]\n        keep = k(ok@ref, gone[0]@ref, ok@ref, ok@ref)\n    return keep@follow\nConsole.writeLine(\"\\(use())\")\n";
        ScalarEmissionTest.EmitFixture("MeetReadAgain", source, "7\n");
    }

    // A warm rebind of a declaration and a call whose meets are read again allocates nothing: the bounds that wait are reused with their rows.
    [Fact]
    [Trait("Purpose", "Allocation")]
    public void AWarmRebindOfMeetsReadAgainDoesNotAllocate()
    {
        var c = MinimalEmissionTest.Analyze(MeetOfTwo + Lent + "    n outlives e\n" + OverD + "    let x: (Option<D{origin m}>, Option<ref{m}/i32>, Option<ref{d and m}/i32>) = (.None, a0, .Some(n))\n" +
            "    let r = own3(a1, (.None, a0, .Some(n)))\n" + HandsOut + "    return c(got(r))\n" + MainDeclaration);
        var valid = c.Bind().IsComplete;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    private const string CurStruct = "struct Cur {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n";

    // SPEC 15.4.4, 15.3.6: a Name that a local's Function Type names in an input is one Origin for every call, read over all its bounds: of two functions
    // the one that each fits, a meet of two Names, what the callback keeps, in a tuple, and with a condition that the result's Type states.
    [Theory]
    [InlineData("join-v", CurStruct + "func g(c: bool, q: ref/i32, t: ref/i32, hq: (Cur{q}) -> i32, ht: (Cur{t}) -> i32) -> i32\n    q outlives t\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}) -> i32 = if c => hq@move else => ht@move\n    return f(Cur.init(q))\n", "")]
    [InlineData("join-i", CurStruct + "func g(c: bool, q: ref/i32, t: ref/i32, hq: (Cur{q}) -> i32, ht: (Cur{t}) -> i32) -> i32\n    q outlives t\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}) -> i32 = if c => hq@move else => ht@move\n    return f(Cur.init(t))\n", "UnprovenOriginRelation_Kd: let f: (Cur{k}) -> i32 = if c => hq@move else => ht@move")]
    [InlineData("unrelated-i", CurStruct + "func g(c: bool, q: ref/i32, t: ref/i32, hq: (Cur{q}) -> i32, ht: (Cur{t}) -> i32) -> i32\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}) -> i32 = if c => hq@move else => ht@move\n    return f(Cur.init(q))\n", "UnprovenOriginRelation_Kd: let f: (Cur{k}) -> i32 = if c => hq@move else => ht@move")]
    [InlineData("meet-v", CurStruct + "func g(q: ref/i32) -> i32\n    var kSlot: Option<Ink{origin k}> = .None\n    var jSlot: Option<Ink{origin j}> = .None\n    let f: (Cur{k}, Cur{j}, ref{k and j}/i32) -> i32 = func [] (a: Cur{q}, b: Cur{q}, c: ref{q}/i32) => 0\n    return f(Cur.init(q), Cur.init(q), q)\n", "")]
    [InlineData("kept-v", CurStruct + "func g(q: ref/i32, kept: uniq/Array<ref{q}/i32>)\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}, uniq/Array<ref{k}/i32>) -> () = func [] (a, into) => into.append(a.item)\n    f(Cur.init(q), kept)\n", "")]
    [InlineData("kept-i", CurStruct + "func g(kept: uniq/Array<ref/i32>)\n    var kSlot: Option<Ink{origin k}> = .None\n    let f: (Cur{k}, uniq/Array<ref{k}/i32>) -> () = func [] (a, into) => into.append(a.item)\n    let one: i32 = 1\n    f(Cur.init(one@ref), kept)\n", "UnsatisfiedOriginRelation_Kd: f(Cur.init(one@ref), kept)")]
    [InlineData("tuple-v", CurStruct + "func g(q: ref/i32) -> ref{q}/i32\n    var kSlot: Option<Ink{origin k}> = .None\n    let p: ((Cur{k}) -> ref{k}/i32, i32) = (func [] (c) => c.item, 1)\n    return p.0(Cur.init(q))\n", "")]
    [InlineData("premise-v", CurStruct + "struct Kept {origin s}\n    s outlives static\n    public let v: Option<ref{s}/i32>\n    public init(v: Option<ref{s}/i32>) => self.v = v\nfunc f(s: ref{static}/i32)\n    var jSlot: Option<Ink{origin j}> = .None\n    let g: (Cur{j}) -> Kept{j} = func [] (c) => Kept.init(.Some(c.item))\n    let h = g(Cur.init(s))\n", "")]
    [InlineData("premise-i", CurStruct + "struct Kept {origin s}\n    s outlives static\n    public let v: Option<ref{s}/i32>\n    public init(v: Option<ref{s}/i32>) => self.v = v\nfunc f(s: ref/i32)\n    var jSlot: Option<Kept{origin j}> = .None\n    let g: (Cur{j}) -> Kept{j} = func [] (c) => Kept.init(.Some(c.item))\n    let h = g(Cur.init(s))\n", "UnprovenOriginRelation_Kd: let h = g(Cur.init(s))")]
    public void AnInputsNameIsReadOverAllItsBounds(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + LocalOriginClauseTest.InkType + "public func main() => ()\n", records);

    // SPEC 15.6.5 (PLAN G4334): the region of a `var` local that an equality of its declaration fixes is read as the Origin it is fixed at, as a `let` local's is, so a later use that relates it to
    // another Origin asks for the relation of those two Origins and lowers neither. Each program stands beside its twin whose two locals keep one borrow.
    [Theory]
    [InlineData("var h: Kept{origin x} = Kept.init(.Some(p))", "var c: Kept{origin y} = Kept.init(.Some(q))", "let l: Option<ref{y}/ref{x}/i32> = .None")]
    [InlineData("var h: Kept{origin x} = made(p)", "var c: Kept{origin y} = made(q)", "let l: Option<ref{y}/ref{x}/i32> = .None")]
    [InlineData("let h: Kept{origin x} = Kept.init(.Some(p))", "var c: Kept{origin y} = Kept.init(.Some(q))", "let l: Option<ref{y}/ref{x}/i32> = .None")]
    [InlineData("var h: Option<Kept{origin x}> = .Some(Kept.init(.Some(p)))", "var c: Option<Kept{origin y}> = .Some(Kept.init(.Some(q)))", "let l: Option<ref{y}/ref{x}/i32> = .None")]
    [InlineData("var h: Array<Kept{origin x}> = [Kept.init(.Some(p))]", "var c: Array<Kept{origin y}> = [Kept.init(.Some(q))]", "let l: Option<ref{y}/ref{x}/i32> = .None")]
    [InlineData("var h = Kept.init(.Some(p))", "var c = Kept.init(.Some(q))", "longer(h@ref, c@ref)")]
    [InlineData("var h = Kept.init(.Some(p))", "var c = Kept.init(.Some(q))", "h.put(q)")]
    [InlineData("var h: Kept{origin x} = Kept.init(.Some(p))", "var c: Kept{origin y} = Kept.init(.Some(q))", "same(h@ref, c@ref)")]
    public void ALaterUseLowersNoRegionThatItsDeclarationFixes(string first, string second, string use)
    {
        string Program(string kept) => Exact + $"func keep(p: ref/i32, q: ref/i32) -> ()\n    {first}\n    {kept}\n    {use}\n";
        var records = CompilationTestHelper.RecordsAtLines(Program(second));
        Assert.True(records.Length > 0 && records.All(static x => x.StartsWith("UnprovenOriginRelation_Kd: ", StringComparison.Ordinal)), $"{first}; {use}: [{string.Join(" | ", records)}]");
        CompilationTestHelper.AssertRecordsAtLines($"{first}; {use}, one borrow", Program(second).Replace("(q)", "(p)", StringComparison.Ordinal), string.Empty);
    }

    // What nothing of its declaration fixes is lowered by each later use, so that two such locals may be related (SPEC 15.3.6).
    [Fact]
    public void ALaterUseLowersARegionThatItsDeclarationLeavesOpen()
        => CompilationTestHelper.AssertRecordsAtLines(
            "filled later",
            Exact + "func keep(p: ref/i32, q: ref/i32) -> ()\n    var h: Kept{origin x} = Kept.init(.None)\n    var c: Kept{origin y} = Kept.init(.None)\n    h.put(p)\n    c.put(q)\n    same(h@ref, c@ref)\n    let l: Option<ref{y}/ref{x}/i32> = .None\n",
            string.Empty);
}
