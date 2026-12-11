// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.3.2: a struct or enum declares its own Origin slots in its header alone. A storage name that no declaration matches,
// and a projection of a slot its Type does not declare, are each reported once at the name, relating the header.
public class DeclaredOriginSlotTest
{
    // SPEC 15.3.5 (O-541 (i); PLAN G1466): Reader stores its Type argument only in a stored Function Type's signature and Marker stores
    // it nowhere; P stores its pair's target T (SPEC 8.1.1).
    internal const string Reader = "struct Reader<T>\n    let call: (T) -> i32\n";

    internal const string Marker = "struct Marker<T>\n    let count: i32\n";

    internal const string PairTarget = "struct P<s/T>\n    s is ref or uniq\n    let x: Option<T>\n";

    private const string Main = "public func main() => ()\n";

    private const string SlotW = "struct W {s}\n    public var items: Array<ref/i32 during s>\n    public init(items: Array<ref/i32 during s>) => self.items = items@move\n";

    private const string Item = "contract C\n    associate Item(a) is i32\nstruct S\n    Self is C\n";

    // A slot a Field keeps beside a signature's `uniq` layer.
    private const string Mixed = "struct Mixed {m}\n    let keep: ref/i32 during m\n    let call: (uniq/i32 during m) -> i32\n";

    // Q stores its pair's target only in a signature; Cell stores a `uniq` Field.
    private const string PairSignature = "struct Q<s/T>\n    s is ref or uniq\n    let call: (T) -> i32\n";

    private const string Cell = "struct Cell {c}\n    let r: uniq/i32 during c\n";

    // SPEC 8.1.1, 8.1.2 (G1466b): Whole stores its pair's original unannotated, so a pair argument's outer Origin with it.
    private const string Whole = "struct Whole<s/T>\n    s is owner or uniq\n    let item: s/T\n";

