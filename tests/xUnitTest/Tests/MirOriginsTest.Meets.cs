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
    internal const string MeetParams = "r: ref/i32, q: ref/i32, e: ref/i32, s: ref/i32 during static, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q), ue: uniq/(ref/i32 during e), us: uniq/(ref/i32 during static), ur2: uniq/(ref/i32 during r), uq2: uniq/(ref/i32 during q), ue2: uniq/(ref/i32 during e)";

    // `x: (a and d)` with two call regions bounded by distinct ends r1 and q1 (C-49's B1).
    internal const string DistinctMk = "func mk(p: Option<ref/(ref/i32 during a) during r1>, w: Option<ref/(ref/i32 during d) during q1>, x: ref/i32 during (a and d), y: uniq/(ref/i32 during r1), z: uniq/(ref/i32 during q1)) -> i32 => 0\n";

    // hole9 (`probe-u3a-r/`'s hole family; invalid): hole9_ok with the outer `y` and `z` at a local's Borrow, so the Closure's chain
    // `a outlives static` over the enclosing call's region `a` holds only if `short outlives static`, Refuted (SPEC 15.6.5).
    internal const string Hole9 = "func mk(p: Option<ref/(ref/i32 during a) during b>, u: Option<ref/(ref/i32 during e) during a>, w: Option<ref/(ref/i32 during d) during b>, y: ref/i32 during b, z: ref/i32 during e, x: ref/i32 during (a and d), g: (ref/i32 during b) -> i32, f: (ref/i32 during a, bool) -> i32) -> i32 => 0\nfunc k(c: bool, s: ref/i32 during static) -> i32\n    let short = 2\n    let sr = short@ref\n    return mk(if c => .None else => .None, if c => .None else => .None, if c => .None else => .None, sr, sr, s, func [] (t: ref/i32) => 0, func [s] (v, c2) => mk(if c2 => .None else => .None, if c2 => .None else => .None, if c2 => .None else => .None, s, s, v, func [] (t: ref/i32 during static) => 0, func [] (v2, c3) => 0))\n";

    // A holder D{x} of one reference, and a Closure that carries c's region x.s and returns its parameter during (x.s and q) as during q.
    internal const string Slot = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n";

    internal const string Carried = "    let d = func [c@move] (w: ref/i32 during (x.s and q)) -> ref/i32 during q => w\n";

    // `x: (a and d)` with a call region `a` bounded by r1 (a forcing reference) and `d` taken from a parameter: one literal Fixed operand.
    private const string LiteralMk = "func mk(p: Option<ref/(ref/i32 during a) during r1>, y: uniq/(ref/i32 during r1), w: ref/i32 during d, x: ref/i32 during (a and d)) -> i32 => 0\n";

    // A function whose `var c: D{x}` gives x.s one upper bound, p, so the candidate p (SPEC 15.3.6); `#`: the place of one more premise.
    private const string Inferred = Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref/i32 during q\n    origin p outlives q\n#    var c: D{x} = D.init(v: p)\n";

    // x.s with the bounds p and a, so the candidate (p and a), one node of the meet law: a outlives (p and a and q).
    private const string TwoBounds = Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32) -> ref/i32 during g\n    origin p outlives g\n    origin q outlives g\n" +
        "    origin a outlives g\n    var c: D{x} = D.init(v: p)\n    c = D.init(v: a)\n    let d = func [c@move] (w: ref/i32 during (x.s and q)) -> ref/i32 during g => w\n    return d(a)\n";

    // y.s with the candidate q where t is owner and (q and x.s) where t is ref, `#` the place of one more premise.
    private const string CaseBounds = Slot + "func f<t/U>(p: ref/i32, q: ref/i32, r: ref/i32, g: ref/i32, a: ref/i32, e: Option<t/(t/i32 during p) during g>) -> ref/i32 during g\n" +
        "    t is owner or ref\n    origin q outlives g\n    origin r outlives g\n    origin a outlives p\n#    var c: D{x} = D.init(v: p)\n" +
        "    var k: (D{y}, Option<t/(t/i32 during x.s) during y.s>) = (D.init(v: q), .None)\n" +
        "    let d = func [k@move] (w: ref/i32 during (y.s and r)) -> ref/i32 during g => w\n    return d(a)\n";

    // A holder of two references whose method takes a value during the meet of its two slots.
    private const string Merge = "struct Merge {s, t}\n    public let l: ref/i32 during s\n    public let r: ref/i32 during t\n    public var last: ref/i32 during (s and t)\n    public init(l: ref/i32 during s, r: ref/i32 during t)\n" +
        "        self.l = l\n        self.r = r\n        self.last = l\n    public func push(self: uniq/Self, w: ref/i32 during (s and t)) => self.last = w\n";

    // Calls whose region J2 opens: one argument bounds it by p, and the other one waits (First) or bounds it in one Semantics case alone
    // (G5, Paired).
    private const string First = "func j1(x: ref/i32 during q, y: Option<ref/i32 during q>) -> ref/i32 during q => x\n";

    private const string G5 = "func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n";

    private const string Paired = G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, r: ref/i32, n: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    origin m outlives r\n    origin p outlives r\n" +
        "#    let t = g5<s/i32>(.Some(p), z@move)\n";

    // A Closure that carries t and returns its parameter during (t and r) as during r, called with n.
    private const string CarriedCall = "    let d = func [t] (w: ref/i32 during (t and r)) -> ref/i32 during r => w\n    return d(n)\n";

    // A holder whose region is contravariant, so that its candidate is its strongest lower bound.
    private const string Lower = "struct D {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";

    private const string Both = "func both(a: ref/i32, b: ref/i32) -> ref/i32 => a\n";

    // A holder whose region equals the call region q, which an owner-or-ref argument beside it bounds in one Semantics case alone (G2033).
    private const string EqualMk = Slot + "func mk<s/T>(n: ref/i32 during q, x: Option<s/T during q>) -> D{r}\n    origin r.s == q\n    s is owner or ref\n    return D.init(n)\n";

    // A callee whose Closure argument's input and result lie during the call region `a`, which is Fixed in the Closure's body.
    private const string RegionMk = "func mk(p: Option<ref/(ref/i32 during a) during b>, y: ref/i32 during b, f: (ref/i32 during a) -> ref/i32 during a) -> i32 => 0\n";

    // SPEC 15.3.6: `u outlives (o1 and ... and on)` is judged as `u outlives (g1 and ... and gn)` for each choice of one bound gi per
    // operand, at the in-edge's site: a literal Fixed operand (q) beside a call region bounded by r; distinct ends (r and q), Refuted for
    // a local's Borrow and Unknown for a third parameter (C-49's mx_bad, mx_fix); a nested meet (the bound of a call region bounded by
    // a meet, the record at p's row); a cycle of two meets through two locals; two in-edges into one meet, each judged; and an operand
    // whose only edge is its axiom edge into its own meet, which is never walked, so it has no bound and a finite source is valid; two
    // `var` regions with the candidates p and q (PLAN G1975), which a local's Borrow pushed into a holder's meet does not outlive; and the
    // same two, each also with the chain end g: a record for (p and q) and one for g, none for (p and g), which g implies (SPEC 23.1.2).
    [Theory]
    [InlineData(LiteralMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/(ref/i32 during r)) -> i32\n    let short = 2\n    return mk(.None, ur, q, short@ref)\n", "UnsatisfiedOriginRelation_Kd short@ref")]
    [InlineData(LiteralMk + "func k(r: ref/i32, q: ref/i32, e: ref/i32, ur: uniq/(ref/i32 during r)) -> i32\n    return mk(.None, ur, q, e)\n", "UnprovenOriginRelation_Kd e")]
    [InlineData(LiteralMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/(ref/i32 during r)) -> i32\n    let short = 2\n    return mk(.None, ur, q, r)\n")]
    [InlineData(DistinctMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q)) -> i32\n    let short = 2\n    return mk(.None, .None, short@ref, ur, uq)\n", "UnsatisfiedOriginRelation_Kd short@ref")]
    [InlineData(DistinctMk + "func k(r: ref/i32, q: ref/i32, e: ref/i32, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q)) -> i32\n    return mk(.None, .None, e, ur, uq)\n", "UnprovenOriginRelation_Kd e")]
    [InlineData(DistinctMk + "func k(r: ref/i32, q: ref/i32, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q)) -> i32\n    let short = 2\n    return mk(.None, .None, r, ur, uq)\n")]
    [InlineData("func mk(p: Option<ref/(ref/i32 during a) during (c and h)>, w1: Option<ref/(ref/i32 during c) during f>, y1: uniq/(ref/i32 during f), w2: Option<ref/(ref/i32 during h) during g>, y2: uniq/(ref/i32 during g), x: ref/i32 during a) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, ur, .None, uq, short@ref)\n", "UnsatisfiedOriginRelation_Kd .None")]
    [InlineData("func mk(p: Option<ref/(ref/i32 during a) during (c and h)>, w1: Option<ref/(ref/i32 during c) during f>, y1: uniq/(ref/i32 during f), w2: Option<ref/(ref/i32 during h) during g>, y2: uniq/(ref/i32 during g), x: ref/i32 during a) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, .None, ur, .None, uq, r)\n")]
    [InlineData("func mka(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc mkb(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), p2: Option<ref/(ref/i32 during a) during h>, y2: uniq/(ref/i32 during h), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    var v1 = r\n    var v2 = q\n    let t1 = mka(.None, v2@uniq, .None, ur, v1)\n    let t2 = mkb(.None, v1@uniq, .None, ue, .None, uq, v2)\n    return t1 + t2\n")]
    [InlineData("func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d), x2: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r, e)\n", "UnprovenOriginRelation_Kd e")]
    [InlineData("func mk(p: Option<ref/(ref/i32 during a) during f>, y: uniq/(ref/i32 during f), w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d), x2: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, ur, .None, uq, r, r)\n")]
    [InlineData("func mk(w: Option<ref/(ref/i32 during d) during g>, z: uniq/(ref/i32 during g), x: ref/i32 during (a and d)) -> i32 => 0\nfunc k(" + MeetParams + ") -> i32\n    let short = 2\n    return mk(.None, uq, short@ref)\n")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32) -> i32\n    let n: i32 = 1\n    var h = Merge.init(l: p, r: q)\n    h.push(n@ref)\n    return h.last@follow\n", "UnsatisfiedOriginRelation_Kd n@ref")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32) -> i32\n    origin p outlives g\n    origin q outlives g\n    var h = Merge.init(l: p, r: q)\n    let e: ref/i32 during g = h.l\n    let k: ref/i32 during g = h.r\n    h.push(a)\n    return h.last@follow\n", "UnprovenOriginRelation_Kd a", "UnprovenOriginRelation_Kd a")]
    [InlineData(Slot + "func f(x: ref/i32, y: ref/i32) -> i32\n    var v: D{a} = D.init(v: x)\n    let p: D{w} = v@move\n        origin w.s outlives a.s\n        origin x outlives w.s\n    let e: Option<ref/(ref/i32 during y) during w.s> = .None\n    return 0\n")] // varlet-v: valid by the owner's O-725 (a) (w.s is a.s, which reaches nothing fixed), accepted: p's published value is a.s alone, so RS-F3's c2 undoes RS-F11's named narrowing of PLAN G1975 (the meet (a.s and x), whose operand a.s gave its candidate x)
    public void AMeetAtAShorterEndOutlivesOneBoundPerOperand(string source, params string[] problems)
        => Assert.Equal(problems, Origins(MirBuildTest.Compile(source + Main)));

    // SPEC 15.3.6 (`a outlives (a and b)`), 15.6.5, 23.1.2 (PLAN G3240): a meet's relation to a longer meet that names each of its operands holds by its
    // form, so what is above the shorter one is asked there alone: a local's Borrow and a parameter, each refused once, at u; the same behind a
    // chain of joins, at the relation into its last end; and in each Semantics case. `last` and `held`: the shorter meet is read as x.s, its operand
    // without a candidate, of which nothing is asked, so what the longer one is read as, (x.s and p), is asked of what is above it: a Closure that
    // captures u2 holds it as x.s, and without `a outlives g` it handed a borrow out during g that a does not outlive (got 77 of a freed value). There
    // a relation is refused again at u. `walk`: what bounds v.s stands beyond a chain of such meets, s0 to s2, so the walk from v.s goes through it.
    [Theory]
    [InlineData("mfin", "z@ref", "", "UnsatisfiedOriginRelation_Kd z@ref")]
    [InlineData("mfix", "a", "", "UnprovenOriginRelation_Kd a")]
    [InlineData("mfix", "a", "    origin a outlives q\n", "")]
    [InlineData("join", "z@ref", "", "UnsatisfiedOriginRelation_Kd m2")]
    [InlineData("join", "a", "", "UnprovenOriginRelation_Kd m2")]
    [InlineData("join", "a", "    origin a outlives q\n", "")]
    [InlineData("case", "a", "", "UnprovenOriginRelation_Kd a @owner|UnprovenOriginRelation_Kd a @ref")]
    [InlineData("case", "a", "    origin a outlives q\n", "")]
    [InlineData("last", "a", "    origin a outlives g\n", "UnprovenOriginRelation_Kd a|UnprovenOriginRelation_Kd u")]
    [InlineData("last", "a", "    origin a outlives h\n", "UnprovenOriginRelation_Kd u")]
    [InlineData("held", "a", "    origin a outlives h\n", "UnprovenOriginRelation_Kd u")]
    [InlineData("held", "a", "    origin a outlives h\n    origin a outlives g\n", "")]
    [InlineData("walk", "a", "    origin a outlives h\n", "UnprovenOriginRelation_Kd a")]
    [InlineData("walk", "a", "    origin a outlives h\n    origin a outlives g\n", "")]
    public void AMeetsRelationToALongerMeetOfItsOperandsAsksNothing(string form, string source, string given, string problems)
    {
        const string Parameters = "p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32, h: ref/i32, n: i32";
        const string Premises = "    origin p outlives q\n";
        var program = form switch
        {
            "mfin" or "mfix" => $"{Slot}func f({Parameters}) -> i32\n{Premises}{given}    let z = 5\n    var c: D{{x}} = D.init(v: p)\n    var k: D{{y}} = D.init(v: h)\n" +
                $"    let u: ref/i32 during (x.s and q) = {source}\n    let u2: ref/i32 during (x.s and q and y.s) = u\n    return u2@follow\n",
            "join" => $"func f({Parameters}) -> ref/i32 during q\n{Premises}{given}    let z = 5\n    var b0 = p\n    var b1 = p\n    var b2 = p\n    let m1 = if n == 1 => b0 else => b1\n" +
                $"    let m2 = if n == 2 => m1 else => b2\n    b0 = {source}\n    return m2\n",
            "case" => $"{Slot}{G5}func k<s/T>({Parameters}, w: s/i32 during m) -> ref/i32 during q\n    s is owner or ref\n    origin m outlives q\n    origin h outlives q\n{Premises}{given}" +
                $"    var c: D{{y}} = D.init(v: h)\n    let t = g5<s/i32>(.Some(p), w@move)\n    let u: ref/i32 during (t and q) = {source}\n    let u2: ref/i32 during (t and q and y.s) = u\n    return u2\n",
            "held" or "walk" => $"{Slot}struct K {{s, t}}\n    origin s outlives t\n    public let v: ref/i32 during s\n    public let w: ref/i32 during t\n    public init(v: ref/i32 during s, " +
                $"w: ref/i32 during t)\n        self.v = v\n        self.w = w\nfunc f({Parameters}) -> ref/i32 during g\n    origin p outlives g\n{given}    var k: Option<K{{x}}> = .None\n" +
                "        origin x.t == g\n    var c: Option<D{y}> = .None\n        origin x.s outlives y.s\n        origin y.s outlives h\n" + (form == "held"
                ? $"    let u: ref/i32 during (x.s and y.s) = {source}\n    let u2: ref/i32 during (x.s and y.s and p) = u\n    let e = func [k@move, u2] () -> ref/i32 during g => u2\n    return e()\n"
                : "    var d: Option<D{z}> = .None\n        origin x.s outlives z.s\n        origin z.s outlives h\n    var o: Option<K{v}> = .None\n        origin v.t == (x.s and y.s)\n" +
                $"    let u: ref/i32 during (v.s and p) = {source}\n    let s0: Option<ref/i32 during (x.s and y.s)> = .None\n    let s1: Option<ref/i32 during (x.s and y.s and z.s)> = s0\n" +
                "    let s2: Option<ref/i32 during (x.s and y.s and z.s and p)> = s1\n    let e = func [k@move, o@move, u] () -> ref/i32 during g => u\n    return e()\n"),
            _ => $"{Slot}func f({Parameters}) -> i32\n{given}    var c: Option<D{{x}}> = .None\n        origin x.s outlives g\n    var k: Option<D{{y}}> = .None\n        origin x.s outlives y.s\n" +
                $"        origin y.s outlives h\n    var b: D{{w}} = D.init(v: p)\n    let u: ref/i32 during (x.s and y.s) = {source}\n    let u2: ref/i32 during (x.s and y.s and w.s) = u\n    return u2@follow\n",
        };
        var c = MirBuildTest.Compile(program + Main);
        Assert.Equal(problems, string.Join('|', form == "case" ? OriginsByCase(c) : Origins(c)));
    }

    // PLAN G1975 (SPEC 15.3.6: "Each variable's other bounds are then checked against its candidate"; 15.6.5): an inferred region on the
    // right of a relation in a meet also reaches its candidate, at the place where the value enters the meet; each program leaked a value
    // out during q, or was read as static, when a reader outside the chains (the Closure, `Owned`, the published result) took the region as
    // its candidate, and each twin's premise makes it valid. The meet: written at a Closure's parameter (meetarg), with a chain end g
    // beside the candidate (gend), over a region the Closure carries in turn (turnc), reached through a source variable (srcvar), of two
    // regions (two), a `let` region's published value (letmeet), an equality's other end (eq), over a call's region (callu), an invariant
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
    // lower bound names (the rows on Lower, the last of them over two such regions, and `inner`'s, whose header reads k.s before its
    // variance is known; PLAN G1973): j1's region, which t's `let` fixes, takes no later bound through t's solution (SPEC 15.3.6,
    // O-747 (A)), so k.s keeps its value y in the Closure and each Lower row's premise twin holds there. Where t's evidence is `static` (the
    // rows on w), j1's region is its own solution, which the `let` fixes, and the walk for k.s's lower ends ends there as at a region
    // fixed at its call (O-751 (a)): k.s is `static` in the Closure, read by `let u`, with an invariant holder, both arguments evidence,
    // through a call's candidate, by a nested Closure, at the Closure's parameter and through a `let` chain; each `-i` has its one record at
    // q. Where t's call is bounded by a `var` whose pair slot exists where s is ref alone (the rows on g5 with lv: one or two pair
    // binders, `let u`, a nested Closure, the Closure's parameter), the owner case's meet has no such operand (SPEC 8.15.2, 15.6.5;
    // O-751 (a)): k.s is y there and (y and m) where s is ref. A region that a candidate names
    // gives its own candidate and not its ends g and h besides (sib).
    // A holder's region equal to such a call's region, read by a Closure, gives that call's bounds: a `var` holder's region at the owner
    // argument (G2033's a-lm-w-i; a-lm-v its twin), and a call's open region met with q there (a-cr3-i; a-cr2-v's premise). A `var`
    // holder's region read by a Closure whose written result is a meet gives its candidate k too (cap, PLAN G2034: n outlives (k and q),
    // O-728 (A)); beside a region with no candidate, whose ends well-formedness gives, the choice is (those ends, the other's candidate)
    // (mix-clo: a outlives (g and p)). A Closure whose inferred result is the value (`return u`) also has the record at `u` (`at`: the
    // records' sites, split at `|`, each with the Semantics cases that have it where the body has several), the same failure found again (SPEC 23.1.2; DECISIONS Q13); on g5's region, which the Closure's own
    // call opens (RS-F4), `= n`'s record alone, as on dev.
    [Theory]
    [InlineData(Inferred + Carried + "    return d(a)\n", "a", "origin a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    origin p outlives g\n    origin a outlives g\n#    var c: D{x} = D.init(v: p)\n    let e: ref/i32 during g = c.v\n" + Carried + "    return d(a)\n", "a", "origin a outlives q")]
    [InlineData(Inferred + "    var b: D{y} = D.init(v: c.v)\n    let d = func [b@move] (w: ref/i32 during (x.s and q)) -> ref/i32 during q => w\n    return d(a)\n", "a", "origin a outlives q")]
    [InlineData(Inferred + Carried + "    var r = a\n    return d(r)\n", "r", "origin a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32, r: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    origin r outlives q\n#    var c: D{x} = D.init(v: p)\n    var h: D{y} = D.init(v: r)\n    let d = func [c@move, h@move] (w: ref/i32 during (x.s and y.s)) -> ref/i32 during q => w\n    return d(a)\n", "a", "origin a outlives p")]
    [InlineData(Both + Inferred + "    let k: D{y} = D.init(v: both(c.v, q))\n    let u: ref/i32 during y.s = a\n    let g = func [u] () -> ref/i32 during q => u\n    return g()\n", "a", "origin a outlives q")]
    [InlineData(Both + Inferred + "    var k: D{y} = D.init(v: both(c.v, q))\n        origin y.s == (x.s and q)\n    k = D.init(v: a)\n    let d = func [k@move] () -> ref/i32 during q => k.v\n    return d()\n", "D.init(v: a)", "origin a outlives q")]
    [InlineData("func two(x: Option<ref/i32 during u>, y: Option<ref/i32 during u>) -> ref/i32 during u => $abort(\"no\")\n" + Inferred + "    var t = two(.Some(c.v), .Some(q))\n    let d = func [t] (w: ref/i32 during (t and q)) -> ref/i32 during q => w\n    return d(a)\n", "a", "origin a outlives q")]
    [InlineData("struct Cell {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n    public func set(self: uniq/Self, w: ref/i32 during s) => self.v = w\nfunc f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref/i32 during q\n    origin p outlives q\n#    var c: Cell{x} = Cell.init(v: p)\n    c.set(p)\n" + Carried + "    return d(a)\n", "a", "origin a outlives q")]
    [InlineData(Slot + "func f<t/U>(p: ref/i32, q: ref/i32, a: ref/i32, e: Option<t/(t/i32 during a) during q>) -> ref/i32 during q\n    t is owner or ref\n    origin p outlives q\n#    var c: D{x} = D.init(v: p)\n" + Carried + "    return d(a)\n", "a", "t is ref")]
    [InlineData(CaseBounds, "a", "origin a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref/i32 during q\n    origin p outlives q\n#    let h = func [p, q, a] ()\n        var c: D{x} = D.init(v: p)\n        let u: ref/i32 during (x.s and q) = a\n        return u\n    return h()\n", "a|u", "origin a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n#    var c: D{x} = D.init(v: p)\n    let u: ref/i32 during (x.s and q) = a\n    return u@follow\n", "a", "origin a outlives p", "origin a outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n#    var c: D{x} = D.init(v: p)\n    let u: ref/i32 during (x.s and q) = a\n    let d = func [c@move] () -> i32 => c.v@follow\n    return d() + u@follow\n", "a", "origin a outlives p", "origin a outlives q")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n#    var h = Merge.init(l: p, r: q)\n    h.push(a)\n    return h.last@follow\n", "a", "origin a outlives p", "origin a outlives q")]
    [InlineData(Slot + "func f(z: ref/i32 during static, q: ref/i32, a: ref/i32) -> ref/i32 during q\n#    var c: D{x} = D.init(v: z)\n" + Carried + "    return d(a)\n", "a", "origin a outlives q")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref/i32 during q\n    origin p outlives q\n#    var r = p\n    var s = r\n    var t = s\n    let d = func [t] (w: ref/i32 during (t and q)) -> ref/i32 during q => w\n    return d(a)\n", "a", "origin a outlives q")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32, b: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    origin b outlives q\n#    var r1 = p\n    var r2 = b\n    r2 = r1\n    r1 = r2\n    let d = func [r1] (w: ref/i32 during (r1 and q)) -> ref/i32 during q => w\n    return d(a)\n", "a", "origin a outlives q")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32, b: ref/i32) -> ref/i32 during q\n    origin p outlives q\n#    var r = p\n    var s = r\n    s = b\n    let d = func [r] (w: ref/i32 during (r and q)) -> ref/i32 during q => w\n    let n = s@follow\n    return d(a)\n", "a", "origin a outlives q")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32, a: ref/i32, g: ref/i32) -> ref/i32 during g\n    origin p outlives g\n    origin q outlives g\n#    var h = Merge.init(l: p, r: q)\n    h.push(a)\n    let d = func [h@move] () -> ref/i32 during g => h.last\n    return d()\n", "a", "origin a outlives p", "origin a outlives q")]
    [InlineData(Slot + "func f(z: ref/i32 during static, q: ref/i32, a: ref/i32) -> ref/i32 during q\n#    var c: D{x} = D.init(v: z)\n    var b: D{y} = D.init(v: z)\n    let d = func [c@move, b@move] (w: ref/i32 during (x.s and y.s)) -> ref/i32 during q => w\n    return d(a)\n", "a", "origin a outlives static")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32, b: ref/i32, c: ref/i32) -> i32\n#    var r1 = p\n    var r2 = r1\n    r2 = b\n    var r3 = r2\n    r3 = c\n    let u: ref/i32 during (r1 and q) = a\n    return u@follow + r3@follow\n", "a", "origin a outlives q", "origin a outlives p")]
    [InlineData("func f(p: ref/i32, q: ref/i32, a: ref/i32, c: bool) -> i32\n#    var r = p\n    let t = if c => r else => q\n    let e = func [] (w: ref/i32 during t) -> i32 => w@follow\n    return e(a)\n", "a", "origin a outlives p", "origin a outlives q")]
    [InlineData("func put(out: uniq/(ref/i32 during (a and b)), x: ref/i32 during a, y: ref/i32 during b) => out@follow = x\nfunc f(p: ref/i32, q: ref/i32, r: ref/i32) -> i32\n#    var o = r\n    var x1 = p\n    var y1 = q\n    put(o@uniq, x1, y1)\n    return o@follow\n", "o@uniq", "origin r outlives p", "origin r outlives q")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n#    var c: D{x} = D.init(v: p)\n    let d = func [c@move] (w: ref/i32 during (x.s and q)) -> i32 => w@follow\n    return d(a)\n", "a", "origin a outlives p")]
    [InlineData(First + "func mn(a: ref/i32 during q, b: ref/i32 during q) -> ref/i32 during q => a\nfunc f(p: ref/i32, r: ref/i32, n: ref/i32) -> ref/i32 during r\n    origin p outlives r\n#    let t = j1(p, .None)\n    let w = mn(t, r)\n    let u: ref/i32 during w = n\n    let g = func [u] () -> ref/i32 during r => u\n    return g()\n", "n", "origin n outlives r")]
    [InlineData(First + "func f(p: ref/i32, r: ref/i32, n: ref/i32) -> ref/i32 during r\n    origin p outlives r\n#    let t = j1(p, .None)\n" + CarriedCall, "n", "origin n outlives r")]
    [InlineData(First + "func f(p: ref/i32, d: ref/i32, r: ref/i32, n: ref/i32) -> ref/i32 during r\n    origin p outlives r\n    origin d outlives r\n#    let t = j1(p, .Some(d))\n" + CarriedCall, "n", "origin n outlives r", "origin n outlives d")]
    [InlineData(Paired + CarriedCall, "n @owner|n @ref", "origin n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData("func mn(a: ref/i32 during q, b: ref/i32 during q) -> ref/i32 during q => a\n" + Paired + "    let w = mn(t, r)\n    let u: ref/i32 during w = n\n    let g = func [u] () -> ref/i32 during r => u\n    return g()\n", "n @owner|n @ref", "origin n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData(Paired + "    let u: ref/i32 during (t and r) = n\n    let g = func [u] () -> ref/i32 during r => u\n    return g()\n", "n @owner|n @ref", "origin n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData(G5 + "func own<A>(x: A) -> i32\n    A is Owned\n    return 0\nfunc k<s/T>(p: ref/i32 during static, z: s/i32 during static, z2: s/i32 during static, n: ref/i32 during x) -> i32\n    s is owner or ref\n#    let t = g5<s/i32>(.Some(p), z@move)\n    let t2 = g5<s/i32>(.Some(p), z2@move)\n    let u: ref/i32 during (t and t2) = n\n    return own(u)\n", "n", "origin x outlives static")]
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32, r: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    origin m outlives r\n    origin p outlives r\n#    let f = func [p, r, n] (x2: s/i32 during m)\n        let t = g5<s/i32>(.Some(p), x2@move)\n        let u: ref/i32 during (t and r) = n\n        return u\n    return f(z@move)\n", "n @owner|n @ref", "origin n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData(G5 + "func k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32, r: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    origin m outlives r\n    origin p outlives r\n#    let g = g5<s/i32>\n    let t = g(.Some(p), z@move)\n" + CarriedCall, "n @owner|n @ref", "origin n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow
    [InlineData("func p2w<s1/U1, s2/U2>(x: Option<ref/i32 during q>, a: s1/U1 during q, b: s2/U2 during q) -> ref/i32 during q\n    s1 is owner or ref\n    s2 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T, u/V>(p: ref/i32, z: s/i32 during m, y: u/i32 during o, n: ref/i32, r: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    u is owner or ref\n    origin m outlives r\n    origin o outlives r\n    origin p outlives r\n#    let t = p2w<s/i32, u/i32>(.Some(p), z@move, y@move)\n" + CarriedCall, "n @owner,owner|n @owner,ref|n @ref,owner|n @ref,ref", "origin n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p, met with o where u is a borrow and with m where s is
    [InlineData("func gc<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during r\n    s2 is owner or ref\n    origin q outlives r\n    return $abort(\"no\")\nfunc k<s/T>(p: ref/i32, z: s/i32 during m, n: ref/i32, r: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    origin m outlives r\n    origin p outlives r\n#    let t = gc<s/i32>(.Some(p), z@move)\n" + CarriedCall, "n @owner|n @ref", "origin n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is p where s is owner, (p and m) where it is a borrow, through gc's r
    // w-chain since RS-7f c1b-3 commit 2 (C): p1's q, bounded only where u is ref, opens, so where u is owner a's region has no bound and
    // the Closure reads t as r-none does: one more record, at w (Q13, counted). Its twin with `origin n outlives r` alone is I too (M's
    // ruling 1, artifacts/units/rs-7/c1b3/read-m/m-ruling-h2.md; 8.1.2, 15.3.6, 15.6.5, 8.15.2): where u is owner `(t and r) outlives r` at
    // w meets a fixed Origin with no premise. The valid twin has the slot in every case (`u is ref`; b/p/mo-wchain-ref-v, labelled 22:08).
    [InlineData(G5 + "func p1<s1/U1>(a: s1/U1 during q) -> ref/i32 during q\n    s1 is owner or ref\n    return $abort(\"no\")\nfunc k<s/T, u/V>(z: s/i32 during m, y: u/i32 during o, n: ref/i32, r: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    u is owner or ref\n    origin m outlives r\n    origin o outlives r\n#    let a = p1<u/i32>(y@move)\n    let t = g5<s/i32>(.Some(a), z@move)\n" + CarriedCall, "n @owner,ref|n @ref,owner|n @ref,ref|w @owner,owner", "u is ref\n    origin n outlives r")] // SPEC 8.15.2, "Cases are never merged": t is o where u is a borrow, met with m where s is; where u is owner a has no candidate and gives nothing (SPEC 15.3.6), so t is m, and nothing where s is owner too: w
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> i32\n#    var t = j1(p, .None)\n    let u: ref/i32 during (t and q) = n\n    return u@follow\n", "n", "origin n outlives q")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref/i32 during q\n    origin p outlives q\n#    var t = j1(p, .None)\n    let d = func [t] (w: ref/i32 during (t and q)) -> ref/i32 during q => w\n    return d(n)\n", "n", "origin n outlives q")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref/i32 during q\n    origin p outlives q\n#    let h = func [p, q, n] ()\n        var t = j1(p, .None)\n        let u: ref/i32 during (t and q) = n\n        return u\n    return h()\n", "n|u", "origin n outlives q")]
    [InlineData("struct C {s}\n    public var v: Option<ref/i32 during s>\n    public init() => self.v = .None\nfunc mc() -> C during q => C.init()\nfunc f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref/i32 during q\n    origin p outlives q\n#    let h = func [p, q, n] ()\n        var t = mc()\n        let z: ref/i32 during t.s = p\n        let u: ref/i32 during (t.s and q) = n\n        return u\n    return h()\n", "n|n|u", "origin n outlives q")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32) -> ref/i32 during y\n#    let t = j1(y, .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q", "origin q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32) -> ref/i32 during y\n#    let t = j1(y, .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let e = func [g@move] (w: ref/i32 during (k.s and y)) -> ref/i32 during y => w\n    return e(q)\n", "q", "origin q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32) -> ref/i32 during y\n#    let t = j1(y, .None)\n    var h: Option<D{j}> = .None\n        origin j.s outlives t\n    var g: Option<D{k}> = .None\n        origin k.s outlives j.s\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, h@move, u] () -> ref/i32 during y => u\n    return e()\n", "q", "origin q outlives y")]
    [InlineData(First + Slot + "func mid(q: ref/i32, y: ref/i32) -> ref/i32 during y\n#    let t = j1(y, .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    func inner(w: Option<ref/i32 during k.s>) -> i32 => 0\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q|u")] // PLAN G2426 c4 (SPEC 15.3.5, 15.3.6, 15.6.5): inner's header binds after the slots, so D's s reads covariant; k.s has the lower bound t alone, no candidate, and in e is a fixed Origin with no premise: `k.s outlives y` is Unknown at u, an independent record on a refused program (counted, WORKFLOW). dev read s invariant (RS-F9b's slotn-i).
    [InlineData(First + Slot + "func mid(q: ref/i32, y: ref/i32) -> ref/i32 during y\n    origin q outlives y\n    let t = j1(y, .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    func inner(w: Option<ref/i32 during k.s>) -> i32 => 0\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "u")] // Its twin with `origin q outlives y` (dev accepted it, labelled no record): I by the same sentences, the record at u alone (class 1, as slotn-i).
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref/i32 during static) -> ref/i32 during y\n#    let t = j1(w, .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q", "origin q outlives y")]
    [InlineData(First + "struct D {s}\n    public let v: ref/i32 during s\n    public let call: (ref/i32 during s) -> i32\n    public init(v: ref/i32 during s, call: (ref/i32 during s) -> i32)\n        self.v = v\n        self.call = call@move\nfunc mid(q: ref/i32, y: ref/i32, w: ref/i32 during static) -> ref/i32 during y\n#    let t = j1(w, .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q", "origin q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref/i32 during static) -> ref/i32 during y\n#    let t = j1(w, .Some(w))\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q", "origin q outlives y")]
    [InlineData(First + Lower + "func mk(x: ref/i32 during q) -> ref/i32 during q => x\nfunc mid(q: ref/i32, y: ref/i32, w: ref/i32 during static) -> ref/i32 during y\n#    let t = j1(mk(w), .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q", "origin q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref/i32 during static) -> ref/i32 during y\n#    let t = j1(w, .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y\n        let e2 = func [u] () -> ref/i32 during y => u\n        return e2()\n    return e()\n", "q", "origin q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref/i32 during static) -> ref/i32 during y\n#    let t = j1(w, .None)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let e = func [g@move] (v: ref/i32 during (k.s and y)) -> ref/i32 during y => v\n    return e(q)\n", "q", "origin q outlives y")]
    [InlineData(First + Lower + "func mid(q: ref/i32, y: ref/i32, w: ref/i32 during static) -> ref/i32 during y\n#    let t0 = j1(w, .None)\n    let t = t0\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q", "origin q outlives y")]
    [InlineData(G5 + Lower + "func mid<s/T>(q: ref/i32, y: ref/i32, z: s/i32 during m) -> ref/i32 during y\n    s is owner or ref\n    origin m outlives y\n#    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(y), lv@move)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q @owner|q @ref", "origin q outlives y")] // SPEC 8.15.2, "Cases are never merged": k.s is y where s is owner, (y and m) where it is a borrow
    [InlineData(G5 + Lower + "func mid<s/T, r/U>(q: ref/i32, y: ref/i32, z: s/i32 during m, x: r/i32 during n) -> ref/i32 during y\n    s is owner or ref\n    r is owner or ref\n    origin m outlives y\n#    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(y), lv@move)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y => u\n    return e()\n", "q @owner,owner+owner,ref|q @ref,owner+ref,ref", "origin q outlives y")] // SPEC 8.15.2, "Cases are never merged": k.s is y, met with m where s is a borrow; r has no part in it
    [InlineData(G5 + Lower + "func mid<s/T>(q: ref/i32, y: ref/i32, z: s/i32 during m) -> ref/i32 during y\n    s is owner or ref\n    origin m outlives y\n#    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(y), lv@move)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let u: ref/i32 during (k.s and y) = q\n    let e = func [g@move, u] () -> ref/i32 during y\n        let e2 = func [u] () -> ref/i32 during y => u\n        return e2()\n    return e()\n", "q @owner|q @ref", "origin q outlives y")] // SPEC 8.15.2, "Cases are never merged": k.s is y where s is owner, (y and m) where it is a borrow
    [InlineData(G5 + Lower + "func mid<s/T>(q: ref/i32, y: ref/i32, z: s/i32 during m) -> ref/i32 during y\n    s is owner or ref\n    origin m outlives y\n#    var lv: s/i32 = z@move\n    let t = g5<s/i32>(.Some(y), lv@move)\n    var g: Option<D{k}> = .None\n        origin k.s outlives t\n    let e = func [g@move] (v: ref/i32 during (k.s and y)) -> ref/i32 during y => v\n    return e(q)\n", "q @owner|q @ref", "origin q outlives y")] // SPEC 8.15.2, "Cases are never merged": k.s is y where s is owner, (y and m) where it is a borrow
    [InlineData("func f(p: ref/i32, q: ref/i32, b: ref/i32, g: ref/i32, h: ref/i32, a: ref/i32) -> ref/i32 during g\n    origin b outlives g\n    origin b outlives h\n#    var s = b\n    var r = p\n    r = s\n    let e: ref/i32 during h = s\n    let u: ref/i32 during (r and q) = a\n    return s\n", "a", "origin a outlives q", "origin a outlives b")]
    [InlineData(EqualMk + "func f<t/U>(p: ref/i32, q: ref/i32, m: ref/i32) -> ref/i32 during q\n    t is owner\n    origin p outlives q\n#    var h: D{y} = D.init(p)\n    let x: Option<t/i32 during y.s> = .None\n    let c: D{z} = mk(p, x@move)\n    let w: ref/i32 during z.s = m\n    let g = func [w] () -> ref/i32 during q => w\n    return g()\n", "m", "origin m outlives p")]
    [InlineData(EqualMk + First + "func mn(a: ref/i32 during q, b: ref/i32 during q) -> ref/i32 during q => a\nfunc f<t/U>(p: ref/i32, q: ref/i32, m: ref/i32) -> ref/i32 during q\n    t is owner\n    origin p outlives q\n#    let k = j1(p, .None)\n    let w2 = mn(k, q)\n    let x: Option<t/i32 during w2> = .None\n    let c: D{z} = mk(p, x@move)\n    let w: ref/i32 during z.s = m\n    let g = func [w] () -> ref/i32 during q => w\n    return g()\n", "m", "origin m outlives p")]
    [InlineData("struct H {a}\n    public var x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\nfunc f(n: ref/i32, k: ref/i32, q: ref/i32) -> ref/i32 during (k and q)\n#    var t = H.init(k)\n    let u: ref/i32 during (t.a and q) = n\n    let g = func [u] () -> ref/i32 during (k and q) => u\n    return g()\n", "n", "origin n outlives k")]
    [InlineData("struct D {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct E {s}\n    public var o: Option<ref/i32 during s>\n    public init() => self.o = .None\nfunc f(p: ref/i32, g: ref/i32, a: ref/i32) -> ref/i32 during g\n    origin p outlives g\n#    var y = D.init(v: p)\n    var x = E.init()\n    let e: Option<ref/(ref/i32 during x.s) during g> = .None\n    let d = func [x@move, y@move] (w: ref/i32 during (x.s and y.s)) -> ref/i32 during (x.s and g) => w\n    return d(a)\n", "a", "origin a outlives g")]
    public void AMeetsInferredOperandReachesItsCandidate(string source, string at, params string[] twins)
    {
        var c = MirBuildTest.Compile(source.Replace("#", string.Empty, StringComparison.Ordinal) + Main);
        Assert.Equal([.. at.Split('|').Select(static x => $"UnprovenOriginRelation_Kd {x}")], at.Contains(" @", StringComparison.Ordinal) ? OriginsByCase(c) : Origins(c));
        Assert.All(twins, x => Assert.Empty(Origins(MirBuildTest.Compile(source.Replace("#", $"    {x}\n", StringComparison.Ordinal) + Main))));
    }

    // SPEC 15.3.6 ("In a meet that is an upper bound, such an operand gives nothing as well: the other operands give the candidate"), 8.15.2: x0 is (a and b) where s is a borrow and b where not, so wy
    // needs `y outlives b` in every case. meet-ref: a borrow of wy's own Origin at a gives `y outlives a` where s is a borrow. Labels, blind: .88, .90 / .90 (1225-m-rc).
    [Theory]
    [InlineData("meet-i", "", "    origin y outlives a\n", "UnprovenOriginRelation_Kd: let g: Option<ref/i32 during t> = .Some(wy)")]
    [InlineData("meet-ref-v", ", wm: Option<s/(ref/i32 during y) during a>", "    origin y outlives b\n", "")]
    [InlineData("meet-ref-i", ", wm: Option<s/(ref/i32 during y) during a>", "", "UnprovenOriginRelation_Kd: let g: Option<ref/i32 during t> = .Some(wy)")]
    public void AMeetWithAnOperandWithoutACandidateIsTheOthers(string form, string input, string given, string records)
    {
        var program = "func pick<s2/U>(wa: s2/U during a0, wb: ref/i32 during b0) -> ref/i32 during x0\n    s2 is owner or ref\n    origin (a0 and b0) outlives x0\n    return $abort(\"no\")\nfunc f<s/T>(wa: s/i32 during a" + input + ", wb: ref/i32 during b, wy: ref/i32 during y) -> i32\n    s is owner or ref\n" +
            given + "    let t = pick(wa@move, wb)\n" + CallOriginRelationTest.SomeWy + Main;
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // An operand that the premises prove `static` leaves the meet before the meet is judged (SPEC 15.2.2, 15.2.3; F's ruling 19): q has
    // `origin q outlives static`, so q equals `static`, (t and q) is t and (x.s and q) is x.s, and `= n` bounds that region (no meet on
    // the right), whose candidate then holds n. Read by `Owned` (j1 and D with keep), the use keep(u) is not proven: Binding's
    // UnprovenConstraint_Kd there, never an Origin relation failure (15.2.3); read as its candidate by a Closure (j1clo, dclo) or published
    // by an inferred result (j1pub), the relation to p is MIR's record; read by nothing outside the body (j1nk, dnk), the program is valid.
    // Every record is read, Binding's and MIR's (`records`: code and line:column, split at ` | `); each twin's premise makes it valid.
    [Theory]
    [InlineData(First + "func keep<T>(v: T) -> i32\n    T is Owned\n    return 0\nfunc f(p: ref/i32, q: ref/i32, n: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n#    var t = j1(p, .None)\n    let u: ref/i32 during (t and q) = n\n    return keep(u)\n", "UnprovenConstraint_Kd 10:12", "origin n outlives static")]
    [InlineData(Slot + "func keep<T>(v: T) -> i32\n    T is Owned\n    return 0\nfunc f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n#    var c: D{x} = D.init(v: p)\n    let u: ref/i32 during (x.s and q) = a\n    return keep(u)\n", "UnprovenConstraint_Kd 12:12", "origin a outlives static")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref/i32 during p\n    origin p outlives static\n    origin q outlives static\n#    var t = j1(p, .None)\n    let u: ref/i32 during (t and q) = n\n    let g = func [u] () -> ref/i32 during p => u\n    return g()\n", "UnprovenOriginRelation_Kd 7:48", "origin n outlives p")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref/i32 during p\n    origin p outlives static\n    origin q outlives static\n#    var c: D{x} = D.init(v: p)\n    let d = func [c@move] (w: ref/i32 during (x.s and q)) -> ref/i32 during p => w\n    return d(a)\n", "UnprovenOriginRelation_Kd 8:82", "origin a outlives p")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> ref/i32 during p\n    origin p outlives static\n    origin q outlives static\n#    var t = j1(p, .None)\n    let u: ref/i32 during (t and q) = n\n    let g = func [u] () => u\n    return g()\n", "UnprovenOriginRelation_Kd 8:12", "origin n outlives p")]
    [InlineData(First + "func f(p: ref/i32, q: ref/i32, n: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n    var t = j1(p, .None)\n    let u: ref/i32 during (t and q) = n\n    return u@follow\n", "")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n    origin p outlives static\n    origin q outlives static\n    var c: D{x} = D.init(v: p)\n    let u: ref/i32 during (x.s and q) = a\n    return u@follow\n", "")]
    public void AnOperandThePremisesProveStaticLeavesTheMeet(string source, string records, params string[] twins)
    {
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source.Replace("#", string.Empty, StringComparison.Ordinal) + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));
        Assert.All(twins, x => Assert.Empty(DiagnosticCorpus.LocatedRecords(source.Replace("#", $"    {x}\n", StringComparison.Ordinal) + Main)));
    }

    // The candidate is the region's value and no more (SPEC 15.3.6, 15.3.3): the meet of all its bounds, one node, where a is one of them
    // (TwoBounds); the meet on the right records no bound, so x.s stays p and c.v outlives p where a outlives q alone (cand-v); and what
    // the region itself outlives holds by its candidate (selfturn-v, r's value within x.s). A candidate that is or holds a local's borrow
    // gives no choice (pushfin, pushmix), one that holds a gives a (pusha), one slot takes a later value as its bound (push1loc), as the
    // exclusive borrow of a join's local does (letuniq), and a well-formedness relation whose shorter end is a call's omitted meet holds
    // (wf, wfarr); a call's open region whose one bound is a local's borrow gives no choice either (callfin).
    [Theory]
    [InlineData(TwoBounds)]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref/i32 during p\n    origin p outlives q\n    origin a outlives q\n    var c: D{x} = D.init(v: p)\n    let d = func [c@move] (w: ref/i32 during (x.s and q)) -> ref/i32 during p => c.v\n    return d(a)\n")]
    [InlineData(Slot + "func f(p: ref/i32, q: ref/i32) -> ref/i32 during q\n    origin p outlives q\n    var c: D{x} = D.init(v: p)\n    var r = c.v\n" + Carried + "    return d(r)\n")]
    [InlineData(Merge + "func f() -> i32\n    let m: i32 = 1\n    let n: i32 = 2\n    var h = Merge.init(l: m@ref, r: m@ref)\n    h.push(n@ref)\n    return h.last@follow\n")]
    [InlineData(Merge + "func f(p: ref/i32) -> i32\n    let m: i32 = 1\n    let n: i32 = 2\n    var h = Merge.init(l: p, r: m@ref)\n    h.push(n@ref)\n    return h.last@follow\n")]
    [InlineData(Merge + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n    var h = Merge.init(l: p, r: q)\n    h = Merge.init(l: a, r: q)\n    h.push(a)\n    return h.last@follow\n")]
    [InlineData(Slot + "func pick2<T>(x: ref/T, y: ref/T) -> ref/T => x\nfunc f(bx: ref/(D{x}), by: ref/(D{y})) -> i32\n    var m1 = bx\n    var m2 = by\n    let t = pick2(m1, m2)\n    return t@follow.v@follow\n")]
    [InlineData("struct Cell {s}\n    public var v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n    public func set(self: uniq/Self, w: ref/i32 during s) => self.v = w\nfunc f(p: ref/i32) -> i32\n    let n: i32 = 1\n    var h = Cell.init(v: p)\n    h.set(n@ref)\n    return h.v@follow\n")]
    [InlineData("func both(a: ref/i32, b: ref/i32) -> ref/i32 => a\nfunc f(p: ref/i32, q: ref/i32, a: ref/i32) -> i32\n    var r = p\n    var slot = both(r, q)\n    let w = slot@uniq\n    w@follow = a\n    return slot@follow\n")]
    [InlineData("func pick2<T>(x: ref/T, y: ref/T) -> ref/T => x\nfunc f(xs: ref/Array<ref/i32 during s> during a, ys: ref/Array<ref/i32 during t> during b) -> i32\n    origin s outlives a\n    origin t outlives b\n    var m1 = xs\n    var m2 = ys\n    var t = pick2(m1, m2)\n    t = m2\n    return t@follow.length@i32\n")]
    [InlineData(First + "func f(r: ref/i32, n: ref/i32) -> i32\n    let one: i32 = 1\n    let t = j1(one@ref, .None)\n    let u: ref/i32 during (t and r) = n\n    return u@follow\n")]
    public void ACandidateIsNoBoundOfItsRegion(string source)
        => Assert.Empty(Origins(MirBuildTest.Compile(source + Main)));

    // The nested-body limit (U3-design.md's N4): an enclosing body's call region is Fixed in a Closure's body, where only the enclosing
    // body's rows decide it, so a failing chain with such an end is the located Unsupported_Kd at the chain's site: Refuted at a target
    // region (a literal's Borrow through pick into the Closure's result) and Unknown at a target region (a captured parameter returned).
    // Unknown at a source region (hole9's `a outlives static` in the Closure's body) left this theory with PLAN G1862, which fixes hole9's
    // `a` at its call (AFailingChainAtAFixedCallRegionIsItsOwnRecord); no row reaches that path now. No valid program reached it since
    // PLAN G942: its valid witness, h9h (hole9_ok with `d` and `e` also named inside a Function Type `h`), opens them by the direction of
    // the bound each position gives (SPEC 15.3.6, 10.8), as hole9_ok, and is accepted (a CallOriginRelationTest row), as is each valid
    // variant tried in its place, with a fixed input on `a`, `b`, `d` or `e`.
    [Theory]
    [InlineData(RegionMk + "func pick(x: ref/i32 during s, y: ref/i32 during s) -> ref/i32 during s => x\nfunc k(t: ref/i32, u: ref/i32) -> i32\n    return mk(.None, t, func [] (v) => pick(v, 7@ref))\n", "Unsupported_Kd pick(v, 7@ref)")]
    [InlineData(RegionMk + "func k(t: ref/i32, u: ref/i32) -> i32\n    return mk(.None, t, func [u] (v) => u)\n", "Unsupported_Kd u")]
    public void AFailingChainAtAnEnclosingCallRegionIsTheLocatedLimit(string source, string problem)
        => Assert.Equal([problem], Origins(MirBuildTest.Compile(source + Main)));

    // RS-7f c1b-2, option (A) (until RS-7f c2's per-case reading, PLAN G2760; SPEC 15.6.5 "in a nested body it is a fixed Origin equal to
    // that candidate"):
    // an enclosing `let` region with a value per Semantics case (LocalRegions' CasedValue) is a region whose value only its own body decides,
    // like a call region still forming, so the view's row 6 marks it (EnclosingUnread) and a failing chain at it in a Closure's body is the
    // located limit, valid (the attacker's 13, labels-g1x.tsv) or not (the 31, relabelled I); so in a named nested function's body (f3-fn-v,
    // another nested body under the same rule; dev's UnprovenOriginRelation_Kd on a valid form). A region with one value in every case is no
    // such region (its chain is its own record), and a chain at a cased region that holds stays accepted. Its own body reads it per case
    // (ReadByCase; row 6 is only that reading's nested complement), so a failing relation there keeps its record (f5-own-i). Labels:
    // artifacts/units/rs-7/c1b2/review-m/labels.tsv (the Middle's, from SPEC before the cells).
    [Theory]
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives p\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, nu, .Some(wa))\n    let e: Option<ref/i32 during y.s> = .None\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n", "")] // g-ua-0-arg-x-cp-v: V, accepted: RS-7f c2 reads the enclosing `let` region (R-7's pairs) in each case, so the located limit goes (blind U/f-blind-1221i)
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    var m = wa\n    let b: (Option<D{y}>, Option<s/i32 during y.s>) = (.None, .Some(m))\n    let e: Option<ref/i32 during y.s> = .Some(x)\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n", "UnprovenOriginRelation_Kd z")] // g-m-up-arg-x-0-v: I (no candidate where s is owner): the failing chain's own record, the limit gone (RS-7f c2 reads the enclosing `let` region in each case; blind U/f-blind-1221i)
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner\n    origin c outlives a\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, nu, .Some(wa))\n    let e: Option<ref/i32 during y.s> = .None\n    let h = func [e] (z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n", "UnprovenOriginRelation_Kd z")] // g-ua-0-arg-o-ca-i: I, y.s is u.s in its one case: its own record
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c, xq: ref/i32 during q) -> i32\n    s is owner or ref\n    origin p outlives q\n    origin a outlives q\n    var v: D{u} = D.init(wp)\n    let nu: Option<ref/i32 during u.s> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, nu, .Some(wa))\n    let e: Option<ref/i32 during y.s> = .None\n    let h = func [e] () -> Option<ref/i32 during q> => e\n    return 0\n", "")] // g-ua-0-clo-x-pqaq-v: V, the chain at the cased region holds
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    origin c outlives p\n    let np: Option<ref/i32 during p> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, np, .Some(wa))\n    func g(z: ref/i32 during c) -> ref/i32 during y.s => z\n    return 0\n", "")] // f3-fn-v: V, accepted: RS-7f c2 reads the enclosing `let` region (y.s is p where s is owner, (p and a) where s is ref; `c outlives p`) in each case, so the located limit goes (blind U/f-blind-1221i)
    [InlineData("struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(wp: ref/i32 during p, wa: s/i32 during a, x: ref/i32 during c) -> i32\n    s is owner or ref\n    let np: Option<ref/i32 during p> = .None\n    let b: (Option<D{y}>, Option<ref/i32 during y.s>, Option<s/i32 during y.s>) = (.None, np, .Some(wa))\n    let r: ref/i32 during y.s = x\n    return 0\n", "UnprovenOriginRelation_Kd x | UnprovenOriginRelation_Kd x")] // f5-own-i: I, in y.s's own body: `c outlives p` where s is owner, `c outlives (p and a)` where s is ref, one problem per case (one published record, its Note naming the other case)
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
    [InlineData("func constant() -> ref/i32 during s => $abort(\"never\")\nfunc f() -> i32\n    let k: ref/i32 = constant()\n    let g = func () -> ref/i32 during static => k\n    return 0\n", "UnprovenOriginRelation_Kd k")]
    [InlineData("func constant() -> ref/i32 during s => $abort(\"never\")\nfunc choose(x: ref/i32 during a, y: ref/i32 during b) -> ref/i32 during (a and b) => x\nfunc f(p: ref/i32) -> i32\n    let k = choose(constant(), p)\n    let g = func () -> ref/i32 during p => k\n    return 0\n")] // V: blind .90: constant()'s region has no candidate and gives the meet nothing, so k is p
    [InlineData("func keep0(x: Option<ref/(ref/i32 during k) during c>) -> ref/i32 during k => $abort(\"no\")\nfunc f(p: ref/i32) -> i32\n    var a = p\n    let r = keep0(.Some(a@ref))\n    let g = func [r] (q: ref/i32) -> ref/i32 during q => r\n    return 0\n", "UnprovenOriginRelation_Kd r")]
    [InlineData(Hole9, "UnprovenOriginRelation_Kd v")] // SPEC 15.6.5: "the relation that leads into its last end fails", v's fit, which brings the bound (blind .65 for the place, 1225dz)
    public void AFailingChainAtAFixedCallRegionIsItsOwnRecord(string source, params string[] problems)
        => Assert.Equal(problems, Origins(MirBuildTest.Compile(source + Main)));

    // The law's cost (MirOrigins.Meets.cs): Work grows linearly in a close's choices, the product of its operands' bound counts (the
    // product row, C-49 re-check N1: `a` with k bounds and `d` with 8, so 8k choices); in the calls with a meet argument in one body; and
    // in a chain of nested meets whose operands each have two comparable bounds (`origin r outlives q`, C-38's row), where an entered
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
        long[] work = [.. new[] { 10, 20, 40 }.Select(static n => MeetWork("func f(n: i32, d: ref/i32, e: ref/i32, r: ref/i32) -> Option<ref/i32 during r>\n    origin d outlives e\n" +
            "    origin d outlives r\n" + Each(n, static i => $"    var b{i}: Option<ref/i32> = .None\n    let k{i}: Option<ref/i32 during e> = b{i}\n") + "    let m0 = b0\n" +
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
        var c = MirBuildTest.Compile(DistinctMk + "func k1(r: ref/i32, q: ref/i32, ur: uniq/(ref/i32 during r), uq: uniq/(ref/i32 during q)) -> i32\n" +
            "    let short = 2\n    return mk(.None, .None, short@ref, ur, uq)\nfunc k2(r: ref/i32, q: ref/i32, e: ref/i32, ur: uniq/(ref/i32 during r), " +
            "uq: uniq/(ref/i32 during q)) -> i32\n    return mk(.None, .None, e, ur, uq)\n" + Product(4, 4) + Nested(4) +
            TwoBounds.Replace("func f", "func h1", StringComparison.Ordinal) +
            CaseBounds[Slot.Length..].Replace("func f", "func h2", StringComparison.Ordinal).Replace("#", "    origin a outlives q\n", StringComparison.Ordinal) + Main);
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

    // `x: (a and d)` with a bounded by k forcing references to r1..rk and d by m to q1..qm, given o under `origin o outlives qj`: valid.
    private static string Product(int k, int m)
    {
        var ends = Enumerable.Range(1, k).Select(static i => ("a", $"r{i}")).Concat(Enumerable.Range(1, m).Select(static i => ("d", $"q{i}"))).ToArray();
        var mk = string.Join(", ", ends.Select(static x => $"p{x.Item2}: Option<ref/(ref/i32 during {x.Item1}) during f{x.Item2}>, y{x.Item2}: uniq/(ref/i32 during f{x.Item2})"));
        var parameters = string.Join(", ", ends.Select(static x => $"{x.Item2}: ref/i32, u{x.Item2}: uniq/(ref/i32 during {x.Item2})"));
        var premises = string.Concat(Enumerable.Range(1, m).Select(static i => $"    origin o outlives q{i}\n"));
        return $"func mkp({mk}, x: ref/i32 during (a and d)) -> i32 => 0\nfunc f(o: ref/i32, {parameters}) -> i32\n{premises}" +
            $"    return mkp({string.Join(", ", ends.Select(static x => $".None, u{x.Item2}"))}, o)\n";
    }

    // A chain of n nested meets: a0 bounded by r and q, each ai (i > 0) by (a(i-1) and hi), hi by r and q; x during an, given r: valid.
    private static string Nested(int n)
    {
        var mk = new List<string> { "p0: Option<ref/(ref/i32 during a0) during b0>, y0: uniq/(ref/i32 during b0), w0: Option<ref/(ref/i32 during a0) during c0>, z0: uniq/(ref/i32 during c0)" };
        mk.AddRange(Enumerable.Range(1, n).Select(static i => $"m{i}: Option<ref/(ref/i32 during a{i}) during (a{i - 1} and h{i})>, p{i}: Option<ref/(ref/i32 during h{i}) during b{i}>, " +
            $"y{i}: uniq/(ref/i32 during b{i}), w{i}: Option<ref/(ref/i32 during h{i}) during c{i}>, z{i}: uniq/(ref/i32 during c{i})"));
        var args = new List<string> { ".None, ur0, .None, uq0" };
        args.AddRange(Enumerable.Range(1, n).Select(static i => $".None, .None, ur{i}, .None, uq{i}"));
        return $"func mkn({string.Join(", ", mk)}, x: ref/i32 during a{n}) -> i32 => 0\nfunc g(r: ref/i32, q: ref/i32, {Forcing(n + 1)}) -> i32\n" +
            $"    origin r outlives q\n    return mkn({string.Join(", ", args)}, r)\n";
    }

    // n pairs of forcing references to r and q, one pair per use.
    private static string Forcing(int n) => string.Join(", ", Enumerable.Range(0, n).Select(static i => $"ur{i}: uniq/(ref/i32 during r), uq{i}: uniq/(ref/i32 during q)"));

    // The stratum's work on the body f or g, a valid one.
    private static long MeetWork(string source)
    {
        var name = source.Contains("func g(", StringComparison.Ordinal) ? "g" : "f";
        var (origins, _, c) = Judged(source, name);
        Assert.Empty(Origins(c));
        return origins.Work;
    }
}
