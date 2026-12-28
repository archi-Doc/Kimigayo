// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 15.6.1, 15.6.5, 23.1: a fit that holds structurally but fails in an Origin part is an Origin relation, reported at the
// value that supplies the longer end. A body-local Borrow reaching a fixed Origin is Refuted (UnsatisfiedOriginRelation_Kd, Language)
// and an underivable relation between fixed Origins is Unknown (UnprovenOriginRelation_Kd, Proof); both ends are Origin displays and
// neither is ever a Type mismatch.
public partial class OriginRelationDiagnosticTest
{
    private const string Main = "public func main() => ()\n";

    private const string Holder = "struct Holder {origin a}\n    public let item: ref{a}/i32\n\n    public init(item: ref{a}/i32) => self.item = item\n\n";

    // Host {origin a, origin b} formed at input Origins a0 and b0 that nothing relates (a constant, for InlineData).
    private const string UseHostAB = "func use(pa: ref{origin a0}/i32, pb: ref{origin b0}/i32) -> i32\n    let h: Option<Host{a: a0, b: b0}> = .None\n    return 0\n";

    private const string Bad = "func bad(x: ref/i32) -> ref{x}/i32\n    let local: i32 = 1\n    let r = local@ref\n    return r\n";

    private const string Refuted = "Return or store an owned value, or a borrow of an input, instead of a borrow of storage that ends with the body";

    private const string Keep = "func keep(view: ref/Slice<i32>{origin s}) -> ref{view}/Slice<i32>{s} => view\n";

    private const string Make = "func make(values: Slice<i32>{origin s}) -> Slice<i32>{s} => values\n";

    private const string Cursor = "struct Cursor {origin source}\n    Self is Iterator\n    associate Iterator.Item is ref{source}/i32\n    let value: uniq{source}/i32\n";

    private const string Entries = "    var entries: Dictionary<i32, uniq{a}/i32> = [1: value@move]\n";

    private const string Captured = "func run() -> ()\n    var n: i32 = 1\n    let value = n@uniq\n";

    private const string Holder2 = "struct Holder2 {origin a}\n    public var link: uniq{a}/i32\n";

    // PLAN G1379's signatures: distinct inner Origins under one outer (S_pq), equal inner ones (S_pp), both distinct (S_ps); a Type
    // argument at a Function input only, so contravariant (SPEC 15.3.5).
    private const string G1379Pq = "func f(a: uniq{origin r}/ref{origin p}/i32, b: uniq{r}/ref{origin q}/i32) -> i32\n";

    private const string G1379Pp = "func f(a: uniq{origin r}/ref{origin p}/i32, b: uniq{origin s}/ref{p}/i32) -> i32\n";

    private const string G1379Ps = "func f(a: uniq{origin r}/ref{origin p}/i32, b: uniq{origin s}/ref{origin q}/i32) -> i32\n";

    private const string G1379Sink = "struct Sink<T>\n    let f: (T) -> i32\n\n";

    // An element `v` that fits `ref{r}/i32` only if q outlives r, which nothing proves; and an argument position of an array literal
    // nested in an array literal.
    private const string G1379Weak = "func k(q: ref/i32, r: ref/i32, v: ref{q}/i32)";

    // An invariant element position at a call's parameter (the enclosing function's Origin p), and a nested literal at a call's parameter.
    private const string G1379InvInner = "    func inner(x: Array<uniq{p}/ref{p}/i32>) -> i32 => 0\n";

    private const string G1379NestedInner = "    func inner(p: Array<Array<Option<ref{r}/ref{q}/i32>>>, x: ref{q}/i32) -> ref{r}/i32 => x\n";

    private const string Discarding = Holder2 + "func f(h: uniq{origin s}/Holder2{origin a}, c: bool) -> ()\n";

    private const string Box = "struct Box<T>\n    public var item: T\n";

    private const string Id = "func id<V>(x: V) -> V => x@move\n";

    private const string Optional = "struct H {origin a}\n    public var o: uniq{a}/Option<string>\n";

    private const string Lens = "struct Lens<T> {origin source}\n    internal let at: ref{source}/T\n";

    private const string Constant = "func constant() -> ref{origin s}/i32 => $abort(\"never\")\n";

    private const string Apply = "func apply(f: () -> i32) -> i32 => f()\n";

    private const string View = "struct P\n    public var x: i32 = 0\n    public init() => ()\nstruct H2 {origin a}\n    public var o: objuniq{a}/P\n";

    // BU's 2c-9 review, B1: a body keeping, past a block, what a call through a Function Type annotation that writes every input returns.
    private const string KeepHead = "func bad() -> i32\n    let long = 1\n    let lr = long@ref\n    let lr2 = long@ref\n    var keep = lr\n";

    private const string WrittenInputs = "(ref{lr}/ref{sq}/i32, ref{sq}/i32) -> ref{lr}/i32";

    private const string WrittenClosure = "func [] (p: ref{lr}/ref{sq}/i32, s: ref{sq}/i32) -> ref{lr}/i32 => s";

    private const string WrittenParameter = "func k(q: ref/i32, r: ref/i32, t: ref{origin b}/ref{origin a}/i32, " +
        "f: (ref{r}/ref{q}/i32) -> ref{r}/i32) -> ref{r}/i32\n    origin a outlives q\n    origin b outlives r\n";

    // The same parameter with WrittenClosure's two inputs, passed the Closure by a body that keeps k's result past the block of `short`.
    private const string WrittenParameterCalled = "func k(q: ref/i32, r: ref/i32, t: ref{origin b}/ref{origin a}/i32, " +
        "f: (ref{r}/ref{q}/i32, ref{q}/i32) -> ref{r}/i32) -> ref{r}/i32\n" +
        "    origin a outlives q\n    origin b outlives r\n    return f(t, q)\n" + KeepHead +
        "    if true\n        let short = 2\n        let sq = short@ref\n" +
        "        let f = " + WrittenClosure + "\n        keep = k(sq, lr, lr2@ref, f)\n    return keep@follow\n";