    [Theory]
    [InlineData("public struct View<T> {source}\n    private let data: ref/T during buffer\n", "buffer", "header", "{source}")]
    [InlineData("struct Pair {source}\n    let first: ref/i32 during source\n    let second: ref/i32 during souce\n", "souce", "header", "{source}")]
    [InlineData("struct Holder<T>\n    let value: ref/T during source\n", "source", "type", "Holder")]
    [InlineData("struct Outer<T> {source}\n    struct Inner\n        let value: ref/T during sauce\n", "sauce", "type", "Inner")]
    [InlineData("enum Choice<T> {source}\n    Some(ref/T during sorce)\n    None\n", "sorce", "header", "{source}")]
    public void AnUndeclaredStorageNameIsReportedOnceAtTheName(string declarations, string name, string role, string related)
    {
        var source = declarations + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.MissingOriginBinding_Kd), error.Code);
        Assert.Equal(name, Text(source, error.Span));
        Assert.Equal($"{name} is not a declared Origin slot", error.Label);
        Assert.Contains("declares its own Origin slots only in its header", error.Note);
        var location = Assert.Single(error.Related!);
        Assert.Equal(role, location.Role);
        Assert.Equal(related, Text(source, location.Span));
    }

    // SPEC 11.6: `during self` in storage is explained by the storage rule, not as an undeclared slot.
    [Fact]
    public void SelfInStorageKeepsTheStorageRule()
    {
        var source = "struct Selfish\n    let value: ref/i32 during self\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.MissingOriginBinding_Kd), error.Code);
        Assert.Equal("self is not a storage Origin", error.Label);
        Assert.Contains("SPEC 11.6", error.Note);
    }

    // A name of another role keeps its role error rather than the undeclared-slot record.
    [Fact]
    public void AFieldLocalSetUsedAsAScalarKeepsItsRoleError()
    {
        var source = "struct View<T> {source}\n    public let value: ref/T during source\nstruct Wrapper<T> {source}\n    let pair: (View<T>{inner}, ref/T during inner)\n        origin inner.source == source\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.InvalidOriginBinding_Kd), error.Code);
        Assert.Null(error.Label);
    }

    [Fact]
    public void ValidHeadersAndNestedTypesAreAccepted()
    {
        var source = "public struct View<T> {source}\n    private let data: ref/T during source\nstruct Outer<T> {source}\n    struct Inner\n        let value: ref/T during source\n" +
            "enum Choice<T> {source}\n    Some(ref/T during source)\n    None\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);

        // The projection of a declared slot binds (its ownership is checked by the projection tests).
        var c = MinimalEmissionTest.Analyze("public struct View<T> {source}\n    private let data: ref/T during source\nfunc forward<T>(value: View<T>) -> View<T>{result}\n    origin result.source == value.source\n    return value@move\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.2: after a slot is renamed, each projection of the old name is one record at the slot name, and the mismatch of
    // identically spelled Types that follows from it is not reported as an independent problem. The failed clause fails only itself
    // (SPEC 15.3.3, 23.1.2; H11b-0 B1), so `forward`'s body is checked: `return value`'s transfer, which the repaired twin
    // (`result.buffer == value.buffer`) reports too, is independent; the unbound result slot, which no bound Origin of the clause names, is
    // a dependent reported (Q13, counted).
    [Fact]
    public void AProjectionOfAnAbsentSlotIsReportedOncePerProjection()
    {
        var source = "public struct Renamed<T> {buffer}\n    private let data: ref/T during buffer\nfunc forward<T>(value: Renamed<T>) -> Renamed<T>{result}\n    origin result.source == value.source\n    return value\n" + Main;
        var records = DiagnosticCorpus.Check(source).Diagnostics;
        var errors = records.Where(static x => x.Code == nameof(DiagnosticCode.InvalidOriginBinding_Kd)).ToArray();
        Assert.Equal(
            [$"{nameof(DiagnosticCode.MissingOriginBinding_Kd)} Renamed<T>{{result}}", $"{nameof(DiagnosticCode.TransferRequired_Kd)} value"],
            records.Where(static x => x.Code != nameof(DiagnosticCode.InvalidOriginBinding_Kd)).Select(x => $"{x.Code} {Text(source, x.Span)}").Order(StringComparer.Ordinal));
        Assert.Equal(2, errors.Length);
        Assert.All(errors, error =>
        {
            Assert.Equal(nameof(DiagnosticCode.InvalidOriginBinding_Kd), error.Code);
            Assert.Equal("source", Text(source, error.Span));
            Assert.Equal("Renamed has no Origin slot source", error.Label);
            Assert.Equal("The Origin slots of Renamed are buffer", error.Note);
            var header = Assert.Single(error.Related!);
            Assert.Equal(("header", "{buffer}"), (header.Role, Text(source, header.Span)));
        });
        Assert.NotEqual(errors[0].Span, errors[1].Span);
    }

    // An independent failure in the same function stays visible.
    [Fact]
    public void AnIndependentMismatchBesideAnAbsentSlotIsReported()
    {
        var source = "public struct Renamed<T> {buffer}\n    private let data: ref/T during buffer\nfunc wrong<T>(value: Renamed<T>) -> Renamed<T>{result}\n    origin result.buffer == value.sorce\n    return 1\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal([nameof(DiagnosticCode.InvalidOriginBinding_Kd), nameof(DiagnosticCode.TypeMismatch_Kd)], errors.Select(static x => x.Code).ToArray());
    }

    // SPEC 23.1.2, 15.3.1 (PLAN G312): a parenthesis or meet whose operand failed, and an associated Type application whose Origin
    // argument failed, rest on that operand, so a written Origin reports each cause once, at the operand: a non-borrow name, an absent
    // slot (also nested, and in a clause) and a missing Name; a meet whose two operands fail keeps both records, and the valid twins bind.
    // A parenthesized set projection of a body local (x.s) names the local's region, so put's store of its own input is the relation's
    // record at `v` (SPEC 15.3.4, 15.6.5; R7-O3 O3-A removed BU-56's located Unsupported_Kd there, Q13).
    [Theory]
    [InlineData("func f(a: ref/i32, n: i32, b: ref/i32 during (n and a)) => ()", "InvalidOriginBinding_Kd: n")]
    [InlineData(SlotW + "func f(w: ref/W, b: ref/i32 during (w.zz)) => ()", "InvalidOriginBinding_Kd: zz")]
    [InlineData(SlotW + "func f(w: ref/W, b: ref/i32 during ((w.zz))) => ()", "InvalidOriginBinding_Kd: zz")]
    [InlineData(SlotW + "func f(a: ref/i32, w: ref/W, b: ref/i32 during (w.zz and a)) => ()", "InvalidOriginBinding_Kd: zz")]
    [InlineData(SlotW + "func f(a: ref/i32, w: ref/W)\n    origin (w.zz) outlives a\n    ()", "InvalidOriginBinding_Kd: zz")]
    [InlineData(
        SlotW + "func leak(a: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(a)\n    var w: W{x} = W.init(items: arr@move)\n" +
            "    func put(slot: uniq/Array<ref/i32 during (x.s)>, v: ref/i32) => slot@follow.append(v)\n    return 0",
        "UnprovenOriginRelation_Kd: v")]
    [InlineData(SlotW + "func f(n: i32, w: ref/W, b: ref/i32 during (n and w.zz)) => ()", "InvalidOriginBinding_Kd: n", "InvalidOriginBinding_Kd: zz")]
    [InlineData(Item + "func f(x: ref/i32 during source) -> S.Item((missing)) => 42", "MissingOriginBinding_Kd: missing")]
    [InlineData(SlotW + "func f(a: ref/i32, w: ref/W, b: ref/i32 during ((a and w.s))) => ()")]
    [InlineData(Item + "func f(x: ref/i32 during source) -> S.Item((source)) => 42")]
    public void AWrittenOriginReportsEachCauseOnceAtItsOperand(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // A warm rebind of those parents reuses the prerequisite storage.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ParentsRestingOnAFailedOperandRebindWithoutAllocating()
    {
        var c = MinimalEmissionTest.Analyze(SlotW + Item + "func f(n: i32, w: ref/W, b: ref/i32 during ((n and w.zz))) -> S.Item((missing)) => 42\n" + Main);
        var invalid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Bind();
            invalid &= !c.Binding.Result.IsComplete;
        }));
        Assert.True(invalid);
    }

    // SPEC 23.1.2, 15.3.5 (DECISIONS BU-44): a slot's record claims its failure only in the Semantics cases it holds in: a `uniq` slot
    // bound to `static` in the union of each open binder's `uniq` cases; a binder failing in all its cases, and a concrete instance, name
    // none, as the concrete twin's record does. (A raw layer's Phantom slot, the other such record, went with raw C C1b-2b: S1-h44, h45.)
    [Theory]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "func g(r: uniq/i32) -> Holder<uniq/i32 during r> during static => $abort(\"u\")", "static cannot supply uniq for Origin slot a")]
    [InlineData(
        PairAnnotationBindingTest.HolderOwnerUniq + "func g<q/U>(x: q/U) -> Holder<q/U> during static\n    q is owner or uniq\n    $abort(\"u\")",
        "static cannot supply uniq for Origin slot a in the Semantics case q = uniq")]
    [InlineData(
        "struct M<s/T, t/U> {a}\n    s is owner or uniq\n    t is owner or uniq\n    let x: s/T during a\n    let y: t/U during a\n" +
        "func g<q/U, p/V>(x: q/U, y: p/V) -> M<q/U, p/V> during static\n    q is owner or uniq\n    p is owner or uniq\n    $abort(\"u\")",
        "static cannot supply uniq for Origin slot a in the Semantics cases q = uniq; p = uniq")]
    public void AConditionalSlotsRecordNamesItsCase(string declarations, string label)
        => Assert.Equal(label, Assert.Single(DiagnosticCorpus.Check(declarations + "\n" + Main).Diagnostics).Label);

    // SPEC 15.2.4, 15.3.5, 15.4.2 (PLAN G1456): a stored Function Type's `uniq` layer is no use of its slot, so `static` supplies a slot
    // only such a layer states (Sink) or a `ref` Field keeps beside it (Mixed). So it does a slot only a Type argument states that its
    // declaration stores in a signature or nowhere, a pair's target included (O-541 (i); PLAN G1466), and not one the declaration also
    // stores (the slot's strongest reach), a pair's stored target or an owning iterator's element. So it does a pair argument's outer
    // Origin that its declaration stores only as the target (P; SPEC 8.1.1, 8.1.2; G1466b), and not one stored whole (Whole).
    [Theory]
    [InlineData("struct Sink {s}\n    let call: (uniq/i32 during s) -> i32\nfunc f(x: Sink during static) => ()", null)]
    [InlineData(Mixed + "func f(x: Mixed during static) => ()", null)]
    [InlineData(Reader + "struct Feed2 {f}\n    let reader: Reader<uniq/i32 during f>\nfunc keep(x: Feed2 during static) => ()", null)]
    [InlineData(Marker + "struct Tagged2 {a}\n    let marker: Marker<uniq/i32 during a>\nfunc keep(x: Tagged2 during static) => ()", null)]
    [InlineData(Cell + PairSignature + "struct U2 {a}\n    let q: Q<ref/(Cell during a) during a>\nfunc keep(x: U2 during static) => ()", null)]
    [InlineData(Reader + "    let value: T\nstruct Feed2 {f}\n    let reader: Reader<uniq/i32 during f>\nfunc keep(x: Feed2 during static) => ()", "f")]
    [InlineData(Marker + "    let value: T\nstruct Tagged2 {a}\n    let marker: Marker<uniq/i32 during a>\nfunc keep(x: Tagged2 during static) => ()", "a")]
    [InlineData(Cell + PairTarget + "struct U2 {a}\n    let p: P<ref/(Cell during a) during a>\nfunc keep(x: U2 during static) => ()", "a")]
    [InlineData("struct Keep2 {a}\n    let it: DictionaryOwningIterator<i32, uniq/i32 during a>\nfunc keep(x: Keep2 during static) => ()", "a")]
    [InlineData("struct Keep3 {a}\n    let it: FixedArrayOwningIterator<uniq/i32 during a, [2 of uniq/i32 during a]>\nfunc keep(x: Keep3 during static) => ()", "a")]
    [InlineData(PairTarget + "struct User {r}\n    let p: P<uniq/i32 during r>\nfunc keep(x: User during static) => ()", null)]
    [InlineData(Whole + "struct User {r}\n    let h: Whole<uniq/i32 during r>\nfunc keep(x: User during static) => ()", "r")]
    public void StaticSuppliesASlotOnlyASignatureMakesUniq(string declarations, string? slot)
        => Assert.Equal(
            slot is null ? [] : [$"{nameof(DiagnosticCode.InvalidOriginBinding_Kd)}: static cannot supply uniq for Origin slot {slot}"],
            DiagnosticCorpus.Check(declarations + "\n" + Main).Diagnostics.Select(static x => $"{x.Code}: {x.Label}"));

    // SPEC 15.3.5, 15:393, 03:102 (R7-P7b-3): a declaration's slot variance reads its Field Closures as stored Function Types, a call
    // signature being a variance position and no use: a slot only an input names is contravariant (kd, in a Tuple kdt, a Type slot bxc;
    // gr2's T through Reader's input is covariant, so gr2i's widening fails), one only a result names covariant (kc), and one a Field and
    // an input both name invariant (bxn). A held part (the instance a Closure or Item holds) that no signature names is an invariant
    // position and no use (bu, bo; mix through Box's Closure; pkn through pk's Item), so those narrowings fail; gr's T stays covariant.
    // Reader is declared after the Box that names it, so Box's requirement fixed point reaches Reader's variance through an edge. A slot
    // only an input names through another declaration's slot is contravariant whichever is visited first (kq, kqr; DECISIONS R7-M265: a
    // slot whose variance is still pending is read as invariant and in every case, so the held slot stays named).
    [Theory]
    [InlineData("kd", "struct Keep {a}\n    public var g = func [] (y: ref/i32 during a) -> isize => 4\n    public init() => ()\n", "Keep during q", "Keep during p", null)]
    [InlineData("kdt", "struct Keep {a}\n    public var g = (func [] (y: ref/i32 during a) -> isize => 4, 1)\n    public init() => ()\n", "Keep during q", "Keep during p", null)]
    [InlineData("kc", "struct Keep {a}\n    public var g = func [] () -> Option<ref/i32 during a> => Option<ref/i32 during a>.None\n    public init() => ()\n", "Keep during p", "Keep during q", null)]
    [InlineData("bxc", "struct Keep<T>\n    public var g = func [] (y: T) -> isize => 4\n    public init() => ()\n", "Keep<ref/i32 during q>", "Keep<ref/i32 during p>", null)]
    [InlineData("gr", "struct Box<T>\n    public let v: T\n    public var k = func [] (y: Reader<T>) -> isize => 4\n    public init(v: T) => self.v = v@move\n" + Reader, "Box<ref/i32 during p>", "Box<ref/i32 during q>", null)]
    [InlineData("gr2", "struct Box<T>\n    public var k = func [] (y: Reader<T>) -> isize => 4\n    public init() => ()\n" + Reader, "Box<ref/i32 during p>", "Box<ref/i32 during q>", null)]
    [InlineData("gr2i", "struct Box<T>\n    public var k = func [] (y: Reader<T>) -> isize => 4\n    public init() => ()\n" + Reader, "Box<ref/i32 during q>", "Box<ref/i32 during p>", "UnprovenOriginRelation_Kd: v@move")]
    [InlineData("bxn", "struct Box<T>\n    public let v: T\n    public var k = func [] (y: T) -> isize => 4\n    public init(v: T) => self.v = v@move\n", "Box<ref/i32 during p>", "Box<ref/i32 during q>", "UnprovenOriginRelation_Kd: v@move")]
    [InlineData("bu", "struct Box<T>\n    public let v: T\n    public var k = func [] () -> isize => 4\n    public init(v: T) => self.v = v@move\n", "Box<ref/i32 during p>", "Box<ref/i32 during q>", "UnprovenOriginRelation_Kd: v@move")]
    [InlineData("bo", "struct GV {o}\n    let r: ref/i32 during o\n    public var n = func [] () -> isize => 4\n    public init(r: ref/i32 during o) => self.r = r\n", "GV during p", "GV during q", "UnprovenOriginRelation_Kd: v@move")]
    [InlineData("mix", "struct Box<T>\n    public var k = func [] () -> isize => 4\n    public init() => ()\nstruct S {a}\n    let r: ref/i32 during a\n    public var g = Box<ref/i32 during a>.init().k\n    public init(r: ref/i32 during a) => self.r = r\n", "S during p", "S during q", "UnprovenOriginRelation_Kd: v@move")]
    [InlineData("pkn", "struct View {source}\n    public let data: ref/i32 during source\n    public let p = func [] ()\n        func pk(x: ref/i32 during source) -> i32 => 0\n        return pk\n    public init(data: ref/i32 during source) => self.data = data\n", "View during p", "View during q", "UnprovenOriginRelation_Kd: v@move")]
    [InlineData("kq", "struct Keep {a}\n    public var g = func [] (y: Q during a) -> isize => 4\n    public init() => ()\nstruct Q {b}\n    public let x: ref/i32 during b\n    public init(x: ref/i32 during b) => self.x = x\n", "Keep during q", "Keep during p", null)]
    [InlineData("kqr", "struct Q {b}\n    public let x: ref/i32 during b\n    public init(x: ref/i32 during b) => self.x = x\nstruct Keep {a}\n    public var g = func [] (y: Q during a) -> isize => 4\n    public init() => ()\n", "Keep during q", "Keep during p", null)]
    public void AFieldClosuresSignatureSetsItsContainersSlotVariance(string id, string declarations, string from, string to, string? record)
        => Assert.Equal(
            [id, .. new[] { record }.OfType<string>()],
            [id, .. RawPointerSyntaxTest.Records(declarations + $"func f(p: ref/i32, q: ref/i32, v: {from}) -> isize\n    origin p outlives q\n    let a: {to} = v@move\n    return 4")]);

    // R7-E4 E4c: a slot case records its facts at the failure, read back by position (ProblemFact's contract): the listing schema's
    // declaration (Related, role 0), the instance, Reason 1 the failing row with the slot's index above bit 8, then one SemanticsMask
    // Reason per requirement binder, always present, its ordinal above bit 16 (F's twins T2, T2z; G1466 part 2's I0: the adapter reads
    // the facts alone). Eight binders open give
    // dev's union over p1 to p8 beside the definition's OwnershipCaseLimit_Kd (256 cases), the label bounded by DiagnosticText.Bound
    // (the Note keeps the whole union); seven concrete arguments name only p8.
    [Theory]
    [InlineData(8, "cas…p6 = uniq; p7 = uniq; p8 = uniq")]
    [InlineData(1, "case p8 = uniq")]
    public void ASlotCaseRecordsOneReasonPerRequirementBinder(int open, string cases)
    {
        var binders = Enumerable.Range(9 - open, open).ToArray();
        var source = "struct Eight<" + string.Join(", ", Enumerable.Range(1, 8).Select(static k => $"s{k}/T{k}")) + "> {a}\n" +
            string.Concat(Enumerable.Range(1, 8).Select(static k => $"    s{k} is owner or uniq\n")) +
            string.Concat(Enumerable.Range(1, 8).Select(static k => $"    public let x{k}: s{k}/T{k} during a\n")) +
            "func g<" + string.Join(", ", binders.Select(static k => $"p{k}/V{k}")) + ">(r: uniq/i32, " + string.Join(", ", binders.Select(static k => $"v{k}: p{k}/V{k} during r")) +
            ") -> Eight<" + string.Join(", ", Enumerable.Range(1, 8).Select(k => k > 8 - open ? $"p{k}/V{k} during r" : "i32")) + "> during static\n" +
            string.Concat(binders.Select(static k => $"    p{k} is owner or uniq\n")) + "    return $abort(\"u\")\n" + Main;
        var records = DiagnosticCorpus.Check(source).Diagnostics;
        string[] codes = open == 8 ? [nameof(DiagnosticCode.OwnershipCaseLimit_Kd), nameof(DiagnosticCode.InvalidOriginBinding_Kd)] : [nameof(DiagnosticCode.InvalidOriginBinding_Kd)];
        Assert.Equal(codes, records.Select(static x => x.Code));
        Assert.Equal("static cannot supply uniq for Origin slot a in the Semantics " + cases, records[^1].Label);

        var c = MinimalEmissionTest.Analyze(source);
        var issue = Assert.Single(c.Binding.Issues, static x => x.Code == DiagnosticCode.InvalidOriginBinding_Kd);
        var report = (BindingReport)typeof(Binding).GetField("report", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(c.Binding)!;
        var facts = report.Facts(issue.Problem).ToArray();
        ProblemFactKind[] kinds = [ProblemFactKind.Related, ProblemFactKind.Instance, .. Enumerable.Repeat(ProblemFactKind.Reason, 9)];
        Assert.Equal(kinds, facts.Select(static x => x.Kind));
        Assert.Equal(0L, facts[0].Value);
        long[] reasons = [(long)LoanRequirement.Uniq, .. Enumerable.Range(1, 8).Select(k => (k > 8 - open ? (long)SemanticsMask.Uniq : 0L) | ((k - 1L) << 16))]; // Slot a: index 0; binder sk: ordinal k - 1.
        Assert.Equal(reasons, facts[2..].Select(static x => x.Value));
    }

    // SPEC 15.2.3, 23.1.2 (R7-E4 E4c): static storage completing a Type's uniq slots from static fails at each of them, and dev records
    // the first slot in the Type's order only: TypeOrigins' first-failure read, PLAN's second independent failure at an occupied Origin
    // key, until RecordNumbered per failure (F6; F's T3 with an initializer, so no MissingSyntax_Kd; T3b, whose slot index is 1).
    [Theory]
    [InlineData("struct Two {a, b}\n    public let x: uniq/i32 during a\n    public let y: uniq/i32 during b\ngroup Values\n    public var two: Two = $abort(\"u\")", "Two", "a")]
    [InlineData("struct Three {a, b, c}\n    public let x: uniq/i32 during a\n    public let y: uniq/i32 during b\n    public let z: uniq/i32 during c\ngroup Values\n    public var three: Three = $abort(\"u\")", "Three", "a")]
    [InlineData("struct Three {a, b, c}\n    public let x: ref/i32 during a\n    public let y: uniq/i32 during b\n    public let z: uniq/i32 during c\ngroup Values\n    public var three: Three = $abort(\"u\")", "Three", "b")]
    public void StaticStorageRecordsItsFirstUniqSlot(string declarations, string type, string slot)
    {
        var source = declarations + "\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.InvalidOriginBinding_Kd), type, $"static cannot supply uniq for Origin slot {slot}"), (error.Code, Text(source, error.Span), error.Label));
    }

    // SPEC 15.3.5 Loan requirements (stored projections) and Fixed points, 15.2.3, 15.4.2, 15.4.3 rule 3, 5.7, 8.2.3 Projections, 23.1.2
    // (PLAN G1466 part 2; the owner's O-703: Q1-A (c), Q1-B (i), Q3 (A)): the coverage table (WORKFLOW Design step 4) as rows: the corpus
    // twin's name (artifacts/units/g1466p2r), the section, the label from the approved text (V valid, I invalid) and the base cell on dev
    // 3a3f97cdc (each record as Code@line:col; empty when accepted). A unit that moves a row sets its cell to the one its design predicts
    // from the label in the same commit; until then a row whose cell disagrees with its label names a defect part 2 closes.
    [Theory]
    [InlineData("probes/s4-i", "15.3.5 SP case 1 (constructed, uniq)", "I", "InvalidOriginBinding_Kd@12:14", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nstruct Cu\n    Self is LendingIterator\n    associate LendingIterator.LentItem(step) is uniq/i32 during step\n    let value: i32\n    public func next(self: uniq/Self during step) -> Option<Self.LentItem(step)> => .None\n\nfunc keep(x: Lent<Cu> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("probes/shared", "15.3.5 SP case 1 (constructed, ref)", "V", "", "contract RefLend: LendingIterator\n    associate LendingIterator.LentItem(step) is ref/i32 during step\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc shared<J>(x: Lent<J> during static)\n    J is RefLend\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("b1/n5-domain", "15.3.5 SP case 1, a non-trivial domain (A2 N5)", "V", "", "contract Fam\n    associate P(a, b)\n        origin a outlives b\n\ncontract RefFam: Fam\n    associate Fam.P(a, b) is ref/i32 during a\n\nstruct Hold<I> {k, m}\n    I is Fam\n    origin k outlives m\n    let item: Option<I.(Fam).P(k, m)>\n\nfunc held<J>(x: Hold<J>{v})\n    J is RefFam\n    origin v.k == static\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/g-v", "15.3.5 SP case 2 (a Type without the Origin)", "V", "", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J>(x: Lent<J> during static)\n    J is Iterator\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/g-i", "15.3.5 SP case 3", "I", "InvalidOriginBinding_Kd@6:14", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J>(x: Lent<J> during static)\n    J is LendingIterator\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/copy-i", "15.3.5 SP only identity decides (Copy)", "I", "InvalidOriginBinding_Kd@9:19", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\ncontract CopyLend: LendingIterator\n    associate LendingIterator.LentItem(step) is Copy\n\nfunc copied<J>(x: Lent<J> during static)\n    J is CopyLend\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/own-v", "15.3.5 SP only identity decides (Owned, Q1-B (i))", "I", "InvalidOriginBinding_Kd@9:14", "public contract OwnItems: LendingIterator\n    associate LendingIterator.LentItem(step) is Owned\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J>(x: Lent<J> during static)\n    J is OwnItems\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/q-v", "15.3.5 SP subject Origin, no other use", "V", "", "struct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct Cu {at}\n    Self is Iterator\n    associate Iterator.Item is ref/i32 during at\n    let value: uniq/i32 during at\n    public func next(self: uniq/Self) -> Option<ref/i32 during at> => .None\n\nstruct User {a}\n    let keep: Keep<Cu during a>\n\nfunc hold(x: User during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c2c/hold", "15.3.5 SP subject Origin, case 1", "I", "InvalidOriginBinding_Kd@14:14", "struct Tag {at}\n    Self is Iterator\n    associate Iterator.Item is uniq/i32 during at\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq/i32 during at> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct User {a}\n    let keep: Keep<Tag during a>\n\nfunc hold(x: User during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("b1/subj-carg", "15.3.5 SP an Origin in a Contract argument (subj-bound's route)", "I", "InvalidOriginBinding_Kd@8:17", "contract Sel<T>\n    associate Item\n\nstruct User<I> {a}\n    I is Sel<ref/i32 during a>\n    let p: Option<I.(Sel<ref/i32 during a>).Item>\n\nfunc hold<J>(x: User<J> during static)\n    J is Sel<ref/i32 during static>\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/nest-inst", "15.3.5 SP rests on (instance, judging scope)", "V", "", "contract RefLend: LendingIterator\n    associate LendingIterator.LentItem(step) is ref/i32 during step\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nstruct W<J> {m}\n    J is LendingIterator\n    J is Owned\n    let inner: Lent<J> during m\n\nfunc useW<X>(x: W<X> during static)\n    X is RefLend\n    X is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/w-static-u", "15.3.5 SP rests on (declaration scope)", "I", "InvalidOriginBinding_Kd@9:12", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nstruct W<J>\n    J is LendingIterator\n    J is Owned\n    let l: Lent<J> during static\n\npublic func main() => ()\n")]
    [InlineData("plan/two-arg", "15.3.5 SP several positions", "I", "InvalidOriginBinding_Kd@9:14", "contract C2\n    associate P(a, b)\n\nstruct Two<X> {k, m}\n    X is C2\n    let p: Option<X.(C2).P(k, k)>\n    let q: Option<X.(C2).P(k, m)>\n\nfunc f<X>(x: Two<X>{v})\n    X is C2\n    origin v.k == static\n    origin v.m == static\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/pinned", "15.2.3 fixed Origin argument", "I", "InvalidOriginBinding_Kd@6:15", "contract Fam\n    associate P(a)\n\nstruct Pinned<I>\n    I is Fam\n    let item: Option<I.(Fam).P(static)>\n\npublic func main() => ()\n")]
    [InlineData("probes/named", "15.3.5 SP (c) premise names the Origin, case 2", "V", "", "contract Fam\n    associate P(a)\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nfunc named<J, U>(x: Hold<J> during static)\n    J is Fam\n    J.(Fam).P(static) is U\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/pinnedRef", "15.3.5 SP (c) premise names the Origin, case 1", "V", "", "contract Fam\n    associate P(a)\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nfunc pinnedRef<J>(x: Hold<J> during static)\n    J is Fam\n    J.(Fam).P(static) is ref/i32 during static\n    return\n\npublic func main() => ()\n")]
    [InlineData("a1-probes/decl-prem", "15.3.5 SP (c) the declaration premise", "V", "", "contract Fam\n    associate P(a)\n\nstruct Hold<I> {k}\n    I is Fam\n    I.(Fam).P(k) is ref/i32 during k\n    let item: Option<I.(Fam).P(k)>\n\nfunc held<J>(x: Hold<J> during static)\n    J is Fam\n    J.(Fam).P(static) is ref/i32 during static\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/wrap-i", "8.2.3 selection, Contract-atom condition", "I", "InvalidOriginBinding_Kd@17:14", "contract C\n    associate P(a)\n\nstruct Wrap<X>\n    let x: X\n    Self is C when X is C\n        associate C.P(a) is uniq/i32 during a\n\nstruct W<Y> {k}\n    Y is C\n    let p: Option<Y.(C).P(k)>\n\nstruct U<J> {k}\n    J is C\n    let w: W<Wrap<J>> during k\n\nfunc f<J>(x: U<J> during static)\n    J is C\n    return\n\npublic func main() => ()\n")]
    [InlineData("plan/sel-id", "8.2.3 selection, identity-atom condition", "I", "InvalidOriginBinding_Kd@13:11", "contract C\n    associate P(a)\n\nstruct W<Y> {k}\n    Y is C\n    let p: Option<Y.(C).P(k)>\n\nstruct Wrap<X>\n    let x: X\n    Self is C when X is i32\n        associate C.P(a) is uniq/i32 during a\n\nfunc f(x: W<Wrap<i32>> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("plan/inh-path", "8.2.3 selection, inherited path", "I", "InvalidOriginBinding_Kd@16:11", "contract C\n    associate P(a)\n\nopen struct Base\n    Self is C\n    associate C.P(a) is uniq/i32 during a\n    let v: i32\n\nstruct Derived : Base\n    let w: i32\n\nstruct W<Y> {k}\n    Y is C\n    let p: Option<Y.(C).P(k)>\n\nfunc f(x: W<Derived> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("plan/bind-head", "15.3.5 SP judging scope of a specification", "V", "", "contract RefLend: LendingIterator\n    associate LendingIterator.LentItem(step) is ref/i32 during step\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\ncontract C\n    associate X\n\nstruct S<J>\n    J is RefLend\n    J is Owned\n    Self is C\n    associate C.X is Lent<J> during static\n    let n: i32\n\npublic func main() => ()\n")]
    [InlineData("probes/marker-v", "15.3.5 boundary: not stored (Marker)", "V", "", "struct Marker<T>\n    let count: i32\n\nstruct M<I> {k}\n    I is LendingIterator\n    I is Owned\n    let m: Marker<I.(LendingIterator).LentItem(k)>\n\nfunc f<J>(x: M<J> during static)\n    J is LendingIterator\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/sig-v", "15.3.5 boundary: a signature", "V", "", "struct G<I> {k}\n    I is LendingIterator\n    I is Owned\n    let f: (I.(LendingIterator).LentItem(k)) -> i32\n\nfunc g<J>(x: G<J> during static)\n    J is LendingIterator\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("plan/own-raw", "5.7 an owning raw layer", "I", "InvalidOriginBinding_Kd@6:14", "struct Own<J> {k}\n    J is LendingIterator\n    J is Owned\n    let data: raw/Option<J.(LendingIterator).LentItem(k)> during self\n\nfunc f<J>(x: Own<J> during static)\n    J is LendingIterator\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("plan/proj-proj", "15.3.5 SP a projection of a projection", "I", "InvalidOriginBinding_Kd@11:14", "contract D\n    associate P(a)\n\ncontract C\n    associate A is D\n\nstruct PP<I> {k}\n    I is C\n    let p: Option<I.(C).A.(D).P(k)>\n\nfunc f<J>(x: PP<J> during static)\n    J is C\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/any", "15.3.5 Fixed points, recursion (Q3 (A))", "I", "InvalidOriginBinding_Kd@14:16", "contract Chain\n    associate Next is Chain\n    associate Item(at)\n\ncontract RefChain: Chain\n    Self.(Chain).Next is RefChain\n    associate Chain.Item(at) is ref/i32 during at\n\nstruct Nest<I> {k}\n    I is Chain\n    let item: Option<I.(Chain).Item(k)>\n    let next: Option<rc/(Nest<I.(Chain).Next> during k)>\n\nfunc any<T>(x: Nest<T> during static)\n    T is Chain\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/refs", "15.3.5 Fixed points, recursion (Q3 (A): cut)", "V", "Unsupported_Kd@14:17", "contract Chain\n    associate Next is Chain\n    associate Item(at)\n\ncontract RefChain: Chain\n    Self.(Chain).Next is RefChain\n    associate Chain.Item(at) is ref/i32 during at\n\nstruct Nest<I> {k}\n    I is Chain\n    let item: Option<I.(Chain).Item(k)>\n    let next: Option<rc/(Nest<I.(Chain).Next> during k)>\n\nfunc refs<T>(x: Nest<T> during static)\n    T is RefChain\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/w-nest-ref", "15.3.5 Fixed points, recursion through a nested Type (Q3 (A): cut)", "V", "Unsupported_Kd@18:15", "contract Chain\n    associate Next is Chain\n    associate Item(at)\n\ncontract RefChain: Chain\n    Self.(Chain).Next is RefChain\n    associate Chain.Item(at) is ref/i32 during at\n\nstruct Nest<I> {k}\n    I is Chain\n    let item: Option<I.(Chain).Item(k)>\n    let next: Option<rc/(Nest<I.(Chain).Next> during k)>\n\nstruct W<J> {m}\n    J is Chain\n    let n: Nest<J> during m\n\nfunc wr<J>(x: W<J> during static)\n    J is RefChain\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/cut-v", "15.3.5 Fixed points, recursion, no Origin", "V", "", "contract Chain\n    associate Next is Chain\n\nstruct Nest<I>\n    I is Chain\n    let item: Option<I.(Chain).Next>\n    var next: Option<rc/Nest<I.(Chain).Next>>\n\npublic func main() => ()\n")]
    [InlineData("probes/cyc", "Exposure: 15.3.5 least uses through case 1", "V", "Unsupported_Kd@9:15 InvalidConstraint_Kd@9:29 InvalidConstraint_Kd@11:6 InvalidConstraint_Kd@11:16", "contract F\n    associate P(a)\n\nstruct Box<I> {k}\n    I is F\n    let item: Option<I.(F).P(k)>\n\ncontract SelfF: F\n    associate F.P(a) is rc/(Box<Self> during a)\n\nfunc cyc<J>(x: Box<J> during static)\n    J is SelfF\n    return\n\npublic func main() => ()\n")]
    [InlineData("probes/subj-inh", "Exposure: 15.3.5 SP inherited subject Origin", "I", "UnprovenConstraint_Kd@13:14", "public contract Sel<T>\n    associate Item\n\npublic struct User<U> {a}\n    Inner is Sel<U>\n    public let p: Option<Inner.(Sel<U>).Item>\n\n    public struct Inner\n        Self is Sel<i32>\n        associate Sel<i32>.Item is uniq/i32 during a\n        public let value: i32\n\nfunc hold(x: User<i32> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("probes/subj-bound", "Exposure: 15.4.2 a premise subject", "I", "MissingOriginBinding_Kd@9:5 UnprovenConstraint_Kd@10:19", "contract Sel<T>\n    associate Item\n\nstruct E {s}\n    Self is Sel<i32>\n    associate Sel<i32>.Item is uniq/i32 during s\n\nstruct User2<U> {a}\n    E is Sel<U>\n    let p: Option<(E during a).(Sel<U>).Item>\n\nfunc hold2(x: User2<i32> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("probes/static-def", "Exposure: 15.4.2 static storage, uniq", "I", "InvalidOriginBinding_Kd@14:19 InvalidOriginBinding_Kd@14:30", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n    public init() => self.item = .None\n\nstruct Cu\n    Self is LendingIterator\n    associate LendingIterator.LentItem(step) is uniq/i32 during step\n    let value: i32\n    public func next(self: uniq/Self during step) -> Option<Self.LentItem(step)> => .None\n\ngroup Store\n    public let s: Lent<Cu> = Lent<Cu>.init()\n\npublic func main() => ()\n")]
    [InlineData("probes/static-def-ref", "Exposure: 15.4.2 static storage, ref", "V", "Unsupported_Kd@14:12", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n    public init() => self.item = .None\n\nstruct RefCu\n    Self is LendingIterator\n    associate LendingIterator.LentItem(step) is ref/i32 during step\n    let value: i32\n    public func next(self: uniq/Self during step) -> Option<Self.LentItem(step)> => .None\n\ngroup Store\n    public let t: Lent<RefCu> = Lent<RefCu>.init()\n\npublic func main() => ()\n")]
    [InlineData("b1/static-def-abort", "15.4.2 static storage, uniq (a $abort initializer)", "I", "InvalidOriginBinding_Kd@13:19", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nstruct Cu\n    Self is LendingIterator\n    associate LendingIterator.LentItem(step) is uniq/i32 during step\n    let value: i32\n    public func next(self: uniq/Self during step) -> Option<Self.LentItem(step)> => .None\n\ngroup Store\n    public var l: Lent<Cu> = $abort(\"u\")\n\npublic func main() => ()\n")]
    [InlineData("b1/static-def-abort-ref", "15.4.2 static storage, ref (a $abort initializer)", "V", "Unsupported_Kd@13:12", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nstruct RefCu\n    Self is LendingIterator\n    associate LendingIterator.LentItem(step) is ref/i32 during step\n    let value: i32\n    public func next(self: uniq/Self during step) -> Option<Self.LentItem(step)> => .None\n\ngroup Store\n    public var t: Lent<RefCu> = $abort(\"u\")\n\npublic func main() => ()\n")]
    [InlineData("a2-probes/res-def", "15.4.3 rule 3 result default", "I", "InvalidOriginBinding_Kd@9:17 InvalidOriginBinding_Kd@11:12", "contract Fam\n    associate P(a)\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n    public init() => self.item = .None\n\nfunc mk<J>() -> Hold<J>\n    J is Fam\n    return Hold<J>.init()\n\npublic func main() => ()\n")]
    [InlineData("g1676/s2f-i", "15.3.5 SP G1676 parameter", "I", "InvalidOriginBinding_Kd@14:14", "contract Sel<T>\n    associate Item(step)\n\nstruct D\n    Self is Sel<i32>\n    Self is Sel<i64>\n    associate Sel<i32>.Item(step) is uniq/i32 during step\n    associate Sel<i64>.Item(step) is i32\n\nstruct User<U> {a}\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item(a)>\n\nfunc hold(x: User<i32> during static) => ()\n\nConsole.writeLine(\"ok\")\n")]
    [InlineData("g1676/s2f-let-i", "15.3.5 SP G1676 let", "I", "InvalidOriginBinding_Kd@15:19", "contract Sel<T>\n    associate Item(step)\n\nstruct D\n    Self is Sel<i32>\n    Self is Sel<i64>\n    associate Sel<i32>.Item(step) is uniq/i32 during step\n    associate Sel<i64>.Item(step) is i32\n\nstruct User<U> {a}\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item(a)>\n\nfunc run() -> i32\n    let x: Option<User<i32> during static> = .None\n    return 0\n\nConsole.writeLine(\"ok\")\n")]
    [InlineData("g1676/s2f-enum-i", "15.3.5 SP G1676 Case payload", "I", "InvalidOriginBinding_Kd@15:14", "contract Sel<T>\n    associate Item(step)\n\nstruct D\n    Self is Sel<i32>\n    Self is Sel<i64>\n    associate Sel<i32>.Item(step) is uniq/i32 during step\n    associate Sel<i64>.Item(step) is i32\n\nenum EU<U> {a}\n    D is Sel<U>\n    Some(D.(Sel<U>).Item(a))\n    None\n\nfunc hold(x: EU<i32> during static) => ()\n\nConsole.writeLine(\"ok\")\n")]
    [InlineData("g1676/s2f-two-i", "15.3.5 SP G1676 second Field", "I", "InvalidOriginBinding_Kd@16:12", "contract Sel<T>\n    associate Item(step)\n\nstruct D\n    Self is Sel<i32>\n    Self is Sel<i64>\n    associate Sel<i32>.Item(step) is uniq/i32 during step\n    associate Sel<i64>.Item(step) is i32\n\nstruct User<U> {a}\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item(a)>\n\nstruct Pair2\n    let x: User<i64> during static\n    let y: User<i32> during static\n\nConsole.writeLine(\"ok\")\n")]
    [InlineData("c2c/erroth-i", "23.1.2 independent of another premise error", "I", "InvalidOriginBinding_Kd@6:17 InvalidConstraint_Kd@11:5", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J, K>(x: Lent<J> during static, k: Option<K>)\n    J is LendingIterator\n    J is Owned\n    K is Iterator\n    K.(Iterator).Item is i32\n    K.(Iterator).Item is u8\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/errp-i", "23.1.2 a failed refinement", "I", "InvalidConstraint_Kd@1:1 UnresolvedBinding_Kd@1:35 InvalidOriginBinding_Kd@8:14", "contract BadPar: LendingIterator, Bogus\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J>(x: Lent<J> during static)\n    J is BadPar\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/err2-i", "23.1.2 a failed premise on the subject", "I", "InvalidConstraint_Kd@6:6 UnresolvedBinding_Kd@9:10", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J>(x: Lent<J> during static)\n    J is LendingIterator\n    J is Owned\n    J is Bogus\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/idp-v", "8.2.3 a projection of a subject identical with a constructed Type", "V", "", "struct Cr\n    Self is Iterator\n    associate Iterator.Item is i32\n    let value: i32\n    public func next(self: uniq/Self) -> Option<i32> => .None\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<K>(x: Lent<K> during static)\n    K is Cr\n    return\n\npublic func main() => ()\n")]
    [InlineData("a2-probes/res-def-c", "15.4.3 rule 3 a completed Origin read as unnamed (C4)", "I", "InvalidOriginBinding_Kd@9:20", "contract Fam\n    associate P(a)\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n    public init() => self.item = .None\n\nfunc mk<J, U>() -> Hold<J>\n    J is Fam\n    J.(Fam).P(static) is U\n    return Hold<J>.init()\n\npublic func main() => ()\n")]
    [InlineData("i2c2m-probes/c1-lim-i", "8.3.3 Limits: case 2 read past the closure limit (review-i2 C1)", "I", "AnalysisLimit_Kd@10:6", "contract Pq\n    associate Next is Pq\n    associate Item(at)\n    Self.(Pq).Item(static) is Self.(Pq).Next.(Pq).Next.(Pq).Item(static)\n\nstruct Hold<T> {k}\n    T is Pq\n    let item: Option<T.(Pq).Item(k)>\n\nfunc f<T>(x: Hold<T> during static, r: ref/i32 during b)\n    T is Pq\n    T.(Pq).Item(b) is i32\n    return\n\npublic func main() => ()\n")]
    [InlineData("fixm-evidence/probes/o1-carg", "15.2.3 a static only in a Contract reference, cut at a lengthening edge (O1)", "V", "", "contract Sel<X>\n    associate Item\n\ncontract Chain: Sel<ref/i32 during static>\n    associate Next is Chain\n\nstruct Rec<I>\n    I is Chain\n    let item: Option<I.(Sel<ref/i32 during static>).Item>\n    let r: Option<rc/(Rec<I.(Chain).Next>)>\n\npublic func main() => ()\n")]
    [InlineData("fixm-evidence/probes/o1-carg2", "15.2.3 a static only in a Contract reference, RefChain's pattern (O1)", "V", "", "contract Sel<T>\n    associate Item\n\ncontract Chain\n    associate Next is Chain\n\ncontract SelChain: Chain, Sel<ref/i32 during static>\n    Self.(Chain).Next is SelChain\n\nstruct Rec<I>\n    I is SelChain\n    let p: Option<I.(Sel<ref/i32 during static>).Item>\n    let r: Option<rc/(Rec<I.(Chain).Next>)>\n\npublic func main() => ()\n")]
    [InlineData("a2-probes/foo-decl", "15.3.5 SP a declaration Origin in a Type argument (A2 N7)", "I", "InvalidOriginBinding_Kd@16:13 InvalidOriginBinding_Kd@18:13", "contract Fam\n    associate P(a)\n\nstruct FooF {at}\n    Self is Fam\n    associate Fam.P(a) is uniq/i32 during at\n    let n: i32\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nstruct W {at2}\n    let h: Hold<FooF during at2> during static\n\nfunc sig(x: Hold<FooF during static> during static) => ()\n\nfunc use(x: W during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("f0-probes/h7-pcyc9-array", "15.3.5 SP least uses through case 1 (in-progress set)", "V", "", "contract F\n    associate P(a)\n\nstruct Box<I> {k}\n    I is F\n    let item: Option<I.(F).P(k)>\n\ncontract SelfF: F\n    associate F.P(a) is Array<Box<Self> during a>\n\nfunc cyc<J>(x: Box<J> during static)\n    J is SelfF\n    return\n\npublic func main() => ()\n")]
    [InlineData("f0-probes/h7-pcyc12-array-uniq", "15.3.5 SP case 1 recursion beside a uniq layer", "I", "InvalidOriginBinding_Kd@12:13", "contract F\n    associate P(a)\n\nstruct Box<I> {k}\n    I is F\n    let item: Option<I.(F).P(k)>\n\nstruct Node\n    Self is F\n    associate F.P(a) is Array<(Box<Node> during a, uniq/i32 during a)>\n\nfunc cyc(x: Box<Node> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c/c-keep2-v", "15.3.5 SP a row no slot holds, through two slot-less declarations (B-1)", "V", "", "struct Tag {at}\n    Self is Iterator\n    associate Iterator.Item is ref/i32 during at\n    let value: i32\n    public func next(self: uniq/Self) -> Option<ref/i32 during at> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct Mid<I>\n    I is Iterator\n    let keep: Keep<I>\n\nstruct User {a}\n    let mid: Mid<Tag during a>\n\nfunc hold(x: User during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c/c-keep2-i", "15.3.5 SP a row no slot holds, through two slot-less declarations (B-1)", "I", "InvalidOriginBinding_Kd@18:14", "struct Tag {at}\n    Self is Iterator\n    associate Iterator.Item is uniq/i32 during at\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq/i32 during at> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct Mid<I>\n    I is Iterator\n    let keep: Keep<I>\n\nstruct User {a}\n    let mid: Mid<Tag during a>\n\nfunc hold(x: User during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c/c-mix-v", "15.3.5 SP a pair binder beside a stored projection", "V", "", "contract Fam\n    associate P(a)\n\nstruct RF\n    Self is Fam\n    associate Fam.P(a) is ref/i32 during a\n    let v: i32\n\nstruct UF\n    Self is Fam\n    associate Fam.P(a) is uniq/i32 during a\n    let v: i32\n\nstruct HP<s/T> {a}\n    s is owner or ref\n    T is Fam\n    let item: s/T during a\n    let p: Option<T.(Fam).P(a)>\n\nfunc f(h: HP<RF> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c/c-mix-i", "15.3.5 SP a pair binder beside a stored projection", "I", "InvalidOriginBinding_Kd@20:11", "contract Fam\n    associate P(a)\n\nstruct RF\n    Self is Fam\n    associate Fam.P(a) is ref/i32 during a\n    let v: i32\n\nstruct UF\n    Self is Fam\n    associate Fam.P(a) is uniq/i32 during a\n    let v: i32\n\nstruct HP<s/T> {a}\n    s is owner or ref\n    T is Fam\n    let item: s/T during a\n    let p: Option<T.(Fam).P(a)>\n\nfunc f(h: HP<UF> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c/c-cc-v", "15.3.5 SP case 1, tuple and fixed-array rows through a Contract-atom conditional binding (8.2.3 selection)", "V", "", "contract C\n    associate P(a)\n\ncontract Tag\n\nstruct W<Y> {k}\n    Y is C\n    let p: Option<Y.(C).P(k)>\n\nstruct Wrap<X>\n    let x: X\n    Self is C when X is Tag\n        associate C.P(a) is (ref/i32 during a, [2 of i32])\n\nfunc f<J>(x: W<Wrap<J>> during static)\n    J is Tag\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-cc-i", "15.3.5 SP case 1, tuple and fixed-array rows through a Contract-atom conditional binding (8.2.3 selection)", "I", "InvalidOriginBinding_Kd@15:14", "contract C\n    associate P(a)\n\ncontract Tag\n\nstruct W<Y> {k}\n    Y is C\n    let p: Option<Y.(C).P(k)>\n\nstruct Wrap<X>\n    let x: X\n    Self is C when X is Tag\n        associate C.P(a) is (i32, [2 of uniq/i32 during a])\n\nfunc f<J>(x: W<Wrap<J>> during static)\n    J is Tag\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-two-v", "15.3.5 SP one Origin at two positions (the join)", "V", "", "contract Fam2\n    associate P(a, b)\n\ncontract MixFam: Fam2\n    associate Fam2.P(a, b) is (ref/i32 during a, uniq/i32 during b)\n\ncontract RefFam2: Fam2\n    associate Fam2.P(a, b) is (ref/i32 during a, ref/i32 during b)\n\nstruct H2<I> {k}\n    I is Fam2\n    let item: Option<I.(Fam2).P(k, k)>\n\nfunc f<J>(x: H2<J> during static)\n    J is RefFam2\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-two-i", "15.3.5 SP one Origin at two positions (the join)", "I", "InvalidOriginBinding_Kd@14:14", "contract Fam2\n    associate P(a, b)\n\ncontract MixFam: Fam2\n    associate Fam2.P(a, b) is (ref/i32 during a, uniq/i32 during b)\n\ncontract RefFam2: Fam2\n    associate Fam2.P(a, b) is (ref/i32 during a, ref/i32 during b)\n\nstruct H2<I> {k}\n    I is Fam2\n    let item: Option<I.(Fam2).P(k, k)>\n\nfunc f<J>(x: H2<J> during static)\n    J is MixFam\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-idc-v", "8.2.3 selection, identity-atom condition through an outer identity premise", "V", "", "contract C\n    associate P(a)\n\nstruct W<Y> {k}\n    Y is C\n    let p: Option<Y.(C).P(k)>\n\nstruct Wi<X>\n    let x: X\n    Self is C when X is i32\n        associate C.P(a) is ref/i32 during a\n\nfunc f<J>(x: W<Wi<J>> during static)\n    J is i32\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/pt-v", "15.3.5 SP a pair target as the subject", "V", "", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<s/T>(v: s/T, x: Lent<T> during static)\n    s is ref or uniq\n    T is Iterator\n    T is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/b-env", "15.3.5 SP judging scope: the closure environment", "V", "", "contract RefLend: LendingIterator\n    associate LendingIterator.LentItem(step) is ref/i32 during step\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc mk<K>(r: ref/i32 during a) -> Option<Lent<K> during a>\n    K is LendingIterator\n    K is Owned\n    return .None\n\nfunc g<K>(r: ref/i32)\n    K is RefLend\n    K is Owned\n    let x = mk<K>(r)\n    let c = func [x@move] () => ()\n    c()\n    return\n\npublic func main() => ()\n")]
    [InlineData("b1r/r8-and-v", "15.3.5 SP an intersection passed as an argument", "V", "", "contract Fam\n    associate P(a)\n\ncontract RefFam: Fam\n    associate Fam.P(a) is ref/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nstruct Both<I> {a, b}\n    I is Fam\n    let h: Hold<I> during (a and b)\n\nfunc f<J>(x: Both<J>{v})\n    J is RefFam\n    origin v.a == static\n    return\n\npublic func main() => ()\n")]
    [InlineData("b1r/r8-and-i", "15.3.5 SP an intersection passed as an argument", "I", "InvalidOriginBinding_Kd@15:14", "contract Fam\n    associate P(a)\n\ncontract UFam: Fam\n    associate Fam.P(a) is uniq/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nstruct Both<I> {a, b}\n    I is Fam\n    let h: Hold<I> during (a and b)\n\nfunc f<J>(x: Both<J>{v})\n    J is UFam\n    origin v.a == static\n    return\n\npublic func main() => ()\n")]
    [InlineData("b1r/r9-fty-v", "15.3.5 SP case 1, a common Function Type (a signature, no use)", "V", "Unsupported_Kd@5:15 InvalidConstraint_Kd@11:6 InvalidConstraint_Kd@11:14", "contract Fam\n    associate P(a)\n\ncontract FnFam: Fam\n    associate Fam.P(a) is (uniq/i32 during a) -> i32\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nfunc f<J>(x: Hold<J> during static)\n    J is FnFam\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-fty-v", "15.2.3 reader: a Function Type Field's parameter", "V", "", "contract Fam\n    associate P(a)\n\ncontract RefFam: Fam\n    associate Fam.P(a) is ref/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nstruct S<J>\n    J is RefFam\n    let f: (Hold<J> during static) -> i32\n\npublic func main() => ()\n")]
    [InlineData("c/c-fty-i", "15.2.3 reader: a Function Type Field's parameter", "I", "InvalidOriginBinding_Kd@13:12 InvalidOriginBinding_Kd@13:13", "contract Fam\n    associate P(a)\n\ncontract RefFam: Fam\n    associate Fam.P(a) is ref/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nstruct S<J>\n    J is Fam\n    let f: (Hold<J> during static) -> i32\n\npublic func main() => ()\n")]
    [InlineData("c/c-fty-r", "15.2.3 reader: a Function Type Field's parameter (reach probe, no projection)", "I", "InvalidOriginBinding_Kd@5:12", "struct U {k}\n    let r: uniq/i32 during k\n\nstruct S\n    let f: (U during static) -> i32\n\npublic func main() => ()\n")]
    [InlineData("c/c-clo-v", "15.2.3 reader: a Closure parameter", "V", "", "contract Fam\n    associate P(a)\n\ncontract RefFam: Fam\n    associate Fam.P(a) is ref/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nfunc g<J>()\n    J is RefFam\n    let c = func (x: Hold<J> during static) => ()\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-clo-i", "15.2.3 reader: a Closure parameter", "I", "InvalidOriginBinding_Kd@13:22", "contract Fam\n    associate P(a)\n\ncontract RefFam: Fam\n    associate Fam.P(a) is ref/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nfunc g<J>()\n    J is Fam\n    let c = func (x: Hold<J> during static) => ()\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-clo-r", "15.2.3 reader: a Closure parameter (reach probe, no projection)", "I", "InvalidOriginBinding_Kd@5:22", "struct U {k}\n    let r: uniq/i32 during k\n\nfunc g()\n    let c = func (x: U during static) => ()\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-call-v", "15.2.3 reader: a Callable constraint's aggregate input", "V", "", "contract Fam\n    associate P(a)\n\ncontract RefFam: Fam\n    associate Fam.P(a) is ref/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nfunc run<J, F>(action: F)\n    J is RefFam\n    F is Callable<(Hold<J>{h}) -> i32>\n    origin h.k == static\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-call-i", "15.2.3 reader: a Callable constraint's aggregate input", "I", "InvalidOriginBinding_Kd@13:19 InvalidOriginBinding_Kd@13:20", "contract Fam\n    associate P(a)\n\ncontract RefFam: Fam\n    associate Fam.P(a) is ref/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nfunc run<J, F>(action: F)\n    J is Fam\n    F is Callable<(Hold<J>{h}) -> i32>\n    origin h.k == static\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-call-r", "15.2.3 reader: a Callable constraint's aggregate input (reach probe, no projection)", "I", "InvalidOriginBinding_Kd@5:19", "struct U {k}\n    let r: uniq/i32 during k\n\nfunc run<F>(action: F)\n    F is Callable<(U{h}) -> i32>\n    origin h.k == static\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-nmf-i", "15.3.5 SP (c) a premise with a formation Type", "I", "InvalidConstraint_Kd@9:6 InvalidOriginBinding_Kd@9:14 InvalidOriginBinding_Kd@12:25", "contract FF\n    associate P(a) for ref/Self during a\n\nstruct HoldF<I> {k}\n    I is FF\n    I is Owned\n    let item: Option<I.(FF).P(k)>\n\nfunc f<J>(x: HoldF<J> during static)\n    J is FF\n    J is Owned\n    J.(FF).P(static) is uniq/i32 during static\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-nmf-r", "15.3.5 SP (c) a premise with a formation Type (reach probe, no projection)", "I", "InvalidConstraint_Kd@7:6 InvalidOriginBinding_Kd@7:14 InvalidOriginBinding_Kd@10:25", "contract FF\n    associate P(a) for ref/Self during a\n\nstruct U {k}\n    let r: uniq/i32 during k\n\nfunc f<J>(x: U during static)\n    J is FF\n    J is Owned\n    J.(FF).P(static) is uniq/i32 during static\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-nmo-i", "15.3.5 SP (c) a premise on another Origin", "I", "InvalidOriginBinding_Kd@11:14", "contract Fam\n    associate P(a)\n\ncontract RefFam: Fam\n    associate Fam.P(a) is ref/i32 during a\n\nstruct Hold<I> {k}\n    I is Fam\n    let item: Option<I.(Fam).P(k)>\n\nfunc f<J>(x: Hold<J> during static, r: ref/i32 during b)\n    J is Fam\n    J.(Fam).P(b) is i32\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-cutp-v", "15.3.5 Fixed points, recursion of a fixed-argument row (Q3 (A): cut)", "V", "Unsupported_Kd@12:15", "contract Chain\n    associate Next is Chain\n    associate Item(at)\n\ncontract RefChain: Chain\n    Self.(Chain).Next is RefChain\n    associate Chain.Item(at) is ref/i32 during at\n\nstruct NestP<I>\n    I is RefChain\n    let item: Option<I.(Chain).Item(static)>\n    let next: Option<rc/(NestP<I.(Chain).Next>)>\n\npublic func main() => ()\n")]
    [InlineData("c/c-cutp-i", "15.3.5 Fixed points, recursion of a fixed-argument row", "I", "InvalidOriginBinding_Kd@11:15", "contract Chain\n    associate Next is Chain\n    associate Item(at)\n\ncontract RefChain: Chain\n    Self.(Chain).Next is RefChain\n    associate Chain.Item(at) is ref/i32 during at\n\nstruct NestP<I>\n    I is Chain\n    let item: Option<I.(Chain).Item(static)>\n    let next: Option<rc/(NestP<I.(Chain).Next>)>\n\npublic func main() => ()\n")]
    [InlineData("rescope-probes/cut-targ-i", "15.3.5 Fixed points, a cut keeps the Origins a Type argument brings (Q3 (A))", "I", "Unsupported_Kd@26:14", "contract Chain\n    associate Next is Chain\n    associate Item(at)\n\nstruct Tag2<X> {t2}\n    let x: X\n    Self is Chain when X is Chain\n        associate Chain.Next is X\n        associate Chain.Item(y) is uniq/i32 during t2\n\nstruct Tag<X> {t}\n    let x: X\n    Self is Chain when X is Chain\n        associate Chain.Next is Tag2<X> during t\n        associate Chain.Item(y) is i32\n\nstruct Nest<I> {k}\n    I is Chain\n    let item: Option<I.(Chain).Item(k)>\n    let next: Option<rc/(Nest<I.(Chain).Next> during k)>\n\nstruct User<J> {a, b}\n    J is Chain\n    let h: Nest<Tag<J> during a> during b\n\nfunc f<J>(x: User<J>{v})\n    J is Chain\n    origin v.a == static\n    return\n\npublic func main() => ()\n")]
    [InlineData("rescope-probes/cut-targ-v", "15.3.5 Fixed points, a cut keeps the Origins a Type argument brings (Q3 (A))", "V", "Unsupported_Kd@26:14", "contract Chain\n    associate Next is Chain\n    associate Item(at)\n\nstruct Tag2<X> {t2}\n    let x: X\n    Self is Chain when X is Chain\n        associate Chain.Next is X\n        associate Chain.Item(y) is ref/i32 during t2\n\nstruct Tag<X> {t}\n    let x: X\n    Self is Chain when X is Chain\n        associate Chain.Next is Tag2<X> during t\n        associate Chain.Item(y) is i32\n\nstruct Nest<I> {k}\n    I is Chain\n    let item: Option<I.(Chain).Item(k)>\n    let next: Option<rc/(Nest<I.(Chain).Next> during k)>\n\nstruct User<J> {a, b}\n    J is Chain\n    let h: Nest<Tag<J> during a> during b\n\nfunc f<J>(x: User<J>{v})\n    J is Chain\n    origin v.a == static\n    return\n\npublic func main() => ()\n")]
    public void StoredProjectionCoverageRowsKeepTheirCells(string row, string section, string label, string cell, string source)
    {
        Assert.True(row.Length > 0 && section.Length > 0 && label is "V" or "I");
        Assert.Equal(cell, string.Join(' ', DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code}@{At(source, x.Span)}")));
    }

    // SPEC 15.3.5 stored projections ("never toward its variance") and R7-M265's Occurrence (PLAN G1466 part 2, C round 1's R10; G1883's
    // c3): the columns of a slot only stored projections reach, read from its declaration's schema as "Variance, Requirement not default,
    // Occurrence's unconditional part, its first binder". c3 (DECISIONS R7-M280) gives a slot no position reaches an occurrence in every
    // case (dev 75a9ae0db's "Invariant False Ref -1"); I2's rows set Requirement, and nothing else moves (I2's guard,
    // artifacts/units/g1466p2r/twins/b1r/LABELS.md).
    [Theory]
    [InlineData("c2c/g-i", "Lent", "Invariant True Ref -1", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n")]
    [InlineData("c2c/hold", "User", "Invariant True Ref -1", "struct Tag {at}\n    Self is Iterator\n    associate Iterator.Item is uniq/i32 during at\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq/i32 during at> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct User {a}\n    let keep: Keep<Tag during a>\n")]
    public void StoredProjectionSlotKeepsItsColumns(string row, string declaration, string cell, string source)
    {
        var c = CompilationTestHelper.BindSuccess(source);
        var slot = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single(x => x.Name == declaration).SymbolOf()!.Schema!.Origins[0];
        Assert.True(row.Length > 0);
        Assert.Equal(cell, $"{slot.Variance} {slot.Requirement != default} {slot.Occurrence.Unconditional} {slot.Occurrence.Binders.Next(0)}");
    }

    // A record's 1-based line:column, as the corpus cells write it.
    private static string At(string source, SourceSpan? span)
    {
        var start = span?.Start ?? 0;
        var line = 1 + source.AsSpan(0, start).Count('\n');
        return $"{line}:{start - (start == 0 ? -1 : source.LastIndexOf('\n', start - 1))}";
    }

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
