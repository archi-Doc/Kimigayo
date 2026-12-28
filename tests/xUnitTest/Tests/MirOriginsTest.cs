// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Verification;
using Xunit;

namespace XunitTest;

/// <summary>A5's Origin stratum, Refuted part (2a0-D §6; docs/dev/DECISIONS.md R4-M113): every row of a body's C1-F4 view and every
/// containment edge of its Refs is an edge of one graph per class of views; a finite Origin reaching an edge into a fixed one is
/// <c>UnsatisfiedOriginRelation_Kd</c> at that edge's site with its Reason and facts; a Dependent node is never a source or a judged
/// target, only passing on what reaches it (R4-M118).</summary>
public sealed partial class MirOriginsTest
{
    // `Option<Two{a: x, b: y}>` states `x outlives y` and `y outlives x` as conditions that a declared Type publishes (SPEC 15.3.6): in a local's
    // own Tuple an equality of the declaration.
    internal const string Two = "struct Two {origin a, origin b}\n    origin a outlives b\n    origin b outlives a\n";

    // `Option<Over{a: x, b: y}>` states `x outlives y` alone: in a `let`'s own Tuple it is a bound of the declaration. A `var` region has its bound
    // by a local after it too. Without a Field the Origins of both are Phantom, so invariant (SPEC 15.3.2): in a slot's own Tuple the slot's region is
    // invariant too, which a later local does not make it.
    internal const string Over = "struct Over {origin a, origin b}\n    origin a outlives b\n";

    // The Type D declares the Origin `x` in its conformance clause and relates it to `zz`, an unknown Origin: `x` stays Unbound (a Binding
    // failure), a Dependent node of D's bodies (DECISIONS R4-M118). A method of D follows.
    private const string FailedIn = "contract K<X>\nstruct D\n    Self is K<ref{origin x}/i32>\n    origin x outlives zz\n";

    // The chain local -> x -> a passes through the Dependent node; ValidSlot, whose slot is an inferred region instead, reports the escape
    // at `local@ref`.
    private const string FailedClause = SlotType + FailedIn + "    public func f(a: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n" +
        "        let h0 = C.init(g@move)\n        let h: C{x} = h0@move\n        let local: i32 = 5\n        return h.call(local@ref)\n";

    private const string Main = "public func main() => ()\n";

    private const string SlotType = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n" +
        "    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n";

    private const string ValidSlot = SlotType + "func f(a: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n    let h0 = C.init(g@move)\n" +
        "    let h: C{origin x} = h0@move\n    let local: i32 = 5\n    return h.call(local@ref)\n";

    // A Closure header with an omitted inner Origin (PLAN G216's form), called in its evaluating body.
    private const string ClosureHeader = "func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/(ref/i32)) -> i32 => p@follow@follow\n    let x = 5\n";

    // PLAN G216 (b)'s r1 and r2: a Closure's and a local Function Type's result `ref/ref{q}/i32` lies at the per-call Origin of
    // the input the row writes next, well formed only where that input's well-formedness gives `q` outliving its per-call Origin
    // (SPEC 15.3.4).
    private const string NestedResult = "func k(q: ref/i32) -> i32\n    let n = 1\n    let h = func [q] (p: ";

    private const string NestedFunctionType = "func k(q: ref/i32) -> i32\n    let n = 1\n    var h: (";

    // PLAN G216 (b)'s p4 (p3's Closure twin): a value call whose argument's inner Origin `b` must outlive the input's `a`, after a head
    // with or without the clause ordering them.
    private const string ValueCall = "    let h = func [] (p: ref/ref{a}/i32) -> i32 => p@follow@follow\n    return h(s)\n";

    // A holder of one shared reference and a callee whose result meets its two arguments' Origins (the 2a-1c design review's m7).
    private const string Held = "struct C {origin s}\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n" +
        "func pick(x: ref{origin s}/i32, y: ref{s}/i32) -> ref{s}/i32 => x\n";

    // Beside Held, a function returning `{a}` with a local `l` to borrow; Escape, a local's Borrow held in a C and returned (the 2a-1c
    // final review's T1); FailedEscape, HeldLocal as a method of FailedIn's D; Pair, a holder of two Origins (BU's review probes).
    private const string HeldLocal = Held + "func f(a: ref/i32) -> ref{a}/i32\n    let l = 5\n";

    private const string Escape = HeldLocal + "    let h0 = C.init(l@ref)\n";

    private const string FailedEscape = Held + FailedIn + "    public func f(a: ref/i32) -> ref{a}/i32\n        let l = 5\n";

    private const string Pair = "struct P {origin s, origin t}\n    public let r: ref{s}/i32\n    public let q: ref{t}/i32\n" +
        "    public init(r: ref{s}/i32, q: ref{t}/i32)\n        self.r = r\n        self.q = q\n";

    // The destruction receiver's part and its helper borrow (G161's two forms).
    private const string Destructors = "struct Buffer\n    public var n: i32 = 0\n    public init() => ()\n" +
        "struct Holder {origin a}\n    public var buffer: Buffer\n    public var view: ref{a}/Buffer\n" +
        "    public init(other: ref{a}/Buffer)\n        self.buffer = Buffer.init()\n        self.view = other\n" +
        "    drop\n        let old = Kimi.Intrinsics.exchange(self.view@uniq, with: self.buffer@ref)\n" +
        "struct Holder2 {origin a}\n    public var buffer: Buffer\n    public var view: ref{a}/Buffer\n" +
        "    public init(other: ref{a}/Buffer)\n        self.buffer = Buffer.init()\n        self.view = other\n" +
        "    drop\n        let whole = self@ref\n        let k = Kimi.Intrinsics.exchange(self.view@uniq, with: whole.buffer@ref)\n";

    // Their valid counterpart (d-g161-ok): the receiver's view exchanged with itself, a value of its own Origin.
    private const string ValidDestructor = "struct Buffer\n    public var n: i32 = 0\n    public init() => ()\n" +
        "struct Holder {origin a}\n    public var buffer: Buffer\n    public var view: ref{a}/Buffer\n" +
        "    public init(other: ref{a}/Buffer)\n        self.buffer = Buffer.init()\n        self.view = other\n" +
        "    drop\n        let old = Kimi.Intrinsics.exchange(self.view@uniq, with: self.view)\n";

    // A local region holding a parameter's Origin, beside a local to borrow (MeetNode's programs).
    private const string MeetHead = "func f(x: ref/i32, y: ref/i32) -> ref{x}/i32\n    var p = x\n    var q = y\n    let local = 1\n";

    // j-region: a local's Borrow assigned into a local region the result names.
    private const string Region = "func bad(input: ref/i32) -> ref{input}/i32\n    var view = input\n    let local = 5\n" +
        "    view = local@ref\n    return view\n";

    // A Reborrow through a local's exclusive layers, returned: its chain passes the containment edges of both layers.
    private const string Layers = "func f(p: ref/i32) -> ref{p}/i32\n    var local: i32 = 1\n    var r = local@uniq\n    let rr = r@uniq\n" +
        "    return rr@follow@follow@ref\n";

