// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.3.3, 23.1.2 (DECISIONS BU-68): a declaration's failed clause leaves Unbound the slots it names, and what reads such a slot rests
// on the clause's record; a failure beside it is reported.
public partial class OriginRelationDiagnosticTest
{
    private const string Pair = "struct P {origin s, origin t}\n    public let r: ref{s}/i32\n    public let q: ref{t}/i32\n" +
        "    public init(r: ref{s}/i32, q: ref{t}/i32)\n        self.r = r\n        self.q = q\n";

    private const string Unsatisfied = nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) + " ";

    private const string SlotV = "struct V {origin source}\n    public let value: ref{source}/i32\n" +
        "    public init(value: ref{source}/i32) => self.value = value\n";

    private const string GenericV = "struct V<T> {origin source}\n    public let value: ref{source}/T\n" +
        "    public init(value: ref{source}/T) => self.value = value\n";

    private const string PickResting = "func pick(x: V) -> V{origin r}\n    origin r outlives zz\n    return x@move\n";

    // SPEC 23.1.2, 15.6.5 (R7-O2 A4-L, the Middle's Q-C): the whole located record list, beside OriginRecords' filter, of a local
    // whose own Tuple puts its omitted slot below a (bu68_r6c: I), of the same program without the annotation (bu68_un: I) and as a `var`
    // local (bu68_var: I). l's Borrow reaches a through p.q, Refuted; that relation passes no Loan (15.6.5), so nothing conflicts at `l`'s
    // end.
    [Theory]
    [InlineData(Pair + "func f(a: ref/i32) -> ref{a}/i32\n    let l = 5\n    let p: (P{s: origin xS, t: origin xT}, Option<ref{xT}/ref{a}/i32>) = (P.init(a, l@ref), .None)\n    return p.0.q\n", "UnsatisfiedOriginRelation_Kd 10:12")]
    [InlineData(Pair + "func f(a: ref/i32) -> ref{a}/i32\n    let l = 5\n    let p = P.init(a, l@ref)\n    return p.q\n", "UnsatisfiedOriginRelation_Kd 10:12")]
    [InlineData(Pair + "func f(a: ref/i32) -> ref{a}/i32\n    let l = 5\n    var p: P{s: origin xS, t: origin xT} = P.init(a, l@ref)\n    let e0: Option<ref{xT}/ref{a}/i32> = .None\n    return p.q\n", "UnsatisfiedOriginRelation_Kd 11:12")]
    public void ALocalsBorrowThroughItsSlotHasItsWholeRecordList(string source, string records)
        => Assert.Equal(records, string.Join("; ", DiagnosticCorpus.LocatedRecords(source + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    /// <summary>Gets each declaration whose failed clause leaves a slot of its Types Unbound, with uses of those Types outside it, the
    /// clause as written and its repair (the valid twin).</summary>
    public static TheoryData<string, string, string> UsesOfARestingSlot => new()
    {
        // A result slot: callers that return the result through an equality and borrow out of it.
        {
            SlotV + "func pick(x: V) -> V{origin r}\n    origin r outlives zz\n    return x@move\n" +
            "func pass(y: V) -> V{y.source}\n    return pick(y@move)\n" +
            "func borrowIt(y: V) -> ref{y.source}/i32\n    let z = pick(y@move)\n    return z.value\n",
            "r outlives zz", "r outlives x.source\n    origin x.source outlives r"
        },

        // A call argument: the callee's result has the argument's Origin.
        {
            SlotV + PickResting + "func idr(v: ref/i32) -> ref{v}/i32 => v\n" +
            "func argBorrow(y: V) -> ref{y.source}/i32\n    let z = pick(y@move)\n    return idr(z.value)\n",
            "r outlives zz", "r outlives x.source\n    origin x.source outlives r"
        },

        // A parameter slot between two bound clauses.
        {
            SlotV + "func ch(x: ref/i32, y: ref/i32, v: V{origin p}) -> ref{x}/i32\n    origin p outlives zz\n" +
            "    origin y outlives p\n    origin p outlives x\n    return y\n" +
            "func chUse(a: ref/i32) -> ref{a}/i32 => ch(a, a, V.init(a))\n",
            "    origin p outlives zz\n", string.Empty
        },

        // One slot of a Tuple result, a clause that ends in `and`.
        {
            SlotV + "func dup(x: ref/i32) -> (V{origin r}, V{origin s})\n    origin r outlives s and\n    origin s outlives x\n    origin x outlives s\n" +
            "    return (V.init(x), V.init(x))\n" +
            "func useDup(a: ref/i32) -> ref{a}/i32\n    let t = dup(a)\n    return t.0.value\n",
            "r outlives s and", "r outlives s\n    origin s outlives r"
        },

        // A contract requirement's clause: a generic caller over the requirement.
        {
            SlotV + "contract Pick\n    func pick(self: ref/Self, x: V) -> V{origin r}\n        origin r outlives x.source and\n" +
            "struct S\n    Self is Pick\n    public init() => ()\n    public func pick(self: ref/Self, x: V) -> V{x.source}\n" +
            "        return x@move\n" +
            "func viaG<T>(t: ref/T, y: V{origin p}) -> V{p}\n    T is Pick\n    return t.pick(y@move)\n",
            "origin r outlives x.source and", "origin r outlives x.source\n        origin x.source outlives r"
        },

        // An Origin that a conformance clause declares, at a Field's slot: the constructor and a member.
        {
            "contract K<X>\n" + SlotV + "struct S {origin a}\n    Self is K<V{origin r}>\n    origin r = a\n    public let item: V{r}\n" +
            "    public init(item: V{r}) => self.item = item@move\n" +
            "    public func peek(self: ref/Self) -> ref{a}/i32 => self.item.value\n" +
            "func useS(r: ref/i32) -> ref{r}/i32\n    let s = S.init(V.init(r))\n    return s.peek()\n",
            "origin r = a", "origin r outlives a\n    origin a outlives r"
        },

        // The same at a Case payload's slot: a construction and a match.
        {
            "contract K<X>\n" + SlotV + "enum Box {origin s}\n    Self is K<V{origin r}>\n    origin r = s\n    Value(V{r})\n    Empty\n" +
            "func unbox(x: ref/i32) -> ref{x}/i32\n    let b: Box = .Value(V.init(x))\n    match b\n" +
            "        .Value(let w) => return w.value\n        .Empty => return x\n",
            "origin r = s", "origin r outlives s\n    origin s outlives r"
        },

        // A virtual method's result slot: the override's body, whose contract is the original's.
        {
            GenericV + "open struct Base\n    public init() => ()\n    public virtual func get(self: objref/Self, x: V<i32>) -> V<i32>{origin r}\n" +
            "        origin r outlives x.source and\n        return x@move\n" +
            "struct Leaf : Base\n    public init() : base() => ()\n    override func get(self: objref/Self, x: V<i32>) -> V<i32>{r}\n" +
            "        return x@move\n" +
            "func call(b: objref/Base, x: V<i32>) -> i32\n    let v = b.get(x@move)\n    return v.value@follow\n",
            "origin r outlives x.source and", "origin r outlives x.source\n        origin x.source outlives r"
        },
    };

    // SPEC 23.1.2 (PLAN G739; DECISIONS Q13 rule W): a slot a declaration's failed clause names stays Unbound in the declaration's Types
    // and reaches every use of them. A fit that meets it reads a failed input directly, so it rests on the part the atom rests on
    // (UnboundCause), wherever the use is: the clause's record is the program's one, and the repaired twin is valid.
    [Theory]
    [MemberData(nameof(UsesOfARestingSlot))]
    public void AFitOverASlotAFailedClauseRestsRecordsNothing(string source, string written, string repair)
    {
        var output = DiagnosticCorpus.Check(source + Main);
        Assert.False(output.Accepted);
        Assert.Empty(OriginRecords(source + Main));
        var twin = source.Replace(written, repair, StringComparison.Ordinal) + Main;
        Assert.NotEqual(source + Main, twin);
        Assert.True(DiagnosticCorpus.Check(twin).Accepted, twin);
    }

    /// <summary>Gets each contract comparison over a slot a failed clause leaves Unbound, the clause as written, its repair and the
    /// clause's one record.</summary>
    public static TheoryData<string, string, string, string> ComparisonsOverARestingSlot => new()
    {
        // An override's claim over the original's resting slot (the claim, ClaimHolds).
        {
            SlotV + "open struct Base\n    public init() => ()\n    public virtual func pick(self: objref/Self, x: V) -> V{origin r}\n" +
            "        origin r outlives x.source and\n        return x@move\n" +
            "struct Leaf: Base\n    public init() : base() => ()\n    override func pick(self: objref/Self, x: V) -> V{r}\n" +
            "        origin r outlives x.source\n        origin x.source outlives r\n        return x@move\n" +
            "func useBase(b: objref/Base, y: V) -> i32\n    let z = b.pick(y@move)\n    return z.value@follow\n",
            "r outlives x.source and", "r outlives x.source\n        origin x.source outlives r", nameof(DiagnosticCode.MissingSyntax_Kd)
        },

        // A conformance: the implementation's own clause fails (it ends in `and`, an unavailable operand), or the requirement's does
        // (the Origin solve of the comparison, SolveComparison).
        { PickContract("r outlives x.source\n        origin x.source outlives r", "r outlives x.source and"), "r outlives x.source and", "r outlives x.source\n        origin x.source outlives r", nameof(DiagnosticCode.MissingSyntax_Kd) },
        { PickContract("r outlives x.source\n        origin x.source outlives r", "r outlives x.sourc"), "r outlives x.sourc\n", "r outlives x.source\n        origin x.source outlives r\n", nameof(DiagnosticCode.InvalidOriginBinding_Kd) },
        { PickContract("r outlives x.source and", "r outlives x.source\n        origin x.source outlives r"), "r outlives x.source and", "r outlives x.source\n        origin x.source outlives r", nameof(DiagnosticCode.MissingSyntax_Kd) },

        // A generic implementation's failed clause, called generically and directly.
        {
            GenericV + "contract Get\n    func get(self: ref/Self, x: V<i32>) -> V<i32>{x.source}\n" +
            "struct Impl\n    Self is Get\n    public func get(self: ref/Self, x: V<i32>) -> V<i32>{origin r}\n        origin r outlives x.source and\n" +
            "        return x@move\n" +
            "func generic<T>(t: ref/T, x: V<i32>) -> i32\n    T is Get\n    let v = t.get(x@move)\n    return v.value@follow\n" +
            "func direct(t: ref/Impl, x: V<i32>) -> i32\n    let v = t.get(x@move)\n    return v.value@follow\n",
            "r outlives x.source and", "r outlives x.source\n        origin x.source outlives r", nameof(DiagnosticCode.MissingSyntax_Kd)
        },
    };

    /// <summary>Gets each body with an independent Origin record beside a use of `pick`'s resting result slot.</summary>
    public static TheoryData<string> IndependentBesideARestingSlot => new()
    {
        // Another statement's escape.
        "func esc(y: V) -> ref{static}/i32\n    let z = pick(y@move)\n    let local = 1\n    return local@ref\n",

        // Another position of the same fit.
        "func mix(y: V, a: ref{origin p}/i32, b: ref{origin q}/i32) -> (V{y.source}, ref{q}/i32)\n" +
        "    return (pick(y@move), a)\n",

        // A meet's other operand at the longer end (SPEC 15.3.6).
        "func meet2(x: ref/i32, y: ref/i32) -> ref/i32\n    return x\n" +
        "func useM(y: V, a: ref{origin p}/i32, b: ref{origin q}/i32) -> ref{q}/i32\n    origin y.source outlives q\n" +
        "    let z = pick(y@move)\n    return meet2(z.value, a)\n",

        // Another relation of the same function, failing for another reason.
        "func other(y: V, b: ref{origin q}/i32) -> ref{y.source}/i32\n    let z = pick(y@move)\n    let k = z.value\n    return b\n",
    };

    // SPEC 15.3.7, 23.1.2 (PLAN G739; DECISIONS Q13 rule W): a contract comparison whose relation meets such a slot reads the failed
    // input directly (an override's claim, an implementation's Origin solve), so it holds: the clause's record is the program's one, and
    // the repaired twin is valid.
    [Theory]
    [MemberData(nameof(ComparisonsOverARestingSlot))]
    public void AContractComparisonOverASlotAFailedClauseRestsRecordsNothing(string source, string written, string repair, string code)
    {
        Assert.Equal([code], DiagnosticCorpus.Check(source + Main).Diagnostics.Select(static x => x.Code));
        var twin = source.Replace(written, repair, StringComparison.Ordinal) + Main;
        Assert.NotEqual(source + Main, twin);
        Assert.True(DiagnosticCorpus.Check(twin).Accepted, twin);
    }

    // SPEC 23.1.2 (DECISIONS Q13 rule W, R4-M118 site (1)): the rule covers only what reads the resting slot, so an independent failure
    // beside it is reported as in the repaired twin.
    [Theory]
    [MemberData(nameof(IndependentBesideARestingSlot))]
    public void AnIndependentRecordBesideARestingSlotIsKept(string body)
    {
        var records = OriginRecords(SlotV + PickResting + body + Main);
        Assert.NotEmpty(records);
        Assert.Equal(OriginRecords(SlotV + PickResting.Replace("r outlives zz", "r outlives x.source\n    origin x.source outlives r", StringComparison.Ordinal) + body + Main), records);
    }

    private static string PickContract(string required, string implemented)
        => SlotV + "contract Pick\n    func pick(self: ref/Self, x: V) -> V{origin r}\n        origin " + required + "\n" +
            "struct S\n    Self is Pick\n    public init() => ()\n    public func pick(self: ref/Self, x: V) -> V{origin r}\n        origin " + implemented +
            "\n        return x@move\n" +
            "func viaS(s: ref/S, y: V) -> i32\n    let z = s.pick(y@move)\n    return z.value@follow\n" +
            "func viaG<T>(t: ref/T, y: V{origin p}) -> V{p}\n    T is Pick\n    return t.pick(y@move)\n";
}
