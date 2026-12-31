// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// The G216 (a) acceptance tests of nested results (see OriginRelationDiagnosticTest.NestedSignatures.cs): under DECISIONS R4-M162 a nested
// signature's result is judged where it is written, never a premise of a body or an obligation of a call.
public partial class ResultPremiseTest
{
    private const string StaticClause = "struct T {origin a}\n    a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\n";

    // A clause every Origin satisfies (SPEC 15.2.3: static outlives every Origin).
    private const string AllClause = "struct Q {origin a}\n    static outlives a\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n\n";

    private const string NestedResult = "func k(q: ref/i32, r: ref/i32, f: () -> Option<ref{r}/ref{q}/i32>) -> ";

    private const string ResultCall = "func k(q: ref/i32, f: () -> Option<T{q}>) -> i32\n";

    // PLAN G464: a Function result whose nested input names T at r's own Origin, and its twin whose nested result does too.
    private const string FunctionResult = "func r(q: ref/i32) -> (Option<T{q}>) -> i32 => $abort(\"no\")\nfunc host(s: ref/i32) -> i32\n";

    private const string FunctionBothResult = "func r(q: ref/i32) -> (Option<T{q}>) -> Option<T{q}> => $abort(\"no\")\nfunc host(s: ref/i32) -> i32\n";

    // A generic body over a projection (PLAN G2414's B1 rows).
    private const string Mp = "contract Src\n    associate X\nfunc mp<T>(z: ref/T, q: ref/i32, r: ref/i32) -> ref{r}/i32\n    T is Src\n";

    // A local's annotation (PLAN G2995): Zc keeps T in its projection, Zn and Zh (no clause) drop it, Zo's
    // binding is inferred, Zf's and Zv's are families, Zv's with a clause.
    private const string Annotated = "struct Ph<T> {origin a}\n" +
        "    Self is Copy\n" +
        "    public let x: Option<ref{a}/T>\n" +
        "    public init() => self.x = .None\n" +
        "struct W {origin w}\n" +
        "    public let p: ref{w}/i32\n" +
        "    public init(v: ref{w}/i32) => self.p = v\n" +
        "contract Kk\n" +
        "    associate X\n" +
        "struct Zc<T> {origin b}\n" +
        "    Self is Kk\n" +
        "    associate Kk.X is Ph<T>{b}\n" +
        "    public let u: Option<ref{b}/i32>\n" +
        "    public init() => self.u = .None\n" +
        "struct Zn<T> {origin b}\n" +
        "    Self is Kk\n" +
        "    associate Kk.X is i32\n" +
        "    public let u: Option<ref{b}/T>\n" +
        "    public init() => self.u = .None\n" +
        "contract Kg\n" +
        "    associate X\n" +
        "    func get(self: ref/Self) -> Self.X\n" +
        "struct Zo {origin a, origin b}\n" +
        "    Self is Kg\n" +
        "    public let u: Option<ref{a}/i32>\n" +
        "    public let v: Option<ref{b}/i32>\n" +
        "    public init()\n" +
        "        self.u = .None\n" +
        "        self.v = .None\n" +
        "    public func get(self: ref/Self) -> Ph<ref{a}/i32>{b} => Ph<ref{a}/i32>.init()\n" +
        "contract Fam\n" +
        "    associate V{origin o} for ref{o}/Self\n" +
        "struct Zf<T>\n" +
        "    Self is Fam\n" +
        "    associate Fam.V{origin o} is Ph<T>{o}\n" +
        "    public let u: Option<T>\n" +
        "    public init() => self.u = .None\n" +
        "struct Zh<T>\n" +
        "    Self is Kk\n" +
        "    associate Kk.X is i32\n" +
        "    public let u: Option<T>\n" +
        "    public init() => self.u = .None\n" +
        "contract Vw\n" +
        "    associate V{origin a, origin b}\n" +
        "        a outlives b\n" +
        "struct Zv\n" +
        "    Self is Vw\n" +
        "    associate Vw.V{_, _} is i32\n" +
        "    public init() => ()\n" +
        "func f(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n";