    // A guard candidate's Borrow stored into a fixed Origin (2a0-D's rv/guard-annot).
    private const string Guard = "func keep(slot: uniq/ref{origin a}/i32, value: ref{a}/i32) -> bool\n    slot@follow = value\n    return true\n" +
        "func g(anchor: ref/i32, x: Option<i32>) -> i32\n    var t: ref{anchor}/i32 = anchor\n    match x\n" +
        "        .Some(let v) if keep(t@uniq, v@ref) => return 1\n        _ => return 0\n";

    // A Closure storing a Borrow of an environment binding through a captured exclusive reference (2a0-D's rv/env-store): under its
    // borrowed receiver the binding's atom (row 4) resolves to the call receiver Origin ρ (row 5; DECISIONS R4-M126 P5).
    private const string EnvStore = "func store(target: uniq/ref{origin t}/i32, value: ref{t}/i32) -> ()\n    target@follow = value\n" +
        "func g(x: i32, target: uniq/ref{origin t}/i32) -> ()\n    var f = func [x, target] () => store(target, value: x@ref)\n    f()\n";

    // A Property's storage passed to a `{static}` parameter: an accessor's Borrow of static storage (2a0-D §3 rows 7 and 7').
    private const string Storage = "group Util\n    public func keepStatic(r: ref{static}/i32) -> i32 => r@follow\ngroup Api\n";

    // A callee's meet of its own Origins (2a0-D's rv/meet-trans, I-1): the call's Origins are call regions of mt's body (SPEC 15.6.4
    // step 1; U3-design.md's twelfth amendment), so t's inferred region is bounded by x alone and the program is valid.
    private const string MeetTrans = "func put(slot: uniq/ref{a and b}/i32, v: ref{a and b}/i32, at: Option<(ref{origin a}/i32, ref{origin b}/i32)> = .None) -> ()\n    slot@follow = v\n" +
        "func mt(x: ref/i32, y: ref/i32) -> i32\n    var t = x\n    put(t@uniq, y)\n    return 0\n";

    // MeetTrans' call in a constructor and in its struct's Field initializer, one call's regions in each part of the constructor's slice
    // (DECISIONS BU-102; be85b19e2 threw at `t@uniq` when they were the callee's Parameter atoms, dev added an InternalInvariant_Kd).
    private const string MeetTransBothParts = "group Util\n    public func put(slot: uniq/ref{a and b}/i32, v: ref{a and b}/i32, at: Option<(ref{origin a}/i32, ref{origin b}/i32)> = .None) -> ()\n" +
        "        slot@follow = v\nstruct S\n    public var n: i32 = if true\n        let x = 1\n        let y = 5\n        var t = x@ref\n" +
        "        Util.put(t@uniq, v: y@ref)\n        yield 0\n    else => 0\n    public init()\n        let x = 1\n        let y = 5\n" +
        "        var t = x@ref\n        Util.put(t@uniq, v: y@ref)\n";

    // Field initializers forming layer rows (PLAN G215's probes): a local's Borrow annotated into the layer's Origin `a` (Refuted), the
    // same through an exclusive layer (a Reborrow), and a written Type well formed only when `b outlives a` (Unknown without the clause).
    private const string LocalInit = "    public var n: i32 = if true\n        let x = 1\n        let t: ref{a}/i32 = x@ref\n" +
        "        yield 0\n    else => 0\n";

    private const string ReborrowInit = "    public var n: i32 = if true\n        var x = 1\n        var r = x@uniq\n" +
        "        let t: ref{a}/i32 = r@follow@ref\n        yield 0\n    else => 0\n";

    private const string PairInit = "    public let p: ref{a}/i32\n    public var n: i32 = if true\n" +
        "        let t: Option<ref{a}/ref{b}/i32> = Option.None\n        yield 0\n    else => 0\n";

    private const string HolderP = "struct Holder {origin a}\n    public let p: ref{a}/i32\n";

    // A comparison's region row in a Field initializer (DECISIONS G492-a (iii); its judged twins are MirBorrowsTest's vfic, vficn).
    private const string ComparisonUtil = "group Util\n    public func idf(w: ref{origin a}/i64) -> ref{a}/i64 => w\n";

    private const string ComparisonInit = "struct Holder {origin a}\n    public let p: ref{a}/i64\n    public var n: i32 = if true\n" +
        "        let v: i64 = 1\n        var x = v@ref\n        var y = x\n";

    private const string InitP = "    public init(p: ref{a}/i32) => self.p = p\n";

    // A base whose two constructors have every parameter defaulted, so a derived struct's omitted base clause selects none.
    private const string NoBase = "open struct Base\n    protected init(a: i32 = 1) => ()\n    protected init(b: string = \"x\") => ()\n" +
        "struct Leaf {origin a}: Base\n";

    // SPEC 15.6.5: a finite Origin never outlives a fixed one, so each chain from a finite source into a fixed Origin is a problem at its
    // last edge's site (DECISIONS R4-M113's Site rule: a row's Site, or the Ref's statement for a containment edge), whether or not that
    // site is reachable (j-unreach), through a local region (j-region, m-scope), a nested function's own body (n-inner), a guard candidate
    // and the subject it binds (rv/guard-annot), the destruction receiver's part and its helper borrow (G161), shared and exclusive layers
    // a Ref is reached through (SPEC 15.6.3's containment), an object's own step, a mutable static's storage (row 7), and FailedClause's
    // body with a slot of its own (AChainThroughADependentNodeIsJudgedBetweenItsEnds' counterpart), and a Field initializer's layer rows in a
    // declared or synthesized constructor's slice, and in a constructorless layer's body (PLAN G215; DECISIONS R7-M115): an omitted base
    // clause that selects no constructor (NoBase) and a Field without an initializer (Holder), the latter also through an exclusive layer.
    [Theory]
    [InlineData("func bad(x: ref/i32) -> ref{x}/i32\n    let local: i32 = 1\n    return local@ref\n", "local@ref")]
    [InlineData(Region, "view")]
    [InlineData("func u(x: ref/i32, c: bool) -> ref{x}/i32\n    if c\n        return x\n    else\n        return x\n    let t = 1\n    return t@ref\n", "t@ref")]
    [InlineData("func f(x: ref/i32, c: bool) -> ref{x}/i32\n    var r = x\n    if c\n        let local = 1\n        r = local@ref\n    return r\n", "r")]
    [InlineData("func use(bound: ref/i32) -> i32\n    func inner() -> ref{bound}/i32\n        let t = 1\n        return t@ref\n    return 0\n", "t@ref")]
    [InlineData(Guard, "v@ref", "v@ref")]
    [InlineData(Destructors, "self.buffer@ref", "whole.buffer@ref")]
    [InlineData("func f(p: ref/i32) -> ref{p}/i32\n    let local: i32 = 1\n    let r = local@ref\n    let rr = r@ref\n    return rr@follow@follow@ref\n", "rr@follow@follow@ref")]
    [InlineData(Layers, "rr@follow@follow@ref", "rr@follow@follow@ref")]
    [InlineData("struct Cell\n    public var value: i32\n    public init(value: i32) => self.value = value\nfunc own(input: ref/i32) -> ref{input}/i32\n    let h: obj/Cell = Cell.init(value: 5)@obj\n    return h.value@ref\n", "h.value@ref")]
    [InlineData(Storage + "    public var item: i32 = 0\n        get() -> i32 => Util.keepStatic(storage@ref)\n        set(value: i32) -> () => storage = value\n", "storage@ref")]
    [InlineData(ValidSlot, "local@ref")]
    [InlineData(HolderP + LocalInit + InitP, "x@ref")]
    [InlineData("struct Leaf {origin a}\n" + LocalInit, "x@ref")]
    [InlineData(HolderP + ReborrowInit + InitP, "r@follow@ref")]
    [InlineData(NoBase + LocalInit, "x@ref")]
    [InlineData(HolderP + LocalInit, "x@ref")]
    [InlineData(HolderP + ReborrowInit, "r@follow@ref")]
    public void AFiniteChainIntoAFixedOriginIsRefutedAtItsLastEdge(string source, params string[] sites)
        => Assert.Equal([.. sites.Select(static x => $"{nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd)} {x}")], Origins(MirBuildTest.Compile(source + Main)));

