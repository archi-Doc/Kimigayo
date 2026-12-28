// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

public partial class EnumLocalOriginTest
{
    private const string Held = "contract L\n    associate View\nenum Held {origin a}\n    None\n    Some(ref{a}/i32)\n";

    private const string Sink = "contract L\n    associate View\nenum Sink {origin a}\n    None\n    On((ref{a}/i32) -> i32)\n";

    private const string Both = "contract L\n    associate View\nenum Both {origin a}\n    None\n    F((ref{a}/i32) -> ref{a}/i32)\n";

    private const string Pair = "contract L\n    associate View\nenum Pair {origin v, origin w}\n    origin v outlives w\n    None\n    Two(ref{v}/i32, ref{w}/i32)\n    One(ref{w}/i32)\n";

    private const string Outer = "contract L\n    associate View\nstruct Outer {origin o}\n    public let r: ref{o}/i32\n    public init(r: ref{o}/i32) => self.r = r\n    public enum Under {origin w}\n        origin o outlives w\n        None\n        Two(ref{o}/i32, ref{w}/i32)\n        One(ref{w}/i32)\n    public enum Same {origin w}\n        origin w outlives o\n        origin o outlives w\n        None\n        One(ref{w}/i32)\n";

    // SPEC 6.5.2: a qualifier's Type keeps its Origins in a construction, the enum's own too, whether an associated Type, a Constraint or `Self` gives
    // it: the payloads and the result must fit them, and the enum's own clauses hold at them.
    [Theory]
    [InlineData("self", Held + "    public func mk(x: ref/i32) -> i32\n        let e = Self.Some(x)\n        return 0\n()", "UnprovenOriginRelation_Kd: let e = Self.Some(x)")]
    [InlineData("self-view", Held + "    Self is L\n    associate L.View is Held{a}\n    public func mk(x: ref/i32) -> i32\n        let e = Self.View.Some(x)\n        return 0\n()", "UnprovenOriginRelation_Kd: let e = Self.View.Some(x)")]
    [InlineData("associated", Held + "struct S\n    Self is L\n    associate L.View is Held{static}\nfunc f(x: ref/i32) -> i32\n    let e = S.View.Some(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = S.View.Some(x)")]
    [InlineData("constraint", Held + "func f<T>(t: ref/T, x: ref/i32) -> Held{x}\n    T is L\n    T.View is Held{static}\n    return T.View.Some(x)\n()", "UnprovenOriginRelation_Kd: return T.View.Some(x)")]
    [InlineData("constraint-shorter", Held + "func f<T>(t: ref/T, x: ref/i32, y: ref/i32) -> Held{y}\n    T is L\n    T.View is Held{x}\n    origin x outlives y\n    return T.View.Some(y)\n()", "UnprovenOriginRelation_Kd: return T.View.Some(y)")]
    [InlineData("constraint-result", Held + "func f<T>(t: ref/T, x: ref/i32, s: ref{static}/i32) -> Held{static}\n    T is L\n    T.View is Held{x}\n    return T.View.Some(s)\n()", "UnprovenOriginRelation_Kd: return T.View.Some(s)")]
    [InlineData("contravariant", Sink + "func f<T>(t: ref/T, x: ref/i32, h: (ref{x}/i32) -> i32) -> Sink{x}\n    T is L\n    T.View is Sink{static}\n    return T.View.On(h@move)\n()", "UnprovenOriginRelation_Kd: return T.View.On(h@move)")]
    [InlineData("invariant", Both + "func f<T>(x: ref/i32) -> Both{x}\n    T is L\n    T.View is Both{static}\n    return T.View.None\n()", "UnprovenOriginRelation_Kd: return T.View.None")]
    [InlineData("invariant-expected", Both + "func f<T>(x: ref/i32, y: ref/i32, g: (ref{x}/i32) -> ref{x}/i32) -> Both{y}\n    origin x outlives y\n    T is L\n    T.View is Both{x}\n    let e: Both = T.View.F(g@move)\n    return e@move\n()", "UnprovenOriginRelation_Kd: return e@move")]
    [InlineData("clause-associated", Pair + "struct S\n    Self is L\n    associate L.View is Pair{v: static, w: static}\nfunc f(x: ref/i32) -> i32\n    let e = S.View.Two(x, x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = S.View.Two(x, x)")]
    [InlineData("clause-constraint", Pair + "func f<T>(t: ref/T, x: ref{origin p}/i32, y: ref{origin q}/i32) -> i32\n    origin p outlives q\n    T is L\n    T.View is Pair{v: p, w: q}\n    let e = T.View.Two(y, x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = T.View.Two(y, x)")]
    [InlineData("clause-open", "alias Outer{static}\n" + Outer + "func f(x: ref/i32) -> i32\n    let e = Same.One(x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = Same.One(x)")]
    [InlineData("clause-own", Pair + "    public func mk(y: ref{w}/i32) -> i32\n        let e = Self.Two(y, y)\n        return 0\n()", "UnprovenOriginRelation_Kd: let e = Self.Two(y, y)")]
    [InlineData("omitted-invariant", Both + "struct S {origin h}\n    Self is L\n    associate L.View is Both{h}\nfunc f(x: ref/i32, y: ref/i32, g: (ref{x}/i32) -> ref{x}/i32) -> Both{y}\n    let e = S.View.F(g@move)\n    return e@move\n()", "UnprovenOriginRelation_Kd: return e@move")]
    [InlineData("omitted-half", Pair + "struct S {origin h}\n    Self is L\n    associate L.View is Pair{v: static, w: h}\nfunc f(x: ref/i32, s: ref{static}/i32) -> i32\n    let e = S.View.Two(x, x)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = S.View.Two(x, x)")]
    [InlineData("omitted-half-static", Pair + "struct S {origin h}\n    Self is L\n    associate L.View is Pair{v: h, w: static}\nfunc f(x: ref/i32, s: ref{static}/i32) -> i32\n    let e = S.View.Two(x, s)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = S.View.Two(x, s)")]
    [InlineData("omitted-half-waiting", Pair + "enum Bx {origin v, origin w}\n    origin v outlives w\n    None\n    P(Pair{v: v, w: w})\nstruct S {origin h}\n    Self is L\n    associate L.View is Bx{v: static, w: h}\nfunc id<Q>(q: Q) -> Q => q@move\nfunc f(x: ref/i32, s: ref{static}/i32) -> i32\n    let e = S.View.P(id(.Two(x, x)))\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = S.View.P(id(.Two(x, x)))")]
    [InlineData("clause-enclosing", Outer + "func f<T>(t: ref/T, x: ref{origin p}/i32, y: ref{origin q}/i32) -> i32\n    origin p outlives q\n    T is L\n    T.View is Outer{p}.Under{q}\n    let e = T.View.Two(y, y)\n    return 0\n()", "UnprovenOriginRelation_Kd: let e = T.View.Two(y, y)")]
    public void AQualifierKeepsItsOrigins(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // The counterparts: only a slot that the path omits is inferred, and a Pattern takes its slots from the matched Type.
    [Theory]
    [InlineData("associated-open", Held + "struct S\n    Self is L\n    associate L.View is Held{static}\nfunc f(x: ref/i32) -> i32\n    let e = Held.Some(x)\n    return 0\n()")]
    [InlineData("self-open", Held + "    public func mk(x: ref/i32) -> i32\n        let e = Held.Some(x)\n        return 0\n()")]
    [InlineData("self", Held + "    public func mk(x: ref{a}/i32) -> i32\n        let e = Self.Some(x)\n        let n = Self.None\n        return 0\n()")]
    [InlineData("pattern", Held + "    public func mk(e: Held{x}, x: ref/i32) -> ref{x}/i32 => match e\n        Held.Some(let v) => v\n        Held.None => x\n()")]
    [InlineData("constraint", Held + "func f<T>(t: ref/T, x: ref/i32, s: ref{static}/i32) -> Held{x}\n    T is L\n    T.View is Held{static}\n    return T.View.Some(s)\n()")]
    [InlineData("constraint-longer", Held + "func f<T>(t: ref/T, x: ref/i32, y: ref/i32) -> Held{y}\n    T is L\n    T.View is Held{y}\n    origin x outlives y\n    return T.View.Some(x)\n()")]
    [InlineData("expected", Held + "func f<T>(t: ref/T, s: ref{static}/i32) -> i32\n    T is L\n    T.View is Held{static}\n    let e: Held = T.View.Some(s)\n    return 0\n()")]
    [InlineData("assigned", Held + "func f<T>(t: ref/T, x: ref/i32, y: ref/i32) -> i32\n    T is L\n    T.View is Held{x}\n    var e = T.View.None\n    e = .Some(y)\n    return 0\n()")]
    [InlineData("contravariant", Sink + "func f<T>(t: ref/T, x: ref/i32, h: (ref{x}/i32) -> i32) -> Sink{static}\n    T is L\n    T.View is Sink{x}\n    return T.View.On(h@move)\n()")]
    [InlineData("contravariant-expected", Sink + "func f<T>(t: ref/T, x: ref/i32, h: (ref{x}/i32) -> i32) -> i32\n    T is L\n    T.View is Sink{x}\n    let e: Sink{static} = T.View.On(h@move)\n    return 0\n()")]
    [InlineData("invariant", Both + "func f<T>(x: ref/i32, g: (ref{x}/i32) -> ref{x}/i32) -> Both{x}\n    T is L\n    T.View is Both{x}\n    let e: Both = T.View.F(g@move)\n    return e@move\n()")]
    [InlineData("clause-static", Held + "enum Kept {origin a}\n    origin a outlives static\n    None\n    Some(ref{a}/i32)\nstruct S\n    Self is L\n    associate L.View is Kept{static}\nfunc f(s: ref{static}/i32) -> i32\n    let e = S.View.Some(s)\n    let g = S.View.None\n    let h = Kept.Some(s)\n    return 0\n()")]
    [InlineData("clause-constraint", Pair + "func f<T>(t: ref/T, x: ref{origin p}/i32, y: ref{origin q}/i32) -> i32\n    origin p outlives q\n    T is L\n    T.View is Pair{v: p, w: q}\n    let e = T.View.Two(x, y)\n    return 0\n()")]
    [InlineData("clause-self", Pair + "struct S {origin h}\n    Self is L\n    associate L.View is Pair{v: static, w: h}\n    public let x: ref{h}/i32\n    public init(x: ref{h}/i32) => self.x = x\n    public func m(self: ref/Self, s: ref{static}/i32) -> i32\n        let e = Self.View.Two(s, self.x)\n        return 0\n()")]
    [InlineData("clause-open-static", "alias Outer{static}\n" + Outer + "func f(s: ref{static}/i32) -> i32\n    let n = 1\n    let e = Under.One(n@ref)\n    let g = Under.Two(s, s)\n    let h = Same.One(s)\n    return 0\n()")]
    [InlineData("clause-open", Outer + "func f(x: ref/i32) -> i32\n    let n = 1\n    let e = Outer.Under.Two(x, n@ref)\n    return 0\n()")]
    [InlineData("clause-no-payload", "alias Outer{static}\n" + Outer + "func f() -> i32\n    let e = Under.None\n    let g = Same.None\n    return 0\n()")]
    [InlineData("clause-own", Pair + "    public func mk(x: ref{v}/i32, y: ref{w}/i32) -> i32\n        let e = Self.Two(x, y)\n        let g = Pair.Two(y, y)\n        return 0\n()")]
    [InlineData("omitted", Sink + "struct S {origin h}\n    Self is L\n    associate L.View is Sink{h}\nfunc f(x: ref/i32, g: (ref{x}/i32) -> i32) -> i32\n    let e = S.View.On(g@move)\n    return 0\n()")]
    [InlineData("omitted-meet", Sink + "struct S {origin g, origin h}\n    Self is L\n    associate L.View is Sink{g and h}\nfunc f(x: ref/i32, g: (ref{x}/i32) -> i32) -> i32\n    let e = S.View.On(g@move)\n    return 0\n()")]
    [InlineData("omitted-enclosing", Sink + "struct S {origin h}\n    Self is L\n    associate L.View is In\n    public enum In\n        None\n        On((ref{h}/i32) -> i32)\nfunc f(x: ref/i32, g: (ref{x}/i32) -> i32) -> i32\n    let e = S.View.On(g@move)\n    return 0\n()")]
    [InlineData("omitted-half-static", Pair + "struct S {origin h}\n    Self is L\n    associate L.View is Pair{v: h, w: static}\nfunc f(x: ref/i32, s: ref{static}/i32) -> i32\n    let e = S.View.Two(s, s)\n    let g = S.View.One(s)\n    let k = S.View.None\n    return 0\n()")]
    [InlineData("omitted-half", Pair + "struct S {origin h}\n    Self is L\n    associate L.View is Pair{v: static, w: h}\nfunc f(x: ref/i32, s: ref{static}/i32) -> i32\n    let n = 1\n    let e = S.View.Two(s, n@ref)\n    let g = S.View.One(x)\n    let k = S.View.None\n    return 0\n()")]
    [InlineData("clause-self-enclosing", Outer + "    public struct S {origin h}\n        origin o outlives h\n        Self is L\n        associate L.View is Under{h}\n        public let u: ref{o}/i32\n        public let v: ref{h}/i32\n        public init(u: ref{o}/i32, v: ref{h}/i32)\n            self.u = u\n            self.v = v\n        public func m(self: ref/Self) -> i32\n            let e = Self.View.Two(self.u, self.v)\n            let n = Self.View.None\n            return 0\n()")]
    [InlineData("clause-enclosing", Outer + "func f<T>(t: ref/T, x: ref{origin p}/i32, y: ref{origin q}/i32) -> i32\n    origin p outlives q\n    T is L\n    T.View is Outer{p}.Under{q}\n    let e = T.View.Two(x, y)\n    let g = T.View.One(y)\n    return 0\n()")]
    public void AQualifiersOriginsBearWhatFits(string form, string program)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, string.Empty);
}