    // A nested result relating Origins its inputs do not relate is the declaration's record where it is written, whether or not the
    // body calls it (z1 beside `return q`, r3, r3_call, v2, v3; DECISIONS R4-M162); t7 is ResultPremiseTest's Type-clause half. An
    // enclosing function's Origin the declaration names is a fixed Origin of it (SPEC 15.3.4; DECISIONS BU-89): r3loc is Binding's
    // record, and a relation of it with another enclosing Origin needs the declaration's clause (encloc; dev accepted it). The owner's O-835 (A) (SPEC
    // 15.3.6): T's clause makes t7n's call region `static`, so its one failure, `q outlives static`, is the argument's record alone; the
    // call's UnprovenConstraint_Kd restated it (-1, DECISIONS Q13; the argument's fit relates the clause, CallFitRow).
    [Theory]
    [InlineData("t7", StaticClause + ResultCall + "    let o = f()\n    return 0\n", "UnprovenOriginRelation_Kd Option<T{q}>")]
    [InlineData("t7_c", StaticClause + ResultCall + "    q outlives static\n    let o = f()\n    return 0\n", "")]
    [InlineData("t7n", StaticClause + "func h(x: ref/i32) -> Option<T{x}>\n    x outlives static\n    return .None\nfunc k(q: ref/i32) -> i32\n    let o = h(q)\n    return 0\n", "UnprovenOriginRelation_Kd q")]
    [InlineData("t7l", StaticClause + "func k(q: ref/i32) -> i32\n    let o: Option<T{q}> = .None\n    return 0\n", "UnprovenOriginRelation_Kd Option<T{q}>")] // the MIR's record, published directly (R5-M184, H3b T51); `.None` carries the annotated Type, so its restating UnprovenConstraint_Kd goes (G1278-A, Q13; F's G1278-3)
    [InlineData("z1", NestedResult + "ref{r}/i32\n    return q\nfunc bad() -> i32\n    let long = 1\n    let lr = long@ref\n    var keep = lr\n    if true\n        let short = 2\n        let sq = short@ref\n        keep = k(sq, lr, func [] () => Option.None)\n    return keep@follow\n", "UnprovenOriginRelation_Kd q; UnprovenOriginRelation_Kd ref{r}/ref{q}/i32")]
    [InlineData("z1_c", NestedResult + "ref{r}/i32\n    q outlives r\n    return q\nfunc good() -> i32\n    let long = 1\n    let lr = long@ref\n    let short = 2\n    let sr = short@ref\n    let keep = k(lr, sr, func [] () => Option.None)\n    return keep@follow\n", "")]
    [InlineData("r3", "func g(q: ref/i32, cb: (ref/i32) -> Option<ref/ref{q}/i32>) -> i32 => 0\n", "UnprovenOriginRelation_Kd ref/ref{q}/i32")]
    [InlineData("r3_call", "func g(q: ref/i32, x: ref/i32, cb: (ref/i32) -> Option<ref/ref{q}/i32>) -> i32\n    let o = cb(x)\n    return 0\n", "UnprovenOriginRelation_Kd ref/ref{q}/i32")]
    [InlineData("v2", NestedResult + "i32 => 0\n", "UnprovenOriginRelation_Kd ref{r}/ref{q}/i32")]
    [InlineData("v3", NestedResult + "i32\n    let o = f()\n    return 0\n", "UnprovenOriginRelation_Kd ref{r}/ref{q}/i32")]
    [InlineData("v3_c", NestedResult + "i32\n    q outlives r\n    let o = f()\n    return 0\n", "")]
    [InlineData("r3loc", "func leak(a: ref/i32) -> i32\n    func k(cb: (ref/i32) -> Option<ref/ref{a}/i32>) -> i32 => 0\n    return 0\n", "UnprovenOriginRelation_Kd ref/ref{a}/i32")]
    [InlineData("encloc", "func leak(a: ref/i32, b: ref/i32) -> i32\n    func k(cb: () -> Option<ref{a}/ref{b}/i32>) -> i32 => 0\n    return 0\n", "UnprovenOriginRelation_Kd ref{a}/ref{b}/i32")]
    // PLAN G962 (the owner's O-397 (A); SPEC 15.3.4, 15.6.1, 15.3.3): an anonymous function's written result is formed where it is
    // written as a Function Type's is (FormNestedResult), each clause under the enclosing premises and the signature's own inputs, for
    // every choice of its per-call Origins: whether or not the literal is called (cl2, cl2n), in a component (cl2o), over an enclosing
    // Origin (cl2e, cl2e_c), a nested Closure's (cl2r), a generic body's (cl2g, once), at a failed header fit (cl2m) and over a value
    // call's region (cl2v, J2's cl1, its input `Option<ref/i32>` a body variable); a premise of k gives no per-call Origin (pc1); a
    // body-local Borrow's Origin (esc1) is the walk's body-chain side; a clause every per-call Origin satisfies (cl2q, `static outlives
    // a`; r10l on the Function Type side, newly accepted) or one the signature's inputs entail (cl2yr, over k's p) forms no row. No input
    // names the signature's own per-call Origin (PLAN G972, the owner's O-403 (b)), so a per-call clause the inputs entail has no such
    // spelling: cl2y's input is invalid at `x`. cl2, cl2n, cl2o, cl2g, cl2m, cl2v and pc1 were A5's located Unsupported_Kd at the written
    // result (F-a, the owner's O-2) until R7-O3's U-O3 formed the per-call relation as the nested signature's declaration row (below).
    [InlineData("cl2", StaticClause + "func k(p: ref/i32) -> i32\n    let c = func [] (x: ref/i32) -> T{x} => $abort(\"no\")\n    let t = c(p)\n    return 0\n", "UnprovenOriginRelation_Kd T{x}")]
    [InlineData("cl2n", StaticClause + "func k(p: ref/i32) -> i32\n    let c = func [] (x: ref/i32) -> T{x} => $abort(\"no\")\n    return 0\n", "UnprovenOriginRelation_Kd T{x}")]
    [InlineData("cl2o", StaticClause + "func k(p: ref/i32) -> i32\n    let c = func [] (x: ref/i32) -> Option<T{x}> => $abort(\"no\")\n    let t = c(p)\n    return 0\n", "UnprovenOriginRelation_Kd Option<T{x}>")]
    [InlineData("cl2e", StaticClause + "func k(p: ref/i32) -> i32\n    let c = func [] () -> T{p} => $abort(\"no\")\n    let t = c()\n    return 0\n", "UnprovenOriginRelation_Kd T{p}")]
    [InlineData("cl2e_c", StaticClause + "func k(p: ref/i32) -> i32\n    p outlives static\n    let c = func [] () -> T{p} => $abort(\"no\")\n    let t = c()\n    return 0\n", "")]
    [InlineData("cl2s", StaticClause + "func k(p: ref/i32) -> i32\n    let c = func [] (x: ref/i32) -> T{static} => $abort(\"no\")\n    let t = c(p)\n    return 0\n", "")]
    [InlineData("cl2q", AllClause + "func k(p: ref/i32) -> i32\n    let c = func [] (x: ref/i32) -> Q{x} => $abort(\"no\")\n    return 0\n", "")]
    [InlineData("cl2y", StaticClause + "func k(p: ref/i32) -> i32\n    let c = func [] (x: ref/i32, y: ref{static}/ref{x}/i32) -> T{x} => $abort(\"no\")\n    return 0\n", "InvalidOriginBinding_Kd x")]
    [InlineData("cl2yr", StaticClause + "func k(p: ref/i32) -> i32\n    let c = func [] (y: ref{static}/ref{p}/i32) -> T{p} => $abort(\"no\")\n    return 0\n", "")]
    [InlineData("cl2r", StaticClause + "func k(p: ref/i32) -> i32\n    let c = func [] (y: ref/i32) -> i32\n        let d = func [] () -> T{y} => $abort(\"no\")\n        return 0\n    let n = c(p)\n    return 0\n", "UnprovenOriginRelation_Kd T{y}")]
    [InlineData("cl2g", StaticClause + "func mk2<U>(u: ref/U) -> i32\n    let c = func [] (x: ref/U) -> T{x} => $abort(\"no\")\n    return 0\n" + "func k(p: ref/i32) -> i32\n    let a = mk2(p)\n    let bv: bool = true\n    let b = mk2(bv@ref)\n    return 0\n", "UnprovenOriginRelation_Kd T{x}")]
    [InlineData("cl2m", StaticClause + "func k(p: ref/i32) -> i32\n    let g: (ref/i32) -> i32 = func [] (x: ref/i32) -> T{x} => $abort(\"no\")\n    return 0\n", "TypeMismatch_Kd func [] (x: ref/i32) -> T{x} => $abort(\"no\"); UnprovenOriginRelation_Kd T{x}")]
    [InlineData("cl2v", StaticClause + "func k() -> i32\n    let v: i32 = 5\n    let c = func [] (x: ref/i32, y: Option<ref/i32>) -> T{x} => $abort(\"no\")\n    let t = c($abort(\"n\"), .Some(v@ref))\n    return 0\n", "UnprovenOriginRelation_Kd T{x}")]
    [InlineData("pc1", StaticClause + "func k(p: ref/i32) -> i32\n    p outlives static\n    let c = func [] (x: ref/i32) -> T{x} => $abort(\"no\")\n    let t = c(p)\n    return 0\n", "UnprovenOriginRelation_Kd T{x}")]
    [InlineData("esc1", StaticClause + "func k(p: ref/i32) -> i32\n    let v: i32 = 1\n    let r = v@ref\n    let c = func [] () -> T{r} => $abort(\"no\")\n    return 0\n", "UnsatisfiedOriginRelation_Kd T{r}")]
    [InlineData("r10l", AllClause + "func k(p: ref/i32) -> i32\n    let g: Option<(ref/i32) -> Q> = .None\n    return 0\n", "")]
    // PLAN G962 C1 (SPEC 15.6.1, 15.3.3): a definition assumes its result Type well formed, its Types' own clauses included (each call
    // proves them), so every reader of k's premises sees `p outlives static` from `T{p}`: an anonymous function's written result
    // (kr1; generic, passed to a call, in a method: kr1g, kr1n, kr1m; beside a returned `.None`: kr1b), a local and a Function Type
    // annotation (kr1l, kr1f), the body's own fit and a call in it (kr1s, kr1q: PLAN G967's result half). A clause the result Type does
    // not give stays the literal's record (kr1x, kr1y), and a call proves the clause (kr1i: one record, at the argument since the owner's
    // O-835 (A) makes the call's region `static` by T's clause, which the argument's fit relates).
    [InlineData("kr1", StaticClause + "func k(p: ref/i32) -> T{p}\n    let c = func [] () -> T{p} => $abort(\"no\")\n    return $abort(\"no\")\n", "")]
    [InlineData("kr1g", StaticClause + "func k<U>(p: ref/U) -> T{p}\n    let c = func [] () -> T{p} => $abort(\"no\")\n    return $abort(\"no\")\n", "")]
    [InlineData("kr1n", StaticClause + "func keep<V>(v: V) -> i32 => 0\nfunc k(p: ref/i32) -> T{p}\n    let n = keep(func [] () -> T{p} => $abort(\"no\"))\n    return $abort(\"no\")\n", "")]
    [InlineData("kr1m", StaticClause + "struct H\n    public func mk(self: ref/Self, p: ref/i32) -> T{p}\n        let c = func [] () -> T{p} => $abort(\"no\")\n        return $abort(\"no\")\n", "")]
    [InlineData("kr1b", StaticClause + "func k(p: ref/i32) -> Option<T{p}>\n    let c = func [] () -> T{p} => $abort(\"no\")\n    return .None\n", "")]
    [InlineData("kr1l", StaticClause + "func k(p: ref/i32) -> T{p}\n    let o: Option<T{p}> = .None\n    return $abort(\"no\")\n", "")]
    [InlineData("kr1f", StaticClause + "func k(p: ref/i32) -> T{p}\n    let g: Option<() -> T{p}> = .None\n    return $abort(\"no\")\n", "")]
    [InlineData("kr1s", StaticClause + "func k(p: ref/i32) -> T{p}\n    let s: ref{static}/i32 = p\n    return $abort(\"no\")\n", "")]
    [InlineData("kr1q", StaticClause + "func mk(x: Option<ref{origin q}/i32>, y: ref{q}/i32) -> T{q} => $abort(\"no\")\nfunc k(p: ref/i32) -> T{p}\n    let t = mk(.None, p)\n    return t@move\n", "")]
    [InlineData("kr1x", StaticClause + "func k(p: ref/i32, q: ref/i32) -> T{p}\n    let c = func [] () -> T{q} => $abort(\"no\")\n    return $abort(\"no\")\n", "UnprovenOriginRelation_Kd T{q}")]
    [InlineData("kr1y", StaticClause + AllClause + "func k(p: ref/i32) -> Q{p}\n    let c = func [] () -> T{p} => $abort(\"no\")\n    return $abort(\"no\")\n", "UnprovenOriginRelation_Kd T{p}")]
    // PLAN G464 (SPEC 15.6.1, 15.3.4, 15.6.4 step 3): a call's instantiated Function result is well formed by the clauses the call
    // proves: its nested input is that signature's premise, proven at its calls (o6i, o6ri: the value call's record at `.None`, which
    // carries that input, so its UnprovenConstraint_Kd goes: G1278-A, Q13, F-2), and its nested result was judged where r wrote it, under
    // r's nested input (o6r). Dev's UnprovenConstraint_Kd at `r(s)` goes: acceptance moves (o6v, o6r) and a false record (o6i, o6ri).
    [InlineData("o6v", StaticClause + FunctionResult + "    let f = r(s)\n    return 0\n", "")]
    [InlineData("o6r", StaticClause + FunctionBothResult + "    let f = r(s)\n    return 0\n", "")]
    [InlineData("o6i", StaticClause + FunctionResult + "    let f = r(s)\n    return f(.None)\n", "UnprovenOriginRelation_Kd .None")]
    [InlineData("o6ri", StaticClause + FunctionBothResult + "    let f = r(s)\n    let o = f(.None)\n    return 0\n", "UnprovenOriginRelation_Kd .None")]
    [InlineData("o6s", StaticClause + FunctionResult + "    s outlives static\n    let f = r(s)\n    return f(.None)\n", "")]
    [InlineData("kr1i", StaticClause + "func k(p: ref/i32) -> T{p}\n    let c = func [] () -> T{p} => $abort(\"no\")\n    return $abort(\"no\")\nfunc m(q: ref/i32) -> i32\n    let t = k(q)\n    return 0\n", "UnprovenOriginRelation_Kd q")]
    // PLAN G216 (b), R7-O3 U-O3 (SPEC 15.3.4: a nested signature's result is well formed under the declaration's premises and its own
    // well-formed inputs for every choice of its per-call Origins; a per-call relation must follow from those inputs): a relation with a
    // per-call end is the nested signature's declaration row, judged by Binding where it is written, not a row of the evaluating body (A5's
    // located Unsupported_Kd before, valid or not). A Closure's and a local Function Type's result at the input's per-call Origin
    // (u1, u2), over a body local's Origin (u1loc), by the enclosing clause's chain (u4), the result's meet of two inputs (umeet, SPEC
    // 15.4.3 rule 2 and 15.3.6), a result over a body local's region (usl: no bound of the region), a Closure in a Closure body chaining
    // both inputs (uin_chain), its own input (uin_okin) or neither (uin_bad), and a Function value input (ufn): each valid one accepted.
    [InlineData("u1", "func k(q: ref/i32) -> i32\n    let h = func [q] (p: ref/ref{q}/i32) -> Option<ref/ref{q}/i32> => Option.Some(p)\n    let o = h(q@ref)\n    return 0\n", "")]
    [InlineData("u1_n", "func k(q: ref/i32) -> i32\n    let n = 1\n    let h = func [q] (p: ref/i32) -> Option<ref/ref{q}/i32> => Option.None\n    let o = h(n@ref)\n    return 0\n", "UnprovenOriginRelation_Kd ref/ref{q}/i32")]
    [InlineData("u2", "func k(q: ref/i32) -> i32\n    var f: (ref/ref{q}/i32) -> Option<ref/ref{q}/i32> = func (p) => Option.Some(p)\n    let o = f(q@ref)\n    return 0\n", "")]
    [InlineData("u2_n", "func k(q: ref/i32) -> i32\n    let n = 1\n    var f: (ref/i32) -> Option<ref/ref{q}/i32> = func (p) => Option.None\n    let o = f(n@ref)\n    return 0\n", "UnprovenOriginRelation_Kd ref/ref{q}/i32")]
    [InlineData("u1loc", "func k() -> i32\n    let x = 5\n    let q = x@ref\n    let h = func [q] (p: ref/ref{q}/i32) -> Option<ref/ref{q}/i32> => Option.Some(p)\n    let o = h(q@ref)\n    return 0\n", "")]
    [InlineData("u1loc_n", "func k() -> i32\n    let x = 5\n    let q = x@ref\n    let n = 1\n    let h = func [q] (p: ref/i32) -> Option<ref/ref{q}/i32> => Option.None\n    let o = h(n@ref)\n    return 0\n", "UnprovenOriginRelation_Kd ref/ref{q}/i32")]
    [InlineData("u4", "func k(q: ref/i32, r: ref/i32) -> i32\n    q outlives r\n    let h = func [] (p: ref/ref{r}/i32) -> Option<ref/ref{q}/i32> => Option.None\n    let o = h(r@ref)\n    return 0\n", "")]
    [InlineData("u4_n", "func k(q: ref/i32, r: ref/i32) -> i32\n    r outlives q\n    let h = func [] (p: ref/ref{r}/i32) -> Option<ref/ref{q}/i32> => Option.None\n    let o = h(r@ref)\n    return 0\n", "UnprovenOriginRelation_Kd ref/ref{q}/i32")]
    [InlineData("umeet", "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/ref{q}/i32, s: ref/ref{q}/i32) -> Option<ref{p and s}/ref{q}/i32> => Option.None\n    return 0\n", "")]
    [InlineData("umeet_n", "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/i32, s: ref/i32) -> Option<ref{p and s}/ref{q}/i32> => Option.None\n    return 0\n", "UnprovenOriginRelation_Kd ref{p and s}/ref{q}/i32")]
    [InlineData("usl_n", "func k() -> i32\n    let x = 5\n    let q = x@ref\n    let h = func [] (p: ref/i32) -> Option<ref{q}/ref{p}/i32> => Option.None\n    return 0\n", "UnprovenOriginRelation_Kd ref{q}/ref{p}/i32")]
    [InlineData("uin_chain", "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/ref{q}/i32) -> i32\n        let h2 = func [] (r: ref/ref{p}/i32) -> Option<ref/ref{q}/i32> => Option.None\n        return 0\n    return 0\n", "")]
    [InlineData("uin_okin", "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/ref{q}/i32) -> i32\n        let h2 = func [] (r: ref/ref{p}/i32) -> Option<ref/ref{p}/i32> => Option.Some(r)\n        return 0\n    return 0\n", "")]
    [InlineData("uin_bad", "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/ref{q}/i32) -> i32\n        let h2 = func [] (r: ref/i32) -> Option<ref/ref{p}/i32> => Option.None\n        return 0\n    return 0\n", "UnprovenOriginRelation_Kd ref/ref{p}/i32")]
    [InlineData("ufn", "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/ref{q}/i32, g: (ref/i32) -> ref{q}/i32) -> Option<ref/ref{q}/i32> => Option.Some(p)\n    return 0\n", "")]
    // PLAN G2414 (the line review's B1; SPEC 15.3.4, 15.6.1): an anonymous function's signature is a nested signature as a Function Type's
    // is, so its input, a premise there, proves its result's projection (clproj, g2309's g-prown-fix-v; two inputs, clproj2) and a Type
    // parameter's atom (clbare, refused on dev); an input that states nothing of it proves nothing (clproj_n, clproj2_n).
    [InlineData("clproj", Mp + "    let u = func [] (p: Option<ref{r}/T.(Src).X>) -> Option<ref{r}/T.(Src).X> => p@move\n    return r\n", "")]
    [InlineData("clproj_n", Mp + "    let u = func [] (p: Option<ref{r}/i32>) -> Option<ref{r}/T.(Src).X> => .None\n    return r\n", "UnprovenOriginRelation_Kd ref{r}/T.(Src).X")]
    [InlineData("clproj2", Mp + "    let u = func [] (n: i32, p: Option<ref{r}/T.(Src).X>) -> Option<ref{r}/T.(Src).X> => p@move\n    return r\n", "")]
    [InlineData("clproj2_n", Mp + "    let u = func [] (n: i32, p: Option<ref{r}/i32>) -> Option<ref{r}/T.(Src).X> => .None\n    return r\n", "UnprovenOriginRelation_Kd ref{r}/T.(Src).X")]
    [InlineData("clbare", Mp + "    let u = func [] (p: Option<ref{r}/T>) -> Option<ref{r}/T> => p@move\n    return r\n", "")]
    public void ANestedResultIsJudgedWhereItIsWritten(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);