    [Theory]
    [InlineData("func pick(a: ref/i32, b: ref/i32) -> ref{a}/i32\n    return b\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "b", "requires b outlives a, which is not proven", null)]
    // A join's fit is recorded at the source that supplies its longer end (R7-O1 H, D5's Site for a join).
    [InlineData("func f(x: ref/i32, y: ref/i32, c: bool) -> ref{x}/i32\n    return if c => x else => y\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "y", "requires y outlives x, which is not proven", null)]
    [InlineData(Holder + "func pick(p: ref/Holder, q: ref/i32) -> ref{p}/ref{q}/i32\n    return p.item@ref\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "p.item@ref", "requires p.a outlives q, which is not proven", null)]
    [InlineData("func toStatic(x: ref/i32) -> ref{static}/i32\n    return x\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "x", "requires x outlives static, which is not proven", null)]
    // A local annotation's fit is A5's record at its declaration (R6-check H5, DECISIONS R5-M185; H3b T45: formerly at `b`).
    // A local annotation's fit at its initializer (H11b D5, R7-O1 H).
    [InlineData("func f(a: ref/i32, b: ref/i32) -> i32\n    let r: ref{a}/i32 = b\n    return r@follow\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "b", "requires b outlives a, which is not proven", null)]
    [InlineData("func pick<length N, T>(values: ref{origin source}/[N of T]) -> ref{origin sorce}/T\n    return values[0]@ref/T\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "values[0]@ref/T", "requires source outlives sorce, which is not proven", null)]
    // SPEC 15.3.6, 15.6.5 (PLAN G1975): a bound that is a meet with an inferred region asks for the region's candidate, at the argument.
    [InlineData(MirOriginsTest.Slot + "func f(p: ref/i32, q: ref/i32, a: ref/i32) -> ref{q}/i32\n    origin p outlives q\n    var c: D{origin x} = D.init(v: p)\n" + MirOriginsTest.Carried + "    return d(a)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "a", "requires a outlives (p and q), which is not proven", null)]
    // SPEC 15.6.3, 22.2.3: an Iterator's item Reborrowed through `self` from an exclusive Field is contained in the receiver's Origin;
    // no effect bound exempts it (the adopted proposal Abstract Calls Reach by Paths removed `preserves results`' exemption, PLAN G193).
    [InlineData(Cursor + "    public func next(self: uniq/Self) -> Option<ref{source}/i32> => .Some(self.value)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "self.value", "requires self outlives self.source, which is not proven", null)]
    // SPEC 15.2.1, 15.3.4, 15.6.5: an anonymous function's omitted parameter slot is a body inference variable of its evaluating body,
    // fixed in the Closure body, and is shown by its projection as a named function's input slot is.
    [InlineData(Lens + "func g() -> i32\n    let f = func (l: ref/Lens<i32>, p: ref{l.source}/i32) -> ref{static}/i32 => p\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "p", "requires l.source outlives static, which is not proven", null)]
    [InlineData(Lens + "func g() -> i32\n    let f = func (l: Lens<i32>, p: ref{l.source}/i32) -> ref{static}/i32 => p\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "p", "requires l.source outlives static, which is not proven", null)]
    public void AnOriginOnlyFailureIsOneRelationRecord(string body, string code, string text, string label, string? origin)
    {
        var source = body + Main;
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal(code, error.Code);
        AssertFitReason(error);
        Assert.Equal(text, Text(source, error.Span));
        Assert.Equal(label, error.Label);
        var reason = error.Reason!;
        if (origin is null)
        {
            Assert.Equal("expression", reason[1].Origin);
            Assert.Null(error.Related);
        }
        else
        {
            Assert.Equal(("borrow", origin), (reason[1].Origin, reason[1].Value));
            var related = Assert.Single(error.Related!);
            Assert.Equal(("origin", origin), (related.Role, Text(source, related.Span)));
        }
    }

    // The failures above, which A5 judges (R6-check H5: the MIR decides, DECISIONS R5-M185): A5's one record is at the value its row is
    // formed at (R7-O1 H; a local annotation's fit at its initializer, H11b D5), with the same Reason, relates the borrow that created the
    // Loan with the role `borrow` where it finds one and names the borrow that supplied its end (R4-M133, F-H1-3); A5's twin at the
    // statement went with Binding's record at the value (H0b §5.4, R4-M108, T50). Each record: its primary, label, longer end and related
    // roles.
    [Theory]
    [InlineData(Bad, "r: requires the borrow local@ref outlives x, which is false; borrow local@ref; borrow local@ref, origin local@ref")]
    [InlineData("func store(anchor: ref/i32, target: uniq/ref{anchor}/i32)\n    let local: i32 = 5\n    target@follow = local@ref\n", "local@ref: requires the borrow local@ref outlives anchor, which is false; borrow local@ref; borrow local@ref, origin local@ref")]
    [InlineData("func g(a: ref/i32) -> i32\n    let local = 4\n    let r: ref{a}/i32 = local@ref\n    return r@follow\n", "local@ref: requires the borrow local@ref outlives a, which is false; borrow local@ref; borrow local@ref, origin local@ref")]
    [InlineData("func g(b: ref/i32) -> ref{b}/ref{b}/i32\n    let c = b\n    return c@ref\n", "c@ref: requires the borrow c@ref outlives b, which is false; borrow c@ref; borrow c@ref, origin c@ref")]
    [InlineData("func g(b: ref/i32) -> ref{b}/ref{b}/i32\n    return b@ref\n", "b@ref: requires the borrow b@ref outlives b, which is false; borrow b@ref; borrow b@ref, origin b@ref")]
    // SPEC 13.5.6, 4.8.1: a Borrow of a Slice handle borrows the handle's own storage, never the elements' source.
    [InlineData("func leak(values: Slice<i32>{origin s}) -> ref{s}/Slice<i32>{s}\n    return values@ref\n", "values@ref: requires the borrow values@ref outlives s, which is false; borrow values@ref; borrow values@ref, origin values@ref")]
    [InlineData("func leak(values: Slice<i32>{origin s}) -> ref{s}/Slice<i32>{s}\n    let local = values\n    return local@ref\n", "local@ref: requires the borrow local@ref outlives s, which is false; borrow local@ref; borrow local@ref, origin local@ref")]
    [InlineData("func leak(values: Slice<i32>{origin s}) -> uniq{s}/Slice<i32>{s}\n    var local = values\n    return local@uniq\n", "local@uniq: requires the borrow local@uniq outlives s, which is false; borrow local@uniq; borrow local@uniq, origin local@uniq")]
    [InlineData(Keep + "func leak(values: Slice<i32>{origin s}) -> ref{s}/Slice<i32>{s}\n    return keep(values)\n", "keep(values): requires the borrow values outlives s, which is false; borrow values; borrow values, origin values")]
    [InlineData(Make + "func leak(values: Slice<i32>{origin s}) -> ref{s}/Slice<i32>{s}\n    return make(values)@ref\n", "make(values)@ref: requires the borrow make(values)@ref outlives s, which is false; borrow make(values)@ref; borrow make(values)@ref, origin make(values)@ref")]
    public void AnOriginOnlyFailureIsOneA5RecordAtTheValue(string body, string records)
    {
        var source = body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.All(errors, static x => Assert.Equal(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), x.Code));
        Assert.All(errors, AssertFitReason);
        Assert.Equal(records, string.Join(" | ", errors.Select(x => Relation(source, x))));
    }

    // SPEC 15.2.1, 23.1: an omitted slot that no parameter projection names, here a Tuple element's of an anonymous function's input, is
    // shown and related at its Type occurrence.
    [Fact]
    public void AnUnnamedOmittedSlotIsShownAtItsTypeOccurrence()
    {
        var source = Lens + "func g() -> i32\n    let f = func (t: ref/(Lens<i32>, i32)) -> ref{static}/i32 => t.0.at\n    return 0\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "t.0.at"), (error.Code, Text(source, error.Span)));
        Assert.Equal("requires the omitted Origin of Lens<i32> outlives static, which is not proven", error.Label);
        Assert.Equal(("omitted", "Lens<i32>"), (error.Reason![1].Origin, error.Reason[1].Value));
        var related = Assert.Single(error.Related!);
        Assert.Equal(("origin", "Lens<i32>"), (related.Role, Text(source, related.Span)));
    }

    // SPEC 23.1 (PLAN G239): an Open stand-in is an unnamed Origin that occurs at its node, so it is shown as omitted by that node's text,
    // never by its kind (Inference): a `let` v's region, which constant()'s leaves with no candidate (PLAN G1974), the value call outer(p)'s result region, and the per-call stand-ins of
    // the function reference bounded and of an anonymous function argument. A result expectation or an argument written `{static}`
    // gives constant()'s `s` the contravariant candidate static (SPEC 15.3.6), so those calls are valid. A captured `let` whose region has
    // no candidate is shown as its source, a `var` by its name. Each omitted end is related at the one node that shows it (DIAGNOSTICS,
    // Origin relations); an Owned record also relates the capture that supplies the value, alone where the end is at the primary (outer(p)).
    // Each record: its code, primary, Origin values, the text that names them (its label, else its Note) and its related locations.
    [Theory]
    [InlineData(Apply + Constant + "func use()\n    let v = constant()\n    let k = func [v] () -> i32 => v@follow\n    let r = apply(k)\n" + Main, "UnprovenConstraint_Kd k: omitted constant(); Common Function conversion requires an Owned environment (SPEC 7.7.4, 15.2.3); the capture v depends on the omitted Origin of constant(), which is not static / origin 4:13 constant(), origin 5:19 v")] // SPEC 15.3.6: v's region has no candidate and is read as what constant() gives (blind .94, 1225ef)
    [InlineData(Apply + "func use(p: raw/i32)\n    let outer = func (q: raw/i32)\n        unsafe\n            let r = (*q)@ref\n            return func [r] () -> i32 => r@follow\n    let r = apply(outer(p))\n" + Main, "UnprovenConstraint_Kd outer(p): omitted outer(p); Common Function conversion requires an Owned environment (SPEC 7.7.4, 15.2.3); the capture r depends on the omitted Origin of outer(p), which is not static / origin 6:26 r")]
    [InlineData("func bounded(n: ref/i32) -> ref{origin s}/i32\n    origin n outlives s\n    return n\nfunc makeOf<T>(f: (ref/i32) -> T) -> T => $abort(\"never\")\npublic func main() -> ()\n    let r = makeOf(bounded)\n    Console.writeLine(\"\\(r@follow)\")\n", "UnprovenOriginContract_Kd bounded: omitted ref/i32, omitted bounded; the result requires the omitted Origin of ref/i32 outlives the omitted Origin of bounded, which is not proven / origin 4:20 ref/i32, origin 6:20 bounded")]
    [InlineData("func bounded(n: ref/i32) -> ref{origin s}/i32\n    origin n outlives s\n    return n\nfunc makeOf2<T>(f: (ref/i32) -> T, k: i32) -> T => $abort(\"never\")\npublic func main() -> ()\n    let r = makeOf2(bounded, 1)\n    Console.writeLine(\"\\(r@follow)\")\n", "UnprovenOriginContract_Kd bounded: omitted ref/i32, omitted bounded; the result requires the omitted Origin of ref/i32 outlives the omitted Origin of bounded, which is not proven / origin 4:21 ref/i32, origin 6:21 bounded")]
    [InlineData("func bounded(n: ref/i32) -> ref{origin s}/i32\n    origin n outlives s\n    return n\nfunc makeOf2<T>(k: i32, f: (ref/i32) -> T) -> T => $abort(\"never\")\npublic func main() -> ()\n    let r = makeOf2(1, bounded)\n    Console.writeLine(\"\\(r@follow)\")\n", "UnprovenOriginContract_Kd bounded: omitted ref/i32, omitted bounded; the result requires the omitted Origin of ref/i32 outlives the omitted Origin of bounded, which is not proven / origin 4:29 ref/i32, origin 6:24 bounded")]
    [InlineData("func bounded(n: ref/i32) -> ref{origin s}/i32\n    origin n outlives s\n    return n\nfunc makeOf<T>(f: (ref/i32) -> T) -> T => $abort(\"never\")\npublic func main() -> ()\n    let f = bounded\n    let r = makeOf(f)\n    Console.writeLine(\"\\(r@follow)\")\n", "UnprovenOriginContract_Kd f: omitted ref/i32, omitted f; the result requires the omitted Origin of ref/i32 outlives the omitted Origin of f, which is not proven / origin 4:20 ref/i32, origin 7:20 f")]
    [InlineData("func make<T>(action: (ref/i32) -> T) -> i32 => 7\nfunc run()\n    let m = make(func (k: ref/i32) -> ref/i32 => k)\n" + Main, "UnprovenOriginContract_Kd func (k: ref/i32) -> ref/i32 => k: omitted ref/i32, omitted func (k: ref/i32) -> ref/i32 => k; the result requires the omitted Origin of ref/i32 outlives the omitted Origin of func (k: ref/i32) -> ref/i32 => k, which is not proven / origin 1:23 ref/i32, origin 3:18 func (k: ref/i32) -> ref/i32 => k")]
    [InlineData(Constant + "func keep(x: ref{static}/i32) -> i32 => 0\nfunc f() -> i32\n    return keep(constant())\n" + Main, "")]
    [InlineData(Constant + "func f() -> i32\n    let g = func () -> ref{static}/i32 => constant()\n    return 0\n" + Main, "")]
    [InlineData(Constant + "func use()\n    let k = constant()\n    let g = func () -> ref{static}/i32 => k\n" + Main, "UnprovenOriginRelation_Kd k: omitted constant(), expression static; requires the omitted Origin of constant() outlives static, which is not proven / origin 3:13 constant()")]
    [InlineData("func make() -> (Option<ref{origin s}/i32>, i32) => $abort(\"never\")\nfunc use()\n    let w: i32 = 1\n    var h = Option<ref/i32>.None\n    match h@move\n        .Some(let m)\n            let g = func [m] () -> ref{static}/i32 => m\n        _ => ()\n" + Main, "UnprovenOriginRelation_Kd m: omitted h, expression static; requires the omitted Origin of h outlives static, which is not proven / origin 4:9 h")]
    public void AnOpenStandInIsShownByItsNode(string source, string records)
    {
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(records, string.Join(" | ", errors.Select(x => $"{x.Code} {Text(source, x.Span)}: " +
            string.Join(", ", x.Reason!.Where(static r => r.Origin is not null).Select(static r => $"{r.Origin} {r.Value}")) + $"; {x.Label ?? x.Note} / " +
            string.Join(", ", (x.Related ?? []).Select(y => $"{y.Role} {Position(y.Span!.Value.Start)} {Text(source, y.Span)}")))));

        string Position(int offset) => $"{source.AsSpan(0, offset).Count('\n') + 1}:{offset - source.AsSpan(0, offset).LastIndexOf('\n')}";
    }

    // SPEC 15.3.4, 15.6.1 (PLAN G216): an omitted Origin of a borrow layer nested in an anonymous function's or a local Function Type's
    // parameter is a body variable, and that input's well-formedness is a premise of the signature and an obligation of each call, never
    // of the evaluating body: G216's h1 and h2, a Closure body that needs the premise, a Function Type annotation and a named function's
    // Function Type parameter writing the Origin, each called, are valid. In a named signature the omission is MissingOriginBinding_Kd
    // (15.4.2). Beside an unrelated Binding error each keeps only its own record (SPEC 23.1.2). Each call proves the premise also where
    // every input is written (BU's 2c-9 review, B1; SPEC 15.6.4 step 3): a Function Type annotation's call whose result is kept past the
    // block of `short` lets `keep` outlive it (the Loan conflict; valid called in one scope; beside a Binding error A5 publishes it too,
    // direct until A6 2g-1: R6-check H5, DECISIONS R5-M184; H3b T51), and a named function's written Function Type parameter, whose input
    // premise is no premise of the function's body, is Unknown at its call unless the body's clause proves it.
    [Theory]
    [InlineData("func g() -> i32\n    let h = func [] (p: ref/(ref/i32)) -> i32 => 1\n    return 0\n", "")]
    [InlineData("func k(q: ref/i32) -> i32\n    let h = func [] (p: ref/(ref/i32)) -> i32 => p@follow@follow\n    let x = 5\n    return h(x@ref@ref)\n", "")]
    [InlineData("func g() -> i32\n    let h = func [] (p: ref/(ref/i32)) -> ref/i32 => p@follow\n    let x = 5\n    let y = x@ref\n    return h(y@ref)@follow\n", "")]
    [InlineData("func g() -> i32\n    let f: (ref/(ref/i32)) -> i32 = func (value) => value@follow@follow\n    let n = 7\n    let view = n@ref\n    return f(view@ref)\n", "")]
    [InlineData("func g(a: ref/i32, cb: (ref/ref{a}/i32) -> i32) -> i32 => cb(a@ref)\n", "")]
    [InlineData("func g(p: ref/(ref/i32)) -> i32 => 0\n", "MissingOriginBinding_Kd ref/i32")]
    [InlineData("func g(p: ref/(ref/i32)) -> i32 => 0\nfunc m() -> i32\n    let b: bool = 3\n    return 0\n", "MissingOriginBinding_Kd ref/i32; TypeMismatch_Kd 3")]
    [InlineData("func g() -> i32\n    let h = func [] (p: ref/(ref/i32)) -> i32 => 1\n    let b: bool = 3\n    return 0\n", "TypeMismatch_Kd 3")]
    [InlineData(KeepHead + "    let short = 2\n    let sq = short@ref\n    let f: " + WrittenInputs + " = " + WrittenClosure + "\n    keep = f(lr2@ref, sq)\n    return keep@follow\n", "")]
    [InlineData(KeepHead + "    if true\n        let short = 2\n        let sq = short@ref\n        let f: " + WrittenInputs + " = " + WrittenClosure + "\n        keep = f(lr2@ref, sq)\n    return keep@follow\n", "ComparisonLoanConflict_Kd let short = 2")]
    [InlineData(KeepHead + "    if true\n        let short = 2\n        let sq = short@ref\n        let f: " + WrittenInputs + " = func [] (p, s) => s\n        keep = f(lr2@ref, sq)\n    return keep@follow\n", "ComparisonLoanConflict_Kd let short = 2")]
    [InlineData(KeepHead + "    if true\n        let short = 2\n        let sq = short@ref\n        let f: " + WrittenInputs + " = " + WrittenClosure + "\n        keep = f(lr2@ref, sq)\n    let b: bool = 3\n    return keep@follow\n", "ComparisonLoanConflict_Kd let short = 2; TypeMismatch_Kd 3")]
    [InlineData(WrittenParameter + "    origin q outlives r\n    return f(t)\n", "")]
    [InlineData(WrittenParameter + "    return f(t)\n", "UnprovenOriginRelation_Kd t")]
    [InlineData(WrittenParameter + "    return f(t)\nfunc m() -> i32\n    let b: bool = 3\n    return 0\n", "UnprovenOriginRelation_Kd t; TypeMismatch_Kd 3")]
    // WrittenParameterCalled (SPEC 15.6.1, 23.1.2; PLAN G492-a (ii) with G379's Closure half, design-ii.md §13.18.8 item 4): `f`, a
    // Closure whose signature names the `let` regions of sq and lr, is compared with k's parameter at the argument, where a failed
    // condition has sq's region, a `let` region of the use's body, at its shorter end: the located limit at `f` (the owner's O-400 (b)),
    // beside k's own record. The Loan conflict needs the region reading at the uses of a compared Type (O-400 (b)'s (a)/(a'), open).
    [InlineData(WrittenParameterCalled, "UnprovenOriginRelation_Kd t; Unsupported_Kd f")]
    public void ANestedSignaturesInputIsWellFormedByPremiseAndAtEachCall(string body, string records)
    {
        var source = body + Main;
        Assert.Equal(records, string.Join("; ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {Text(source, x.Span).Split('\n')[0]}")));
    }

    // SPEC 15.6.3, 4.7.1 (DECISIONS BU-27): a Borrow reached through safe borrow layers is contained in each, from its last dereference
    // outward up to and including the first shared one: an index result's reference to a local Dictionary, Array or UniqSlice, a local's
    // borrow, a Slice view, a stored reference reached through an exclusive parameter, local, object view or receiver. Binding names it by
    // their meet, so returning it as one inner layer's Origin is Refuted (a body-local layer) or Unknown (a fixed one).
    [Theory]
    [InlineData("func leak(view: UniqSlice<uniq{origin a}/i32>{origin s}) -> uniq{a}/i32\n    var v = view@move\n    return v[0]@follow@uniq\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "v[0]@follow@uniq", "requires the borrow v[0]@follow@uniq outlives a, which is false")]
    [InlineData("func leak(p: uniq{origin a}/i32) -> uniq{a}/i32\n    var slot = p\n    var rr = slot@uniq\n    return rr@follow@follow@uniq\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "rr@follow@follow@uniq", "requires the borrow slot outlives a, which is false")]
    [InlineData("func leak(values: Slice<uniq{origin a}/i32>{origin s}) -> ref{a}/i32\n    return values[0]@follow@ref\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "values[0]@follow@ref", "requires s outlives a, which is not proven")]
    [InlineData("func leak(p: uniq{origin b}/uniq{origin a}/i32) -> uniq{a}/i32\n    var q = p\n    return q@follow@follow@uniq\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "q@follow@follow@uniq", "requires b outlives a, which is not proven")]
    [InlineData("func leak(a: uniq{origin y}/uniq{origin x}/i32) -> uniq{x}/i32\n    var cur = a@follow@uniq\n    return cur@follow@follow@uniq\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "cur@follow@follow@uniq", "requires y outlives x, which is not proven")]
    [InlineData(Holder2 + "func leak(holder: uniq{origin h}/Holder2{origin a}) -> uniq{a}/i32\n    return holder.link\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "holder.link", "requires h outlives a, which is not proven")]
    [InlineData(Box + "func leak(h: objref{origin o}/Box<uniq{origin a}/i32>) -> ref{a}/i32\n    return h.item@follow@ref\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h.item@follow@ref", "requires o outlives a, which is not proven")]
    [InlineData(View + "func leak(h: uniq{origin s}/H2{origin a}) -> uniq{a}/i32\n    return h.o@follow.x@uniq\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "h.o@follow.x@uniq", "requires s outlives a, which is not proven")]
    [InlineData(Optional + "    public func get(self: uniq{origin s}/Self) -> uniq{a}/string\n        match self.o\n            .Some(let v) => return v\n            .None => $abort(\"none\")\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "v", "requires s outlives self.a, which is not proven")]
    // SPEC 3.5.1, 14.9.2: a bare Reborrow, `uniq/T` or `objuniq/T`, at an initializer or as a join's source without a fixed Target
    // Result Type is named so too, and so is the join.
    [InlineData(Holder2 + "func leak(holder: uniq{origin h}/Holder2{origin a}, c: bool) -> uniq{a}/i32\n    let r = if c => holder.link else => holder.link\n    return r\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r", "requires h outlives a, which is not proven")]
    [InlineData(View + "func leak(h: uniq{origin s}/H2{origin a}) -> objuniq{a}/P\n    var x = h.o\n    return x\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "x", "requires s outlives a, which is not proven")]
    [InlineData(View + "func leak(h: uniq{origin s}/H2{origin a}, c: bool) -> objuniq{a}/P\n    let r = if c => h.o else => h.o\n    return r\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r", "requires s outlives a, which is not proven")]
    // SPEC 3.5.1, 10.1 step 1 (PLAN G757): so is one passed bare at a parameter that is no reference; the call's result carries it.
    [InlineData(Id + "func leak(p: uniq{origin b}/uniq{origin a}/i32) -> uniq{a}/i32 => id(p@follow)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "id(p@follow)", "requires b outlives a, which is not proven")]
    [InlineData(Id + View + "func leak(h: uniq{origin s}/H2{origin a}) -> objuniq{a}/P => id(h.o)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "id(h.o)", "requires s outlives a, which is not proven")]
    // SPEC 7.3.3, 9.6.1, 15.6.3: so is a Receiver Expression's result through layers over an object handle or view, met up to and
    // including the first shared layer: an objuniq view through ref, stored in a Field, a projected base, an exclusive result, two
    // exclusive layers over obj, and a meet that stops at ref b.
    [InlineData(ReferenceLayerAdaptationTest.ObjectNode + "func f(r: ref{origin b}/objuniq{origin a}/Node) -> ref{a}/i32 => r.view()\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r.view()", "requires b outlives a, which is not proven")]
    [InlineData(ReferenceLayerAdaptationTest.ObjectNode + ReferenceLayerAdaptationTest.KeptView + "func f(r: ref{origin b}/objuniq{origin a}/Node, dst: uniq{origin c}/Keep{a}) => dst.v = r.view()\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r.view()", "requires b outlives a, which is not proven")]
    [InlineData(ReferenceLayerAdaptationTest.ObjectBase + "func f(r: ref{origin b}/objuniq{origin a}/Leaf) -> ref{a}/i32 => r.view()\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r.view()", "requires b outlives a, which is not proven")]
    [InlineData(ReferenceLayerAdaptationTest.ObjectNode + "func f(r: uniq{origin b}/objuniq{origin a}/Node) -> uniq{a}/i32 => r.slot()\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r.slot()", "requires b outlives a, which is not proven")]
    [InlineData(ReferenceLayerAdaptationTest.ObjectNode + "func f(r: uniq{origin b}/uniq{origin a}/(obj/Node)) -> ref{a}/i32 => r.view()\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r.view()", "requires b outlives a, which is not proven")]
    [InlineData(ReferenceLayerAdaptationTest.ObjectNode + "func f(r: uniq{origin c}/ref{origin b}/objuniq{origin a}/Node) -> ref{a}/i32 => r.view()\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "r.view()", "requires b outlives a, which is not proven")]
    public void ABorrowThroughLayersIsContainedInEach(string body, string code, string text, string label)
    {
        var source = body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, text, label), (error.Code, Text(source, error.Span), error.Label));
    }

    // The rows of ABorrowThroughLayersIsContainedInEach whose fit is Refuted at the returned value X: A5's one record at X names the
    // borrow that supplied its end (R7-O1 H; its twin at `return X`, R6-check H5, R4-M108, H3b T50, went with Binding's record there).
    // Each record: its primary and label (another code: the code). With D-920 an Array element's Loan is met at the whole Array, so the
    // returned `entries[0]@follow@ref`, which H builds (no failed return), also conflicts at `entries`' storage end, a record rule W does
    // not derive there: added on a rejected program (DECISIONS Q13, counted: ComparisonLoanConflict_Kd 1).
    [Theory]
    [InlineData("func leak(value: uniq{origin a}/i32) -> ref{a}/i32\n" + Entries + "    let found = entries[1]@follow@ref\n    return found\n", "found: requires the borrow entries[1]@follow@ref outlives a, which is false")]
    [InlineData(
        "struct Cell<V>\n    public let v: V\n    public init(v: V) => self.v = v@move\n    public func get(self: ref/Self) -> ref{self}/V\n        return $abort(\"no\")\n" +
        "func take<V>(c: ref/Cell<V>) -> ref{c}/V\n    return $abort(\"no\")\nfunc leak(value: uniq{origin a}/i32) -> ref{a}/i32\n" +
        "    var cell = Cell<uniq{a}/i32>.init(value@move)\n    let found = take(cell@ref)@follow@ref\n    return found\n",
        "found: requires the borrow take(cell@ref)@follow@ref outlives a, which is false")]
    [InlineData("func leak(value: uniq{origin a}/i32) -> ref{a}/i32\n" + Entries + "    return entries.index(1)@follow@follow@ref\n", "entries.index(1)@follow@follow@ref: requires the borrow entries.index(1)@follow@follow@ref outlives a, which is false")]
    [InlineData("func leak(value: uniq{origin a}/i32) -> uniq{a}/i32\n" + Entries + "    return entries.indexUniq(1)@follow@follow@uniq\n", "entries.indexUniq(1)@follow@follow@uniq: requires the borrow entries.indexUniq(1)@follow@follow@uniq outlives a, which is false")]
    [InlineData("func leak(value: uniq{origin a}/i32) -> ref{a}/i32\n    var entries: Array<uniq{a}/i32> = [value@move]\n    return entries[0]@follow@ref\n", "var entries: Array<uniq{a}/i32> = [value@move]: ComparisonLoanConflict_Kd | entries[0]@follow@ref: requires the borrow entries[0]@follow@ref outlives a, which is false")]
    [InlineData("func leak(value: uniq{origin a}/i32) -> uniq{a}/i32\n" + Entries + "    return entries[1]\n", "entries[1]: requires the borrow entries outlives a, which is false")]
    [InlineData("func leak(value: uniq{origin a}/i32) -> uniq{a}/i32\n" + Entries + "    let c = entries[1]\n    return c\n", "c: requires the borrow entries outlives a, which is false")]
    [InlineData("func keep(value: uniq{origin a}/i32) -> uniq{a}/i32 => value\nfunc leak(value: uniq{origin a}/i32) -> uniq{a}/i32\n" + Entries + "    return keep(entries[1])\n", "keep(entries[1]): requires the borrow entries outlives a, which is false")]
    [InlineData("func leak(value: uniq{origin a}/i32) -> ref{a}/i32\n    let slot = value@move\n    let r = slot@ref\n    return r@follow@follow@ref\n", "r@follow@follow@ref: requires the borrow r@follow@follow@ref outlives a, which is false")]
    public void ABorrowThroughLayersIsOneRecordAtTheValue(string body, string records)
    {
        var source = body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(records, string.Join(" | ", errors.Select(x => $"{Text(source, x.Span)}: {(x.Code == nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) ? x.Label : x.Code)}")));
    }

    // SPEC 4.3.1 Places, 14.9.2 step 2, 10.8, 15.3.6 (PLAN G1379): a place's common Type meets its parts' Origins at a covariant and at an
    // invariant position, and each part's fit to it forms its rows: a bound a part's fit gives is no proven equality, so an invariant
    // variable takes the meet and each part's bound fails on its own, one record per part (g1, g2, g10-g13u; dev: InternalInvariant_Kd,
    // g11 a dependent PrerequisiteUnavailable_Kd beside its two). A stated Origin of the expected element Type stays fixed (B's ruling 1):
    // g5's one record is b's, as its assignment twin g5t's, and a stated Dictionary value Type's alike (l_dict_stated: b's one record, the
    // literal's dependent one gone; B's ruling 10). Valid twins: equal inner Origins (g3, g3u), a covariant inner `ref` (g4), a
    // premise (g7) or a cycle (k1, k1u; dev: InternalInvariant_Kd) proving `p == q`, and equal Types (c1s, p1s); the cycle at a join is
    // PLAN G394's (its root IsSubtype reads no premise). A contravariant position whose Origins differ (c1, c1c, and c1v) takes a region
    // of the place, which both bound from below (SPEC 15.3.6: with no candidate it is a local region; APlacesRegionHasItsVerdict); a stated one stays (c_stated).
    // An unformed pair layer (p1) is its formation record alone, as the fit's FitOuterOrigins decides (dev: InternalInvariant_Kd beside).
    // Each element's adapted Type (a value read, an erasure, a completed Case) fits the place once, after the whole meet, at every site,
    // its record at the element: at a return (a2r) and an assignment (a2a) as at a declaration, in either source order (g1r, g13r), with
    // function items and closures fitting `(i64) -> i64` (g050d, valid, g050's declaration twin). At a call's argument (SPEC 10.5.1) the
    // call judges the instantiated parameter's well-formedness at the argument (R4-M164 U2 S1 as amended by PLAN G1379): an element
    // Origin nothing proves is the element's record (a2k; invariant: a2u, its join form a2uj; a2u_ok valid), and a nested literal (a2n)
    // gets both independent records (23.1.2). cv3_d's two are the annotation's well-formedness (15.6.1) and the Case argument's payload
    // fit (10.2), none at the element. A literal argument of a construction (a2c), a Case (a2e) and a method call (a2m) nested in an
    // argument is recorded at the outer argument, as their nested-call rows are.
    [Theory]
    [InlineData("g1", G1379Pq + "    let arr: Array<uniq/ref/i32> = [a@move, b@move]\n    return 0\n", "UnprovenOriginRelation@2:37 UnprovenOriginRelation@2:45")]
    [InlineData("g2", G1379Pq + "    let arr = [a@move, b@move]\n    return 0\n", "UnprovenOriginRelation@2:16 UnprovenOriginRelation@2:24")]
    [InlineData("g3", G1379Pp + "    let arr: Array<uniq/ref/i32> = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("g3u", G1379Pp + "    let arr = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("g4", "func f(a: ref{origin r}/ref{origin p}/i32, b: ref{r}/ref{origin q}/i32) -> i32\n    let arr: Array<ref/ref/i32> = [a, b]\n    return 0\n", "")]
    [InlineData("g5", G1379Pq + "    let arr: Array<uniq{r}/ref{p}/i32> = [a@move, b@move]\n    return 0\n", "UnprovenOriginRelation@2:51")]
    [InlineData("g5t", G1379Pq + "    var w: uniq{r}/ref{p}/i32 = a@move\n    w = b@move\n    return 0\n", "UnprovenOriginRelation@3:9")]
    [InlineData("g7", G1379Pq + "    origin p outlives q\n    origin q outlives p\n    let arr: Array<uniq/ref/i32> = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("g10", G1379Pq + "    let arr: [_ of _] = [a@move, b@move]\n    return 0\n", "UnprovenOriginRelation@2:26 UnprovenOriginRelation@2:34")]
    [InlineData("g11", G1379Pq + "    let d: Dictionary<i32, uniq/ref/i32> = [1: a@move, 2: b@move]\n    return 0\n", "UnprovenOriginRelation@2:48 UnprovenOriginRelation@2:59")]
    [InlineData("l_dict_stated", G1379Pq + "    let d: Dictionary<i32, uniq{r}/ref{p}/i32> = [1: a@move, 2: b@move]\n    return 0\n", "UnprovenOriginRelation@2:65")]
    [InlineData("g12", G1379Pq + "    let d = [1: a@move, 2: b@move]\n    return 0\n", "UnprovenOriginRelation@2:17 UnprovenOriginRelation@2:28")]
    [InlineData("g13", G1379Ps + "    let arr: Array<uniq/ref/i32> = [a@move, b@move]\n    return 0\n", "UnprovenOriginRelation@2:37 UnprovenOriginRelation@2:45")]
    [InlineData("g13u", G1379Ps + "    let arr = [a@move, b@move]\n    return 0\n", "UnprovenOriginRelation@2:16 UnprovenOriginRelation@2:24")]
    [InlineData("k1", G1379Pq + "    origin p outlives q\n    origin q outlives p\n    let arr: Array<uniq/ref/i32> = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("k1u", G1379Pq + "    origin p outlives q\n    origin q outlives p\n    let arr = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("c1", G1379Sink + "func g(a: Sink<ref{origin p}/i32>, b: Sink<ref{origin q}/i32>) -> i32\n    let arr = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("c1c", G1379Sink + "func g(a: Sink<ref{origin p}/i32>, b: Sink<ref{origin q}/i32>) -> i32\n    let arr: Array<Sink<ref/i32>> = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("c1v", G1379Sink + "func g(a: Sink<ref{origin p}/i32>, b: Sink<ref{origin q}/i32>) -> i32\n    origin q outlives p\n    let arr = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("c_stated", G1379Sink + "func g(a: Sink<ref{origin p}/i32>, b: Sink<ref{origin q}/i32>) -> i32\n    let arr: Array<Sink<ref{p}/i32>> = [a@move, b@move]\n    return 0\n", "UnprovenOriginRelation@5:49")]
    [InlineData("c_stated_v", G1379Sink + "func g(a: Sink<ref{origin p}/i32>, b: Sink<ref{origin q}/i32>) -> i32\n    origin p outlives q\n    let arr: Array<Sink<ref{p}/i32>> = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("c1s", G1379Sink + "func g(a: Sink<ref{origin p}/i32>, b: Sink<ref{p}/i32>) -> i32\n    let arr = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("p1", "func g<s/T>(w: s/T, a: Option<s/i32>, b: Option<s{origin r}/i32>) -> i32\n    s is ref or uniq\n    let arr = [a@move, b@move]\n    return 0\n", "MissingOriginBinding@1:31")]
    [InlineData("p1s", "func g<s/T>(w: s/T, a: Option<s{origin r}/i32>, b: Option<s{r}/i32>) -> i32\n    s is ref or uniq\n    let arr = [a@move, b@move]\n    return 0\n", "")]
    [InlineData("g050d", Twice + Idg + "func k(gv1: (i64) -> i64) -> i32\n    let fs: Array<(i64) -> i64> = [idg, func [] (v) => v, gv1@move, twice]\n    return 0\n", "")]
    [InlineData("cv3_d", WeakPayloadHead + "    let a: Array<Option<ref{r}/ref{q}/i32>> = [Option.Some(v), Option.None]\n    return r\n", "UnprovenOriginRelation@2:25 UnprovenOriginRelation@2:60")]
    [InlineData("a2r", G1379Weak + " -> Array<ref{r}/i32>\n    return [r, v]\n", "UnprovenOriginRelation@2:16")]
    [InlineData("a2r_ok", G1379Weak + " -> Array<ref{r}/i32>\n" + WithPremise + "    return [r, v]\n", "")]
    [InlineData("a2a", G1379Weak + " -> i32\n    var a: Array<ref{r}/i32> = [r]\n    a = [r, v]\n    return 0\n", "UnprovenOriginRelation@3:13")]
    [InlineData("a2n", WeakPayloadHead + G1379NestedInner + "    return inner([[Option.Some(v)], [Option.None]], q)\n", "UnprovenOriginRelation@3:18 UnprovenOriginRelation@3:20")]
    [InlineData("a2n_ok", WeakPayloadHead + WithPremise + G1379NestedInner + "    return inner([[Option.Some(v)], [Option.None]], q)\n", "")]
    [InlineData("a2c", LayerBox + WeakPayloadHead + "    func inner(p: Box<Array<Option<ref{r}/ref{q}/i32>>>, x: ref{q}/i32) -> ref{r}/i32 => x\n    return inner(Box.init(item: [Option.Some(v), Option.None]), q)\n", "UnprovenOriginRelation@6:18")]
    [InlineData("a2e", WeakPayloadHead + "    func inner(p: Option<Array<Option<ref{r}/ref{q}/i32>>>, x: ref{q}/i32) -> ref{r}/i32 => x\n    return inner(Option.Some([Option.Some(v), Option.None]), q)\n", "UnprovenOriginRelation@3:18")]
    [InlineData("a2m", PassStruct + WeakPayloadHead + InnerArray + "    let s = S.init()\n    return inner(s.pass([Option.Some(v), Option.None]), q)\n", "UnprovenOriginRelation@7:18")]
    [InlineData("g1r", G1379Pq + "    let arr: Array<uniq/ref/i32> = [b@move, a@move]\n    return 0\n", "UnprovenOriginRelation@2:37 UnprovenOriginRelation@2:45")]
    [InlineData("g13r", G1379Ps + "    let arr: Array<uniq/ref/i32> = [b@move, a@move]\n    return 0\n", "UnprovenOriginRelation@2:37 UnprovenOriginRelation@2:45")]
    [InlineData("a2u", "func k(p: ref/i32, q: ref/i32, a: uniq{p}/ref{p}/i32, b: uniq{p}/ref{q}/i32) -> i32\n" + G1379InvInner + "    return inner([a@move, b@move])\n", "UnprovenOriginRelation@3:27")]
    [InlineData("a2u_ok", "func k(p: ref/i32, q: ref/i32, a: uniq{p}/ref{p}/i32, b: uniq{p}/ref{p}/i32) -> i32\n" + G1379InvInner + "    return inner([a@move, b@move])\n", "")]
    [InlineData("a2uj", "func k(c: bool, p: ref/i32, q: ref/i32, a: uniq{p}/ref{p}/i32, b: uniq{p}/ref{q}/i32) -> i32\n" + G1379InvInner + "    return inner(if c => [a@move, b@move] else => [a@move])\n", "UnprovenOriginRelation@3:35")]
    [InlineData("a2k", G1379Weak + " -> i32\n    func inner(p: Array<ref{r}/i32>) -> i32 => 0\n    return inner([r, v])\n", "UnprovenOriginRelation@3:22")]
    public void APlacesCommonTypeMeetsItsPartsOrigins(string form, string body, string records)
        => AssertPositions(form, body, records);

    // SPEC 15.6.1: a relation that a premise proves is no failure.
    [Theory]
    [InlineData("func f(x: ref/i32, y: ref/i32, c: bool) -> ref{x}/i32\n    origin y outlives x\n    return if c => x else => y\n")]
    [InlineData("func g(x: ref/i32, y: ref/i32) -> ref{x}/i32\n    origin y outlives x\n    return y\n")]
    [InlineData(Holder + "func pick(p: ref/Holder) -> ref{p}/ref{p}/i32 => p.item@ref\n")]
    [InlineData("func ok(x: ref/i32, y: ref/i32) -> ref{x and y}/i32 => x\n")]
    [InlineData("func viaLocal(x: ref/i32) -> ref{x}/i32\n    let r = x\n    return r\n")]
    [InlineData("func f(b: ref/i32) -> i32\n    let rr = b@ref\n    return rr@follow@follow\n")]
    [InlineData("func f(p: ref{origin b}/ref{origin a}/i32) -> ref{b}/ref{a}/i32\n    return p@follow@ref\n")]
    // SPEC 4.7.1, 4.8.1: elements and reslices of a Slice depend on its source, also through a local, a loop or a Field; a reslice
    // of an array reached through a stored reference depends on that reference.
    [InlineData("func first(values: Slice<i32>{origin s}) -> ref{s}/i32\n    let local = values\n    return local[0]@ref\n")]
    [InlineData("func tail(values: Slice<i32>{origin s}) -> Slice<i32>{s}\n    let local = values\n    return local[1..]\n")]
    [InlineData("func find(values: Slice<i32>{origin s}) -> ref{s}/i32\n    for v in values\n        return v\n    return values[0]@ref\n")]
    [InlineData(Keep + "func f(values: Slice<i32>{origin s}) -> i32\n    let kept = keep(values@ref)\n    return kept@follow[0]\n")]
    [InlineData("struct View {origin s}\n    public let items: Slice<i32>{s}\nfunc tail(h: View{origin s}) -> Slice<i32>{s}\n    return h.items[1..]\n")]
    [InlineData("struct Rows {origin a}\n    public let r: ref{a}/[3 of i32]\nfunc tail(h: Rows{origin a}) -> Slice<i32>{a}\n    return h.r[1..]\n")]
    // SPEC 15.6.3: a Place reached through a selected shared layer, a borrowed Slice handle or a shared reference, depends only on
    // that layer, its last shared dereference, whatever borrow reaches the layer.
    [InlineData("func first(values: Slice<i32>{origin s}) -> ref{s}/i32\n    let r = values@ref\n    return r@follow[0]@ref\n")]
    [InlineData("func tail(values: Slice<i32>{origin s}) -> Slice<i32>{s}\n    let r = values@ref\n    return r@follow[1..]\n")]
    [InlineData("func first(values: Slice<i32>{origin s}) -> ref{s}/i32\n    var local = values\n    let u = local@uniq\n    return u@follow[0]@ref\n")]
    [InlineData(Keep + "func first(values: Slice<i32>{origin s}) -> ref{s}/i32\n    return keep(values)@follow[0]@ref\n")]
    [InlineData("struct Item\n    public let name: string\nfunc name(values: Slice<Item>{origin s}) -> ref{s}/string\n    let r = values@ref\n    return r@follow[0].name@ref\n")]
    [InlineData("func first(values: Slice<i32>{origin s}) -> ref{s}/i32\n    match values\n        let v => return v@follow[0]@ref\n")]
    [InlineData("func tail(values: Slice<i32>{origin s}) -> Slice<i32>{s}\n    match values\n        let v => return v@follow[1..]\n")]
    [InlineData("func first(values: Slice<i32>{origin s}) -> ref{s}/i32\n    let t = (values, 1)\n    match t\n        (let a, _) => return a@follow[0]@ref\n")]
    [InlineData("func first(view: ref/Slice<i32>{origin s}) -> ref{s}/i32 => view@follow[0]@ref\n")]
    [InlineData("func tail(view: ref/Slice<i32>{origin s}) -> Slice<i32>{s} => view@follow[1..]\n")]
    [InlineData("func first(p: ref{origin b}/ref{origin a}/[3 of i32]) -> ref{a}/i32 => p@follow[0]@ref\n")]
    // SPEC 15.6.3, 15.6.1 (DECISIONS BU-27): the valid twins of ABorrowThroughLayersIsContainedInEach: each layer outlives the declared
    // Origin (a premise of a signature Type's well-formedness when it is an inner one), or the Borrow is not returned.
    [InlineData("func run(value: uniq{origin a}/i32) -> i32\n" + Entries + "    let found = entries[1]@follow@ref\n    return found@follow\n")]
    [InlineData("func run(left: uniq{origin a}/i32, right: uniq{a}/i32) -> i32\n    var first: Dictionary<i32, uniq{a}/i32> = [:]\n    var second: Dictionary<i32, uniq{a}/i32> = [:]\n    _ = first.tryInsert(1, left@move)\n    _ = second.tryInsert(1, right@move)\n    let found = first[1]@follow@ref\n    second[1]@follow = 99\n    return found@follow\n")]
    [InlineData("func keep(value: uniq{origin a}/i32) -> ref{a}/i32\n    let entries: [1 of uniq{a}/i32] = [value@move]\n    return entries[0]@follow@ref\n")]
    [InlineData("func get(entries: ref{origin e}/Dictionary<i32, uniq{origin a}/i32>) -> ref{e}/i32\n    return entries[1]@follow@ref\n")]
    [InlineData("func elem(values: Slice<uniq{origin a}/i32>{origin s}) -> ref{s}/i32\n    return values[0]@follow@ref\n")]
    [InlineData("func f(p: uniq{origin b}/uniq{origin a}/i32) -> uniq{b}/i32\n    var q = p\n    return q@follow@follow@uniq\n")]
    [InlineData("func f(a: uniq{origin y}/uniq{origin x}/i32) -> uniq{y}/i32\n    var cur = a@follow@uniq\n    return cur@follow@follow@uniq\n")]
    [InlineData(Holder2 + "func f(holder: uniq{origin h}/Holder2{origin a}) -> uniq{h}/i32\n    return holder.link\n")]
    [InlineData(Box + "func f(h: objref{origin o}/Box<uniq{origin a}/i32>) -> ref{o}/i32\n    return h.item@follow@ref\n")]
    [InlineData(Optional + "    public func get(self: uniq{origin s}/Self) -> uniq{s}/string\n        match self.o\n            .Some(let v) => return v\n            .None => $abort(\"none\")\n")]
    [InlineData("func f(value: uniq{origin a}/Option<i32>) -> i32\n    var entries: Dictionary<i32, uniq{a}/Option<i32>> = [1: value@move]\n    match entries[1]\n        .Some(let x) => return x\n        .None => return 0\n")]
    [InlineData("struct Borrowing<I> {origin source}\n    var iterator: uniq{source}/I\n    public func next(self: uniq{origin step}/Self) -> Option<I.(LendingIterator).LentItem{step}>\n        I is LendingIterator\n        return self.iterator.next()\n")]
    [InlineData("func takeFirst<S>(h: uniq/(uniq{origin s}/S, i32)) -> Option<S.Item>\n    S is Iterator\n    var r = h@follow@uniq\n    let first = r.0.next()\n    h.1 = 5\n    return first@move\n")]
    // SPEC 3.5.1, 14.9.2: a stored `uniq/T` or `objuniq/T` acquired bare at an initializer, a selection's or `do`'s expression body or a
    // jump's operand without a fixed Target Result Type is Reborrowed, never read as a Copy value.
    [InlineData(Holder2 + "func f(holder: uniq{origin h}/Holder2{origin a}, c: bool) -> uniq{h}/i32\n    let r = if c => holder.link else => holder.link\n    return r\n")]
    [InlineData(Holder2 + "func f(holder: uniq{origin h}/Holder2{origin a}) -> uniq{h}/i32\n    let r = label l: do\n        exit to l holder.link\n    return r\n")]
    [InlineData(View + "func f(h: uniq{origin s}/H2{origin a}) -> objuniq{s}/P\n    var x = h.o\n    return x\n")]
    [InlineData(View + "func f(h: uniq{origin s}/H2{origin a}, c: bool) -> objuniq{s}/P\n    let r = if c => h.o else => h.o\n    return r\n")]
    [InlineData(View + "struct H3 {origin a}\n    public var o: objuniq{a}/P\n    public var l: uniq{a}/i32\nfunc f(h: uniq{origin s}/H3{origin a}, c: bool) -> i32\n    var x = h.o\n    let y = if c => h.o else => h.o\n    var u = h.l\n    let w = if c => h.l else => h.l\n    return 0\n")]
    // SPEC 3.5.1 (PLAN G256): a Dictionary literal's key and value are such positions too, so an unannotated literal takes the Reborrow's
    // Type, which a Closure's call receiver contains, as an Array element and an annotated literal do, inside a Closure and outside.
    [InlineData(Captured + "    var h = func [value] () -> ()\n        let d = [1: value]\n        _ = d@move\n    h()\n")]
    [InlineData(Captured + "    var h = func [value] () -> ()\n        let a = [value]\n        _ = a@move\n    h()\n")]
    [InlineData(Captured + "    var h = func [value] () -> ()\n        let d: Dictionary<i64, uniq/i32> = [1: value]\n        _ = d@move\n    h()\n")]
    [InlineData(Captured + "    let d = [1: value]\n    _ = d@move\n")]
    // A stored `objuniq/P` or `uniq/i32` reached through an exclusive parameter's Field is Reborrowed into a Dictionary literal as into an
    // array literal (formerly TransferRequired_Kd and UnprovenOriginRelation_Kd in the Dictionary).
    [InlineData(View + "func f(h: uniq{origin s}/H2{origin a}) -> i32\n    let d = [1: h.o]\n    _ = d@move\n    return 0\n")]
    [InlineData(View + "func f(h: uniq{origin s}/H2{origin a}) -> i32\n    let d = [h.o]\n    _ = d@move\n    return 0\n")]
    [InlineData(Holder2 + "func f(h: uniq{origin s}/Holder2{origin a}) -> i32\n    let d = [1: h.link]\n    _ = d@move\n    return 0\n")]
    [InlineData(Holder2 + "func f(h: uniq{origin s}/Holder2{origin a}) -> i32\n    let d = [h.link]\n    _ = d@move\n    return 0\n")]
    // SPEC 3.5.1, 10.1 step 1 (PLAN G757): a stored `uniq/i32` or `objuniq/P` reached through an exclusive layer, passed bare at a
    // parameter that is no reference, binds the Reborrow's Type, contained in the layers that reach it (formerly UnprovenOriginRelation_Kd
    // at the argument: the slot kept the stored Origin).
    [InlineData(Id + "func f(p: uniq{origin b}/uniq{origin a}/i32) -> uniq{b}/i32 => id(p@follow)\n")]
    [InlineData(Id + Holder2 + "func f(h: uniq{origin s}/Holder2{origin a}) -> uniq{s}/i32 => id(h.link)\n")]
    [InlineData(Id + View + "func f(h: uniq{origin s}/H2{origin a}) -> objuniq{s}/P => id(h.o)\n")]
    [InlineData(Id + "func f(h: uniq/uniq{origin a}/i32) -> i32\n    let r = id(h@follow)\n    _ = r\n    return 0\n")]
    // SPEC 15.6.3, 22.2.1: a LendingIterator's item may name the receiver borrow `step` that contains the Reborrow.
    [InlineData("struct Cursor {origin source}\n    Self is LendingIterator\n    associate LentItem{origin step} is ref{step}/i32\n    let value: uniq{source}/i32\n    public func next(self: uniq{origin step}/Self) -> Option<ref{step}/i32> => .Some(self.value)\n")]
    public void AProvenRelationIsAccepted(string body)
    {
        var output = DiagnosticCorpus.Check(body + Main);
        Assert.True(output.Accepted, string.Join("\n", output.Diagnostics.Select(static x => $"{x.Code}: {x.Label}")));
    }

    // SPEC 14.2.2, 14.2.4, 15.6.3 (DECISIONS BU-98, PLAN G233): a discarded stored `uniq` or `objuniq` Place is Reborrowed by Binding's
    // name, the meet of the layers reaching it, which each contains, so a discard needs no Origin relation in any form a container or an
    // explicit discard takes it, with or without parentheses (their twins), through a Field, a follow, a Tuple position or an element; a
    // relation a fixed Type or a destination needs, and a conflict, keep their records (the invalid twins), and a false record beside a
    // kept one is gone. Each row: the body, its records' codes in order (empty when accepted).
    [Theory]
    [InlineData(Discarding + "    _ = h.link\n    h.link\n", "")]
    [InlineData(Discarding + "    (h.link)\n    _ = (h.link)\n", "")]
    [InlineData(Discarding + "    if c\n        h.link\n", "")]
    [InlineData(Discarding + "    if c => () else => h.link\n    let z = 0\n", "")]
    [InlineData(Discarding + "    match c\n        true => h.link\n        false => ()\n    let z = 0\n", "")]
    [InlineData(Discarding + "    while c\n        h.link\n", "")]
    [InlineData(Discarding + "    loop\n        h.link\n        exit\n", "")]
    [InlineData(Discarding + "    label w: do\n        h.link\n    label v: if c => h.link else => ()\n    let z = 0\n", "")]
    [InlineData(Discarding + "    do => h.link\n    do\n        (h.link)\n    let z = 0\n", "")]
    [InlineData(Discarding + "    defer\n        h.link\n    let z = 0\n", "")]
    [InlineData(Discarding + "    var g = func [h] () -> ()\n        h.link\n    g()\n", "")]
    [InlineData(Holder2 + "func f(h: uniq{origin s}/Holder2{origin a}) -> () => h.link\n", "")]
    [InlineData("struct Holder4 {origin a}\n    public var link: uniq{a}/i32\n    public func touch(self: uniq{origin b}/Self) -> () => self.link\n", "")]
    [InlineData("func f(p: uniq{origin s}/uniq{origin a}/i32) -> ()\n    _ = p@follow\n    p@follow\n    (p@follow)\n", "")]
    [InlineData(View + "func f(h: uniq{origin s}/H2{origin a}) -> ()\n    _ = h.o\n    h.o\n    (h.o)\n", "")]
    [InlineData("func f(p: uniq{origin s}/(uniq{origin a}/i32, i32)) -> ()\n    p.0\n    _ = p.0\n", "")]
    [InlineData("struct Holder3 {origin a}\n    public var t: (uniq{a}/i32, i32)\nfunc f(h: uniq{origin s}/Holder3{origin a}) -> ()\n    h.t.0\n    _ = h.t.0\n", "")]
    [InlineData("func f(p: uniq{origin s}/(Array<uniq{origin a}/i32>), q: uniq{s}/([2 of uniq{a}/i32])) -> ()\n    p[0]\n    _ = p[0]\n    (p[0])\n    q[0]\n    (q[0])\n", "")]
    [InlineData("func f(d: uniq{origin s}/(Dictionary<i32, uniq{origin a}/i32>)) -> ()\n    _ = d[1]\n", "")]
    [InlineData(Discarding + "    origin s outlives a\n    _ = h.link\n    h.link\n", "")]
    [InlineData(Discarding + "    let x = h.link\n    _ = x\n", "")]
    [InlineData(Holder2 + "func id(x: uniq{origin b}/i32) -> uniq{b}/i32 => x\nfunc f(h: uniq{origin s}/Holder2{origin a}) -> ()\n    id(h.link)\n    _ = id(h.link)\n", "")]
    [InlineData("func f<s/T>(p: uniq{origin b}/s{origin a}/T) -> ()\n    s is uniq\n    p@follow\n    _ = p@follow\n    (p@follow)\n", "")]
    [InlineData(Discarding + "    unsafe\n        h.link\n    let z = 0\n", "UnnecessaryUnsafeBlock_Kd")]
    [InlineData(Discarding + "    let r = h.link\n    _ = h.link\n    r@follow = 1\n", "ComparisonLoanConflict_Kd")]
    [InlineData(Discarding + "    let r = h.link\n    h.link\n    r@follow = 1\n", "ComparisonLoanConflict_Kd")]
    [InlineData(Discarding + "    let r = h\n    _ = h.link\n    h.link\n    r.link@follow = 1\n", "ComparisonLoanConflict_Kd ComparisonLoanConflict_Kd")]
    [InlineData(Discarding + "    let g = h@move\n    _ = h.link\n    h.link\n", "MovedPlace_Kd MovedPlace_Kd")]
    // One fit, `s outlives a`: A5's one record at the initializer (R7-O1 H: the twin went; D5, the fit at its initializer).
    [InlineData(Discarding + "    let x: uniq{a}/i32 = h.link\n    _ = x\n", "UnprovenOriginRelation_Kd")]
    [InlineData(Holder2 + "func f(h: uniq{origin s}/Holder2{origin a}) -> uniq{a}/i32 => h.link\n", "UnprovenOriginRelation_Kd")]
    [InlineData(Holder2 + "func f(h: uniq{origin s}/Holder2{origin a}, g: uniq{origin t}/Holder2{a}) -> ()\n    g.link = h.link\n", "UnprovenOriginRelation_Kd")]
    // R7-O1 b1 (SPEC 15.6.2, 15.6.4, 23.1.2; the Middle's ruling of 2026-11-19): the second `g.store(h.link)` reborrows `h.link` while `g`
    // keeps the first call's exclusive Loan through `self.link = x`, an independent conflict, which the first argument's opaque node hid
    // before (Q13 rule 3: an independent record added to a rejected program).
    [InlineData("struct Holder5 {origin a}\n    public var link: uniq{a}/i32\n    public func store(self: uniq{origin b}/Self, x: uniq{a}/i32) -> () => self.link = x\nfunc f(h: uniq{origin s}/Holder5{origin a}, g: uniq{origin t}/Holder5{a}) -> ()\n    g.store(h.link)\n    _ = g.store(h.link)\n", "ComparisonLoanConflict_Kd UnprovenOriginRelation_Kd UnprovenOriginRelation_Kd")]
    [InlineData("func f(p: uniq{origin s}/(uniq{origin a}/i32, i32)) -> uniq{a}/i32 => p.0\n", "UnprovenOriginRelation_Kd")]
    // The do's fit at its source `h.link` (D5's Site for a join; b1's record); the containment edge of the Reborrow into the do's result
    // adds a record of the same relation there (a dependent record on a rejected program, counted: DECISIONS Q13).
    [InlineData(Holder2 + "func f(h: uniq{origin s}/Holder2{origin a}) -> uniq{a}/i32\n    return label w: do => h.link\n", "UnprovenOriginRelation_Kd UnprovenOriginRelation_Kd")]
    [InlineData(Holder2 + "func f(h: ref{origin s}/Holder2{origin a}) -> ()\n    _ = h.link\n    h.link\n", "TransferRequired_Kd TransferRequired_Kd")]
    public void ADiscardedReborrowNeedsNoRelation(string body, string codes)
    {
        var output = DiagnosticCorpus.Check(body + Main);
        Assert.Equal(codes, string.Join(" ", output.Diagnostics.Select(static x => x.Code).Order(StringComparer.Ordinal)));
    }

    // SPEC 15.6.1, 23.1: a Type occurrence whose nested Origin is not proven to outlive the outer one is a wellFormed record at
    // that occurrence (U-W, DECISIONS BU's entry), independent of the fit of the initializer, which is its own record at the initializer
    // (H11b D5, R7-O1 H; R6-check H5 had it at the declaration), so it is published after the occurrence's.
    [Fact]
    public void AWellFormednessRelationIsRecordedAtItsTypeOccurrence()
    {
        const string occurrence = "ref{a}/ref{b}/i32";
        var source = "func f(a: ref/i32, b: ref/i32, slot: ref{b}/ref{a}/i32) -> i32\n    let r: " + occurrence + " = slot\n    return 0\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.All(errors, static x => Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "requires b outlives a, which is not proven"), (x.Code, x.Label)));
        var wellFormed = Assert.Single(errors, x => x.Span!.Value.Start == source.IndexOf(occurrence, StringComparison.Ordinal));
        Assert.Equal((occurrence, "relation=outlives longer=b shorter=a source=wellFormed"), (Text(source, wellFormed.Span), Reason(wellFormed)));
        // SPEC 23.1: only the fit names its destination Type.
        Assert.Equal(
            [(occurrence, Reason(wellFormed)), ("slot", "relation=outlives longer=b shorter=a source=fit destination=ref{a}/ref/i32")],
            errors.Select(x => (Text(source, x.Span), Reason(x))));

        static string Reason(CheckDiagnostic error) => string.Join(' ', error.Reason!.Select(static x => $"{x.Name}={x.Value}"));
    }

    // SPEC 15.3.2, 15.3.4, 15.6.1 (DECISIONS BU-26): a declaration's Type occurrence (a nested Function Type part of a signature, which no
    // premise covers; a Field's, a payload's and a base's are published, O-757 (A), O-819 (B):
    // ADeclarationsPublishedConditionIsProvenAtItsUse) is judged by Binding from the premises visible at it: an unproven
    // relation is Binding's wellFormed record there, one per failing operand of a meet. The valid twin writes the premise (a clause or a
    // Semantics bound of the declaration) or, in a nested Function Type part, the Origin.
    [Theory]
    [InlineData("contract C\n    func f() -> (ref/i32) -> Option<ref{static}/(ref/i32)>\n", "ref{static}/(ref/i32)", "ref{static}/ref{static}/i32", "ref{static}/(ref/i32)", "the omitted Origin of ref/i32 outlives static")]
    [InlineData("func g0(q: ref/i32) -> Option<ref{static}/ref{static}/i32>\n    return .None\nfunc get() -> (ref/i32) -> Option<ref{static}/(ref/i32)>\n    return g0\n", "ref{static}/(ref/i32)", "ref{static}/ref{static}/i32", "ref{static}/(ref/i32)", "the omitted Origin of ref/i32 outlives static")]
    public void ADeclarationsRelationIsBindingsRecordAtItsTypeOccurrence(string body, string written, string premise, string text, params string[] relations)
    {
        var source = body + Main;
        // A meet's further operands are published with it; A5 records no twin, since a declaration's relation has no body row (BU-26).
        var record = Assert.Single(MirTargetSide.MirSide(MinimalEmissionTest.Analyze(source)));
        Assert.Equal(DiagnosticRequirement.Binding(BindingRequirement.OriginRelation), record.Requirement);
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(relations.Select(static x => $"requires {x}, which is not proven"), errors.Select(static x => x.Label));
        Assert.All(errors, x => Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), text, "wellFormed"), (x.Code, Text(source, x.Span), x.Reason![3].Value)));
        var twin = source.Replace(written, premise, StringComparison.Ordinal);
        Assert.True(DiagnosticCorpus.Check(twin).Accepted, twin);
    }

    // SPEC 15.3.4, 15.6.1, 23.1 (DECISIONS R4-M162): a nested signature's result in a declaration, a Field's Function Type's and the init
    // input's (hold-b's twin H19), is judged where it occurs, so Hold's own clause substituted there is a declared relation: each record
    // is at its result with the source `declared` and the clause related, and names no destination. The Field's names Host's slot as
    // written there (TypeLevelClause), the init input's as its body does.
    [Fact]
    public void ADeclarationsNestedResultRecordsItsTypesClause()
    {
        var source = "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n" +
            "struct Host {origin a}\n    public let make: () -> Hold{a}\n    public init(make: () -> Hold{a}) => self.make = make@move\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.All(errors, static x => Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), DiagnosticCategory.Proof), (x.Code, x.Category)));
        Assert.Equal(
            [
                "Hold{a}: requires a outlives static, which is not proven; outlives a static declared; relation origin s outlives static",
                "Hold{a}: requires self.a outlives static, which is not proven; outlives self.a static declared; relation origin s outlives static",
            ],
            errors.Select(x => $"{Text(source, x.Span)}: {x.Label}; {string.Join(' ', x.Reason!.Select(static y => y.Value))}; " +
                (x.Related is null ? "none" : string.Join(", ", x.Related.Select(y => $"{y.Role} {Text(source, y.Span)}")))));
        Assert.Equal([source.IndexOf("() -> Hold", StringComparison.Ordinal) + 6, source.LastIndexOf("() -> Hold", StringComparison.Ordinal) + 6], errors.Select(static x => x.Span!.Value.Start));
    }

    // SPEC 15.3.3, 15.3.4, 15.6.1, 23.1.2 (DECISIONS R4-M162, BU-26; hold-b's twins): a written Type formed in a declaration frame (a
    // conformance argument's, a nested result's, and a Constraint clause's Type, which is no signature Type (15.4.2), of a function, a
    // function requirement, a named nested function or a member: G1485) is the declaration judge's after Completion (its FormedTypes row's
    // frame), so a Type's own clause the declaration's premises do not entail is one record at the root occurrence with
    // the clause related; a local's Type, a Closure's nested result and a body use stay their bodies' (the local's entry, A5, G491 D1).
    // A Field's, a payload's, a base's and an associated specification's Type are published instead (O-757 (A), O-819 (B); the next theory).
    // A function's Constraint clause Type is a premise of its definition instead (owner O-789 (P)): G1485's rows record nothing.
    [Theory]
    // H13: a conformance argument's own row is its conformance's column (O-833 (A), O-820 (B'); SPEC 8.6.1), owed at each use and judged at
    // no root: nothing here uses the conformance (ConformanceConditionTest.ABoundReferencesConditionsAreOwedAtEachUse; formerly one record
    // at the root).
    [InlineData("contract Keep<T>\n    func size(self: ref/Self) -> i32\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    Self is Keep<Hold{a}>\n    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n", "")]
    // X1: a nested result in a conformance argument is its conformance's column as H13's row is (the owner's O-1128 (A); formerly one record at the root).
    [InlineData("contract Keep<T>\n    func size(self: ref/Self) -> i32\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    Self is Keep<() -> Hold{a}>\n    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n", "")]
    // X5b: a signature's nested result.
    [InlineData("struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nfunc take(r: ref{origin a}/i32, make: () -> Hold{a}) -> () => ()\n", "UnprovenOriginRelation_Kd Hold{a} / relation origin s outlives static")]
    // H22: one Type formed as a Field and as a local: the Field's clause is Host's published formation (O-757 (A)), the local's is its own;
    // the owner's O-835 (A) (SPEC 15.3.6): Hold's clause makes the construction's slot `static`, so its one failure is the argument's
    // record, relating that clause (UnprovenConstraint_Kd at Hold.init(r) before; H24 and H24b's at E.One(r) relate none yet).
    [InlineData("struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    public var item: Hold{a}\n        get\n        set\n    public init(item: Hold{a}) => self.item = item@move\nfunc f(r: ref{origin a}/i32) -> ()\n    let h: Hold{a} = Hold.init(r)\n", "UnprovenOriginRelation_Kd Hold{a} / relation origin s outlives static | UnprovenOriginRelation_Kd r / relation origin s outlives static")]
    // H23: a Closure's nested result, its body's (A5).
    [InlineData("struct T {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc k(q: ref/i32) -> i32\n    let c = func [] (g: () -> T{q}) -> i32 => 0\n    return 0\n", "UnprovenOriginRelation_Kd T{q} / relation origin a outlives static")]
    // H24: a body use: the argument's fit since the owner's O-835 (A) (G491 D1's UnprovenConstraint_Kd at E.One(r) before); a Case
    // payload's fit relates no clause yet (class 4, PLAN row pending).
    [InlineData("enum E {origin a}\n    origin a outlives static\n    One(ref{a}/i32)\nfunc take(e: E{origin b}) -> () => ()\nfunc bad(r: ref/i32) -> () => take(E.One(r))\n", "UnprovenOriginRelation_Kd r")]
    // H24b: a body use in a local's initializer: the same.
    [InlineData("enum E {origin a}\n    origin a outlives static\n    One(ref{a}/i32)\nfunc take(e: E{origin b}) -> () => ()\nfunc bad(r: ref/i32) -> ()\n    let e = E.One(r)\n", "UnprovenOriginRelation_Kd r")]
    // O-757 C1 (o757 rulings 27, 29 F1; DECISIONS R7-M422 L1; PLAN G2182): a formation root held back before PublishFormations (the
    // projection normalizes only under Host's published formation) is the located limit at the root, and its declaration rests on it.
    // A1: an enum Case's projection.
    [InlineData("contract Source\n    associate Item\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    origin a outlives static\n    Self is Source\n    associate Item is Hold{a}\n    public init() => ()\nenum E {origin b}\n    One(Host{b}.Item)\n", "Unsupported_Kd Host{b}.Item")]
    // O-757 C1 (o757 rulings 27, 29 F1; DECISIONS R7-M422 L1; PLAN G2182): a formation root held back before PublishFormations (the
    // projection normalizes only under Host's published formation) is the located limit at the root, and its declaration rests on it.
    // A4: a Property Type's projection.
    [InlineData("contract Source\n    associate Item\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    origin a outlives static\n    Self is Source\n    associate Item is Hold{a}\n    public init() => ()\nstruct Other {origin b}\n    public let x: Host{b}.Item\n    public init(x: Host{b}.Item) => self.x = x@move\n", "Unsupported_Kd Host{b}.Item")]
    // rf-fi-v (PLAN G2426): such a root is formed once, by its header; formed again after PublishFormations, its inner layer would give the
    // row `e outlives c`, which the publication no longer reads. The limit stays its one record, and an invalid use of S rests on it.
    [InlineData("contract Source\n    associate Item\nstruct Host<T> {origin a}\n    origin a outlives static\n    Self is Source\n    associate Item is T\n    public init() => ()\nstruct S {origin b, origin e, origin c}\n    public let x: Option<ref{c}/(Host<ref{e}/i32>{b}.Item)> = .None\n", "Unsupported_Kd Option<ref{c}/(Host<ref{e}/i32>{b}.Item)>")]
    [InlineData("contract Source\n    associate Item\nstruct Host<T> {origin a}\n    origin a outlives static\n    Self is Source\n    associate Item is T\n    public init() => ()\nstruct S {origin b, origin e, origin c}\n    public let x: Option<ref{c}/(Host<ref{e}/i32>{b}.Item)> = .None\nfunc g(p: ref{origin e0}/i32, r: ref{origin c0}/i32) -> i32\n    let w: Option<S{b: static, e: e0, c: c0}> = .None\n    return 0\n", "Unsupported_Kd Option<ref{c}/(Host<ref{e}/i32>{b}.Item)>")]
    // rf-fam-v (PLAN G2426): the root's limit rests on its part that failed, as its header read it (SPEC 23.1.2).
    [InlineData("contract Lend\n    associate LentItem{origin step} for uniq{step}/Self\nstruct Host<T> {origin a}\n    origin a outlives static\n    Self is Lend\n    associate Lend.LentItem{_} is T\n    public init() => ()\nstruct S {origin b, origin e, origin c}\n    public let x: Option<Host<ref{e}/i32>{b}.LentItem{c}>\n", "InvalidOriginBinding_Kd Host<ref{e}/i32>{b}.LentItem{c}")]
    // A3: a Closure's nested result one level deeper, its body's (A5).
    [InlineData("struct T {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc k(q: ref/i32) -> i32\n    let c = func [] (g: (() -> T{q}) -> ()) -> i32 => 0\n    return 0\n", "UnprovenOriginRelation_Kd T{q} / relation origin a outlives static")]
    // A3b: a named nested function's header: Declaration rows, a root of the second kind.
    [InlineData("struct T {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc k(q: ref/i32) -> i32\n    func inner(g: () -> T{q}) -> i32 => 0\n    return 0\n", "UnprovenOriginRelation_Kd T{q} / relation origin a outlives static")]
    // G1485 clfd: a function's Constraint clause Type, accepted before G1485; owner O-789 (P): a where clause's Type is a premise of the definition.
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc g<T>(p: ref/i32, t: T) -> i32\n    T is S{p}\n    return 0\n", "")]
    // G1485 clfo: a generic argument of it, at its root; owner O-789 (P): a where clause's Type is a premise of the definition.
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc g<T>(p: ref/i32, t: T) -> i32\n    T is Option<S{p}>\n    return 0\n", "")]
    // G1485 clfk: a Contract reference's argument, at its root; owner O-789 (P): a where clause's Type is a premise of the definition.
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\ncontract K<U>\nfunc g<T>(p: ref/i32, t: T) -> i32\n    T is K<S{p}>\n    return 0\n", "")]
    // G1485 clfi: the clause's record beside a body local's over T (the local's own, no dependent record); owner O-789 (P): a where clause's Type is a premise of the definition.
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc g<T>(p: ref/i32, t: T) -> i32\n    T is S{p}\n    let x: Option<T> = .None\n    return 0\n", "")]
    // G1485 rvreq: a function requirement's Constraint region (SPEC 8.2.1); owner O-789 (P): a where clause's Type is a premise of the definition.
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\ncontract C\n    func f<T>(self: ref/Self, p: ref/i32, t: T) -> i32\n        T is S{p}\n", "")]
    // G1485 rvnf: a named nested function's clause over the enclosing parameter's Origin; owner O-789 (P): a where clause's Type is a premise of the definition.
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc outer(p: ref/i32) -> i32\n    func inner<T>(t: T) -> i32\n        T is S{p}\n        return 0\n    return 0\n", "")]
    // G1485 rvmsi: a member's clause over its Type's slot, which the Type's premises leave unbounded; owner O-789 (P): a where clause's Type is a premise of the definition.
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nstruct H {origin h}\n    public let r: ref{h}/i32\n    public init(r: ref{h}/i32) => self.r = r\n    public func m<T>(self: ref/Self, t: T) -> i32\n        T is S{h}\n        return 0\n", "")]
    public void ADeclarationsWrittenTypeRecordsItsTypesClauseAtItsRoot(string body, string records)
    {
        var source = body + Main;
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {Text(source, x.Span)}" +
            (x.Related is null ? string.Empty : " / " + string.Join(", ", x.Related.Select(y => $"{y.Role} {Text(source, y.Span)}"))))));
    }

    // SPEC 15.3.2, 15.3.3, 15.6.1 (O-757 (A), O-819 (B), the owner's decisions; o757 ruling 9.1, design §5): a Field's, a payload's, a base
    // Type's and an associated-Type specification's remaining conditions are published as the Type's well-formedness, never judged at the
    // declaration. Each declaration here (formerly one record at its written Type's root or at its Type occurrence, the two theories above, or a valid twin's record in
    // AChainThroughAnUnboundOriginIsJudgedBetweenItsFixedEnds) is valid, and its I twin `use` forms the Type at input Origins nothing
    // relates: one record at the use per failing relation, the published relation related.
    [Theory]
    [MemberData(nameof(PublishedConditions))]
    public void ADeclarationsPublishedConditionIsProvenAtItsUse(string body, string use, string records)
    {
        Assert.Empty(DiagnosticCorpus.Check(body + Main).Diagnostics);
        var source = body + use + Main;
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {Text(source, x.Span)}: {x.Label}" +
            (x.Related is null ? string.Empty : " / " + string.Join(", ", x.Related.Select(y => $"{y.Role} {Text(source, y.Span)}"))))));
    }

    // SPEC 15.6.1, 15.3.6, 23.1 (PLAN G834): a call's fit relates a clause `outlives static` where that clause made the fit's own Origin
    // `static` (self). The callee's Origin parameter and its declaring Type's slot of one index are two Origins of the call: a clause over
    // the one is no cause of a fit at the other, a method's (meth), a constructor's (own) and an enclosing Type's slot (enc).
    [Theory]
    [InlineData("self", "struct S {origin r}\n    origin r outlives static\n    public let v: ref{r}/i32\n    public init(v: ref{r}/i32) => self.v = v\nfunc f(k: ref/i32) -> i32\n    let s = S.init(k)\n    return 0\n", "k: relation origin r outlives static")]
    [InlineData("meth", "struct CC {origin s}\n    Self is Copy\n    public let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\n    public func pick(self: Self, o: ref{s}/i32, w: ref{origin t}/i32) -> i32\n        origin t outlives static\n        return 0\nfunc f(d: CC{origin b}, x: ref{origin a}/i32, w: ref{static}/i32) -> i32\n    return d.pick(x, w)\n", "x: ")]
    [InlineData("own", "struct Echo {origin c}\n    public let f: (ref{c}/i32) -> ref{c}/i32\nstruct S {origin r}\n    origin r outlives static\n    public let v: ref{r}/i32\n    public init(v: ref{r}/i32, x: Echo{origin t}, y: Echo{t}) => self.v = v\nfunc f(k: ref{static}/i32, x: Echo{origin a}, y: Echo{origin b}) -> i32\n    let s = S.init(k, x@move, y@move)\n    return 0\n", "y@move: relation x@move")]
    [InlineData("enc", "struct Echo {origin c}\n    public let f: (ref{c}/i32) -> ref{c}/i32\nstruct Ct {origin a}\n    public struct In {origin b}\n        origin b outlives static\n        public let v: ref{b}/i32\n        public init(v: ref{b}/i32, p: Echo{a}, q: Echo{a}) => self.v = v\nfunc f(k: ref{static}/i32, x: Echo{origin d}, y: Echo{origin e}) -> i32\n    let s = Ct.In.init(k, x@move, y@move)\n    return 0\n", "x@move:  | y@move: ")]
    // nest, nestn: an enclosing function's Origin that a nested function's parameter names is a fixed Origin of it (SPEC 15.3.4), no
    // Origin of the call: the clause over the nested function's own Origin of its index is no cause; without that clause, the same record.
    [InlineData("nest", "func f(x: ref{origin a}/i32, one: ref{origin b}/i32, w: ref{static}/i32) -> i32\n    func g(p: ref{a}/i32, q: ref{origin t}/i32) -> i32\n        origin t outlives static\n        return 0\n    return g(one, w)\n", "one: ")]
    [InlineData("nestn", "func f(x: ref{origin a}/i32, one: ref{origin b}/i32, w: ref{static}/i32) -> i32\n    func g(p: ref{a}/i32, q: ref{origin t}/i32) -> i32\n        return 0\n    return g(one, w)\n", "one: ")]
    public void AFitRelatesOnlyTheClauseOfItsOwnOrigin(string form, string body, string records)
    {
        var source = body + Main;
        var found = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{Text(source, x.Span)}: {string.Join(", ", (x.Related ?? []).Select(y => $"{y.Role} {Text(source, y.Span)}"))}");
        Assert.Equal($"{form} {records}", form + " " + string.Join(" | ", found));
    }

    /// <summary>Gets each declaration whose condition O-757 (A) publishes, an I twin that uses it, and the twin's records.</summary>
    public static TheoryData<string, string, string> PublishedConditions => new()
    {
        // H01: a Field.
        { "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    public var item: Hold{a}\n        get\n        set\n    public init(item: Hold{a}) => self.item = item@move\n", UseAtQ("Host"), Unproven + "Option<Host{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // H08: a payload.
        { "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nenum Carry {origin a}\n    One(Hold{a})\n", UseAtQ("Carry"), Unproven + "Option<Carry{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // X2: a second payload.
        { "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nenum Carry {origin a}\n    One(Hold{static}, Hold{a})\n", UseAtQ("Carry"), Unproven + "Option<Carry{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // H10: an associated specification's condition is its conformance's, never Host's (O-820 (B'); SPEC 8.6.1), so forming Host owes
        // nothing; a use of the conformance owes it (ConformanceConditionTest, "a written specification").
        { "contract Source\n    associate Item\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    Self is Source\n    associate Item is Hold{a}\n    public init() => ()\n", UseAtQ("Host"), string.Empty },
        // H12: a base (formerly one record at its clause and one at `base(r)`).
        { "open struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a} : Hold{a}\n    public init(r: ref{a}/i32) : base(r) => ()\n", UseAtQ("Host"), Unproven + "Option<Host{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // H06: a generic argument.
        { "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    public var item: Option<Hold{a}>\n        get\n        set\n    public init(item: Option<Hold{a}>) => self.item = item@move\n", UseAtQ("Host"), Unproven + "Option<Host{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // H07: a layer and the clause at one node.
        { "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    public var item: ref{a}/Hold{a}\n        get\n        set\n    public init(item: ref{a}/Hold{a}) => self.item = item\n", UseAtQ("Host"), Unproven + "Option<Host{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // X3: an inherited slot, formed by a member of Host (Inner is not public).
        { "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    public init() => ()\n    struct Inner\n        public var item: Hold{a}\n            get\n            set\n        public init(item: Hold{a}) => self.item = item@move\n", "    public func use(q: ref/i32) -> i32\n        let u: Option<Host{q}.Inner> = .None\n        return 0\n", Unproven + "Option<Host{q}.Inner>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // X4: a premise of another slot, which the use proves.
        { "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a, origin b}\n    origin b outlives static\n    public var item: Hold{a}\n        get\n        set\n    public init(item: Hold{a}) => self.item = item@move\n", "func use(q: ref/i32) -> i32\n    let u: Option<Host{a: q, b: static}> = .None\n    return 0\n", Unproven + "Option<Host{a: q, b: static}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // H20: Hold declared after Host.
        { "struct Host {origin a}\n    public var item: Hold{a}\n        get\n        set\n    public init(item: Hold{a}) => self.item = item@move\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n", UseAtQ("Host"), Unproven + "Option<Host{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // A1b: an enum Case's projection with no premise.
        { "contract Source\n    associate Item\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    Self is Source\n    associate Item is Hold{a}\n    public init() => ()\nenum E {origin b}\n    One(Host{b}.Item)\n", UseAtQ("E"), Unproven + "Option<E{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // A2e: a Field's initializer (formerly its Body rows' records).
        { "struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nfunc count<T>(o: Option<T>) -> i32 => 0\nstruct Host {origin a}\n    public let n: Option<Hold{a}> = Option<Hold{a}>.None\n    public init() => ()\n", UseAtQ("Host"), Unproven + "Option<Host{q}>: requires q outlives static, which is not proven / relation origin s outlives static" },
        // A Field (BU-26's former row).
        {
            "struct Pair {origin a, origin b}\n    public let x: ref{a}/ref{b}/i32\n    public init(x: ref{a}/ref{b}/i32) => self.x = x\n",
            UseOf("Pair", "ab", string.Empty),
            Unproven + "Option<Pair{a: a0, b: b0}>: requires b0 outlives a0, which is not proven / relation ref{a}/ref{b}/i32"
        },
        // A base's layer (BU-26's former row).
        {
            "open struct B<T>\n    public init() => ()\nstruct D {origin a, origin b} : B<ref{a}/ref{b}/i32>\n    public init() : base() => ()\n",
            UseOf("D", "ab", string.Empty),
            Unproven + "Option<D{a: a0, b: b0}>: requires b0 outlives a0, which is not proven / relation ref{a}/ref{b}/i32"
        },
        // A meet: one record per failing operand.
        {
            "struct Pair {origin a, origin b, origin c}\n    public let x: ref{a}/ref{b and c}/i32\n    public init(x: ref{a}/ref{b and c}/i32) => self.x = x\n",
            UseOf("Pair", "abc", string.Empty),
            Unproven + "Option<Pair{a: a0, b: b0, c: c0}>: requires b0 outlives a0, which is not proven / relation ref{a}/ref{b and c}/i32" + " | " +
            Unproven + "Option<Pair{a: a0, b: b0, c: c0}>: requires c0 outlives a0, which is not proven / relation ref{a}/ref{b and c}/i32"
        },
        // Two layers that form one equal relation are one record (R7-M95 E4d, ruling 45's T2: BindingReport.Condition).
        {
            "struct Host {origin a, origin b}\n    public let item: ref{b}/ref{a}/ref{a}/i32\n    public init(item: ref{b}/ref{a}/ref{a}/i32) => self.item = item\n",
            UseOf("Host", "ab", string.Empty),
            Unproven + "Option<Host{a: a0, b: b0}>: requires a0 outlives b0, which is not proven / relation ref{b}/ref{a}/ref{a}/i32"
        },
        // A payload.
        {
            "enum E {origin a, origin b}\n    One(ref{a}/ref{b}/i32)\n    Two\n",
            UseOf("E", "ab", string.Empty),
            Unproven + "Option<E{a: a0, b: b0}>: requires b0 outlives a0, which is not proven / relation ref{a}/ref{b}/i32"
        },
        // A Field's object reference.
        {
            "open struct Base<T>\n    public init() => ()\nstruct Holder {origin a, origin b}\n    public let item: objref{b}/Base<ref{a}/i32>\n",
            UseOf("Holder", "ab", string.Empty),
            Unproven + "Option<Holder{a: a0, b: b0}>: requires a0 outlives b0, which is not proven / relation objref{b}/Base<ref{a}/i32>"
        },
        // The pair's omitted Origin, a declaration parameter: published, proven where View<ref{t0}/i32> is formed.
        {
            "public struct Box<E>\n    public let item: E\n    public init(item: E) => self.item = item@move\nstruct View<s/T> {origin a}\n    s is ref\n    public let b: ref{a}/Box<s/T>\n",
            "func use(pt: ref{origin t0}/i32, pa: ref{origin a0}/i32) -> i32\n    let h: Option<View<ref{t0}/i32>{a0}> = .None\n    return 0\n",
            Unproven + "Option<View<ref{t0}/i32>{a0}>: requires t0 outlives a0, which is not proven / relation ref{a}/Box<s/T>"
        },
        // AChainThroughAnUnboundOriginIsJudgedBetweenItsFixedEnds' valid twins (each failed form's repair), in its order: the relations
        // their declarations no longer judge.
        {
            Cell + "struct D {origin a, origin b, origin x}\n    origin x outlives a\n    origin a outlives x\n    public let c: (" + Chain + ")\n",
            UseOf("D", "ab", string.Empty, ", x: a0"),
            Unproven + "Option<D{a: a0, b: b0, x: a0}>: requires b0 outlives a0, which is not proven / relation ref{x}/ref{b}/i32"
        },
        {
            Cell + "struct D {origin a, origin b, origin x}\n    origin x outlives a\n    origin a outlives x\n    public let c: (" + Chain + ", i32)\n",
            UseOf("D", "ab", string.Empty, ", x: a0"),
            Unproven + "Option<D{a: a0, b: b0, x: a0}>: requires b0 outlives a0, which is not proven / relation ref{x}/ref{b}/i32"
        },
        {
            Cell + "struct D {origin a, origin c, origin x, origin y}\n    origin x outlives a\n    origin a outlives x\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Hops + ")\n",
            UseOf("D", "ac", string.Empty, ", x: a0, y: a0"),
            Unproven + "Option<D{a: a0, c: c0, x: a0, y: a0}>: requires c0 outlives a0, which is not proven / relation ref{x}/ref{c}/i32"
        },
        {
            Cell + "struct D {origin a, origin c, origin x, origin y}\n    origin x outlives a\n    origin a outlives x\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Hops + ", i32)\n",
            UseOf("D", "ac", string.Empty, ", x: a0, y: a0"),
            Unproven + "Option<D{a: a0, c: c0, x: a0, y: a0}>: requires c0 outlives a0, which is not proven / relation ref{x}/ref{c}/i32"
        },
        {
            Cell + "struct D {origin a, origin b, origin c, origin x}\n    origin b outlives a\n    origin x outlives a\n    origin a outlives x\n    public let f: (C{x}, ref{x}/ref{c}/i32, ref{a}/ref{x and b}/i32)\n",
            UseOf("D", "abc", "    origin b0 outlives a0\n", ", x: a0"),
            Unproven + "Option<D{a: a0, b: b0, c: c0, x: a0}>: requires c0 outlives a0, which is not proven / relation ref{x}/ref{c}/i32"
        },
        {
            Cell + "struct D {origin a, origin b, origin x}\n    origin x outlives static\n    origin static outlives x\n    public let f: (C{x}, ref{a}/ref{x and b}/i32, i32)\n",
            UseOf("D", "ab", string.Empty),
            Unproven + "Option<D{a: a0, b: b0}>: requires b0 outlives a0, which is not proven / relation ref{a}/ref{x and b}/i32"
        },
        {
            Cell + "struct D {origin a, origin c, origin k, origin x}\n    origin k outlives a\n    origin x outlives a\n    origin a outlives x\n    public let f: (" + Shared + ")\n",
            UseOf("D", "ack", "    origin k0 outlives a0\n"),
            Unproven + "Option<D{a: a0, c: c0, k: k0}>: requires c0 outlives (a0 and k0), which is not proven / relation ref{x and k}/ref{c}/i32"
        },
        {
            Cell + "struct D {origin a, origin c, origin k, origin x}\n    origin k outlives a\n    origin x outlives a\n    origin a outlives x\n    public let f: (" + Shared + ", i32)\n",
            UseOf("D", "ack", "    origin k0 outlives a0\n"),
            Unproven + "Option<D{a: a0, c: c0, k: k0}>: requires c0 outlives (a0 and k0), which is not proven / relation ref{x and k}/ref{c}/i32"
        },
        {
            Cell + "struct D {origin a, origin k, origin x}\n    origin x outlives a\n    origin a outlives x\n    public let c: (ref{a}/ref{a and k}/C{x}, i32)\n",
            UseOf("D", "ak", string.Empty),
            Unproven + "Option<D{a: a0, k: k0}>: requires k0 outlives a0, which is not proven / relation ref{a}/ref{a and k}/C{x}"
        },
        {
            Cell + "struct D {origin a, origin b, origin k, origin x}\n    origin x outlives a\n    origin a outlives x\n    public let c: (" + Chain + ", ref{x}/ref{k}/i32, i32)\n",
            UseOf("D", "abk", string.Empty, ", x: a0"),
            Unproven + "Option<D{a: a0, b: b0, k: k0, x: a0}>: requires b0 outlives a0, which is not proven / relation ref{x}/ref{b}/i32" + " | " +
            Unproven + "Option<D{a: a0, b: b0, k: k0, x: a0}>: requires k0 outlives a0, which is not proven / relation ref{x}/ref{k}/i32"
        },
        {
            Cell + "struct D {origin a, origin b, origin x, origin y}\n    origin b outlives a\n    origin x outlives a\n    origin a outlives x\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Cycle + ")\n",
            UseOf("D", "ab", "    origin b0 outlives a0\n"),
            Unproven + "Option<D{a: a0, b: b0}>: requires a0 outlives b0, which is not proven / relation ref{b}/ref{y}/i32"
        },
        {
            Cell + "struct D {origin a, origin b, origin x, origin y}\n    origin x outlives a\n    origin a outlives x\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Cycle + ")\n",
            UseOf("D", "ab", string.Empty, ", x: a0, y: a0"),
            Unproven + "Option<D{a: a0, b: b0, x: a0, y: a0}>: requires b0 outlives a0, which is not proven / relation ref{x}/ref{b}/i32" + " | " +
            Unproven + "Option<D{a: a0, b: b0, x: a0, y: a0}>: requires a0 outlives b0, which is not proven / relation ref{b}/ref{y}/i32"
        },
        {
            Cell + "struct D {origin a, origin b, origin x, origin y}\n    origin x outlives a\n    origin a outlives x\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Paths + ")\n",
            UseOf("D", "ab", string.Empty, ", x: a0, y: a0"),
            Unproven + "Option<D{a: a0, b: b0, x: a0, y: a0}>: requires b0 outlives a0, which is not proven / relation ref{x}/ref{b}/i32"
        },
        {
            Cell + "struct D<s/T> {origin a, origin b, origin x, origin y}\n    s is owner or ref\n    T is Copy\n    origin x outlives a\n    origin a outlives x\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Nested + ")\n",
            UseOf("D<i32>", "ab", string.Empty, ", x: a0, y: a0"),
            Unproven + "Option<D<i32>{a: a0, b: b0, x: a0, y: a0}>: requires b0 outlives a0, which is not proven / relation ref{x}/ref{b}/i32"
        },
        {
            Cell + "struct D<s/T> {origin a, origin b, origin x}\n    s is owner or ref\n    T is Copy\n    origin x outlives a\n    origin a outlives x\n    public let c: (ref{a}/C{x}, ref{x}/s{b}/T, i32)\n",
            UseOf("D<ref/i32>", "ab", string.Empty, ", x: a0"),
            Unproven + "Option<D<ref/i32>{a: a0, b: b0, x: a0}>: requires b0 outlives a0, which is not proven / relation ref{x}/s{b}/T"
        },
        {
            Cell + "struct D {origin a, origin b, origin x}\n    origin x outlives a\n    origin a outlives x\n    public let c: (ref{a}/C{x}, i32)\n    public let d: ref{a}/ref{b}/i32\n",
            UseOf("D", "ab", string.Empty),
            Unproven + "Option<D{a: a0, b: b0}>: requires b0 outlives a0, which is not proven / relation ref{a}/ref{b}/i32"
        },
    };

    // SPEC 15.3.3, 15.2.2, 15.3.4, 15.6.1 (hold-b's valid counterparts): a written Type whose clause the enclosing declaration's premises
    // entail, through a chain included, forms no row; a Function Type's input is its callee's premise, and a computed header its
    // getter's result. A function's Constraint clause Type (G1485) is entailed by the function's own relation, a parameter's or the
    // result's Type (R1, R2, R3), and forms no row for a Type declaring no relation.
    [Theory]
    [InlineData("struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    origin a outlives static\n    public var item: Hold{a}\n        get\n        set\n    public init(item: Hold{a}) => self.item = item@move\n")] // H02
    [InlineData("struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a, origin b}\n    origin a outlives b\n    origin b outlives static\n    public var item: Hold{a}\n        get\n        set\n    public init(item: Hold{a}) => self.item = item@move\n")] // V2
    [InlineData("struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nenum Carry {origin a}\n    origin a outlives static\n    One(Hold{a})\n")] // H09
    [InlineData("open struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a} : Hold{a}\n    origin a outlives static\n    public init(r: ref{a}/i32) : base(r) => ()\n")] // H12v
    [InlineData("contract Keep<T>\n    func size(self: ref/Self) -> i32\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    origin a outlives static\n    Self is Keep<Hold{a}>\n    public init() => ()\n    public func size(self: ref/Self) -> i32 => 0\n")] // H13v
    [InlineData("contract Source\n    associate Item\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    origin a outlives static\n    Self is Source\n    associate Item is Hold{a}\n    public init() => ()\n")] // H10v
    [InlineData("struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    public let take: (Hold{a}) -> ()\n    public init(take: (Hold{a}) -> ()) => self.take = take@move\n")] // V1
    [InlineData("struct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    public let r: ref{a}/i32\n    public computed item: Hold{a}\n        get() -> Hold{a} => Hold.init(self.r)\n    public init(r: ref{a}/i32) => self.r = r\n")] // V3
    [InlineData("struct T {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc k(q: ref/i32) -> i32\n    origin q outlives static\n    let c = func [] (g: () -> T{q}) -> i32 => 0\n    return 0\n")] // V4
    [InlineData("struct T {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc k(q: ref/i32) -> i32\n    origin q outlives static\n    func inner(g: () -> T{q}) -> i32 => 0\n    return 0\n")] // V5
    [InlineData("enum E {origin a}\n    origin a outlives static\n    One(ref{a}/i32)\nfunc take(e: E{origin b}) -> () => ()\nfunc bad(r: ref/i32) -> ()\n    origin r outlives static\n    take(E.One(r))\n")] // H24p
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc g<T>(p: ref/i32, t: T) -> i32\n    T is S{p}\n    origin p outlives static\n    return 0\n")] // G1485 clfdv
    [InlineData("struct R {origin a}\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc g<T>(p: ref/i32, t: T) -> i32\n    T is R{p}\n    return 0\n")] // G1485 clfdr
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc g<T>(p: ref/i32, s: S{p}, t: T) -> i32\n    T is S{p}\n    return 0\n")] // G1485 rvpv
    [InlineData("struct S {origin a}\n    origin a outlives static\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nfunc g<T>(p: ref/i32, t: T) -> S{p}\n    T is S{p}\n    return S.init(x: p)\n")] // G1485 rvrv
    public void ADeclarationsWrittenTypeItsPremisesEntailIsValid(string body) => Assert.Empty(DiagnosticCorpus.Check(body + Main).Diagnostics);

    // SPEC 23.1.2 (DECISIONS BU-26): a declaration's failed relation is an independent record beside a body's failed fit, and a declared
    // relation whose end its declaration left unbound rests on that end's MissingOriginBinding_Kd alone. The body's fit is A5's one record
    // at `r` (R7-O1 H; its twin at `return r`, R6-check H5, R4-M108, H3b T50, went with Binding's record there). Pair's Field relation is
    // its published formation (O-757 (A); o757 ruling 9.1), so the failure is its use's, at `Option<Pair{a: a0, b: b0}>`.
    [Fact]
    public void ADeclarationsRelationStaysIndependentOfOtherRecords()
    {
        var source = "struct Pair {origin a, origin b}\n    public let x: ref{a}/ref{b}/i32\n    public init(x: ref{a}/ref{b}/i32) => self.x = x\n" +
            UseOf("Pair", "ab", string.Empty) + Bad + Main;
        Assert.Equal(
            [(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<Pair{a: a0, b: b0}>"), (nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "r")],
            DiagnosticCorpus.Check(source).Diagnostics.Select(x => (x.Code, Text(source, x.Span))));

        var unbound = "struct V<T> {origin source}\n    public let item: ref{source}/T\nstruct S {origin a}\n    public let item: ref{a}/V<i32>\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(unbound).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.MissingOriginBinding_Kd), "V<i32>"), (error.Code, Text(unbound, error.Span)));
    }

    // SPEC 15.6.1, 23.1.2 (R7-M95 E4d, ruling 45's C1 and P7): a failure copied onto another node is that node's own, never the Origin
    // relation's, which stays one record at its occurrence: a signature-less setter's input (Binding.Properties) and an invalid
    // conformance's Type (Binding.ConstraintValidation). A base's clause is judged once, where the derived Type is used (SPEC 15.3.3, 15.6.1).
    // A Field's relation is its Type's published formation (O-757 (A); o757 ruling 9.1), so the first two rows' record is at Host's use. A
    // conformance argument's is its conformance's column (O-833 (A), O-820 (B'); SPEC 8.6.1), owed only at a use, which no failed path
    // has: the last row has none (formerly at `Keep<Hold{a}>`, a record SPEC does not give), so it no longer covers this rule for an
    // invalid conformance's Type and stays only as the witness of that counted loss (DECISIONS Q13).
    [Theory]
    [InlineData("struct Host {origin a, origin b}\n    public var item: (Missing, ref{b}/ref{a}/i32)\n        get\n        set => storage = value\n    public init() => ()\n" + UseHostAB, "MissingSyntax_Kd UninitializedPlace_Kd UnprovenOriginRelation_Kd UnresolvedBinding_Kd", "Option<Host{a: a0, b: b0}>")]
    [InlineData("contract Keep : Missing\n    func size(self: ref/Self) -> i32\nstruct Host {origin a, origin b}\n    Self is Keep\n    public let item: ref{b}/ref{a}/i32\n    public init(item: ref{b}/ref{a}/i32) => self.item = item\n" + UseHostAB, "UnprovenOriginRelation_Kd UnresolvedBinding_Kd", "Option<Host{a: a0, b: b0}>")]
    [InlineData("open struct B {origin a, origin b}\n    origin a outlives b\n    public let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\nstruct D {origin c, origin d} : B{a: c, b: d}\n    public init(x: ref{c}/i32) : base(x) => ()\nfunc use(p: ref/i32, q: ref/i32) -> i32\n    let h: Option<D{c: p, d: q}> = .None\n    return 0\n", "UnprovenOriginRelation_Kd", "Option<D{c: p, d: q}>")]
    [InlineData("contract Keep<T>\n    func get(self: ref/Self) -> Missing\nstruct Hold {origin s}\n    origin s outlives static\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\nstruct Host {origin a}\n    Self is Keep<Hold{a}>\n    public init() => ()\n", "MissingContractImplementation_Kd UnresolvedBinding_Kd", "")]
    public void ADeclarationsRelationIsOneRecordBesideACopiedFailure(string body, string codes, string occurrence)
    {
        var source = body + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal(codes, string.Join(" ", errors.Select(static x => x.Code).Order(StringComparer.Ordinal)));
        var relations = errors.Where(static x => x.Code == nameof(DiagnosticCode.UnprovenOriginRelation_Kd)).Select(x => Text(source, x.Span));
        Assert.Equal(occurrence.Length == 0 ? [] : [occurrence], relations);
    }

    // Finite region bounds keep the actual Loan through annotations, scope exits and shared views of exclusive inputs.
    [Theory]
    [InlineData("struct H {origin s}\n    public let item: ref{s}/string\n    public init(item: ref{s}/string) => self.item = item\nfunc eat(n: string) -> () => ()\nfunc peek(n: ref/string) -> () => ()\nfunc f() -> ()\n    let v = \"v\"\n    let h = H.init(v@ref)\n    let w = \"w\"\n    let r: ref{h.s}/string = w@ref\n    eat(w@move)\n    peek(r)\n", "w")]
    // A5 records w's destruction at its declaration (R6-check H5, DECISIONS R5-M185; H3b T44: formerly the `if` block's body) and
    // relates `keep`, whose next use lies past the block, at its declaration (the U-T2 amendment of DECISIONS R4-M57; DIAGNOSTICS A6).
    [InlineData("struct H {origin s}\n    public let item: ref{s}/i32\n    public init(item: ref{s}/i32) => self.item = item\nfunc f() -> ()\n    let v = 7\n    let h = H.init(v@ref)\n    var keep = h.item\n    if true\n        let w = 9\n        let r: ref{h.s}/i32 = w@ref\n        keep = r\n    Console.writeLine(\"\\(keep@follow)\")\n", "let w = 9")]
    [InlineData("func f() -> ()\n    var x: i32 = 4\n    var y: i32 = 6\n    let r: ref/i32 = x@ref\n    let s: ref{r}/i32 = y@ref\n    y = 7\n    Console.writeLine(\"\\(s@follow) \\(r@follow)\")\n", "y = 7")]
    // A fixed input over a local Borrow also loses the input's Loan: the write through `x` was accepted while `h` lived. A5 records the
    // write at its statement (R6-check H5, DECISIONS R5-M185; H3b T44: formerly at `x`).
    [InlineData("func g(x: uniq/i32) -> i32\n    let local: i32 = 1\n    let r = local@ref\n    let h: ref{r}/i32 = x@follow@ref\n    x@follow = 5\n    return h@follow\n", "x@follow = 5")]
    public void AChainBetweenBodyOriginsRetainsTheSourceLoan(string body, string at)
    {
        var source = body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), error.Code);
        Assert.Equal(at, Text(source, error.Span));
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Contains(error.Related!, static x => x.Role == "loan");
    }

    // SPEC 15.4.4: the local's initializer completes its omitted Origin before a later anonymous header reads it.
    // Eager declaration-header binding used to retain the unresolved local slot and report UnsupportedOwnership.
    [Fact]
    public void AnAnnotatedLocalOriginCompletesBeforeTheClosureHeader()
    {
        var source = "public func main() -> ()\n    let x: i32 = 4\n    let r: ref/i32 = x@ref\n    let f = func (n: ref{r}/i32) -> i32 => n@follow\n    require f(x@ref) == 4 else => $abort(\"v5\")\n";
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Empty(errors);
        ScalarEmissionTest.EmitFixture("ClosureCompletedLocalOrigin", source, string.Empty);
    }

    [Fact]
    public void ACompletedLocalOriginStillKeepsTheArgumentLoan()
    {
        const string Source = "func change(n: uniq/i32) -> i32\n    n@follow = 7\n    return 0\npublic func main() -> ()\n    var x: i32 = 4\n    let r: ref/i32 = x@ref\n    let f = func (n: ref{r}/i32, ignored: i32) -> i32 => n@follow\n    let value = f(x@ref, change(x@uniq))\n";
        var error = Assert.Single(DiagnosticCorpus.Check(Source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.CallActivationConflict_Kd), error.Code);
    }

    // SPEC 7.7.1, 15.6.1: an anonymous function has no origin clauses, so only an Origin written on its input bounds that input. The
    // capture's slot is written `{x}` (PLAN G492-a (ii)): unwritten it is the `let` local's own region and `start = n` is Unknown
    // beside this record (InputDependentValueCallTest.AFixedInputIsNoPerCallInput's SwapOmitted rows).
    [Fact]
    public void AnAnonymousInputIsBoundByItsWrittenOrigin()
    {
        var source = "func use(x: ref/i32) -> ref{x}/i32\n    let start: ref{x}/i32 = x\n    var inner = func [var start] (n: ref{x}/i32) -> ref{x}/i32\n" +
            "        let old = start\n        start = n\n        return old\n    var outer = func [var inner] (a: ref/i32) -> i32\n        let got = inner(a)\n" +
            "        return got@follow\n    return inner(x)\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "a"), (error.Code, Text(source, error.Span)));
    }

    // DIAGNOSTICS.md rule 1: a failed relation leaves the Loan checks of the same body to proceed without it, so an independent Loan
    // conflict stays visible beside it. A5 records the local annotation's fit at its initializer (H11b D5, R7-O1 H; R6-check H5 had it
    // at the declaration).
    [Fact]
    public void AnIndependentLoanConflictStaysVisible()
    {
        var source = "func bad(x: ref/i32, y: ref/i32) -> i32\n    var n: i32 = 1\n    let s = n@ref\n    n = 2\n    Console.writeLine(\"\\(s@follow)\")\n    let r: ref{x}/i32 = y\n    return r@follow\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal([nameof(DiagnosticCode.ComparisonLoanConflict_Kd), nameof(DiagnosticCode.UnprovenOriginRelation_Kd)], errors.Select(static x => x.Code));
        Assert.Equal(("n = 2", "y"), (Text(source, errors[0].Span), Text(source, errors[1].Span)));
    }

    // SPEC 13.5.6, 3.6: a Borrow of a Slice handle Loans the handle's storage: a `var` handle reassigned, or a call's temporary
    // ending, while the Borrow is live conflicts; A5 records a temporary's end at the temporary (R6-check H5, DECISIONS R5-M185; H3b T44:
    // formerly at its statement).
    [Theory]
    [InlineData("func f(a: Slice<i32>{origin s}, b: Slice<i32>{s}) -> i32\n    var values = a\n    let h = values@ref\n    values = b\n    return h@follow[0]\n", "values = b")]
    [InlineData(Make + "func f(values: Slice<i32>{origin s}) -> i32\n    let r = make(values)@ref\n    return r@follow[0]\n", "make(values)")]
    public void ABorrowOfASliceHandleLoansItsStorage(string body, string at)
    {
        var source = body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.ComparisonLoanConflict_Kd), at), (error.Code, Text(source, error.Span)));
    }

    // SPEC 23.3: the console names the borrow and relates it, the language server sends the record with its related location,
    // and the JSON form carries the display kind beside each Origin value. A5's record at `r` is the one (R7-O1 H; its twin at `return r`,
    // R6-check H5, R4-M108, H3b T50, went with Binding's record there).
    [Fact]
    public void EveryOutputCarriesTheOriginDisplay()
    {
        var output = DiagnosticCorpus.Check(Bad + Main);
        Assert.Equal(["r"], output.Diagnostics.Select(static x => Text(Bad + Main, x.Span)));
        var record = output.Diagnostics[0];
        var result = new DiagnosticResult(output.Diagnostics, output.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("UnsatisfiedOriginRelation_Kd", console.Text, StringComparison.Ordinal);
        Assert.Contains("requires the borrow local@ref outlives x, which is false", console.Text, StringComparison.Ordinal);
        Assert.Contains(" = origin: ", console.Text, StringComparison.Ordinal);

        var identity = SourceIdentity.FromPath(output.Sources[record.Source].Path);
        var plain = WorkspaceCheck.Place(output, [identity], identity, false)[identity];
        Assert.Equal(output.Diagnostics.Select(static x => (x.Code, x.Display!.Range)), plain.Select(static x => (x.Code, (SourceRange?)x.Range)));
        Assert.All(plain, static x => Assert.Null(x.RelatedInformation));
        var related = WorkspaceCheck.Place(output, [identity], identity, true)[identity];
        Assert.Equal(
            output.Diagnostics.Select(static x => string.Join(", ", x.Related!.Select(static y => y.Range))),
            related.Select(static x => string.Join(", ", x.RelatedInformation!.Select(static y => y.Location.Range))));

        var json = JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("{\"name\":\"longer\",\"kind\":\"Origin\",\"value\":\"local@ref\",\"elided\":false,\"origin\":\"borrow\"}", json, StringComparison.Ordinal);
        Assert.Contains("{\"name\":\"shorter\",\"kind\":\"Origin\",\"value\":\"x\",\"elided\":false,\"origin\":\"expression\"}", json, StringComparison.Ordinal);
        Assert.Contains("{\"name\":\"relation\",\"kind\":\"Text\",\"value\":\"outlives\",\"elided\":false}", json, StringComparison.Ordinal);
        Assert.Equal(result, JsonSerializer.Deserialize(json, DiagnosticJsonContext.Default.DiagnosticResult));
    }

    // A use that forms `type` at an input Origin q that nothing relates.
    private static string UseAtQ(string type) => $"func use(q: ref/i32) -> i32\n    let u: Option<{type}{{q}}> = .None\n    return 0\n";

    // A use that forms `type` with each slot of `slots` bound to an input Origin of its own (`a` to a0), under `premises`; `rest` binds its other slots.
    private static string UseOf(string type, string slots, string premises, string rest = "")
        => $"func use({string.Join(", ", slots.Select(static x => $"p{x}: ref{{origin {x}0}}/i32"))}) -> i32\n{premises}    let h: Option<{type}{{{string.Join(", ", slots.Select(static x => $"{x}: {x}0"))}{rest}}}> = .None\n    return 0\n";

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;

    // An Origin-only failure's category by its code and its fit's Reason: the relation, its two Origin ends, the source and the destination.
    private static void AssertFitReason(CheckDiagnostic error)
    {
        Assert.Equal(error.Code == nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) ? DiagnosticCategory.Language : DiagnosticCategory.Proof, error.Category);
        var reason = error.Reason!;
        Assert.Equal(["relation", "longer", "shorter", "source", "destination"], reason.Select(static x => x.Name));
        Assert.Equal(("outlives", "fit"), (reason[0].Value, reason[3].Value));
        Assert.All(reason[1..3], static x => Assert.Equal(DiagnosticValueKind.Origin, x.Kind));
        Assert.All(reason.Where(static x => x.Kind != DiagnosticValueKind.Origin), static x => Assert.Null(x.Origin));
    }

    // A relation record as its primary, label, longer end (display kind and value) and related roles.
    private static string Relation(string source, CheckDiagnostic error)
        => $"{Text(source, error.Span)}: {error.Label}; {error.Reason![1].Origin} {error.Reason[1].Value}; " +
            (error.Related is null ? "none" : string.Join(", ", error.Related.Select(x => $"{x.Role} {Text(source, x.Span)}")));
}
