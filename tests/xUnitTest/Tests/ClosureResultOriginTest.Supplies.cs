// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// What a nested body supplies at a region of the body around it, or at a meet that names it, is a source of that region (SPEC 15.8.2, 15.6.5;
// Binding.RecordSupply), so the result publishes it.
public partial class ClosureResultOriginTest
{
    // C, contravariant, so c's candidate is its lower bound b and h has none; D, covariant.
    private const string SupplyTypes = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n" +
        "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n" +
        "func un(e: Option<ref{origin a}/i32>, d: ref{a}/i32) -> ref{a}/i32\n    match e\n        .Some(let x) => return x\n        .None => return d\n";

    // Ou's clause is that of a Container of the Type that converts (container-clause).
    private const string ContainerTypes = "struct Ou<F, A, Q, W>\n    F is Callable<(A, uniq/Q, W) -> ()>\n    public let f: F\n    public init(f: F, x: ref/A, q: ref/Q, w: ref/W) => self.f = f@move\n" +
        "    public func mk(self: Self) -> Ou<F, A, Q, W>.In => Ou<F, A, Q, W>.In.init(self.f@move)\n    public struct In\n        Self is Go<A, Q, W>\n        public let f: F\n        public init(f: F) => self.f = f@move\n" +
        "        public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.f(x@move, s, w@move)\n";

