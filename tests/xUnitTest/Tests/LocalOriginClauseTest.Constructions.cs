// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.6.4 steps 1 and 3, 15.3.6 (PLAN G966; DECISIONS R7-M321): the Origins that a construction's arguments give are the meet of all
// their upper bounds, its Type's own clauses among them, as a function's and an Enum Case's are. Labels from SPEC before the runs
// (artifacts/units/g966/coverage.md; the rows' names are its programs').
public partial class LocalOriginClauseTest
{
    private const string RelHeader = "    Self is Copy\n    origin a outlives b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n";

    private const string RelMembers = "    public func conv(self: ref/Self, y: ref/i32 during a) -> ref/i32 during b => y\n    public func pick(self: ref/Self, y: ref/i32 during b) -> ref/i32 during b => y\n    public func n(self: ref/Self) -> i32 => 0\n";

    private const string Rel = "struct Rel {a, b}\n" + RelHeader + RelMembers;

    private const string Equal = "struct Eq {a, b}\n    Self is Copy\n    origin a == b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n" + RelMembers;

    // `a` is given by no argument at `.None`.
    private const string Waiting = "struct Wa {a, b}\n    Self is Copy\n    origin a outlives b\n    public let v: Option<ref/i32 during a>\n    public let w: ref/i32 during b\n    public init(v: Option<ref/i32 during a>, w: ref/i32 during b)\n        self.v = v\n        self.w = w\n";

    private const string ChainOfThree = "struct Th {a, b, c}\n    origin a outlives b\n    origin b outlives c\n    public let v: ref/i32 during a\n    public let w: Option<ref/i32 during b>\n    public let u: ref/i32 during c\n    public init(v: ref/i32 during a, w: ref/i32 during b, u: ref/i32 during c)\n        self.v = v\n        self.w = .Some(w)\n        self.u = u\n" +
        "    public init(v: ref/i32 during a, o: Option<ref/i32 during b>, u: ref/i32 during c)\n        self.v = v\n        self.w = o\n        self.u = u\n    public func pick(self: ref/Self, y: ref/i32 during c) -> ref/i32 during c => y\n";

    // `b` is invariant.
    private const string InvariantSlot = "struct Iv {a, b, c}\n    origin a outlives b\n    origin b outlives c\n    public let v: ref/i32 during a\n    public let w: Option<uniq/(ref/i32 during b) during c>\n    public init(v: ref/i32 during a, w: uniq/(ref/i32 during b) during c)\n        self.v = v\n        self.w = .Some(w@move)\n    public init(v: ref/i32 during a)\n        self.v = v\n        self.w = .None\n";

    private const string PairLayer = "struct Pr<s/T> {a, b}\n    s is ref or uniq\n    origin a outlives b\n    public let v: s/T during a\n    public let w: ref/i32 during b\n    public init(v: s/T during a, w: ref/i32 during b)\n        self.v = v@move\n        self.w = w\n    public func pick(self: ref/Self, y: ref/i32 during b) -> ref/i32 during b => y\n";

    // `w` may hold the first argument: the contract states `a outlives b`.
    private const string HoldsFirst = "struct Sw {a, b}\n    origin a outlives b\n    public let w: ref/i32 during b\n    public init(v: ref/i32 during a, w: ref/i32 during b) => self.w = v\n";

    private const string Sourced = "contract Source\n    associate Item\nstruct Cur {at}\n    Self is Source\n    associate Item is ref/i32 during at\n    public let item: ref/i32 during at\n    public init(item: ref/i32 during at) => self.item = item\n";

    // The owner's own Constraint reads `b` by identity.
    private const string Identity = Sourced + "struct As<T> {a, b}\n    origin a outlives b\n    T is Source\n    T.(Source).Item is ref/i32 during b\n    public let v: ref/i32 during a\n    public let w: ref/i32 during b\n    public let c: T\n    public init(v: ref/i32 during a, w: ref/i32 during b, c: T)\n        self.v = v\n        self.w = w\n        self.c = c@move\n";

    private const string Low = "func low(r: Rel) -> ref/i32 during r.b => r.w\n";

    private const string RawBorrow = "func f(x: ref/i32, t: ref/i32, p: raw/i32) -> ref/i32 during t\n{o}    unsafe\n        let u = (*p)@ref\n";

    private const string Unproven = "UnprovenOriginRelation_Kd: ";

