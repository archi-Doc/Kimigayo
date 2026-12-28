// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 15.3.3, 15.4.4, 15.6.1, 23.1: a local's written Type binds its slots by its attached clauses, and its initializer fits that
// Type. Each slot of the fit is an Origin relation by the slot's variance, `==` at an invariant position, reported with facts at the
// initializer; it was a fact-less UnprovenConstraint_Kd at the declaration (q34), hidden whenever Binding failed elsewhere (q30). A
// slot inside a Type argument follows the generic slot's variance, also at a value call's argument. A clause of a local, Field or Case
// that does not hold is a declared relation, never InvalidOriginBinding_Kd (q31 f2): it is located at the initializer when the
// initializer supplies one of its ends and relates the clause with the role `relation`. A local annotation also proves its Type's own
// clauses, each a declared relation at the Type occurrence.
public partial class LocalOriginClauseTest
{
    // PLAN G1369's rows (also ClosureEnvironmentOriginTest's, OriginPremiseCatalogTest's and TypedBorrowConversionTest's): a Type with
    // one slot its Field reads, a Type with two, and a Container alias whose clause equates its set's slot with `static`.
    internal const string CursorType = "struct Cursor {origin at}\n    public let item: ref{at}/i32\n    public init(item: ref{at}/i32) => self.item = item\n";

    internal const string TwoType = "struct Two {origin a, origin b}\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
        "    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n";

    // A projection base whose slot the projection drops (`Item` is i32), so no fit reaches it (LocalRegionCompletionTest's program); also
    // LocalRegionInferenceTest's inv_low rows.
    internal const string Dropped = "contract Src\n    associate Item\n    func read(self: ref/Self) -> Self.Item\nstruct S {origin s}\n    Self is Src\n    public let v: ref{s}/i32\n" +
        "    public init(v: ref{s}/i32) => self.v = v\n    public func read(self: ref/Self) -> i32 => 1\n";

    // A Type with one slot its Field reads (also LocalRegionInferenceTest's rb_let rows).
    internal const string Holder = "struct H {origin s}\n    public let item: ref{s}/i32\n    public init(item: ref{s}/i32) => self.item = item\n\n";

    private const string Main = "public func main() => ()\n";

    private const string AliasOuter = "alias H => (Outer<i32>{static}.Helpers)\n" +
        "struct Outer<T> {origin source}\n    public group Helpers\n        public func keep(value: ref{source}/i32) -> ref{source}/i32 => value\n";

    // Exclusive storage of a borrow makes `s` invariant; `t` is the outer, covariant slot.
    private const string Exclusive = "struct U {origin s, origin t}\n    origin s outlives t\n    public let item: uniq{t}/ref{s}/i32\n    public init(item: uniq{t}/ref{s}/i32) => self.item = item@move\n\n";

    // A stored function's input makes `s` contravariant.
    private const string Callback = "struct C {origin s}\n    public let call: (ref{s}/i32) -> i32\n    public init(call: (ref{s}/i32) -> i32) => self.call = call@move\n\n";

    // Generic slots by variance: exclusive storage of `T` makes it invariant, a stored function's input contravariant and owned storage
    // covariant, so the slots of a Type argument follow that position (SPEC 15.3.5).
    private const string Writer = "struct W<T> {origin t}\n    public let slot: uniq{t}/T\n    public init(slot: uniq{t}/T) => self.slot = slot@move\n\n";

    private const string Reader = "struct R<T>\n    public let call: (T) -> i32\n    public init(call: (T) -> i32) => self.call = call@move\n\n";

    private const string Box = "struct B<T>\n    public let value: T\n    public init(value: T) => self.value = value@move\n\n";

    private const string Payload = "struct V<T> {origin source}\n    public let value: ref{source}/T\n    public init(value: ref{source}/T) => self.value = value\n\n";

    // A Type with its own clause, a premise of its definition that each use proves.
    private const string Ordered = "struct S {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n\n";

    // A function whose result is that Type, formed from its parameters.
    private const string Make = "func make(p: ref/i32, q: ref/i32) -> S{a: p, b: q}\n    return S.init(p, q)\n\n";

    // Local annotations that prove S's clause by a premise and by an initializer's Type, and a meet kept as a local's Origin, executed.
    private const string TypePremises = Holder + Ordered +
        "func premise(p: ref/i32, q: ref/i32, r: ref/i32, s: S{a: p, b: q}) -> i32\n    origin p outlives r\n    origin r outlives q\n    let s2: S{a: origin wA, b: origin wB} = s@move\n        origin wA == r\n        origin wB == q\n    return s2.x@follow * 10 + s2.y@follow\n" +
        "func inferred(p: ref/i32, q: ref/i32, s: S{a: p, b: q}) -> i32\n    let s2: S = s@move\n    let s3: S{a: origin wA2, b: origin wB2} = s2@move\n        origin wA2 == p\n        origin wB2 == q\n    return s3.x@follow * 10 + s3.y@follow\n" +
        "func pass(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    return premise(p, q, p, S.init(p, q)) + inferred(p, q, S.init(p, q))\n" +
        "func view(a: uniq/i32) -> i32\n    let h0 = H.init(a@ref)\n    let h: H{origin x} = h0@move\n    return h.item@follow\n" +
        "let one = 1\nlet two = 2\nrequire pass(one@ref, two@ref) == 24 else => $abort(\"type clause\")\nvar four = 4\nrequire view(four@uniq) == 4 else => $abort(\"meet\")\nConsole.writeLine(\"ok\")";

    // A Field clause proven by its Type's premise and a Type's own clause.
    private const string FieldPair = "struct Pair {origin a, origin b}\n    origin a outlives b\n    let item: V<i32>{a}\n        origin a outlives b\n    let other: ref{b}/i32\n    public init(item: V<i32>{a}, other: ref{b}/i32)\n        self.item = item@move\n        self.other = other\n    public func sum(self: ref/Self) -> i32 => self.item.value@follow + self.other@follow\n\n";

    // A Type argument's slots by the generic slot's variance (Holder, Box), a Case's clauses binding its payloads, FieldPair formed over an
    // input Origin and over two Borrows of one local (two finite Origins: PLAN G1459's loc, accepted since G966), executed.
    private const string Nested = Holder + Box + Payload +
        "func box<T>(value: T) -> B<T> => B<T>.init(value@move)\n\n" +
        "func covariant(a: ref/i32, b: ref/i32, b0: B<H{a}>) -> i32\n    origin a outlives b\n    let w: B<H{origin x}> = b0@move\n        origin x == b\n    return w.value.item@follow\n" +
        "enum E {origin a, origin b}\n    Both(V<i32>{a}, V<i32>{b})\n    Neither\n\n" + FieldPair +
        "func both(e: E) -> i32\n    match e\n        .Both(let v, let w) => return v.value@follow * 10 + w.value@follow\n        .Neither => return 0\n" +
        "func field(p: ref/i32) -> i32 => Pair.init(V<i32>.init(p), p).sum()\n" +
        "let one = 1\nlet two = 2\nrequire covariant(one@ref, two@ref, box(H.init(one@ref))) == 1 else => $abort(\"covariant\")\n" +
        "require both(E.Both(V<i32>.init(one@ref), V<i32>.init(two@ref))) == 12 else => $abort(\"case\")\n" +
        "require field(two@ref) == 4 and Pair.init(V<i32>.init(two@ref), two@ref).sum() == 4 else => $abort(\"field\")\nConsole.writeLine(\"ok\")";

    private const string Executed = Holder +
        "func same(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x == a\n    return h.item\n" +
        "func premise(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    origin a outlives b\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x == b\n    return h.item\n" +
        "func meet(a: ref/i32, b: ref/i32) -> i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin b outlives x\n    return h.item@follow\n" +
        "let one = 1\nlet two = 2\nrequire same(one@ref, two@ref)@follow == 1 and premise(one@ref, two@ref)@follow == 1 and meet(one@ref, two@ref) == 1 else => $abort(\"local clause\")\nConsole.writeLine(\"ok\")";

