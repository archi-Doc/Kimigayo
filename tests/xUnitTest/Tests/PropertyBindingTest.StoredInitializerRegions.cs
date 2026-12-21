// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A stored Property's Type taken from its initializer names no local region of that initializer (Binding.StoredInitializerType).</summary>
public partial class PropertyBindingTest
{
    private const string PayloadE = "enum E {a}\n    A(ref/i32 during a)\n    B\n";
    private const string MainUnit = "public func main() => ()\n";

    // SPEC 15.3.2 ("initializers never infer it"), 11.6 ("Storage binds every required Origin explicitly"), 15.4.2; the owner's O-1066
    // (B): an initializer is an executable body for its own inference regions, but none of them leaves as a hidden Origin of the stored
    // Type; a region whose published value is no local region leaves as that value. I (MissingOriginBinding_Kd at the initializer, the
    // node that delivers the value; no record at a use): a Field `let` and `var` and a group `var` of a payload-free Case, a Case with a
    // Never payload (r28), a constructor and a function call whose Origin no argument gives (a Field and a group; dev accepted the Field
    // twins), a generic call's Type slot, a `match` join, a `do` local's region, a generic struct's Case, a Case nested in `.Some` (r27),
    // the generic Field (r30), a generic struct with its own Origin slot, which only an annotation binds (q02), an array literal of two
    // Cases (q03), a group Property reading another that failed, which reads a failed declaration (q05, rule W), and a `do` local `t`
    // leaving through the stored Type whose region's value is a call's region with no candidate (also in a struct with its own slot) or
    // another local's region (`t = u@move`). O-1066 (B): where the region was nested, the record moves from the construction
    // to the stored Property's initializer (r27 5:32, p-f-id-i 9:25, p-f-match-i 9:15 and 10:15, q03 5:22 and 5:27 on dev). V: the stored
    // Type names no local region (`i32` read from a call, O-1066 (B)'s four, a default value, which has no stored Type), a `do` initializer
    // whose value is `i32`, a Type parameter, an annotation, a function value, an explicit `static`, an inferred `static` (a call returning
    // `E during static`, q09; an enum's clause `origin a outlives static`, q28), and a `do` local `let t` whose region's published value is
    // `static` or the struct's own slot `a`, which the stored Type names in its place (m-dost-v, w-dorefst-v, k-dovarsl-v: CheckFaulted_Kd
    // on dev). EnumBindingTest holds the group `let` pair.
    [Theory]
    [InlineData(PayloadE + "struct S\n    public let e = E.B\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // l-field-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // p-f-case-var-i
    [InlineData(PayloadE + "group H\n    public var g = E.B\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // p-g-case-var-i
    [InlineData(PayloadE + "struct S\n    public let e = E.A($abort(\"x\"))\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // p-f-case-never-i
    [InlineData("struct H {a}\n    public let n: i32\n    public init(x: ref/i32 during a) => self.n = 1\nstruct S\n    public let h = H.init($abort(\"x\"))\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // l-field-fn-i
    [InlineData("struct H {a}\n    public let n: i32\n    public init(x: ref/i32 during a) => self.n = 1\ngroup G\n    public let g = H.init($abort(\"x\"))\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // l-static-fn-i
    [InlineData(PayloadE + "group F\n    public func mk(x: ref/i32 during a) -> E during a => E.B\n    public func id<T>(v: T) -> T => v@move\n    public func one(x: ref/i32) -> i32 => 1\nstruct S\n    public let e = F.mk($abort(\"x\"))\n" + MainUnit, "MissingOriginBinding_Kd 9:20")] // p-f-fn-i
    [InlineData(PayloadE + "group F\n    public func mk(x: ref/i32 during a) -> E during a => E.B\n    public func id<T>(v: T) -> T => v@move\n    public func one(x: ref/i32) -> i32 => 1\ngroup H\n    public let g = F.mk($abort(\"x\"))\n" + MainUnit, "MissingOriginBinding_Kd 9:20")] // p-g-fn-i
    [InlineData(PayloadE + "group F\n    public func mk(x: ref/i32 during a) -> E during a => E.B\n    public func id<T>(v: T) -> T => v@move\n    public func one(x: ref/i32) -> i32 => 1\nstruct S\n    public let e = F.id(E.B)\n" + MainUnit, "MissingOriginBinding_Kd 9:20")] // p-f-id-i
    [InlineData(PayloadE + "enum K\n    X\n    Y\nstruct S\n    public let e = match K.X\n        .X => E.B\n        .Y => E.B\n" + MainUnit, "MissingOriginBinding_Kd 8:20")] // p-f-match-i
    [InlineData(PayloadE + "struct S\n    public let e = label w: do\n        let x = E.B\n        exit to w x@move\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // p-f-do-i
    [InlineData("enum EW<T> {a}\n    A(ref/T during a)\n    B\nstruct S<T>\n    public let e = EW<T>.B\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // p-gen-case-i
    [InlineData(PayloadE + "struct S<T> {r}\n    public let e = E.B\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // q02
    [InlineData(PayloadE + "struct S\n    public let xs = [E.B, E.B]\n" + MainUnit, "MissingOriginBinding_Kd 5:21")] // q03
    [InlineData(PayloadE + "group G\n    public var g = E.B\n    public var h = G.g\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // q05
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d = label w: do\n        let t = O.init(p: .None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "MissingOriginBinding_Kd 6:20")] // p-m-dost-i
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d = label w: do\n        let u = O.init(p: .None)\n        let t = u@move\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32, z: ref/i32 during static) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "MissingOriginBinding_Kd 6:20")] // p-w-dorefst-i
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S {a}\n    public let d = label w: do\n        let t = O.init(p: .None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(s: ref/S{q}) -> Option<ref/i32 during q.a> => s.d.p\n\n" + MainUnit, "MissingOriginBinding_Kd 6:20")] // p-k-dovarsl-i
    [InlineData(PayloadE + "struct S\n    public let o = Option.Some(E.B)\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // r27-field-nested-i
    [InlineData(PayloadE + "struct S<T>\n    public let e = E.B\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // r30-field-generic-i
    [InlineData("struct H {a}\n    public let n: i32\n    public init(x: ref/i32 during a) => self.n = 1\nstruct S\n    public let n = H.init($abort(\"x\")).n\n" + MainUnit, "")] // s-field-n
    [InlineData("struct H {a}\n    public let n: i32\n    public init(x: ref/i32 during a) => self.n = 1\ngroup G\n    public let n = H.init($abort(\"x\")).n\n" + MainUnit, "")] // s-static-n
    [InlineData(PayloadE + "func takeE(e: E) -> i32 => 0\nfunc f(n: i32 = takeE(E.B)) -> i32 => n\n" + MainUnit, "")] // r13-default-take-s
    [InlineData("struct H {a}\n    public let n: i32\n    public init(x: ref/i32 during a) => self.n = 1\nfunc takeH(h: H) -> i32 => 0\nfunc f(n: i32 = takeH(H.init($abort(\"x\")))) -> i32 => n\n" + MainUnit, "")] // r13b-default-take-fn-s
    [InlineData(PayloadE + "func f(e: E during static = E.B) -> i32 => 0\n" + MainUnit, "")] // p-def-ann-v
    [InlineData(PayloadE + "struct S\n    public let n = label w: do\n        let x = E.B\n        exit to w 1\n" + MainUnit, "")] // p-f-do-v
    [InlineData("enum W<T>\n    Some(T)\n    None\nstruct S<T>\n    public let o = W<T>.None\n" + MainUnit, "")] // p-gen-param-v
    [InlineData(PayloadE + "struct S {r}\n    public let e: E during r = E.B\n" + MainUnit, "")] // p-f-ann-slot-v
    [InlineData("struct S\n    public let f = func (x: ref/i32) => 1\n" + MainUnit, "")] // p-f-clo-v
    [InlineData("group F\n    public func id<T>(v: T) -> T => v@move\n    public func one(x: ref/i32) -> i32 => 1\nstruct S\n    public let f = F.one\n" + MainUnit, "")] // p-f-fnref-v
    [InlineData("struct S\n    public let o = Option<ref/i32 during static>.None\n" + MainUnit, "")] // p-f-opt-static-v
    [InlineData(PayloadE + "group F\n    public func st() -> E during static => E.B\nstruct S\n    public let e = F.st()\n" + MainUnit, "")] // q09
    [InlineData("enum K {a}\n    origin a outlives static\n    A(ref/i32 during a)\n    B\nstruct S\n    public let e = K.B\n" + MainUnit, "")] // q28
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d = label w: do\n        let t = O.init(p: Option<ref/i32 during static>.None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "")] // m-dost-v
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d = label w: do\n        let t = O.init(p: Option<ref/i32 during static>.None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32, z: ref/i32 during static) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "")] // w-dorefst-v
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S {a}\n    public let d = label w: do\n        let t = O.init(p: Option<ref/i32 during a>.None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(s: ref/S{q}) -> Option<ref/i32 during q.a> => s.d.p\n\n" + MainUnit, "")] // k-dovarsl-v
    public void AStoredTypeFromItsInitializerNamesNoLocalRegion(string source, string records) => AssertRecordsAt(source, records);

    // SPEC 15.3.2, 11.6, 15.3.6, 8.15.2 (O-1066 (B); O-799 (P)): where the stored Type still names a local region whose value is not one
    // Origin yet (Binding.ReadRegionState, Undecided), the initializer is the located Unsupported_Kd: a `do` local `var t`, whose region
    // answers only once the layer unit is bound (k-dovarrd-v: V, CheckFaulted_Kd on dev; its twin p-k-dovarrd-i, I by SPEC: no value), and
    // a call's region whose value differs by Semantics case, `static` where `s` is owner and `b` where it is ref, which the stored Type's
    // one Origin cannot carry (p-case-v, V; accepted on dev). Its twin has no value where `s` is owner (p-case-i, I: MissingOriginBinding_Kd,
    // accepted on dev). A value that is one Origin in every case but a temporary of the body stays MissingOriginBinding_Kd (q23, I).
    [Theory]
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d = label w: do\n        var t = O.init(p: Option<ref/i32 during static>.None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "Unsupported_Kd 6:20")] // k-dovarrd-v
    [InlineData("struct O {a}\n    public let p: Option<ref/i32 during a>\n    public init(p: Option<ref/i32 during a>) => self.p = p\n\nstruct S\n    public let d = label w: do\n        var t = O.init(p: .None)\n        exit to w t@move\n    public init() => ()\n\nfunc h(x: ref/i32) -> Option<ref/i32 during x>\n    var s = S.init()\n    return s.d.p\n\n" + MainUnit, "Unsupported_Kd 6:20")] // p-k-dovarrd-i
    [InlineData("group G\n    public func f<s2/U>(x: Option<s2/U during q>, y: Option<ref/i32 during q>) -> Option<ref/i32 during q>\n        s2 is owner or ref\n        return y\n\nstruct S<s/T> {b}\n    s is owner or ref\n    public let k: ref/i32 during b\n    public let d = G.f(Option<s/i32 during b>.None, Option<ref/i32 during static>.None)\n    public init(k: ref/i32 during b) => self.k = k\n\n" + MainUnit, "Unsupported_Kd 9:20")] // p-case-v
    [InlineData("group G\n    public func f<s2/U>(x: Option<s2/U during q>, y: Option<ref/i32 during q>) -> Option<ref/i32 during q>\n        s2 is owner or ref\n        return y\n\nstruct S<s/T> {b}\n    s is owner or ref\n    public let k: ref/i32 during b\n    public let d = G.f(Option<s/i32 during b>.None, .None)\n    public init(k: ref/i32 during b) => self.k = k\n\n" + MainUnit, "MissingOriginBinding_Kd 9:20")] // p-case-i
    [InlineData("enum E {a}\n    A(ref/i32 during a)\n    B\ngroup G\n    public let e = E.A(7)\n" + MainUnit, "MissingOriginBinding_Kd 5:20")] // q23-tmp-group
    public void AStoredTypeWhoseLocalRegionHasNoSingleValueYetIsTheLocatedLimit(string source, string records) => AssertRecordsAt(source, records);

    // SPEC 15.3.2, 11.6, 15.6 (O-1066 (B); the route attacker's programs of c1b-3 commit L): a Field `var e = E.B` written, read, moved,
    // borrowed, held by a Closure, an Owned use, a generic struct, a constructor, a static Property, and the call twins (a-call-var-i,
    // b-call-ctor-i: CheckFaulted_Kd on dev and L). Each is refused at the Field's initializer and its uses read a failed declaration
    // (rule W), never the initializer's region (CheckFaulted_Kd, BU-102, on L); records that are each program's own (a Closure's or Owned's
    // Constraint, a located limit, a Loan conflict) stay. The annotated control pair reads its Loans by its real cause.
    [Theory]
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // a-var-local-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\nfunc mk() -> S\n    var s = S.init()\n    let xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    return s@move\npublic func main()\n    let s = mk()\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // a-ret-heap-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\n    public init(x: ref/i32) => self.e = E.A(x)\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    let s = S.init(xs[0]@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // a-ctor-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\ngroup G\n    public var g = S.init()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\nfunc store()\n    let xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    G.g.e = E.A(xs[0]@ref)\npublic func main()\n    store()\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(G.g@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20; UnprovenConstraint_Kd 7:12; Unsupported_Kd 19:31")] // a-owned-static-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\nfunc f(x: ref/i32) -> i32\n    var s = S.init()\n    s.e = E.A(x)\n    need(s@move)\n    return 0\n" + MainUnit, "MissingOriginBinding_Kd 5:20; UnprovenConstraint_Kd 12:5")] // a-owned-need-i
    [InlineData(PayloadE + "struct W<T>\n    public var e = E.B\n    public var t: T\n    public init(t: T) => self.t = t@move\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek<T>(s: ref/W<T>) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = W.init(1)\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // a-gen-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\nfunc mk() -> () -> i32\n    var s = S.init()\n    let xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    return func [s@move] () -> i32 => peek(s@ref)\npublic func main()\n    let f = mk()\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(f())\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20; UnprovenConstraint_Kd 15:12")] // a-clo-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc take(s: ref/S) -> ref/i32\n    match s.e\n        .A(let r) => return r@follow\n        .B => $abort(\"b\")\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    let t = take(s@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(t@follow)\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // a-match-out-i
    [InlineData("struct H {a}\n    public var p: Option<ref/i32 during a> = .None\n    public init() => ()\nstruct S\n    public var h = H.init()\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.h.p\n        .Some(let r) => return r@follow@follow\n        .None => return 0\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.h.p = .Some(xs[0]@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // a-call-var-i
    [InlineData(PayloadE + "struct S {r}\n    public var e: E during r = E.B\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "ComparisonLoanConflict_Kd 16:13")] // c-ann-var-local-i
    [InlineData(PayloadE + "struct S {r}\n    public var e: E during r = E.B\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    s.e = E.A(xs[0]@ref)\n    Console.writeLine(\"\\(peek(s@ref))\")\n", "")] // c-ann-var-local-v
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\nfunc put<T>(slot: uniq/T, v: T) => slot@follow = v@move\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    put(s.e@uniq, E.A(xs[0]@ref))\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // b-put-gen-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    Kimi.Intrinsics.replace(s.e@uniq, with: E.A(xs[0]@ref))\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // b-replace-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    let t = E.A(xs[0]@ref)\n    s.e = t@move\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // b-via-local-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\nfunc set(s: uniq/S, x: ref/i32) => s.e = E.A(x)\npublic func main()\n    var s = S.init()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    set(s@uniq, xs[0]@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // b-setter-fn-i
    [InlineData("enum E {a}\n    A(uniq/i32 during a)\n    B\nstruct S\n    public var e = E.B\nfunc bump(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    var x: i32 = 7\n    s.e = E.A(x@uniq)\n    x = 91\n    Console.writeLine(\"\\(bump(s@ref)) \\(x)\")\n", "MissingOriginBinding_Kd 5:20")] // b-uniq-pay-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\ngroup G\n    public let k: i32 = 7\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    var s = S.init()\n    s.e = E.A(G.k@ref)\n    Console.writeLine(\"\\(peek(s@ref))\")\n", "MissingOriginBinding_Kd 5:20; Unsupported_Kd 14:15")] // b-static-src-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc need<A>(v: A) -> ()\n    A is Owned\n    return ()\npublic func main()\n    need(S.init())\n", "MissingOriginBinding_Kd 5:20; UnprovenConstraint_Kd 10:5")] // b-owned-only-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    let s = S.init()\n    Console.writeLine(\"\\(peek(s@ref))\")\n", "MissingOriginBinding_Kd 5:20")] // b-read-only-i
    [InlineData("struct H {a}\n    public var p: Option<ref/i32 during a> = .None\n    public init() => ()\nstruct S\n    public var h = H.init()\n    public init(x: ref/i32) => self.h.p = .Some(x)\nfunc consume<T>(value: T) => ()\nfunc inspect<T>(value: ref/T) => ()\nfunc peek(s: ref/S) -> i32\n    match s.h.p\n        .Some(let r) => return r@follow@follow\n        .None => return 0\npublic func main()\n    var xs: Array<i32> = [7, 7, 7, 7, 7, 7, 7, 7]\n    let s = S.init(xs[0]@ref)\n    consume(xs@move)\n    let ys: Array<i32> = [91, 91, 91, 91, 91, 91, 91, 91]\n    Console.writeLine(\"\\(peek(s@ref))\")\n    inspect(ys)\n", "MissingOriginBinding_Kd 5:20")] // b-call-ctor-i
    [InlineData(PayloadE + "struct S\n    public var e = E.B\n    public init()\n        let y: i32 = 7\n        self.e = E.A(y@ref)\nfunc clobber(n: i32) -> i32\n    let a: i32 = n\n    let b: i32 = n + a\n    return b\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    let s = S.init()\n    let z = clobber(91)\n    Console.writeLine(\"\\(peek(s@ref)) \\(z)\")\n", "MissingOriginBinding_Kd 5:20")] // b-ctor-local-i
    [InlineData(PayloadE + "struct S\n    public var e = label w: do\n        let y: i32 = 7\n        exit to w E.A(y@ref)\nfunc clobber(n: i32) -> i32\n    let a: i32 = n\n    let b: i32 = n + a\n    return b\nfunc peek(s: ref/S) -> i32\n    match s.e\n        .A(let r) => return r@follow@follow\n        .B => return 0\npublic func main()\n    let s = S.init()\n    let z = clobber(91)\n    Console.writeLine(\"\\(peek(s@ref)) \\(z)\")\n", "ComparisonLoanConflict_Kd 6:9")] // b-init-do-i
    public void AStoredPropertyInitializerRegionReachesNoUse(string source, string records) => AssertRecordsAt(source, records);

    private static void AssertRecordsAt(string source, string records)
    {
        var lines = source.Split('\n');
        Assert.Equal(
            records.Length == 0 ? [] : records.Split("; "),
            DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + Position(x.Span)));

        string Position(Kimi.Diagnostics.SourceSpan? span)
        {
            if (span is not { } value)
            {
                return string.Empty;
            }

            var line = 0;
            var start = 0;
            while (line < lines.Length && start + lines[line].Length < value.Start)
            {
                start += lines[line].Length + 1;
                line++;
            }

            return $" {line + 1}:{value.Start - start + 1}";
        }
    }
}