    // SPEC 14.2.1, 23.1.2 (DECISIONS R7-M115; twins k_nobody, k_nobody_bad): a constructor whose body is missing is no Published one, so
    // its struct's Field initializers are its layer body's and are judged there: the parse record alone, and with a local's Borrow
    // annotated into the layer's Origin (LocalInit) A5's Refuted record beside it, an independent failure.
    [Theory]
    [InlineData("")]
    [InlineData(LocalInit, "x@ref")]
    public void AStructWhoseConstructorHasNoBodyJudgesItsInitializersInItsLayerBody(string initializer, params string[] sites)
    {
        var c = CompilationTestHelper.Parse(HolderP + initializer + "    public init(p: ref{a}/i32)\n" + Main, "Hello.kimi");
        Assert.Equal(nameof(DiagnosticCode.MissingSyntax_Kd), Assert.Single(TestDiagnostics.Of(c), static x => x.Severity == Kimi.Diagnostics.DiagnosticSeverity.Error).Code);
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.Equal(
            [.. sites.Select(static x => $"{nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd)} {x}")],
            MirTargetSide.MirSide(c).Select(static x => $"{x.Code} {x.Node}"));
    }

    // SPEC 15.6.5 and MeetNode's rule (2a0-D D15): a non-fixed meet at a row's longer end is a node of its own beside an edge per operand,
    // so what reaches the meet itself is judged at the shorter end: a local's Borrow annotated `{p and x}` and returned `{x}`,
    // and the meet of two local regions read into a `{x}` local (where the operand y is also Unknown); the valid counterpart names x.
    // The meet is also at the initializer's shorter end: the meet law's derived edge from the finite initializer into the meet's bound is
    // Refuted at that in-edge's site too (SPEC 15.3.6; one record per edge into a Fixed node and failing source, as at the use). A local
    // annotation's fit is recorded at its initializer (R7-O1 H's D5), and the meet stays one row for MeetNode (R7-O1 H's F-H-13). The
    // meet law's read meet of (p and q), their candidates (x and y), is Refuted at the initializer as well (PLAN G1975, Q13).
    [Theory]
    [InlineData(
        MeetHead + "    let m: ref{p and x}/i32 = local@ref\n    return m\n",
        "UnsatisfiedOriginRelation_Kd local@ref",
        "UnsatisfiedOriginRelation_Kd m")]
    [InlineData(
        MeetHead + "    let m: ref{p and q}/i32 = local@ref\n    let n: ref{x}/i32 = m\n    return n\n",
        "UnsatisfiedOriginRelation_Kd local@ref",
        "UnsatisfiedOriginRelation_Kd local@ref",
        "UnsatisfiedOriginRelation_Kd m",
        "UnprovenOriginRelation_Kd m")]
    [InlineData(MeetHead + "    let m: ref{p and x}/i32 = x\n    return m\n")]
    public void AMeetAtTheLongerEndIsAlsoItsOwnNode(string source, params string[] expected)
        => Assert.Equal(expected, Origins(MirBuildTest.Compile(source + Main)));

    // DIAGNOSTICS 4.3, 2a0-D D18: two finite sources into one fixed Origin are two problems at one subject, told apart by their Reasons,
    // each with its last edge (Relation: the row's index in the body's view) and its Anchor (the first Ref whose Origin is the source).
    [Fact]
    public void TwoFiniteSourcesIntoOneFixedOriginAreTwoProblems()
    {
        var c = MirBuildTest.Compile("func two(x: ref/i32, c: bool) -> ref{x}/i32\n    let l1 = 1\n    let l2 = 2\n    var r = x\n" +
            "    if c => r = l1@ref else => r = l2@ref\n    return r\n" + Main);
        var found = Found(c.BuildMir()).ToArray();
        Assert.Equal(2, found.Length);
        Assert.NotSame(found[0].Problem.Reason.Longer, found[1].Problem.Reason.Longer);
        Assert.Same(found[0].Problem.Reason.Shorter, found[1].Problem.Reason.Shorter);
        Assert.Equal(["r: Relation r 3, Anchor l1@ref -1", "r: Relation r 3, Anchor l2@ref -1"], Facts(c));
    }

    // PD31 (2a0-D D18): an Origin problem's facts are its last edge (Relation) and its Anchor: `bad`'s returned Borrow, built and anchoring
    // the record at the value (R7-O1 H: Binding judges no body relation; it was an Opaque, its twin's row); j-region; and a chain through two exclusive
    // layers' containment edges, one problem per source, each anchored at its own Borrow.
    [Theory]
    [InlineData("func bad(x: ref/i32) -> ref{x}/i32\n    let local: i32 = 1\n    return local@ref\n", "local@ref: Relation local@ref 0, Anchor local@ref -1")]
    [InlineData(Region, "view: Relation view 2, Anchor local@ref -1")]
    [InlineData(
        Layers,
        "rr@follow@follow@ref: Relation rr@follow@follow@ref 1, Anchor r@uniq -1",
        "rr@follow@follow@ref: Relation rr@follow@follow@ref 1, Anchor local@uniq -1")]
    public void AnOriginProblemCarriesItsLastEdgeAndAnchor(string source, params string[] expected)
        => Assert.Equal(expected, Facts(MirBuildTest.Compile(source + Main)));