    // A5 judges the fit and locates its record at the local's initializer `h0@move`, the value that supplies the longer end (H11b D5,
    // R7-O1 H; R6-check H5 had left it at the row's use, the whole declaration).
    [Theory]
    // q30 f: `x.s == b` binds the slot, so the initializer's `a` must outlive it.
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x == b\n    return 0\n", "h0@move", "outlives", "requires a outlives b, which is not proven")]
    // q34: the same with a use; it was a fact-less UnprovenConstraint_Kd at the whole declaration.
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x == b\n    return h.item\n", "h0@move", "outlives", "requires a outlives b, which is not proven")]
    // A contravariant slot reverses the relation.
    [InlineData(Callback + "func f(a: ref/i32, b: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n    let h0 = C.init(g@move)\n    let h: C{origin x} = h0@move\n        origin x == b\n    return 0\n", "h0@move", "outlives", "requires b outlives a, which is not proven")]
    // So does a slot that a nested Type's contravariant slot binds: the chain reaches it in a stored signature (SPEC 15.3.5; PLAN G1456).
    [InlineData(
        Callback + "struct Re {origin r}\n    public let inner: C{r}\n    public init(inner: C{r}) => self.inner = inner@move\n\n" +
        "func f(a: ref/i32, b: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n    let h0 = Re.init(C.init(g@move))\n    let h: Re{origin x} = h0@move\n        origin x == b\n    return 0\n",
        "h0@move",
        "outlives",
        "requires b outlives a, which is not proven")]
    // An invariant slot is one `==` relation. `b outlives slot` proves U's own clause for the local's Type, U<b, slot>, which bounds
    // the omitted outer slot otherwise (ATypeClauseBoundsAnOmittedSlotSoOnlyTheFitFails).
    [InlineData(Exclusive + "func f(a: ref/i32, b: ref/i32, slot: uniq/ref{a}/i32) -> i32\n    origin b outlives slot\n    let h0 = U.init(slot)\n    let h: U{s: origin xS, t: origin xT} = h0@move\n        origin xS == b\n    return 0\n", "h0@move", "==", "requires a == b, which is not proven")]
    // With `a outlives b` proven, only the reverse direction fails, and A5's record shows that direction as its `outlives` relation
    // (H3b T47: it was `b == a`).
    [InlineData(Exclusive + "func f(a: ref/i32, b: ref/i32, slot: uniq/ref{a}/i32) -> i32\n    origin a outlives b\n    origin b outlives slot\n    let h0 = U.init(slot)\n    let h: U{s: origin xS, t: origin xT} = h0@move\n        origin xS == b\n    return 0\n", "h0@move", "outlives", "requires b outlives a, which is not proven")]
    // inv_up: I, SPEC 15.3.6's invariant row (R7-O2 A4-L, Q-B): the clause `b outlives x.s` is an upper bound of the invariant slot, so
    // its candidate satisfies the clause and the fit `x.s == a` fails in its `b outlives a` direction (it was the clause's declared
    // relation, AClauseThatDoesNotHoldIsADeclaredRelation's row).
    [InlineData(Exclusive + "func f(a: ref/i32, b: ref/i32, slot: uniq/ref{a}/i32) -> i32\n    let h0 = U.init(slot)\n    let h: U{s: origin xS, t: origin xT} = h0@move\n        origin b outlives xS\n    return 0\n", "h0@move", "outlives", "requires b outlives a, which is not proven")]
    public void ASlotFitIsARelationAtItsDeclaration(string body, string at, string relation, string label)
    {
        var source = body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), DiagnosticCategory.Proof), (error.Code, error.Category));
        Assert.Equal((at, label), (Text(source, error.Span), error.Label));
        var reason = error.Reason!;
        Assert.Equal(["relation", "longer", "shorter", "source", "destination"], reason.Select(static x => x.Name));
        Assert.Equal((relation, "fit"), (reason[0].Value, reason[3].Value));
        Assert.All(reason[1..3], static x => Assert.Equal(("expression", DiagnosticValueKind.Origin), (x.Origin, x.Kind)));
        Assert.Null(error.Related);
    }

    // SPEC 15.3.5, 15.6.1: a Type argument's slots follow the variance of the generic slot that holds it, composed with the enclosing
    // position: `==` under an invariant one (W stores `uniq/T`) and reversed under a contravariant one (R reads `(T) -> i32`), at a
    // local annotation and at a value call's argument alike. They were judged covariantly, so these were accepted (the value calls
    // under a premise, the rest outright), and a write of a shorter H through W failed only at generation. A5 locates a local
    // annotation's fit at its initializer (H11b D5, R7-O1 H; R6-check H5 had it at the declaration), and where the forward relation of
    // an `==` is proven its record is the failing direction's `outlives` relation (H3b T47: it was `b == a`).
    [Theory]
    [InlineData(Writer + "func f(a: ref/i32, b: ref/i32, w0: W<H{a}>) -> i32\n    let w: W<H{origin x}> = w0@move\n        origin x == b\n    return 0\n", "w0@move", "==", "requires a == b, which is not proven")]
    [InlineData(Writer + "func f(a: ref/i32, b: ref/i32, w0: W<H{a}>) -> i32\n    origin a outlives b\n    var w: W<H{origin x}> = w0@move\n        origin x == b\n    w.slot@follow = H.init(b)\n    return 0\n", "w0@move", "outlives", "requires b outlives a, which is not proven")]
    [InlineData(Reader + "func f(a: ref/i32, b: ref/i32, c0: R<H{a}>) -> i32\n    origin a outlives b\n    let c: R<H{origin x}> = c0@move\n        origin x == b\n    return (c.call)(H.init(b))\n", "c0@move", "outlives", "requires b outlives a, which is not proven")]
    // An exclusive target under a contravariant slot is invariant: the reversed outer `q outlives p` holds, and the target's slot
    // needs `==`. Its fit judges equality at the inner slot; the proven forward relation leaves only the reverse direction to report.
    [InlineData(Reader + "func f(a: ref/i32, b: ref/i32, p: ref/i32, q: ref/i32, r0: R<uniq{p}/H{a}>) -> i32\n    origin a outlives b\n    origin q outlives p\n    origin b outlives q\n    let r: R<uniq{q}/H{origin x}> = r0@move\n        origin x == b\n    return 0\n", "r0@move", "outlives", "requires b outlives a, which is not proven")]
    // A value call's argument: covariant (it was a fact-less UnprovenConstraint_Kd), invariant and contravariant.
    [InlineData("func use(a: ref/i32, b: ref/i32, h0: H{a}, k: (H{b}) -> i32) -> i32\n    return k(h0@move)\n", "h0@move", "outlives", "requires a outlives b, which is not proven")]
    [InlineData(Writer + "func use(a: ref/i32, b: ref/i32, w0: W<H{a}>{b}, k: (W<H{b}>{b}) -> i32) -> i32\n    origin a outlives b\n    return k(w0@move)\n", "w0@move", "outlives", "requires b outlives a, which is not proven")]
    [InlineData(Reader + "func use(a: ref/i32, b: ref/i32, c0: R<H{a}>, k: (R<H{b}>) -> i32) -> i32\n    origin a outlives b\n    return k(c0@move)\n", "c0@move", "outlives", "requires b outlives a, which is not proven")]
    public void ATypeArgumentsSlotFollowsItsPosition(string body, string at, string relation, string label)
    {
        var source = Holder + body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), DiagnosticCategory.Proof), (error.Code, error.Category));
        Assert.Equal((at, label), (Text(source, error.Span), error.Label));
        var reason = error.Reason!;
        Assert.Equal(["relation", "longer", "shorter", "source", "destination"], reason.Select(static x => x.Name));
        Assert.Equal((relation, "fit"), (reason[0].Value, reason[3].Value));
    }

    // The whole program behind the write through W: a caller passes a shorter `b`, so `f` stores a borrow of `two` where its caller's
    // Type promises `one`'s Origin. Only `f`'s relation is reported; it was accepted and failed at generation. A5's record is at the
    // initializer `w0@move` (H11b D5, R7-O1 H; R6-check H5 had it at the declaration) and names the failing direction, `b outlives a`
    // (H3b T47: it was `b == a`).
    // SPEC 15.4.4, 15.3.7 (PLAN G778): a local's Origin clause resolves Origins only at uses inside that local, so a call beside it in the
    // same block has the premise environment of its own anchor. With the function's `origin a outlives b` the local's fit of `a` to
    // `x.s == b` is valid; without it that relation is unproven.
    [Theory]
    [InlineData("    origin a outlives b\n", true)]
    [InlineData("", false)]
    public void ACallBesideALocalWithAnOriginClauseHasItsOwnPremises(string clause, bool valid)
    {
        var source = Holder + $"func g(a: ref/i32, b: ref/i32) -> ref{{b}}/i32\n{clause}    let h0 = H.init(a)\n    let h: H{{origin x}} = h0@move\n" +
            "        origin x == b\n    let k = H.init(b)\n    return h.item\n" + Main;
        Assert.Equal(valid ? [] : [nameof(DiagnosticCode.UnprovenOriginRelation_Kd)], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
    }

    [Fact]
    public void AWriteThroughAnInvariantTypeArgumentIsNotAccepted()
    {
        var source = Holder + Writer + "func wrap<T>(slot: uniq/T) -> W<T>\n    return W<T>.init(slot)\n\n" +
            "func f(a: ref/i32, b: ref/i32, w0: W<H{a}>) -> i32\n    origin a outlives b\n    var w: W<H{origin x}> = w0@move\n        origin x == b\n    w.slot@follow = H.init(b)\n    return 0\n\n" +
            "func g(a: ref/i32, w0: W<H{a}>) -> i32\n    let two = 222\n    return f(a, two@ref, w0@move)\n\n" +
            "public func main()\n    let one = 1\n    var holder = H.init(one@ref)\n    let r = g(one@ref, wrap(holder@uniq))\n    Console.writeLine(\"\\(holder.item@follow) \\(r)\")\n";
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "w0@move", "requires b outlives a, which is not proven"), (error.Code, Text(source, error.Span), error.Label));
        Assert.Equal(source.IndexOf("var w: W<H{origin x}> = w0@move", StringComparison.Ordinal) + "var w: W<H{origin x}> = ".Length, error.Span!.Value.Start);
    }

    // q30: a bare initializer that must be moved and the slot relation are independent problems of the same declaration.
    [Fact]
    public void ATransferAndTheSlotRelationAreBothReported()
    {
        var source = Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0\n        origin x == b\n    return 0\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;

        // H5 restores the independent UnprovenOriginRelation_Kd (PD29), which R6-check H1 read without while the old analysis skipped a
        // program whose Binding is incomplete: A5 judges the fit and locates it at the initializer `h0` (H11b D5, R7-O1 H; H5 had it at
        // the declaration), published after Binding's TransferRequired_Kd there.
        Assert.Equal(
            [(nameof(DiagnosticCode.TransferRequired_Kd), "h0", "h0 cannot be read as a Copy value"), (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h0", "requires a outlives b, which is not proven")],
            errors.Select(x => (x.Code, Text(source, x.Span), x.Label)));
    }

    [Theory]
    // q31 f2: the inferred slot is the initializer's `a`, which the clause requires to outlive `b`.
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x outlives b\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h0@move", "requires a outlives b, which is not proven", null, "origin x outlives b")]
    // A Field's clause has no initializer: it is located at the clause, which names the Type's slots as written there.
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n\nstruct Wrong {origin a, origin b}\n    let item: V<i32>{a}\n        origin a outlives b\n\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "origin a outlives b", "requires a outlives b, which is not proven", null, "origin a outlives b")]
    // So is a Case's clause, which binds its payload's set like a Field's (it was MissingOriginBinding_Kd at the payload).
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n\nenum E {origin a, origin b}\n    One(V<i32>{a})\n        origin a outlives b\n    Two(ref{b}/i32)\n\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "origin a outlives b", "requires a outlives b, which is not proven", null, "origin a outlives b")]
    // A method's local clause names the receiver's slots through `self`, which the method's own clauses can relate.
    [InlineData(Holder + "struct S {origin a, origin b}\n    public let first: ref{a}/i32\n    public let second: ref{b}/i32\n    public func view(self: ref/Self) -> i32\n        let h0 = H.init(self.second)\n        let h: H{origin x} = h0@move\n            origin x outlives self.a\n        return h.item@follow\n\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h0@move", "requires self.b outlives self.a, which is not proven", null, "origin x outlives self.a")]
    // C7: I, SPEC 15.4.4 ("A local's declaration fixes its Type and inference variables") with D5 (R7-O2 A4-L, the Middle's Q-D;
    // m-ruling-a4l-p2r 1): a clause end that resolves to a region slot of the local that the initializer never matched and no equality
    // fixes is the initializer's to supply. inv_low_bad's dropped `l.s` (LocalRegionInferenceTest's inference pair): `l.s outlives q`
    // needs `p outlives q` (SPEC 15.3.6), and the record moves from the clause to the initializer `(1, 2, 3)`, D5's one move. Its twin,
    // a clause on written Origins, stays at the clause.
    [InlineData(LocalRegionInferenceTest.InvLow + LocalRegionInferenceTest.InvLowBody, nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "(1, 2, 3)", "requires p outlives q, which is not proven", null, "origin l outlives q")]
    [InlineData(Dropped + "func f(p: ref/i32, q: ref/i32) -> i32\n    let w: S{origin x}.Item = 5\n        origin x == p\n        origin p outlives q\n    return w\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "origin p outlives q", "requires p outlives q, which is not proven", null, "origin p outlives q")]
    // eq_bad: I, SPEC 15.3.6 ("Unless fixed by equality") with 15.4.4 (R7-O2 A4-L, cause 4): a slot its written equality fixes is not the
    // local's inferred region, so the initializer supplies neither end of `x.s outlives q` and the record stays at the clause; so does
    // the projection-dropped slot that `x.s == p` fixes, another form under the same rule (m-ruling-a4l-p2r 1). eq_mix: I, the omitted
    // s.b beside the fixed s.a is the initializer's `q` (15.3.6), so `q outlives p` is the initializer's (D5).
    [InlineData(Holder + "func f(p: ref/i32, q: ref/i32) -> i32\n    let h0 = H.init(p)\n    let h: H{origin x} = h0@move\n        origin x == p\n        origin x outlives q\n    return h.item@follow\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "origin x outlives q", "requires p outlives q, which is not proven", null, "origin x outlives q")]
    [InlineData(Dropped + "func f(p: ref/i32, q: ref/i32) -> i32\n    let w: S{origin x}.Item = 5\n        origin x == p\n        origin x outlives q\n    return w\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "origin x outlives q", "requires p outlives q, which is not proven", null, "origin x outlives q")]
    [InlineData(TwoType + "func f(p: ref/i32, q: ref/i32) -> i32\n    let t0 = Two.init(p, q)\n    let t: Two{a: origin sA, b: origin sB} = t0@move\n        origin sA == p\n        origin sB outlives p\n    return t.x@follow\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "t0@move", "requires q outlives p, which is not proven", null, "origin sB outlives p")]
    public void AClauseThatDoesNotHoldIsADeclaredRelation(string body, string code, string at, string label, string? borrow, string clause)
        => AssertDeclared(body + Main, code, at, label, borrow, clause);

    // cl_var (R7-O2 A4-L, the Middle's answer 2): a `let` local's clause naming an earlier `var` local's slot, `v.s` (SPEC 15.2.1, 15.4.4),
    // and a parameter's, is a bound of v's region recorded at the declaration and judged once after the body (SPEC 15.3.3). V: v's
    // candidate is its fit's x.s (15.3.6), so x.s outlives x.s. I: v holds the body-local Borrow l@ref, which cannot outlive the fixed x.s
    // (15.6.5 Refuted): one record at the clause, whose ends are not h's.
    [Theory]
    [InlineData("    var v: H{origin y} = H.init(x.item)\n", null)]
    [InlineData("    let l = 5\n    var v: H{origin y} = H.init(l@ref)\n", "origin v.s outlives x.s")]
    public void AClauseOnAnotherLocalsVarRegionIsJudgedOnce(string earlier, string? at)
    {
        var source = Holder + "func f(x: H, a: ref/i32) -> i32\n" + earlier + "    let h: H{origin w} = H.init(a)\n        origin v.s outlives x.s\n    return h.item@follow + v.item@follow\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(at is null ? [] : [(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), at)], errors.Select(x => (x.Code, Text(source, x.Span))));
    }

    // mm_let, mm_var: I, SPEC 10.2 and 15.6.1 (R7-O2 A4-L, the Middle's Q-D, C3): a Type mismatch at the initializer, after which no
    // Origin relation forms, so the slot that has no bound adds no record at `return r`, `let` or `var`.
    [Theory]
    [InlineData("let")]
    [InlineData("var")]
    public void AMismatchedInitializerAddsNoOriginRecord(string keyword)
        => Assert.Equal(["TypeMismatch_Kd 2:23"], DiagnosticCorpus.LocatedRecords($"func f(a: ref/i32) -> ref{{a}}/bool\n    {keyword} r: ref/bool = a\n    return r\n" + Main).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2))));

    // A body-local Borrow can never outlive a fixed Origin: A5's one record at the initializer that supplies the clause's end (H11b D5,
    // R7-O1 H), naming the Borrow that supplied it and relating the clause; its twin at the clause (R6-check H5, H0b §5.4, R4-M108, H3b
    // T50) went with Binding's record.
    [Fact]
    public void ABodyLocalBorrowsClauseIsOneRecordAtTheInitializer()
    {
        var source = Holder + "func f(a: ref/i32) -> i32\n    let local = 3\n    let h: H{origin x} = H.init(local@ref)\n        origin x outlives a\n    return h.item@follow\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(
            (nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), DiagnosticCategory.Language, "H.init(local@ref)", "requires the borrow local@ref outlives a, which is false"),
            (error.Code, error.Category, Text(source, error.Span), error.Label));
        Assert.Equal(["relation=outlives", "longer=local@ref", "shorter=a", "source=declared"], error.Reason!.Select(static x => $"{x.Name}={x.Value}"));
        Assert.Equal([("borrow", "local@ref"), ("origin", "local@ref"), ("relation", "origin x outlives a")], error.Related!.Select(x => (x.Role, Text(source, x.Span))));
    }

    // SPEC 15.3.6 ("Unless fixed by equality"), DECISIONS R8-M56 (PLAN G1369): a local's clause equating its slot with another Origin
    // fixes the value the slot's region publishes, `let` or `var`; the initializer's candidate fits it there, one record at the
    // initializer, and the body reads the fixed value (t4_body_bad: the returned c.item reads p, no second record); a later assignment
    // fits the same value (15.4.4; t4_assign_var_bad, t4_assign_var_ok). An equality of two slots fixes neither until one is fixed, then
    // the other through it (rv_chain_in: s.b is p, s.a is s.b). A Container alias's clause equating its set's slot fixes that slot of
    // the alias's Type (SPEC 15.3.3's alias row), read so at each use (alias_eq, alias_eq_ok).
    [Theory]
    [InlineData(CursorType + "func f(p: ref/i32) -> ref{p}/i32\n    let c: Cursor{origin k} = Cursor.init(p)\n        origin k == p\n    return c.item\n" + Main, null)] // t4_body
    [InlineData(CursorType + "func f(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    let c: Cursor{origin k} = Cursor.init(q)\n        origin k == p\n    return c.item\n" + Main, "Cursor.init(q)")] // t4_body_bad
    [InlineData(CursorType + "func f(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    var c: Cursor{origin k} = Cursor.init(p)\n        origin k == p\n    c = Cursor.init(q)\n    return c.item\n" + Main, "Cursor.init(q)")] // t4_assign_var_bad
    [InlineData(CursorType + "func f(p: ref/i32, q: ref/i32) -> ref{p}/i32\n    var c: Cursor{origin k} = Cursor.init(p)\n        origin k == p\n    c = Cursor.init(p)\n    return c.item\n" + Main, null)] // t4_assign_var_ok
    [InlineData(TwoType + "func f(p: ref/i32) -> ref{p}/i32\n    let t: Two{a: origin sA, b: origin sB} = Two.init(p, p)\n        origin sA == sB\n        origin sB == p\n    return t.x\n" + Main, null)] // rv_chain_in
    [InlineData(AliasOuter + "func f(p: ref{static}/i32) -> ref{static}/i32 => H.keep(p)\n" + Main, null)] // alias_eq_ok
    [InlineData(AliasOuter + "func f(p: ref/i32) -> ref{static}/i32 => H.keep(p)\n" + Main, "p)")] // alias_eq
    public void AnEqualityFixesTheSlotItsDeclarationPublishes(string source, string? at)
    {
        var errors = ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Equal(at is null ? 0 : 1, errors.Length);
        if (at is not null)
        {
            Assert.Equal(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), errors[0].Code);
            Assert.StartsWith(at, source[errors[0].Span.Start..], StringComparison.Ordinal);
        }
    }

    // SPEC 7.7.1, 15.3.3: a local clause in an anonymous function, over its own inputs' Origins or over an enclosing function's captured
    // Origins, that does not hold is a declared relation at the initializer, relating the clause.
    [Theory]
    [InlineData(Holder + "public func main()\n    let one = 1\n    let two = 2\n    let g = func (a: ref/i32, b: ref/i32) -> i32\n        let h0 = H.init(a)\n        let h: H{origin x} = h0@move\n            origin x outlives b\n        return 0\n    Console.writeLine(\"\\(g(one@ref, two@ref))\")\n", "requires a outlives b, which is not proven", "origin x outlives b")]
    [InlineData(Holder + "func outer(p: ref/i32, q: ref/i32) -> i32\n    let g = func [p, q] () -> i32\n        let h0 = H.init(p)\n        let h: H{origin x} = h0@move\n            origin x outlives q\n        return 0\n    return g()\n" + Main, "requires p outlives q, which is not proven", "origin x outlives q")]
    public void AClauseInAnAnonymousFunctionIsADeclaredRelation(string source, string label, string clause)
    {
        var error = AssertDeclared(source, nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h0@move", label, null, clause);
    }

    // An `==` clause that does not hold is an `==` declared relation, on a local, on a Field and in an anonymous function.
    [Theory]
    [InlineData("func f(a: ref/i32, b: ref/i32) -> i32\n    let x: ref{a}/i32 = a\n        origin a == b\n    return x@follow\n" + Main)]
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n\nstruct Wrong<T> {origin a, origin b}\n    let item: V<T>{a}\n        origin a == b\n\n" + Main)]
    [InlineData("public func main()\n    let one = 1\n    let g = func (a: ref/i32, b: ref/i32) -> i32\n        let x: ref{a}/i32 = a\n            origin a == b\n        return x@follow\n    Console.writeLine(\"\\(g(one@ref, one@ref))\")\n")]
    public void ADeclaredEqualityRequiresAnEqualityPremise(string source)
    {
        var error = AssertDeclared(source, nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "origin a == b", "requires a == b, which is not proven", null, "origin a == b");
    }

    // SPEC 15.3.6, 15.4.4: the Milestone 13 and 29 clause shapes, a slot equal to its initializer's or proven by a premise, a covariant
    // inferred slot bounded by both the initializer and a clause (the meet of its upper bounds), and a contravariant slot whose
    // relation a premise proves.
    [Theory]
    [InlineData("struct Cursor<T> {origin source}\n    let values: Slice<T>{source}\n    public init(values: Slice<T>)\n        origin values.source == source\n        self.values = values\n\n")]
    [InlineData("struct View<T> {origin source}\n    let values: Slice<T>{source}\n    public init(values: Slice<T>)\n        origin values.source == source\n        self.values = values\n    public func take(self: Self) -> Slice<T>{source}\n        let local: Slice<T>{origin v} = self.values\n            origin v == source\n        return local\n\n")]
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x == a\n    return h.item\n")]
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    origin a outlives b\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x == b\n    return h.item\n")]
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin b outlives x\n    return h.item@follow\n")]
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    origin a outlives b\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x outlives b\n    return h.item@follow\n")]
    [InlineData(Callback + "func f(a: ref/i32, b: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n    origin b outlives a\n    let h0 = C.init(g@move)\n    let h: C{origin x} = h0@move\n        origin x == b\n    return 0\n")]
    // A Type argument at an invariant position with equal slots, at a contravariant one under the reversed premise, and at value
    // call arguments of both.
    [InlineData(Holder + Writer + "func f(a: ref/i32, b: ref/i32, w0: W<H{a}>) -> i32\n    var w: W<H{origin x}> = w0@move\n        origin x == a\n    w.slot@follow = H.init(a)\n    return w.slot@follow.item@follow\n")]
    [InlineData(Holder + Reader + "func f(a: ref/i32, b: ref/i32, c0: R<H{a}>) -> i32\n    origin b outlives a\n    let c: R<H{origin x}> = c0@move\n        origin x == b\n    return (c.call)(H.init(b))\n")]
    [InlineData(Holder + Writer + "func use(a: ref/i32, w0: W<H{a}>{a}, k: (W<H{a}>{a}) -> i32) -> i32\n    return k(w0@move)\n")]
    [InlineData(Holder + Reader + "func use(a: ref/i32, c0: R<H{a}>, k: (R<H{a}>) -> i32) -> i32\n    return k(c0@move)\n")]
    // An exclusive target under a contravariant slot with equal target slots and the reversed outer premise (p2e's counterpart).
    [InlineData(Holder + Reader + "func f(a: ref/i32, b: ref/i32, p: ref/i32, q: ref/i32, r0: R<uniq{p}/H{a}>) -> i32\n    origin a == b\n    origin q outlives p\n    origin b outlives q\n    let r: R<uniq{q}/H{origin x}> = r0@move\n        origin x == b\n    return 0\n")]
    // An anonymous function's clause proven: the input states `static`, which outlives every Origin, or the enclosing function states
    // the premise. An input that names a sibling's per-call Origin, `(a: ref/i32 during b, b: ref/i32)`, is invalid (SPEC 15.3.4, 8.10;
    // PLAN G972, the owner's O-403 (b)): OriginRelationDiagnosticTest's loc row.
    [InlineData(Holder + "func f() -> i32\n    let g = func (a: ref{static}/i32, b: ref/i32) -> i32\n        let h0 = H.init(a)\n        let h: H{origin x} = h0@move\n            origin x outlives b\n        return h.item@follow\n    return 0\n")]
    [InlineData(Holder + "func outer(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    let g = func [p, q] () -> i32\n        let h0 = H.init(p)\n        let h: H{origin x} = h0@move\n            origin x outlives q\n        return h.item@follow\n    return g()\n")]
    // The `==` premise applied to a local's clause.
    [InlineData("func f(a: ref/i32, b: ref/i32) -> i32\n    origin a == b\n    let x: ref{a}/i32 = a\n        origin a == b\n    return x@follow\n")]
    public void AProvenLocalRelationIsAccepted(string body)
    {
        var output = DiagnosticCorpus.Check(body + Main);
        Assert.True(output.Accepted, string.Join("\n", output.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 15.3.3: a Field's or Case's clause is proven where the Type states the premise in its Constraint region. A Type's
    // own clause was a fallback PrerequisiteUnavailable_Kd in every program without another Error, since control flow read it as an
    // untyped expression; a Phantom slot's clause is accepted too.
    [Theory]
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n\nstruct Right {origin a, origin b}\n    origin a outlives b\n    let item: V<i32>{a}\n        origin a outlives b\n    let other: ref{b}/i32\n\n")]
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n\nenum E {origin a, origin b}\n    origin a outlives b\n    One(V<i32>{a})\n        origin a outlives b\n    Two(ref{b}/i32)\n\n")]
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n\nstruct Wrong {origin a, origin b}\n    origin a outlives b\n    let item: V<i32>{a}\n        origin a outlives b\n\n")]
    [InlineData("struct V<T> {origin source}\n    public let value: ref{source}/T\n\nstruct Wrong<T> {origin a, origin b}\n    origin a == b\n    let item: V<T>{a}\n        origin a == b\n\n")]
    [InlineData(Exclusive)]
    [InlineData("struct S {origin a, origin b}\n    origin a outlives b\n    public let first: ref{a}/i32\n\n")]
    [InlineData("enum E {origin a, origin b}\n    origin a outlives b\n    One(ref{a}/i32)\n    Two\n\n")]
    // A Case's set bound by its clauses, with one and with two payloads.
    [InlineData(Payload + "enum E {origin a}\n    One(V<i32>{a})\n    Two\n\n")]
    [InlineData(Payload + "enum E {origin a, origin b}\n    Both(V<i32>{a}, V<i32>{b})\n    Neither\n\n")]
    public void ATypeLevelClauseIsAccepted(string body)
    {
        var output = DiagnosticCorpus.Check(body + Main);
        Assert.True(output.Accepted, string.Join("\n", output.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 15.6.1, 15.6.4, 15.6.5, 15.3.6: a Type's own clause holds wherever the Type is formed. Its clause bounds the solve of a
    // construction (PLAN G966) and of a call whose result is the Type (PLAN G990's D2, DECISIONS R7-M318): b = (q and p), so the Type is
    // well formed and the read that ties it to fixed Origins fails, once (the chain p -> a -> b -> q needs p outlives q). Where the Origins
    // are fixed before the solve (an annotation that names m and n), the Type cannot be formed and the call has the record, beside the
    // annotation's own (DECISIONS Q13: each is judged by itself, SPEC 23.1.2). Forming the Type as the definition's own result is proven,
    // since a definition may assume its result Type well-formed (ATypesClauseThatALocalProvesIsAccepted; G962 C1).
    [Theory]
    [InlineData("func make(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    let t = S.init(p, q)\n    return t.y\n", "UnprovenOriginRelation_Kd@t.y")]
    [InlineData(Make + "func g(m: ref/i32, n: ref/i32) -> ref{n}/i32\n    let t = make(m, n)\n    return t.y\n", "UnprovenOriginRelation_Kd@t.y")]
    [InlineData(Make + "func g(m: ref/i32, n: ref/i32) -> i32\n    let t: S{a: origin wA, b: origin wB} = make(m, n)\n        origin wA == m\n        origin wB == n\n    return 0\n", "UnprovenOriginRelation_Kd@S{a: origin wA, b: origin wB}|UnprovenOriginRelation_Kd@make(m, n)")] // SPEC 15.6.4 step 3: the call "proves the substituted declared relations", an Origin relation (blind .94, 1225dz)
    public void ATypesClauseFailsAtTheFormationOrAtTheReadThatBreaksIt(string body, string records)
    {
        var source = Ordered + body + Main;
        Assert.Equal(records, string.Join("|", DiagnosticCorpus.Check(source).Diagnostics.Select(x => x.Code + "@" + Text(source, x.Span))));
    }

    // SPEC 15.3.3, 15.6.1: a local annotation proves its Type's own clauses substituted with the Origins it binds; each that does not
    // hold is a declared relation at the Type occurrence, relating the Type's clause, also for a Type nested in a Type argument and in
    // a method, whose receiver slots are shown through `self`. The local's Type is never a premise of the body. These were accepted
    // once a Type's own clause stopped being a fallback PrerequisiteUnavailable_Kd (tp1).
    [Theory]
    [InlineData("func f(p: ref/i32, q: ref/i32, r: ref/i32, s: S{a: p, b: q}) -> i32\n    origin p outlives r\n    let s2: S{a: origin wA, b: origin wB} = s@move\n        origin wA == r\n        origin wB == q\n    return s2.x@follow + s2.y@follow\n", "S{a: origin wA, b: origin wB}", "requires r outlives q, which is not proven")]
    [InlineData("func f(p: ref/i32, q: ref/i32, r: ref/i32, s: Option<S{a: p, b: q}>) -> i32\n    origin p outlives r\n    let s2: Option<S{a: origin wA, b: origin wB}> = s@move\n        origin wA == r\n        origin wB == q\n    return 0\n", "Option<S{a: origin wA, b: origin wB}>", "requires r outlives q, which is not proven")]
    [InlineData("struct T {origin c, origin d}\n    origin c outlives d\n    public let s: S{a: c, b: c}\n    public let e: ref{d}/i32\n    public func take(self: owner/Self) -> i32\n        let s2: S{a: origin wA, b: origin wB} = self.s@move\n            origin wA == self.d\n            origin wB == self.c\n        return 0\n\n", "S{a: origin wA, b: origin wB}", "requires self.d outlives self.c, which is not proven")]
    public void ATypesClauseIsADeclaredRelationWhereALocalNamesIt(string body, string at, string label)
    {
        var source = Ordered + body + Main;
        var error = AssertDeclared(source, nameof(DiagnosticCode.UnprovenOriginRelation_Kd), at, label, null, "origin a outlives b");
        Assert.Equal(source.IndexOf("let s2: " + at, StringComparison.Ordinal) + 8, error.Span!.Value.Start);
        Assert.Equal(source.IndexOf("origin a outlives b", StringComparison.Ordinal), error.Related![0].Span!.Value.Start);
    }

    // An `==` clause of the Type is judged at the occurrence; with its forward direction proven, A5's record is the failing direction's
    // `outlives` relation, relating the `==` clause (R6-check H5, DECISIONS R5-M185; H3b T47: it was `q == p`). Also where the equality
    // that the published clause and `w.b == b` make fixes w.a to b's region, `var` or `let` (SPEC 15.6.5, the owner's O-1042 (A)): the
    // local's own relations alone do not conflict, so the published clause fails at its use, whatever value w.a takes (the Middle's rule
    // 12-21; pub/rr inf-var-i, inf-let-i: they were at the clause `origin w.a == p` and at the initializer `.None`). Where the written
    // relations alone conflict (`w.a == p`, `w.a == q`), the written clause records alone, relating itself, in either clause order (pub/rr
    // two-inf-i, two-inf-rev-i: 79a8fa30b put them at the use). Origins that the premises prove equal in every case are one (SPEC 15.2.2,
    // 15.6.1; PLAN G2857: by two clauses, as a `let` region's value, as a meet's operand): the written relations hold and the published clause
    // fails once at its use (they were a record at each clause); equal in one case only (the last row), they are two.
    [Theory]
    [InlineData("func f(p: ref/i32, q: ref/i32, s: S{a: p, b: p}) -> i32\n    origin p outlives q\n    let s2: S{a: origin wA, b: origin wB} = s@move\n        origin wA == p\n        origin wB == q\n    return 0\n", "S{a: origin wA, b: origin wB}", "origin a == b")]
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    var b = q\n    let s2: Option<S{a: origin wA, b: origin wB}> = .None\n        origin wA == p\n        origin wB == b\n    return 0\n", "Option<S{a: origin wA, b: origin wB}>", "origin a == b")]
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    let b = q\n    let s2: Option<S{a: origin wA, b: origin wB}> = .None\n        origin wB == b\n        origin wA == p\n    return 0\n", "Option<S{a: origin wA, b: origin wB}>", "origin a == b")]
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    var b = q\n    let s2: Option<S{a: origin wA, b: origin wB}> = .None\n        origin wA == p\n        origin wA == q\n        origin wB == b\n    return 0\n", "origin wA == p", "origin wA == p")]
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    var b = q\n    let s2: Option<S{a: origin wA, b: origin wB}> = .None\n        origin wB == b\n        origin wA == q\n        origin wA == p\n    return 0\n", "origin wA == p", "origin wA == p")]
    [InlineData("func f(p: ref/i32, q: ref/i32, t: ref/i32) -> i32\n    origin p outlives q\n    origin p outlives t\n    origin t outlives p\n    var b = q\n    let s2: Option<S{a: origin wA, b: origin wB}> = .None\n        origin wA == p\n        origin wA == t\n        origin wB == b\n    return 0\n", "Option<S{a: origin wA, b: origin wB}>", "origin a == b")]
    [InlineData("func f(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives q\n    var b = q\n    let t = p\n    let s2: Option<S{a: origin wA, b: origin wB}> = .None\n        origin wA == p\n        origin wA == t\n        origin wB == b\n    return 0\n", "Option<S{a: origin wA, b: origin wB}>", "origin a == b")]
    [InlineData("func f(p: ref/i32, q: ref/i32, t: ref/i32) -> i32\n    origin p outlives q\n    origin t outlives p\n    var b = q\n    let s2: Option<S{a: origin wA, b: origin wB}> = .None\n        origin wB == b\n        origin (p and t) == wA\n        origin wA == p\n    return 0\n", "Option<S{a: origin wA, b: origin wB}>", "origin a == b")]
    [InlineData("func f<s/T>(p: ref/i32, q: ref/i32, m: Option<s{p}/ref{q}/i32>) -> i32\n    s is owner or ref\n    origin p outlives q\n    var b = q\n    let s2: Option<S{a: origin wA, b: origin wB}> = .None\n        origin wA == p\n        origin wA == q\n        origin wB == b\n    return 0\n", "origin wA == p", "origin wA == p")]
    public void ATypesEqualityClauseIsJudgedAtTheOccurrence(string body, string at, string related)
    {
        var source = Ordered.Replace("origin a outlives b", "origin a == b", StringComparison.Ordinal) + body + Main;
        var error = AssertDeclared(source, nameof(DiagnosticCode.UnprovenOriginRelation_Kd), at, "requires q outlives p, which is not proven", null, related);
        Assert.Equal(source.IndexOf(at, StringComparison.Ordinal), error.Span!.Value.Start);
    }

    // tcsf: SPEC 15.3.6 with 15.3.3 and 15.6.1 (R7-O2 A4-L, the Middle's Q-A): the local's Type's own clause is a bound of its omitted
    // slot, so U's `origin s outlives t` bounds x.t by x.s == b and x.t's candidate satisfies it; only the invariant slot's fit `a == b`
    // fails, located at the initializer `h0@move` (H11b D5, R7-O1 H; its text is ASlotFitIsARelationAtItsDeclaration's `==` row). It
    // was two records, the clause's also at the Type `U{x}`.
    // inv_two: I, SPEC 15.3.6's invariant row (R7-M113): x.s's two clause upper bounds are met with the fit's, so its candidate
    // `a and b and c` satisfies both clauses and only the fit fails, one record per failing part of the meet (SPEC 23.1.2, R7-M66), at
    // `h0@move` (they were the clauses' declared relations).
    [Theory]
    [InlineData(Exclusive + "func f(a: ref/i32, b: ref/i32, slot: uniq/ref{a}/i32) -> i32\n    let h0 = U.init(slot)\n    let h: U{s: origin xS, t: origin xT} = h0@move\n        origin xS == b\n    return 0\n", "requires a == b, which is not proven")]
    [InlineData(Exclusive + "func f(a: ref/i32, b: ref/i32, c: ref/i32, slot: uniq/ref{a}/i32) -> i32\n    let h0 = U.init(slot)\n    let h: U{s: origin xS, t: origin xT} = h0@move\n        origin b outlives xS\n        origin c outlives xS\n    return 0\n", "requires b outlives a, which is not proven", "requires c outlives a, which is not proven")]
    public void ATypeClauseBoundsAnOmittedSlotSoOnlyTheFitFails(string body, params string[] labels)
    {
        var source = body + Main;
        Assert.Equal(
            labels.Select(static x => (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h0@move", x, "fit")),
            DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span), x.Label!, x.Reason![3].Value)));
    }

    // The premise in the enclosing function or in the method, other Origins for the Type, Origins inferred from
    // an initializer whose Type proves the clause, and the meet of a parameter with its Borrow, kept as the local's Origin. The last
    // row forms the Type as the definition's own result, whose well-formedness the definition may assume (SPEC 15.6.1): it was
    // UnprovenConstraint_Kd at S.init(p, q) until G962 C1 made the result Type's own clauses premises of the definition (a change of
    // the row's subject, kept by ATypesClauseFailsAtTheFormationOrAtTheReadThatBreaksIt's programs).
    [Theory]
    [InlineData("func f(p: ref/i32, q: ref/i32, r: ref/i32, s: S{a: p, b: q}) -> i32\n    origin p outlives r\n    origin r outlives q\n    let s2: S{a: origin wA, b: origin wB} = s@move\n        origin wA == r\n        origin wB == q\n    return s2.x@follow + s2.y@follow\n")]
    [InlineData("func f(p: ref/i32, q: ref/i32, r: ref/i32, s: S{a: p, b: q}) -> i32\n    origin p outlives r\n    let s2: S{a: origin wA, b: origin wB} = s@move\n        origin wA == p\n        origin wB == q\n    return s2.x@follow + s2.y@follow\n")]
    [InlineData("func f(p: ref/i32, q: ref/i32, s: S{a: p, b: q}) -> i32\n    let s2: S = s@move\n    let s3: S{a: origin wA, b: origin wB} = s2@move\n        origin wA == p\n        origin wB == q\n    return s3.x@follow + s3.y@follow\n")]
    [InlineData("struct T {origin c, origin d}\n    origin c outlives d\n    public let s: S{a: c, b: c}\n    public let e: ref{d}/i32\n    public func take(self: owner/Self) -> i32\n        origin self.d outlives self.c\n        let s2: S{a: origin wA, b: origin wB} = self.s@move\n            origin wA == self.d\n            origin wB == self.c\n        return 0\n\n")]
    [InlineData(Holder + "func f(a: uniq/i32) -> i32\n    let h0 = H.init(a@ref)\n    let h: H{origin x} = h0@move\n    return h.item@follow\n")]
    [InlineData(Make)]
    [InlineData("struct E {origin c, origin d}\n    origin c == d\n    public let x: ref{c}/i32\n    public let y: ref{d}/i32\n\nfunc f(p: ref/i32, t: ref/i32) -> i32\n    origin p outlives t\n    origin t outlives p\n    var b = t\n    let s2: Option<E{c: origin wC, d: origin wD}> = .None\n        origin wC == p\n        origin wC == t\n        origin wD == b\n    return 0\n")] // PLAN G2857: the clauses that move to the use hold there.
    public void ATypesClauseThatALocalProvesIsAccepted(string body)
    {
        var output = DiagnosticCorpus.Check(Ordered + body + Main);
        Assert.True(output.Accepted, string.Join("\n", output.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // Those forms run: the premise and the inferred Origins each read 1 and 2, and the meet reads 4.
    [Fact]
    public void ATypesClauseThatALocalProvesExecutes()
        => ScalarEmissionTest.EmitFixture("LocalOriginClauseTypePremise", TypePremises, "ok\n");

    // SPEC 23.1: a meet's body-local operand is shown by the Borrow that supplies it, found through the local the value reads or
    // moves; it was the text of the whole function that binds the borrowed parameter's Place. At an `outlives` position every failing
    // operand of a meet at the longer end is its own record (DIAGNOSTICS; A5's MeetNode): the Refuted Borrow and the Unknown `a`, each at
    // `at` (SPEC 15.3.6, 15.6.1, 15.6.5), for a fit and for a local clause through the slot's region alike (R7-O1 H: the clause is A5's
    // row, recorded at the initializer that supplies `x.s`, D5; b1's whole-meet record was Binding's, its code kept by the Borrow's;
    // the Middle's Phase 5 ruling). No other site has a record: the relation that fails passes no Loan (15.6.5; DECISIONS Q34). The owner's O-835 (A): the
    // local clause `x.s outlives static` fixes x.s to `static`, so the first row's record is the initializer's fit to it; an annotation's
    // fit relates no clause yet (class 4, PLAN row pending).
    [Theory]
    [InlineData("func f(a: uniq/i32) -> i32\n    let h0 = H.init(a@ref)\n    let h: H{origin x} = h0@move\n        origin x outlives static\n    return 0\n", "h0@move", "a@ref", "outlives|a|static|fit|H")]
    [InlineData("func f(a: uniq/i32) -> ref{static}/i32\n    let h0 = H.init(a@ref)\n    return h0.item\n", "h0.item", "a@ref", "outlives|a|static|fit|ref{static}/i32")]
    public void AMeetShowsTheBorrowOfItsBodyLocalOperand(string body, string at, string longer, string unknownReason)
    {
        var source = Holder + body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.All(errors, x => Assert.Equal(at, Text(source, x.Span)));
        var error = Assert.Single(errors, static x => x.Code == nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd));
        Assert.Equal((nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), DiagnosticCategory.Language), (error.Code, error.Category));
        var shown = longer.StartsWith('(') ? longer : "the borrow " + longer;
        Assert.Equal((at, $"requires {shown} outlives static, which is false"), (Text(source, error.Span), error.Label));
        Assert.Equal(source.IndexOf(at, source.IndexOf("let h0", StringComparison.Ordinal) + 6, StringComparison.Ordinal), error.Span!.Value.Start);
        Assert.Equal((longer, "static"), (error.Reason![1].Value, error.Reason[2].Value));
        if (longer.StartsWith('('))
        {
            Assert.Single(errors);
            return;
        }

        var unknown = Assert.Single(errors, static x => x.Code != nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd));
        Assert.Equal(
            (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), error.Span, "requires a outlives static, which is not proven"),
            (unknown.Code, unknown.Span, unknown.Label));
        Assert.Equal(unknownReason, string.Join("|", unknown.Reason!.Select(static x => x.Value)));
    }

    // The accepted forms run: each returns the value behind `a`.
    [Fact]
    public void LocalSlotClausesExecute()
        => ScalarEmissionTest.EmitFixture("LocalOriginClause", Executed, "ok\n");

    // A covariant Type argument's slot, a Case's two payload sets and a Field clause under its Type's premise run.
    [Fact]
    public void NestedAndTypeLevelClausesExecute()
        => ScalarEmissionTest.EmitFixture("LocalOriginClauseNested", Nested, "ok\n");

    // Origin regions and outlives relations never keep a Loan live (SPEC 15.6): h carries only v's Loan, so `w = 5` is valid.
    [Fact]
    public void AnUpperBoundClauseKeepsItsLoan()
    {
        var source = Holder + "func f() -> i32\n    let v = 1\n    var w = 2\n    let r = w@ref\n    let h: H{origin x} = H.init(v@ref)\n        origin r outlives x\n    w = 5\n    return h.item@follow\n" + Main;
        var c = MinimalEmissionTest.Analyze(source, "Program.kimi");
        MirTargetSide.Check(c);
    }

    [Theory]
    [InlineData("Equality", "let h0 = H.init(v@ref)\n    let h: H{origin x} = h0@move\n        origin x == r")]
    [InlineData("Bound", "let h: H{origin x} = H.init(v@ref)\n        origin x outlives r\n    w = 5")]
    public void FiniteLocalClausesKeepOnlyTheValuesActuallyStored(string name, string declaration)
    {
        var source = Holder + "func f() -> i32\n    let v = 1\n    var w = 2\n    let r = w@ref\n    " + declaration + "\n    return h.item@follow\nrequire f() == 1 else => $abort(\"finite clause\")";
        ScalarEmissionTest.EmitFixture("FiniteLocalClause" + name, source, string.Empty);
    }

    [Theory]
    [InlineData("Longer", "origin b outlives a", "origin x outlives b")]
    [InlineData("AlreadyLongest", "origin a outlives b", "origin x outlives b")]
    [InlineData("Third", "origin c outlives a\n    origin c outlives b", "origin x outlives b\n        origin x outlives c")]
    [InlineData("Reordered", "origin c outlives a\n    origin c outlives b", "origin x outlives c\n        origin x outlives b")]
    public void AContravariantLocalSelectsAProvenPrincipalBound(string name, string premises, string clauses)
    {
        var argument = name == "Longer" ? "b" : name == "AlreadyLongest" ? "a" : "c";
        var source = Callback + "func f(a: ref/i32, b: ref/i32, c: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n    " + premises +
            "\n    let h0 = C.init(g@move)\n    let h: C{origin x} = h0@move\n        " + clauses + "\n    return h.call(" + argument + ")\n" +
            "func read(value: ref/i32) -> i32 => value@follow\nlet n = 1\nrequire f(n@ref, n@ref, n@ref, read) == 1 else => $abort(\"principal\")";
        ScalarEmissionTest.EmitFixture("ContravariantLocal" + name, source, string.Empty);
    }

    [Theory]
    // Incomparable lower bounds have no principal solution: the slot has no candidate, so it is a local region of the body (SPEC 15.3.6),
    // whose bounds hold, since no value flows into it (DECISIONS R4-M112).
    [InlineData(Callback + "func f(a: ref/i32, b: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n    let h0 = C.init(g@move)\n    let h: C{origin x} = h0@move\n        origin x outlives b\n    return 0\n")]
    public void IncomparableContravariantBoundsMakeALocalRegion(string body)
        => Assert.Empty(DiagnosticCorpus.Check(body + Main).Diagnostics);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Purpose", "Allocation")]
    public void ContravariantBoundPrincipalAndRegionReuseStorage(bool proven)
    {
        var source = Callback + "func f(a: ref/i32, b: ref/i32, g: (ref{a}/i32) -> i32) -> i32\n" +
            (proven ? "    origin b outlives a\n" : string.Empty) +
            "    let h0 = C.init(g@move)\n    let h: C{origin x} = h0@move\n        origin x outlives b\n    return 0\n" + Main;
        var c = CompilationTestHelper.Parse(source);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
    }

    // Without an initializer the slot is left to inference, which the clause bounds (SPEC 15.3.6, 15.4.4): not built (PLAN G2976), one located limit. The
    // clause's relation rests on it and adds no record of its own.
    [Theory]
    [InlineData("func f(x: ref/i32)\n    var pending: V<i32>{origin p}\n        origin p outlives x\n")]
    [InlineData("func f(x: V<i32>, y: V<i32>)\n    var pending: V<i32>{origin p}\n        origin x.source outlives p\n")]
    public void AnUndeterminedSlotIsOneRecord(string body)
    {
        var source = "struct V<T> {origin source}\n    public let value: ref{source}/T\n\n" + body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.Unsupported_Kd), "p"), (error.Code, Text(source, error.Span)));
    }

    // p31: a call initializer whose result slot the clause binds is still rejected; its relation is never dropped.
    [Fact]
    public void ACallInitializerBoundByAClauseIsNotAccepted()
    {
        var output = DiagnosticCorpus.Check(Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h: H{origin x} = H.init(a)\n        origin x == b\n    return 0\n" + Main);
        Assert.False(output.Accepted);
        Assert.NotEmpty(output.Diagnostics);
    }

    // SPEC 23.3: the console, the language server and JSON carry the declared source and the clause's related location.
    [Fact]
    public void EveryOutputCarriesTheDeclaredClause()
    {
        var source = Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x outlives b\n    return 0\n" + Main;
        var output = DiagnosticCorpus.Check(source);
        var record = Assert.Single(output.Diagnostics);
        var result = new DiagnosticResult(output.Diagnostics, output.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("UnprovenOriginRelation_Kd", console.Text, StringComparison.Ordinal);
        Assert.Contains("requires a outlives b, which is not proven", console.Text, StringComparison.Ordinal);
        Assert.Contains(" = relation: ", console.Text, StringComparison.Ordinal);

        var identity = SourceIdentity.FromPath(output.Sources[record.Source].Path);
        var plain = Assert.Single(WorkspaceCheck.Place(output, [identity], identity, false)[identity]);
        Assert.Equal((record.Code, record.Display!.Range), (plain.Code, plain.Range));
        var related = Assert.Single(WorkspaceCheck.Place(output, [identity], identity, true)[identity]);
        Assert.Equal(record.Related![0].Range, Assert.Single(related.RelatedInformation!).Location.Range);

        var json = JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("{\"name\":\"source\",\"kind\":\"Text\",\"value\":\"declared\",\"elided\":false}", json, StringComparison.Ordinal);
        Assert.Contains("\"related\":[{\"role\":\"relation\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"name\":\"destination\"", json, StringComparison.Ordinal);
        Assert.Equal(result, JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.DiagnosticResult));
    }

    // SPEC 15.4.4, 15.3.6: a local's omitted Origin is bounded by the values fitted to it; an `if` join is fitted as its meet, so the
    // order of its branches changes no relation.
    [Theory]
    [InlineData("a", "b", "a and b", null)]
    [InlineData("b", "a", "a and b", null)]
    [InlineData("a", "b", "a", "UnprovenOriginRelation_Kd")]
    [InlineData("b", "a", "a", "UnprovenOriginRelation_Kd")]
    public void AJoinBoundsAnOmittedOriginWithItsMeet(string first, string second, string origin, string? code)
    {
        var source = "func f(c: bool, a: ref/i32, b: ref/i32) -> ref{" + origin + "}/i32\n    let k: ref/i32 = if c => " + first + " else => " + second + "\n    return k\n" + Main;
        Assert.Equal(code is null ? [] : [code], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
    }

    // A fixed aggregate expectation still infers its omitted inner Origins when a source carries a mutable local's region. The `let`
    // local's slot is its region (PLAN G492-a (ii)), whose value at a use in its own body is the solved meet (RegionValueAtUse).
    [Theory]
    [InlineData("a and b", null)]
    [InlineData("a", "UnprovenOriginRelation_Kd")]
    public void AnExpectedAggregateCollectsRegionalSourceBounds(string origin, string? code)
    {
        var source = "func f(c: bool, a: ref/i32, b: ref/i32) -> ref{" + origin +
            "}/i32\n    var p = a\n    let pair: (ref{p}/i32, ref/i32) = if c => (p, p) else => (p, b)\n    return pair.1\n" + Main;
        Assert.Equal(code is null ? [] : [code], DiagnosticCorpus.Check(source).Diagnostics.Select(static x => x.Code));
        if (code is null)
        {
            var c = MinimalEmissionTest.Analyze(source);
            var body = Assert.Single(c.BuildMir().Bodies.ToArray(), static x => x.Key.Decl?.Name == "f");
            var pair = Assert.Single(body.Locals.ToArray(), static x => x.Name == "pair");
            var region = pair.Type!.Components[1].Origin!;
            Assert.Equal(OriginKind.Inference, region.Kind);
            Assert.Equal(OriginKind.Intersection, c.Binding.RegionValueAtUse(region, region.Binder!, RegionCases.Every).Kind);
        }
    }

    // SPEC 10.1, 15.4.4: only the selected candidate's fits bound a local's omitted Origin, whatever the declaration order.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheSelectedCandidateBoundsAnOmittedOrigin(bool boolFirst)
    {
        const string Flag = "func pick(x: ref/i32, flag: bool) -> ref{x}/i32 => x\n";
        const string Number = "func pick(x: ref/i32, flag: i32) -> ref{x}/i32 => x\n";
        var source = (boolFirst ? Flag + Number : Number + Flag) + "func f(a: ref/i32) -> ref{a}/i32\n    let r: ref/i32 = pick(a, true)\n    return r\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);
    }

    // A warm rebind of locals whose clauses read inferred slots, with an upper-bound meet, allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmLocalClauseBindingAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin b outlives x\n    let k: H{origin y} = H.init(a)\n        origin y outlives a\n    return h.item@follow + k.item@follow\n" + Main);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Local clause binding failed.");
            }
        }));
    }

    // SPEC 15.3.6, 15.2.3: a condition that a local's Type publishes puts its slot above another local's region: the slot is `static` where that region's
    // value is, in every Semantics case (StaticEnd), so a nested signature reads it, a raw Place's Borrow that fills it is Owned, and nothing shorter fits it.
    [Theory]
    [InlineData("name", "struct V {origin s}\n    public let at: ref{s}/i32\n    public init(at: ref{s}/i32) => self.at = at\nstruct O {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f(z: ref{static}/i32, q: ref/i32) -> i32\n    let v: V{origin m} = V.init(z)\n    let o: Option<O{a: origin k, b: m}> = .None\n    func lift(w: ref{k}/i32) -> ref{static}/i32 => w\n    return 0\n", "")]
    [InlineData("nameOpen", "struct V {origin s}\n    public let at: ref{s}/i32\n    public init(at: ref{s}/i32) => self.at = at\nstruct O {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nfunc need<T>(t: T) -> ()\n    T is Owned\nfunc f(z: ref{static}/i32, q: ref/i32) -> i32\n    let v: V{origin m} = V.init(z)\n    let o: Option<O{a: origin k, b: m}> = .None\n    let r: ref{k}/i32 = q\n    return 0\n", "UnprovenOriginRelation_Kd: let r: ref{k}/i32 = q")]
    [InlineData("raw", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nstruct O {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nfunc f(p: raw/i32, t: ref{static}/i32, q: ref/i32) -> i32\n    unsafe\n        let c: D{origin m} = D.init(t)\n        let o: O{a: origin k, b: m} = O.init((*p)@ref, t)\n        need(o@move)\n    return 0\n", "")]
    [InlineData("rawOpen", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nstruct O {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nfunc f(p: raw/i32, t: ref{static}/i32, q: ref/i32) -> i32\n    unsafe\n        let c: D{origin m} = D.init(q)\n        let o: O{a: origin k, b: m} = O.init((*p)@ref, q)\n        need(o@move)\n    return 0\n", "UnprovenConstraint_Kd: need(o@move)")]
    [InlineData("perCase", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nstruct O {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nfunc f<s/T>(d: D{origin p}, w: s{origin a}/i32) -> i32\n    s is owner or ref\n    origin p outlives static\n    origin a outlives static\n    let b: (D{origin y}, Option<s{y}/i32>) = (d@move, .Some(w))\n    let g: Option<O{a: origin z, b: y}> = .None\n    let m: Option<ref{z}/i32> = .None\n    need(m@move)\n    return 0\n", "")]
    [InlineData("perCaseOpen", "struct D {origin s}\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\nfunc need<T>(t: T) -> ()\n    T is Owned\nstruct O {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\nfunc f<s/T>(d: D{origin p}, w: s{origin a}/i32) -> i32\n    s is owner or ref\n    origin p outlives static\n    let b: (D{origin y}, Option<s{y}/i32>) = (d@move, .Some(w))\n    let g: Option<O{a: origin z, b: y}> = .None\n    let m: Option<ref{z}/i32> = .None\n    need(m@move)\n    return 0\n", "UnprovenConstraint_Kd: need(m@move)")]
    public void APublishedConditionReadsTheValueOfAnotherLocalsRegion(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + Main, records);

    // A warm rebind of locals whose Types' own clauses become obligations, nested in a Type argument too, allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmTypeClauseBindingAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Ordered + "func f(p: ref/i32, q: ref/i32, r: ref/i32, s: S{a: p, b: q}, o: Option<S{a: p, b: q}>) -> i32\n    origin p outlives r\n    origin r outlives q\n    let s2: S{a: origin wA, b: origin wB} = s@move\n        origin wA == r\n        origin wB == q\n    let o2: Option<S{a: origin zA, b: origin zB}> = o@move\n        origin zA == r\n        origin zB == q\n    return s2.x@follow\n" + Main);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Type clause binding failed.");
            }
        }));
    }

    private static CheckDiagnostic AssertDeclared(string source, string code, string at, string label, string? borrow, string clause)
        => AssertDeclared(source, Assert.Single(DiagnosticCorpus.Check(source).Diagnostics), code, at, label, borrow, clause);

    private static CheckDiagnostic AssertDeclared(string source, CheckDiagnostic error, string code, string at, string label, string? borrow, string clause)
    {
        Assert.Equal(code, error.Code);
        Assert.Equal(code == nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) ? DiagnosticCategory.Language : DiagnosticCategory.Proof, error.Category);
        Assert.Equal((at, label), (Text(source, error.Span), error.Label));
        var reason = error.Reason!;
        // SPEC 23.1: a declared relation names no destination; it relates its clause instead.
        Assert.Equal(["relation", "longer", "shorter", "source"], reason.Select(static x => x.Name));
        Assert.Equal((label.Contains(" == ", StringComparison.Ordinal) ? "==" : "outlives", "declared"), (reason[0].Value, reason[3].Value));
        var related = error.Related!.Select(x => (x.Role, Text(source, x.Span))).ToArray();
        Assert.Equal(borrow is null ? [("relation", clause)] : [("origin", borrow), ("relation", clause)], related);
        return error;
    }

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
