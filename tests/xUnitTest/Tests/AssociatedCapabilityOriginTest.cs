// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public class AssociatedCapabilityOriginTest
{
    private const string Next = "contract Read<E>\n    func get(self: ref/Self) -> E\ncontract C\n    associate Next is C\n" +
        "    associate Item(step) is Read<ref/i32 during step>\n";

    private const string Pull = "func pull<R>(value: ref/R, other: ref/i32 during a) -> ref/i32 during a\n    R is Read<ref/i32 during a>\n" +
        "    return value.get()\n";

    private const string Pair = "contract Read2<E, F>\n    func first(self: ref/Self) -> E\n    func second(self: ref/Self) -> F\ncontract C\n" +
        "    associate Next is C\n    associate Pair(x, y) is Read2<ref/i32 during x, ref/i32 during y>\n";

    private const string Concrete =
        "contract Read<E>\n    func get(self: ref/Self) -> E\ncontract C\n    associate Item(step) is Read<ref/i32 during step>\nstruct Reader {source}\n    Self is Read<ref/i32 during source>\n    let value: ref/i32 during source\n    public init(value: ref/i32 during source) => self.value = value\n    public func get(self: ref/Self) -> ref/i32 during source => self.value\nstruct S\n    Self is C\n    associate Item(a) is Reader during a\n    public init() => ()\nfunc relay<I>(marker: ref/I, value: ref/I.Item(a), other: ref/i32 during a) -> ref/i32 during a\n    I is C\n    return value.get()\nfunc read(value: ref/i32 during a) -> ref/i32 during a\n    let marker = S.init()\n    let reader = Reader.init(value)\n    return relay(marker@ref, reader@ref, value)\n";

    private const string Family = "contract K\n    associate X(step)\n";

    [Theory]
    [InlineData("a", true)]
    [InlineData("b", false)]
    public void FamilyCapabilitySubstitutesItsOriginArgument(string result, bool valid)
    {
        var source = "contract Read<E>\n    func get(self: ref/Self) -> E\ncontract C\n    associate Item(step) is Read<ref/i32 during step>\nfunc relay<I>(value: ref/I.Item(a), other: ref/i32 during b) -> ref/i32 during " + result + "\n    I is C\n    return value.get()";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // R7-C2c2 c2-2 row (2) (SPEC 8.5.1, 8.5.4: an associated Type's Origin arguments are applied positionally, per use): at depth 2 the
    // clause row of `I.(C).Next is C` is taken at the use's Origins, as row (1) takes a fact's: o2 (the use's `a` for the clause's
    // `step`), rv4 (the use's own Origin spelled `step`: by binder, not by name), rv5 (two Origins, `Pair(b, a)`, by position). Each
    // with its invalid twin. Until C3 row (1) also reaches o2 through the eager derived facts (design-c22 §7.1).
    [Theory]
    [InlineData("o2", Next + "func relay<I>(value: ref/I.(C).Next.(C).Item(a), other: ref/i32 during b) -> ref/i32 during a\n    I is C\n    return value.get()\n", "")]
    [InlineData("o2n", Next + "func relay<I>(value: ref/I.(C).Next.(C).Item(a), other: ref/i32 during b) -> ref/i32 during b\n    I is C\n    return value.get()\n", "MissingOriginBinding_Kd: func relay<I>(value: ref/I.(C).Next.(C).Item(a), other: ref/i32 during b) -> ref/i32 during b")]
    [InlineData("rv4", Next + Pull + "func relay<I>(value: ref/I.(C).Next.(C).Item(step), other: ref/i32 during step) -> ref/i32 during step\n    I is C\n    return pull(value, other)\n", "")]
    [InlineData("rv4n", Next + Pull + "func relay<I>(value: ref/I.(C).Next.(C).Item(b), other: ref/i32 during step) -> ref/i32 during step\n    I is C\n    return pull(value, other)\n", "MissingOriginBinding_Kd: func relay<I>(value: ref/I.(C).Next.(C).Item(b), other: ref/i32 during step) -> ref/i32 during step")]
    [InlineData("rv5", Pair + "func relay<I>(value: ref/I.(C).Next.(C).Pair(b, a), other: ref/i32 during b) -> ref/i32 during a\n    I is C\n    return value.second()\n", "")]
    [InlineData("rv5n", Pair + "func relay<I>(value: ref/I.(C).Next.(C).Pair(b, a), other: ref/i32 during b) -> ref/i32 during a\n    I is C\n    return value.first()\n", "UnprovenOriginRelation_Kd: return value.first()")]
    public void AClauseRowTakesTheUsesOriginArguments(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 15.2.3, Unresolved projections ("Neither implication holds in reverse"), 15.6.1 (PLAN G2264): a layer over `P.(K).X(y)` in a
    // signature is a premise of what the projection stores, whole, and none of `y`, nor of what its subject or its Contract reference
    // stores: at an input, a result, a Closure's input and its captured binding, a nested function's input, through a Tuple, an Option, a
    // Function Type and a pair's layer, each used at a return, a store, a second layer, a callee's clause and `is Owned`. The same Type
    // restated at the layer, or at a shorter one, is proven by it.
    [Theory]
    [InlineData("in-ret-i", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("in-store-i", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32, slot: uniq/(ref/i32 during b))\n    P is K\n    slot@follow = y\n", "UnprovenOriginRelation_Kd: slot@follow = y")]
    [InlineData("in-form-i", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> i32\n    P is K\n    let w: Option<ref/(ref/i32 during y) during b> = .None\n    return 0\n", "UnprovenOriginRelation_Kd: let w: Option<ref/(ref/i32 during y) during b> = .None")]
    [InlineData("in-callee2-i", Family + "func h(z: ref/i32 during b, y: ref/i32) -> ref/i32 during b\n    origin y outlives b\n    return y\nfunc f<P>(t: ref/P.(K).X(y) during b, z: ref/i32 during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return h(z, y)\n", "UnprovenOriginRelation_Kd: return h(z, y)")]
    [InlineData("in-uniq-i", Family + "func f<P>(t: uniq/P.(K).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("in-static-i", Family + "func f<P>(t: ref/P.(K).X(y) during static, y: ref/i32) -> ref/i32 during static\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("in-owned-i", Family + "func o<T>(x: T) -> i32\n    T is Owned\n    return 0\nfunc f<P>(t: ref/P.(K).X(y) during static, y: ref/i32) -> i32\n    P is K\n    return o(y)\n", "UnprovenConstraint_Kd: return o(y)")]
    [InlineData("res-ret-i", Family + "func f<P>(a: ref/i32 during b, y: ref/i32) -> (ref/i32 during b, Option<ref/P.(K).X(y) during b>)\n    P is K\n    return (y, .None)\n", "UnprovenOriginRelation_Kd: return (y, .None)")]
    [InlineData("tup-i", Family + "func f<P>(t: ref/(P.(K).X(y), i32) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("box-i", Family + "func f<P>(t: ref/Option<P.(K).X(y)> during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("fn-i", Family + "func f<P>(t: ref/((P.(K).X(y)) -> i32) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("clo-in-i", Family + "func f<P>(y: ref/i32) -> i32\n    P is K\n    let c = func [y] (t: ref/P.(K).X(y)) -> ref/i32 during t => y\n    return 0\n", "UnprovenOriginRelation_Kd: let c = func [y] (t: ref/P.(K).X(y)) -> ref/i32 during t => y")]
    [InlineData("clo-cap-i", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> i32\n    P is K\n    let c = func [t, y] () -> ref/i32 during b\n        let u = t\n        return y\n    return 0\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("nest-i", Family + "func f<P>(y: ref/i32) -> i32\n    P is K\n    func g(t: ref/P.(K).X(z) during b, z: ref/i32) -> ref/i32 during b\n        return z\n    return 0\n", "UnprovenOriginRelation_Kd: return z")]
    [InlineData("pair-i", Family + "func f<s/T, P>(t: s/Option<P.(K).X(y)> during b, q: s/T, y: ref/i32) -> ref/i32 during b\n    s is ref\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("nestp-i", Family + "contract C<A>\n    associate N is K\nfunc f<P>(t: ref/(P.(C<ref/i32 during y>).N.(K).X(z)) during b, y: ref/i32, z: ref/i32) -> ref/i32 during b\n    P is C<ref/i32 during y>\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("ctarg-i", "contract K2<A>\n    associate X\nfunc f<P>(t: ref/P.(K2<ref/i32 during y>).X during b, y: ref/i32) -> ref/i32 during b\n    P is K2<ref/i32 during y>\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("cyc-res-i", Family + "func f<P>(a: ref/i32 during b, y: ref/i32, n: i32) -> (ref/i32 during b, Option<ref/P.(K).X(y) during b>)\n    P is K\n    if n == 0\n        return (a, .None)\n    let r = f<P>(a, y, n - 1)\n    return (y, r.1)\n", "UnprovenOriginRelation_Kd: return (y, r.1)")]
    [InlineData("meet-out-i", Family + "func f<P>(t: ref/P.(K).X(y) during (a and b), y: ref/i32, p: ref/i32 during a, q: ref/i32 during b) -> ref/i32 during (a and b)\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("ret-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    return t\n", "")]
    [InlineData("let-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    let u = t\n    return u\n", "")]
    [InlineData("ann-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    let u: ref/P.(K).X(y) during b = t\n    return u\n", "")]
    [InlineData("uniq-v", Family + "func f<P>(t: uniq/P.(K).X(y) during b, y: ref/i32) -> uniq/P.(K).X(y) during b\n    P is K\n    return t\n", "")]
    [InlineData("reb-v", Family + "func f<P>(t: uniq/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    return t@follow@ref\n", "")]
    [InlineData("if-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, u: ref/P.(K).X(y) during b, y: ref/i32, n: i32) -> ref/P.(K).X(y) during b\n    P is K\n    let w = if n == 0 => t else => u\n    return w\n", "")]
    [InlineData("match-v", Family + "func f<P>(t: Option<ref/P.(K).X(y) during b>, u: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    match t\n        .Some(let v) => return v\n        .None => return u\n", "")]
    [InlineData("short-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, z: ref/i32 during c, y: ref/i32) -> ref/P.(K).X(y) during c\n    P is K\n    origin b outlives c\n    return t\n", "")]
    [InlineData("clo-in-v", Family + "func f<P>(y: ref/i32) -> i32\n    P is K\n    let c = func (t: ref/P.(K).X(y)) -> ref/P.(K).X(y) during t => t\n    return 0\n", "")]
    [InlineData("clo-cap-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    let c = func [t] () -> ref/P.(K).X(y) during b => t\n    return c()\n", "")]
    [InlineData("nest-v", Family + "func f<P>(y: ref/i32) -> i32\n    P is K\n    func g(t: ref/P.(K).X(z) during b, z: ref/i32) -> ref/P.(K).X(z) during b\n        let u = t\n        return u\n    return 0\n", "")]
    [InlineData("fwd-v", Family + "func h<Q>(t: ref/Q.(K).X(z) during c, z: ref/i32) -> i32\n    Q is K\n    return 0\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> i32\n    P is K\n    return h<P>(t, y)\n", "")]
    [InlineData("loc-v", Family + "func h<Q>(t: ref/Q.(K).X(z) during c, z: ref/i32) -> i32\n    Q is K\n    return 0\nfunc f<P>(u: P.(K).X(y), y: ref/i32) -> i32\n    P is K\n    let v = u@move\n    let r = v@ref\n    return h<P>(r, y)\n", "")]
    [InlineData("part-v", Family + "func f<P>(p: ref/P during b, y: ref/i32) -> i32\n    P is K\n    origin y outlives b\n    let w: Option<ref/P.(K).X(y) during b> = .None\n    return 0\n", "")]
    [InlineData("tup-v", Family + "func f<P>(t: ref/(P.(K).X(y), ref/i32 during y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return y\n", "")]
    [InlineData("nestp-v", Family + "contract C<A>\n    associate N is K\nfunc f<P>(t: ref/(P.(C<ref/i32 during y>).N) during b, y: ref/i32, z: ref/i32) -> i32\n    P is C<ref/i32 during y>\n    origin z outlives b\n    let w: Option<ref/(P.(C<ref/i32 during y>).N.(K).X(z)) during b> = .None\n    return 0\n", "")]
    [InlineData("fld-v", Family + "struct H<P> {y, b}\n    P is K\n    origin y outlives b\n    public let f: ref/P.(K).X(y) during b\n    public func m(self: ref/Self) -> ref/P.(K).X(y) during b => self.f\n", "")]
    [InlineData("ctarg-v", "contract K2<A>\n    associate X\nfunc f<P>(t: ref/P.(K2<ref/i32 during y>).X during b, y: ref/i32) -> ref/P.(K2<ref/i32 during y>).X during b\n    P is K2<ref/i32 during y>\n    let u = t\n    return u\n", "")]
    [InlineData("pair-v", Family + "func f<s/T, P>(t: s/Option<P.(K).X(y)> during b, q: s/T, y: ref/i32) -> s/Option<P.(K).X(y)> during b\n    s is ref\n    P is K\n    let u = t\n    return u\n", "")]
    [InlineData("cyc-mut-v", Family + "func f<P>(a: ref/i32 during b, y: ref/i32, n: i32) -> Option<ref/P.(K).X(y) during b>\n    P is K\n    return g<P>(a, y, n)\nfunc g<P>(a: ref/i32 during b, y: ref/i32, n: i32) -> Option<ref/P.(K).X(y) during b>\n    P is K\n    return f<P>(a, y, n)\n", "")]
    [InlineData("mk-l-v", Family + "func mk<Q>(a: ref/i32 during c, z: ref/i32) -> Option<ref/Q.(K).X(z) during c>\n    Q is K\n    return .None\nfunc f<P>(a: ref/i32 during b, y: ref/i32) -> Option<ref/P.(K).X(y) during b>\n    P is K\n    return mk<P>(a, y)\n", "")]
    [InlineData("conv-l-v", Family + "func id<Q>(t: ref/Q.(K).X(z) during c, z: ref/i32) -> ref/Q.(K).X(z) during c\n    Q is K\n    return t\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    P is Owned\n    let g: (ref/P.(K).X(y) during b, ref/i32 during y) -> ref/P.(K).X(y) during b = id<P>\n    return g(t, y)\n", "")]
    [InlineData("eqsig-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32, z: ref/i32) -> ref/P.(K).X(z) during b\n    P is K\n    origin y == z\n    return t\n", "")]
    [InlineData("eq-l-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32, z: ref/i32) -> i32\n    P is K\n    origin y == z\n    let w: Option<ref/P.(K).X(z) during b> = .None\n    return 0\n", "")]
    [InlineData("meet-out-v", Family + "func f<P>(t: ref/P.(K).X(y) during (a and b), y: ref/i32, p: ref/i32 during a, q: ref/i32 during b) -> ref/P.(K).X(y) during (a and b)\n    P is K\n    return t\n", "")]
    [InlineData("implb-o-v", Family + "contract C\n    func m<P>(self: ref/Self, t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n        P is K\n        origin y outlives b\nstruct S\n    Self is C\n    public init() => ()\n    public func m<P>(self: ref/Self, t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n        P is K\n        origin y outlives b\n        return t\n", "")]
    [InlineData("rec2-l-v", Family + "func f<P>(t: Option<ref/P.(K).X(y) during b>, a: ref/i32 during b, y: ref/i32, y2: ref/i32, n: i32) -> i32\n    P is K\n    if n == 0\n        return 0\n    return f<P>(.None, a, y2, y, n - 1)\n", "")]
    public void ALayerOverAProjectionRelatesWhatTheProjectionStoresAlone(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 15.4.4, 15.3.6, 15.6.4 step 3 (PLAN G2264): a local without a written Type and a call's argument bring a projection below the
    // same layer as their own value's, whose Type is well formed, so neither adds a bound: the local comes back, and the result of the
    // call keeps the argument's layer. None gives `y outlives b` back, and a layer that the parameter makes longer is asked (contravariance).
    // SPEC 15.3.7: a comparison's required input is its solve's evidence likewise (conv-l-v, in
    // ALayerOverAProjectionRelatesWhatTheProjectionStoresAlone); a required input at its own per-call Origin gives the implementation's
    // result no fixed layer (c2-conv-pc-i).
    [Theory]
    [InlineData("var-l-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    var r = t\n    return r\n", "")]
    [InlineData("varas-l-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, u: ref/P.(K).X(y) during b, y: ref/i32, n: i32) -> ref/P.(K).X(y) during b\n    P is K\n    var r = t\n    if n == 0\n        r = u\n    return r\n", "")]
    [InlineData("id-l-v", Family + "func id<Q>(t: ref/Q.(K).X(z) during c, z: ref/i32) -> ref/Q.(K).X(z) during c\n    Q is K\n    return t\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    return id<P>(t, y)\n", "")]
    [InlineData("idt-l-v", Family + "func id<Q>(t: ref/Q during c) -> ref/Q during c => t\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    return id(t)\n", "")]
    [InlineData("meth-l-v", "contract G\n    func get(self: ref/Self during c) -> ref/i32 during c\ncontract KG\n    associate X(step) is G\nfunc f<P>(t: ref/P.(KG).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is KG\n    return t.get()\n", "")]
    [InlineData("rec-l-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32, n: i32) -> ref/P.(K).X(y) during b\n    P is K\n    if n == 0\n        return t\n    return f<P>(t, y, n - 1)\n", "")]
    [InlineData("c2-var-i", Family + "func f<P>(t: ref/P.(K).X(y) during b, u: ref/P.(K).X(y) during c, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    origin b outlives c\n    var r = t\n    r = u\n    return r\n", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("c2-var-y-i", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    var r = t\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("c2-id-y-i", Family + "func id<Q>(t: ref/Q.(K).X(z) during c, z: ref/i32) -> ref/Q.(K).X(z) during c\n    Q is K\n    return t\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    let r = id<P>(t, y)\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("c2-conv-pc-i", Family + "func id<Q>(t: ref/Q.(K).X(z) during c, z: ref/i32) -> ref/Q.(K).X(z) during c\n    Q is K\n    return t\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> i32\n    P is K\n    P is Owned\n    let g: (ref/P.(K).X(y), ref/i32 during y) -> ref/P.(K).X(y) during b = id<P>\n    return 0\n", "UnprovenOriginContract_Kd: let g: (ref/P.(K).X(y), ref/i32 during y) -> ref/P.(K).X(y) during b = id<P>")]
    [InlineData("c2-contra-v", Family + "func ap<Q>(h: (ref/Q.(K).X(z) during c) -> i32, v: ref/i32 during z, u: uniq/(ref/i32 during c)) -> i32\n    Q is K\n    return 0\nfunc f<P>(h: (ref/P.(K).X(y) during b) -> i32, y: ref/i32, u: uniq/(ref/i32 during e), w: ref/i32 during b) -> i32\n    P is K\n    origin e outlives b\n    origin y outlives e\n    return ap<P>(h@move, y, u)\n", "")]
    public void AProjectionBelowItsEvidencesLayerAddsNoBound(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 15.3.7, 15.6.1 (PLAN G2264): a whole-contract comparison asks the relation of a projection's atom from the premises at its use
    // where every end is fixed in the body that makes it: a Function value whose result holds the projection, passed on to a callee, to itself
    // in its own body, unchanged or converted (covariant results, b outlives e), in both orders. Where an end is one the comparison quantifies
    // (the value's own per-call Origin, CallableInstance.Quantifies), the parts are asked, and the result at that Origin need not outlive a
    // fixed one. A Function value's input at its own per-call Origin, compared with the required input at the fixed e (inpc-l-v, G2264's
    // review r2 L1, accepted since RR-1 c2's 2b; inpc-o-v states the relation): t's layer gives the atom's relation (SPEC 15.3.4, 15.6.1).
    // The required input's well-formedness alone does not at this nested level (inpc-nt-v, ARelationOfTheWholeThatAPartIsAskedForIsAKnownLimit).
    [Theory]
    [InlineData("c2-fnres-v", Family + "func ap<Q>(t: ref/Q.(K).X(z) during c, h: (ref/i32) -> Option<ref/Q.(K).X(z) during c>, z: ref/i32, u: uniq/(ref/i32 during c)) -> i32\n    Q is K\n    return 0\nfunc f<P>(t: ref/P.(K).X(y) during b, h: (ref/i32) -> Option<ref/P.(K).X(y) during b>, y: ref/i32, u: uniq/(ref/i32 during e)) -> i32\n    P is K\n    origin b outlives e\n    return ap<P>(t, h@move, y, u)\n", "")]
    [InlineData("fnres-r-v", Family + "func ap<Q>(u: uniq/(ref/i32 during c), z: ref/i32, h: (ref/i32) -> Option<ref/Q.(K).X(z) during c>, t: ref/Q.(K).X(z) during c) -> i32\n    Q is K\n    return 0\nfunc f<P>(u: uniq/(ref/i32 during e), y: ref/i32, h: (ref/i32) -> Option<ref/P.(K).X(y) during b>, t: ref/P.(K).X(y) during b) -> i32\n    P is K\n    origin b outlives e\n    return ap<P>(u, y, h@move, t)\n", "")]
    [InlineData("fnres-same-v", Family + "func ap<Q>(t: ref/Q.(K).X(z) during c, h: (ref/i32) -> Option<ref/Q.(K).X(z) during c>, z: ref/i32) -> i32\n    Q is K\n    return 0\nfunc f<P>(t: ref/P.(K).X(y) during b, h: (ref/i32) -> Option<ref/P.(K).X(y) during b>, y: ref/i32) -> i32\n    P is K\n    return ap<P>(t, h@move, y)\n", "")]
    [InlineData("fnres-let-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, h: (ref/i32) -> Option<ref/P.(K).X(y) during b>, y: ref/i32, w: ref/i32 during e) -> i32\n    P is K\n    origin b outlives e\n    let g: (ref/i32) -> Option<ref/P.(K).X(y) during e> = h@move\n    return 0\n", "")]
    [InlineData("rec-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, h: (ref/i32) -> Option<ref/P.(K).X(y) during b>, y: ref/i32, w: ref/P.(K).X(y) during e, n: i32) -> i32\n    P is K\n    origin b outlives e\n    if n > 0\n        return f<P>(w, h@move, y, w, n - 1)\n    return 0\n", "")]
    [InlineData("rec-r-v", Family + "func f<P>(n: i32, w: ref/P.(K).X(y) during e, y: ref/i32, h: (ref/i32) -> Option<ref/P.(K).X(y) during b>, t: ref/P.(K).X(y) during b) -> i32\n    P is K\n    origin b outlives e\n    if n > 0\n        return f<P>(n - 1, w, y, h@move, w)\n    return 0\n", "")]
    [InlineData("inpc-l-v", Family + "func f<P>(t: ref/P.(K).X(y) during e, h: (ref/P.(K).X(y)) -> i32, y: ref/i32, w: ref/i32 during e) -> i32\n    P is K\n    let g: (ref/P.(K).X(y) during e) -> i32 = h@move\n    return 0\n", "")]
    [InlineData("inpc-o-v", Family + "func f<P>(t: ref/P.(K).X(y) during e, h: (ref/P.(K).X(y)) -> i32, y: ref/i32, w: ref/i32 during e) -> i32\n    P is K\n    origin y outlives e\n    let g: (ref/P.(K).X(y) during e) -> i32 = h@move\n    return 0\n", "")]
    [InlineData("fnres-q-i", Family + "func ap<Q>(t: ref/Q.(K).X(z) during c, h: (ref/Q.(K).X(z)) -> Option<ref/Q.(K).X(z) during c>, z: ref/i32, u: uniq/(ref/i32 during c)) -> i32\n    Q is K\n    return 0\nfunc f<P>(t: ref/P.(K).X(y) during b, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, y: ref/i32, u: uniq/(ref/i32 during e)) -> i32\n    P is K\n    origin b outlives e\n    return ap<P>(t, h@move, y, u)\n", "UnprovenOriginRelation_Kd: func f<P>(t: ref/P.(K).X(y) during b, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, y: ref/i32, u: uniq/(ref/i32 during e)) -> i32 | UnprovenOriginContract_Kd: return ap<P>(t, h@move, y, u)")]
    [InlineData("fnres-r-q-i", Family + "func ap<Q>(u: uniq/(ref/i32 during c), z: ref/i32, h: (ref/Q.(K).X(z)) -> Option<ref/Q.(K).X(z) during c>, t: ref/Q.(K).X(z) during c) -> i32\n    Q is K\n    return 0\nfunc f<P>(u: uniq/(ref/i32 during e), y: ref/i32, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, t: ref/P.(K).X(y) during b) -> i32\n    P is K\n    origin b outlives e\n    return ap<P>(u, y, h@move, t)\n", "UnprovenOriginRelation_Kd: func f<P>(u: uniq/(ref/i32 during e), y: ref/i32, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, t: ref/P.(K).X(y) during b) -> i32 | UnprovenOriginContract_Kd: return ap<P>(u, y, h@move, t)")]
    [InlineData("fnres-same-q-i", Family + "func ap<Q>(t: ref/Q.(K).X(z) during c, h: (ref/Q.(K).X(z)) -> Option<ref/Q.(K).X(z) during c>, z: ref/i32) -> i32\n    Q is K\n    return 0\nfunc f<P>(t: ref/P.(K).X(y) during b, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, y: ref/i32) -> i32\n    P is K\n    return ap<P>(t, h@move, y)\n", "UnprovenOriginContract_Kd: return ap<P>(t, h@move, y)")]
    [InlineData("fnres-let-q-i", Family + "func f<P>(t: ref/P.(K).X(y) during b, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, y: ref/i32, w: ref/i32 during e) -> i32\n    P is K\n    origin b outlives e\n    let g: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y) during e> = h@move\n    return 0\n", "UnprovenOriginRelation_Kd: func f<P>(t: ref/P.(K).X(y) during b, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, y: ref/i32, w: ref/i32 during e) -> i32 | UnprovenOriginContract_Kd: let g: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y) during e> = h@move")]
    [InlineData("rec-q-i", Family + "func f<P>(t: ref/P.(K).X(y) during b, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y) during b>, y: ref/i32, w: ref/P.(K).X(y) during e, k: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, n: i32) -> i32\n    P is K\n    origin b outlives e\n    if n > 0\n        return f<P>(w, k@move, y, w, h@move, n - 1)\n    return 0\n", "UnprovenOriginRelation_Kd: func f<P>(t: ref/P.(K).X(y) during b, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y) during b>, y: ref/i32, w: ref/P.(K).X(y) during e, k: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, n: i32) -> i32 | UnprovenOriginContract_Kd: return f<P>(w, k@move, y, w, h@move, n - 1)")]
    [InlineData("rec-r-q-i", Family + "func f<P>(n: i32, k: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, w: ref/P.(K).X(y) during e, y: ref/i32, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y) during b>, t: ref/P.(K).X(y) during b) -> i32\n    P is K\n    origin b outlives e\n    if n > 0\n        return f<P>(n - 1, h@move, w, y, k@move, w)\n    return 0\n", "UnprovenOriginRelation_Kd: func f<P>(n: i32, k: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, w: ref/P.(K).X(y) during e, y: ref/i32, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y) during b>, t: ref/P.(K).X(y) during b) -> i32 | UnprovenOriginContract_Kd: return f<P>(n - 1, h@move, w, y, k@move, w)")]
    public void AComparisonAsksTheWholeWhereEveryEndIsFixed(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    // SPEC 15.2.3, 15.3.7 (PLAN G2264; owner O-877 3 (A)): a whole-contract comparison proves the relation of a projection's atom from a
    // premise stating it whole or from its parts, each Origin argument and what its subject stores (15.2.3's forward implication, the parts
    // the body's rows take): the implementation's result `during z` against the required `during q` is well formed by x5's
    // `OwnedOrigins(T) outlives z` (vJ; p1 with its argument a, `a outlives z`), by the whole atom at z (j6), as by T's own relation (vD).
    // With x5 at q, no premise gives a part at z (xq-i, I).
    [Theory]
    [InlineData("vJ", "", "ref/(T)", "z", "T.(Kx).X", "")]
    [InlineData("p1", "(step)", "ref/(T)", "z", "T.(Kx).X(a)", "")]
    [InlineData("j6", "", "ref/(T.(Kx).X)", "z", "T.(Kx).X", "")]
    [InlineData("vD", "", "ref/(T)", "z", "T", "")]
    [InlineData("xq-i", "", "ref/(T)", "q", "T.(Kx).X", "IncompatibleContractImplementation_Kd: Self is K<T>")]
    public void AComparisonProvesAProjectionsAtomWholeOrByItsParts(string form, string step, string x5, string at, string projection, string records)
    {
        var pick = $"func pick(v: ref/i32 during a, p: uniq/(ref/i32 during z), x5: Option<{x5} during {at}>, q0: ref/i32 during q) -> (Option<ref/({projection}) during ";
        var program = $"contract Kx\n    associate X{step}\ncontract K<T>\n    T is Kx\n    {pick}q>, i32)\n        origin a outlives q\n" +
            $"        origin z outlives q\n        origin a outlives z\nstruct M<T>\n    T is Kx\n    Self is K<T>\n    public init() => ()\n    public {pick}z>, i32)\n" +
            "        origin a outlives z\n        p@follow = v\n        return (.None, 0)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // Known limits of the same rule (PLAN G2264; valid, rejected until O-757's 2c makes the atom one of A5's view): the relation of the atom
    // reaches no region, no bound of a call's solve and no end that a comparison of whole contracts quantifies, so the parts are asked there;
    // and no premise relates the atom to a part that it implies (15.2.3's second implication, e2; an identity premise, ident). Each with its way
    // out, `origin y outlives b`, but fnres-pc-l-v (a Function value's result layer at its own per-call Origin), whose way out is a fixed one
    // (AComparisonAsksTheWholeWhereEveryEndIsFixed). Two more of a comparison: G2264's review r2 L2, contra-l-v (g2264/q/c2-contra-i,
    // relabelled V: SPEC 15.3.7, BU-93), a required input whose own well-formedness, a premise of the comparison, gives it, which no request
    // of the atom reads (way out c2-contra-v, AProjectionBelowItsEvidencesLayerAddsNoBound); and what is left of its L1 (inpc-l-v is
    // accepted since RR-1 c2's 2b, by t's layer: AComparisonAsksTheWholeWhereEveryEndIsFixed), inpc-nt-v, inpc-l-v without t. The
    // comparison's solve reads the required input as evidence at every level (h's per-call Origin := e), but the owe at a nested level
    // (OweSignature) does not, so a nested form whose only proof of the atom's relation is the required input's well-formedness stays
    // refused, as on dev (way out inpc-nt-o-v; its invalid counterpart inpc-nt-i, whose required result `during a` h's result at e does not
    // outlive). So is b1-pst-i, valid by the owner's O-802 (A): h's per-call Origin is solved as the meet of e and b, and the inner layer's
    // atom outlives b only through the required input's d-layer and `d outlives b`.
    // O-757 C1's projection atom (SPEC 15.2.3) accepts fnres-pc-l-v, ident-l-v and contra-l-v (V gained) and refuses implnb-o-v, convn-o-v
    // and mkr-o-v, named losses until O-757 2c (owner O-877 (4)).
    [Theory]
    [InlineData("varom-l-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    var r: ref/P.(K).X(y) = t\n    return r\n", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("varom-o-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    origin y outlives b\n    var r: ref/P.(K).X(y) = t\n    return r\n", "")]
    [InlineData("letom-l-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    let r: ref/P.(K).X(y) = t\n    return r\n", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("letom-o-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/P.(K).X(y) during b\n    P is K\n    origin y outlives b\n    let r: ref/P.(K).X(y) = t\n    return r\n", "")]
    [InlineData("mkr-l-v", Family + "func mk<Q>(a: ref/i32 during c, z: ref/i32) -> Option<ref/Q.(K).X(z) during c>\n    Q is K\n    return .None\nfunc f<P>(a: ref/i32 during b, y: ref/i32) -> Option<ref/P.(K).X(y) during b>\n    P is K\n    let r = mk<P>(a, y)\n    return r\n", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("mkr-o-v", Family + "func mk<Q>(a: ref/i32 during c, z: ref/i32) -> Option<ref/Q.(K).X(z) during c>\n    Q is K\n    return .None\nfunc f<P>(a: ref/i32 during b, y: ref/i32) -> Option<ref/P.(K).X(y) during b>\n    P is K\n    origin y outlives b\n    let r = mk<P>(a, y)\n    return r\n", "UnprovenOriginRelation_Kd: return r")] // V, refused by O-757 C1: a named loss, owner O-877 (4) (o757 C1 losses.md l.39-44)
    [InlineData("convn-l-v", Family + "func mk<Q>(a: ref/i32 during c, z: ref/i32) -> Option<ref/Q.(K).X(z) during c>\n    Q is K\n    return .None\nfunc f<P>(t: ref/P.(K).X(y) during b, a: ref/i32 during b, y: ref/i32) -> i32\n    P is K\n    P is Owned\n    let g: (ref/i32 during b, ref/i32 during y) -> Option<ref/P.(K).X(y) during b> = mk<P>\n    return 0\n", "UnprovenOriginContract_Kd: let g: (ref/i32 during b, ref/i32 during y) -> Option<ref/P.(K).X(y) during b> = mk<P>")]
    [InlineData("convn-o-v", Family + "func mk<Q>(a: ref/i32 during c, z: ref/i32) -> Option<ref/Q.(K).X(z) during c>\n    Q is K\n    return .None\nfunc f<P>(t: ref/P.(K).X(y) during b, a: ref/i32 during b, y: ref/i32) -> i32\n    P is K\n    P is Owned\n    origin y outlives b\n    let g: (ref/i32 during b, ref/i32 during y) -> Option<ref/P.(K).X(y) during b> = mk<P>\n    return 0\n", "UnprovenOriginContract_Kd: let g: (ref/i32 during b, ref/i32 during y) -> Option<ref/P.(K).X(y) during b> = mk<P>")] // V, refused by O-757 C1: a named loss, owner O-877 (4) (o757 C1 losses.md l.33-37)
    [InlineData("impln-l-v", Family + "contract C\n    func m<P>(self: ref/Self, a: ref/i32 during b, y: ref/i32) -> Option<ref/P.(K).X(y) during b>\n        P is K\nstruct S\n    Self is C\n    public init() => ()\n    public func m<P>(self: ref/Self, a: ref/i32 during b, y: ref/i32) -> Option<ref/P.(K).X(y) during b>\n        P is K\n        return .None\n", "IncompatibleContractImplementation_Kd: Self is C")]
    [InlineData("implnb-o-v", Family + "contract C\n    func m<P>(self: ref/Self, a: ref/i32 during b, y: ref/i32) -> Option<ref/P.(K).X(y) during b>\n        P is K\n        origin y outlives b\nstruct S\n    Self is C\n    public init() => ()\n    public func m<P>(self: ref/Self, a: ref/i32 during b, y: ref/i32) -> Option<ref/P.(K).X(y) during b>\n        P is K\n        origin y outlives b\n        return .None\n", "IncompatibleContractImplementation_Kd: Self is C")] // V, refused by O-757 C1: a named loss, owner O-877 (4) (o757 C1 losses.md l.70-72: O-757 2c's imaging, beyond C1)
    [InlineData("e2-l-v", "contract K2<V>\n    associate Y\ncontract K\n    associate X(a) is K2<ref/i32 during a>\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    return y\n", "UnprovenOriginRelation_Kd: return y")]
    [InlineData("e2-o-v", "contract K2<V>\n    associate Y\ncontract K\n    associate X(a) is K2<ref/i32 during a>\nfunc f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    origin y outlives b\n    return y\n", "")]
    [InlineData("ident-l-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    P.(K).X(y) is ref/i32 during y\n    return y\n", "")] // V gained: O-757 C1's projection atom closes G2264's located limit (SPEC 15.2.3: OwnedOrigins of a projection includes its subject's; owner O-877)
    [InlineData("ident-o-v", Family + "func f<P>(t: ref/P.(K).X(y) during b, y: ref/i32) -> ref/i32 during b\n    P is K\n    P.(K).X(y) is ref/i32 during y\n    origin y outlives b\n    return y\n", "")]
    [InlineData("fnres-pc-l-v", Family + "func ap<Q>(t: ref/Q.(K).X(z) during c, h: (ref/Q.(K).X(z)) -> Option<ref/Q.(K).X(z)>, z: ref/i32) -> i32\n    Q is K\n    return 0\nfunc f<P>(t: ref/P.(K).X(y) during b, h: (ref/P.(K).X(y)) -> Option<ref/P.(K).X(y)>, y: ref/i32) -> i32\n    P is K\n    return ap<P>(t, h@move, y)\n", "")] // V gained: O-757 C1's projection atom closes G2264's located limit (SPEC 15.2.3: OwnedOrigins of a projection includes its subject's; owner O-877)
    [InlineData("inpc-nt-v", Family + "func f<P>(h: (ref/P.(K).X(y)) -> i32, y: ref/i32, w: ref/i32 during e) -> i32\n    P is K\n    let g: (ref/P.(K).X(y) during e) -> i32 = h@move\n    return 0\n", "UnprovenOriginContract_Kd: let g: (ref/P.(K).X(y) during e) -> i32 = h@move")]
    [InlineData("inpc-nt-o-v", Family + "func f<P>(h: (ref/P.(K).X(y)) -> i32, y: ref/i32, w: ref/i32 during e) -> i32\n    P is K\n    origin y outlives e\n    let g: (ref/P.(K).X(y) during e) -> i32 = h@move\n    return 0\n", "")]
    [InlineData("inpc-nt-i", Family + "func f<P>(h: (ref/P.(K).X(y)) -> ref/P.(K).X(y), y: ref/i32, w: ref/i32 during e, v: ref/i32 during a) -> i32\n    P is K\n    let g: (ref/P.(K).X(y) during e) -> ref/P.(K).X(y) during a = h@move\n    return 0\n", "UnprovenOriginRelation_Kd: let g: (ref/P.(K).X(y) during e) -> ref/P.(K).X(y) during a = h@move | UnprovenOriginContract_Kd: let g: (ref/P.(K).X(y) during e) -> ref/P.(K).X(y) during a = h@move")]
    [InlineData("b1-pst-i", Family + "func f<P>(h: (ref/(ref/P.(K).X(y) during b)) -> i32, y: ref/i32, x: ref/i32 during b, z: ref/i32 during d, w: ref/i32 during e) -> i32\n    P is K\n    origin d outlives b\n    let g: (ref/(ref/P.(K).X(y) during d) during e) -> i32 = h@move\n    return 0\n", "UnprovenOriginContract_Kd: let g: (ref/(ref/P.(K).X(y) during d) during e) -> i32 = h@move")]
    [InlineData("contra-l-v", Family + "func ap<Q>(h: (ref/Q.(K).X(z) during c) -> i32, v: ref/i32 during z, u: uniq/(ref/i32 during c)) -> i32\n    Q is K\n    return 0\nfunc f<P>(h: (ref/P.(K).X(y) during b) -> i32, y: ref/i32, u: uniq/(ref/i32 during e), w: ref/i32 during b) -> i32\n    P is K\n    origin e outlives b\n    return ap<P>(h@move, y, u)\n", "")] // V gained: O-757 C1's projection atom closes G2264's located limit (SPEC 15.2.3: OwnedOrigins of a projection includes its subject's; owner O-877)
    public void ARelationOfTheWholeThatAPartIsAskedForIsAKnownLimit(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "public func main() => ()\n", records);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOfADepthTwoClauseRowAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Next + "func relay<I>(value: ref/I.(C).Next.(C).Item(a), other: ref/i32 during b) -> ref/i32 during a\n    I is C\n" +
            "    return value.get()\npublic func main() => ()\n");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("The rebind failed.");
            }
        }));
    }

    [Fact]
    public void BoundCapabilityExecutesThroughGenericWitness()
        => ScalarEmissionTest.EmitFixture("AssociatedCapabilityOrigin", Concrete + "let value = 42\nrequire read(value@ref) == 42 else => $abort(\"origin\")\nConsole.writeLine(\"origin\")", "origin\n");

    [Fact]
    public void BoundCapabilityResultRetainsItsSourceLoan()
    {
        var c = MinimalEmissionTest.Analyze(Concrete + "var value = 42\nlet result = read(value@ref)\nvalue = 7\nrequire result == 42 else => $abort(\"loan\")");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
    }
}