    // 2a0-D §3's identity between MIR Types and rows: a Ref's own Origin is its Type's, resolved at its statement, so each builder site
    // whose Ref has an Origin forms the node its rows and containment edges name, and the chain from it is Refuted, anchored at that Ref:
    // an argument's adapting Borrow, a stored exclusive reference Reborrowed into the result, a guard candidate, an explicit Borrow of a
    // Slice element (an Index, a shared layer, E6), and a Slice handle's Borrow, named by its root (`leak3`, `leak4` and the `var` form;
    // SPEC 4.8.1), anchored at the Borrow itself (R7-O1 H: Binding judges no body relation, so the return's Borrow is built; C6).
    [Theory]
    [InlineData(
        "func id(r: ref/i32) -> ref{r}/i32 => r\nfunc f(x: ref/i32) -> ref{x}/i32\n    var view = x\n    let local = 1\n" +
        "    view = id(local)\n    return view\n",
        "UnsatisfiedOriginRelation_Kd view <- local")]
    [InlineData(
        "func f(x: uniq/i32) -> uniq{x}/i32\n    var local: i32 = 1\n    var r = local@uniq\n    return r\n",
        "UnsatisfiedOriginRelation_Kd r <- local@uniq")]
    [InlineData(Guard, "UnsatisfiedOriginRelation_Kd v@ref <- let v", "UnsatisfiedOriginRelation_Kd v@ref <- x")]
    [InlineData(
        "func f(x: ref/i32) -> ref{x}/i32\n    let values = [1, 2, 3]\n    let s = values[0..2]\n    var view = x\n    view = s[0]@ref\n" +
        "    return view\n",
        "UnsatisfiedOriginRelation_Kd view <- s[0]@ref")]
    [InlineData(
        "func leak3(values: Slice<i32>{origin s}) -> ref{s}/Slice<i32>{s}\n    return values@ref\n",
        "UnsatisfiedOriginRelation_Kd values@ref <- values@ref")]
    [InlineData(
        "func leak4(values: Slice<i32>{origin s}) -> ref{s}/Slice<i32>{s}\n    let local = values\n    return local@ref\n",
        "UnsatisfiedOriginRelation_Kd local@ref <- local@ref")]
    [InlineData(
        "func leak4(values: Slice<i32>{origin s}) -> uniq{s}/Slice<i32>{s}\n    var local = values\n    return local@uniq\n",
        "UnsatisfiedOriginRelation_Kd local@uniq <- local@uniq")]
    public void EachBuilderRefFormsTheNodeItsRowsName(string source, params string[] expected)
    {
        var c = MirBuildTest.Compile(source + Main);
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Equal(expected, Found(program).Select(x => $"{x.Problem.Code} {Line(c, x.Problem.Subject)}" +
            string.Concat(
                program.Problems.Facts(x.Index).ToArray().Where(static f => f.Kind == ProblemFactKind.Anchor).Select(f => $" <- {Line(c, f.Site)}"))));
    }