    // Each row: its program without `main`, and its records.
    public static TheoryData<string, string, string> ConstructionRows => new()
    {
        // `b` is `(t and x)`: a temporary, a local beside a `var`, a payload, a Closure's body, a result, an argument, one equal slot, a
        // generic owner and the owner's own body.
        { "tmp-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32 => Rel.init(v: x, w: t).n()\n", string.Empty },
        { "conv-i", Rel + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t => Rel.init(v: x, w: t).conv(x)\n", Unproven + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t => Rel.init(v: x, w: t).conv(x)" },
        { "varw-v", Rel + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t\n    var b1 = t\n    let r = Rel.init(v: x, w: b1)\n    return b1\n", string.Empty },
        { "leakvar-i", Rel + "func f(t: ref/i32) -> ref/i32 during t\n    let n: i32 = 1\n    var a1 = n@ref\n    var b1 = t\n    return Rel.init(v: a1, w: b1).conv(a1)\n", "UnsatisfiedOriginRelation_Kd: return Rel.init(v: a1, w: b1).conv(a1)" },
        { "opt-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let o: Option<Rel> = .Some(Rel.init(v: x, w: t))\n    return 0\n", string.Empty },
        { "capin-v", Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let c = func [x, t] () -> i32 => Rel.init(v: x, w: t).n()\n    return c()\n", string.Empty },
        { "retn-v", Rel + "func f(x: ref/i32, t: ref/i32) -> Rel{r}\n    origin r.a == x\n    origin r.b == (x and t)\n    return Rel.init(v: x, w: t)\n", string.Empty },
        { "ht-v", Rel + "func take(r: Rel) -> i32 => 0\nfunc f(x: ref/i32, t: ref/i32) -> i32 => take(Rel.init(v: x, w: t))\n", string.Empty },
        { "eq-v", Equal + "func f(x: ref/i32, t: ref/i32) -> i32 => Eq.init(v: x, w: t).n()\n", string.Empty },
        { "eq-i", Equal + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t => Eq.init(v: x, w: t).pick(t)\n", Unproven + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t => Eq.init(v: x, w: t).pick(t)" },
        { "gen-v", "struct Gr<T> {a, b}\n    origin a outlives b\n    public let v: ref/T during a\n    public let w: ref/T during b\n    public init(v: ref/T during a, w: ref/T during b)\n        self.v = v\n        self.w = w\n    public func n(self: ref/Self) -> i32 => 0\nfunc f(x: ref/i32, t: ref/i32) -> i32 => Gr.init(v: x, w: t).n()\n", string.Empty },
        { "selfin-v", Rel + "    public func again(self: ref/Self, y: ref/i32) -> i32 => Rel.init(v: y, w: self.w).n()\n", string.Empty },
        { "c3s-v", Ordered + "func m() -> i32\n    let k = 1\n    let p = S.init(k@ref, k@ref)\n    return 0\n", string.Empty }, // two finite Origins (PLAN G1459)

        // A chain, also through a slot that no argument gives, a container's slot and a derived Type's own clause.
        { "ch-v", ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (x and t and z) => Th.init(v: x, w: t, u: z).pick(z)\n", string.Empty },
        { "ch-i", ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (t and z) => Th.init(v: x, w: t, u: z).pick(z)\n", Unproven + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (t and z) => Th.init(v: x, w: t, u: z).pick(z)" },
        { "chm-v", ChainOfThree + "func f(x: ref/i32, z: ref/i32) -> ref/i32 during (x and z) => Th.init(v: x, o: .None, u: z).pick(z)\n", string.Empty },
        { "chm-i", ChainOfThree + "func f(x: ref/i32, z: ref/i32) -> ref/i32 during z => Th.init(v: x, o: .None, u: z).pick(z)\n", Unproven + "func f(x: ref/i32, z: ref/i32) -> ref/i32 during z => Th.init(v: x, o: .None, u: z).pick(z)" },
        { "ctown-v", "struct Ct {a, b}\n    public let z: (ref/i32 during a, ref/i32 during b)\n    public struct In {c}\n        origin b outlives c\n        public let w: ref/i32 during b\n        public let u: ref/i32 during c\n        public init(w: ref/i32 during b, u: ref/i32 during c)\n            self.w = w\n            self.u = u\n        public func n(self: ref/Self) -> i32 => 0\nfunc f(t: ref/i32, z: ref/i32) -> i32 => Ct.In.init(w: t, u: z).n()\n", string.Empty },
        { "bs-v", "open struct Ba {a, b}\n" + RelHeader + "struct De {d, e}: Ba{s}\n    origin s.a == d\n    origin s.b == e\n    origin d outlives e\n    public init(v: ref/i32 during d, w: ref/i32 during e): base(v: v, w: w) => ()\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    let o = De.init(v: x, w: t)\n    return 0\n", string.Empty },

        // A slot's value is judged where it goes: a fixed invariant slot, a pair's layer, a Loan.
        { "iwfix-v", InvariantSlot + "func f(x: ref/i32, w: uniq/(ref/i32 during k))\n    origin x outlives k\n    let r = Iv.init(v: x, w: w@move)\n", string.Empty },
        { "iwfix-i", InvariantSlot + "func f(x: ref/i32, w: uniq/(ref/i32 during k))\n    let r = Iv.init(v: x, w: w@move)\n", Unproven + "let r = Iv.init(v: x, w: w@move)" },
        { "prgen-v", PairLayer + "func f<s/T>(v: s/T during k, t: ref/i32) -> ref/i32 during (k and t)\n    s is ref or uniq\n    return Pr.init(v: v@move, w: t).pick(t)\n", string.Empty },
        { "prgen-i", PairLayer + "func f<s/T>(v: s/T during k, t: ref/i32) -> ref/i32 during t\n    s is ref or uniq\n    return Pr.init(v: v@move, w: t).pick(t)\n", Unproven + "return Pr.init(v: v@move, w: t).pick(t)" },
        { "loanloc-v", HoldsFirst + "func f(t: ref/i32) -> i32\n    var n: i32 = 1\n    let w = Sw.init(v: n@ref, w: t).w\n    let k = w@follow\n    n = 5\n    return k\n", string.Empty },
        { "loanloc-i", HoldsFirst + "func f(t: ref/i32) -> i32\n    var n: i32 = 1\n    let w = Sw.init(v: n@ref, w: t).w\n    n = 5\n    return w@follow\n", "ComparisonLoanConflict_Kd: n = 5" },

        // A raw Borrow has no bound, so its clause always holds, but what enters at `a` leaves at `b`: the chain x -> a -> b -> t is the
        // result's (each -i accepted before; ancl and relopt with PLAN G1997's source of a raw Borrow). The holder alone stays valid.
        { "anct-i", Rel + RawBorrow.Replace("{o}", string.Empty) + "        var b1 = t\n        return Rel.init(v: u@follow@ref, w: b1).conv(x)\n", Unproven + "return Rel.init(v: u@follow@ref, w: b1).conv(x)" },
        { "anct-v", Rel + RawBorrow.Replace("{o}", "    origin x outlives t\n") + "        var b1 = t\n        return Rel.init(v: u@follow@ref, w: b1).conv(x)\n", string.Empty },
        { "ancb-i", Rel + RawBorrow.Replace("{o}", string.Empty) + "        var b1 = t\n        let r = Rel.init(v: u@follow@ref, w: b1)\n        return r.conv(x)\n", Unproven + "return r.conv(x)" },
        { "ancb-v", Rel + RawBorrow.Replace("{o}", string.Empty) + "        var b1 = t\n        let r = Rel.init(v: u@follow@ref, w: b1)\n        let z = r.conv(x)\n        return b1\n", string.Empty },
        { "ancl-i", Rel + RawBorrow.Replace("{o}", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        return r.conv(x)\n", Unproven + "return r.conv(x)" },
        { "relopt-i", Rel + RawBorrow.Replace("{o}", string.Empty) + "        let o = Option.Some(Rel.init(v: u@follow@ref, w: t))\n        match o\n            .Some(let r) => return r.conv(x)\n            .None => return t\n", Unproven + ".Some(let r) => return r.conv(x)" },

        // Kept: a slot that the expected result or a written Type fixes, and one beside a slot that no argument gives.
        { "wi-v", InvariantSlot + "func f(x: ref/i32, k: ref/i32) -> Iv{r}\n    origin x outlives k\n    origin r.a == x\n    origin r.b == k\n    origin r.c == k\n    return Iv.init(v: x)\n", string.Empty },
        { "gbt-i", Rel + "func f(x: ref/i32, t: ref/i32) -> i32\n    let o = (Rel{s}).init(v: x, w: t)\n        origin s.b == t\n    return 0\n", Unproven + "let o = (Rel{s}).init(v: x, w: t)" }, // The clause over the `let`'s region is the construction's row (R7-M318).
        { "noneret-v", Waiting + "func f(t: ref/i32) -> ref/i32 during t\n    let o = Wa.init(v: .None, w: t)\n    return o.w\n", string.Empty },
        { "nonecp-v", Waiting + "func f(t: ref/i32) -> i32\n    let o = Wa.init(v: .None, w: t)\n    let c = func [o] () -> ref/i32 during t => o.w\n    return c()@follow\n", string.Empty },

        // A longer end that the premises prove is no operand (SPEC 15.2.2): `b` stays `t` for an identity, the owner's own Constraint's, a
        // later call's and a conditional conformance's. `asraw`: no premise bounds a raw Borrow, so `b` is `(t and u)` and the identity is
        // unproven, sound (named in DECISIONS R7-M321 with the next group's class).
        { "asret-v", Rel + "func f(x: ref/i32, t: ref/i32) -> ref/i32 during t\n    origin x outlives t\n    var r = Rel.init(v: x, w: t)\n    return r.w\n", string.Empty },
        { "as-v", Identity + "func f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    let r = As.init(v: x, w: t, c: Cur.init(item: t))\n    return r.w@follow\n", string.Empty },
        { "aswf-v", Identity + "func f(z: ref/(ref/i32 during x) during t, y: ref/i32 during t) -> i32\n    let r = As.init(v: z@follow, w: y, c: Cur.init(item: y))\n    return r.w@follow\n", string.Empty },
        { "asfn-v", Rel + Sourced + "func pair<T>(r: Rel{s}, c: T) -> i32\n    T is Source\n    T.(Source).Item is ref/i32 during s.b\n    return 0\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    return pair(Rel.init(v: x, w: t), Cur.init(item: t))\n", string.Empty },
        { "when-v", Rel + "contract Shown\nstruct Cur<T> {at}\n    Self is Shown when T is ref/i32 during at\n    public let item: T\n    public let o: ref/i32 during at\n    public init(item: T, o: ref/i32 during at)\n        self.item = item@move\n        self.o = o\nfunc show<S>(s: S) -> i32\n    S is Shown\n    return 0\nfunc f(x: ref/i32, t: ref/i32) -> i32\n    origin x outlives t\n    let r = Rel.init(v: x, w: t)\n    return show(Cur.init(item: r.w, o: t))\n", string.Empty },
        { "asraw", Identity + "func f(t: ref/i32, p: raw/i32) -> i32\n    unsafe\n        let q = (*p)@ref\n        let r = As.init(v: q, w: t, c: Cur.init(item: t))\n        return r.w@follow\n", "UnprovenConstraint_Kd: let r = As.init(v: q, w: t, c: Cur.init(item: t))" },

        // A Closure that carries the value: what entered a `var` of the Type at `a` does not leave at `b` (clo, clow; PLAN G1995 judges the
        // holder). A raw Borrow's Origin, or a call's that no input gives, is fixed in the Closure without a premise (SPEC 15.6.5), so its
        // written result is unproven, sound and named (ancclo, constclo), as a function's and a Case's.
        { "clo-i", Rel.Replace("public let v", "public var v") + "func mix(r: Rel{s}) -> ref/i32 during s.b => r.v\nfunc f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (t and x)\n    var r = Rel.init(v: x, w: t)\n    r.v = z\n    let c = func [r] () => mix(r)\n    return c()\n", Unproven + "return c()" },
        { "clow-i", Rel.Replace("public let v", "public var v") + "func mix(r: Rel{s}) -> ref/i32 during s.b => r.v\nfunc f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (t and x)\n    var r = Rel.init(v: x, w: t)\n    r.v = z\n    let c = func [r] () -> ref/i32 during (t and x) => mix(r)\n    return c()\n", Unproven + "let c = func [r] () -> ref/i32 during (t and x) => mix(r)" },
        { "ancclo", Rel + Low + RawBorrow.Replace("{o}", string.Empty) + "        let r = Rel.init(v: u@follow@ref, w: t)\n        let c = func [r] () -> ref/i32 during t => low(r)\n        return c()\n", Unproven + "let c = func [r] () -> ref/i32 during t => low(r)" },
        { "constclo", Rel + Low + "func mkc() -> ref/i32 during s => $abort(\"n\")\nfunc f(t: ref/i32) -> ref/i32 during t\n    let r = Rel.init(v: mkc(), w: t)\n    let c = func [r] () -> ref/i32 during t => low(r)\n    return c()\n", Unproven + "let c = func [r] () -> ref/i32 during t => low(r)" },
    };

    [Theory]
    [MemberData(nameof(ConstructionRows))]
    public void AConstructionsOriginsAreBoundedByItsTypesClauses(string name, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, body + Main, records);

    // A warm rebind of a construction whose Type's clauses bound its Origins, a chain of three slots too, allocates nothing.
    [Theory]
    [InlineData(Rel + "func f(x: ref/i32, t: ref/i32) -> i32 => Rel.init(v: x, w: t).n()\n")]
    [InlineData(ChainOfThree + "func f(x: ref/i32, t: ref/i32, z: ref/i32) -> ref/i32 during (x and t and z) => Th.init(v: x, w: t, u: z).pick(z)\n")]
    [Trait("Purpose", "Allocation")]
    public void WarmConstructionClauseBindingAllocatesNothing(string body)
    {
        var c = CompilationTestHelper.Parse(body + Main);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }
}
