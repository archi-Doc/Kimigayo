// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

// A5's meet law at a shorter end (SPEC 15.3.6; U3-design.md's twelfth amendment) and the nested-body limit, on the view's rows: each
// operand has one bound here, so each in-edge takes one choice and its record is that edge's, where a row does not say otherwise.
public sealed partial class MirOriginsTest
{
    // The caller's parameters of the meet-law family (U3-design.md's `gen-meets.py`): three free Origins, static, and a forcing reference
    // to each.
    internal const string MeetParams = "r: ref/i32, q: ref/i32, e: ref/i32, s: ref{static}/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32, ue: uniq/ref{e}/i32, us: uniq/ref{static}/i32, ur2: uniq/ref{r}/i32, uq2: uniq/ref{q}/i32, ue2: uniq/ref{e}/i32";

    // `x: (a and d)` with two call regions bounded by distinct ends r1 and q1 (C-49's B1).
    internal const string DistinctMk = "func mk {origin r1, origin a, origin q1, origin d} (p: Option<ref{r1}/ref{a}/i32>, w: Option<ref{q1}/ref{d}/i32>, x: ref{a and d}/i32, y: uniq/ref{r1}/i32, z: uniq/ref{q1}/i32) -> i32 => 0\n";

    // hole9 (`probe-u3a-r/`'s hole family; invalid): hole9_ok with the outer `y` and `z` at a local's Borrow, so the Closure's chain
    // `a outlives static` over the enclosing call's region `a` holds only if `short outlives static`, Refuted (SPEC 15.6.5).
    internal const string Hole9 = "func mk {origin b, origin a, origin e, origin d} (p: Option<ref{b}/ref{a}/i32>, u: Option<ref{a}/ref{e}/i32>, w: Option<ref{b}/ref{d}/i32>, y: ref{b}/i32, z: ref{e}/i32, x: ref{a and d}/i32, g: (ref{b}/i32) -> i32, f: (ref{a}/i32, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref{static}/i32) -> i32\n    let short = 2\n    let sr = short@ref\n    return mk(if c => .None else => .None, if c => .None else => .None, if c => .None else => .None, sr, sr, s, func [] (t: ref/i32) => 0, func [s] (v, c2) => mk(if c2 => .None else => .None, if c2 => .None else => .None, if c2 => .None else => .None, s, s, v, func [] (t: ref{static}/i32) => 0, func [] (v2, c3) => 0))\n";

    // A holder D{x} of one reference, and a Closure that carries c's region x and returns its parameter `{x and q}` as `{q}`.
    internal const string Slot = "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n";

    internal const string Carried = "    let d = func [c@move] (w: ref{x and q}/i32) -> ref{q}/i32 => w\n";

    // `x: (a and d)` with a call region `a` bounded by r1 (a forcing reference) and `d` taken from a parameter: one literal Fixed operand.
    private const string LiteralMk = "func mk {origin r1, origin a, origin d} (p: Option<ref{r1}/ref{a}/i32>, y: uniq/ref{r1}/i32, w: ref{d}/i32, x: ref{a and d}/i32) -> i32 => 0\n";

    // A function whose `var c: D{origin x}` gives x one upper bound, p, so the candidate p (SPEC 15.3.6); `#`: place of one more premise.
    private const string Inferred = Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref{q}/i32\n    p outlives q\n#    var c: D{origin x} = D.init(v: p)\n";