    // 2a0-D §3: the builder's own Refs, a synthesized input's borrow, an update's writeback reservation and a selection's raw pointer,
    // carry no Origin, so they form no node; and a stored exclusive reference whose value a statement discards is Reborrowed by its case
    // into a node that reaches no fixed Origin.
    [Theory]
    [InlineData("func f() -> i32\n    var values = [1, 2, 3]\n    values[0] += 1\n    let s = values[0..2]\n    return s[0]\n", false)]
    [InlineData("func f(x: uniq/i32) -> i32\n    var local: i32 = 1\n    var r = local@uniq\n    r\n    return 0\n", true)]
    public void ABuildersOwnRefFormsNoChain(string source, bool origins)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var body = c.BuildMir().Bodies.ToArray().Single(static x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == "f");
        var refs = body.Statements.ToArray().Where(static x => x.Rvalue.Kind == MirRvalueKind.Ref).Select(static x => x.Rvalue.Type!.Origin is not null);
        Assert.Equal(origins, Assert.Single(refs.Distinct()));
        Assert.Empty(Origins(c));
    }

    // audit-origins rows 7, 9c and 19 (2a0-D §10): the MIR's Origin problems of a body chain, at the sites where the old reporter recorded
    // their twins: an invariant `==` one direction of which the clause proves (row 7), a Reborrow through two exclusive layers and a stored
    // exclusive reference's Reborrow into a fixed layer (row 9c's containment), and a local's Borrow through locals with no candidate, a
    // local region (row 19), returned. With the old reporter gone (R6-check H8a D4) the rows pin the MIR's lines.
    [Theory]
    // R7Inv's local annotation fit is recorded at its initializer `y` (R7-O1 H's D5). Its Type's well-formedness bounds the omitted outer
    // Origin and records nothing (SPEC 15.3.6, 15.6.1; R7-M113's invariant meet, R7-O2 A4-L's Q-B: it was a second record at the Type).
    [InlineData(R7Inv, "UnprovenOriginRelation_Kd y")]
    // wf_ret: SPEC 15.4.4, the declaration fixes z's slot at its candidate `c and a`, which nothing proves outlives d at the later use:
    // one record at `return z`, and none for the Type's well-formedness, which bounds the slot (R7-O2 A4-L, the Middle's Q-A).
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32, d: ref/i32, y: ref{c}/ref{b}/i32) -> ref{d}/ref{a}/i32\n    origin b outlives a\n    let z: ref/ref{a}/i32 = y\n    return z\n", "UnprovenOriginRelation_Kd z")]
    // wf_prem_bad: SPEC 15.6.1, the well-formedness row bounds z's region and is no premise, so returning its inner reference at c needs
    // `a outlives c`, which nothing proves: one record at the return.
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32, y: ref{c}/ref{b}/i32) -> ref{c}/i32\n    origin b outlives a\n    let z: ref/ref{a}/i32 = y\n    return z@follow\n", "UnprovenOriginRelation_Kd z@follow")]
    // wf_use_ok: I, SPEC 15.3.6's solver rule ("`(a and b) outlives c` exactly when `a outlives c` and `b outlives c`"; R7-O2 A4-L,
    // m-ruling-a4l-p2r 2): w's fit needs z's candidate `a and c` to outlive a, so `c outlives a`, which no premise gives (`b outlives a`
    // is written, y's Type gives `b outlives c`): one record at w's initializer `z`. z's well-formedness record `a outlives c`, which
    // rested on the missing bound, goes, as wf_ret's.
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32, y: ref{c}/ref{b}/i32) -> ()\n    origin b outlives a\n    let z: ref/ref{a}/i32 = y\n    let w: ref{a}/ref{a}/i32 = z\n", "UnprovenOriginRelation_Kd z")]
    [InlineData(Layers, "UnsatisfiedOriginRelation_Kd rr@follow@follow@ref; UnsatisfiedOriginRelation_Kd rr@follow@follow@ref")]
    [InlineData("func f(p: uniq/uniq{origin a}/i32) -> ()\n    var local: i32 = 1\n    var r = local@uniq\n    p@follow = r\n", "UnsatisfiedOriginRelation_Kd r")]
    [InlineData("func f(y: ref/i32) -> ref{y}/i32\n    let l = 1\n    var a: ref/i32 = y\n    a = l@ref\n    let b: ref/i32 = a\n    return b\n", "UnsatisfiedOriginRelation_Kd b")]
    public void AnAuditRowsChainHasItsOriginProblems(string source, string origins)
        => Assert.Equal(origins, string.Join("; ", Origins(MirBuildTest.Compile(source + Main)).Order(StringComparer.Ordinal)));

    // audit-origins row 19 read into a local Option: the MIR's Origin problem is the chain's one record; Binding judges no body relation,
    // so it has no twin (R7-O1 H; DECISIONS R4-M108's twins until R7 superseded).
    [Fact]
    public void AnAuditRowsChainIsA5sOneRecord()
    {
        var c = MirBuildTest.Compile("func f(y: ref/i32) -> Option<ref{y}/i32>\n    let l = 1\n    let a: Option<ref/i32> = .Some(l@ref)\n" +
            "    let b: Option<ref/i32> = a\n    return b\n" + Main);
        var codes = new[] { DiagnosticCode.UnsatisfiedOriginRelation_Kd, DiagnosticCode.UnprovenOriginRelation_Kd };
        Assert.DoesNotContain(c.Binding.Issues, x => codes.Contains(x.Code));
        Assert.Equal(["UnsatisfiedOriginRelation_Kd b"], Origins(c));
    }

    // SPEC 15.6.5 and 15.6.3: valid counterparts form no Refuted chain: a parameter's Borrow passed on, a Field's Borrow read through its
    // binder, a Reborrow through shared and exclusive layers whose Origins the result names, a Slice element's Borrow (E6), a raw Deref,
    // which stops containment (a-wf), a local region holding only a local's Borrow, an immutable static's storage passed to a
    // `{static}` parameter (row 7', Inferred; SPEC 11.8),
    // the destruction receiver's view exchanged with itself (d-g161-ok), and a Closure header's omitted inner Origin, whose
    // well-formedness is its signature's premise, proven at the call, so no row of the evaluating body (PLAN G216, DECISIONS R4-M137); a
    // Field initializer's written Type under the Type's clause in its constructor's slice and in a constructorless layer's body, whose
    // Field without an initializer is not judged unset, with a Reborrow and with NoBase's pick call (G215; DECISIONS R7-M115);
    // a value call's fresh per-call Origin, shortened by the input's well-formedness (p4, SPEC 15.6.4 steps 1 and 3); and a `$tryWrite`
    // whose writer operand is Never, a transfer or `$abort`: it supplies no value, so its writer names no Origin of Utf8Writer's own
    // declaration (SPEC 14.10.3, 15.3.4; PLAN G410); and MeetTrans in a function and in both parts of a constructor's slice, whose call
    // regions satisfy every row (U3-design.md's twelfth amendment: valid, the located limit before); and a Closure's and a local Function
    // Type's result `ref/ref{q}/i32` at the per-call Origin of an input naming `q` (PLAN G216 (b)'s r1 and r2, SPEC 15.3.4): the
    // nested signature's declaration row, judged by Binding from its inputs (R7-O3 U-O3; the located limit before, at an end no row classed).
    [Theory]
    [InlineData(NestedResult + "ref/ref{q}/i32) -> Option<ref/ref{q}/i32> => Option.Some(p)\n    let o = h(q@ref)\n    return 0\n")]
    [InlineData(NestedFunctionType + "ref/ref{q}/i32) -> Option<ref/ref{q}/i32> = func (p) => Option.Some(p)\n    let o = h(q@ref)\n    return 0\n")]
    [InlineData(MeetTrans)]
    [InlineData(MeetTransBothParts)]
    [InlineData("func pass(x: ref/i32) -> ref{x}/i32\n    let y = x\n    return y\n")]
    [InlineData("struct P {origin a}\n    public let r: ref{a}/i32\n    public init(r: ref{a}/i32) => self.r = r\nfunc get(p: ref/P) -> ref{p.a}/i32\n    return p.r\n")]
    [InlineData("func shallow(x: ref/ref{origin a}/i32) -> ref{a}/i32\n    return x@follow\n")]
    [InlineData("func f(p: uniq{origin b}/uniq{origin a}/i32) -> ref{b}/i32\n    return p@follow@follow@ref\n")]
    [InlineData("func first(values: Slice<i32>{origin s}) -> ref{s}/i32\n    return values[0]@ref\n")]
    [InlineData("func viaAnchor(p: raw/ref{origin a}/i32, anchor: ref{origin r}/i32) -> ref{r}/ref{a}/i32\n    unsafe => return (*p)@ref\n")]
    [InlineData("func ok() -> i32\n    let a = 1\n    var r = a@ref\n    return r@follow\n")]
    [InlineData(Storage + "    public let item: i32 = 0\n        get() -> i32 => Util.keepStatic(storage@ref)\n")]
    [InlineData(ValidDestructor)]
    [InlineData(ClosureHeader + "    return h(x@ref@ref)\n")]
    [InlineData("struct Pair {origin a, origin b}\n    origin b outlives a\n" + PairInit + InitP)]
    [InlineData(HolderP + "    public var n: i32 = if true\n        let x = 1\n        let t: ref/i32 = x@ref\n        yield t@follow\n    else => 0\n")]
    // a3_var: SPEC 15.3.6, a `var` local's region publishes no value; its reads take its candidate (R7-O2 A4-L).
    [InlineData(HolderP + "    public var n: i32 = if true\n        let x = 1\n        var t: ref/i32 = x@ref\n        yield t@follow\n    else => 0\n")]
    // wfcov, wf_ret_ok, wf_nest_ok: SPEC 15.3.6's covariant row with 15.6.1 (R7-O2 A4-L, the Middle's Q-A). z's omitted outer Origin has
    // the upper bounds c (the fit) and a (its Type's well-formedness), so its candidate `c and a` satisfies both, also under a later
    // `return z` that `c outlives d` proves, a nested signature naming z's region, a later local whose fit needs it to outlive a, which
    // `c outlives a` proves (wf_use_ok_v: V by SPEC 15.3.6's solver rule, m-ruling-a4l-p2r 2; AnAuditRowsChainHasItsOriginProblems has
    // wf_use_ok, its twin without the premise) and a Closure that carries it under `c outlives d` (wf_clo_ok). wfcov, wf_ret_ok,
    // wf_nest_ok and wf_clo_ok were rejected (UsOR "a outlives c" at the let).
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32, y: ref{c}/ref{b}/i32) -> ()\n    origin b outlives a\n    let z: ref/ref{a}/i32 = y\n")]
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32, y: ref{c}/ref{b}/i32) -> ()\n    origin b outlives a\n    origin c outlives a\n    let z: ref/ref{a}/i32 = y\n    let w: ref{a}/ref{a}/i32 = z\n")]
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32, d: ref/i32, y: ref{c}/ref{b}/i32) -> ref{d}/ref{a}/i32\n    origin b outlives a\n    origin c outlives d\n    let z: ref/ref{a}/i32 = y\n    let g = func [z] () -> ref{d}/ref{a}/i32 => z\n    return g()\n")]
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32, d: ref/i32, y: ref{c}/ref{b}/i32) -> ref{d}/ref{a}/i32\n    origin b outlives a\n    origin c outlives d\n    let z: ref/ref{a}/i32 = y\n    return z\n")]
    [InlineData("func f(a: ref/i32, b: ref/i32, c: ref/i32, d: ref/i32, y: ref{c}/ref{b}/i32) -> ()\n    origin b outlives a\n    let z: ref/ref{a}/i32 = y\n    let lift = func [] (v: ref{z}/i32) -> ref{z}/i32 => v\n")]
    [InlineData(HolderP + "    public var n: i32 = if true\n        var x = 1\n        var r = x@uniq\n        let t: ref/i32 = r@follow@ref\n        yield 0\n    else => 0\n")]
    [InlineData("struct Pair {origin a, origin b}\n    origin b outlives a\n" + PairInit)]
    [InlineData("group Util\n    public func pick(x: ref{origin s}/i32, y: ref{s}/i32) -> i32 => x@follow\n" + NoBase + "    public var n: i32 = Util.pick(3@ref, 4@ref)\n")]
    [InlineData("func call(a: ref/i32, s: ref/ref{origin b}/i32) -> i32\n    origin b outlives a\n" + ValueCall)]
    [InlineData("func run() -> i32\n    _ = $tryWrite(do => return 7, \"\\(42)\")\n    return 0\n")]
    [InlineData("func run() -> i32\n    _ = $tryWrite($abort(\"w\"), \"x\")\n    return 0\n")]
    public void AValidChainHasNoOriginProblem(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.Empty(Origins(c));
    }

    // DECISIONS R4-M101 (b), by construction: a default's rows are its template's, judged once in its DefaultTemplate body, and a caller's
    // Ref inside the inline copy adds no containment, so no caller body reads a template's atom, which no row of it classes (R4-M69, R4-M97).
    [Theory]
    [InlineData("func pick(x: ref{origin s}/i32, y: ref{s}/i32) -> i32 => x@follow\nfunc h(a: i32 = pick(3@ref, 4@ref)) -> i32 => a\nfunc caller() -> i32 => h()\n")]
    [InlineData("func pick(x: ref{origin s}/i32, y: ref{s}/i32) -> i32 => x@follow\nfunc d(n: i32, k: i32 = pick(n@ref, n@ref)) -> i32 => k\nfunc caller() -> i32 => d(3)\n")]
    [InlineData("func pick(x: ref{origin s}/i32, y: ref{s}/i32) -> i32 => x@follow\nfunc h(n: i32, f: () -> i32 = func [] () => pick(7@ref, 8@ref)) -> i32 => f()\nfunc caller() -> i32 => h(1)\n")]
    public void AnInlineDefaultCopyFormsNoNodeInItsCaller(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.Empty(Origins(c));
    }

    // SPEC 23.1.2 (DECISIONS R4-M118): an end a Binding failure left Unbound is a Dependent node, never a source or a judged target, so a
    // chain that starts or ends at it needs the unresolved Origin and records nothing, Binding's failure explaining the rejection: a
    // `var`'s `{origin p}` with no initializer and a containment edge into a Dependent layer.
    [Theory]
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n" +
        "func f(x: ref/i32)\n    var pending: V<i32>{origin p}\n    let b0: Option<ref{x}/ref{p}/i32> = .None\n")]
    [InlineData(Held + FailedIn + "    public func f(a: ref/i32) -> i32\n        let h0 = C.init(a)\n        let h: C{x} = h0@move\n" +
        "        let q = h.r@follow@ref\n        return q@follow\n")]
    public void AChainThatStartsOrEndsAtADependentNodeRecordsNothing(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Empty(Origins(c));
    }

    // SPEC 23.1.2 and 15.6.5 (DECISIONS R4-M118): a chain through a Dependent node holds whatever the unresolved Origin is, so it is judged
    // between its ends at its last edge, the returned value (R7-O1 H: the row is formed at the value): T1's local Borrow returned `{a}`
    // (also through a slot of its own, and with a plain local), a fixed source the premises do not order, FailedClause's escape (one
    // record at `h0@move`: the fit of `let h` is recorded at its initializer since R7-O1 H's D5, the same relation as the row its
    // value fit leaves there, PLAN G739), and BU's forms
    // through a slot of its own beside `x` (one local's, a Tuple's second set, an assignment's). Such a slot completes (DECISIONS BU-68): the records
    // stay, the assignment's at `p.q`. A meet whose operand `b` rests on no failed input is a conjunct of its own (SPEC 15.3, 23.1.2;
    // R4-M118 as amended by R7-O1 H's F-H1-4): `b outlives a` is Unproven at the returned `m` (it was AChainThatStartsOrEnds...'s row).
    [Theory]
    [InlineData(FailedEscape + "        let h0 = C.init(l@ref)\n        let h: C{x} = h0@move\n        return h.r\n", "Unsatisfied", "h.r")]
    [InlineData(Escape + "    let h: C{origin x} = h0@move\n    return h.r\n", "Unsatisfied", "h.r")]
    [InlineData(Escape + "    let h = h0@move\n    return h.r\n", "Unsatisfied", "h.r")]
    [InlineData(
        Held + FailedIn + "    public func g(a: ref/i32, b: ref/i32) -> ref{b}/i32\n        let h0 = C.init(a)\n        let h: C{x} = h0@move\n" +
        "        return h.r\n",
        "Unproven",
        "h.r")]
    [InlineData(FailedClause, "Unsatisfied", "h0@move")]
    [InlineData(Pair + FailedEscape + "        let p: P{s: x, t: origin xT} = P.init(a, l@ref)\n        return p.q\n", "Unsatisfied", "p.q")]
    [InlineData(
        FailedEscape + "        let h: (C{x}, C{origin y}) = (C.init(a), C.init(l@ref))\n        return h.1.r\n",
        "Unsatisfied",
        "h.1.r")]
    [InlineData(
        Pair + FailedEscape + "        var p: P{s: x, t: origin xT} = P.init(a, a)\n        p = P.init(a, l@ref)\n        return p.q\n",
        "Unsatisfied",
        "p.q")]
    [InlineData(
        Held + FailedIn + "    public func g(a: ref/i32, b: ref/i32) -> ref{a}/i32\n        let h0 = C.init(b)\n        let h: C{x} = h0@move\n" +
        "        let m: ref{x and b}/i32 = b\n        return m\n",
        "Unproven",
        "m")]
    public void AChainThroughADependentNodeIsJudgedBetweenItsEnds(string source, string verdict, params string[] sites)
        => Assert.Equal([.. sites.Select(x => $"{verdict}OriginRelation_Kd {x}")], Origins(MirBuildTest.Compile(source + Main)));

    // SPEC 23.1.2 and MeetNode's rule (2a0-D D15): at the longer end each operand of a meet must outlive the shorter end, so a classed
    // operand's edge beside a Dependent one is an independent judgment: a local's Borrow returned `{a}` through `pick`'s meet with the
    // failed local's Field, directly (m7) or through an inferred local (m8), is the Refuted chain it is with a slot of the Origin `a`.
    [Theory]
    [InlineData(FailedIn, "x", "        return q\n", "q")]
    [InlineData("struct D\n", "a", "        return q\n", "q")]
    [InlineData(FailedIn, "x", "        let w = q\n        return w\n", "w")]
    public void AnOperandEdgeBesideADependentOperandIsJudged(string type, string slot, string tail, string site)
    {
        var c = MirBuildTest.Compile(Held + type + "    func pick(x: ref{origin s}/i32, y: ref{s}/i32) -> ref{s}/i32 => x\n" +
            "    public func f(a: ref/i32) -> ref{a}/i32\n        let h0 = C.init(a)\n" +
            "        let h: C{" + slot + "} = h0@move\n        let l = 5\n        let q = pick(h.r, l@ref)\n" + tail + Main);
        Assert.Equal([$"{nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd)} {site}"], Origins(c));
    }

    // SPEC 11.8, 15.6.4, 15.6.5: a Borrow of mutable static storage is bounded by the body, so a relation that carries it to a fixed Origin is
    // Refuted, and used in the body it forms no problem; an immutable static's has Origin `static`.
    [Fact]
    public void AMutableStaticsBorrowStaysInItsBody()
    {
        var c = MirBuildTest.Compile("group State\n    public var count: i32 = 0\n    public let limit: i32 = 10\n    func reads() -> i32\n" +
            "        let c = count@ref\n        let l = limit@ref\n        return c@follow + l@follow\n    func lent() -> ref{static}/i32 => limit@ref\n" +
            "    func escapes() -> ref{static}/i32 => count@ref\n" + Main);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal([$"{nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd)} count@ref"], Origins(c));
    }

    // DECISIONS R4-M154 (Revision 4; MirOrigins.Outlives' contract): the walk from an end stops at a Fixed node, its own included, so
    // the Fixed nodes at or above c are c alone; c outlives b by z's implied premise (SPEC 15.3.3), so the pair holds; the body's Refuted
    // store of `local@ref` into p.* (a Finite node above c, Judge's own problem) lies past c. b need not outlive c. Fail-before: a walk
    // reaching a Fixed node read every edge of the nodes up to its index, so the Finite node joined c's bounds and the pair failed.
    [Fact]
    public void AnOutlivesWalkStopsAtAFixedNode()
    {
        const string Source = "func f(p: uniq{origin u}/ref{origin c}/i32, z: ref{origin b}/ref{c}/i32) -> i32\n    let local = 1\n" +
            "    p@follow = local@ref\n    return 0\n";
        var (origins, body, _) = Judged(Source, "f");
        var z = body.Locals.ToArray().Single(static x => x.Name == "z");
        var (b, c, site) = (z.Type!.Origin!, z.Type!.Components[0].Origin!, body.Subject(z.Source));
        Assert.Equal((MirRelation.Holds, MirRelation.Fails), (origins.Outlives(body, 0, c, b, site), origins.Outlives(body, 0, b, c, site)));
    }

    // The Z2 DECISIONS draft (M3c (i)): Judge classifies every view it is given and the Loan stratum queries only those, so a query of a
    // view Judge did not classify is a broken contract and throws, as one of another body does (before Z2: an undecided pair, the call's
    // located Unsupported_Kd).
    [Fact]
    public void AnOutlivesQueryOfAnUnclassifiedViewIsABrokenContract()
    {
        var (origins, body, _) = Judged("func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> i32 => 0\n", "f");
        var (x, y) = (body.Locals.ToArray().Single(static l => l.Name == "x"), body.Locals.ToArray().Single(static l => l.Name == "y"));
        var thrown = Assert.Throws<InvalidOperationException>(() => origins.Outlives(body, MirCases.Count(body), x.Type!.Origin!, y.Type!.Origin!, body.Subject(x.Source)));
        Assert.Contains("(InternalInvariant)", thrown.Message, StringComparison.Ordinal);
    }

    // PLAN G824 (SPEC 15.6.1, 15.6.5; MirOrigins.Fixed's contract): an Inferred Origin is Fixed under a run's views where its class's
    // edges reach one Fixed node from it and back, neither path through another Fixed node. r's referent slot equals a (uniq's invariance)
    // and b reaches it too: Fixed, but not under no view. s and t lie on one cycle through two Fixed nodes (a -> s -> b -> t -> a), each
    // between a and b: not Fixed. a reaches w, which reaches no Fixed node: not Fixed. Each is a reassignable local's Inferred atom (a
    // `let` local takes its initializer's Type).
    [Fact]
    public void AnInferredOriginIsFixedOnACycleThroughOneFixedNode()
    {
        const string Source = "func f(p: uniq{origin u}/ref{origin a}/i32, o: uniq{origin v}/ref{origin b}/i32, q: ref{a}/i32, " +
            "y: ref{b}/i32) -> i32\n    var s = q\n    o@follow = s\n    var t = y\n    p@follow = t\n    var w = q\n    let lb = 1\n" +
            "    var r = p@move\n    r@follow = o@follow\n    r@follow = lb@ref\n    return w@follow\n";
        var (origins, body, c) = Judged(Source, "f");
        var (rows, views, locals) = (c.Types.OriginRows(body.Key.Body), MirCases.Every(body), body.Locals.ToArray());
        bool Fixed(string name, bool referent, ulong under)
        {
            var local = locals.Single(x => x.Name == name);
            var (type, site) = (referent ? local.Type!.Components[0] : local.Type!, body.Subject(local.Source));
            Assert.Equal(OriginAtomKind.Inferred, rows.Atoms[c.Types.OriginAtom(body.Key.Body, type.Origin!, site)].Kind);
            return origins.Fixed(type, site, under);
        }

        Assert.Equal(
            (true, false, false, false, false),
            (Fixed("r", true, views), Fixed("r", true, 0), Fixed("s", false, views), Fixed("t", false, views), Fixed("w", false, views)));
    }

    // V16 "F4 Refuted" (2a0-D §6.4): N finite Borrows into one chain into one fixed Origin keep the work within c·(N_o + E_o·⌈Fin/64⌉), one
    // problem per source.
    [Fact]
    public void TheRefutedWorkScalesWithTheChain()
    {
        var work = new long[3];
        var sizes = new[] { 16, 32, 64 };
        for (var i = 0; i < sizes.Length; i++)
        {
            var text = new StringBuilder("func f(x: ref/i32, c: i32) -> ref{x}/i32\n    var r = x\n");
            for (var n = 0; n < sizes[i]; n++)
            {
                text.Append($"    let l{n}: i32 = {n}\n    if c == {n} => r = l{n}@ref\n");
            }

            var (origins, body, c) = Judged(text.Append("    return r\n").ToString(), "f");
            work[i] = origins.Work;
            Assert.Equal(sizes[i], Origins(c).Count);
        }

        Assert.True(work[2] - work[1] <= (3 * (work[1] - work[0])) + 64, $"work {string.Join(", ", work)}");
    }

    // V16 "F4" (2a0-D §6.4) under MeetNode's rule (D15): a non-Fixed meet at the shorter end gets its operands' edges once per class, so on
    // fixed-roots, a class of N + 1 rows into one meet of N + 1 Origins, the stratum's work over the program's bodies stays within
    // c·(N_o + E_o·⌈Fin/64⌉) (the factor 3 of TheRefutedWorkScalesWithTheChain; quadratic before), without an Origin problem.
    [Fact]
    public void AShorterMeetsOperandEdgesFormOncePerClass()
    {
        long[] work = [.. new[] { 32, 64, 128 }.Select(static n =>
        {
            var c = MirBuildTest.Compile(VerificationWorkloads.CallableRegions("fixed-roots", n));
            var origins = new MirOrigins(c.Types, new MirCases(c.Types));
            var total = 0L;
            foreach (var body in c.BuildMir().Bodies.ToArray())
            {
                origins.Judge(body, MirCases.Count(body));
                total += origins.Work;
            }

            Assert.Empty(Origins(c));
            return total;
        })];
        Assert.True(MirBorrowsTest.Grows(work, 3), $"work {string.Join(", ", work)}");
    }

    // V16 "F4 containment" (SPEC 15.6.3): a Reborrow through N exclusive layers and then M shared ones is contained in each exclusive layer
    // and the first shared one only: N + 1 edges, whatever M.
    [Theory]
    [InlineData(4, 4)]
    [InlineData(4, 8)]
    [InlineData(8, 8)]
    public void ContainmentStopsAtTheFirstSharedLayer(int exclusive, int shared)
    {
        var text = new StringBuilder("func f() -> i32\n    var l0: i32 = 1\n");
        for (var n = 1; n <= exclusive; n++)
        {
            text.Append($"    var l{n} = l{n - 1}@uniq\n");
        }

        text.Append($"    let s1 = l{exclusive}@ref\n");
        for (var m = 2; m <= shared; m++)
        {
            text.Append($"    let s{m} = s{m - 1}@ref\n");
        }

        text.Append($"    let x = s{shared}").Append(string.Concat(Enumerable.Repeat("@follow", shared + exclusive))).Append("@ref\n    return x@follow\n");
        var (origins, _, c) = Judged(text.ToString(), "f");
        Assert.True(c.Binding.Result.IsComplete, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        Assert.Equal(exclusive + 1, origins.ContainmentEdges);
    }

    // +warm: the stratum on a body it judged before allocates nothing (pooled frames, edges, components, bitsets and the arena; the oracles
    // the view pools; the cleared report it adds to): Refuted chains, Unknown chains and edges, an Equality row failing both ways, a pair layer's two classes, a Field
    // initializer's layer oracle and Dependent ends (FailedClause); and a constructorless layer's body (DECISIONS R7-M115), Refuted.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmJudgmentAllocatesNothing()
    {
        var c = MirBuildTest.Compile("func region(input: ref/i32) -> ref{input}/i32\n    var view = input\n    let local = 5\n" +
            "    view = local@ref\n    return view\nfunc two(x: ref/i32, c: bool) -> ref{x}/i32\n    let l1 = 1\n    let l2 = 2\n" +
            "    var r = x\n    if c => r = l1@ref else => r = l2@ref\n    return r\nfunc layers(p: ref/i32) -> ref{p}/i32\n" +
            "    var local: i32 = 1\n    var r = local@uniq\n    let rr = r@uniq\n    return rr@follow@follow@ref\n" + R7Inv + Phantom +
            "func pair<s/T>(x: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    let k: Option<s{y}/ref{x}/i32> = .None\n    return 0\n" +
            "func chain(x: ref/i32, y: ref/i32) -> ref{y}/i32\n    var r = x\n    r = y\n    return r\n" + LayerCount + FailedClause +
            NoBase + LocalInit + Main);
        var program = c.BuildMir();
        var origins = new MirOrigins(c.Types, new MirCases(c.Types));
        var bodies = program.Bodies.ToArray();
        var report = new MirReport();
        var layer = Array.Find(bodies, static x => x.Key.Kind == MirBodyKind.Layer)!.Ordinal;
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
        Assert.Contains(report.All.ToArray(), x => x.Code == DiagnosticCode.UnsatisfiedOriginRelation_Kd && x.Body == layer);
        Assert.Equal(0, AllocationMeasurement.Measure(Run));
    }

    // SPEC 23.1.2 (DECISIONS R7-M634): the driver judges the relations of a nested body before those of the body around it, and the records
    // stand in the order of the bodies all the same.
    [Fact]
    public void ANestedBodysRecordComesAfterThatOfTheBodyAroundIt()
        => Assert.Equal(
            ["UnprovenOriginRelation_Kd a", "UnprovenOriginRelation_Kd x"],
            Origins(MirBuildTest.Compile("func f(a: ref/i32, b: ref/i32) -> i32\n    let r: ref{b}/i32 = a\n" +
                "    let g = func [] (x: ref{a}/i32) -> ref{b}/i32 => x\n    return 0\n" + Main)));

    // The Origin stratum's problems of a program's own bodies, as code and subject.
    private static List<string> Origins(Compilation c)
    {
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        return [.. Found(program).Select(x => $"{x.Problem.Code} {Line(c, x.Problem.Subject)}")];
    }

    // Origins, each problem with the Semantics cases that have it: `x @ref`, a binder's Semantics after the other in the body's order, a problem of several cases with `+`.
    private static List<string> OriginsByCase(Compilation c)
    {
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        var cases = new MirCases(c.Types);
        return [.. Found(program).Select(x => $"{x.Problem.Code} {Line(c, x.Problem.Subject)} @{string.Join('+', Names(x.Problem))}")];

        List<string> Names(MirProblem problem)
        {
            var (body, names) = (program.Bodies.ToArray().First(x => x.Ordinal == problem.Body), new List<string>());
            for (var view = 0; view < MirCases.Count(body); view++)
            {
                if ((problem.Views >> view & 1) != 0)
                {
                    names.Add(string.Join(',', cases.Select(body, view).ToArray().Select(static x => x.Semantics.ToString().ToLowerInvariant())));
                }
            }

            return names;
        }
    }

    // The Origin stratum's problems of a program's own bodies with their facts: the subject, then each fact's kind, site and value.
    private static List<string> Facts(Compilation c)
    {
        var program = c.BuildMir();
        return [.. Found(program).Select(x => $"{Line(c, x.Problem.Subject)}: " +
            string.Join(", ", program.Problems.Facts(x.Index).ToArray().Select(f => $"{f.Kind} {Line(c, f.Site)} {f.Value}")))];
    }

    // The problems of a program's own bodies with an Origin stratum's code, and their indices; none of those bodies' problems is an
    // InternalInvariant_Kd (a broken view), which no row expects and the code filter would hide.
    private static IEnumerable<(MirProblem Problem, int Index)> Found(MirProgram program)
    {
        var all = program.Problems.All.ToArray();
        Assert.DoesNotContain(all, static x => x.Code == DiagnosticCode.InternalInvariant_Kd && x.Subject.Module == 0);
        return all.Select((x, i) => (x, i))
            .Where(static x => !x.x.IsRecord && x.x.Subject.Module == 0 && x.x.Code is DiagnosticCode.UnsatisfiedOriginRelation_Kd or DiagnosticCode.UnprovenOriginRelation_Kd
                or DiagnosticCode.Unsupported_Kd or DiagnosticCode.OwnershipStorageLimit_Kd);
    }

    // A program's body judged by a stratum of its own, for its work and containment edges.
    private static (MirOrigins Origins, MirBody Body, Compilation C) Judged(string source, string name)
    {
        var c = MirBuildTest.Compile(source + Main);
        var program = c.BuildMir();
        var body = program.Bodies.ToArray().Single(x => x.Key is { Kind: MirBodyKind.Fn } && x.Key.Decl?.Name == name);
        var origins = new MirOrigins(c.Types, new MirCases(c.Types));
        origins.Judge(body, MirCases.Count(body));
        return (origins, body, c);
    }

    private static string Line(Compilation c, SourceRef site) => c.SyntaxOf(site).ToString()!.Split('\n')[0].Trim();
}
