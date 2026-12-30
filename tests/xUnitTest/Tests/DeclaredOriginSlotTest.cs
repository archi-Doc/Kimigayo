// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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

    private const string SlotW = "struct W {origin s}\n    public var items: Array<ref{s}/i32>\n    public init(items: Array<ref{s}/i32>) => self.items = items@move\n";

    private const string VirtualSlotColumns = "Base(Covariant! Invariant Covariant) Far(Covariant! Covariant) Hold(Covariant! Invariant Covariant) Mid(Covariant!)";

    private const string Item = "contract C\n    associate Item{origin a} is i32\nstruct S\n    Self is C\n";

    // An exclusive slot a value may leave empty.
    private const string OptionCell = "struct Cell {origin o}\n    public var v: Option<uniq{o}/i32>\n    public init() => self.v = .None\n";

    // SPEC 8.1.1, 8.1.2 (G1466b): Whole stores its pair's original unannotated, so a pair argument's outer Origin with it.
    private const string Whole = "struct Whole<s/T>\n    s is owner or uniq\n    let item: s/T\n";

    private const string SlotDeclarations = Marker +
        "struct One {origin w}\n    let s: ref{w}/i32\nstruct Both {origin w}\n    let s: ref{w}/i32\n    let u: Option<uniq{w}/ref{w}/i32>\n" +
        "struct Node {origin w}\n    let s: ref{w}/i32\n    let next: Option<uniq{w}/Node{w}>\nstruct Reads {origin w}\n    let r: ref{w}/i32\n    let call: (ref{w}/i32) -> i32\n" +
        "struct Holds<X>\n    let at: X\nstruct Mut<X> {origin w}\n    let u: Option<uniq{w}/X>\n" +
        "struct View<X> {origin w}\n    let r: ref{w}/X\nstruct Two<X> {origin w}\n    let r: ref{w}/Array<X>\n    let u: uniq{w}/Array<X>\n" +
        "struct Pane<X> {origin w}\n    let v: View<X>{w}\nstruct Chain<X> {origin w}\n    let r: ref{w}/X\n    let next: Option<obj/Chain<X>{w}>\n" +
        "struct Reach<X> {origin w}\n    let loan: Loan<ref{w}/X>\n    let p: raw/X\nstruct Pen<X> {origin w}\n    let r: ref{w}/X\n    let p: raw/X\n" +
        "struct Mix<X> {origin w}\n    let r: ref{w}/Array<X>\n    let i: Mut<Array<X>>{w}\nstruct Keep<X> {origin w}\n    let x: X\n    let r: ref{w}/X\n" +
        "struct Pu<s/T, U> {origin w}\n    s is ref or uniq\n    let p: Option<s{w}/Array<U>>\nstruct Ps<s/T, U> {origin w}\n    s is ref\n    let p: Option<s{w}/Array<U>>\nstruct Counted<X> {origin w}\n    let c: rc/Mut<X>{w}\n" +
        "struct Handler<X>\n    let show: (X) -> ()\nstruct Raws<X>\n    let p: raw/X\n    let show: (X) -> ()\nstruct Wrap<X>\n    let h: Handler<X>\nstruct Echo<X>\n    let f: (X) -> X\n" +
        "struct Bag<T>\n    let item: T\n    let eq: (ref/T, ref/T) -> bool\nstruct Duo<X> {origin w}\n    let c: Cb<X, i32>\n    let u: uniq{w}/X\nstruct Strip<X> {origin w}\n    let loan: Loan<uniq{w}/X>\n    let see: ref{w}/X\n" +
        "struct Cord<X> {origin w}\n    let a: ref{w}/uniq{w}/Cel<X>\n    let f: (X) -> ()\nstruct Lean<X> {origin w}\n    let r: ref{w}/Bare<X>\nstruct Slack<X> {origin w}\n    let r: ref{w}/X\n    let b: Bare<X>\n" +
        "struct Reader {origin w}\n    let r: Option<Reads{w}>\nstruct Call<X>\n    let f: (uniq/X) -> ()\n" +
        "struct Give<X>\n    let f: (ref/X) -> ref/X\nstruct Lend<X>\n    let x: X\n    let f: (ref/X) -> ref/X\nstruct Stock<X>\n    let x: X\n    let g: Give<X>\n" +
        "struct Pick<s/T, X>\n    s is ref or uniq\n    let k: Option<s/T>\n    let x: X\n    let f: (ref/X) -> s/X\nstruct Told<X>\n    let x: X\n    let f: ((ref/X) -> ref/X) -> ()\n" +
        "struct Cb<S, T>\n    let f: (uniq/T, S) -> ()\n    let last: Option<S>\n" +
        "struct Cel<T>\n    let p: raw{own}/T\nstruct Bare<T>\n    let p: raw/T\nstruct Outer<T>\n    let c: Option<Cel<T>>\n" +
        "contract Keeper\n    associate Kept\n    associate Cell{origin q}\nstruct Key {origin k}\n    Self is Keeper\n    associate Kept is ref{k}/i32\n    associate Cell{origin q} is ref{q}/i32\n    let r: ref{k}/i32\n" +
        "struct Shelf<T>\n    T is Keeper\n    let key: T\n    let item: T.Kept\nstruct Lent<T> {origin w}\n    T is Keeper\n    let s: ref{w}/i32\n    let item: T.Cell{w}\n" +
        "struct Out {origin w}\n    let r: ref{w}/i32\n    let b: Both{w}\nstruct Mid<X> {origin w}\n    let x: X\n    let r: ref{w}/Mut<X>{w}\nstruct Low<X> {origin w}\n    let m: Mid<X>{w}\n" +
        "struct Far<X> {origin w}\n    let p: raw{own}/ref{w}/X\n" +
        "struct Cur {origin w}\n    let s: ref{w}/i32\n    let p: raw/ref{w}/i32\nstruct Tip {origin w}\n    let r: ref{w}/Cur{w}\nstruct Curs<X> {origin w}\n    let b: Bare<ref{w}/X>\n    let x: X\n" +
        "struct Tells<X> {origin w}\n    let r: ref{w}/Bare<X>\n    let f: (X) -> ()\nstruct Hull<X> {origin w}\n    let t: Tells<X>{w}\n" +
        "struct Cased<X>\n    let b: Bare<X>\nstruct Crate<X>\n    let c: Option<Cased<X>>\nstruct Heap<X> {origin w}\n    let m: Mid<X>{w}\n    let p: raw/X\n" +
        "struct Slot {origin w, origin a}\n    let r: ref{w}/i32\n    let n: ref{a}/i32\n    let p: raw/uniq{a}/ref{w}/i32\nstruct Past<X> {origin w}\n    let r: ref{w}/X\n    let c: ref{w}/Pen<X>{w}\n" +
        "struct Rows<C> {origin w}\n    C is Keeper\n    let r: ref{w}/C\n    let p: raw/C.Kept\nstruct Twin<s/T> {origin w}\n    s is ref or uniq\n    let r: ref{w}/s/T\n    let p: raw/s/T\n" +
        "struct Pr<s/T> {origin w}\n    s is ref or uniq\n    let p: Option<s{w}/T>\n" +
        "open struct Idle<X>\n    public init() => ()\nopen struct Heir {origin w, origin k} : Idle<ref{w}/ref{k}/i32>\n    public init() : base() => ()\n" +
        "struct Grand {origin w, origin k} : Heir{w: w, k: k}\n    public init() : base() => ()\nstruct Leaf {origin w, origin k}\n    let r: ref{w}/Bare<ref{k}/i32>\n";

    [Theory]
    [InlineData("public struct View<T> {origin source}\n    private let data: ref{buffer}/T\n", "buffer", "header", "{origin source}")]
    [InlineData("struct Pair {origin source}\n    let first: ref{source}/i32\n    let second: ref{souce}/i32\n", "souce", "header", "{origin source}")]
    [InlineData("struct Holder<T>\n    let value: ref{source}/T\n", "source", "type", "Holder")]
    [InlineData("struct Outer<T> {origin source}\n    struct Inner\n        let value: ref{sauce}/T\n", "sauce", "type", "Inner")]
    [InlineData("enum Choice<T> {origin source}\n    Some(ref{sorce}/T)\n    None\n", "sorce", "header", "{origin source}")]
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

    // SPEC 11.6: `{self}` in storage is explained by the storage rule, not as an undeclared slot.
    [Fact]
    public void SelfInStorageKeepsTheStorageRule()
    {
        var source = "struct Selfish\n    let value: ref{self}/i32\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.MissingOriginBinding_Kd), error.Code);
        Assert.Equal("self is not a storage Origin", error.Label);
        Assert.Contains("SPEC 11.6", error.Note);
    }

    // A name of another role keeps its role error rather than the undeclared-slot record.
    [Fact]
    public void AFieldLocalSetUsedAsAScalarKeepsItsRoleError()
    {
        var source = "struct View<T> {origin source}\n    public let value: ref{source}/T\nfunc f<T>(inner: View<T>, value: ref{inner}/T) => ()\n" + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.InvalidOriginBinding_Kd), error.Code);
        Assert.Null(error.Label);
    }

    [Fact]
    public void ValidHeadersAndNestedTypesAreAccepted()
    {
        var source = "public struct View<T> {origin source}\n    private let data: ref{source}/T\nstruct Outer<T> {origin source}\n    struct Inner\n        let value: ref{source}/T\n" +
            "enum Choice<T> {origin source}\n    Some(ref{source}/T)\n    None\n" + Main;
        Assert.Empty(DiagnosticCorpus.Check(source).Diagnostics);

        // The projection of a declared slot binds (its ownership is checked by the projection tests).
        var c = MinimalEmissionTest.Analyze("public struct View<T> {origin source}\n    private let data: ref{source}/T\nfunc forward<T>(value: View<T>) -> View<T>{value.source}\n    return value@move\n" + Main);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 15.3.2: after a slot is renamed, each projection of the old name is one record at the slot name, and the mismatch of
    // identically spelled Types that follows from it is not reported as an independent problem. The failed clause fails only itself
    // (SPEC 15.3.3, 23.1.2; H11b-0 B1), so `forward`'s body is checked: `return value`'s transfer, which the repaired twin
    // (`other.buffer outlives value.buffer`) reports too, is independent, and so is the relation of `value` to the declared result Origin, which
    // the caller chooses (SPEC 15.3.4).
    [Fact]
    public void AProjectionOfAnAbsentSlotIsReportedOncePerProjection()
    {
        var source = "public struct Renamed<T> {origin buffer}\n    private let data: ref{buffer}/T\nfunc forward<T>(value: Renamed<T>, other: Renamed<T>) -> Renamed<T>{origin result}\n    other.source outlives value.source\n    return value\n" + Main;
        var records = DiagnosticCorpus.Check(source).Diagnostics;
        var errors = records.Where(static x => x.Code == nameof(DiagnosticCode.InvalidOriginBinding_Kd)).ToArray();
        Assert.Equal(
            [$"{nameof(DiagnosticCode.TransferRequired_Kd)} value", $"{nameof(DiagnosticCode.UnprovenOriginRelation_Kd)} value"],
            records.Where(static x => x.Code != nameof(DiagnosticCode.InvalidOriginBinding_Kd)).Select(x => $"{x.Code} {Text(source, x.Span)}").Order(StringComparer.Ordinal));
        Assert.Equal(2, errors.Length);
        Assert.All(errors, error =>
        {
            Assert.Equal(nameof(DiagnosticCode.InvalidOriginBinding_Kd), error.Code);
            Assert.Equal("source", Text(source, error.Span));
            Assert.Equal("Renamed has no Origin slot source", error.Label);
            Assert.Equal("The Origin slots of Renamed are buffer", error.Note);
            var header = Assert.Single(error.Related!);
            Assert.Equal(("header", "{origin buffer}"), (header.Role, Text(source, header.Span)));
        });
        Assert.NotEqual(errors[0].Span, errors[1].Span);
    }

    // An independent failure in the same function stays visible.
    [Fact]
    public void AnIndependentMismatchBesideAnAbsentSlotIsReported()
    {
        var source = "public struct Renamed<T> {origin buffer}\n    private let data: ref{buffer}/T\nfunc wrong<T>(value: Renamed<T>) -> Renamed<T>{origin result}\n    result outlives value.sorce\n    return 1\n" + Main;
        var errors = DiagnosticCorpus.Check(source).Diagnostics;
        Assert.Equal([nameof(DiagnosticCode.InvalidOriginBinding_Kd), nameof(DiagnosticCode.TypeMismatch_Kd)], errors.Select(static x => x.Code).ToArray());
    }

    // SPEC 23.1.2, 15.3.1 (PLAN G312): a parenthesis or meet whose operand failed, and an associated Type application whose Origin
    // argument failed, rest on that operand, so a written Origin reports each cause once, at the operand: a non-borrow name, an absent
    // slot (also nested, and in a clause) and a missing Name; a meet whose two operands fail keeps both records, and the valid twins bind.
    // The Origin that a body local declares (x) names the local's region, so put's store of its own input is the relation's
    // record at `v` (SPEC 15.3.4, 15.6.5; R7-O3 O3-A removed BU-56's located Unsupported_Kd there, Q13).
    [Theory]
    [InlineData("func f(a: ref/i32, n: i32, b: ref{n and a}/i32) => ()", "InvalidOriginBinding_Kd: n")]
    [InlineData(SlotW + "func f(w: ref/W, b: ref{w.zz}/i32) => ()", "InvalidOriginBinding_Kd: zz")]
    [InlineData(SlotW + "func f(w: ref/W, b: ref{(w.zz)}/i32) => ()", "InvalidOriginBinding_Kd: zz")]
    [InlineData(SlotW + "func f(a: ref/i32, w: ref/W, b: ref{w.zz and a}/i32) => ()", "InvalidOriginBinding_Kd: zz")]
    [InlineData(SlotW + "func f(a: ref/i32, w: ref/W)\n    (w.zz) outlives a\n    ()", "InvalidOriginBinding_Kd: zz")]
    [InlineData(
        SlotW + "func leak(a: ref/i32) -> i32\n    var arr: Array<ref/i32> = []\n    arr.append(a)\n    var w: W{origin x} = W.init(items: arr@move)\n" +
            "    let put = func [] (slot: uniq/Array<ref{x}/i32>, v: ref/i32) => slot@follow.append(v)\n    return 0",
        "UnprovenOriginRelation_Kd: v")]
    [InlineData(SlotW + "func f(n: i32, w: ref/W, b: ref{n and w.zz}/i32) => ()", "InvalidOriginBinding_Kd: n", "InvalidOriginBinding_Kd: zz")]
    [InlineData(Item + "func f(x: ref{origin source}/i32) -> S.Item{(missing)} => 42", "MissingOriginBinding_Kd: missing")]
    [InlineData(SlotW + "func f(a: ref/i32, w: ref/W, b: ref{(a and w.s)}/i32) => ()")]
    [InlineData(Item + "func f(x: ref{origin source}/i32) -> S.Item{(source)} => 42")]
    public void AWrittenOriginReportsEachCauseOnceAtItsOperand(string declarations, params string[] records)
        => Assert.Equal(records, RawPointerSyntaxTest.Records(declarations));

    // A warm rebind of those parents reuses the prerequisite storage.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ParentsRestingOnAFailedOperandRebindWithoutAllocating()
    {
        var c = MinimalEmissionTest.Analyze(SlotW + Item + "func f(n: i32, w: ref/W, b: ref{(n and w.zz)}/i32) -> S.Item{(missing)} => 42\n" + Main);
        var invalid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Bind();
            invalid &= !c.Binding.Result.IsComplete;
        }));
        Assert.True(invalid);
    }

    // SPEC 15.2.3, 15.4.2, 15.4.3 rule 4 (the owner's O-724): `static` binds a slot, written, omitted or by an equality, whatever its Type
    // stores behind it, also in some Semantics case only (Holder, Whole) or through an owning iterator (Keep2); a value fits such a slot
    // as it fits any other, so an exclusive borrow of a finite Origin never does.
    [Theory]
    [InlineData("struct Keep2 {origin a}\n    let it: DictionaryOwningIterator<i32, uniq{a}/i32>\nfunc keep(x: Keep2{static}) => ()", "")]
    [InlineData(Whole + "struct User {origin r}\n    let h: Whole<uniq{r}/i32>\nfunc keep(x: User{static}) => ()", "")]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "func lent(h: Holder<uniq{origin r}/i32>{static}) => ()", "")]
    [InlineData(OptionCell + "func f(x: Cell{static})\n    ()", "")]
    [InlineData(OptionCell + "func f() -> Cell => Cell.init()\nfunc k()\n    var x = 1\n    var c = f()\n    c.v = .Some(x@uniq)\n    _ = c@move", "")]
    [InlineData(OptionCell + "func f(x: uniq{origin b}/i32) -> Cell{static}\n    var c = Cell.init()\n    c.v = .Some(x@move)\n    return c@move", "UnprovenOriginRelation_Kd: c@move")]
    [InlineData(
        OptionCell + "func hold<T>(x: T) -> (() -> i32)\n    T is Owned\n    return func [x@move] () -> i32 => 0\nfunc f(x: uniq{origin b}/i32) -> (() -> i32)\n    var c = Cell.init()\n    c.v = .Some(x@move)\n    return hold(c@move)",
        "UnprovenConstraint_Kd: hold(c@move)")]
    public void StaticBindsASlotWhateverItsTypeStores(string declarations, string records)
        => Assert.Equal(records, string.Join(" | ", RawPointerSyntaxTest.Records(declarations)));

    // SPEC 15.2.3, 15.3.5, 15.4.2, 23.1.2 (the owner's O-724): a slot that a stored projection reaches, or a Type behind it, binds to
    // `static` as any other, and an independent record beside it stays. Each row: the corpus twin's name (artifacts/units/g1466p2r), its
    // subject, the label from SPEC (V valid, I invalid) and its records as Code@line:col (empty when accepted).
    [Theory]
    [InlineData("probes/s4-i", "15.3.5 SP case 1 (constructed, uniq)", "V", "", "struct Lent<I> {origin k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem{k}>\n\nstruct Cu\n    Self is LendingIterator\n    associate LendingIterator.LentItem{origin step} is uniq{step}/i32\n    let value: i32\n    public func next(self: uniq{origin step}/Self) -> Option<Self.LentItem{step}> => .None\n\nfunc keep(x: Lent<Cu>{static}) => ()\n\npublic func main() => ()\n")]
    [InlineData("c2c/q-v", "15.3.5 SP subject Origin, no other use", "V", "", "struct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct Cu {origin at}\n    Self is Iterator\n    associate Iterator.Item is ref{at}/i32\n    let value: uniq{at}/i32\n    public func next(self: uniq/Self) -> Option<ref{at}/i32> => .None\n\nstruct User {origin a}\n    let keep: Keep<Cu{a}>\n\nfunc hold(x: User{static}) => ()\n\npublic func main() => ()\n")]
    [InlineData("c2c/hold", "15.3.5 SP subject Origin, case 1", "V", "", "struct Tag {origin at}\n    Self is Iterator\n    associate Iterator.Item is uniq{at}/i32\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq{at}/i32> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct User {origin a}\n    let keep: Keep<Tag{a}>\n\nfunc hold(x: User{static}) => ()\n\npublic func main() => ()\n")]
    [InlineData("g1676/s2f-i", "15.3.5 SP G1676 parameter", "V", "", "contract Sel<T>\n    associate Item{origin step}\n\nstruct D\n    Self is Sel<i32>\n    Self is Sel<i64>\n    associate Sel<i32>.Item{origin step} is uniq{step}/i32\n    associate Sel<i64>.Item{_} is i32\n\nstruct User<U> {origin a}\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item{a}>\n\nfunc hold(x: User<i32>{static}) => ()\n\nConsole.writeLine(\"ok\")\n")]
    [InlineData("c2c/erroth-i", "23.1.2 independent of another premise error", "I", "InvalidConstraint_Kd@11:5", "struct Lent<I> {origin k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem{k}>\n\nfunc g<J, K>(x: Lent<J>{static}, k: Option<K>)\n    J is LendingIterator\n    J is Owned\n    K is Iterator\n    K.(Iterator).Item is i32\n    K.(Iterator).Item is u8\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/errp-i", "23.1.2 a failed refinement", "I", "UnresolvedBinding_Kd@1:35", "contract BadPar: LendingIterator, Bogus\n\nstruct Lent<I> {origin k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem{k}>\n\nfunc g<J>(x: Lent<J>{static})\n    J is BadPar\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-fty-r", "15.2.3 reader: a Function Type Field's parameter (reach probe, no projection)", "V", "", "struct U {origin k}\n    let r: uniq{k}/i32\n\nstruct S\n    let f: (U{static}) -> i32\n\npublic func main() => ()\n")]
    [InlineData("c/c-nmf-i", "15.3.5 SP (c) a premise with a formation Type", "I", "InvalidConstraint_Kd@9:6 InvalidOriginBinding_Kd@12:25", "contract FF\n    associate P{origin a} for ref{a}/Self\n\nstruct HoldF<I> {origin k}\n    I is FF\n    I is Owned\n    let item: Option<I.(FF).P{k}>\n\nfunc f<J>(x: HoldF<J>{static})\n    J is FF\n    J is Owned\n    J.(FF).P{static} is uniq{static}/i32\n    return\n\npublic func main() => ()\n")]
    public void StoredProjectionCoverageRowsKeepTheirCells(string row, string section, string label, string cell, string source)
    {
        Assert.True(row.Length > 0 && section.Length > 0 && label is "V" or "I");
        Assert.Equal(cell, string.Join(' ', DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code}@{At(source, x.Span)}")));
    }

    // SPEC 15.3.5 and R7-M265's Occurrence (PLAN G1466 part 2, C round 1's R10; G1883's c3): the columns of a slot only stored projections
    // reach, read from its declaration's schema as "Variance, whether it is stored in some case, Occurrence's unconditional part, its first
    // binder": an unresolved projection's Origin argument is an invariant occurrence in every case and no stored use (PLAN G2270), and a
    // slot no position reaches has an occurrence in every case (DECISIONS R7-M280).
    [Theory]
    [InlineData("c2c/g-i", "Lent", "Invariant False True -1", "struct Lent<I> {origin k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem{k}>\n")]
    [InlineData("c2c/hold", "User", "Invariant False True -1", "struct Tag {origin at}\n    Self is Iterator\n    associate Iterator.Item is uniq{at}/i32\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq{at}/i32> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct User {origin a}\n    let keep: Keep<Tag{a}>\n")]
    public void StoredProjectionSlotKeepsItsColumns(string row, string declaration, string cell, string source)
    {
        var c = CompilationTestHelper.BindSuccess(source);
        var slot = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single(x => x.Name == declaration).SymbolOf()!.Schema!.Origins[0];
        Assert.True(row.Length > 0);
        Assert.Equal(cell, $"{slot.Variance} {!slot.Stored.IsNone} {slot.Occurrence.Unconditional} {slot.Occurrence.Binders.Next(0)}");
    }

    // SPEC 15.6, 15.6.3, 15.6.4 (PLAN G3008): what stands at each position of a Type, by what its declarations put at their slots: shared layers alone,
    // or one that is written through in some case or may be ("uniq": an abstract part, one behind a raw layer of a Field,
    // one that nothing stored shows, and such a slot of a nested declaration); `!` where a call that is given the whole may write there: not
    // where the outermost borrow layer above it is a shared one (`rc` and `arc` too), whatever the declaration does not show below it. What stands
    // past a shared layer below an exclusive one, the Type's own or a slot's, is replaced with that layer's whole value. At a declaration's slot
    // each way to it that the Fields show counts, a nested declaration's (Pane, Chain) and a Loan's (Reach) included: all of them past a shared
    // layer (View, Past), or some not (Two, Mix, Keep, Pen, whose raw layer counts as a `uniq`, and Pu, whose pair may be `uniq`). What no Field shows to be stored stands where the value
    // stands (Marker), through a nested declaration too (Heir, Grand). What a stored callable's signature names is written past any layer
    // where the signature gives a value at an Origin of the call (Give, Lend, Stock, Pick), and is no such place else (Reads, Cb, Bag, Raws, and Told,
    // whose callable inside the signature gives to the function called). What such signatures alone name, the value does not hold ("none": Handler, Wrap, Echo, Call, Give, Cb's T).
    [Theory]
    [InlineData("v: ref{origin b}/ref{origin a}/i32", "shared shared")]
    [InlineData("v: uniq{origin b}/ref{origin a}/i32", "uniq uniq!")]
    [InlineData("v: ref{origin c}/uniq{origin b}/ref{origin a}/i32", "shared uniq uniq")]
    [InlineData("v: uniq{origin b}/ref{origin d}/ref{origin a}/i32", "uniq uniq! uniq!")]
    [InlineData("v: ref{origin c}/uniq{origin b}/ref{origin d}/ref{origin a}/i32", "shared uniq uniq uniq")]
    [InlineData("v: uniq{origin b}/Holds<ref{origin d}/ref{origin a}/i32>", "uniq uniq! uniq!")]
    [InlineData("v: Mut<ref{origin d}/ref{origin a}/i32>{origin b}", "uniq uniq! uniq!")]
    [InlineData("v: ref{origin c}/Mut<ref{origin d}/ref{origin a}/i32>{origin b}", "shared uniq uniq uniq")]
    [InlineData("v: ref{origin b}/Array<ref{origin a}/i32>", "shared shared")]
    [InlineData("v: ref{origin b}/uniq{origin d}/Array<ref{origin a}/i32>", "shared uniq uniq")]
    [InlineData("v: uniq{origin b}/ref{origin d}/Array<ref{origin a}/i32>", "uniq uniq! uniq!")]
    [InlineData("v: uniq{origin b}/Option<ref{origin d}/Array<ref{origin a}/i32>>", "uniq uniq! uniq!")]
    [InlineData("v: uniq{origin b}/Array<ref{origin d}/Array<ref{origin a}/i32>>", "uniq uniq! uniq!")]
    [InlineData("v: UniqSlice<ref{origin d}/Array<ref{origin a}/i32>>{origin b}", "uniq uniq! uniq!")]
    [InlineData("v: Two<ref{origin a}/i32>{origin b}", "uniq uniq!")]
    [InlineData("v: View<uniq{origin d}/Array<ref{origin a}/i32>>{origin b}", "shared uniq uniq")]
    [InlineData("v: uniq{origin c}/View<uniq{origin d}/Array<ref{origin a}/i32>>{origin b}", "uniq uniq! uniq! uniq!")]
    [InlineData("v: Pane<uniq{origin d}/Array<ref{origin a}/i32>>{origin b}", "shared uniq uniq")]
    [InlineData("v: Chain<uniq{origin d}/Array<ref{origin a}/i32>>{origin b}", "shared! uniq uniq")]
    [InlineData("v: Reach<uniq{origin d}/Array<ref{origin a}/i32>>{origin b}", "shared uniq! uniq!")]
    [InlineData("v: Pen<uniq{origin d}/Array<ref{origin a}/i32>>{origin b}", "shared uniq! uniq!")]
    [InlineData("v: Past<uniq{origin d}/Array<ref{origin a}/i32>>{origin b}", "shared uniq uniq")]
    [InlineData("v: Slot{w: origin b, a: origin a}", "uniq! uniq!")]
    [InlineData("v: Mix<ref{origin a}/i32>{origin b}", "uniq uniq!")]
    [InlineData("v: Strip<ref{origin d}/Array<ref{origin a}/i32>>{origin b}", "uniq uniq! uniq!")]
    [InlineData("v: Array<ref{origin b}/Mut<ref{origin a}/i32>{origin d}>", "shared uniq uniq")]
    [InlineData("v: Dictionary<i32, ref{origin b}/Mut<ref{origin a}/i32>{origin d}>", "shared uniq uniq")]
    [InlineData("v: Keep<uniq{origin d}/Array<ref{origin a}/i32>>{origin b}", "shared uniq uniq!")]
    [InlineData("v: Keep<ref{origin e}/Mut<ref{origin a}/i32>{origin d}>{origin b}", "shared shared uniq uniq")]
    [InlineData("v: Pu<uniq{origin e}/i32, ref{origin a}/i32>{origin b}", "uniq uniq! uniq!")]
    [InlineData("v: Ps<ref{origin e}/i32, uniq{origin d}/ref{origin a}/i32>{origin b}", "shared uniq! uniq uniq")]
    [InlineData("v: rc/Mut<ref{origin a}/i32>{origin b}", "uniq uniq")]
    [InlineData("v: arc/Mut<ref{origin a}/i32>{origin b}", "uniq uniq")]
    [InlineData("v: uniq{origin c}/(rc/Mut<ref{origin a}/i32>{origin b})", "uniq uniq! uniq!")]
    [InlineData("v: Counted<ref{origin a}/i32>{origin b}", "uniq uniq")]
    [InlineData("v: Loan<uniq{origin b}/ref{origin d}/Array<ref{origin a}/i32>>", "uniq uniq! uniq!")]
    [InlineData("v: Loan<ref{origin b}/ref{origin a}/i32>", "shared shared")]
    [InlineData("v: ref{origin b}/obj/One", "shared shared")]
    [InlineData("v: Slice<ref{origin a}/i32>{origin b}", "shared shared")]
    [InlineData("v: UniqSlice<ref{origin a}/i32>{origin b}", "uniq uniq!")]
    [InlineData("v: ref{origin c}/UniqSlice<ref{origin a}/i32>", "shared uniq uniq")]
    [InlineData("v: One{origin a}", "shared")]
    [InlineData("v: Both{origin a}", "uniq!")]
    [InlineData("v: Node{origin a}", "uniq!")]
    [InlineData("v: Reads{origin a}", "shared!")]
    [InlineData("v: ref{origin b}/Reads{origin a}", "shared shared")]
    [InlineData("v: ref{origin b}/uniq{origin c}/Reads{origin a}", "shared uniq uniq")]
    [InlineData("v: ref{origin b}/Reader{origin a}", "shared shared")]
    [InlineData("v: Handler<ref{origin a}/i32>", "none")]
    [InlineData("v: Handler<uniq{origin d}/Array<ref{origin a}/i32>>", "none none!")]
    [InlineData("v: uniq{origin b}/Handler<ref{origin d}/uniq{origin a}/i32>", "uniq none! none!")]
    [InlineData("v: ref{origin b}/Wrap<ref{origin a}/i32>", "shared none")]
    [InlineData("v: Echo<ref{origin a}/i32>", "none!")]
    [InlineData("v: Bag<ref{origin a}/i32>", "shared!")]
    [InlineData("v: ref{origin b}/Bag<ref{origin a}/i32>", "shared shared")]
    [InlineData("v: ref{origin b}/Call<ref{origin a}/i32>", "shared none")]
    [InlineData("v: ref{origin b}/Cb<ref{origin a}/i32, ref{origin d}/i32>", "shared shared none")]
    [InlineData("v: Duo<ref{origin a}/i32>{origin b}", "uniq uniq!")]
    [InlineData("v: ref{origin b}/Cord<ref{origin a}/i32>{origin d}", "shared uniq uniq")]
    [InlineData("v: Cel<ref{origin a}/i32>", "uniq!")]
    [InlineData("v: ref{origin b}/Cel<ref{origin a}/i32>", "shared shared")]
    [InlineData("v: ref{origin b}/Outer<ref{origin a}/i32>", "shared shared")]
    [InlineData("v: ref{origin b}/Marker<ref{origin a}/i32>", "shared uniq")]
    [InlineData("v: ref{origin b}/Bare<ref{origin a}/i32>", "shared shared")]
    [InlineData("v: ref{origin b}/Raws<ref{origin a}/i32>", "shared shared")]
    [InlineData("v: Lean<ref{origin a}/i32>{origin b}", "shared shared")]
    [InlineData("v: ref{origin b}/Slack<ref{origin a}/i32>{origin d}", "shared shared shared")]
    [InlineData("v: Heir", "uniq! uniq!")]
    [InlineData("v: Grand", "uniq! uniq!")]
    [InlineData("v: Leaf", "shared shared")]
    [InlineData("v: ref{origin b}/Shelf<Key{origin a}>", "shared shared shared")]
    [InlineData("v: ref{origin c}/Lent<Key{origin a}>{origin b}", "shared shared shared shared")]
    [InlineData("v: ref{origin c}/Pr<ref{origin d}/ref{origin a}/i32>{origin b}", "shared uniq shared shared")]
    [InlineData("v: s/U", "uniq uniq!")]
    [InlineData("v: ref{origin b}/r/V", "shared shared uniq")]
    [InlineData("v: K", "uniq!")]
    [InlineData("v: K.Cell{a}, w: ref{origin a}/i32", "uniq! uniq!")]
    [InlineData("v: ref{origin b}/K.Cell{a}, w: ref{origin a}/i32", "shared uniq uniq")]
    [InlineData("v: uniq{origin b}/K", "uniq uniq!")]
    [InlineData("v: uniq{origin b}/ref{origin a}/K", "uniq uniq! uniq!")]
    [InlineData("v: Option<ref{origin b}/K>", "shared uniq")]
    [InlineData("v: ref{origin b}/Array<K>", "shared uniq")]
    [InlineData("v: rc/Holds<K>", "uniq")]
    [InlineData("v: View<K>{origin b}", "shared uniq")]
    [InlineData("v: ref{origin b}/Bare<K>", "shared uniq")]
    [InlineData("v: ref{origin b}/Cel<K>", "shared uniq")]
    [InlineData("v: ref{origin b}/Cb<K, i32>", "shared uniq")]
    [InlineData("v: ref{origin b}/Cb<i32, K>", "shared none")]
    [InlineData("v: ref{origin b}/Give<ref{origin a}/i32>", "shared none!")]
    [InlineData("v: ref{origin b}/Lend<ref{origin a}/i32>", "shared shared!")]
    [InlineData("v: ref{origin b}/Stock<ref{origin a}/i32>", "shared shared!")]
    [InlineData("v: ref{origin b}/Pick<ref{origin e}/i32, ref{origin a}/i32>", "shared shared shared!")]
    [InlineData("v: ref{origin b}/Told<ref{origin a}/i32>", "shared shared")]
    public void ADeclarationSaysWhatStandsAtASlot(string parameter, string places)
    {
        var c = CompilationTestHelper.BindSuccess($"{SlotDeclarations}func f<s/U, r/V, K>({parameter}) -> i32\n    s is ref or uniq\n    r is ref\n    K is Keeper\n    return 1\n{Main}");
        var type = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[0].Type.TypeOf()!;
        Assert.Equal(places, string.Join(" ", c.Types.Positions(type).ToArray().Select(static x => (!x.Held ? "none" : x.Shared ? "shared" : "uniq") + (x.Takes ? "!" : string.Empty))));
    }

    // SPEC 15.6.4 (PLAN G3404): a callable that is given the whole may write at a place where one way to it is both written through and past no shared
    // layer. A slot joins its ways: that one of them is exclusive, a signature's or `obj/`'s variance or one past a shared layer, makes the inline one no
    // such way (`Reads`, `Mid`), however deep the declarations nest; one above the shared layer is such a way for what stands past it, which is replaced with it (`Far`, `Mut`, `Bare`); a signature that gives a value at an Origin
    // of its call writes itself (`Lend`). A raw layer of a Field is such a way as a `uniq` is, whatever stands beside it (`Cur`, `Slack`, `Pen`, `Slot`; a pair and a
    // projection behind it: `Twin`, `Rows`), but not past a shared layer (`Tip`, `Lean`, `Past`).
    [Theory]
    [InlineData("v: Both{origin a}", "written")]
    [InlineData("v: Out{origin a}", "written")]
    [InlineData("v: Reads{origin a}", "taken")]
    [InlineData("v: uniq{origin b}/Reads{origin a}", "- written")]
    [InlineData("v: ref{origin b}/Both{origin a}", "- -")]
    [InlineData("v: obj/One{origin a}", "taken")]
    [InlineData("v: obj/Both{origin a}", "written")]
    [InlineData("v: Mid<ref{origin a}/i32>{origin b}", "- taken")]
    [InlineData("v: Mid<uniq{origin d}/ref{origin a}/i32>{origin b}", "- taken written")]
    [InlineData("v: Low<ref{origin a}/i32>{origin b}", "- taken")]
    [InlineData("v: Two<ref{origin a}/i32>{origin b}", "- written")]
    [InlineData("v: Keep<K>{origin b}", "- written")]
    [InlineData("v: Bag<ref{origin a}/i32>", "taken")]
    [InlineData("v: Lend<ref{origin a}/i32>", "written")]
    [InlineData("v: ref{origin b}/Lend<ref{origin a}/i32>", "- written")]
    [InlineData("v: Far<ref{origin a}/i32>{origin b}", "written written")]
    [InlineData("v: Mut<ref{origin d}/ref{origin a}/i32>{origin b}", "- written written")]
    [InlineData("v: Cel<ref{origin a}/i32>", "written")]
    [InlineData("v: Marker<ref{origin a}/i32>", "written")]
    [InlineData("v: Cur{origin a}", "written")]
    [InlineData("v: ref{origin b}/Cur{origin a}", "- -")]
    [InlineData("v: Tip{origin a}", "taken")]
    [InlineData("v: Bare<ref{origin a}/i32>", "written")]
    [InlineData("v: Bare<ref{origin b}/ref{origin a}/i32>", "written written")]
    [InlineData("v: Raws<ref{origin a}/i32>", "written")]
    [InlineData("v: Pen<ref{origin a}/i32>{origin b}", "- written")]
    [InlineData("v: Pen<ref{origin d}/uniq{origin e}/ref{origin a}/i32>{origin b}", "- written written written")]
    [InlineData("v: ref{origin c}/Pen<uniq{origin d}/ref{origin a}/i32>{origin b}", "- - - -")]
    [InlineData("v: Slot{w: origin b, a: origin a}", "written written")]
    [InlineData("v: Twin<uniq{origin d}/ref{origin a}/i32>{origin b}", "- written written")]
    [InlineData("v: Rows<Key{origin a}>{origin b}", "- written")]
    [InlineData("v: Past<uniq{origin d}/ref{origin a}/i32>{origin b}", "- - -")]
    [InlineData("v: Slack<ref{origin a}/i32>{origin b}", "- written")]
    [InlineData("v: Lean<ref{origin a}/i32>{origin b}", "- -")]
    [InlineData("v: Curs<ref{origin a}/i32>{origin b}", "written written")]
    [InlineData("v: Hull<ref{origin a}/i32>{origin b}", "- -")]
    [InlineData("v: Crate<ref{origin a}/i32>", "written")]
    [InlineData("v: ref{origin b}/Crate<ref{origin a}/i32>", "- -")]
    [InlineData("v: Heap<ref{origin a}/i32>{origin b}", "- written")]
    [InlineData("v: Reader{origin a}", "taken")]
    public void OneWayIsWrittenThroughAndPastNoSharedLayer(string parameter, string places)
    {
        var c = CompilationTestHelper.BindSuccess($"{SlotDeclarations}func f<K>({parameter}) -> i32\n    K is Keeper\n    return 1\n{Main}");
        var type = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[0].Type.TypeOf()!;
        Assert.Equal(places, string.Join(" ", c.Types.Positions(type).ToArray().Select(static x => x.Written ? "written" : x.Takes ? "taken" : "-")));
    }

    // SPEC 15.3.5, 15.6 (PLAN G4072): a projection that a declaration stores stands beside its arguments, where the declaration puts it, as the Type that it is at the
    // value's Type: `Fill` shows `w` behind a Slice, and `Desk` an exclusive reference to it. So it does through a nested declaration (`Hall`), a base (`Heir`), an
    // Option, a shared layer (`Lens`) and a raw one, of the Field (`Raws`) or of the Type that it is (`Pen`), which does not count in an argument (`Twin`). What its
    // subject names stands there too: where no other Field names it (`Alone`), and behind the raw layer beside its own place (`Raws`). Of an abstract subject it is an
    // abstract part of its own; where it is a number it is none. `*`: written, `!`: taken, `-`: not held.
    [Theory]
    [InlineData("Desk<Fill{a: a, w: w}>", "a! w a w*")]
    [InlineData("Alone<Fill{a: a, w: w}>", "a! w a w*")]
    [InlineData("Hall<Fill{a: a, w: w}>", "a! w a w*")]
    [InlineData("Heir<Fill{a: a, w: w}>", "a! w a w*")]
    [InlineData("Maybe<Fill{a: a, w: w}>", "a! w a w*")]
    [InlineData("Lens<Fill{a: a, w: w}>{b}", "b a! w a w")]
    [InlineData("Raws<Fill{a: a, w: w}>", "a* w* a* w*")]
    [InlineData("Desk<Pen{w}>", "w! w*")]
    [InlineData("Twin<Pen{w}, raw/ref{w}/i32>", "w")]
    [InlineData("Desk<Count{w}>", "w-")]
    [InlineData("Desk<K>", "K* K.Kept*")]
    [InlineData("Desk<Tree{w}>", "w! w")]
    [InlineData("Pair<Pen{w}, Pen{w}>", "w! w*")]
    [InlineData("Pair<Pen{a}, Pen{w}>", "a! w! a* w*")]
    public void AStoredProjectionStandsWhereItsDeclarationPutsIt(string type, string places)
    {
        const string declarations = """
            contract Keeper
                associate Kept
            struct Fill {origin a, origin w}
                Self is Keeper
                associate Keeper.Kept is uniq{a}/ref{w}/i32
                let r: Slice<ref{w}/i32>{a}
            struct Pen {origin w}
                Self is Keeper
                associate Keeper.Kept is raw/ref{w}/i32
                let r: ref{w}/i32
            struct Count {origin w}
                Self is Keeper
                associate Keeper.Kept is i32
                let f: (ref{w}/i32) -> bool
            struct Tree {origin w}
                Self is Keeper
                associate Keeper.Kept is Option<rc/Desk<Tree{w}>>
                let r: ref{w}/i32
            struct Desk<C>
                C is Keeper
                let kind: C
                let item: C.Kept
            struct Alone<C>
                C is Keeper
                let item: C.Kept
            struct Hall<C>
                C is Keeper
                let desk: Desk<C>
            open struct Page<X>
                let item: X
            open struct Sheet<C> : Page<C.Kept>
                C is Keeper
            struct Heir<C> : Sheet<C>
                C is Keeper
                let kind: C
            struct Maybe<C>
                C is Keeper
                let kind: C
                let item: Option<C.Kept>
            struct Lens<C> {origin b}
                C is Keeper
                let kind: C
                let item: ref{b}/C.Kept
            struct Raws<C>
                C is Keeper
                let kind: C
                let item: raw/C.Kept
            struct Twin<C, I>
                let kind: C
                let item: I
            struct Pair<A, B>
                A is Keeper
                B is Keeper
                let left: Desk<A>
                let right: Desk<B>

            """;
        var c = CompilationTestHelper.BindSuccess($"{declarations}func f<K>(x: ref{{origin a}}/i32, y: ref{{origin w}}/i32, z: ref{{origin b}}/i32, v: {type}) -> i32\n    K is Keeper\n    return 1\n{Main}");
        var whole = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[3].Type.TypeOf()!;
        Assert.Equal(places, string.Join(" ", c.Types.Positions(whole).ToArray().Select(static x => $"{x.Origin?.Name ?? x.Hidden!.ToString()}{(!x.Held ? "-" : x.Written ? "*" : x.Takes ? "!" : string.Empty)}")));
    }

    // The same of two declarations that name each other through a callable Field, in either order of them: what A's Field gives, B has by its A.
    [Theory]
    [InlineData("(ref/ref{w}/i32) -> ref/B{w}", "shared shared!")]
    [InlineData("(ref/B{w}) -> i32", "shared shared")]
    public void WhatASignatureGivesDoesNotHangOnTheOrderOfDeclarations(string field, string places)
    {
        string[] declarations = [$"struct A {{origin w}}\n    let r: ref{{w}}/i32\n    let f: {field}\n", "struct B {origin w}\n    let a: A{w}\n"];
        foreach (var source in new[] { declarations[0] + declarations[1], declarations[1] + declarations[0] })
        {
            var c = CompilationTestHelper.BindSuccess($"{source}func f(v: ref{{origin b}}/A{{origin a}}, w: ref{{b}}/B{{a}}) -> i32 => 1\n{Main}");
            var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f");
            Assert.All(f.Parameters, x => Assert.Equal(places, string.Join(" ", c.Types.Positions(x.Type.TypeOf()!).ToArray().Select(static x => (x.Shared ? "shared" : "uniq") + (x.Takes ? "!" : string.Empty)))));
        }
    }

    // SPEC 15.3.5, Virtual slots (PLAN G3447, G3474): what a virtual's Constraints fix in its declaration's Type slots, and what each declaration that
    // passes its own parameter on takes from that, in either order of them: the variance and whether the argument keeps its per-call Origins (`!`).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatAVirtualsConstraintFixesReachesEachDeclarationThatPassesItsParameterOn(bool reverse)
    {
        var c = CompilationTestHelper.BindSuccess(VirtualSlots(reverse) + Main);
        Assert.Equal(VirtualSlotColumns, Columns(c));
    }

    // The same slots again: a warm bind joins what the Constraints name from nothing (Binding.Origins.Schemas' reset) and allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AVirtualsConstraintsRebindWithoutAllocating()
    {
        var c = CompilationTestHelper.BindSuccess(VirtualSlots(reverse: false) + "func f(h: objref/Mid<(ref/i32) -> ref{static}/i32>, x: ref{origin w}/i32) -> objref/Mid<(ref/i32) -> ref{w}/i32> => h\n" + Main);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid);
        Assert.Equal(VirtualSlotColumns, Columns(c));
    }

    // The work of the slots' fixed point, the rows of positions that it asks included, is linear in the declarations, whether each reads the next one or the last.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSlotsFixedPointIsLinearInTheDeclarations(bool reverse)
    {
        var (few, many) = (Work(40), Work(80));
        Assert.InRange(few.Visits, 80, 400);
        Assert.InRange(many.Visits, few.Visits + 40, (int)(few.Visits * 2.2));
        Assert.InRange(many.Rows, few.Rows + 40, (int)(few.Rows * 2.2));

        (int Visits, int Rows) Work(int size)
        {
            var declarations = Enumerable.Range(0, size).Select(static i => $"struct S{i}<X>\n    let x: X\n    let n: S{i + 1}<X>\n    let g: (ref/S{i + 1}<X>) -> ()\n");
            var empty = CompilationTestHelper.BindSuccess(Main).Binding.SlotWork;
            var work = CompilationTestHelper.BindSuccess($"{string.Concat(reverse ? declarations.Reverse() : declarations)}struct S{size}<X>\n    let x: X\n    let f: (ref/X) -> ref/X\n{Main}").Binding.SlotWork;
            return (work.Visits - empty.Visits, work.Rows - empty.Rows);
        }
    }

    // Base's virtuals name T beside no Origin of a call, U beside one, and X in no Constraint; Mid derives from it, Hold and Far hold it, Far by Hold.
    private static string VirtualSlots(bool reverse)
    {
        string[] declarations =
        [
            "contract Has<G>\n",
            "open struct Base<T, U, X>\n    public let t: Option<T>\n    public let u: Option<U>\n    public let x: Option<X>\n    public init()\n        self.t = .None\n        self.u = .None\n        self.x = .None\n" +
            "    public virtual func keep(self: objref/Self) -> i32\n        T is Owned\n        return 0\n    public virtual func fix(self: objref/Self, x: ref{origin e}/i32) -> i32\n        U is Has<ref{e}/i32>\n        return 0\n",
            "open struct Mid<A>: Base<A, i32, i32>\n    public init() => ()\n",
            "struct Hold<A, B, C> {origin h}\n    public let b: objref{h}/Base<A, B, C>\n",
            "struct Far<A, B> {origin h}\n    public let b: Hold<Option<A>, i32, B>{h}\n",
        ];
        return string.Concat(reverse ? declarations.Reverse() : declarations);
    }

    private static string Columns(Compilation c)
        => string.Join(' ', KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().OrderBy(static x => x.Name, StringComparer.Ordinal).Select(static x =>
            $"{x.Name}({string.Join(' ', x.SymbolOf()!.Schema!.GenericSlots.Select(static slot => slot.OriginVariance + (slot.KeepsQuantification ? "!" : string.Empty)))})"));

    // A record's 1-based line:column, as the corpus cells write it.
    private static string At(string source, SourceSpan? span)
    {
        var start = span?.Start ?? 0;
        var line = 1 + source.AsSpan(0, start).Count('\n');
        return $"{line}:{start - (start == 0 ? -1 : source.LastIndexOf('\n', start - 1))}";
    }

    private static string Text(string source, SourceSpan? span) => span is { } value ? source.Substring(value.Start, value.Length) : string.Empty;
}
