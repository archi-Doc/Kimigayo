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

    private const string SlotW = "struct W {s}\n    public var items: Array<ref/i32 during s>\n    public init(items: Array<ref/i32 during s>) => self.items = items@move\n";

    private const string VirtualSlotColumns = "Base(Covariant! Invariant Covariant) Far(Covariant! Covariant) Hold(Covariant! Invariant Covariant) Mid(Covariant!)";

    private const string Item = "contract C\n    associate Item(a) is i32\nstruct S\n    Self is C\n";

    // An exclusive slot a value may leave empty.
    private const string OptionCell = "struct Cell {o}\n    public var v: Option<uniq/i32 during o>\n    public init() => self.v = .None\n";

    // SPEC 8.1.1, 8.1.2 (G1466b): Whole stores its pair's original unannotated, so a pair argument's outer Origin with it.
    private const string Whole = "struct Whole<s/T>\n    s is owner or uniq\n    let item: s/T\n";

    private const string SlotDeclarations = Marker +
        "struct One {w}\n    let s: ref/i32 during w\nstruct Both {w}\n    let s: ref/i32 during w\n    let u: Option<uniq/(ref/i32 during w) during w>\n" +
        "struct Node {w}\n    let s: ref/i32 during w\n    let next: Option<uniq/(Node during w) during w>\nstruct Reads {w}\n    let r: ref/i32 during w\n    let call: (ref/i32 during w) -> i32\n" +
        "struct Holds<X>\n    let at: X\nstruct Mut<X> {w}\n    let u: Option<uniq/X during w>\n" +
        "struct View<X> {w}\n    let r: ref/X during w\nstruct Two<X> {w}\n    let r: ref/Array<X> during w\n    let u: uniq/Array<X> during w\n" +
        "struct Pane<X> {w}\n    let v: View<X> during w\nstruct Chain<X> {w}\n    let r: ref/X during w\n    let next: Option<obj/(Chain<X> during w)>\n" +
        "struct Reach<X> {w}\n    let loan: Loan<ref/X during w>\n    let p: raw/X\nstruct Pen<X> {w}\n    let r: ref/X during w\n    let p: raw/X\n" +
        "struct Mix<X> {w}\n    let r: ref/Array<X> during w\n    let i: Mut<Array<X>> during w\nstruct Keep<X> {w}\n    let x: X\n    let r: ref/X during w\n" +
        "struct Pu<s/T, U> {w}\n    s is ref or uniq\n    let p: Option<s/Array<U> during w>\nstruct Ps<s/T, U> {w}\n    s is ref\n    let p: Option<s/Array<U> during w>\nstruct Counted<X> {w}\n    let c: rc/(Mut<X> during w)\n" +
        "struct Handler<X>\n    let show: (X) -> ()\nstruct Raws<X>\n    let p: raw/X\n    let show: (X) -> ()\nstruct Wrap<X>\n    let h: Handler<X>\nstruct Echo<X>\n    let f: (X) -> X\n" +
        "struct Bag<T>\n    let item: T\n    let eq: (ref/T, ref/T) -> bool\nstruct Duo<X> {w}\n    let c: Cb<X, i32>\n    let u: uniq/X during w\nstruct Strip<X> {w}\n    let loan: Loan<uniq/X during w>\n    let see: ref/X during w\n" +
        "struct Cord<X> {w}\n    let a: ref/(uniq/Cel<X> during w) during w\n    let f: (X) -> ()\nstruct Lean<X> {w}\n    let r: ref/Bare<X> during w\nstruct Slack<X> {w}\n    let r: ref/X during w\n    let b: Bare<X>\n" +
        "struct Reader {w}\n    let r: Option<Reads during w>\nstruct Call<X>\n    let f: (uniq/X) -> ()\n" +
        "struct Give<X>\n    let f: (ref/X) -> ref/X\nstruct Lend<X>\n    let x: X\n    let f: (ref/X) -> ref/X\nstruct Stock<X>\n    let x: X\n    let g: Give<X>\n" +
        "struct Pick<s/T, X>\n    s is ref or uniq\n    let k: Option<s/T>\n    let x: X\n    let f: (ref/X) -> s/X\nstruct Told<X>\n    let x: X\n    let f: ((ref/X) -> ref/X) -> ()\n" +
        "struct Cb<S, T>\n    let f: (uniq/T, S) -> ()\n    let last: Option<S>\n" +
        "struct Cel<T>\n    let p: raw/T during self\nstruct Bare<T>\n    let p: raw/T\nstruct Outer<T>\n    let c: Option<Cel<T>>\n" +
        "contract Keeper\n    associate Kept\n    associate Cell(q)\nstruct Key {k}\n    Self is Keeper\n    associate Kept is ref/i32 during k\n    associate Cell(q) is ref/i32 during q\n    let r: ref/i32 during k\n" +
        "struct Shelf<T>\n    T is Keeper\n    let key: T\n    let item: T.Kept\nstruct Lent<T> {w}\n    T is Keeper\n    let s: ref/i32 during w\n    let item: T.Cell(w)\n" +
        "struct Out {w}\n    let r: ref/i32 during w\n    let b: Both during w\nstruct Mid<X> {w}\n    let x: X\n    let r: ref/(Mut<X> during w) during w\nstruct Low<X> {w}\n    let m: Mid<X> during w\n" +
        "struct Far<X> {w}\n    let p: raw/(ref/X during w) during self\n" +
        "struct Cur {w}\n    let s: ref/i32 during w\n    let p: raw/(ref/i32 during w)\nstruct Tip {w}\n    let r: ref/(Cur during w) during w\nstruct Curs<X> {w}\n    let b: Bare<ref/X during w>\n    let x: X\n" +
        "struct Tells<X> {w}\n    let r: ref/Bare<X> during w\n    let f: (X) -> ()\nstruct Hull<X> {w}\n    let t: Tells<X> during w\n" +
        "struct Cased<X>\n    let b: Bare<X>\nstruct Crate<X>\n    let c: Option<Cased<X>>\nstruct Heap<X> {w}\n    let m: Mid<X> during w\n    let p: raw/X\n" +
        "struct Pr<s/T> {w}\n    s is ref or uniq\n    let p: Option<s/T during w>\n" +
        "open struct Idle<X>\n    public init() => ()\nopen struct Heir {w, k} : Idle<ref/(ref/i32 during k) during w>\n    public init() : base() => ()\n" +
        "struct Grand {w, k} : Heir{h}\n    origin h.w == w\n    origin h.k == k\n    public init() : base() => ()\nstruct Leaf {w, k}\n    let r: ref/Bare<ref/i32 during k> during w\n";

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

    // SPEC 15.2.3, 15.4.2, 15.4.3 rule 4 (the owner's O-724): `static` binds a slot, written, omitted or by an equality, whatever its Type
    // stores behind it, also in some Semantics case only (Holder, Whole) or through an owning iterator (Keep2); a value fits such a slot
    // as it fits any other, so an exclusive borrow of a finite Origin never does.
    [Theory]
    [InlineData("struct Keep2 {a}\n    let it: DictionaryOwningIterator<i32, uniq/i32 during a>\nfunc keep(x: Keep2 during static) => ()", "")]
    [InlineData(Whole + "struct User {r}\n    let h: Whole<uniq/i32 during r>\nfunc keep(x: User during static) => ()", "")]
    [InlineData(PairAnnotationBindingTest.HolderOwnerUniq + "func lent(h: Holder<uniq/i32 during r> during static) => ()", "")]
    [InlineData(OptionCell + "func f(x: Cell{c})\n    origin c.o == static\n    ()", "")]
    [InlineData(OptionCell + "func f() -> Cell => Cell.init()\nfunc k()\n    var x = 1\n    var c = f()\n    c.v = .Some(x@uniq)\n    _ = c@move", "")]
    [InlineData(OptionCell + "func f(x: uniq/i32 during b) -> Cell during static\n    var c = Cell.init()\n    c.v = .Some(x@move)\n    return c@move", "UnprovenOriginRelation_Kd: c@move")]
    [InlineData(
        OptionCell + "func hold<T>(x: T) -> (() -> i32)\n    T is Owned\n    return func [x@move] () -> i32 => 0\nfunc f(x: uniq/i32 during b) -> (() -> i32)\n    var c = Cell.init()\n    c.v = .Some(x@move)\n    return hold(c@move)",
        "UnprovenConstraint_Kd: hold(c@move)")]
    public void StaticBindsASlotWhateverItsTypeStores(string declarations, string records)
        => Assert.Equal(records, string.Join(" | ", RawPointerSyntaxTest.Records(declarations)));

    // SPEC 15.2.3, 15.3.5, 15.4.2, 23.1.2 (the owner's O-724): a slot that a stored projection reaches, or a Type behind it, binds to
    // `static` as any other, and an independent record beside it stays. Each row: the corpus twin's name (artifacts/units/g1466p2r), its
    // subject, the label from SPEC (V valid, I invalid) and its records as Code@line:col (empty when accepted).
    [Theory]
    [InlineData("probes/s4-i", "15.3.5 SP case 1 (constructed, uniq)", "V", "", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nstruct Cu\n    Self is LendingIterator\n    associate LendingIterator.LentItem(step) is uniq/i32 during step\n    let value: i32\n    public func next(self: uniq/Self during step) -> Option<Self.LentItem(step)> => .None\n\nfunc keep(x: Lent<Cu> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c2c/q-v", "15.3.5 SP subject Origin, no other use", "V", "", "struct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct Cu {at}\n    Self is Iterator\n    associate Iterator.Item is ref/i32 during at\n    let value: uniq/i32 during at\n    public func next(self: uniq/Self) -> Option<ref/i32 during at> => .None\n\nstruct User {a}\n    let keep: Keep<Cu during a>\n\nfunc hold(x: User during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c2c/hold", "15.3.5 SP subject Origin, case 1", "V", "", "struct Tag {at}\n    Self is Iterator\n    associate Iterator.Item is uniq/i32 during at\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq/i32 during at> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct User {a}\n    let keep: Keep<Tag during a>\n\nfunc hold(x: User during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("g1676/s2f-i", "15.3.5 SP G1676 parameter", "V", "", "contract Sel<T>\n    associate Item(step)\n\nstruct D\n    Self is Sel<i32>\n    Self is Sel<i64>\n    associate Sel<i32>.Item(step) is uniq/i32 during step\n    associate Sel<i64>.Item(step) is i32\n\nstruct User<U> {a}\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item(a)>\n\nfunc hold(x: User<i32> during static) => ()\n\nConsole.writeLine(\"ok\")\n")]
    [InlineData("c2c/erroth-i", "23.1.2 independent of another premise error", "I", "InvalidConstraint_Kd@11:5", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J, K>(x: Lent<J> during static, k: Option<K>)\n    J is LendingIterator\n    J is Owned\n    K is Iterator\n    K.(Iterator).Item is i32\n    K.(Iterator).Item is u8\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/errp-i", "23.1.2 a failed refinement", "I", "UnresolvedBinding_Kd@1:35", "contract BadPar: LendingIterator, Bogus\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J>(x: Lent<J> during static)\n    J is BadPar\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-fty-r", "15.2.3 reader: a Function Type Field's parameter (reach probe, no projection)", "V", "", "struct U {k}\n    let r: uniq/i32 during k\n\nstruct S\n    let f: (U during static) -> i32\n\npublic func main() => ()\n")]
    [InlineData("c/c-nmf-i", "15.3.5 SP (c) a premise with a formation Type", "I", "InvalidConstraint_Kd@9:6 InvalidOriginBinding_Kd@12:25", "contract FF\n    associate P(a) for ref/Self during a\n\nstruct HoldF<I> {k}\n    I is FF\n    I is Owned\n    let item: Option<I.(FF).P(k)>\n\nfunc f<J>(x: HoldF<J> during static)\n    J is FF\n    J is Owned\n    J.(FF).P(static) is uniq/i32 during static\n    return\n\npublic func main() => ()\n")]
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
    [InlineData("c2c/g-i", "Lent", "Invariant False True -1", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n")]
    [InlineData("c2c/hold", "User", "Invariant False True -1", "struct Tag {at}\n    Self is Iterator\n    associate Iterator.Item is uniq/i32 during at\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq/i32 during at> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct User {a}\n    let keep: Keep<Tag during a>\n")]
    public void StoredProjectionSlotKeepsItsColumns(string row, string declaration, string cell, string source)
    {
        var c = CompilationTestHelper.BindSuccess(source);
        var slot = c.Kotonoha.RootKoto.NestedDeclarationContainers.OfType<StructKoto>().Single(x => x.Name == declaration).SymbolOf()!.Schema!.Origins[0];
        Assert.True(row.Length > 0);
        Assert.Equal(cell, $"{slot.Variance} {!slot.Stored.IsNone} {slot.Occurrence.Unconditional} {slot.Occurrence.Binders.Next(0)}");
    }

    // SPEC 15.6, 15.6.3, 15.6.4 (PLAN G3008): what stands at each position of a Type, by what its declarations put at their slots: shared layers alone,
    // or one that is written through in some case or may be ("uniq": an abstract part, a projection's slot, one behind a raw layer that the value
    // owns, one that nothing stored shows, and such a slot of a nested declaration); `!` where a call that is given the whole may write there: not
    // where the outermost borrow layer above it is a shared one (`rc` and `arc` too), whatever the declaration does not show below it. What stands
    // past a shared layer below an exclusive one, the Type's own or a slot's, is replaced with that layer's whole value. At a declaration's slot
    // each way to it that the Fields show counts, a nested declaration's (Pane, Chain) and a Loan's (Reach) included: all of them past a shared
    // layer (View, Pen), or some not (Two, Mix, Keep, and Pu, whose pair may be `uniq`). What no Field shows to be stored stands where the value
    // stands (Bare, Marker), through a nested declaration too (Lean, Slack; Heir, Grand and Leaf by Origins). What a stored callable's signature names is written past any layer
    // where the signature gives a value at an Origin of the call (Give, Lend, Stock, Pick), and is no such place else (Reads, Cb, Bag, Raws, and Told,
    // whose callable inside the signature gives to the function called). What such signatures alone name, the value does not hold ("none": Handler, Wrap, Echo, Call, Give, Cb's T).
    [Theory]
    [InlineData("v: ref/(ref/i32 during a) during b", "shared shared")]
    [InlineData("v: uniq/(ref/i32 during a) during b", "uniq uniq!")]
    [InlineData("v: ref/(uniq/(ref/i32 during a) during b) during c", "shared uniq uniq")]
    [InlineData("v: uniq/(ref/(ref/i32 during a) during d) during b", "uniq uniq! uniq!")]
    [InlineData("v: ref/(uniq/(ref/(ref/i32 during a) during d) during b) during c", "shared uniq uniq uniq")]
    [InlineData("v: uniq/Holds<ref/(ref/i32 during a) during d> during b", "uniq uniq! uniq!")]
    [InlineData("v: Mut<ref/(ref/i32 during a) during d> during b", "uniq uniq! uniq!")]
    [InlineData("v: ref/(Mut<ref/(ref/i32 during a) during d> during b) during c", "shared uniq uniq uniq")]
    [InlineData("v: ref/Array<ref/i32 during a> during b", "shared shared")]
    [InlineData("v: ref/(uniq/Array<ref/i32 during a> during d) during b", "shared uniq uniq")]
    [InlineData("v: uniq/(ref/Array<ref/i32 during a> during d) during b", "uniq uniq! uniq!")]
    [InlineData("v: uniq/Option<ref/Array<ref/i32 during a> during d> during b", "uniq uniq! uniq!")]
    [InlineData("v: uniq/Array<ref/Array<ref/i32 during a> during d> during b", "uniq uniq! uniq!")]
    [InlineData("v: UniqSlice<ref/Array<ref/i32 during a> during d> during b", "uniq uniq! uniq!")]
    [InlineData("v: Two<ref/i32 during a> during b", "uniq uniq!")]
    [InlineData("v: View<uniq/Array<ref/i32 during a> during d> during b", "shared uniq uniq")]
    [InlineData("v: uniq/(View<uniq/Array<ref/i32 during a> during d> during b) during c", "uniq uniq! uniq! uniq!")]
    [InlineData("v: Pane<uniq/Array<ref/i32 during a> during d> during b", "shared uniq uniq")]
    [InlineData("v: Chain<uniq/Array<ref/i32 during a> during d> during b", "shared! uniq uniq")]
    [InlineData("v: Reach<uniq/Array<ref/i32 during a> during d> during b", "shared uniq uniq")]
    [InlineData("v: Pen<uniq/Array<ref/i32 during a> during d> during b", "shared uniq uniq")]
    [InlineData("v: Mix<ref/i32 during a> during b", "uniq uniq!")]
    [InlineData("v: Strip<ref/Array<ref/i32 during a> during d> during b", "uniq uniq! uniq!")]
    [InlineData("v: Array<ref/(Mut<ref/i32 during a> during d) during b>", "shared uniq uniq")]
    [InlineData("v: Dictionary<i32, ref/(Mut<ref/i32 during a> during d) during b>", "shared uniq uniq")]
    [InlineData("v: Keep<uniq/Array<ref/i32 during a> during d> during b", "shared uniq uniq!")]
    [InlineData("v: Keep<ref/(Mut<ref/i32 during a> during d) during e> during b", "shared shared uniq uniq")]
    [InlineData("v: Pu<uniq/i32 during e, ref/i32 during a> during b", "uniq uniq! uniq!")]
    [InlineData("v: Ps<ref/i32 during e, uniq/(ref/i32 during a) during d> during b", "shared uniq! uniq uniq")]
    [InlineData("v: rc/(Mut<ref/i32 during a> during b)", "uniq uniq")]
    [InlineData("v: arc/(Mut<ref/i32 during a> during b)", "uniq uniq")]
    [InlineData("v: uniq/(rc/(Mut<ref/i32 during a> during b)) during c", "uniq uniq! uniq!")]
    [InlineData("v: Counted<ref/i32 during a> during b", "uniq uniq")]
    [InlineData("v: Loan<uniq/(ref/Array<ref/i32 during a> during d) during b>", "uniq uniq! uniq!")]
    [InlineData("v: Loan<ref/(ref/i32 during a) during b>", "shared shared")]
    [InlineData("v: ref/obj/One during b", "shared shared")]
    [InlineData("v: Slice<ref/i32 during a> during b", "shared shared")]
    [InlineData("v: UniqSlice<ref/i32 during a> during b", "uniq uniq!")]
    [InlineData("v: ref/UniqSlice<ref/i32 during a> during c", "shared uniq uniq")]
    [InlineData("v: One during a", "shared")]
    [InlineData("v: Both during a", "uniq!")]
    [InlineData("v: Node during a", "uniq!")]
    [InlineData("v: Reads during a", "shared!")]
    [InlineData("v: ref/(Reads during a) during b", "shared shared")]
    [InlineData("v: ref/(uniq/(Reads during a) during c) during b", "shared uniq uniq")]
    [InlineData("v: ref/(Reader during a) during b", "shared shared")]
    [InlineData("v: Handler<ref/i32 during a>", "none")]
    [InlineData("v: Handler<uniq/Array<ref/i32 during a> during d>", "none none!")]
    [InlineData("v: uniq/Handler<ref/(uniq/i32 during a) during d> during b", "uniq none! none!")]
    [InlineData("v: ref/Wrap<ref/i32 during a> during b", "shared none")]
    [InlineData("v: Echo<ref/i32 during a>", "none!")]
    [InlineData("v: Bag<ref/i32 during a>", "shared!")]
    [InlineData("v: ref/Bag<ref/i32 during a> during b", "shared shared")]
    [InlineData("v: ref/Call<ref/i32 during a> during b", "shared none")]
    [InlineData("v: ref/Cb<ref/i32 during a, ref/i32 during d> during b", "shared shared none")]
    [InlineData("v: Duo<ref/i32 during a> during b", "uniq uniq!")]
    [InlineData("v: ref/(Cord<ref/i32 during a> during d) during b", "shared uniq uniq")]
    [InlineData("v: Cel<ref/i32 during a>", "uniq!")]
    [InlineData("v: ref/Cel<ref/i32 during a> during b", "shared uniq")]
    [InlineData("v: ref/Outer<ref/i32 during a> during b", "shared uniq")]
    [InlineData("v: ref/Marker<ref/i32 during a> during b", "shared uniq")]
    [InlineData("v: ref/Bare<ref/i32 during a> during b", "shared shared")]
    [InlineData("v: ref/Raws<ref/i32 during a> during b", "shared shared")]
    [InlineData("v: Lean<ref/i32 during a> during b", "shared shared!")]
    [InlineData("v: ref/(Slack<ref/i32 during a> during d) during b", "shared shared shared")]
    [InlineData("v: Heir{x}", "uniq! uniq!")]
    [InlineData("v: Grand{x}", "uniq! uniq!")]
    [InlineData("v: Leaf{x}", "shared shared!")]
    [InlineData("v: ref/Shelf<Key during a> during b", "shared uniq")]
    [InlineData("v: ref/(Lent<Key during a> during b) during c", "shared uniq uniq")]
    [InlineData("v: ref/(Pr<ref/(ref/i32 during a) during d> during b) during c", "shared uniq shared shared")]
    [InlineData("v: s/U", "uniq uniq!")]
    [InlineData("v: ref/r/V during b", "shared shared uniq")]
    [InlineData("v: K", "uniq!")]
    [InlineData("v: K.Cell(a), w: ref/i32 during a", "uniq! uniq!")]
    [InlineData("v: ref/K.Cell(a) during b, w: ref/i32 during a", "shared uniq uniq")]
    [InlineData("v: uniq/K during b", "uniq uniq!")]
    [InlineData("v: uniq/(ref/K during a) during b", "uniq uniq! uniq!")]
    [InlineData("v: Option<ref/K during b>", "shared uniq")]
    [InlineData("v: ref/Array<K> during b", "shared uniq")]
    [InlineData("v: rc/Holds<K>", "uniq")]
    [InlineData("v: View<K> during b", "shared uniq")]
    [InlineData("v: ref/Bare<K> during b", "shared uniq")]
    [InlineData("v: ref/Cel<K> during b", "shared uniq")]
    [InlineData("v: ref/Cb<K, i32> during b", "shared uniq")]
    [InlineData("v: ref/Cb<i32, K> during b", "shared none")]
    [InlineData("v: ref/Give<ref/i32 during a> during b", "shared none!")]
    [InlineData("v: ref/Lend<ref/i32 during a> during b", "shared shared!")]
    [InlineData("v: ref/Stock<ref/i32 during a> during b", "shared shared!")]
    [InlineData("v: ref/Pick<ref/i32 during e, ref/i32 during a> during b", "shared shared shared!")]
    [InlineData("v: ref/Told<ref/i32 during a> during b", "shared shared")]
    public void ADeclarationSaysWhatStandsAtASlot(string parameter, string places)
    {
        var c = CompilationTestHelper.BindSuccess($"{SlotDeclarations}func f<s/U, r/V, K>({parameter}) -> i32\n    s is ref or uniq\n    r is ref\n    K is Keeper\n    return 1\n{Main}");
        var type = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[0].Type.TypeOf()!;
        Assert.Equal(places, string.Join(" ", c.Types.Positions(type).ToArray().Select(static x => (!x.Held ? "none" : x.Shared ? "shared" : "uniq") + (x.Takes ? "!" : string.Empty))));
    }

    // SPEC 15.6.4 (PLAN G3404): a callable that is given the whole may write at a place where one way to it is both written through and past no shared
    // layer. A slot joins its ways: that one of them is exclusive, a signature's or `obj/`'s variance or one past a shared layer, makes the inline one no
    // such way (`Reads`, `Mid`), however deep the declarations nest, nor does one above the shared layer (`Far`); a signature that gives a value at an Origin
    // of its call writes itself (`Lend`). A raw layer that owns nothing is such a way, wherever a declaration has it (`Cur`, `Tip`, `Lean`), unless each other way to
    // the slot is past a shared layer (`Pen`): what is written behind it, its unsafe body says.
    [Theory]
    [InlineData("v: Both during a", "written")]
    [InlineData("v: Out during a", "written")]
    [InlineData("v: Reads during a", "taken")]
    [InlineData("v: uniq/(Reads during a) during b", "- written")]
    [InlineData("v: ref/(Both during a) during b", "- -")]
    [InlineData("v: obj/(One during a)", "taken")]
    [InlineData("v: obj/(Both during a)", "written")]
    [InlineData("v: Mid<ref/i32 during a> during b", "- taken")]
    [InlineData("v: Mid<uniq/(ref/i32 during a) during d> during b", "- taken written")]
    [InlineData("v: Low<ref/i32 during a> during b", "- taken")]
    [InlineData("v: Two<ref/i32 during a> during b", "- written")]
    [InlineData("v: Keep<K> during b", "- written")]
    [InlineData("v: Bag<ref/i32 during a>", "taken")]
    [InlineData("v: Lend<ref/i32 during a>", "written")]
    [InlineData("v: ref/Lend<ref/i32 during a> during b", "- written")]
    [InlineData("v: Far<ref/i32 during a> during b", "written -")]
    [InlineData("v: Cel<ref/i32 during a>", "written")]
    [InlineData("v: Marker<ref/i32 during a>", "written")]
    [InlineData("v: Cur during a", "written")]
    [InlineData("v: ref/(Cur during a) during b", "- -")]
    [InlineData("v: Tip during a", "written")]
    [InlineData("v: Bare<ref/i32 during a>", "written")]
    [InlineData("v: Bare<ref/(ref/i32 during a) during b>", "written -")]
    [InlineData("v: Raws<ref/i32 during a>", "written")]
    [InlineData("v: Pen<ref/i32 during a> during b", "- -")]
    [InlineData("v: Slack<ref/i32 during a> during b", "- written")]
    [InlineData("v: Lean<ref/i32 during a> during b", "- written")]
    [InlineData("v: Curs<ref/i32 during a> during b", "written written")]
    [InlineData("v: Hull<ref/i32 during a> during b", "- -")]
    [InlineData("v: Crate<ref/i32 during a>", "written")]
    [InlineData("v: ref/Crate<ref/i32 during a> during b", "- -")]
    [InlineData("v: Heap<ref/i32 during a> during b", "- written")]
    [InlineData("v: Reader during a", "taken")]
    public void OneWayIsWrittenThroughAndPastNoSharedLayer(string parameter, string places)
    {
        var c = CompilationTestHelper.BindSuccess($"{SlotDeclarations}func f<K>({parameter}) -> i32\n    K is Keeper\n    return 1\n{Main}");
        var type = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.Name == "f").Parameters[0].Type.TypeOf()!;
        Assert.Equal(places, string.Join(" ", c.Types.Positions(type).ToArray().Select(static x => x.Written ? "written" : x.Takes ? "taken" : "-")));
    }

    // The same of two declarations that name each other through a callable Field, in either order of them: what A's Field gives, B has by its A.
    [Theory]
    [InlineData("(ref/(ref/i32 during w)) -> ref/(B during w)", "shared shared!")]
    [InlineData("(ref/(B during w)) -> i32", "shared shared")]
    public void WhatASignatureGivesDoesNotHangOnTheOrderOfDeclarations(string field, string places)
    {
        string[] declarations = [$"struct A {{w}}\n    let r: ref/i32 during w\n    let f: {field}\n", "struct B {w}\n    let a: A during w\n"];
        foreach (var source in new[] { declarations[0] + declarations[1], declarations[1] + declarations[0] })
        {
            var c = CompilationTestHelper.BindSuccess($"{source}func f(v: ref/(A during a) during b, w: ref/(B during a) during b) -> i32 => 1\n{Main}");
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
        var c = CompilationTestHelper.BindSuccess(VirtualSlots(reverse: false) + "func f(h: objref/Mid<(ref/i32) -> ref/i32 during static>, x: ref/i32 during w) -> objref/Mid<(ref/i32) -> ref/i32 during w> => h\n" + Main);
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
            "    public virtual func keep(self: objref/Self) -> i32\n        T is Owned\n        return 0\n    public virtual func fix(self: objref/Self, x: ref/i32 during e) -> i32\n        U is Has<ref/i32 during e>\n        return 0\n",
            "open struct Mid<A>: Base<A, i32, i32>\n    public init() => ()\n",
            "struct Hold<A, B, C> {h}\n    public let b: objref/Base<A, B, C> during h\n",
            "struct Far<A, B> {h}\n    public let b: Hold<Option<A>, i32, B> during h\n",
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
