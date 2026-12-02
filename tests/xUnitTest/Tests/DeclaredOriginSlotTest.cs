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

    // SPEC 15.3.5's example: a slot only a stored Function Type's input states; and a slot a Field keeps beside a signature's `uniq` layer.
    private const string Callback = "struct Callback {input}\n    let call: (ref/i32 during input) -> i32\n";

    private const string Mixed = "struct Mixed {m}\n    let keep: ref/i32 during m\n    let call: (uniq/i32 during m) -> i32\n";

    // Q stores its pair's target only in a signature; Cell stores a `uniq` Field.
    private const string PairSignature = "struct Q<s/T>\n    s is ref or uniq\n    let call: (T) -> i32\n";

    private const string Cell = "struct Cell {c}\n    let r: uniq/i32 during c\n";

    // SPEC 8.1.1, 8.1.2 (G1466b): Whole stores its pair's original unannotated, so a pair argument's outer Origin with it; Outer passes
    // its unannotated original to Holder, which keeps its own Origin in the outer Origin's place.
    private const string Whole = "struct Whole<s/T>\n    s is owner or uniq\n    let item: s/T\n";

    private const string OuterHolder = PairAnnotationBindingTest.HolderOwnerUniq + "struct Outer<s/T> {b}\n    s is owner or uniq\n    let h: Holder<s/T> during b\n";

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

    // SPEC 5.7, 15.3.5: a raw layer's Origin is no use of a slot for Loan requirements, so a slot only a raw layer states is Phantom and
    // the declaration invalid, with the slot related; a Loan<T> Field over the slot keeps it. Phantom status is per admitted case of the
    // declaration's pair binders, its own and an enclosing declaration's, and a generic definition is valid only when every case is
    // (SPEC 8.15.2; DECISIONS BU-44): a slot only a conditional pair slot or a nested slot uses is Phantom where those cases store no
    // borrow (the owner case; `s = owner, t = owner`; Inner<i32>'s and an owner-only binder's every case), and kept where every case does
    // (`ref or uniq`; a `uniq` binder beside an `owner or ref` one) or another Field keeps it. A stored Function Type's signature stores
    // nothing (SPEC 15.2.4), so a slot only its layers state is Phantom too (PLAN G1456): in a parameter, through a nested slot bound to
    // it, in a result, under a double reversal, in a pair binder's case, and at a projection of the slot; a Field keeping it beside a
    // signature's `uniq` layer keeps it. A Type argument is stored where its declaration stores the parameter (O-541 (i); PLAN G1466):
    // a slot only Reader's or Marker's argument states is Phantom, as is one only a pair's target states in a signature (Q), while a
    // stored target (P) and the entries of a Dictionary's owning iterator keep theirs. A pair argument's outer Origin is stored where
    // its declaration stores the original unannotated (SPEC 8.1.1, 8.1.2; G1466b): Whole's, through Outer's unannotated pass and beside
    // an annotated original keep it; an annotated original keeps its own Origin in its place (Holder, also through OuterHolder and
    // Outer's `s/T during b`, and beside its target's own Origin r2), and an original only a signature states (P's call) stores none;
    // a Slice's own Origin is no outer Origin (8.1.1's owner row).
    [Theory]
    [InlineData("struct W<T> {s}\n    let p: raw/T during s", "InvalidOriginBinding_Kd: raw/T during s")]
    [InlineData("struct W<T> {s}\n    let keep: Loan<ref/T during s>\n    let p: raw/T during s", null)]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "    let p: raw/i32 during a", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData(PairAnnotationBindingTest.HolderRefUniq + "    let p: raw/i32 during a", null)]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "    let r: ref/i32 during a\n    let p: raw/i32 during a", null)]
    [InlineData("struct M<s/T, t/U> {a}\n    s is uniq\n    t is owner or ref\n    let x: s/T during a\n    let y: t/U during a\n    let p: raw/i32 during a", null)]
    [InlineData("struct M<s/T, t/U> {a}\n    s is owner or uniq\n    t is owner or ref\n    let x: s/T during a\n    let y: t/U during a\n    let p: raw/i32 during a", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData("struct Outer<s/T>\n    s is owner or uniq\n    struct Inner {a}\n        let x: s/T during a\n        let p: raw/i32 during a", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData("struct Outer<s/T>\n    s is ref or uniq\n    struct Inner {a}\n        let x: s/T during a\n        let p: raw/i32 during a", null)]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer {a}\n    let j: Inner<i32> during a\n    let p: raw/i32 during a", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer<q/U> {a}\n    q is owner\n    let j: Inner<q/U> during a\n    let p: raw/i32 during a", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer<q/U> {a}\n    q is owner or uniq\n    let j: Inner<q/U> during a\n    let p: raw/i32 during a", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData("struct Probe {s}\n    let call: (ref/i32 during s) -> i32\n    let at: raw/i32 during s", "InvalidOriginBinding_Kd: raw/i32 during s")]
    [InlineData(Callback + "struct Relay {r}\n    let inner: Callback during r\n    let at: raw/i32 during r", "InvalidOriginBinding_Kd: raw/i32 during r")]
    [InlineData("struct Maker {s}\n    let make: () -> ref/i32 during s\n    let at: raw/i32 during s", "InvalidOriginBinding_Kd: raw/i32 during s")]
    [InlineData("struct Twice {s}\n    let call: ((ref/i32 during s) -> i32) -> i32\n    let at: raw/i32 during s", "InvalidOriginBinding_Kd: raw/i32 during s")]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "    let call: (ref/i32 during a) -> i32\n    let p: raw/i32 during a", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData(Mixed + "    let at: raw/i32 during m", null)]
    [InlineData("struct C {s}\n    let call: (ref/i32 during s) -> i32\nfunc f(c: ref/C, p: raw/i32 during c.s) => ()", "InvalidOriginBinding_Kd: raw/i32 during c.s")]
    [InlineData("struct C {s}\n    let call: (ref/i32 during s) -> i32\nfunc f(c: ref/(C during a), p: raw/i32 during a) => ()", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData(Reader + "struct Feed {f}\n    let reader: Reader<ref/i32 during f>\n    let at: raw/i32 during f", "InvalidOriginBinding_Kd: raw/i32 during f")]
    [InlineData(Marker + "struct Tagged {a}\n    let marker: Marker<ref/i32 during a>\n    let at: raw/i32 during a", "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData(
        "struct View {v}\n    let r: ref/i32 during v\n" + PairSignature + "struct U {a, b}\n    origin a outlives b\n    let q: Q<ref/(View during a) during b>\n    let at: raw/i32 during a",
        "InvalidOriginBinding_Kd: raw/i32 during a")]
    [InlineData("struct View {v}\n    let r: ref/i32 during v\n" + PairTarget + "struct U {a, b}\n    origin a outlives b\n    let p: P<ref/(View during a) during b>\n    let at: raw/i32 during a", null)]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "struct User {r, q}\n    let holder: Holder<uniq/i32 during r> during q\n    let at: raw/i32 during q", null)]
    [InlineData("struct Keep {a}\n    let it: DictionaryOwningIterator<i32, ref/i32 during a>\n    let at: raw/i32 during a", null)]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "struct User {r, q}\n    let holder: Holder<uniq/i32 during r> during q\n    let at: raw/i32 during r", "InvalidOriginBinding_Kd: raw/i32 during r")]
    [InlineData(OuterHolder + "struct User {r, q}\n    let o: Outer<uniq/i32 during r> during q\n    let at: raw/i32 during r", "InvalidOriginBinding_Kd: raw/i32 during r")]
    [InlineData(OuterHolder + "struct User {r, q}\n    let o: Outer<uniq/i32 during r> during q\n    let at: raw/i32 during q", null)]
    [InlineData(
        Whole + "struct Outer<s/T> {b}\n    s is owner or uniq\n    let h: Whole<s/T during b>\nstruct User {r, q}\n    let o: Outer<uniq/i32 during r> during q\n    let at: raw/i32 during r",
        "InvalidOriginBinding_Kd: raw/i32 during r")]
    [InlineData(Whole + "struct Outer<s/T>\n    s is owner or uniq\n    let h: Whole<s/T>\nstruct User {r}\n    let o: Outer<uniq/i32 during r>\n    let at: raw/i32 during r", null)]
    [InlineData(Whole + "struct User {r}\n    let h: Whole<uniq/i32 during r>\n    let at: raw/i32 during r", null)]
    [InlineData("struct H7<s/T> {a}\n    s is owner or uniq\n    let item: s/T during a\n    let whole: s/T\nstruct User {r, q}\n    let h: H7<uniq/i32 during r> during q\n    let at: raw/i32 during r", null)]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "struct User {r1, r2, q}\n    origin r2 outlives r1\n    let h: Holder<uniq/(ref/i32 during r2) during r1> during q\n    let at: raw/i32 during r1", "InvalidOriginBinding_Kd: raw/i32 during r1")]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "struct User {r1, r2, q}\n    origin r2 outlives r1\n    let h: Holder<uniq/(ref/i32 during r2) during r1> during q\n    let at: raw/i32 during r2", null)]
    [InlineData(PairTarget + "    let call: (s/T) -> i32\nstruct Feed {f}\n    let p: P<ref/i32 during f>\n    let at: raw/i32 during f", "InvalidOriginBinding_Kd: raw/i32 during f")]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "struct User {r, q}\n    let h: Holder<Slice<i32> during r> during q\n    let at: raw/i32 during r", null)]
    public void ARawLayerStatesNoPhantomSlot(string declarations, string? record)
        => Assert.Equal(record is null ? [] : [record], RawPointerSyntaxTest.Records(declarations));

    // SPEC 23.1.2, 15.3.5 (DECISIONS BU-44): a slot's record claims its failure only in the Semantics cases it holds in: a Phantom slot
    // in the product of each open binder's non-borrow cases, a `uniq` slot bound to `static` in the union of their `uniq` cases; a
    // binder failing in all its cases, and a concrete instance, name none, as the concrete twin's record does.
    [Theory]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "    let p: raw/i32 during a", "Origin slot a is Phantom in the Semantics case s = owner")]
    [InlineData(
        "struct M<s/T, t/U> {a}\n    s is owner or uniq\n    t is owner or ref\n    let x: s/T during a\n    let y: t/U during a\n    let p: raw/i32 during a",
        "Origin slot a is Phantom in the Semantics case s = owner, t = owner")]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "func f<q/U>(h: ref/Holder<q/U>, p: raw/i32 during h.a)\n    q is owner or uniq\n    ()", "Origin slot a is Phantom in the Semantics case q = owner")]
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
    // Reader is declared after the Box that names it, so Box's requirement fixed point reaches Reader's variance through an edge.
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
    public void AFieldClosuresSignatureSetsItsContainersSlotVariance(string id, string declarations, string from, string to, string? record)
        => Assert.Equal(
            [id, .. new[] { record }.OfType<string>()],
            [id, .. RawPointerSyntaxTest.Records(declarations + $"func f(p: ref/i32, q: ref/i32, v: {from}) -> isize\n    origin p outlives q\n    let a: {to} = v@move\n    return 4")]);

    // R7-E4 E4c: a slot case records its facts at the failure, read back by position (ProblemFact's contract): the listing schema's
    // declaration (Related, role 0), the instance, Reason 1 the failing row with the slot's index above bit 8, then one SemanticsMask
    // Reason per requirement binder, always present, a zero one keeping its position (F's twins T2, T2z). Eight binders open give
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
        long[] reasons = [(long)LoanRequirement.Uniq, .. Enumerable.Range(1, 8).Select(k => k > 8 - open ? (long)SemanticsMask.Uniq : 0L)]; // Slot a: index 0.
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

    // SPEC 5.7, 15.2.3, 3.3.2 (R7-E4 E4c, labels.md T7): a raw layer's Phantom slot (RawOrigins.Written) and a static Origin at a uniq
    // slot (TypeOrigins) are never judged at one node. A raw layer's Type is a pointer, which has no schema, and its `during` targets the
    // raw Semantics; the slot binding is an AnnotatedType of its own inside the group, whose Type the group shares, so the static check
    // records at the group. Two independent records, one per node.
    [Fact]
    public void ARawLayerAndItsPointeesStaticSlotRecordAtTheirOwnNodes()
    {
        var source = "struct Inner {a}\n    public let item: uniq/i32 during a\nstruct Holder<s/T> {a, b}\n    s is owner or uniq\n    public let item: s/T during a\n" +
            "    let p: raw/(Inner during static) during b\n" + Main;
        var records = DiagnosticCorpus.Check(source).Diagnostics.OrderBy(static x => x.Span?.Start).Select(x => (x.Code, Text(source, x.Span), x.Label));
        (string, string, string?)[] expected =
        [
            (nameof(DiagnosticCode.InvalidOriginBinding_Kd), "raw/(Inner during static) during b", "Origin slot b is Phantom"),
            (nameof(DiagnosticCode.InvalidOriginBinding_Kd), "(Inner during static)", "static cannot supply uniq for Origin slot a"),
        ];
        Assert.Equal(expected, records);
    }

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