    // x with the bounds p and a, so the candidate (p and a), one node of the meet law: a outlives (p and a and q).
    private const string TwoBounds = Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32) -> ref{g}/i32\n    p outlives g\n    q outlives g\n" +
        "    a outlives g\n    var c: D{origin x} = D.init(v: p)\n    c = D.init(v: a)\n    let d = func [c@move] (w: ref{x and q}/i32) -> ref{g}/i32 => w\n    return d(a)\n";

    // y with the candidate q where t is owner and (q and x) where t is ref, `#` the place of one more premise.
    private const string CaseBounds = Slot + "func f<t/U>(p: ref/i32, q: ref/i32, r: ref/i32, g: ref/i32, a: ref/i32, e: Option<t{g}/t{p}/i32>) -> ref{g}/i32\n" +
        "    t is owner or ref\n    q outlives g\n    r outlives g\n    a outlives p\n#    var c: D{origin x} = D.init(v: p)\n" +
        "    var k: (D{origin y}, Option<t{y}/t{x}/i32>) = (D.init(v: q), .None)\n" +
        "    let d = func [k@move] (w: ref{y and r}/i32) -> ref{g}/i32 => w\n    return d(a)\n";

    // A holder of two references whose method takes a value at the meet of its two slots.
    private const string Merge = "struct Merge {origin s, origin t}\n    public let l: ref{s}/i32\n    public let r: ref{t}/i32\n    public var last: ref{s and t}/i32\n    public init(l: ref{s}/i32, r: ref{t}/i32)\n" +
        "        self.l = l\n        self.r = r\n        self.last = l\n    public func push(self: uniq/Self, w: ref{s and t}/i32) => self.last = w\n";

    // Calls whose region J2 opens: one argument bounds it by p, and the other one waits (First) or bounds it in one Semantics case alone
    // (G5, Paired).
    private const string First = "func j1 {origin q} (x: ref{q}/i32, y: Option<ref{q}/i32>) -> ref{q}/i32 => x\n";

    private const string G5 = "func g5<s2/U> {origin q} (x: Option<ref{q}/i32>, y: s2{q}/U) -> ref{q}/i32\n    s2 is owner or ref\n    return $abort(\"no\")\n";

    private const string Paired = G5 + "func k<s/T> {origin m} (p: ref/i32, z: s{m}/i32, r: ref/i32, n: ref/i32) -> ref{r}/i32\n    s is owner or ref\n    m outlives r\n    p outlives r\n" +
        "#    let t = g5<s/i32>(.Some(p), z@move)\n";

    // A Closure that carries t and returns its parameter `{t and r}` as `{r}`, called with n.
    private const string CarriedCall = "    let d = func [t] (w: ref{t and r}/i32) -> ref{r}/i32 => w\n    return d(n)\n";

    // A holder whose region is contravariant, so that its candidate is its strongest lower bound.
    private const string Lower = "struct D {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n";

    private const string Both = "func both(a: ref/i32, b: ref/i32) -> ref{a and b}/i32 => a\n";

    // A holder whose region equals the call region q, which an owner-or-ref argument beside it bounds in one Semantics case alone (G2033).
    private const string EqualMk = Slot + "func mk<s/T> {origin q} (n: ref{q}/i32, x: Option<s{q}/T>) -> D{q}\n    s is owner or ref\n    return D.init(n)\n";

    // A callee whose Closure argument's input and result lie at the call region `a`, which is Fixed in the Closure's body.
    private const string RegionMk = "func mk {origin b, origin a} (p: Option<ref{b}/ref{a}/i32>, y: ref{b}/i32, f: (ref{a}/i32) -> ref{a}/i32) -> i32 => 0\n";

    // SPEC 15.3.6: `u outlives (o1 and ... and on)` is judged as `u outlives (g1 and ... and gn)` for each choice of one bound gi per
    // operand, at the in-edge's site: a literal Fixed operand (q) beside a call region bounded by r; distinct ends (r and q), Refuted for
    // a local's Borrow and Unknown for a third parameter (C-49's mx_bad, mx_fix); a nested meet (the bound of a call region bounded by
    // a meet, the record at p's row); a cycle of two meets through two locals; two in-edges into one meet, each judged; and an operand
    // whose only edge is its axiom edge into its own meet, which is never walked, so it has no bound and a finite source is valid; two
    // `var` regions with the candidates p and q (PLAN G1975), which a local's Borrow pushed into a holder's meet does not outlive; and the
    // same two, each also with the chain end g: a record for (p and q) and one for g, none for (p and g), which g implies (SPEC 23.1.2).
    [Theory]
    [InlineData(LiteralMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/ref{r}/i32) -> i32\n    let short = 2\n    return mk(.None, ur, q, short@ref)\n", "UnsatisfiedOriginRelation_Kd short@ref")]
    [InlineData(LiteralMk + "func k(r: ref/i32, q: ref/i32, e: ref/i32, ur: uniq/ref{r}/i32) -> i32\n    return mk(.None, ur, q, e)\n", "UnprovenOriginRelation_Kd e")]
    [InlineData(LiteralMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/ref{r}/i32) -> i32\n    let short = 2\n    return mk(.None, ur, q, r)\n")]
    [InlineData(DistinctMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32) -> i32\n    let short = 2\n    return mk(.None, .None, short@ref, ur, uq)\n", "UnsatisfiedOriginRelation_Kd short@ref")]
    [InlineData(DistinctMk + "func k(r: ref/i32, q: ref/i32, e: ref/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32) -> i32\n    return mk(.None, .None, e, ur, uq)\n", "UnprovenOriginRelation_Kd e")]
    [InlineData(DistinctMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32) -> i32\n    let short = 2\n    return mk(.None, .None, r, ur, uq)\n")]
    [InlineData("func mk {origin a, origin f, origin c, origin g, origin h} (p: Option<ref{c and h}/ref{a}/i32>, w1: Option<ref{f}/ref{c}/i32>, y1: uniq/ref{f}/i32, w2: Option<ref{g}/ref{h}/i32>, y2: uniq/ref{g}/i32, x: ref{a}/i32) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, ur, .None, uq, short@ref)\n", "UnsatisfiedOriginRelation_Kd .None")]
    [InlineData("func mk {origin a, origin f, origin c, origin g, origin h} (p: Option<ref{c and h}/ref{a}/i32>, w1: Option<ref{f}/ref{c}/i32>, y1: uniq/ref{f}/i32, w2: Option<ref{g}/ref{h}/i32>, y2: uniq/ref{g}/i32, x: ref{a}/i32) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, ur, .None, uq, r)\n")]
    [InlineData("func mka {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc mkb {origin f, origin a, origin h, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, p2: Option<ref{h}/ref{a}/i32>, y2: uniq/ref{h}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    var v1 = r\n    var v2 = q\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n")]
    [InlineData("func mk {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32, x2: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r, e)\n", "UnprovenOriginRelation_Kd e")]
    [InlineData("func mk {origin f, origin a, origin g, origin d} (p: Option<ref{f}/ref{a}/i32>, y: uniq/ref{f}/i32, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32, x2: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r, r)\n")]
    [InlineData("func mk {origin a, origin g, origin d} (p: Option<ref{a}/i32>, w: Option<ref{g}/ref{d}/i32>, z: uniq/ref{g}/i32, x: ref{a and d}/i32) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, uq, short@ref)\n")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32) -> i32\n    let n: i32 = 1\n    var h = Merge.init(l: p, r: q)\n    h.push(n@ref)\n    return h.last@follow\n", "UnsatisfiedOriginRelation_Kd n@ref")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32) -> i32\n    p outlives g\n    q outlives g\n    var h = Merge.init(l: p, r: q)\n    let e: ref{g}/i32 = h.l\n    let k: ref{g}/i32 = h.r\n    h.push(a)\n    return h.last@follow\n", "UnprovenOriginRelation_Kd a", "UnprovenOriginRelation_Kd a")]
    [InlineData(Slot + "func f(x: ref/i32, y: ref/i32) -> i32\n    var v: D{origin a} = D.init(v: x)\n    let p: (D{origin w}, Option<ref{a}/ref{w}/i32>, Option<ref{w}/ref{x}/i32>) = (v@move, .None, .None)\n    let e: Option<ref{w}/ref{y}/i32> = .None\n    return 0\n")] // varlet-v: valid by the owner's O-725 (a) (w is a, which reaches nothing fixed), accepted: p's published value is a alone, so RS-F3's c2 undoes RS-F11's named narrowing of PLAN G1975 (the meet (a and x), whose operand a gave its candidate x)
    public void AMeetAtAShorterEndOutlivesOneBoundPerOperand(string source, params string[] problems)
        => Assert.Equal(problems, Origins(MirBuildTest.Compile(source + Main)));

    // SPEC 15.3.6 (`a outlives (a and b)`), 15.6.5, 23.1.2 (PLAN G3240): a meet's relation to a longer meet that names each of its operands holds by its
    // form, so what is above the shorter one is asked there alone: a local's Borrow and a parameter, each refused once, at u; the same behind a
    // chain of joins, at the relation into its last end; and in each Semantics case. `last`: x has no candidate, so y, which it bounds, has none
    // either and nobody takes it: `a` owes h, which (h and p) follows from, and not g (PLAN G3630). `held`: a Closure that captures u2 holds y as xS, so `a` owes g, where xS
    // leads: without `a outlives g` the Closure handed a borrow out as `{g}` that a does not outlive (got 77 of a freed value). `walk`: what bounds vS stands beyond a chain of such meets, s0 to s2, so the walk from vS goes through it.
    [Theory]
    [InlineData("mfin", "z@ref", "", "UnsatisfiedOriginRelation_Kd z@ref")]
    [InlineData("mfix", "a", "", "UnprovenOriginRelation_Kd a")]
    [InlineData("mfix", "a", "    a outlives q\n", "")]
    [InlineData("join", "z@ref", "", "UnsatisfiedOriginRelation_Kd m2")]
    [InlineData("join", "a", "", "UnprovenOriginRelation_Kd m2")]
    [InlineData("join", "a", "    a outlives q\n", "")]
    [InlineData("case", "a", "", "UnprovenOriginRelation_Kd a @owner|UnprovenOriginRelation_Kd a @ref")]
    [InlineData("case", "a", "    a outlives q\n", "")]
    [InlineData("last", "a", "    a outlives g\n", "UnprovenOriginRelation_Kd a")]
    [InlineData("last", "a", "    a outlives h\n", "")]
    [InlineData("held", "a", "    a outlives h\n", "UnprovenOriginRelation_Kd Option<K{s: origin xS, t: g}>")]
    [InlineData("held", "a", "    a outlives h\n    a outlives g\n", "")]
    [InlineData("walk", "a", "    a outlives h\n", "UnprovenOriginRelation_Kd a")]
    [InlineData("walk", "a", "    a outlives h\n    a outlives g\n", "")]
    public void AMeetsRelationToALongerMeetOfItsOperandsAsksNothing(string form, string source, string given, string problems)
    {
        const string Parameters = "p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32, h: ref/i32, n: i32";
        const string Premises = "    p outlives q\n";
        var program = form switch
        {
            "mfin" or "mfix" => $"{Slot}func f({Parameters}) -> i32\n{Premises}{given}    let z = 5\n    var c: D{{origin x}} = D.init(v: p)\n    var k: D{{origin y}} = D.init(v: h)\n" +
                $"    let u: ref{{x and q}}/i32 = {source}\n    let u2: ref{{x and q and y}}/i32 = u\n    return u2@follow\n",
            "join" => $"func f({Parameters}) -> ref{{q}}/i32\n{Premises}{given}    let z = 5\n    var b0 = p\n    var b1 = p\n    var b2 = p\n    let m1 = if n == 1 => b0 else => b1\n" +
                $"    let m2 = if n == 2 => m1 else => b2\n    b0 = {source}\n    return m2\n",
            "case" => $"{Slot}{G5}func k<s/T> {{origin m}} ({Parameters}, w: s{{m}}/i32) -> ref{{q}}/i32\n    s is owner or ref\n    m outlives q\n    h outlives q\n{Premises}{given}" +
                $"    var c: D{{origin y}} = D.init(v: h)\n    let t = g5<s/i32>(.Some(p), w@move)\n    let u: ref{{t and q}}/i32 = {source}\n    let u2: ref{{t and q and y}}/i32 = u\n    return u2\n",
            "held" or "walk" => $"{Slot}struct K {{origin s, origin t}}\n    s outlives t\n    public let v: ref{{s}}/i32\n    public let w: ref{{t}}/i32\n    public init(v: ref{{s}}/i32, " +
                $"w: ref{{t}}/i32)\n        self.v = v\n        self.w = w\nfunc f({Parameters}) -> ref{{g}}/i32\n    p outlives g\n{given}    var k: Option<K{{s: origin xS, t: g}}> = .None\n" +
                "    var c: Option<D{origin y}> = .None\n    let e0: Option<ref{y}/ref{xS}/i32> = .None\n    let e1: Option<ref{h}/ref{y}/i32> = .None\n" + (form == "held"
                ? $"    let u: ref{{xS and y}}/i32 = {source}\n    let u2: ref{{xS and y and p}}/i32 = u\n    let e = func [k@move, u2] () -> ref{{g}}/i32 => u2\n    return e()\n"
                : "    var d: Option<D{origin z}> = .None\n    let e2: Option<ref{z}/ref{xS}/i32> = .None\n    let e3: Option<ref{h}/ref{z}/i32> = .None\n    var o: Option<K{s: origin vS, t: xS and y}> = .None\n" +
                $"    let u: ref{{vS and p}}/i32 = {source}\n    let s0: Option<ref{{xS and y}}/i32> = .None\n    let s1: Option<ref{{xS and y and z}}/i32> = s0\n" +
                "    let s2: Option<ref{xS and y and z and p}/i32> = s1\n    let e = func [k@move, o@move, u] () -> ref{g}/i32 => u\n    return e()\n"),
            _ => $"{Slot}func f({Parameters}) -> i32\n{given}    var c: Option<D{{origin x}}> = .None\n    let e0: Option<ref{{g}}/ref{{x}}/i32> = .None\n    var k: Option<D{{origin y}}> = .None\n    let e1: Option<ref{{y}}/ref{{x}}/i32> = .None\n" +
                $"    let e2: Option<ref{{h}}/ref{{y}}/i32> = .None\n    var b: D{{origin w}} = D.init(v: p)\n    let u: ref{{x and y}}/i32 = {source}\n    let u2: ref{{x and y and w}}/i32 = u\n    return u2@follow\n",
        };
        var c = MirBuildTest.Compile(program + Main);
        Assert.Equal(problems, string.Join('|', form == "case" ? OriginsByCase(c) : Origins(c)));
    }

    // SPEC 8.15.2 ("Cases are never merged"), 15.6.5 (PLAN G3963): a Closure that carries y only where s is ref takes y's candidate g there alone, so what y's other bound
    // leads to it, `a`, owes `a outlives g` in that case, of which the case where s is owner says nothing; so too where s is a Container's, and in a getter,
    // whose cases are its Property's; then y is carried in both cases; last, that too, but y is an input's place alone where s is owner, so h there (PLAN G3630: a class of both
    // cases was judged by that one). All but the fourth handed out `a` as `{g}` (77 of a freed value), and `a outlives g` makes each valid.
    [Theory]
    [InlineData("function", "s{y}/i32", "@ref")]
    [InlineData("method", "s{y}/i32", "@ref")]
    [InlineData("getter", "s{y}/i32", "@ref")]
    [InlineData("function", "ref{y}/i32", "@owner+ref")]
    [InlineData("function", "ref{y}/i32", "@ref", "((ref{y}/i32) -> i32, s{origin y}/i32)")]
    public void ACaseThatAloneTakesARegionIsJudgedAlone(string form, string carried, string cases, string place = "D{origin y}")
    {
        List<string> At(string given)
        {
            var premises = $"    a outlives h\n    g outlives h\n{given}";
            var body = "    var c0: Option<D{origin xS}> = .None\n    var c1: Option<D{origin zS}> = .None\n    var c: Option<" + place + "> = .None\n    let b0: Option<ref{y}/ref{g}/i32> = .None\n" +
                "    let b1: Option<ref{y}/ref{xS and zS}/i32> = .None\n    let e1: Option<ref{h}/ref{y}/i32> = .None\n" +
                $"    let cc: Option<{carried}> = .None\n    let u: ref{{xS and zS}}/i32 = a\n    let e = func [cc@move] (v: ref{{y}}/i32) -> s{{g}}/i32 => v@follow@s\n    return e(u)\n";
            const string Parameters = "a: ref/i32, g: ref/i32, h: ref/i32, q: Option<s/T>) -> s{g}/i32\n";
            var program = form switch
            {
                "function" => $"func f<s/T>({Parameters}    s is owner or ref\n{premises}{body}",
                "method" => $"struct B<s/T>\n    s is owner or ref\n    public func f(self: ref/Self, {Parameters}{(premises + body).Replace("    ", "        ", StringComparison.Ordinal)}",
                _ => $"struct B<s/T> {{origin a, origin g, origin h}}\n    s is owner or ref\n{premises}    public let a: ref{{a}}/i32\n    public init(a: ref{{a}}/i32) => self.a = a\n" +
                    $"    public computed f: s{{g}}/i32\n        get(self: ref/Self)\n{body.Replace("    ", "            ", StringComparison.Ordinal).Replace("= a\n", "= self.a\n", StringComparison.Ordinal)}",
            };
            return OriginsByCase(MirBuildTest.Compile(Slot + program + Main));
        }

        string[] owed = [form == "getter" ? "self.a" : "a", "ref{y}/ref{xS and zS}/i32", "u"]; // u's value, y's other bound and the argument, each led to g by y's candidate.
        Assert.Equal(owed.Select(x => $"UnprovenOriginRelation_Kd {x} {cases}"), At(string.Empty));
        Assert.Empty(At("    a outlives g\n"));
    }

    // PLAN G1975 (SPEC 15.3.6: "Each variable's other bounds are then checked against its candidate"; 15.6.5): an inferred region on the
    // right of a relation in a meet also reaches its candidate, at the place where the value enters the meet; each program leaked a value
    // out as `{q}`, or was read as static, when a reader outside the chains (the Closure, `Owned`, the published result) took the region as
    // its candidate, and each twin's premise makes it valid. The meet: written at a Closure's parameter (meetarg), with a chain end g
    // beside the candidate (gend), over a region the Closure carries in turn (turnc), reached through a source variable (srcvar), of two
    // regions (two), a `let` region's published value (letmeet), a `var` slot that a Type fixes at the meet (eq), over a call's region (callu), an invariant
    // region (inv), in one Semantics case alone (casep, casevar); read by an inferred result (pub). Where nothing
    // reads the region outside the body the rule is the same (noread; carry, where the Closure is written after the relation), so a line's
    // validity does not depend on a later Closure (carrynest: one that reads a value alone); nor on where the meet is written: a method's
    // parameter (push, pushcap), a join under a `let` name (join), a parameter's invariant slot (puteq). An operand that only the meet
    // names, its one bound `static`, gives it too (stat2, stat2two); a candidate is read in turn (deep), through a ring of two regions
    // (ring); and it is an operand's alone, so a local that the operand also bounds adds no choice, and no record, of its own candidate
    // (ladder, ladder2). A call's open region that a `let` holds is read outside the body as the meet of its call's bounds, and so here:
    // beside a waiting argument (mn, whose meet only its call forms; none; arg, which the waiting argument bounds too), and beside an
    // argument that bounds it in one Semantics case alone (the rows on g5), read by a Closure, through a second call, by a `let`, by
    // `Owned` and by a published result, its callee called by value, with two such arguments, through a clause, and over another call's
    // region. So is one that a `var` holds, which no declaration fixes, as the candidate (p and that region) names it (the rows with
    // `var t`: no reader, a Closure, a published result, and a bound that a later use gives), and one that a region read by its
    // lower bound names (the rows on Lower, the last of them over two such regions, and `inner`'s, whose header reads k before its
    // variance is known; PLAN G1973): j1's region, which t's `let` fixes, takes no later bound through t's solution (SPEC 15.3.6,
    // O-747 (A)), so k keeps its value y in the Closure and each Lower row's premise twin holds there. Where t's evidence is `static` (the
    // rows on w), j1's region is its own solution, which the `let` fixes, and the walk for k's lower ends ends there as at a region
    // fixed at its call (O-751 (a)): k is `static` in the Closure, read by `let u`, with an invariant holder, both arguments evidence,
    // through a call's candidate, by a nested Closure, at the Closure's parameter and through a `let` chain; each `-i` has its one record at
    // q. Where t's call is bounded by a `var` whose pair slot exists where s is ref alone (the rows on g5 with lv: one or two pair
    // binders, `let u`, a nested Closure, the Closure's parameter), the owner case's meet has no such operand (SPEC 8.15.2, 15.6.5;
    // O-751 (a)): k is y there and (y and m) where s is ref. A region that a candidate names
    // gives its own candidate and not its ends g and h besides (sib).
    // A holder's region equal to such a call's region, read by a Closure, gives that call's bounds: a `var` holder's region at the owner
    // argument (G2033's a-lm-w-i; a-lm-v its twin), and a call's open region met with q there (a-cr3-i; a-cr2-v's premise). A `var`
    // holder's region read by a Closure whose written result is a meet gives its candidate k too (cap, PLAN G2034: n outlives (k and q),
    // O-728 (A)); beside a region with no candidate, whose ends well-formedness gives, the choice is (those ends, the other's candidate)
    // (mix-clo: a outlives (g and p)). A Closure whose inferred result is the value (`return u`) also has the record at `u` (`at`: the
    // records' sites, split at `|`, each with the Semantics cases that have it where the body has several), the same failure found again (SPEC 23.1.2; DECISIONS Q13); on g5's region, which the Closure's own
    // call opens (RS-F4), `= n`'s record alone, as on dev.
    [Theory]
    [InlineData(Inferred + Carried + "    return d(a)\n", "a", "a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32) -> ref{q}/i32\n    p outlives q\n    p outlives g\n    a outlives g\n#    var c: D{origin x} = D.init(v: p)\n    let e: ref{g}/i32 = c.v\n" + Carried + "    return d(a)\n", "a", "a outlives q")]
    [InlineData(Inferred + "    var b: D{origin y} = D.init(v: c.v)\n    let d = func [b@move] (w: ref{x and q}/i32) -> ref{q}/i32 => w\n    return d(a)\n", "a", "a outlives q")]
    [InlineData(Inferred + Carried + "    var r = a\n    return d(r)\n", "r", "a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32, r: ref/i32) -> ref{q}/i32\n    p outlives q\n    r outlives q\n#    var c: D{origin x} = D.init(v: p)\n    var h: D{origin y} = D.init(v: r)\n    let d = func [c@move, h@move] (w: ref{x and y}/i32) -> ref{q}/i32 => w\n    return d(a)\n", "a", "a outlives p")]
    [InlineData(Both + Inferred + "    let k: D{origin y} = D.init(v: both(c.v, q))\n    let u: ref{y}/i32 = a\n    let g = func [u] () -> ref{q}/i32 => u\n    return g()\n", "a", "a outlives q")]
    [InlineData(LocalOriginClauseTest.EqlType + Both + Inferred + "    var k: (D{origin y}, Option<Eql{a: y, b: x and q}>) = (D.init(v: both(c.v, q)), .None)\n    k.0 = D.init(v: a)\n    let d = func [k@move] () -> ref{q}/i32 => k.0.v\n    return d()\n", "D.init(v: a)", "a outlives q")]
    [InlineData("func two {origin u} (x: Option<ref{u}/i32>, y: Option<ref{u}/i32>) -> ref{u}/i32 => $abort(\"no\")\n" + Inferred + "    var t = two(.Some(c.v), .Some(q))\n    let d = func [t] (w: ref{t and q}/i32) -> ref{q}/i32 => w\n    return d(a)\n", "a", "a outlives q")]
    [InlineData("struct Cell {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func set(self: uniq/Self, w: ref{s}/i32) => self.v = w\nfunc f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref{q}/i32\n    p outlives q\n#    var c: Cell{origin x} = Cell.init(v: p)\n    c.set(p)\n" + Carried + "    return d(a)\n", "a", "a outlives q")]
    [InlineData(Slot + "func f<t/U>(p: ref/i32, q: ref/i32, a: ref/i32, e: Option<t{q}/t{a}/i32>) -> ref{q}/i32\n    t is owner or ref\n    p outlives q\n#    var c: D{origin x} = D.init(v: p)\n" + Carried + "    return d(a)\n", "a", "t is ref")]
    [InlineData(CaseBounds, "a", "a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref{q}/i32\n    p outlives q\n#    let h = func [p, q, a] ()\n        var c: D{origin x} = D.init(v: p)\n        let u: ref{x and q}/i32 = a\n        return u\n    return h()\n", "a|u", "a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n#    var c: D{origin x} = D.init(v: p)\n    let u: ref{x and q}/i32 = a\n    return u@follow\n", "a", "a outlives p", "a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n#    var c: D{origin x} = D.init(v: p)\n    let u: ref{x and q}/i32 = a\n    let d = func [c@move] () -> i32 => c.v@follow\n    return d() + u@follow\n", "a", "a outlives p", "a outlives q")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n#    var h = Merge.init(l: p, r: q)\n    h.push(a)\n    return h.last@follow\n", "a", "a outlives p", "a outlives q")]
    [InlineData(Slot + "func f(z: ref{static}/i32, q: ref/i32, a: ref/i32) -> ref{q}/i32\n#    var c: D{origin x} = D.init(v: z)\n" + Carried + "    return d(a)\n", "a", "a outlives q")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref{q}/i32\n    p outlives q\n#    var r = p\n    var s = r\n    var t = s\n    let d = func [t] (w: ref{t and q}/i32) -> ref{q}/i32 => w\n    return d(a)\n", "a", "a outlives q")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32, b: ref/i32) -> ref{q}/i32\n    p outlives q\n    b outlives q\n#    var r1 = p\n    var r2 = b\n    r2 = r1\n    r1 = r2\n    let d = func [r1] (w: ref{r1 and q}/i32) -> ref{q}/i32 => w\n    return d(a)\n", "a", "a outlives q")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32, b: ref/i32) -> ref{q}/i32\n    p outlives q\n#    var r = p\n    var s = r\n    s = b\n    let d = func [r] (w: ref{r and q}/i32) -> ref{q}/i32 => w\n    let n = s@follow\n    return d(a)\n", "a", "a outlives q")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32) -> ref{g}/i32\n    p outlives g\n    q outlives g\n#    var h = Merge.init(l: p, r: q)\n    h.push(a)\n    let d = func [h@move] () -> ref{g}/i32 => h.last\n    return d()\n", "a", "a outlives p", "a outlives q")]
    [InlineData(Slot + "func f(z: ref{static}/i32, q: ref/i32, a: ref/i32) -> ref{q}/i32\n#    var c: D{origin x} = D.init(v: z)\n    var b: D{origin y} = D.init(v: z)\n    let d = func [c@move, b@move] (w: ref{x and y}/i32) -> ref{q}/i32 => w\n    return d(a)\n", "a", "a outlives static")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32) -> i32\n#    var r1 = p\n    var r2 = r1\n    r2 = b\n    var r3 = r2\n    r3 = c\n    let u: ref{r1 and q}/i32 = a\n    return u@follow + r3@follow\n", "a", "a outlives q", "a outlives p")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32, c: bool) -> i32\n#    var r = p\n    let t = if c => r else => q\n    let e = func [] (w: ref{t}/i32) -> i32 => w@follow\n    return e(a)\n", "a", "a outlives p", "a outlives q")]
    [InlineData("func put {origin a, origin b} (out: uniq/ref{a and b}/i32, x: ref{a}/i32, y: ref{b}/i32) => out@follow = x\nfunc f(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n#    var o = r\n    var x1 = p\n    var y1 = q\n    put(o@uniq, x1, y1)\n    return o@follow\n", "o@uniq", "r outlives p", "r outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n#    var c: D{origin x} = D.init(v: p)\n    let d = func [c@move] (w: ref{x and q}/i32) -> i32 => w@follow\n    return d(a)\n", "a", "a outlives p")]
    [InlineData(First + "func mn {origin q} (a: ref{q}/i32, b: ref{q}/i32) -> ref{q}/i32 => a\nfunc f(p: ref/i32, r: ref/i32, n: ref/i32) -> ref{r}/i32\n    p outlives r\n#    let t = j1(p, .None)\n    let w = mn(t, r)\n    let u: ref{w}/i32 = n\n    let g = func [u] () -> ref{r}/i32 => u\n    return g()\n", "n", "n outlives r")]
    [InlineData(First + "func f(p: ref/i32, r: ref/i32, n: ref/i32) -> ref{r}/i32\n    p outlives r\n#    let t = j1(p, .None)\n" + CarriedCall, "n", "n outlives r")]
    [InlineData(First + "func f(p: ref/i32, d: ref/i32, r: ref/i32, n: ref/i32) -> ref{r}/i32\n    p outlives r\n    d outlives r\n#    let t = j1(p, .Some(d))\n" + CarriedCall, "n", "n outlives r", "n outlives d")]
    [InlineData(Paired + CarriedCall, "n @owner|n @ref", "n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData("func mn {origin q} (a: ref{q}/i32, b: ref{q}/i32) -> ref{q}/i32 => a\n" + Paired + "    let w = mn(t, r)\n    let u: ref{w}/i32 = n\n    let g = func [u] () -> ref{r}/i32 => u\n    return g()\n", "n @owner|n @ref", "n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData(Paired + "    let u: ref{t and r}/i32 = n\n    let g = func [u] () -> ref{r}/i32 => u\n    return g()\n", "n @owner|n @ref", "n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData(G5 + "func own<A is Owned>(x: A) -> i32\n    return 0\nfunc k<s/T>(p: ref{static}/i32, z: s{static}/i32, z2: s{static}/i32, n: ref/i32) -> i32\n    s is owner or ref\n#    let t = g5<s/i32>(.Some(p), z@move)\n    let t2 = g5<s/i32>(.Some(p), z2@move)\n    let u: ref{t and t2}/i32 = n\n    return own(u)\n", "n", "n outlives static")]
    [InlineData(G5 + "func k<s/T> {origin m} (p: ref/i32, z: s{m}/i32, n: ref/i32, r: ref/i32) -> ref{r}/i32\n    s is owner or ref\n    m outlives r\n    p outlives r\n#    let f = func [p, r, n] (x2: s{m}/i32)\n        let t = g5<s/i32>(.Some(p), x2@move)\n        let u: ref{t and r}/i32 = n\n        return u\n    return f(z@move)\n", "n @owner|n @ref", "n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData(G5 + "func k<s/T> {origin m} (p: ref/i32, z: s{m}/i32, n: ref/i32, r: ref/i32) -> ref{r}/i32\n    s is owner or ref\n    m outlives r\n    p outlives r\n#    let g = g5<s/i32>\n    let t = g(.Some(p), z@move)\n" + CarriedCall, "n @owner|n @ref", "n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData("func p2w<s1/U1, s2/U2> {origin q} (x: Option<ref{q}/i32>, a: s1{q}/U1, b: s2{q}/U2) -> ref{q}/i32\n    s1 is owner or ref\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T, u/V> {origin m, origin o} (p: ref/i32, z: s{m}/i32, y: u{o}/i32, n: ref/i32, r: ref/i32) -> ref{r}/i32\n    s is owner or ref\n    u is owner or ref\n    m outlives r\n    o outlives r\n    p outlives r\n#    let t = p2w<s/i32, u/i32>(.Some(p), z@move, y@move)\n" + CarriedCall, "n @owner,owner|n @owner,ref|n @ref,owner|n @ref,ref", "n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p, met with o where u is a borrow and with m where s is
    [InlineData("func gc<s2/U> {origin q, origin r} (x: Option<ref{q}/i32>, y: s2{q}/U) -> ref{r}/i32\n    s2 is owner or ref\n    q outlives r\n    return $abort(\"no\")\nfunc k<s/T> {origin m} (p: ref/i32, z: s{m}/i32, n: ref/i32, r: ref/i32) -> ref{r}/i32\n    s is owner or ref\n    m outlives r\n    p outlives r\n#    let t = gc<s/i32>(.Some(p), z@move)\n" + CarriedCall, "n @owner|n @ref", "n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow, through gc's r
    // w-chain since RS-7f c1b-3 commit 2 (C): p1's q, bounded only where u is ref, opens, so where u is owner a's region has no bound and
    // the Closure reads t as r-none does: one more record, at w (Q13, counted). Its twin with `n outlives r` alone is I too (M's
    // ruling 1, artifacts/units/rs-7/c1b3/read-m/m-ruling-h2.md; 8.1.2, 15.3.6, 15.6.5, 8.15.2): where u is owner `(t and r) outlives r` at
    // w meets a fixed Origin with no premise. The valid twin has the slot in every case (`u is ref`; b/p/mo-wchain-ref-v, labelled 22:08).
    [InlineData(G5 + "func p1<s1/U1> {origin q} (a: s1{q}/U1) -> ref{q}/i32\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T, u/V> {origin m, origin o} (z: s{m}/i32, y: u{o}/i32, n: ref/i32, r: ref/i32) -> ref{r}/i32\n    s is owner or ref\n    u is owner or ref\n    m outlives r\n    o outlives r\n#    let a = p1<u/i32>(y@move)\n    let t = g5<s/i32>(.Some(a), z@move)\n" + CarriedCall, "n @owner,ref|n @ref,owner|n @ref,ref|w @owner,owner", "u is ref\n    n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is o where u is a borrow, met with m where s is; where u is owner a has no candidate and gives nothing (SPEC 15.3.6), so t is m, and nothing where s is owner too: w
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> i32\n#    var t = j1(p, .None)\n    let u: ref{t and q}/i32 = n\n    return u@follow\n", "n", "n outlives q")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref{q}/i32\n    p outlives q\n#    var t = j1(p, .None)\n    let d = func [t] (w: ref{t and q}/i32) -> ref{q}/i32 => w\n    return d(n)\n", "n", "n outlives q")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref{q}/i32\n    p outlives q\n#    let h = func [p, q, n] ()\n        var t = j1(p, .None)\n        let u: ref{t and q}/i32 = n\n        return u\n    return h()\n", "n|u", "n outlives q")]
    [InlineData("struct C {origin s}\n    public var v: Option<ref{s}/i32>\n    public init() => self.v = .None\nfunc mc {origin q} () -> C{q} => C.init()\nfunc f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref{q}/i32\n    p outlives q\n#    let h = func [p, q, n] ()\n        var t = mc()\n        let z: ref{t.s}/i32 = p\n        let u: ref{t.s and q}/i32 = n\n        return u\n    return h()\n", "n|u", "n outlives q")] // SPEC 15.8.2 (DECISIONS Q110): the Origin of mc's call has no value and is no source beside p, so n is asked for (p and q) alone
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32) -> ref{y}/i32\n#    let t = j1(y, .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q", "q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32) -> ref{y}/i32\n#    let t = j1(y, .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let e = func [g@move] (w: ref{k and y}/i32) -> ref{y}/i32 => w\n    return e(q)\n", "q", "q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32) -> ref{y}/i32\n#    let t = j1(y, .None)\n    var h: Option<D{origin j}> = .None\n    let b0: Option<ref{t}/ref{j}/i32> = .None\n    var g: Option<D{origin k}> = .None\n    let b1: Option<ref{j}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, h@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q", "q outlives y")]
    [InlineData(First + Slot + "func mid(q: ref/i32, y: ref/i32) -> ref{y}/i32\n#    let t = j1(y, .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q|u")] // SPEC 15.3.5, 15.3.6, 15.6.5: D's s is covariant, so k has the lower bound t alone, no candidate, and in e is a fixed Origin with no premise: `k outlives y` is Unknown at u.
    [InlineData(First + Slot + "func mid(q: ref/i32, y: ref/i32) -> ref{y}/i32\n    q outlives y\n    let t = j1(y, .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "u")] // Its twin with `q outlives y`: the record at u alone, by the same sentences.
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref{static}/i32) -> ref{y}/i32\n#    let t = j1(w, .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q", "q outlives y")]
    [InlineData(First + "struct D {origin s}\n    public let v: ref{s}/i32\n    public let call: (ref{s}/i32) -> i32\n    public init(v: ref{s}/i32, call: (ref{s}/i32) -> i32)\n        self.v = v\n        self.call = call@move\nfunc mid(q: ref/i32, y: ref/i32, w: ref{static}/i32) -> ref{y}/i32\n#    let t = j1(w, .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q", "q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref{static}/i32) -> ref{y}/i32\n#    let t = j1(w, .Some(w))\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q", "q outlives y")]
    [InlineData(First + Lower + "func mk(x: ref/i32) -> ref{x}/i32 => x\nfunc mid(q: ref/i32, y: ref/i32, w: ref{static}/i32) -> ref{y}/i32\n#    let t = j1(mk(w), .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q", "q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref{static}/i32) -> ref{y}/i32\n#    let t = j1(w, .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32\n        let e2 = func [u] () -> ref{y}/i32 => u\n        return e2()\n    return e()\n", "q", "q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref{static}/i32) -> ref{y}/i32\n#    let t = j1(w, .None)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let e = func [g@move] (v: ref{k and y}/i32) -> ref{y}/i32 => v\n    return e(q)\n", "q", "q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref{static}/i32) -> ref{y}/i32\n#    let t0 = j1(w, .None)\n    let t = t0\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q", "q outlives y")]
    [InlineData(G5 + Lower + "func mid<s/T> {origin m} (q: ref/i32, y: ref/i32, z: s{m}/i32) -> ref{y}/i32\n    s is owner or ref\n    m outlives y\n#    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(y), lv@move)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q @owner|q @ref", "q outlives y")] // SPEC 8.15.2, "Cases are never merged": k is y where s is owner, (y and m) where it is a borrow
    [InlineData(G5 + Lower + "func mid<s/T, r/U> {origin m} (q: ref/i32, y: ref/i32, z: s{m}/i32, x: r/i32) -> ref{y}/i32\n    s is owner or ref\n    r is owner or ref\n    m outlives y\n#    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(y), lv@move)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32 => u\n    return e()\n", "q @owner,owner+owner,ref|q @ref,owner+ref,ref", "q outlives y")] // SPEC 8.15.2, "Cases are never merged": k is y, met with m where s is a borrow; r has no part in it
    [InlineData(G5 + Lower + "func mid<s/T> {origin m} (q: ref/i32, y: ref/i32, z: s{m}/i32) -> ref{y}/i32\n    s is owner or ref\n    m outlives y\n#    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(y), lv@move)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let u: ref{k and y}/i32 = q\n    let e = func [g@move, u] () -> ref{y}/i32\n        let e2 = func [u] () -> ref{y}/i32 => u\n        return e2()\n    return e()\n", "q @owner|q @ref", "q outlives y")] // SPEC 8.15.2, "Cases are never merged": k is y where s is owner, (y and m) where it is a borrow
    [InlineData(G5 + Lower + "func mid<s/T> {origin m} (q: ref/i32, y: ref/i32, z: s{m}/i32) -> ref{y}/i32\n    s is owner or ref\n    m outlives y\n#    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(y), lv@move)\n    var g: Option<D{origin k}> = .None\n    let b0: Option<ref{t}/ref{k}/i32> = .None\n    let e = func [g@move] (v: ref{k and y}/i32) -> ref{y}/i32 => v\n    return e(q)\n", "q @owner|q @ref", "q outlives y")] // SPEC 8.15.2, "Cases are never merged": k is y where s is owner, (y and m) where it is a borrow
    [InlineData("func f(p: ref/i32, q: ref/i32, b: ref/i32, g: ref/i32, h: ref/i32, a: ref/i32) -> ref{g}/i32\n    b outlives g\n    b outlives h\n#    var s = b\n    var r = p\n    r = s\n    let e: ref{h}/i32 = s\n    let u: ref{r and q}/i32 = a\n    return s\n", "a", "a outlives q", "a outlives b")]
    [InlineData(EqualMk + "func f<t/U>(p: ref/i32, q: ref/i32, m: ref/i32) -> ref{q}/i32\n    t is owner\n    p outlives q\n#    var h: D{origin y} = D.init(p)\n    let x: Option<t{y}/i32> = .None\n    let c: D{origin z} = mk(p, x@move)\n    let w: ref{z}/i32 = m\n    let g = func [w] () -> ref{q}/i32 => w\n    return g()\n", "m", "m outlives p")]
    [InlineData(EqualMk + First + "func mn {origin q} (a: ref{q}/i32, b: ref{q}/i32) -> ref{q}/i32 => a\nfunc f<t/U>(p: ref/i32, q: ref/i32, m: ref/i32) -> ref{q}/i32\n    t is owner\n    p outlives q\n#    let k = j1(p, .None)\n    let w2 = mn(k, q)\n    let x: Option<t{w2}/i32> = .None\n    let c: D{origin z} = mk(p, x@move)\n    let w: ref{z}/i32 = m\n    let g = func [w] () -> ref{q}/i32 => w\n    return g()\n", "m", "m outlives p")]
    [InlineData("struct H {origin a}\n    public var x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc f(n: ref/i32, k: ref/i32, q: ref/i32) -> ref{k and q}/i32\n#    var t = H.init(k)\n    let u: ref{t.a and q}/i32 = n\n    let g = func [u] () -> ref{k and q}/i32 => u\n    return g()\n", "n", "n outlives k")]
    [InlineData("struct D {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nstruct E {origin s}\n    public var o: Option<ref{s}/i32>\n    public init() => self.o = .None\nfunc f(p: ref/i32, g: ref/i32, a: ref/i32) -> ref{g}/i32\n    p outlives g\n#    var y = D.init(v: p)\n    var x = E.init()\n    let e: Option<ref{g}/ref{x.s}/i32> = .None\n    let d = func [x@move, y@move] (w: ref{x.s and y.s}/i32) -> ref{x.s and g}/i32 => w\n    return d(a)\n", "a", "a outlives g")]
    public void AMeetsInferredOperandReachesItsCandidate(string source, string at, params string[] twins)
    {
        var c = MirBuildTest.Compile(source.Replace("#", string.Empty, StringComparison.Ordinal) + Main);
        Assert.Equal([.. at.Split('|').Select(static x => $"UnprovenOriginRelation_Kd {x}")], at.Contains(" @", StringComparison.Ordinal) ? OriginsByCase(c) : Origins(c));
        Assert.All(twins, x => Assert.Empty(Origins(MirBuildTest.Compile(source.Replace("#", $"    {x}\n", StringComparison.Ordinal) + Main))));
    }

    // SPEC 15.3.6 ("equal and solved as one"; PLAN G3984): y and w bound each other, so whether their upper bounds give them a candidate is asked of xS, the one from outside,
    // which has none, and both read h: the Closure handed `a` out as `{g}` (77 of a freed value for 41). In `case` they read h where s is ref alone, and xS, which leads to g, where s is owner
    // (PLAN G3630). `down`: a Closure's
    // `{y}` leads to `{h}`, which was refused.
    [Theory]
    [InlineData("one", "", "UnprovenOriginRelation_Kd u")]
    [InlineData("one", "    h outlives g\n", "")]
    [InlineData("case", "", "UnprovenOriginRelation_Kd Option<K{s: origin xS, t: g}> @owner|UnprovenOriginRelation_Kd u @ref")]
    [InlineData("case", "    h outlives g\n", "")]
    [InlineData("down", "", "")]
    public void ACycleReadsTheSideThatItsBoundsFromOutsideGive(string form, string given, string problems)
    {
        var program = Slot + "struct K {origin s, origin t}\n    s outlives t\n    public let v: ref{s}/i32\n    public let w: ref{t}/i32\n    public init(v: ref{s}/i32, w: ref{t}/i32)\n" +
            $"        self.v = v\n        self.w = w\nfunc f<s/T>(a: ref/i32, g: ref/i32, h: ref/i32, q: Option<s/T>) -> ref{{g}}/i32\n    s is owner or ref\n    a outlives h\n{given}" +
            $"    var k: Option<K{{s: origin xS, t: g}}> = .None\n    var cy: Option<{(form == "case" ? "(D{origin y}, (s{y}/i32) -> i32)" : "uniq/ref{origin y}/i32")}> = .None\n    var cw: Option<D{{origin w}}> = .None\n" +
            "    let e0: Option<ref{h}/ref{y}/i32> = .None\n    let e1: Option<ref{y}/ref{xS}/i32> = .None\n    let e2: Option<ref{y}/ref{w}/i32> = .None\n    let e3: Option<ref{w}/ref{y}/i32> = .None\n" +
            (form == "down" ? "    let e = func [cw@move] (v: ref{y}/i32) -> ref{h}/i32 => v\n    return g\n" : "    let u: ref{y and xS}/i32 = a\n    let e = func [k@move, u] () -> ref{g}/i32 => u\n    return e()\n");
        var c = MirBuildTest.Compile(program + Main);
        Assert.Equal(problems, string.Join('|', form == "case" ? OriginsByCase(c) : Origins(c)));
    }

    // SPEC 15.6.5 ("A region outlives its candidate ... where a Closure captures a value whose Type carries the region"), 15.3.6 ("No candidate": as if what its bounds form were its candidate; PLAN G3630):
    // a Closure that captures a value at y reads y as xS, so `a`, let into (y and xS), must outlive what xS leads to. Nothing asked it where that read left one operand, and the Closure handed `a` out as
    // `{g}` (77 of a freed value for 41): `value` by its parameter, `capture` by u, `case` where s is ref, `side` where y, taken in each case,
    // is read as xS where s is ref alone. Nobody takes y in `none`, nor in `free`, where y has a place in one case alone and two such bounds.
    [Theory]
    [InlineData("value", "", "UnprovenOriginRelation_Kd Option<K{s: origin xS, t: g}>")]
    [InlineData("value", "    a outlives g\n", "")]
    [InlineData("capture", "", "UnprovenOriginRelation_Kd Option<K{s: origin xS, t: g}>")]
    [InlineData("capture", "    a outlives g\n", "")]
    [InlineData("case", "", "UnprovenOriginRelation_Kd Option<K{s: origin xS, t: g}> @ref")]
    [InlineData("case", "    a outlives g\n", "")]
    [InlineData("side", "", "UnprovenOriginRelation_Kd a @ref")]
    [InlineData("side", "    a outlives m\n", "")]
    [InlineData("none", "", "")]
    [InlineData("free", "", "")]
    public void AMeetOwesTheEndsOfAnOperandThatAClosureTakes(string form, string given, string problems)
    {
        var layer = form is "case" or "side" ? "s" : "ref";
        var program = "struct K {origin s, origin t}\n    s outlives t\n    public let v: ref{s}/i32\n    public let w: ref{t}/i32\n    public init(v: ref{s}/i32, w: ref{t}/i32)\n        self.v = v\n        self.w = w\n" +
            $"func f<s/T>(a: ref/i32, g: ref/i32, h: ref/i32, m: ref/i32, q: Option<s/T>) -> {layer}{{g}}/i32\n    s is owner or ref\n    a outlives h\n    m outlives g\n    m outlives h\n{given}" +
            $"    var k: {(form == "side" ? "K{s: origin xS, t: g} = K.init(v: m, w: g)" : "Option<K{s: origin xS, t: g}> = .None")}\n" +
            $"    var cy: Option<{(form == "side" ? "((ref{y}/i32) -> i32, s{origin y}/i32)" : form == "free" ? "s{origin y}/i32" : "ref{origin y}/i32")}> = .None\n    let e0: Option<ref{{y}}/ref{{xS}}/i32> = .None\n    let e1: Option<ref{{h}}/ref{{y}}/i32> = .None\n    let u: ref{{y and xS}}/i32 = a\n" +
            (form is "none" or "free" ? "    var k2: Option<K{s: origin zS, t: g}> = .None\n    let e2: Option<ref{y}/ref{zS}/i32> = .None\n    return g\n" :
                $"    let cc: Option<{(form == "case" ? "s" : "ref")}{{y}}/i32> = .None\n    let e = func [k@move, cc@move{(form == "capture" ? ", u] () -> ref{g}/i32 => u\n    return e()" : $"] (v: ref{{y and xS}}/i32) -> {layer}{{g}}/i32 => v{(layer == "s" ? "@follow@s" : string.Empty)}\n    return e(u)")}\n");
        var c = MirBuildTest.Compile(program + Main);
        Assert.Equal(problems, string.Join('|', layer == "s" ? OriginsByCase(c) : Origins(c)));
    }

    // SPEC 15.3.6 ("In a meet that is an upper bound, such an operand gives nothing as well: the other operands give the candidate"), 8.15.2: x0 is (a and wb) where s is a borrow and wb where not, so wy
    // needs `wy outlives wb` in every case. meet-ref: a borrow of wy's own Origin at a gives `wy outlives a` where s is a borrow. Labels, blind: .88, .90 / .90 (1225-m-rc).
    [Theory]
    [InlineData("meet-i", "", "    wy outlives a\n", "UnprovenOriginRelation_Kd: let g: Option<ref{t}/i32> = .Some(wy)")]
    [InlineData("meet-ref-v", ", wm: Option<s{a}/ref{wy}/i32>", "    wy outlives wb\n", "")]
    [InlineData("meet-ref-i", ", wm: Option<s{a}/ref{wy}/i32>", "", "UnprovenOriginRelation_Kd: let g: Option<ref{t}/i32> = .Some(wy)")]
    public void AMeetWithAnOperandWithoutACandidateIsTheOthers(string form, string input, string given, string records)
    {
        var program = "func pick<s2/U> {origin a0, origin x0} (wa: s2{a0}/U, wb: ref/i32) -> ref{x0}/i32\n    s2 is owner or ref\n    (a0 and wb) outlives x0\n    return $abort(\"no\")\nfunc f<s/T> {origin a} (wa: s{a}/i32" + input + ", wb: ref/i32, wy: ref/i32) -> i32\n    s is owner or ref\n" +
            given + "    let t = pick(wa@move, wb)\n" + CallOriginRelationTest.SomeWy + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // An operand that the premises prove `static` leaves the meet before the meet is judged (SPEC 15.2.2, 15.2.3; F's ruling 19): q has
    // `q outlives static`, so q equals `static`, (t and q) is t and (x and q) is x, and `= n` bounds that region (no meet on
    // the right), whose candidate then holds n. Read by `Owned` (j1 and D with keep), the use keep(u) is not proven: Binding's
    // UnprovenConstraint_Kd there, never an Origin relation failure (15.2.3); read as its candidate by a Closure (j1clo, dclo) or published
    // by an inferred result (j1pub), the relation to p is MIR's record; read by nothing outside the body (j1nk, dnk), the program is valid.
    // Every record is read, Binding's and MIR's (`records`: code and line:column, split at ` | `); each twin's premise makes it valid.
    [Theory]
    [InlineData(First + "func keep<T is Owned>(v: T) -> i32\n    return 0\nfunc f(p: ref/i32, q: ref/i32, n: ref/i32) -> i32\n    p outlives static\n    q outlives static\n#    var t = j1(p, .None)\n    let u: ref{t and q}/i32 = n\n    return keep(u)\n", "UnprovenConstraint_Kd 9:12", "n outlives static")]
    [InlineData(Slot + "func keep<T is Owned>(v: T) -> i32\n    return 0\nfunc f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n    p outlives static\n    q outlives static\n#    var c: D{origin x} = D.init(v: p)\n    let u: ref{x and q}/i32 = a\n    return keep(u)\n", "UnprovenConstraint_Kd 11:12", "a outlives static")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref{p}/i32\n    p outlives static\n    q outlives static\n#    var t = j1(p, .None)\n    let u: ref{t and q}/i32 = n\n    let g = func [u] () -> ref{p}/i32 => u\n    return g()\n", "UnprovenOriginRelation_Kd 7:42", "n outlives p")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref{p}/i32\n    p outlives static\n    q outlives static\n#    var c: D{origin x} = D.init(v: p)\n    let d = func [c@move] (w: ref{x and q}/i32) -> ref{p}/i32 => w\n    return d(a)\n", "UnprovenOriginRelation_Kd 8:66", "a outlives p")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref{p}/i32\n    p outlives static\n    q outlives static\n#    var t = j1(p, .None)\n    let u: ref{t and q}/i32 = n\n    let g = func [u] () => u\n    return g()\n", "UnprovenOriginRelation_Kd 8:12", "n outlives p")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> i32\n    p outlives static\n    q outlives static\n    var t = j1(p, .None)\n    let u: ref{t and q}/i32 = n\n    return u@follow\n", "")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n    p outlives static\n    q outlives static\n    var c: D{origin x} = D.init(v: p)\n    let u: ref{x and q}/i32 = a\n    return u@follow\n", "")]
    public void AnOperandThePremisesProveStaticLeavesTheMeet(string source, string records, params string[] twins)
    {
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source.Replace("#", string.Empty, StringComparison.Ordinal) + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));
        Assert.All(twins, x => Assert.Empty(DiagnosticCorpus.LocatedRecords(source.Replace("#", $"    {x}\n", StringComparison.Ordinal) + Main)));
    }

    // The candidate is the region's value and no more (SPEC 15.3.6, 15.3.3): the meet of all its bounds, one node, where a is one of them
    // (TwoBounds); the meet on the right records no bound, so x stays p and c.v outlives p where a outlives q alone (cand-v); and what
    // the region itself outlives holds by its candidate (selfturn-v, r's value within x). A candidate that is or holds a local's borrow
    // gives no choice (pushfin, pushmix), one that holds a gives a (pusha), one slot takes a later value as its bound (push1loc), as the
    // exclusive borrow of a join's local does (letuniq), and a well-formedness relation whose shorter end is the meet of a call's result holds
    // (wf, wfarr); a call's open region whose one bound is a local's borrow gives no choice either (callfin).
    [Theory]
    [InlineData(TwoBounds)]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref{p}/i32\n    p outlives q\n    a outlives q\n    var c: D{origin x} = D.init(v: p)\n    let d = func [c@move] (w: ref{x and q}/i32) -> ref{p}/i32 => c.v\n    return d(a)\n")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    p outlives q\n    var c: D{origin x} = D.init(v: p)\n    var r = c.v\n" + Carried + "    return d(r)\n")]
    [InlineData(Merge + "func f() -> i32\n    let m: i32 = 1\n    let n: i32 = 2\n    var h = Merge.init(l: m@ref, r: m@ref)\n    h.push(n@ref)\n    return h.last@follow\n")]
    [InlineData(Merge + "func f(p: ref/i32) -> i32\n    let m: i32 = 1\n    let n: i32 = 2\n    var h = Merge.init(l: p, r: m@ref)\n    h.push(n@ref)\n    return h.last@follow\n")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n    var h = Merge.init(l: p, r: q)\n    h = Merge.init(l: a, r: q)\n    h.push(a)\n    return h.last@follow\n")]
    [InlineData(Slot + "func pick2<T>(x: ref/T, y: ref/T) -> ref{x and y}/T => x\nfunc f(bx: ref/D, by: ref/D) -> i32\n    var m1 = bx\n    var m2 = by\n    let t = pick2(m1, m2)\n    return t@follow.v@follow\n")]
    [InlineData("struct Cell {origin s}\n    public var v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func set(self: uniq/Self, w: ref{s}/i32) => self.v = w\nfunc f(p: ref/i32) -> i32\n    let n: i32 = 1\n    var h = Cell.init(v: p)\n    h.set(n@ref)\n    return h.v@follow\n")]
    [InlineData("func both(a: ref/i32, b: ref/i32) -> ref{a and b}/i32 => a\nfunc f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n    var r = p\n    var slot = both(r, q)\n    let w = slot@uniq\n    w@follow = a\n    return slot@follow\n")]
    [InlineData("func pick2<T>(x: ref/T, y: ref/T) -> ref{x and y}/T => x\nfunc f {origin s, origin t} (xs: ref/Array<ref{s}/i32>, ys: ref/Array<ref{t}/i32>) -> i32\n    s outlives xs\n    t outlives ys\n    var m1 = xs\n    var m2 = ys\n    var t = pick2(m1, m2)\n    t = m2\n    return t@follow.length@i32\n")]
    [InlineData(First + "func f(r: ref/i32, n: ref/i32) -> i32\n    let one: i32 = 1\n    let t = j1(one@ref, .None)\n    let u: ref{t and r}/i32 = n\n    return u@follow\n")]
    public void ACandidateIsNoBoundOfItsRegion(string source)
        => Assert.Empty(Origins(MirBuildTest.Compile(source + Main)));

    // The nested-body limit (U3-design.md's N4): an enclosing body's call region is Fixed in a Closure's body, where only the enclosing
    // body's rows decide it, so a failing chain with such an end is the located Unsupported_Kd at the chain's site: Refuted at a target
    // region (a literal's Borrow through pick into the Closure's result). One at a region of a call that failed rests on that call (CallOriginRelationTest.AClosureThatFailsItsCallHasOneRecord).
    // Unknown at a source region (hole9's `a outlives static` in the Closure's body) left this theory with PLAN G1862, which fixes hole9's
    // `a` at its call (AFailingChainAtAFixedCallRegionIsItsOwnRecord); no row reaches that path now. No valid program reached it since
    // PLAN G942: its valid witness, h9h (hole9_ok with `d` and `e` also named inside a Function Type `h`), opens them by the direction of
    // the bound each position gives (SPEC 15.3.6, 10.8), as hole9_ok, and is accepted (a CallOriginRelationTest row), as is each valid
    // variant tried in its place, with a fixed input on `a`, `b`, `d` or `e`.
    [Theory]
    [InlineData(RegionMk + "func pick {origin s} (x: ref{s}/i32, y: ref{s}/i32) -> ref{s}/i32 => x\nfunc k(t: ref/i32, u: ref/i32) -> i32\n    return mk(.None, t, func [] (v) => pick(v, 7@ref))\n", "Unsupported_Kd pick(v, 7@ref)")]
    public void AFailingChainAtAnEnclosingCallRegionIsTheLocatedLimit(string source, string problem)
        => Assert.Equal([problem], Origins(MirBuildTest.Compile(source + Main)));

    // RS-7f c1b-2, option (A) (until RS-7f c2's per-case reading, PLAN G2760; SPEC 15.6.5 "in a nested body it is a fixed Origin equal to
    // that candidate"):
    // an enclosing `let` region with a value per Semantics case (LocalRegions' CasedValue) is a region whose value only its own body decides,
    // like a call region still forming, so the view's row 6 marks it (EnclosingUnread) and a failing chain at it in a Closure's body is the
    // located limit, valid (the attacker's 13, labels-g1x.tsv) or not (the 31, relabelled I); so in the body of a Closure that carries nothing (f3-fn-v,
    // another nested body under the same rule; dev's UnprovenOriginRelation_Kd on a valid form). A region with one value in every case is no
    // such region (its chain is its own record), and a chain at a cased region that holds stays accepted. Its own body reads it per case
    // (ReadByCase; row 6 is only that reading's nested complement), so a failing relation there keeps its record (f5-own-i). Labels:
    // artifacts/units/rs-7/c1b2/review-m/labels.tsv (the Middle's, from SPEC before the cells).
    [Theory]
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f<s/T>(wp: ref/i32, wa: s/i32, x: ref/i32) -> i32\n    s is owner or ref\n    x outlives wp\n    var v: D{origin u} = D.init(wp)\n    let nu: Option<ref{u}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, nu, .Some(wa))\n    let e: Option<ref{y}/i32> = .None\n    let h = func [e] (z: ref{x}/i32) -> ref{y}/i32 => z\n    return 0\n", "")] // g-ua-0-arg-x-cp-v: V, accepted: RS-7f c2 reads the enclosing `let` region (R-7's pairs) in each case, so the located limit goes (blind U/f-blind-1221i)
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f<s/T>(wa: s/i32, x: ref/i32) -> i32\n    s is owner or ref\n    var m = wa\n    let b: (Option<D{origin y}>, Option<s{y}/i32>) = (.None, .Some(m))\n    let e: Option<ref{y}/i32> = .Some(x)\n    let h = func [e] (z: ref{x}/i32) -> ref{y}/i32 => z\n    return 0\n", "UnprovenOriginRelation_Kd z")] // g-m-up-arg-x-0-v: I (no candidate where s is owner): the failing chain's own record, the limit gone (RS-7f c2 reads the enclosing `let` region in each case; blind U/f-blind-1221i)
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f<s/T> {origin a} (wp: ref/i32, wa: s{a}/i32, x: ref/i32) -> i32\n    s is owner\n    x outlives a\n    var v: D{origin u} = D.init(wp)\n    let nu: Option<ref{u}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, nu, .Some(wa))\n    let e: Option<ref{y}/i32> = .None\n    let h = func [e] (z: ref{x}/i32) -> ref{y}/i32 => z\n    return 0\n", "UnprovenOriginRelation_Kd z")] // g-ua-0-arg-o-ca-i: I, y is u in its one case: its own record
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f<s/T> {origin a} (wp: ref/i32, wa: s{a}/i32, x: ref/i32, xq: ref/i32) -> i32\n    s is owner or ref\n    wp outlives xq\n    a outlives xq\n    var v: D{origin u} = D.init(wp)\n    let nu: Option<ref{u}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, nu, .Some(wa))\n    let e: Option<ref{y}/i32> = .None\n    let h = func [e] () -> Option<ref{xq}/i32> => e\n    return 0\n", "")] // g-ua-0-clo-x-pqaq-v: V, the chain at the cased region holds
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f<s/T>(wp: ref/i32, wa: s/i32, x: ref/i32) -> i32\n    s is owner or ref\n    x outlives wp\n    let np: Option<ref{wp}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, np, .Some(wa))\n    let g = func [] (z: ref{x}/i32) -> ref{y}/i32 => z\n    return 0\n", "")] // f3-fn-v: V, accepted: RS-7f c2 reads the enclosing `let` region (y is p where s is owner, (p and a) where s is ref; `c outlives p`) in each case, so the located limit goes (blind U/f-blind-1221i)
    [InlineData("struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc f<s/T>(wp: ref/i32, wa: s/i32, x: ref/i32) -> i32\n    s is owner or ref\n    let np: Option<ref{wp}/i32> = .None\n    let b: (Option<D{origin y}>, Option<ref{y}/i32>, Option<s{y}/i32>) = (.None, np, .Some(wa))\n    let r: ref{y}/i32 = x\n    return 0\n", "UnprovenOriginRelation_Kd x | UnprovenOriginRelation_Kd x")] // f5-own-i: I, in y's own body: `c outlives p` where s is owner, `c outlives (p and a)` where s is ref, one problem per case (one published record, its Note naming the other case)
    public void AFailingChainAtAnEnclosingLetRegionWithAValuePerCaseIsTheLocatedLimit(string source, string records)
        => Assert.Equal(records, string.Join(" | ", Origins(MirBuildTest.Compile(source + Main))));

    // SPEC 15.3.6, 15.4.4 and 15.6.5's Closure sentence (PLAN G1544; FCR's F1; PLAN G1862): a call's region that a local's declaration
    // or its call fixed (LocalRegion.FixedBy) is no call region still forming (Binding.FormingCallRegion), whatever bounds it records, so
    // the view's row 6 leaves it unmarked and A5 judges a failing chain at it in the Closure's body as its own record, Unknown: an
    // annotated local (`let k: ref/i32`, its declared region fixed to the call's), a meet's operand (`choose` fixes k's region to the
    // meet of the call's region and p), a region with a recorded bound (keep0's waiting fit, WaitedSolution's cap12) and an enclosing
    // call region fixed at its call (hole9's `a outlives static`, labelled Unknown in artifacts/units/g1862/out-r/census-labels.md: one
    // failure, at the inner call's `v`, whose fit bounds the region that the Closure argument demands `static` of).
    [Theory]
    [InlineData("func constant {origin s} () -> ref{s}/i32 => $abort(\"never\")\nfunc f() -> i32\n    let k: ref/i32 = constant()\n    let g = func () -> ref{static}/i32 => k\n    return 0\n", "UnprovenOriginRelation_Kd k")]
    [InlineData("func constant {origin s} () -> ref{s}/i32 => $abort(\"never\")\nfunc choose(x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => x\nfunc f(p: ref/i32) -> i32\n    let k = choose(constant(), p)\n    let g = func () -> ref{p}/i32 => k\n    return 0\n")] // V: blind .90: constant()'s region has no candidate and gives the meet nothing, so k is p
    [InlineData("func keep0 {origin k} (x: Option<ref/ref{k}/i32>) -> ref{k}/i32 => $abort(\"no\")\nfunc f(p: ref/i32) -> i32\n    var a = p\n    let r = keep0(.Some(a@ref))\n    let g = func [r] (q: ref/i32) -> ref{q}/i32 => r\n    return 0\n", "UnprovenOriginRelation_Kd r")]
    [InlineData(Hole9, "UnprovenOriginRelation_Kd v")] // SPEC 15.6.5: "the relation that leads into its last end fails", v's fit, which brings the bound (blind .65 for the place, 1225dz)
    public void AFailingChainAtAFixedCallRegionIsItsOwnRecord(string source, params string[] problems)
        => Assert.Equal(problems, Origins(MirBuildTest.Compile(source + Main)));

    // The law's cost (MirOrigins.Meets.cs): Work grows linearly in a close's choices, the product of its operands' bound counts (the
    // product row, C-49 re-check N1: `a` with k bounds and `d` with 8, so 8k choices); in the calls with a meet argument in one body; and
    // in a chain of nested meets whose operands each have two comparable bounds (`r outlives q`, C-38's row), where an entered
    // meet's bounds multiply into the outer choices but the canonical meets of r and q stay three.
    [Fact]
    public void TheMeetLawsWorkIsLinear()
    {
        long[] product = [.. new[] { 8, 16, 32 }.Select(static k => MeetWork(Product(k, 8)))];
        long[] calls = [.. new[] { 16, 32, 64 }.Select(static n => MeetWork(DistinctMk + $"func f(r: ref/i32, q: ref/i32, {Forcing(n)}) -> i32\n" +
            string.Concat(Enumerable.Range(0, n).Select(static i => $"    let t{i} = mk(.None, .None, r, ur{i}, uq{i})\n")) + "    return 0\n"))];
        long[] nested = [.. new[] { 16, 32, 64 }.Select(static n => MeetWork(Nested(n)))];
        Assert.True(MirBorrowsTest.Grows(product, 2), $"product {string.Join(", ", product)}");
        Assert.True(MirBorrowsTest.Grows(calls, 2), $"calls {string.Join(", ", calls)}");
        Assert.True(MirBorrowsTest.Grows(nested, 2), $"nested {string.Join(", ", nested)}");
    }

    // SPEC 15.3.6 (PLAN G3240): n `var`s with two bounds each and a `let` chain over them, whose i-th slot names i of them in one meet: no call is in it, and
    // the relation of a slot to the next one took one choice of a bound for each operand, 2^i, so that OwnershipStorageLimit_Kd refused the body from
    // n = 26 on. It asks nothing, so the work is quadratic, the relations of n operands to n meets: 638, 2,078, 7,358. Each size is valid.
    [Fact]
    public void AChainOfJoinsOverRegionsWithTwoBoundsFormsNoChoice()
    {
        long[] work = [.. new[] { 10, 20, 40 }.Select(static n => MeetWork("func f(n: i32, d: ref/i32, e: ref/i32, r: ref/i32) -> Option<ref{r}/i32>\n    d outlives e\n" +
            "    d outlives r\n" + Each(n, static i => $"    var b{i}: Option<ref/i32> = .None\n    let k{i}: Option<ref{{e}}/i32> = b{i}\n") + "    let m0 = b0\n" +
            Each(n - 1, static i => $"    let m{i + 1} = if n == {i} => m{i} else => b{i + 1}\n") + Each(n, static i => $"    b{i} = .Some(d)\n") + $"    return m{n - 1}\n"))];
        Assert.True(MirBorrowsTest.Grows(work, 4.5), string.Join(", ", work));

        static string Each(int n, Func<int, string> text) => string.Concat(Enumerable.Range(0, n).Select(text));
    }

    // +warm: the stratum on meet-law bodies it judged before allocates nothing: a Refuted and an Unknown derived edge (mx_bad, mx_fix), a
    // product of 16 choices, a chain of nested meets and regions whose candidate is a meet, of fixed Origins and, in one case, of a region
    // (the view interns each canonical meet and each candidate once; the law's storage is pooled).
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmMeetLawJudgmentAllocatesNothing()
    {
        var c = MirBuildTest.Compile(DistinctMk + "func k1(r: ref/i32, q: ref/i32, ur: uniq/ref{r}/i32, uq: uniq/ref{q}/i32) -> i32\n" +
            "    let short = 2\n    return mk(.None, .None, short@ref, ur, uq)\nfunc k2(r: ref/i32, q: ref/i32, e: ref/i32, ur: uniq/ref{r}/i32, " +
            "uq: uniq/ref{q}/i32) -> i32\n    return mk(.None, .None, e, ur, uq)\n" + Product(4, 4) + Nested(4) +
            TwoBounds.Replace("func f", "func h1", StringComparison.Ordinal) +
            CaseBounds[Slot.Length..].Replace("func f", "func h2", StringComparison.Ordinal).Replace("#", "    a outlives q\n", StringComparison.Ordinal) + Main);
        var bodies = c.BuildMir().Bodies.ToArray();
        var origins = new MirOrigins(c.Types, new MirCases(c.Types));
        var report = new MirReport();
        void Run()
        {
            report.Clear();
            foreach (var body in bodies)
            {
                origins.Judge(body, MirCases.Count(body));
                origins.Record(report);
            }
        }

        Run();
        Assert.Equal(2, report.All.Length);
        Assert.Equal(0, AllocationMeasurement.Measure(Run));
    }

    // `x: (a and d)` with a bounded by k forcing references to r1..rk and d by m to q1..qm, given o under `o outlives qj`: valid.
    private static string Product(int k, int m)
    {
        var ends = Enumerable.Range(1, k).Select(static i => ("a", $"r{i}")).Concat(Enumerable.Range(1, m).Select(static i => ("d", $"q{i}"))).ToArray();
        var header = string.Join(", ", ends.Select(static x => $"origin f{x.Item2}" + (x.Item2 is "r1" or "q1" ? $", origin {x.Item1}" : string.Empty)));
        var mk = string.Join(", ", ends.Select(static x => $"p{x.Item2}: Option<ref{{f{x.Item2}}}/ref{{{x.Item1}}}/i32>, y{x.Item2}: uniq/ref{{f{x.Item2}}}/i32"));
        var parameters = string.Join(", ", ends.Select(static x => $"{x.Item2}: ref/i32, u{x.Item2}: uniq/ref{{{x.Item2}}}/i32"));
        var premises = string.Concat(Enumerable.Range(1, m).Select(static i => $"    o outlives q{i}\n"));
        return $"func mkp {{{header}}} ({mk}, x: ref{{a and d}}/i32) -> i32 => 0\nfunc f(o: ref/i32, {parameters}) -> i32\n{premises}" +
            $"    return mkp({string.Join(", ", ends.Select(static x => $".None, u{x.Item2}"))}, o)\n";
    }

    // A chain of n nested meets: a0 bounded by r and q, each ai (i > 0) by (a(i-1) and hi), hi by r and q; x at `{an}`, given r: valid.
    private static string Nested(int n)
    {
        var header = "origin b0, origin a0, origin c0" + string.Concat(Enumerable.Range(1, n).Select(static i => $", origin a{i}, origin b{i}, origin h{i}, origin c{i}"));
        var mk = new List<string> { "p0: Option<ref{b0}/ref{a0}/i32>, y0: uniq/ref{b0}/i32, w0: Option<ref{c0}/ref{a0}/i32>, z0: uniq/ref{c0}/i32" };
        mk.AddRange(Enumerable.Range(1, n).Select(static i => $"m{i}: Option<ref{{a{i - 1} and h{i}}}/ref{{a{i}}}/i32>, p{i}: Option<ref{{b{i}}}/ref{{h{i}}}/i32>, " +
            $"y{i}: uniq/ref{{b{i}}}/i32, w{i}: Option<ref{{c{i}}}/ref{{h{i}}}/i32>, z{i}: uniq/ref{{c{i}}}/i32"));
        var args = new List<string> { ".None, ur0, .None, uq0" };
        args.AddRange(Enumerable.Range(1, n).Select(static i => $".None, .None, ur{i}, .None, uq{i}"));
        return $"func mkn {{{header}}} ({string.Join(", ", mk)}, x: ref{{a{n}}}/i32) -> i32 => 0\nfunc g(r: ref/i32, q: ref/i32, {Forcing(n + 1)}) -> i32\n" +
            $"    r outlives q\n    return mkn({string.Join(", ", args)}, r)\n";
    }

    // n pairs of forcing references to r and q, one pair per use.
    private static string Forcing(int n) => string.Join(", ", Enumerable.Range(0, n).Select(static i => $"ur{i}: uniq/ref{{r}}/i32, uq{i}: uniq/ref{{q}}/i32"));

    // The stratum's work on the body f or g, a valid one.
    private static long MeetWork(string source)
    {
        var name = source.Contains("func g(", StringComparison.Ordinal) ? "g" : "f";
        var (origins, _, c) = Judged(source, name);
        Assert.Empty(Origins(c));
        return origins.Work;
    }
}