    // A nested body that captures e assumes `c outlives` the name (15.6.5) and reads c as its candidate b, so it hands out b's value there while no
    // relation of f's own body leads from b to h: `f` published o alone, and safe code read a freed value through it (`call`, O0 and O2; PLAN
    // G3045). Each row is one body in two programs: as written, refused at the caller's use, which needs `b outlives o`, and with
    // that clause, valid. The region alone (region, region-call) gets the verdict of the meet that names it (result, call). The stated rows hold the same
    // relation, which a Type "only states", and hand out o's value alone: valid in both.
    // before-the-value*: w supplies b at a slot whose value, h, is fixed only at the end of f's body; the value takes the supply too, else f publishes the
    // place as `(o and r)`, r the call's own Origin, and nobody asks b (native: a freed value read, O0 and O2; PLAN G3429).
    // own-before-the-value*: w supplies b at q, a `var`'s region, and f itself puts q at `(t and o)` before t has its value, h: a source of the value too (PLAN G3429); own-at-the-value: at h itself.
    // beside-slot-*: b goes into u, whose value is the meet of b and t: it is no source of t until y takes it.
    // capture, let, supplied-meet, own-store: the record at `let w` is one too many (PLAN G3235; one failure, at the return: SPEC 15.8.2, 23.1.2).
    [Theory]
    [InlineData("region", "ref{o}/i32", "", "h", "return func [e] (z: ref{b}/i32) -> ref{h}/i32 => z", "let g = f@move()|return g(b)", "UnprovenOriginRelation_Kd: return g(b)")]
    [InlineData("region-call", "ref{o}/i32", "", "h", "let w = func [e] (z: ref{b}/i32) -> ref{h}/i32 => z|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("result", "ref{o}/i32", "", "h and o", "return func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z", "let g = f@move()|return g(b)", "UnprovenOriginRelation_Kd: return g(b)")]
    [InlineData("result-bound", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "return func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z", "let g = f@move()|return g(b)", "UnprovenOriginRelation_Kd: return g(b)")]
    [InlineData("call", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("call-bound", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("captured-value", "ref{o}/i32", "", "h and o", "let w = func [e, b] () -> ref{h and o}/i32 => b|return w()", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("option", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|return Option.Some(w(b))", "return un(f@move(), o)", "UnprovenOriginRelation_Kd: return un(f@move(), o)")]
    [InlineData("tuple", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|return (w(b), 1)", "let g = f@move()|return g.0", "UnprovenOriginRelation_Kd: return g.0")]
    [InlineData("struct", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|return D.init(w(b))", "let g = f@move()|return g.v", "UnprovenOriginRelation_Kd: return g.v")]
    [InlineData("capture", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|let x = w(b)|return func [x] () => x", "let g = f@move()|return g()", "UnprovenOriginRelation_Kd: let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z | UnprovenOriginRelation_Kd: return g()")]
    [InlineData("let", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|let x = w(b)|return x", "return f@move()", "UnprovenOriginRelation_Kd: let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z | UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("var", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|var x: ref/i32 = o|x = w(b)|return x", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("two-steps", "ref{o}/i32", "", "h and o", "let w1 = func [e] (z: ref{b}/i32) -> ref{c}/i32 => z|let w2 = func [e] (z: ref{c}/i32) -> ref{h and o}/i32 => z|return w2(w1(b))", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("called-below", "ref{o}/i32", "", "h and o", "let m = func [e, b] ()|    let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|    return w(b)|return m()", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("callback", "ref{o}/i32", "", "h and o", "let c0 = func (y: ref{h and o}/i32) => y|let w = func [e, c0] (z: ref{b}/i32) => c0(z)|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("own-callback", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32)|    let c0 = func (y: ref{h and o}/i32) => y|    return c0(z)|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("own-variable", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32)|    var y: ref{h and o}/i32 = z|    var q = y|    return q|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("own-variables", "ref{o}/i32", "", "h and o", "let w = func [e, b] () -> ref{h and o}/i32|    var y = b|    var q = y|    y = q|    return y|return w()", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("own-candidate", "ref{o}/i32", "", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32|    var tt: Option<C{origin t}> = .None|    let y: ref{t}/i32 = z|    let ss: Option<ref{t}/ref{h}/i32> = .None|    return y|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("inner-result", "ref{o}/i32", "", "h and o", "let w = func [e, b] () -> ref{h and o}/i32|    var y = b|    let v = func [b] ()|        var q = b|        return q|    y = v()|    return y|return w()", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("own-store", "ref{o}/i32", "var tt: Option<D{origin t}> = .None|let b0: Option<ref{t}/ref{h}/i32> = .None", "t and o", "let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z|let r = w(b)|let q: ref{h and o}/i32 = r|return q", "return f@move()", "UnprovenOriginRelation_Kd: let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z | UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("waiting", "ref{o}/i32", "let tt: (Option<D{origin t}>, Option<Eql{a: t, b: h}>) = (.None, .None)", "t and o", "let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("two-bodies", "ref{o}/i32", "var tt: Option<D{origin t}> = .None", "t and o", "let v = func [e, b] () -> ref{t and o}/i32|    let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z|    let r = w(b)|    return r|return v()", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("tied-slot", "ref{o}/i32", "var tt: Option<D{origin t}> = .None|let b0: Option<ref{t}/ref{h}/i32> = .None", "t and o", "let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z|let r = w(b)|let q: ref{h and o}/i32 = r|return func [q] (s: uniq/ref{h and o}/i32) => s@follow = q", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "UnprovenOriginRelation_Kd: let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z | UnprovenOriginRelation_Kd: return func [q] (s: uniq/ref{h and o}/i32) => s@follow = q | UnprovenOriginRelation_Kd: return x")]
    [InlineData("slot", "ref{o}/i32", "", "h and o", "return func [e] (z: ref{b}/i32, s: uniq/ref{h and o}/i32) => s@follow = z", "let g = f@move()|var x: ref/i32 = o|g(b, x@uniq)|return x", "UnprovenOriginRelation_Kd: return func [e] (z: ref{b}/i32, s: uniq/ref{h and o}/i32) => s@follow = z | UnprovenOriginRelation_Kd: return x")]
    [InlineData("literal-alone", "ref{o}/i32", "var tt: Option<D{origin t}> = .None", "t and o", "let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z|return", "f()|return o", "")]
    [InlineData("deep", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "return func [e] () => func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z", "let g = f@move()|let g2 = g()|return g2(b)", "UnprovenOriginRelation_Kd: return g2(b)")]
    [InlineData("local", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "return func [e] (z: ref{b}/i32) -> ref{h and o}/i32|    var y = z|    return y", "let g = f@move()|return g(b)", "UnprovenOriginRelation_Kd: return g(b)")]
    [InlineData("flows-on", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z|let x: ref{h}/i32 = w(b)|return x", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("two-regions", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None|var kk: Option<C{origin k}> = .None|let e3: Option<ref{k}/ref{o}/i32> = .None", "h and k", "return func [e] (z: ref{b}/i32) -> ref{h and k}/i32 => z", "let g = f@move()|return g(b)", "UnprovenOriginRelation_Kd: return g(b)")]
    [InlineData("in-turn", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None|var kk: Option<C{origin k}> = .None", "k and o", "let e5: Option<ref{h and o}/ref{k}/i32> = .None|let w = func [e, e5] (z: ref{b}/i32) -> ref{h and o}/i32 => z|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("case", "s{o}/T", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "return func [e] (z: s{b}/T) -> s{h and o}/T => z@move", "let g = f@move()|return g(v@move)", "UnprovenOriginRelation_Kd: return g(v@move)")]
    [InlineData("case-call", "s{o}/T", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "let w = func [e] (z: s{b}/T) -> s{h and o}/T => z@move|return func [w] (y: s{b}/T) => w(y@move)", "let g = f@move()|return g(v@move)", "UnprovenOriginRelation_Kd: return g(v@move)")]
    [InlineData("through-let", "ref{o}/i32", "var tt: Option<C{origin t}> = .None", "t", "let w = func [e] (z: ref{b}/i32) -> ref{t}/i32 => z|let uu: Option<C{origin u}> = .None|let q: ref{u}/i32 = w(b)|let r: ref{h and o}/i32 = q|return r", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("own-value-beside", "ref{o}/i32", "var tt: Option<C{origin t}> = .None", "t", "let w = func [e] (z: ref{b}/i32) -> ref{t}/i32 => z|let q: ref{t}/i32 = o|let r: ref{h and o}/i32 = q|return r", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("contravariant", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "return func [e] (z: ref{b}/i32, y: ref{h}/i32) -> ref{h and o}/i32 => z", "let g = f@move()|return g(b, o)", "UnprovenOriginRelation_Kd: return func [e] (z: ref{b}/i32, y: ref{h}/i32) -> ref{h and o}/i32 => z")]
    [InlineData("slot-in-turn", "ref{o}/i32", "let tt: (Option<D{origin t}>, Option<ref{h}/ref{t}/i32>) = (.None, .None)", "t and o", "let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z|let r = w(b)|let q: ref{h}/i32 = r|return func [q] (s: uniq/ref{h}/i32) => s@follow = q", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "UnprovenOriginRelation_Kd: let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z | UnprovenOriginRelation_Kd: return x")]
    [InlineData("slot-at-meet", "ref{o}/i32", "let jj: (Option<D{origin j}>, Option<ref{o}/ref{j}/i32>) = (.None, .None)", "j and o", "let w = func [e] (z: ref{b}/i32) -> ref{j and o}/i32 => z|let q: ref{j and o}/i32 = w(b)|return func [q] (s: uniq/ref{j and o}/i32) => s@follow = q", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "UnprovenOriginRelation_Kd: let w = func [e] (z: ref{b}/i32) -> ref{j and o}/i32 => z | UnprovenOriginRelation_Kd: return func [q] (s: uniq/ref{j and o}/i32) => s@follow = q")]
    [InlineData("before-the-value", "ref{o}/i32", "let t0: Option<C{h}> = .None|let tt: Option<C{origin t}> = t0@move", "t", "let w = func [e] (z: ref{b}/i32) -> ref{t}/i32 => z|let r = w(b)|let r2: ref{h and o}/i32 = r|return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "UnprovenOriginRelation_Kd: return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2 | UnprovenOriginRelation_Kd: return x")]
    [InlineData("before-the-value-returned", "ref{o}/i32", "let t0: Option<C{h}> = .None|let tt: Option<C{origin t}> = t0@move", "t", "let w = func [e] (z: ref{b}/i32) -> ref{t}/i32 => z|let r = w(b)|let r2: ref{h and o}/i32 = r|return func [r2] (s: uniq/ref{h and o}/i32) -> ref{h and o}/i32 => r2", "let g = f@move()|var x: ref/i32 = o|return g(x@uniq)", "UnprovenOriginRelation_Kd: return func [r2] (s: uniq/ref{h and o}/i32) -> ref{h and o}/i32 => r2 | UnprovenOriginRelation_Kd: return g(x@uniq)")]
    [InlineData("before-the-value-in-turn", "ref{o}/i32", "let t0: Option<C{h}> = .None|let tt: Option<C{origin t}> = t0@move|let q0: Option<C{t}> = .None|let qq: Option<C{origin q}> = q0@move", "q", "let w = func [e] (z: ref{b}/i32) -> ref{q}/i32 => z|let r = w(b)|let r2: ref{h and o}/i32 = r|return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "UnprovenOriginRelation_Kd: return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2 | UnprovenOriginRelation_Kd: return x")]
    [InlineData("own-before-the-value", "ref{o}/i32", "let t0: Option<C{h}> = .None|let tt: Option<C{origin t}> = t0@move|var qq: Option<C{origin q}> = .None|let b0: Option<ref{t}/ref{q}/i32> = .None", "q", "let w = func [e] (z: ref{b}/i32) -> ref{q}/i32 => z|let r = w(b)|let r2: ref{t and o}/i32 = r|return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "UnprovenOriginRelation_Kd: return x")]
    [InlineData("own-before-the-value-returned", "ref{o}/i32", "let t0: Option<C{h}> = .None|let tt: Option<C{origin t}> = t0@move|var qq: Option<C{origin q}> = .None|let b0: Option<ref{t}/ref{q}/i32> = .None", "q", "let w = func [e] (z: ref{b}/i32) -> ref{q}/i32 => z|let r = w(b)|let r3: ref{t and o}/i32 = r|let r2: ref{h and o}/i32 = r3|return r2", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("own-before-the-value-in-turn", "ref{o}/i32", "let u0: Option<C{h}> = .None|let uu: Option<C{origin u}> = u0@move|let t0: Option<C{u}> = .None|let tt: Option<C{origin t}> = t0@move|var qq: Option<C{origin q}> = .None|let b0: Option<ref{t}/ref{q}/i32> = .None", "q", "let w = func [e] (z: ref{b}/i32) -> ref{q}/i32 => z|let r = w(b)|let r2: ref{t and o}/i32 = r|return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "UnprovenOriginRelation_Kd: return x")]
    [InlineData("own-at-the-value", "ref{o}/i32", "var qq: Option<C{origin q}> = .None|let b0: Option<ref{h}/ref{q}/i32> = .None", "q", "let w = func [e] (z: ref{b}/i32) -> ref{q}/i32 => z|let r = w(b)|let r2: ref{h and o}/i32 = r|return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "UnprovenOriginRelation_Kd: return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2 | UnprovenOriginRelation_Kd: return x")]
    [InlineData("two-meets", "ref{o}/i32", "", "h", "let w = func [e] (z: ref{b}/i32) -> ref{h}/i32 => z|let r = w(b)|let r2: ref{h and o}/i32 = r|return func [r2] (s: uniq/ref{h and o}/i32, u: uniq/ref{h and p}/i32) => s@follow = r2", "let g = f@move()|var x: ref/i32 = o|var y: ref/i32 = p|g(x@uniq, y@uniq)|return x", "UnprovenOriginRelation_Kd: return func [r2] (s: uniq/ref{h and o}/i32, u: uniq/ref{h and p}/i32) => s@follow = r2 | UnprovenOriginRelation_Kd: return x")]
    [InlineData("two-meets-before-the-value", "ref{o}/i32", "let t0: Option<C{h}> = .None|let tt: Option<C{origin t}> = t0@move", "t", "let w = func [e] (z: ref{b}/i32) -> ref{t}/i32 => z|let r = w(b)|let r2: ref{h and o}/i32 = r|return func [r2] (s: uniq/ref{h and o}/i32, u: uniq/ref{h and p}/i32) => s@follow = r2", "let g = f@move()|var x: ref/i32 = o|var y: ref/i32 = p|g(x@uniq, y@uniq)|return x", "UnprovenOriginRelation_Kd: return func [r2] (s: uniq/ref{h and o}/i32, u: uniq/ref{h and p}/i32) => s@follow = r2 | UnprovenOriginRelation_Kd: return x")]
    [InlineData("stated", "ref{o}/i32", "", "h and o", "let x: ref{h and o}/i32 = o|return x", "return f@move()", "")]
    [InlineData("stated-bound", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "let x: ref{h and o}/i32 = o|return x", "return f@move()", "")]
    [InlineData("stated-capture", "ref{o}/i32", "let e1: Option<ref{h}/ref{o}/i32> = .None", "h and o", "let x: ref{h and o}/i32 = o|return func [e, x] () => x", "let g = f@move()|return g()", "")]
    [InlineData("stated-inner", "ref{o}/i32", "", "h and o", "let w = func [e, o] (z: ref{b}/i32) -> ref{h and o}/i32|    var tt: Option<C{origin t}> = .None|    let x: Option<ref{t}/ref{b}/i32> = .None|    let y: ref{t}/i32 = o|    return y|return w(b)", "return f@move()", "")]
    [InlineData("beside-slot-kept", "ref{o}/i32", "", "h and o", "let w = func [e, o] (z: ref{b}/i32) -> ref{h and o}/i32|    var tt: Option<C{origin t}> = .None|    var y: ref{t}/i32 = o|    let u0: Option<D{b}> = .None|    let u1: Option<D{t}> = .None|    let uu: (Option<D{origin u}>, Option<D{u}>) = (u0@move, u1@move)|    let c1 = func [z, uu@move] () -> ref{u}/i32 => z|    _ = c1()|    return y|return w(b)", "return f@move()", "")]
    [InlineData("beside-slot-stored", "ref{o}/i32", "", "h and o", "let w = func [e, o] (z: ref{b}/i32) -> ref{h and o}/i32|    var tt: Option<C{origin t}> = .None|    var y: ref{t}/i32 = o|    let u0: Option<D{b}> = .None|    let u1: Option<D{t}> = .None|    let uu: (Option<D{origin u}>, Option<D{u}>) = (u0@move, u1@move)|    let c1 = func [uu@move] (x: ref{b}/i32) -> ref{u}/i32 => x|    y = c1(z)|    return y|return w(b)", "return f@move()", "UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("stated-literal", "ref{o}/i32", "", "h and o", "return func [e] (z: ref{o}/i32) -> ref{h and o}/i32 => z", "let g = f@move()|return g(o)", "")]
    [InlineData("own-regions-slot", "ref{o}/i32", "var jj: Option<D{origin j}> = .None|var tt: Option<D{origin t}> = jj@move", "h and o", "return func [] (s: uniq/ref{t}/i32) => ()", "let g = f@move()|var x: ref/i32 = o|g(x@uniq)|return x", "")]
    [InlineData("stated-none", "ref{o}/i32", "", "h and o", "let x: Option<ref{h and o}/i32> = .None|return x", "return un(f@move(), o)", "")]
    public void WhatANestedBodySuppliesIsASourceOfTheRegionsItNames(string form, string result, string bound, string name, string lines, string use, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program(string.Empty), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    b outlives o\n"), string.Empty);

        string Program(string premise)
        {
            var before = bound.Length == 0 ? string.Empty : $"        {bound.Replace("|", "\n        ")}\n";
            return $"{SupplyTypes}{LocalOriginClauseTest.EqlType}func k<s/T>(b: ref/i32, o: ref/i32, p: ref/i32, v: s{{b}}/T) -> {result}\n    s is owner or ref\n{premise}    let f = func [o, b] ()\n        var hh: Option<C{{origin h}}> = .None\n" +
                $"{before}        var cc: Option<C{{origin c}}> = .None\n        let e0: Option<ref{{b}}/ref{{c}}/i32> = .None\n        let e: Option<ref{{{name}}}/ref{{c}}/i32> = .None\n" +
                $"        {lines.Replace("|", "\n        ")}\n    {use.Replace("|", "\n    ")}\npublic func main() => ()\n";
        }
    }

    // SPEC 15.8.2, 8.15.2 (PLAN G3429): the same supply where the value has b in the borrow case of `s` alone. The slot's value hands it on in that case, so f publishes b there, not the call's own Origin,
    // which b was asked to outlive in f with and without the clause.
    [Fact]
    public void ASupplyBeforeTheValueIsHandedOnInEachCase()
    {
        const string Made = "return func [r2@move] (s: uniq/ref{h and o}/i32) -> s{h and o}/T => r2@move";
        CompilationTestHelper.AssertRecordsAtLines("by-case-i", Program(string.Empty), $"UnprovenOriginRelation_Kd: {Made} | UnprovenOriginRelation_Kd: return g@move(x@uniq)");
        CompilationTestHelper.AssertRecordsAtLines("by-case-v", Program("    b outlives o\n"), string.Empty);

        static string Program(string premise)
            => $"{SupplyTypes}func k<s/T>(b: ref/i32, o: ref/i32, v: s{{b}}/T) -> s{{o}}/T\n    s is owner or ref\n{premise}    let f = func [o, b, v@move] ()\n        var hh: Option<C{{origin h}}> = .None\n" +
                "        let t0: Option<C{h}> = .None\n        let tt: Option<C{origin t}> = t0@move\n        var cc: Option<C{origin c}> = .None\n        let e0: Option<ref{b}/ref{c}/i32> = .None\n" +
                "        let e: Option<ref{t}/ref{c}/i32> = .None\n        let w = func [e] (z: s{b}/T) -> s{t}/T => z@move\n        let r = w(v@move)\n" +
                $"        let r2: s{{h and o}}/T = r@move\n        {Made}\n    let g = f@move()\n    var x: ref/i32 = o\n    return g@move(x@uniq)\npublic func main() => ()\n";
    }

    // SPEC 15.6.4, 15.8.2 (PLAN G3130): what a call's result may hold is read from the callee's contract, which reads a returned Closure by the environment of its
    // definition: t at `{h}`, a region of the callee's body. No bound of h says what w supplies there (15.6.5), so the contract held nothing of r, and safe code
    // read a freed value through x (O0 and O2). In each form the borrow of n, live in keep, conflicts with n's end; held in n's block alone, it does not.
    [Theory]
    [InlineData("itself", "return t", "g")]
    [InlineData("captured", "return func [t] () -> ref{h}/i32 => t", "g()")]
    [InlineData("captured-inferred", "return func [t] () => t", "g()")]
    [InlineData("captured-twice", "return func [t] ()|    return func [t] () -> ref{h}/i32 => t", "g()()")]
    [InlineData("captured-in-a-tuple", "return (func [t] () -> ref{h}/i32 => t, 1)", "g.0()")]
    [InlineData("captured-in-a-struct", "let d = D.init(t)|return func [d@move] () -> ref{h}/i32 => d.v", "g()")]
    [InlineData("supplier-captured", "return func [w, r] () -> ref{h}/i32 => w(r)", "g()")]
    public void WhatANestedBodySuppliesIsHeldByTheResult(string form, string lines, string value)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program("keep = "), "ComparisonLoanConflict_Kd: let n = 7");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("_ = "), string.Empty);

        string Program(string use)
            => $"{SupplyTypes}func use() -> i32\n    let ok = 1\n    var keep: ref/i32 = ok@ref\n    if true\n        let n = 7\n        let b: D{{origin q}} = D.init(n@ref)\n        let r: ref{{q}}/i32 = b.v\n        let f = func [r] ()\n" +
                "            var hh: Option<C{origin h}> = .None\n            var cc: Option<C{origin c}> = .None\n            let e0: Option<ref{q}/ref{c}/i32> = .None\n            let e: Option<ref{h}/ref{c}/i32> = .None\n" +
                $"            let w = func [e] (z: ref{{q}}/i32) -> ref{{h}}/i32 => z\n            let t = w(r)\n            {lines.Replace("|", "\n            ")}\n        let g = f@move()\n        {use}{value}\n    return keep@follow\npublic func main() => ()\n";
    }

    // SPEC 15.8.2 ("a callable by its contract"), 15.6.4: what a nested body calls may store z in y at t, a region of that body, by a clause of its own or by what
    // it assumes of an input's Type, so b is a source of t, unlike where a Type only states the relation (the row stated-inner;
    // BindingObligation.Stated), also where the argument's own Type proves the premise, so that the call forms no row of it (proven;
    // RecordContractSupply; PLAN G3093), and where a callee may call what the body hands it: a comparison proves what it relates (handed; AddHandedBy,
    // FormComparisonRows), also by the condition of a conformance or a Type, or by what the evidence for such a condition rests on (type-clause, contract-clause, and
    // written-argument, where no declaration states it; PLAN G3151), and a Function value that another body converted has none (handed-on; SupplyHanded), "whether or not
    // anything calls it" (handed-uncalled; the owner's O-1132 (A)). An argument's form decides nothing: a literal that holds the place supplies as a local does (literal-*); nor does a second place
    // of the same Origin, whose equality the regions take (two-places; PLAN G3122). A callable that `=` gives to a place is handed on too (stored-*; PLAN G3445): the Type of what holds it
    // need not name it, and a destructor is no input. A struct or enum is a place where a slot of it with such an argument is not covariant (holder-*; PLAN G3106). Taken as only stated, or not at all, b came out
    // as `{o}` alone, and safe code read a freed value (O0 and O2; PLAN G3045, G3093).
    [Theory]
    [InlineData("clause", "hand(z, y@uniq)")]
    [InlineData("method", "M.init(o).put(z, y@uniq)")]
    [InlineData("function-value", "h(z, y@uniq)")]
    [InlineData("assumed", "take(z, y@uniq, .None)")]
    [InlineData("proven", "take(z, y@uniq, g)")]
    [InlineData("proven-by-a-written-type", "take(z, y@uniq, Option<ref{t}/ref{b}/i32>.None)")]
    [InlineData("proven-function-value", "h3(z, y@uniq, g)")]
    [InlineData("proven-callback", "via(take, z, y@uniq, g)")]
    [InlineData("proven-method", "M.init(o).hold(z, y@uniq, g)")]
    [InlineData("handed", "app(h3@ref, z, y@uniq, g)")]
    [InlineData("handed-by-value", "apv(take, z, y@uniq, g)")]
    [InlineData("handed-clause", "app0(h@ref, z, y@uniq)")]
    [InlineData("handed-function-type", "let h4: (ref{b}/i32, uniq/ref{t}/i32, Option<ref{t}/ref{b}/i32>) -> () = take\n            app(h4@ref, z, y@uniq, g)")]
    [InlineData("handed-to-a-conformance", "let h5 = Hg.init(take, z@ref, y@ref, g@ref)\n            run(h5@ref, z, y@uniq, g)")]
    [InlineData("handed-to-a-nested-conformance", "let h5 = Hn.init(Hg.init(take, z@ref, y@ref, g@ref), z@ref, y@ref, g@ref)\n            run(h5@ref, z, y@uniq, g)")]
    [InlineData("type-clause", "let h5 = Hu.init(Hg.init(take, z@ref, y@ref, g@ref), z@ref, y@ref, g@ref)\n            run(h5@ref, z, y@uniq, g)")]
    [InlineData("contract-clause", "let h4 = Hg.init(take, z@ref, y@ref, g@ref)\n            let h5 = Hw.init(Hv.init(Hg.init(take, z@ref, y@ref, g@ref), z@ref, y@ref, g@ref), h4@ref, z@ref, y@ref, g@ref)\n            run(h5@ref, z, y@uniq, g)")]
    [InlineData("written-argument", "let h5 = Hq.init(Hk.init(z@ref, y@ref, g@ref), z@ref, y@ref, g@ref)\n            run(h5@ref, z, y@uniq, g)")]
    [InlineData("handed-struct", "let h5 = keep\n            _ = has(h5@ref, z, g@ref, Ho.init(y@uniq))")]
    [InlineData("handed-pointer", "let h5 = kept\n            let e5 = Ce.init(y@raw)\n            _ = has(h5@ref, z, g@ref, e5@ref)")]
    [InlineData("handed-result", "let h5 = give\n            y = app1(h5@ref, z, g@ref, y)")]
    [InlineData("handed-option", "let h5 = stow\n            var m: Option<ref{t}/i32> = .None\n            _ = has(h5@ref, z, g@ref, m@uniq)\n            y = un(m, y)")]
    [InlineData("handed-closure", "let e5 = Ce.init(y@raw)\n            var c = func [e5@move] (x: ref{t}/i32) => e5.set(x)\n            _ = has(func (x, w, s) => true, z, g@ref, c@uniq)")]
    [InlineData("handed-on", "let h5 = made(z, y)\n            app(h5@ref, z, y@uniq, g)")]
    [InlineData("handed-uncalled", "_ = len(made(z, y)@ref)")]
    [InlineData("two-places", "var uu: Option<C{origin u}> = .None\n            var y2: ref{u}/i32 = o\n            both(z, y@uniq, y2@uniq, g)")]
    [InlineData("literal-tuple", "pair(z, g, (y@uniq, 1))")]
    [InlineData("literal-tuple-function-value", "let h5: (ref{b}/i32, Option<ref{t}/ref{b}/i32>, (uniq/ref{t}/i32, i32)) -> () = pair\n            h5(z, g, (y@uniq, 1))")]
    [InlineData("literal-array-function-value", "let h5: (ref{b}/i32, Option<ref{t}/ref{b}/i32>, [1 of uniq/ref{t}/i32]) -> () = each\n            h5(z, g, [y@uniq])")]
    [InlineData("stored-in-a-field", "var bx: Bx<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = Bx.init(g@ref)\n            bx.f = giving(z, y)\n            bx.call(z, y@uniq, g)")]
    [InlineData("stored-in-a-local", "var bx: Bx<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = Bx.init(g@ref)\n            let h5: Option<(ref{b}/i32, uniq/ref{t}/i32, Option<ref{t}/ref{b}/i32>) -> ()>\n            h5 = giving(z, y)\n            bx.f = h5@move\n            bx.call(z, y@uniq, g)")]
    [InlineData("stored-in-an-element", "var ar: [1 of Bx<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>>] = [Bx.init(g@ref)]\n            ar[0].f = giving(z, y)\n            ar[0].call(z, y@uniq, g)")]
    [InlineData("stored-uncalled", "var bx: Bx<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = Bx.init(g@ref)\n            bx.f = giving(z, y)")]
    [InlineData("stored-through-a-pointer", "var bx: Bp<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = Bp.init(g@ref)\n            bx.at()@follow = giving(z, y)\n            bx.call(z, y@uniq, g)")]
    [InlineData("stored-for-a-destructor", "if true\n                var bx: Bd<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = Bd.init(z, y@uniq, g)\n                bx.f = giving(z, o)")]
    [InlineData("holder-of-a-pointer", "let h5 = Kc.init(Ce.init(y@raw))\n            _ = has(func (x, w, s) => true, z, g@ref, h5@ref)")]
    [InlineData("holder-by-a-payload", "let h5: Ke<ref{t}/i32> = .One(1, y@uniq)\n            _ = has(func (x, w, s) => true, z, g@ref, h5@move)")]
    [InlineData("holder-by-a-base", "let h5 = Kd.init(Ce.init(y@raw))\n            _ = has(func (x, w, s) => true, z, g@ref, h5@ref)")]
    [InlineData("holder-by-an-argument", "let h5: Result<Result<Ce<ref{t}/i32>, i32>, i32> = .Ok(.Ok(Ce.init(y@raw)))\n            _ = has(func (x, w, s) => true, z, g@ref, h5@ref)")]
    [InlineData("holder-that-shows-no-argument", "let h5 = Kn.init(y)\n            _ = has(func (x, w, s) => true, z, g@ref, h5@ref)")]
    [InlineData("holder-that-shows-no-origin", "let h5 = Kf.init(y)\n            _ = has(func (x, w, s) => true, z, g@ref, h5@ref)")]
    [InlineData("holder-by-a-projection", "let h5: Kp<Kh<ref{t}/i32>> = Kp.init(y)\n            _ = has(func (x, w, s) => true, z, g@ref, h5@ref)")]
    [InlineData("holder-of-a-loan", "let h5 = Kw.init(y@uniq)\n            _ = has(func (x, w, s) => true, z, g@ref, h5@ref)")]
    public void WhatACalleeMayStoreByItsContractIsSupplied(string form, string call)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", CalleeProgram(string.Empty, call), "UnprovenOriginRelation_Kd: return f@move()");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", CalleeProgram("    b outlives o\n", call), string.Empty);
    }

    // The same where the input that relates the two is a pair's layer over an abstract P, `s{t}/P` (SPEC 8.1.2, 15.6.1; PLAN G2134): the callable may store v, P's Origins, in y,
    // so P's Origins are a source of t, as by its twin `ref{t}/P`: where a Closure is handed to a callee that may call it (handed; Binding.Owe), and where a made Function
    // value is (handed-uncalled; SupplyHanded). Fail-before: both `s/P` rows were accepted without the clause.
    [Theory]
    [InlineData("handed", "let h = func [] (x: ref/P, a: uniq/ref{t}/i32, w: Option<LAYER{t}/P>) -> () => $abort(\"no\")\n            let y2 = y@uniq\n            _ = hold(h@ref, v@ref, y2@ref, g@ref)")]
    [InlineData("handed-uncalled", "_ = len(made<BINDERS>(.None, y)@ref)")]
    public void WhatACalleeMayStoreByAPairLayerIsSupplied(string form, string call)
    {
        foreach (var (layer, binders, clause) in new[] { ("s", "s/P", "    s is ref\n"), ("ref", "P", string.Empty) })
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}-{layer}/P-i", Program(string.Empty), "UnprovenOriginRelation_Kd: return f@move()");
            CompilationTestHelper.AssertRecordsAtLines($"{form}-{layer}/P-v", Program("    b outlives o\n"), string.Empty);

            string Program(string premise)
                => (SupplyTypes + "func hold<F, A, B, W>(f: ref/F, x: ref/A, s: ref/B, w: ref/W) -> i32\n    F is Callable<(A, B, W) -> ()>\n    return 0\nfunc len<F>(f: ref/F) -> i32 => 0\n" +
                "func made<BINDERS>(a: Option<LAYER{origin p}/P>, c: ref{origin q}/i32) -> ((ref/P, uniq/ref{q}/i32, Option<LAYER{q}/P>) -> ())\nCLAUSE    $abort(\"no\")\n" +
                "func k<BINDERS>(v: ref{b}/P, b: ref/i32, o: ref/i32) -> ref{o}/i32\nCLAUSE" + premise + "    let f = func [o, b, v] ()\n        var hh: Option<C{origin h}> = .None\n" +
                "        var cc: Option<C{origin c}> = .None\n        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e: Option<ref{h and o}/ref{c}/i32> = .None\n" +
                "        let w = func [e, o, v] (z: ref{b}/i32) -> ref{h and o}/i32\n            var tt: Option<C{origin t}> = .None\n            var y: ref{t}/i32 = o\n" +
                "            let g: Option<LAYER{t}/P> = .None\n            " + call + "\n            return y\n        return w(b)\n    return f@move()\npublic func main() => ()\n")
                    .Replace("LAYER", layer, StringComparison.Ordinal).Replace("BINDERS", binders, StringComparison.Ordinal).Replace("CLAUSE", clause, StringComparison.Ordinal);
        }
    }

    // stored-in-a-field (PLAN G3445) and handed-to-a-type (PLAN G3229) with a living main: z is stored through the holder and read after k. Their twins without the clause, refused, read the ended
    // local (0 for 41, O0 and O2).
    [Theory]
    [InlineData("HeldCallable", "var bx: Bx<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = Bx.init(g@ref)\n            bx.f = giving(z, y)\n            bx.call(z, y@uniq, g)")]
    [InlineData("HeldCallableByClause", "let h5 = Ht.init(take, z@ref, y@ref, g@ref)\n            run(h5@ref, z, y@uniq, g)")]
    public void ACallableHeldByAFieldStoresWhatItsHolderIsGiven(string name, string call)
        => ScalarEmissionTest.EmitFixture(name, CalleeProgram("    b outlives o\n", call).Replace("public func main() => ()\n", "public func main()\n    let two = 2\n    let x = 41\n    Console.writeLine(\"\\(k(x@ref, two@ref)@follow)\")\n", StringComparison.Ordinal), "41\n");

    // The same by the clause of the Type, or of a Container that encloses it, also where no other path of the program names a Callable (Binding.publishesConditions). run's own clause is about
    // the holder's Origins and y's: relations of the body that only check, which hand on what the Type's clause supplies (PLAN G3229; TypeIdentityTest.WhatAHolderIsGivenGoesOnToWhatTheBodyPublishes).
    [Theory]
    [InlineData("handed-to-a-type", "", "let h5 = Ht.init(take, z@ref, y@ref, g@ref)")]
    [InlineData("container-clause", ContainerTypes, "let h5 = Ou.init(take, z@ref, y@ref, g@ref).mk()")]
    public void WhatATypesClauseMayCallIsSupplied(string form, string types, string local)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program(string.Empty), "UnprovenOriginRelation_Kd: return f@move()");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    b outlives o\n"), string.Empty);

        string Program(string premise)
        {
            var program = CalleeProgram(premise, local + "\n            run(h5@ref, z, y@uniq, g)");
            return types.Length == 0 ? program : program[..program.IndexOf("struct Hg<", StringComparison.Ordinal)] + types + program[program.IndexOf("func run<", StringComparison.Ordinal)..];
        }
    }

    // SPEC 15.6.4 ("the relations of the declarations around the callee, and those that prove its Constraints"), 15.8.2 (PLAN G3920; Binding.SupplyConditions): what a callee may store by a
    // clause that no input shows: of the Type that declares it, its Container's too (declaring-type, container), or inside the Type that the subject of a Constraint is bound to, by a clause or by
    // a Field, where the Constraint is its own, its Type's, a Container's, its block's, or one that the evidence for it rests on; also of a Function Item, which whoever is given it may call.
    // condition-*: no Type states the clause; the conformance that proves the Constraint of the declaring Type or of its Container publishes it. An associated Type's clause is always given by the
    // Type that has it too, stated (associated-type) or as that condition (constraint-of-the-type), so no row rests on it alone.
    // w is called in f, or f returns it. Fail-before: each was accepted without the clause, and safe code read the ended local (0 for 41, O0 and O2).
    [Theory]
    [InlineData("declaring-type", "Two{p: b, q: h and o}.gs(z, y@uniq)")]
    [InlineData("container", "Two{p: b, q: h and o}.In.go(z, y@uniq)")]
    [InlineData("constraint", "runs<Two{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>(z, y@uniq)")]
    [InlineData("constraint-by-a-field", "runs<Lay{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>(z, y@uniq)")]
    [InlineData("associated-type", "item<Hc{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>(z, y@uniq)")]
    [InlineData("constraint-of-the-type", "Ow<Hv{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>.go(z, y@uniq)")]
    [InlineData("constraint-of-a-container", "Ow<Hv{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>.In.go(z, y@uniq)")]
    [InlineData("constraint-of-a-block", "Wo<Two{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>.gs(z, y@uniq)")]
    [InlineData("condition-of-a-conformance", "runs<Wo<Two{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>, ref{b}/i32, ref{h and o}/i32>(z, y@uniq)")]
    [InlineData("condition-of-the-type", "Hs<Ss{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>.go(z, y@uniq)")]
    [InlineData("condition-of-a-container", "Hs<Ss{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>.In.go(z, y@uniq)")]
    [InlineData("condition-of-an-item", "let g = Hs<Ss{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>.go\n            g(z, y@uniq)")]
    [InlineData("item-converted", "let g: (ref{b}/i32, uniq/ref{h and o}/i32) -> () = runs<Two{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>\n            g(z, y@uniq)")]
    [InlineData("item-handed-on", "let g = runs<Two{p: b, q: h and o}, ref{b}/i32, ref{h and o}/i32>\n            app(g@ref, z, y@uniq)")]
    public void WhatACalleeAssumesBesideItsInputsIsSupplied(string form, string call)
    {
        foreach (var (returned, end) in new[] { (false, "f@move()"), (true, "w(b)") })
        {
            CompilationTestHelper.AssertRecordsAtLines($"{form}-{returned}-i", ConditionProgram(string.Empty, call, returned), $"UnprovenOriginRelation_Kd: return {end}");
            CompilationTestHelper.AssertRecordsAtLines($"{form}-{returned}-v", ConditionProgram("    b outlives o\n", call, returned), string.Empty);
        }
    }

    // declaring-type with a living main: Two's clause lets gs store z, which is read after k. Its twin without the clause is refused above.
    [Fact]
    public void AMemberStoresByItsTypesClause()
        => ScalarEmissionTest.EmitFixture(
            "StoredByATypesClause",
            ConditionProgram("    b outlives o\n", "Two{p: b, q: h and o}.gs(z, y@uniq)", returned: false).Replace("public func main() => ()\n", "public func main()\n    let two = 2\n    let x = 41\n    Console.writeLine(\"\\(k(x@ref, two@ref)@follow)\")\n", StringComparison.Ordinal),
            "41\n");

    // SPEC 11.3, 15.6.4: the call of a Property reads the Constraints of its Type in the scope of its use, as each other call does: here one that names an associated Type.
    [Fact]
    public void APropertysCallReadsItsTypesConstraintsAtItsUse()
    {
        const string Program =
            "contract Sized\n    func size(self: ref/Self) -> i32\n" +
            "contract Keeper\n    associate Kept\n    func kept(self: ref/Self) -> ref{self}/Self.Kept\n" +
            "struct Tag {origin a}\n    Self is Sized\n    public let at: ref{a}/i32\n    public init(at: ref{a}/i32) => self.at = at\n    public func size(self: ref/Self) -> i32 => self.at@follow\n" +
            "struct Box {origin a}\n    Self is Keeper\n    associate Kept is Tag{a}\n    public let tag: Tag{a}\n    public init(tag: Tag{a}) => self.tag = tag@move\n    public func kept(self: ref/Self) -> ref{self}/Tag{a} => self.tag@ref\n" +
            "struct Shelf<T>\n    T is Keeper\n    T.Kept is Sized\n    public var item: T\n    public init(item: T) => self.item = item@move\n    public computed first: ref/T\n        get() => self.item@ref\n    public computed size: i32\n        get() => self.item.kept().size()\n        set(value: i32) => ()\n" +
            "public func main()\n    let n = 5\n    var s = Shelf.init(Box.init(Tag.init(n@ref)))\n    s.size = 3\n    Console.writeLine(\"\\(s.first.kept().size()) \\(s.size)\")\n";
        CompilationTestHelper.AssertRecordsAtLines("property", Program, string.Empty);
    }

    // SPEC 15.8.2 ("may supply"), 15.6.4: a contract that names no place to store in and gives no Borrow back supplies nothing, though it relates b and t, whether it is called,
    // converted or handed on (Binding.MayStore), and whether its argument is a literal or a local (called-*). handed-struct, handed-pointer, handed-result and literal-* above are the
    // twins of a contract that does; handed-option that of handed-number, whose slot no Borrow fits (PLAN G3106). A literal's layer has the meet of
    // the Origins that its call signature stores, and one of them is no supply at the others there (Binding.RecordSupply). A Closure's signature names b and t as they
    // are (15.6.5), so its call needs the same question (nested-header). An assignment asks it too (stored-number), and a holder into which no callable is put supplies nothing (stored-none; PLAN G3445),
    // also where the call opens a slot at a contravariant position that no argument names: its lower bound decides, not the layer above it (stored-one; Binding.PlaceBelow).
    // A struct or enum is no place by itself: its slots are covariant here (view, union, record and stored-view; their twins are holder-* above; PLAN G3106).
    [Theory]
    [InlineData("handed", "let h5 = none\n            _ = test(h5@ref, g@ref)")]
    [InlineData("converted", "let h5: (ref/Option<ref{t}/ref{b}/i32>) -> bool = none\n            _ = h5(g@ref)\n            _ = test(h5@ref, g@ref)")]
    [InlineData("literal", "_ = test(func (x) => true, g@ref)")]
    [InlineData("literal-capture", "let n = 3\n            _ = test(func [n] (x) => n == 3, g@ref)")]
    [InlineData("literal-alone", "_ = len(func (x: ref/Option<ref{t}/ref{b}/i32>) -> bool => true)")]
    [InlineData("parts", "let h5 = [(g, 1), (g, 2)]\n            _ = test(func (x) => true, h5@ref)")]
    [InlineData("called-tuple", "let h5: ((Option<ref{t}/ref{b}/i32>, i32)) -> bool = none2\n            _ = h5((g, 1))")]
    [InlineData("called-array", "let h5: ([2 of Option<ref{t}/ref{b}/i32>]) -> bool = none3\n            _ = h5([g, g])")]
    [InlineData("nested-header", "let inner = func [] (w: Option<ref{t}/ref{b}/i32>) -> bool => true\n            _ = inner(g)")]
    [InlineData("handed-number", "let h5 = count\n            var n = 0\n            _ = has(h5@ref, z, g@ref, n@uniq)")]
    [InlineData("converted-number", "let h5: (ref{b}/i32, ref/Option<ref{t}/ref{b}/i32>, uniq/i32) -> bool = count\n            var n = 0\n            _ = h5(z, g@ref, n@uniq)")]
    [InlineData("literal-array", "var n: Array<i32> = [1]\n            _ = has(func (x, w, s) => true, z, g@ref, n@uniq)")]
    [InlineData("stored-number", "let h5: (ref{b}/i32, ref/Option<ref{t}/ref{b}/i32>, uniq/i32) -> bool\n            h5 = counts(z, y)\n            var n = 0\n            _ = h5(z, g@ref, n@uniq)")]
    [InlineData("stored-none", "var bx: Bx<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = Bx.init(g@ref)\n            bx.call(z, y@uniq, g)")]
    [InlineData("stored-one", "var bx: Bx<ref{b}/i32, ref{t}/i32, Option<ref{t}/ref{b}/i32>> = Bx.init(g@ref)\n            bx.one(z)")]
    [InlineData("view", "let h5: Option<Vw<ref{b}/i32>{t}> = .None\n            _ = test(func (x) => true, h5@ref)")]
    [InlineData("union", "let h5: Result<Option<ref{t}/ref{b}/i32>, i32> = .Ok(g)\n            _ = test(func (x) => true, h5@ref)")]
    [InlineData("record", "let h5 = Kr.init(g)\n            _ = test(func (x) => true, h5@ref)")]
    [InlineData("stored-view", "let h5: (Option<Vw<ref{b}/i32>{t}>) -> bool\n            h5 = sees(z, y)")]
    public void AContractThatStoresNothingSuppliesNothing(string form, string call)
        => CompilationTestHelper.AssertRecordsAtLines(form, CalleeProgram(string.Empty, call), string.Empty);

    // SPEC 23.1.2 (PLAN G3093): the call fails to make p one Origin, b and o, so what the callee may store by a premise over p rests on that failure: the result has no record of its own.
    [Fact]
    public void AFailedEqualityOfACallSuppliesNothing()
        => CompilationTestHelper.AssertRecordsAtLines(
            "equality", CalleeProgram(string.Empty, "var a1: ref{b}/i32 = z\n            var a2: ref{o}/i32 = o\n            two(a1@uniq, a2@uniq, y@uniq, .None)"), "UnprovenOriginRelation_Kd: two(a1@uniq, a2@uniq, y@uniq, .None)");

    // SPEC 15.8.2, 8.15.2, 23.1.1 (PLAN G3045): a nested body supplies b at m, a `let` slot that is, where s is a borrow, h, met with o where a t{i} is one
    // too, and has no value where s and every t{i} are none: read in each case (RecordSupply), so f's result requires `b outlives o` where s is a borrow and
    // every t{i} is none as well, which `part`, stated where t0 is a borrow, leaves out. Where s and a t{i} are borrows m is o, as h gives nothing (15.3.6), so
    // c has the lower bounds b and o, in no order, and no candidate: w's own `b outlives m` fails there too, a failure of its own (23.1.2), which `part` mends
    // where t0 is the one other binder. A definition beyond the case bound has its one record.
    // `stated`: `U{i} outlives o` at the return, one for each t{i}, which SPEC does not give: `Option<t{i}{m}/U{i}>` only states U{i} outlives m, and the result takes that bound as a
    // source (PLAN G2769, which takes these records back). With the premise the program is VALID (blind .80, .75) and has these records alone: the owner's O-1210 (A).
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(15)]
    public void WhatIsSuppliedAtASlotWithAValueInSomeCasesIsReadInEach(int others)
    {
        string[] limit = ["OwnershipCaseLimit_Kd"], result = ["UnprovenOriginRelation_Kd"], both = [.. result, .. result], stated = [.. Enumerable.Repeat(result[0], others)];
        Assert.Equal(others > 5 ? limit : [.. both, .. stated], Records(string.Empty, string.Empty));
        Assert.Equal(others > 5 ? limit : [.. others > 1 ? both : result, .. stated], Records(", part: Option<t0{o}/s{b}/i32>", string.Empty));
        Assert.Equal(others > 5 ? limit : stated, Records(string.Empty, "    b outlives o\n"));

        string Each(Func<int, string> text) => string.Concat(Enumerable.Range(0, others).Select(text));
        IEnumerable<string> Records(string part, string premise)
            => ContextualCaptureTest.PublishedRecords($"{SupplyTypes}func k<s/T{Each(static i => $", t{i}/U{i}")}>(b: ref/i32, o: ref/i32, v: s{{b}}/T{Each(static i => $", q{i}: Option<t{i}{{o}}/U{i}>")}{part}) -> s{{o}}/T\n" +
                $"    s is owner or ref\n{Each(static i => $"    t{i} is owner or ref\n")}{premise}    let f = func [v@move, o{Each(static i => $", q{i}@move")}] ()\n" +
                "        var hh: Option<D{origin h}> = .None\n        var cc: Option<C{origin c}> = .None\n        let e0: Option<s{b}/ref{c}/i32> = .None\n        let vs: Option<s{h}/i32> = .None\n" +
                $"        let t0: (Option<D{{origin m}}>, Option<s{{m}}/i32>{Each(static i => $", Option<t{i}{{m}}/U{i}>")}) = (.None, vs@move{Each(static i => $", q{i}@move")})\n" +
                "        let e: Option<s{m}/ref{c}/i32> = .None\n        let w = func [e@move] (z: s{b}/T) -> s{m}/T => z@move\n" +
                "        return w(v@move)\n    return f@move()\npublic func main() => ()\n").Select(static x => x.Code.ToString());
    }

    // SPEC 15.8.2: a published Origin "is no end of a chain of a region that the result names", so what a nested body supplies there bounds no region of
    // f (Binding.RecordLocalRegionBound): each body is judged the same where f publishes its value and where f returns an i32. As a bound, a
    // published Origin would prove such a relation from what was published for it.
    [Theory]
    [InlineData("circle", "var tt: Option<C{origin t}> = .None|let b0: Option<ref{h}/ref{t}/i32> = .None|let b1: Option<ref{t}/ref{h}/i32> = .None", "t and o", "let v = func [e, b, o] () -> ref{t}/i32|    let w = func [e] (z: ref{b}/i32) -> ref{t and o}/i32 => z|    let r = w(b)|    return r", "v()", "UnprovenOriginRelation_Kd: return r")]
    [InlineData("circle-own", "var tt: Option<C{origin t}> = .None|let b0: Option<ref{h}/ref{t}/i32> = .None|let b1: Option<ref{t}/ref{h}/i32> = .None", "t and o", "let v = func [o] () -> ref{t}/i32 => o", "v()", "UnprovenOriginRelation_Kd: let v = func [o] () -> ref{t}/i32 => o")]
    [InlineData("let-between", "var tt: Option<C{origin t}> = .None", "t", "let w = func [e] (z: ref{b}/i32) -> ref{t}/i32 => z|let uu: Option<C{origin u}> = .None|let q: ref{u}/i32 = w(b)|let r: ref{h and o}/i32 = q", "r", "")]
    [InlineData("stated-lower", "var tt: Option<C{origin t}> = .None|let b0: Option<ref{h and o}/ref{t}/i32> = .None", "t", "let w = func [e] (z: ref{b}/i32) -> ref{t}/i32 => z|let r: ref{h and o}/i32 = w(b)", "r", "")]
    public void WhatABodyPublishesFromASupplyIsNoBoundInside(string form, string bound, string name, string lines, string value, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-published", Program(string.Empty, $"return {value}", "return f@move()"), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-kept", Program(" -> i32", $"let n = {value}|return 0", "let n = f@move()|return o"), records);

        string Program(string result, string end, string use)
            => $"{SupplyTypes}func k(b: ref/i32, o: ref/i32) -> ref{{o}}/i32\n    b outlives o\n    let f = func [o, b] (){result}\n        var hh: Option<C{{origin h}}> = .None\n" +
                $"        {bound.Replace("|", "\n        ")}\n        var cc: Option<C{{origin c}}> = .None\n        let e0: Option<ref{{b}}/ref{{c}}/i32> = .None\n        let e: Option<ref{{{name}}}/ref{{c}}/i32> = .None\n" +
                $"        {lines.Replace("|", "\n        ")}\n        {end.Replace("|", "\n        ")}\n    {use.Replace("|", "\n    ")}\npublic func main() => ()\n";
    }

    // SPEC 15.8.2 ("where one of these positions is contravariant, the rules above for a contravariant position decide that Origin"): j stands at the input
    // y and in the covariant result, and what w and the returned literal supply there leads to no input. So y takes o where o leads to j, and where
    // nothing does, j is an Origin of its own, which o is not proven to outlive; the region alone and the meet agree.
    [Theory]
    [InlineData("alone", "j", "", "UnprovenOriginRelation_Kd: return g(o)")]
    [InlineData("meet", "j and b", "", "UnprovenOriginRelation_Kd: return g(o)")]
    [InlineData("alone-led", "j", "let e1: Option<ref{j}/ref{o}/i32> = .None", "")]
    [InlineData("meet-led", "j and b", "let e1: Option<ref{j}/ref{o}/i32> = .None", "")]
    public void WhatANestedBodySuppliesLeadsToNoInput(string form, string input, string leads, string records)
    {
        var source = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32, c0: bool) -> ref{{o}}/i32\n    b outlives o\n    let f = func [o, b, c0] ()\n        var jj: Option<D{{origin j}}> = .None\n        var cc: Option<C{{origin c}}> = .None\n" +
            $"        let e0: Option<ref{{b}}/ref{{c}}/i32> = .None\n        {(leads.Length == 0 ? "let e1 = 0" : leads)}\n        let e: Option<ref{{j and o}}/ref{{c}}/i32> = .None\n" +
            "        let w = func [e] (z: ref{b}/i32) -> ref{j and o}/i32 => z\n        let r = w(b)\n" +
            $"        return func [r, c0] (y: ref{{{input}}}/i32) -> ref{{j and o}}/i32 => if c0 => r else => y\n    let g = f@move()\n    return g(o)\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // SPEC 15.8.2: a region without a candidate that stands at an input alone "is published as the meet of the fixed Origins that lead to it", whatever its row: the
    // same for a `let` and a `var` region and for either variance, so what is supplied there is asked of that meet, and not of an Origin of its own.
    [Theory]
    [InlineData("supplied-let-C", "let hh: Option<C{origin h}>", "b", "h", ".None", "")]
    [InlineData("led-let-C", "let hh: Option<C{origin h}>", "o", "", ".Some(o)", "")]
    [InlineData("led-short-let-C", "let hh: Option<C{origin h}>", "o", "", ".Some(b)", "UnprovenOriginRelation_Kd: return g(.Some(b))")]
    [InlineData("supplied-var-C", "var hh: Option<C{origin h}>", "b", "h", ".None", "")]
    [InlineData("led-var-C", "var hh: Option<C{origin h}>", "o", "", ".Some(o)", "")]
    [InlineData("led-short-var-C", "var hh: Option<C{origin h}>", "o", "", ".Some(b)", "UnprovenOriginRelation_Kd: return g(.Some(b))")]
    [InlineData("supplied-let-D", "let hh: Option<D{origin h}>", "b", "h", ".None", "")]
    [InlineData("led-let-D", "let hh: Option<D{origin h}>", "o", "", ".Some(o)", "")]
    [InlineData("led-short-let-D", "let hh: Option<D{origin h}>", "o", "", ".Some(b)", "UnprovenOriginRelation_Kd: return g(.Some(b))")]
    [InlineData("supplied-var-D", "var hh: Option<D{origin h}>", "b", "h", ".None", "")]
    [InlineData("led-var-D", "var hh: Option<D{origin h}>", "o", "", ".Some(o)", "")]
    [InlineData("led-short-var-D", "var hh: Option<D{origin h}>", "o", "", ".Some(b)", "UnprovenOriginRelation_Kd: return g(.Some(b))")]
    [InlineData("supplied-meet", "var hh: Option<C{origin h}>", "o", "h and o", ".None", "UnprovenOriginRelation_Kd: let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z | UnprovenOriginRelation_Kd: return func [o] (y: Option<ref{h}/i32>) -> ref{o}/i32 => o")]
    public void WhatLeadsToAnInputAloneIsWhatItPublishes(string form, string local, string leads, string supplied, string argument, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-n", Program(string.Empty), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-c", Program("    b outlives o\n"), string.Empty);

        string Program(string premise)
        {
            var supply = supplied.Length == 0 ? string.Empty
                : $"        var cc: Option<C{{origin c}}> = .None\n        let e0: Option<ref{{b}}/ref{{c}}/i32> = .None\n        let e: Option<ref{{{supplied}}}/ref{{c}}/i32> = .None\n" +
                    $"        let w = func [e] (z: ref{{b}}/i32) -> ref{{{supplied}}}/i32 => z\n        let r = w(b)\n";
            return $"{SupplyTypes}func k(b: ref/i32, o: ref/i32) -> ref{{o}}/i32\n{premise}    let f = func [o, b] ()\n        {local} = .None\n        let e1: Option<ref{{h}}/ref{{{leads}}}/i32> = .None\n" +
                $"{supply}        return func [o] (y: Option<ref{{h}}/i32>) -> ref{{o}}/i32 => o\n    let g = f@move()\n    return g({argument})\npublic func main() => ()\n";
        }
    }

    // The region of a shared Borrow of a raw Place (5.2.2) takes supplies as a `let` or `var` region does.
    [Theory]
    [InlineData("raw-i", "", "UnprovenOriginRelation_Kd: let w = func [e] (z: ref{b}/i32) -> ref{u and o}/i32 => z | UnprovenOriginRelation_Kd: return f@move()")]
    [InlineData("raw-v", "    b outlives o\n", "")]
    public void WhatANestedBodySuppliesIsASourceOfARawBorrow(string form, string premise, string records)
    {
        var source = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32, p: raw/i32) -> ref{{o}}/i32\n{premise}    let f = func [o, b, p] ()\n        unsafe\n            let u = (*p)@ref\n            var cc: Option<C{{origin c}}> = .None\n" +
            "            let e0: Option<ref{b}/ref{c}/i32> = .None\n            let e: Option<ref{u and o}/ref{c}/i32> = .None\n" +
            "            let w = func [e] (z: ref{b}/i32) -> ref{u and o}/i32 => z\n            let r = w(b)\n            return u\n    return f@move()\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // A supply at a slot's region that has a fixed lower bound besides (u outlives hb.s) is asked of the slot's Origin: refused at the store, with no located
    // limit (HeldValue) beside it.
    [Theory]
    [InlineData("slots-i", "vv@move, uu@move", "a@follow", "UnprovenOriginRelation_Kd: w@follow = a@follow")]
    [InlineData("slots-v", "vv@move, uu@move, x", "x", "")]
    public void ASupplyBesideAFixedLowerBoundIsNoLimit(string form, string captures, string value, string records)
    {
        var source = $"{SupplyTypes}struct Inv {{origin s}}\n    public var f: Option<(ref{{s}}/i32) -> (ref{{s}}/i32)>\n    public init() => self.f = .None\nfunc k(z: ref/i32, x: ref/i32, hb: C) -> ref{{z}}/i32\n" +
            $"    x outlives hb.s\n    hb.s outlives z\n    let f = func [hb@move, x] ()\n        var vv: Option<Inv{{origin v}}> = .None\n        var uu: Option<Inv{{origin u}}> = .None\n        let b0: Option<ref{{hb.s}}/ref{{u}}/i32> = .None\n" +
            $"        return func [{captures}] (a: uniq/ref{{v}}/i32, c: uniq/ref{{hb.s}}/i32, w: uniq/ref{{u}}/i32) -> i32\n            w@follow = {value}\n            return 0\n    let g = f@move()\n    return x\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, source, records);
    }

    // The valid twin executes: b's value comes out through the meet as `ref{b and o}/i32`, and `b outlives o` lets the caller return it.
    [Fact]
    public void AValueSuppliedAtAMeetIsReturnedWhereTheClauseAllowsIt()
    {
        var source = SupplyTypes + "func k(b: ref/i32, o: ref/i32) -> ref{o}/i32\n    b outlives o\n    let f = func [o, b] ()\n        var hh: Option<C{origin h}> = .None\n        var cc: Option<C{origin c}> = .None\n" +
            "        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e: Option<ref{h and o}/ref{c}/i32> = .None\n" +
            "        let w = func [e] (z: ref{b}/i32) -> ref{h and o}/i32 => z\n        return w(b)\n    return f@move()\n" +
            "public func main()\n    let b = 7\n    let o = 1\n    Console.writeLine(\"\\(k(b@ref, o@ref)@follow)\")\n";
        ScalarEmissionTest.EmitFixture("ClosureResultOriginSupplied", source, "7\n");
    }

    // SPEC 15.8.2, 15.3.6 (PLAN G3371): a callee may store by each premise of an input, so the region graph moves between two premises of one walk (Binding.RecordSupply), and whether
    // the next, the atom of a projection, holds at the layer is asked of the premises as they stand then (WellFormedPremises.StatedWhole). The walk ended the check (CheckFaulted_Kd)
    // where the item is a Tuple that holds a variable and a projection. `held` is the invalid twin: `kept` may hold the pair that it writes.
    [Theory]
    [InlineData("function", "fill(pair@uniq, kept@uniq)", "")]
    [InlineData("requirement", "v.put(pair@uniq, kept@uniq)", "")]
    [InlineData("method", "m.keep(pair@uniq, kept@uniq)", "")]
    [InlineData("shared", "show(pair@ref, kept@uniq)", "")]
    [InlineData("reference", "var whole: ref/(U, W.(Source).Item) = seed\n    aim(pair@uniq, whole@uniq)", "")]
    [InlineData("held", "fill(pair@uniq, kept@uniq)\n    pair = (5, 6)", "ComparisonLoanConflict_Kd: pair = (5, 6)")]
    public void APremiseBesideASupplyIsAskedOfThePremisesAsTheyStand(string form, string call, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, StoringCall("v: ref/V, m: ref/Box<(U, W.(Source).Item)>, seed: ref/(U, W.(Source).Item)", ", V", "    V is Fill<(U, W.(Source).Item)>\n", call, "look(kept@ref)", "()"), records);

    [Fact]
    public void ACallThatMayStoreBesideAProjectionRuns()
        => ScalarEmissionTest.EmitFixture(
            "ClosureResultOriginProjectionSupplied", StoringCall(string.Empty, string.Empty, string.Empty, "fill(pair@uniq, kept@uniq)", "pair.0 + pair.1", "Console.writeLine(\"\\(use<i32, Plain>())\")"), "7\n");

    // The same beside a bound of the Origin that an open initializer infers (Binding.RecordInitializerBound): the second projection of V gives the bound alone, as the first one's rows
    // stand already, and the third one is asked. `held` is the invalid twin: `o` holds the borrow of `n`.
    [Theory]
    [InlineData("whole", "", "")]
    [InlineData("held", "\n    n = 2\n    let seen = o", "ComparisonLoanConflict_Kd: n = 2")]
    public void APremiseBesideABoundOfAnOpenInitializerIsAskedOfThePremisesAsTheyStand(string form, string after, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, InitializerBoundProgram(after), records);

    // SPEC 15.6.1, 23.1.2: what a Callable condition relates over a region of the body is a relation of that body, whoever left it: the formation of a Type whose own clause rests on it
    // and each part of a use hold by the rows of the same condition (LeftToBody). Each formation and each use reports it where it fails. Fail-before: a trial that
    // knew the rows by their use refused each valid one.
    [Theory]
    [InlineData("var", "let w = Vk.init(W.init(s@move, c))\n    let n = use(w@ref)", "UnsatisfiedOriginRelation_Kd: let w = Vk.init(W.init(s@move, c)) | UnsatisfiedOriginRelation_Kd: let n = use(w@ref)")]
    [InlineData("copied", "let w = Vk.init(W.init(s@move, c))\n    let q = w@ref\n    let r = q\n    let n = use(r)", "UnsatisfiedOriginRelation_Kd: let w = Vk.init(W.init(s@move, c)) | UnsatisfiedOriginRelation_Kd: let n = use(r)")]
    [InlineData("closure", "let g = func [s@move, c] () -> i32\n        let w = Vk.init(W.init(s@move, c))\n        return use(w@ref)\n    let n = g@move()", "UnprovenOriginRelation_Kd: let w = Vk.init(W.init(s@move, c)) | UnprovenOriginRelation_Kd: return use(w@ref)")]
    [InlineData("operator", "let w = Vk.init(W.init(s@move, c))\n    let m = use(w@ref)\n    let n = w + 1", "UnsatisfiedOriginRelation_Kd: let w = Vk.init(W.init(s@move, c)) | UnsatisfiedOriginRelation_Kd: let m = use(w@ref) | UnprovenConstraint_Kd: let n = w + 1")]
    [InlineData("annotated", "var w: Option<Vk<W<((ref{origin x}/i32) -> i32), ref{origin y}/i32>>> = .None\n    w = .Some(Vk.init(W.init(s@move, GIVEN)))\n    let n = match w@ref\n        .Some(let v) => use(v)\n        .None => 0", "UnsatisfiedOriginRelation_Kd: w = .Some(Vk.init(W.init(s@move, own[0]@ref))) | UnprovenConstraint_Kd: w = .Some(Vk.init(W.init(s@move, own[0]@ref)))")]
    public void AFormationHoldsByWhatAUseLeavesInItsBody(string form, string body, string records)
    {
        var program = "func sink(x: ref{static}/i32) -> i32 => 1\ngroup G\n    public let ten: i32 = 10\ncontract Gives\n    func go(self: ref/Self) -> i32\n" +
            "struct W<F, X>\n    Self is Gives when F is Callable<(X) -> i32>, X is Copy\n        public func go(self: ref/Self) -> i32 => self.f(self.x)\n    public let f: F\n    public let x: X\n" +
            "    public init(f: F, x: X)\n        self.x = x@move\n        self.f = f@move\nstruct Vk<K>\n    K is Gives\n    Self is Addable<i32>\n    associate Output is i32\n    public let k: K\n" +
            "    public init(k: K) => self.k = k@move\n    public func added(self: ref/Self, right: ref/i32) -> i32 => self.k.go()\nfunc use<K>(v: ref/Vk<K>) -> i32\n    K is Gives\n    return v.k.go()\n" +
            $"public func main()\n    let own: Array<i32> = [343, 7]\n    let s: (ref{{static}}/i32) -> i32 = sink\n    var c = GIVEN\n    {body}\n";
        CompilationTestHelper.AssertRecordsAtLines(form + "-v", program.Replace("GIVEN", "G.ten@ref", StringComparison.Ordinal), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(form + "-i", program.Replace("GIVEN", "own[0]@ref", StringComparison.Ordinal), records);
    }

    private static string InitializerBoundProgram(string after)
        => "contract Parts\n    associate A\n    associate B\n    associate C\ncontract Source\n    associate X{origin a} is Parts\n    func x(self: ref/Self, v: ref{origin q}/i32) -> Self.X{q}\n" +
            "func same<E>(x: E) -> E => x@move\nfunc f<V>(p: ref/V, y: uniq/Option<ref{origin w}/i32>, x: Option<ref{w}/(V.(Parts).A, V.(Parts).B, V.(Parts).C)>) -> i32\n    V is Parts\n    return 1\n" +
            "func use<P>(p: ref/P)\n    P is Source\n    var n: i32 = 1\n    let m: i32 = 1\n    var o: Option<ref/i32> = .Some(n@ref)\n    var xv = p.x(m@ref)\n" +
            $"    let k = f(xv@ref, same<uniq/Option<ref/i32>>(o@uniq), .None){after}\npublic func main() => ()\n";

    // The program of the first theory and the fact above.
    private static string StoringCall(string parameters, string variables, string clauses, string call, string result, string main)
        => "contract Source\n    associate Item\nstruct Plain\n    Self is Source\n    associate Item is i32\n" +
            "contract Fill<E>\n    func put(self: ref/Self, from: uniq{origin q}/(i32, i32), to: uniq/Option<ref{q}/E>) -> ()\n" +
            "struct Box<E>\n    public init() => ()\n    public func keep(self: ref/Self, from: uniq{origin q}/(i32, i32), to: uniq/Option<ref{q}/E>) -> () => ()\n" +
            "func fill<E>(from: uniq{origin q}/(i32, i32), to: uniq/Option<ref{q}/E>) -> () => from@follow = (3, 4)\n" +
            "func show<E>(from: ref{origin q}/(i32, i32), to: uniq/Option<ref{q}/E>) -> () => ()\nfunc aim<E>(from: uniq{origin q}/(i32, i32), to: uniq/ref{q}/E) -> () => ()\n" +
            $"func look<E>(o: ref/Option<ref{{origin a}}/E>) -> i32 => 1\nfunc use<U, W{variables}>({parameters}) -> i32\n    W is Source\n{clauses}    var pair: (i32, i32) = (1, 2)\n" +
            $"    var kept: Option<ref/(U, W.(Source).Item)> = .None\n    {call}\n    return {result}\npublic func main() => {main}\n";

    // The program of WhatACalleeAssumesBesideItsInputsIsSupplied: `call` stands in w, where z, b's value, and y, a slot at `(h and o)`, are in scope.
    private static string ConditionProgram(string premise, string call, bool returned)
        => "contract Gs<A, Q>\n    func gs(x: A, s: uniq/Q)\n" +
            "contract Has\n    associate F\n" +
            "struct Two {origin p, origin q}\n    p outlives q\n    Self is Gs<ref{p}/i32, ref{q}/i32>\n    public init() => ()\n    public func gs(x: ref{p}/i32, s: uniq/ref{q}/i32) => s@follow = x\n    public struct In\n        public init() => ()\n        public func go(x: ref{p}/i32, s: uniq/ref{q}/i32) => s@follow = x\n" +
            "struct Lay {origin p, origin q}\n    Self is Gs<ref{p}/i32, ref{q}/i32>\n    let f: Option<ref{q}/ref{p}/i32>\n    public init() => self.f = .None\n    public func gs(x: ref{p}/i32, s: uniq/ref{q}/i32) => s@follow = x\n" +
            "struct Hv {origin p, origin q}\n    Self is Has\n    associate Has.F is Two{p: p, q: q}\n    public init() => ()\n" +
            "struct Hc {origin p, origin q}\n    p outlives q\n    Self is Has\n    associate Has.F is Two{p: p, q: q}\n    public init() => ()\n" +
            "struct Ow<T, A, Q>\n    T is Has\n    T.F is Gs<A, Q>\n    public init() => ()\n    public func go(x: A, s: uniq/Q) => T.F.gs(x@move, s)\n    public struct In\n        public init() => ()\n        public func go(x: A, s: uniq/Q) => T.F.gs(x@move, s)\n" +
            "contract Gw<A, Q>\n    associate W\n    func gw(x: A, s: uniq/Q, w: Option<Self.W>)\n" +
            "struct Ss {origin p, origin q}\n    Self is Gw<ref{p}/i32, ref{q}/i32>\n    associate W is ref{q}/ref{p}/i32\n    public init() => ()\n    public func gw(x: ref{p}/i32, s: uniq/ref{q}/i32, w: Option<Self.W>) => s@follow = x\n" +
            "struct Hs<T, A, Q>\n    T is Gw<A, Q>\n    public init() => ()\n    public func go(x: A, s: uniq/Q) => T.gw(x@move, s, .None)\n    public struct In\n        public init() => ()\n        public func go(x: A, s: uniq/Q) => T.gw(x@move, s, .None)\n" +
            "struct Wo<T, A, Q>\n    public init() => ()\n    Self is Gs<A, Q> when T is Gs<A, Q>\n        public func gs(x: A, s: uniq/Q) => T.gs(x@move, s)\n" +
            "func runs<T, A, Q>(x: A, s: uniq/Q)\n    T is Gs<A, Q>\n    T.gs(x@move, s)\n" +
            "func item<T, A, Q>(x: A, s: uniq/Q)\n    T is Has\n    T.F is Gs<A, Q>\n    T.F.gs(x@move, s)\n" +
            "func app<F, A, Q>(f: ref/F, x: A, s: uniq/Q)\n    F is Callable<(A, uniq/Q) -> ()>\n    f(x@move, s)\n" +
            $"func k(b: ref/i32, o: ref/i32) -> ref{{o}}/i32\n{premise}    let f = func [o, b] ()\n        var hh: Option<ref{{origin h}}/i32> = .None\n        var cc: Option<(ref{{origin c}}/i32) -> i32> = .None\n" +
            $"        let e0: Option<ref{{b}}/ref{{c}}/i32> = .None\n        let e: Option<ref{{h and o}}/ref{{c}}/i32> = .None\n        {(returned ? "return" : "let w =")} func [e, o] (z: ref{{b}}/i32) -> ref{{h and o}}/i32\n" +
            $"            var y: ref{{h and o}}/i32 = o\n            {call}\n            return y\n{(returned ? "    let w = f@move()\n    return w(b)" : "        return w(b)\n    return f@move()")}\npublic func main() => ()\n";

    // The program of the two theories above: `call` stands in a nested body, where z, b's value, y, a slot at t, and g, which relates the two, are in scope.
    private static string CalleeProgram(string premise, string call)
        => $"{SupplyTypes}func hand(x: ref{{origin p}}/i32, s: uniq/ref{{origin q}}/i32)\n    p outlives q\n    s@follow = x\n" +
            "func take(x: ref{origin p}/i32, s: uniq/ref{origin q}/i32, w: Option<ref{q}/ref{p}/i32>) => s@follow = x\n" +
            "struct M {origin m}\n    public let g: ref{m}/i32\n    public init(g: ref{m}/i32) => self.g = g\n" +
            "    public func put(self: ref/Self, x: ref{origin p}/i32, s: uniq/ref{origin q}/i32)\n        p outlives q\n        s@follow = x\n" +
            "    public func hold(self: ref/Self, x: ref{origin p}/i32, s: uniq/ref{origin q}/i32, w: Option<ref{q}/ref{p}/i32>) => s@follow = x\n" +
            "func via(f: (ref{p}/i32, uniq/ref{q}/i32, Option<ref{q}/ref{p}/i32>) -> (), x: ref{origin p}/i32, s: uniq/ref{origin q}/i32, w: Option<ref{q}/ref{p}/i32>) => f(x, s, w)\n" +
            "func app<F, A, B, W>(f: ref/F, x: A, s: B, w: W)\n    F is Callable<(A, B, W) -> ()>\n    f(x@move, s@move, w@move)\n" +
            "func apv<F, A, B, W>(f: F, x: A, s: B, w: W)\n    F is Callable<(A, B, W) -> ()>\n    f(x@move, s@move, w@move)\n" +
            "func made(a: ref{origin p}/i32, c: ref{origin q}/i32) -> ((ref{p}/i32, uniq/ref{q}/i32, Option<ref{q}/ref{p}/i32>) -> ()) => take\n" +
            "func giving(a: ref{origin p}/i32, c: ref{origin q}/i32) -> Option<(ref{p}/i32, uniq/ref{q}/i32, Option<ref{q}/ref{p}/i32>) -> ()> => .Some(take)\n" +
            "func counts(a: ref{origin p}/i32, c: ref{origin q}/i32) -> ((ref{p}/i32, ref/Option<ref{q}/ref{p}/i32>, uniq/i32) -> bool) => count\n" +
            "struct Bx<A, Q, W>\n    public var f: Option<(A, uniq/Q, W) -> ()>\n    public init(w: ref/W) => self.f = .None\n    public func one(self: ref/Self, x: A) => ()\n    public func call(self: ref/Self, x: A, s: uniq/Q, w: W)\n        match self.f@ref\n            .Some(let f) => f(x@move, s, w@move)\n            .None => ()\n" +
            "struct Bp<A, Q, W>\n    var p: raw/u8\n    public init(w: ref/W)\n        let p = Kimi.Raw.allocate<Option<(A, uniq/Q, W) -> ()>>(1)\n        unsafe => Kimi.Raw.initialize(p, .None)\n        unsafe => self.p = p@raw/u8\n    public func at(self: uniq/Self) -> uniq{self}/Option<(A, uniq/Q, W) -> ()>\n        unsafe => return (*(self.p@raw/Option<(A, uniq/Q, W) -> ()>))@uniq\n    public func call(self: ref/Self, x: A, s: uniq/Q, w: W)\n        unsafe\n            match (*(self.p@raw/Option<(A, uniq/Q, W) -> ()>))@ref\n                .Some(let f) => f(x@move, s, w@move)\n                .None => ()\n" +
            "struct Bd<A, Q, W> {origin e}\n    public var f: Option<(A, uniq/Q, W) -> ()>\n    var x: Option<(A, W)>\n    var s: uniq{e}/Q\n    public init(x: A, s: uniq{e}/Q, w: W)\n        self.f = .None\n        self.x = .Some((x@move, w@move))\n        self.s = s\n    drop\n        let n: Option<(A, W)> = .None\n        let t = self.x@exchange(n@move)\n        match t@move\n            .Some((let x, let w))\n                match self.f@ref\n                    .Some(let f) => f(x@move, self.s, w@move)\n                    .None => ()\n            .None => ()\n" +
            "struct Kc<T>\n    public let c: Ce<T>\n    public init(c: Ce<T>) => self.c = c@move\n" +
            "struct Kn<T>\n    public let id: usize\n    public init(v: T) => self.id = 0\nstruct Kf {origin q}\n    public let id: usize\n    public init(v: ref{q}/i32) => self.id = 0\n" +
            "contract Has\n    associate Item\n    associate Of\nstruct Kh<T>\n    Self is Has\n    associate Has.Item is i32\n    associate Has.Of is T\n" +
            "struct Kp<I>\n    I is Has\n    let of: Option<I.Item>\n    public init(v: I.Of) => self.of = .None\n" +
            "struct Kw<T> {origin q}\n    let at: usize\n    let l: Loan<uniq{q}/T>\n    public init(p: uniq{q}/T)\n        self.at = 0\n        self.l = Loan.init(p@move)\n" +
            "enum Ke<T> {origin e}\n    None\n    One(i32, uniq{e}/T)\n" +
            "open struct Ko<T>\n    public let c: Ce<T>\n    public init(c: Ce<T>) => self.c = c@move\nstruct Kd<T>: Ko<T>\n    public init(c: Ce<T>): base(c@move) => ()\n" +
            "struct Vw<T> {origin source}\n    Self is Copy\n    public let item: ref{source}/T\n    public init(item: ref{source}/T) => self.item = item\n" +
            "func seen(v: Option<Vw<ref{origin p}/i32>{origin q}>) -> bool => true\nfunc sees(a: ref{origin p}/i32, c: ref{origin q}/i32) -> ((Option<Vw<ref{p}/i32>{q}>) -> bool) => seen\n" +
            "open struct Kq<T>\n    public let a: T\n    public init(a: T) => self.a = a@move\nstruct Kr<T>: Kq<T>\n    public let n: (string, [2 of i32])\n    public let l: Array<Option<T>>\n    public init(a: T): base(a@move)\n        self.n = (\"n\", [1, 2])\n        self.l = []\n" +
            "func app0<F, A, B>(f: ref/F, x: A, s: B)\n    F is Callable<(A, B) -> ()>\n    f(x@move, s@move)\n" +
            "contract Go<A, Q, W>\n    func go(self: ref/Self, x: A, s: uniq/Q, w: W)\n" +
            "struct Hg<F, A, Q, W>\n    public let f: F\n    public init(f: F, x: ref/A, q: ref/Q, w: ref/W) => self.f = f@move\n    Self is Go<A, Q, W> when F is Callable<(A, uniq/Q, W) -> ()>\n        public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.f(x@move, s, w@move)\n" +
            "struct Hn<T, A, Q, W>\n    public let t: T\n    public init(t: T, x: ref/A, q: ref/Q, w: ref/W) => self.t = t@move\n    Self is Go<A, Q, W> when T is Go<A, Q, W>\n        public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.t.go(x@move, s, w@move)\n" +
            "struct Ht<F, A, Q, W>\n    F is Callable<(A, uniq/Q, W) -> ()>\n    Self is Go<A, Q, W>\n    public let f: F\n    public init(f: F, x: ref/A, q: ref/Q, w: ref/W) => self.f = f@move\n    public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.f(x@move, s, w@move)\n" +
            "struct Hu<T, A, Q, W>\n    T is Go<A, Q, W>\n    Self is Go<A, Q, W>\n    public let t: T\n    public init(t: T, x: ref/A, q: ref/Q, w: ref/W) => self.t = t@move\n    public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.t.go(x@move, s, w@move)\n" +
            "contract Gd<T, A, Q, W>\n    T is Go<A, Q, W>\n    func by(self: ref/Self, x: A, s: uniq/Q, w: W)\n" +
            "struct Hv<T, A, Q, W>\n    T is Go<A, Q, W>\n    Self is Gd<T, A, Q, W>\n    public let t: T\n    public init(t: T, x: ref/A, q: ref/Q, w: ref/W) => self.t = t@move\n    public func by(self: ref/Self, x: A, s: uniq/Q, w: W) => self.t.go(x@move, s, w@move)\n" +
            "struct Hw<U, T, A, Q, W>\n    T is Go<A, Q, W>\n    public let u: U\n    public init(u: U, t: ref/T, x: ref/A, q: ref/Q, w: ref/W) => self.u = u@move\n    Self is Go<A, Q, W> when U is Gd<T, A, Q, W>\n        public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.u.by(x@move, s, w@move)\n" +
            "struct Hk<A, Q, W>\n    Self is Gd<Hg<(A, uniq/Q, W) -> (), A, Q, W>, A, Q, W>\n    public init(x: ref/A, q: ref/Q, w: ref/W) => ()\n    public func by(self: ref/Self, x: A, s: uniq/Q, w: W) => ()\n" +
            "struct Hq<U, A, Q, W>\n    public let u: U\n    public init(u: U, x: ref/A, q: ref/Q, w: ref/W) => self.u = u@move\n    Self is Go<A, Q, W> when U is Gd<Hg<(A, uniq/Q, W) -> (), A, Q, W>, A, Q, W>\n        public func go(self: ref/Self, x: A, s: uniq/Q, w: W) => self.u.by(x@move, s, w@move)\n" +
            "func run<T, A, Q, W>(t: ref/T, x: A, s: uniq/Q, w: W)\n    T is Go<A, Q, W>\n    t.go(x@move, s, w@move)\n" +
            "struct Ho {origin r, origin q}\n    public let h: uniq{r}/ref{q}/i32\n    public init(h: uniq{r}/ref{q}/i32) => self.h = h\n" +
            "func keep(x: ref{origin p}/i32, w: ref/Option<ref{l}/ref{p}/i32>, s: Ho{q: origin l}) -> bool\n    s.h@follow = x\n    return true\n" +
            "struct Ce<T>\n    public let p: raw/T\n    public init(p: raw/T) => unsafe => self.p = p\n    public func set(self: ref/Self, x: T)\n        unsafe => *self.p = x@move\n" +
            "func kept(x: ref{origin p}/i32, w: ref/Option<ref{origin q}/ref{p}/i32>, s: ref/Ce<ref{q}/i32>) -> bool\n    s.set(x)\n    return true\n" +
            "func has<F, A, W, S>(f: ref/F, x: A, w: ref/W, s: S) -> bool\n    F is Callable<(A, ref/W, S) -> bool>\n    return f(x@move, w, s@move)\n" +
            "func stow(x: ref{origin p}/i32, w: ref/Option<ref{origin q}/ref{p}/i32>, s: uniq/Option<ref{q}/i32>) -> bool\n    s@follow = .Some(x)\n    return true\n" +
            "func count(x: ref{origin p}/i32, w: ref/Option<ref{origin q}/ref{p}/i32>, s: uniq/i32) -> bool\n    s@follow = s@follow + x@follow\n    return true\n" +
            "func give(x: ref{origin p}/i32, w: ref/Option<ref{origin q}/ref{p}/i32>) -> ref{q}/i32 => x\n" +
            "func app1<F, A, W, X>(f: ref/F, x: A, w: ref/W, d: X) -> X\n    F is Callable<(A, ref/W) -> X>\n    return f(x@move, w)\n" +
            "func len<F>(f: ref/F) -> i32 => 0\n" +
            "func pair(x: ref{origin p}/i32, w: Option<ref{origin q}/ref{p}/i32>, s: (uniq{origin r}/ref{q}/i32, i32)) => s.0@follow = x\n" +
            "func each(x: ref{origin p}/i32, w: Option<ref{origin q}/ref{p}/i32>, s: [1 of uniq{origin r}/ref{q}/i32]) => s[0]@follow = x\n" +
            "func both(x: ref{origin p}/i32, s: uniq/ref{origin q}/i32, s2: uniq/ref{q}/i32, w: Option<ref{q}/ref{p}/i32>) => s@follow = x\n" +
            "func two(x: uniq/ref{origin p}/i32, x2: uniq/ref{p}/i32, s: uniq/ref{origin q}/i32, w: Option<ref{q}/ref{p}/i32>) => s@follow = x@follow\n" +
            "func none2(w: (Option<ref{origin v}/ref{origin u}/i32>, i32)) -> bool => true\nfunc none3(w: [2 of Option<ref{origin v}/ref{origin u}/i32>]) -> bool => true\n" +
            "func none(x: ref/Option<ref{origin v}/ref{origin u}/i32>) -> bool => true\nfunc test<F, A>(f: ref/F, x: ref/A) -> bool\n    F is Callable<(ref/A) -> bool>\n    return f(x)\n" +
            $"func k(b: ref/i32, o: ref/i32) -> ref{{o}}/i32\n{premise}    let f = func [o, b] ()\n        var hh: Option<C{{origin h}}> = .None\n        var cc: Option<C{{origin c}}> = .None\n" +
            "        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e: Option<ref{h and o}/ref{c}/i32> = .None\n" +
            "        let w = func [e, o] (z: ref{b}/i32) -> ref{h and o}/i32\n            var tt: Option<C{origin t}> = .None\n            let h = hand\n            let h3 = take\n            var y: ref{t}/i32 = o\n" +
            "            let g: Option<ref{t}/ref{b}/i32> = .None\n" +
            $"            {call}\n            return y\n        return w(b)\n    return f@move()\npublic func main() => ()\n";
}