    // PLAN G2995 (SPEC 15.4.4, 15.3.4, 15.6.1): what a local's annotation owes at its sites (a projection's subject and its evidence, a nested
    // signature's result, a layer there, a family application) is formed over the Type that the declaration resolves (FormAtSite). Beside a declared
    // Type that holds one of them at a value (Eql), every omitted Origin of the annotation stays open until then: one that completes as a nested signature's own per-call Origin is no Origin
    // that the signature stores, and in that signature's result a relation over it is the signature's own (layer, clause). A projection in a
    // nested input counts as one outside every nested signature, in an expression too, so no input proves its condition, a condition's, a layer's,
    // its evidence's or a family application's (input_n, input_other_n, evidence_input_n, premise_*_n); in a nested result an input does
    // (premise_result), and a declared Type's own condition in an input is the signature's premise (input_whole).
    // Such a condition on a per-call Origin follows from the inputs of its signature alone, which the resolved projection is one of (SPEC 15.6.1): from Ph<T>{b},
    // which keeps the Origin (call_kept), never from i32 (call_dropped_n, call_layer_n). A literal's input is one of a nested signature too (closure_*).
    // What Zc's `associate` needs stands at the projection, as Zo's (evidence_n), and what Zn's Field needs at the subject (drop_n): SPEC
    // 8.6.1 "These conditions belong to the conformance and do not become well-formedness conditions of the conforming Type" (the owner's
    // O-820 (B'), PLAN G2242); G2995 wrote the rows when a specification still counted as its Type's formation.
    [Theory]
    [InlineData("let", "let z: (Option<Zc<(ref/i32) -> ref/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("let_n", "let z: (Option<Zc<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{origin k}.(Kk).X; UnprovenOriginRelation_Kd (Option<Zc<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>)")]
    [InlineData("var", "var z: (Option<Zc<(ref/i32) -> ref/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("var_n", "var z: (Option<Zc<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{origin k}.(Kk).X; UnprovenOriginRelation_Kd (Option<Zc<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>)")]
    [InlineData("late", "var z: (Option<Zc<(ref/i32) -> ref/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>)\n", "")]
    [InlineData("late_n", "var z: (Option<Zc<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>)\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{origin k}.(Kk).X; UnprovenOriginRelation_Kd (Option<Zc<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>)")]
    [InlineData("drop", "let z: (Option<Zn<(ref/i32) -> ref/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("drop_n", "let z: (Option<Zn<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd Zn<ref{s}/i32>{origin k}")]
    [InlineData("tuple", "let z: (i32, Option<Zc<(ref/i32) -> ref/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (1, .None, .None)\n", "")]
    [InlineData("tuple_n", "let z: (i32, Option<Zc<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (1, .None, .None)\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{origin k}.(Kk).X; UnprovenOriginRelation_Kd (i32, Option<Zc<ref{s}/i32>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>)")]
    [InlineData("result", "let z: Option<() -> Option<Zc<(ref/i32) -> ref/i32>{q}.(Kk).X>> = .None\n", "")]
    [InlineData("result_n", "let z: Option<() -> Option<Zc<ref{s}/i32>{q}.(Kk).X>> = .None\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{q}.(Kk).X; UnprovenOriginRelation_Kd Option<Zc<ref{s}/i32>{q}.(Kk).X>")]
    [InlineData("result_late", "var z: Option<() -> Option<Zc<(ref/i32) -> ref/i32>{q}.(Kk).X>>\n", "")]
    [InlineData("result_late_n", "var z: Option<() -> Option<Zc<ref{s}/i32>{q}.(Kk).X>>\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{q}.(Kk).X; UnprovenOriginRelation_Kd Option<Zc<ref{s}/i32>{q}.(Kk).X>")]
    [InlineData("result_whole", "let z: Option<() -> Option<Zn<(ref/i32) -> ref/i32>{q}>> = .None\n", "")]
    [InlineData("result_whole_n", "let z: Option<() -> Option<Zn<ref{s}/i32>{q}>> = .None\n", "UnprovenOriginRelation_Kd Option<Zn<ref{s}/i32>{q}>")]
    [InlineData("result_result", "let z: Option<() -> () -> Option<Zn<(ref/i32) -> ref/i32>{q}>> = .None\n", "")]
    [InlineData("result_result_n", "let z: Option<() -> () -> Option<Zn<ref{s}/i32>{q}>> = .None\n", "UnprovenOriginRelation_Kd Option<Zn<ref{s}/i32>{q}>")]
    [InlineData("input", "let z: (Option<(Option<Zc<(ref/i32) -> ref/i32>{origin k}.(Kk).X>) -> i32>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("input_n", "let z: (Option<(Option<Zc<ref{s}/i32>{origin k}.(Kk).X>) -> i32>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{origin k}.(Kk).X")]
    [InlineData("input_input", "let z: (Option<((Option<Zc<(ref/i32) -> ref/i32>{origin k}.(Kk).X>) -> i32) -> i32>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("input_input_n", "let z: (Option<((Option<Zc<ref{s}/i32>{origin k}.(Kk).X>) -> i32) -> i32>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{origin k}.(Kk).X")]
    [InlineData("input_whole", "let z: (Option<(Option<Zn<ref{s}/i32>{origin k}>) -> i32>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("input_other_n", "let z: (Option<(Option<Zn<ref{s}/i32>{origin j}>, Option<Zc<ref{s}/i32>{origin k}.(Kk).X>) -> i32>, Option<Eql{a: k, b: q}>, Option<Eql{a: j, b: q}>) = (.None, .None, .None)\n", "UnprovenOriginRelation_Kd Zc<ref{s}/i32>{origin k}.(Kk).X")]
    [InlineData("set", "let z: (Option<Zc<W{origin j}>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>, Option<Eql{a: j, b: q}>) = (.None, .None, .None)\n", "")]
    [InlineData("set_n", "let z: (Option<Zc<W{origin j}>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>, Option<Eql{a: j, b: s}>) = (.None, .None, .None)\n", "UnprovenOriginRelation_Kd Zc<W{origin j}>{origin k}.(Kk).X; UnprovenOriginRelation_Kd (Option<Zc<W{origin j}>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>, Option<Eql{a: j, b: s}>)")]
    [InlineData("result_set", "let z: Option<() -> Option<Zc<W{q}>{q}.(Kk).X>> = .None\n", "")]
    [InlineData("result_set_n", "let z: Option<() -> Option<Zc<W{s}>{q}.(Kk).X>> = .None\n", "UnprovenOriginRelation_Kd Zc<W{s}>{q}.(Kk).X; UnprovenOriginRelation_Kd Option<Zc<W{s}>{q}.(Kk).X>")]
    [InlineData("input_set", "let z: (Option<(Option<Zc<W{origin j}>{origin k}.(Kk).X>) -> i32>, Option<Eql{a: k, b: q}>, Option<Eql{a: j, b: q}>) = (.None, .None, .None)\n", "")]
    [InlineData("input_set_n", "let z: (Option<(Option<Zc<W{origin j}>{origin k}.(Kk).X>) -> i32>, Option<Eql{a: k, b: q}>, Option<Eql{a: j, b: s}>) = (.None, .None, .None)\n", "UnprovenOriginRelation_Kd Zc<W{origin j}>{origin k}.(Kk).X")]
    [InlineData("aggregate", "let z: (Option<Zc<(ref/i32) -> W>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("aggregate_n", "let z: (Option<Zc<(ref/i32) -> W{s}>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd Zc<(ref/i32) -> W{s}>{origin k}.(Kk).X; UnprovenOriginRelation_Kd (Option<Zc<(ref/i32) -> W{s}>{origin k}.(Kk).X>, Option<Eql{a: k, b: q}>)")]
    [InlineData("layer", "let z: (Option<((ref/Option<ref{s}/i32>) -> ref/Option<ref{s}/i32>, W{origin k})>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("layer_n", "let z: (Option<((ref/i32) -> ref/Option<ref{s}/i32>, W{origin k})>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd ref/Option<ref{s}/i32>")]
    [InlineData("clause", "let z: (Option<((ref/Option<ref{s}/i32>) -> Option<Zn<ref{s}/i32>>, W{origin k})>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("clause_n", "let z: (Option<((ref/i32) -> Option<Zn<ref{s}/i32>>, W{origin k})>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd Option<Zn<ref{s}/i32>>")]
    [InlineData("evidence", "let z: (Option<Zo{a: origin kA, b: origin kB}.(Kg).X>, Option<Eql{a: kA, b: q}>, Option<Eql{a: kB, b: q}>) = (.None, .None, .None)\n", "")]
    [InlineData("evidence_n", "let z: (Option<Zo{a: origin kA, b: origin kB}.(Kg).X>, Option<Eql{a: kA, b: s}>, Option<Eql{a: kB, b: q}>) = (.None, .None, .None)\n", "UnprovenOriginRelation_Kd Zo{a: origin kA, b: origin kB}.(Kg).X; UnprovenOriginRelation_Kd (Option<Zo{a: origin kA, b: origin kB}.(Kg).X>, Option<Eql{a: kA, b: s}>, Option<Eql{a: kB, b: q}>)")]
    [InlineData("evidence_input", "let z: (Option<(Option<Zo{a: origin kA, b: origin kB}.(Kg).X>) -> i32>, Option<Eql{a: kA, b: q}>, Option<Eql{a: kB, b: q}>) = (.None, .None, .None)\n", "")]
    [InlineData("evidence_input_n", "let z: (Option<(Option<Zo{a: origin kA, b: origin kB}.(Kg).X>) -> i32>, Option<Eql{a: kA, b: s}>, Option<Eql{a: kB, b: q}>) = (.None, .None, .None)\n", "UnprovenOriginRelation_Kd Zo{a: origin kA, b: origin kB}.(Kg).X")]
    [InlineData("family", "let z: (Option<(Zf<(ref/i32) -> ref/i32>.(Fam).V{q}, W{origin k})>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "")]
    [InlineData("family_n", "let z: (Option<(Zf<ref{s}/i32>.(Fam).V{q}, W{origin k})>, Option<Eql{a: k, b: q}>) = (.None, .None)\n", "UnprovenOriginRelation_Kd (Option<(Zf<ref{s}/i32>.(Fam).V{q}, W{origin k})>, Option<Eql{a: k, b: q}>); UnprovenOriginRelation_Kd Zf<ref{s}/i32>.(Fam).V{q}")]
    [InlineData("premise_input_n", "let r = x\n    let z: Option<(Option<Zn<ref{s}/i32>{r}>, Option<Zn<ref{s}/i32>{r}.(Kk).X>) -> i32> = .None\n", "UnprovenOriginRelation_Kd Zn<ref{s}/i32>{r}")]
    [InlineData("premise_result_input_n", "let r = x\n    let z: Option<(Option<Zn<ref{s}/i32>{r}>) -> Option<(Option<Zn<ref{s}/i32>{r}.(Kk).X>) -> i32>> = .None\n", "UnprovenOriginRelation_Kd Zn<ref{s}/i32>{r}")]
    [InlineData("premise_layer_n", "let r = x\n    let z: Option<(Option<Zn<ref{s}/i32>{r}>, Option<Zh<ref{r}/ref{s}/i32>.(Kk).X>) -> i32> = .None\n", "UnprovenOriginRelation_Kd ref{r}/ref{s}/i32")]
    [InlineData("premise_family_n", "let r = x\n    let z = Option<(Option<Zn<ref{s}/i32>{r}>, Option<Zv.(Vw).V{s, r}>) -> i32>.None\n", "UnprovenOriginRelation_Kd Zv.(Vw).V{s, r}")]
    [InlineData("own_layer", "let r = x\n    let z: Option<(Option<Zh<ref{r}/ref{q}/i32>.(Kk).X>) -> i32> = .None\n", "")]
    [InlineData("own_layer_n", "let r = x\n    let z: Option<(Option<Zh<ref{r}/ref{s}/i32>.(Kk).X>) -> i32> = .None\n", "UnprovenOriginRelation_Kd ref{r}/ref{s}/i32")]
    [InlineData("own_family", "let z: Option<(Option<Zv.(Vw).V{q, q}>) -> i32> = .None\n", "")]
    [InlineData("own_family_n", "let z: Option<(Option<Zv.(Vw).V{s, q}>) -> i32> = .None\n", "InvalidOriginBinding_Kd Zv.(Vw).V{s, q}")]
    [InlineData("closure_layer", "let z = func [] (p: Option<Zh<ref{q}/ref{q}/i32>.(Kk).X>) -> i32 => 1\n", "")]
    [InlineData("closure_layer_n", "let z = func [] (p: Option<Zh<ref{q}/ref{s}/i32>.(Kk).X>) -> i32 => 1\n", "UnprovenOriginRelation_Kd ref{q}/ref{s}/i32")]
    [InlineData("call_kept", "let z: Option<(Option<Zc<ref{s}/i32>.(Kk).X>) -> i32> = .None\n", "")]
    [InlineData("call_dropped_n", "let z: Option<(Option<Zn<ref{s}/i32>.(Kk).X>) -> i32> = .None\n", "UnprovenOriginRelation_Kd Zn<ref{s}/i32>")]
    [InlineData("call_layer_n", "let z: Option<(Option<Zh<ref/ref{s}/i32>.(Kk).X>) -> i32> = .None\n", "UnprovenOriginRelation_Kd ref/ref{s}/i32")]
    [InlineData("premise_result", "let z: (Option<(Option<Zn<ref{s}/i32>{origin m}>) -> Option<Zn<ref{s}/i32>{q}.(Kk).X>>, Option<Eql{a: m, b: q}>) = (.None, .None)\n", "")]
    [InlineData("family_input", "let z: (Option<(Option<Zf<(ref/i32) -> ref/i32>.(Fam).V{q}>) -> i32>, Option<W{origin k}>, Option<Eql{a: k, b: q}>) = (.None, .None, .None)\n", "")]
    public void AnAnnotationIsFormedByItsDeclaration(string form, string local, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, LocalOriginClauseTest.EqlType + Annotated + "    " + local + "    return 1\n", records, null);

    // PLAN G2974 beside G3905 (SPEC 15.3.2, 15.3.4, 15.6.1): what a projection in a nested signature's input needs is stated by the signature that writes it, or owed where
    // a Type's storage does, but for a condition on a per-call Origin of that nested signature: no call of the outer one could prove it, so it is judged there.
    [Theory]
    [InlineData("stated", "func g(x: ref{origin q}/i32, y: ref{origin s}/i32, z: Option<(Option<Zn<ref{s}/i32>{q}.(Kk).X>) -> i32>) -> i32 => 1\nfunc go(x: ref/i32, y: ref/i32) -> i32 => g(x, y, .None)\n", "")]
    [InlineData("kept", "func g(y: ref{origin s}/i32, z: Option<(Option<Zc<ref{s}/i32>.(Kk).X>) -> i32>) -> i32 => 1\nfunc go(y: ref/i32) -> i32 => g(y, .None)\n", "")]
    [InlineData("dropped_n", "func g(y: ref{origin s}/i32, z: Option<(Option<Zn<ref{s}/i32>.(Kk).X>) -> i32>) -> i32 => 1\nfunc go(y: ref/i32) -> i32 => g(y, .None)\n", "UnprovenOriginRelation_Kd Zn<ref{s}/i32>")]
    [InlineData("field", "struct Host {origin q, origin s}\n    public let z: Option<(Option<Zn<ref{s}/i32>{q}.(Kk).X>) -> i32>\n    public init() => self.z = .None\nfunc go(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n    let h: Option<Host{q: q, s: q}> = .None\n    return 1\n", "")]
    [InlineData("field_n", "struct Host {origin q, origin s}\n    public let z: Option<(Option<Zn<ref{s}/i32>{q}.(Kk).X>) -> i32>\n    public init() => self.z = .None\nfunc go(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n    let h: Option<Host{q: q, s: s}> = .None\n    return 1\n", "UnprovenOriginRelation_Kd Option<Host{q: q, s: s}>")]
    [InlineData("field_beside_n", "struct Host {origin q, origin s}\n    public let z: Option<(Option<Zn<ref{s}/i32>{q}>, Option<Zn<ref{s}/i32>{q}.(Kk).X>) -> i32>\n    public init() => self.z = .None\nfunc go(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n    let h: Option<Host{q: q, s: s}> = .None\n    return 1\n", "UnprovenOriginRelation_Kd Option<Host{q: q, s: s}>")]
    [InlineData("field_evidence", "struct Host {origin q, origin s}\n    public let z: Option<(Option<Zc<ref{s}/i32>{q}.(Kk).X>) -> i32>\n    public init() => self.z = .None\nfunc go(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n    let h: Option<Host{q: q, s: q}> = .None\n    return 1\n", "")]
    [InlineData("field_evidence_n", "struct Host {origin q, origin s}\n    public let z: Option<(Option<Zc<ref{s}/i32>{q}.(Kk).X>) -> i32>\n    public init() => self.z = .None\nfunc go(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n    let h: Option<Host{q: q, s: s}> = .None\n    return 1\n", "UnprovenOriginRelation_Kd Option<Host{q: q, s: s}>")]
    [InlineData("clause", "func g<T>(y: ref{origin s}/i32, t: ref/T) -> i32\n    T is Callable<(Option<Zc<ref{s}/i32>.(Kk).X>) -> i32>\n    return 1\n", "")]
    [InlineData("getter", "struct Get {origin q, origin s}\n    public let x: ref{q}/i32\n    public let y: ref{s}/i32\n    public init(x: ref{q}/i32, y: ref{s}/i32)\n        self.x = x\n        self.y = y\n    public computed z: Option<(Option<Zn<ref{s}/i32>{q}.(Kk).X>) -> i32>\n        get() => .None\n", "")]
    [InlineData("getter_n", "struct Get {origin q, origin s}\n    public let x: ref{q}/i32\n    public let y: ref{s}/i32\n    public init(x: ref{q}/i32, y: ref{s}/i32)\n        self.x = x\n        self.y = y\n    public computed z: Option<(Option<Zn<ref{s}/i32>.(Kk).X>) -> i32>\n        get() => .None\n", "UnprovenOriginRelation_Kd Zn<ref{s}/i32>")]
    [InlineData("method_n", "struct Sb\n    public init() => ()\n    public func m(self: ref/Self, y: ref{origin s}/i32, z: Option<(Option<Zn<ref{s}/i32>.(Kk).X>) -> i32>) -> i32 => 1\n", "UnprovenOriginRelation_Kd Zn<ref{s}/i32>")]
    [InlineData("requirement_n", "contract Kb\n    func m(self: ref/Self, y: ref{origin s}/i32, z: Option<(Option<Zn<ref{s}/i32>.(Kk).X>) -> i32>) -> i32\n", "UnprovenOriginRelation_Kd Zn<ref{s}/i32>")]
    [InlineData("payload", "enum Ev {origin q, origin s}\n    One(ref{q}/i32)\n    Two(ref{s}/i32)\n    Hand(Option<(Option<Zn<ref{s}/i32>{q}.(Kk).X>) -> i32>)\nfunc go(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n    let h: Option<Ev{q: q, s: q}> = .None\n    return 1\n", "")]
    [InlineData("payload_n", "enum Ev {origin q, origin s}\n    One(ref{q}/i32)\n    Two(ref{s}/i32)\n    Hand(Option<(Option<Zn<ref{s}/i32>{q}.(Kk).X>) -> i32>)\nfunc go(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n    let h: Option<Ev{q: q, s: s}> = .None\n    return 1\n", "UnprovenOriginRelation_Kd Option<Ev{q: q, s: s}>")]
    [InlineData("base_n", "open struct Bs<T>\n    public init() => ()\nstruct Dv {origin q, origin s} : Bs<Option<(Option<Zn<ref{s}/i32>{q}.(Kk).X>) -> i32>>\n    public let x: ref{q}/i32\n    public let y: ref{s}/i32\n    public init(x: ref{q}/i32, y: ref{s}/i32) : base()\n        self.x = x\n        self.y = y\nfunc go(x: ref{origin q}/i32, y: ref{origin s}/i32) -> i32\n    let h: Option<Dv{q: q, s: s}> = .None\n    return 1\n", "UnprovenOriginRelation_Kd Option<Dv{q: q, s: s}>")]
    [InlineData("static", "group Kept\n    public var z: Option<(Option<Zh<ref/ref{static}/i32>.(Kk).X>) -> i32> = .None\n", "")]
    [InlineData("static_n", "group Kept\n    public var z: Option<(Option<Zh<ref{static}/ref/i32>.(Kk).X>) -> i32> = .None\n", "UnprovenOriginRelation_Kd ref{static}/ref/i32")]
    public void AProjectionInANestedInputIsStatedAroundItAndItsPerCallConditionsAreItsOwn(string form, string program, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, LocalOriginClauseTest.EqlType + Annotated + "    return 1\n" + program, records, null);

    // An Item whose declared clause a conversion target would give (cl1): the target's result relates its per-call Origin to `static`
    // beyond its input, so it is recorded where it is written (DECISIONS R4-M162); the erased Item of ItemUses stays valid when called (rk4).
    // cl1 was A5's located Unsupported_Kd at the target's written relation (F-a, H5's (e) list) until R7-O3's U-O3 moved the Language
    // record back to Binding at the same site.
    [Theory]
    [InlineData("cl1", "func pin1(q: ref/i32) -> Option<ref{static}/ref{q}/i32>\n    q outlives static\n    return .None\nfunc mk() -> i32\n    let g: (ref/i32) -> Option<ref{static}/(ref/i32)> = pin1\n    return 0\n", "UnprovenOriginRelation_Kd ref{static}/(ref/i32)")]
    [InlineData("rk4", "func leak(p: ref/i32, q: ref/i32) -> (Option<ref{p}/ref{q}/i32>, ref{p}/i32)\n    return (.None, q)\nfunc use(x: ref/i32) -> i32\n    let local: i32 = 5\n    let g: (ref/i32, ref/i32) -> (Option<ref/(ref/i32)>, ref/i32) = leak\n    return g(x, local@ref).1@follow\n", "")]
    public void AnItemsClauseHoldsByItsTargetClausesTheTargetGives(string form, string body, string records)
        => OriginRelationDiagnosticTest.AssertRecords(form, body, records, null);
}
