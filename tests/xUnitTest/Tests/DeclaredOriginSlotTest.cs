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

    private const string Item = "contract C\n    associate Item(a) is i32\nstruct S\n    Self is C\n";

    // An exclusive slot a value may leave empty.
    private const string OptionCell = "struct Cell {o}\n    public var v: Option<uniq/i32 during o>\n    public init() => self.v = .None\n";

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

    // SPEC 15.2.3, 15.4.2, 15.4.3 rule 3 (the owner's O-724): `static` binds a slot, written, omitted or by an equality, whatever its Type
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

    // SPEC 15.2.3, 15.3.5, 15.4.2, 23.1.2 (the owner's O-724): a slot that a stored projection reaches, or a Type behind it, binds to
    // `static` as any other, and an independent record beside it stays. Each row: the corpus twin's name (artifacts/units/g1466p2r), its
    // subject, the label from SPEC (V valid, I invalid) and its records as Code@line:col (empty when accepted).
    [Theory]
    [InlineData("probes/s4-i", "15.3.5 SP case 1 (constructed, uniq)", "V", "", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nstruct Cu\n    Self is LendingIterator\n    associate LendingIterator.LentItem(step) is uniq/i32 during step\n    let value: i32\n    public func next(self: uniq/Self during step) -> Option<Self.LentItem(step)> => .None\n\nfunc keep(x: Lent<Cu> during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c2c/q-v", "15.3.5 SP subject Origin, no other use", "V", "", "struct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct Cu {at}\n    Self is Iterator\n    associate Iterator.Item is ref/i32 during at\n    let value: uniq/i32 during at\n    public func next(self: uniq/Self) -> Option<ref/i32 during at> => .None\n\nstruct User {a}\n    let keep: Keep<Cu during a>\n\nfunc hold(x: User during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("c2c/hold", "15.3.5 SP subject Origin, case 1", "V", "", "struct Tag {at}\n    Self is Iterator\n    associate Iterator.Item is uniq/i32 during at\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq/i32 during at> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct User {a}\n    let keep: Keep<Tag during a>\n\nfunc hold(x: User during static) => ()\n\npublic func main() => ()\n")]
    [InlineData("g1676/s2f-i", "15.3.5 SP G1676 parameter", "V", "", "contract Sel<T>\n    associate Item(step)\n\nstruct D\n    Self is Sel<i32>\n    Self is Sel<i64>\n    associate Sel<i32>.Item(step) is uniq/i32 during step\n    associate Sel<i64>.Item(step) is i32\n\nstruct User<U> {a}\n    D is Sel<U>\n    let p: Option<D.(Sel<U>).Item(a)>\n\nfunc hold(x: User<i32> during static) => ()\n\nConsole.writeLine(\"ok\")\n")]
    [InlineData("c2c/erroth-i", "23.1.2 independent of another premise error", "I", "InvalidConstraint_Kd@11:5", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J, K>(x: Lent<J> during static, k: Option<K>)\n    J is LendingIterator\n    J is Owned\n    K is Iterator\n    K.(Iterator).Item is i32\n    K.(Iterator).Item is u8\n    return\n\npublic func main() => ()\n")]
    [InlineData("c2c/errp-i", "23.1.2 a failed refinement", "I", "InvalidConstraint_Kd@1:1 UnresolvedBinding_Kd@1:35", "contract BadPar: LendingIterator, Bogus\n\nstruct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n\nfunc g<J>(x: Lent<J> during static)\n    J is BadPar\n    J is Owned\n    return\n\npublic func main() => ()\n")]
    [InlineData("c/c-fty-r", "15.2.3 reader: a Function Type Field's parameter (reach probe, no projection)", "V", "", "struct U {k}\n    let r: uniq/i32 during k\n\nstruct S\n    let f: (U during static) -> i32\n\npublic func main() => ()\n")]
    [InlineData("c/c-nmf-i", "15.3.5 SP (c) a premise with a formation Type", "I", "InvalidConstraint_Kd@9:6 InvalidOriginBinding_Kd@12:25", "contract FF\n    associate P(a) for ref/Self during a\n\nstruct HoldF<I> {k}\n    I is FF\n    I is Owned\n    let item: Option<I.(FF).P(k)>\n\nfunc f<J>(x: HoldF<J> during static)\n    J is FF\n    J is Owned\n    J.(FF).P(static) is uniq/i32 during static\n    return\n\npublic func main() => ()\n")]
    public void StoredProjectionCoverageRowsKeepTheirCells(string row, string section, string label, string cell, string source)
    {
        Assert.True(row.Length > 0 && section.Length > 0 && label is "V" or "I");
        Assert.Equal(cell, string.Join(' ', DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code}@{At(source, x.Span)}")));
    }

    // SPEC 15.3.5 stored projections ("never toward its variance") and R7-M265's Occurrence (PLAN G1466 part 2, C round 1's R10; G1883's
    // c3): the columns of a slot only stored projections reach, read from its declaration's schema as "Variance, Requirement not default,
    // Occurrence's unconditional part, its first binder". The cell is dev 75a9ae0db's: c3 (DECISIONS R7-M280) gives a slot no
    // position reaches an occurrence in every case; I2 sets Requirement and holds "Invariant True Ref -1" on both rows (I2's guard,
    // artifacts/units/g1466p2r/twins/b1r/LABELS.md).
    [Theory]
    [InlineData("c2c/g-i", "Lent", "Invariant False Ref -1", "struct Lent<I> {k}\n    I is LendingIterator\n    I is Owned\n    let item: Option<I.(LendingIterator).LentItem(k)>\n")]
    [InlineData("c2c/hold", "User", "Invariant False Ref -1", "struct Tag {at}\n    Self is Iterator\n    associate Iterator.Item is uniq/i32 during at\n    let value: i32\n    public func next(self: uniq/Self) -> Option<uniq/i32 during at> => .None\n\nstruct Keep<I>\n    I is Iterator\n    let item: Option<I.(Iterator).Item>\n\nstruct User {a}\n    let keep: Keep<Tag during a>\n")]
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
