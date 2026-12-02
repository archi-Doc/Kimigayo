// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// The boundary (R7-O1 H, superseding 2a0-D §5.1's and R4-M108's): Binding judges no relation of a body, so every position of a non-call
// fit the premises do not prove, a fixed-fixed one included, and a local's clause are rows of the body, each A5's one record at its row's
// Site (the value; a local annotation's fit or a clause the initializer supplies at the initializer, H11b D5), and Binding is complete
// (the twin Binding recorded beside A5's row, R4-M108's, is gone).
public sealed partial class OriginRowsTest
{
    private const string Unsatisfied = nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd);

    private const string Unproven = nameof(DiagnosticCode.UnprovenOriginRelation_Kd);

    private const string Contract = nameof(DiagnosticCode.UnprovenOriginContract_Kd);

    private const string Holder = "struct H {s}\n    public let item: ref/i32 during s\n    public init(item: ref/i32 during s) => self.item = item\n";

    private const string Bad = "func bad(x: ref/i32) -> ref/i32 during x\n    let local: i32 = 1\n    return local@ref\n";

    private const string RawPlaceBorrow = "func f(x: uniq/i32) -> uniq/i32 during x\n    var n: i32 = 1\n    let r = n@uniq\n    let p = r@follow@raw\n    unsafe\n" +
        "        let item = p[0]@uniq\n        return item@move\n";

    private const string LocalClause = Holder + "func f(a: ref/i32) -> i32\n    let local = 3\n    let h: H{x} = H.init(local@ref)\n        origin x.s outlives a\n" +
        "    return h.item@follow\n";

    // SPEC 15.6.5's `bad`: the return's fit is Refuted at the Borrow, and its position is a row of bad, finite to fixed.
    [Fact]
    public void ARecordedFitsPositionIsARowOfItsBody()
        => Assert.Equal(["Fn:bad Fit Finite Fixed"], Recorded(Bad, [$"{Unsatisfied} local@ref"], "local@ref"));

    // SPEC 15.3.3, 15.6.5: a local's clause over a slot its initializer supplies with a Borrow of a local is Refuted at the initializer, and
    // the clause is a row of the function, finite to fixed.
    [Fact]
    public void ARecordedClauseIsARowOfItsBody()
        => Assert.Equal(["Fn:f Declared Finite Fixed"], Recorded(LocalClause, [$"{Unsatisfied} H.init(local@ref)"], "H.init(local@ref)"));

    // A fit with a body chain and a fixed-fixed chain (BU's `mixed`): every position of the fit is a row, the fixed-fixed one included, and
    // A5 records both chains at the value, and the Loan conflict at `local`'s end that the Tuple `t` keeps (F-H1-1's aggregate class).
    [Fact]
    public void AMixedFitsPositionsAreAllRows()
        => Assert.Equal(
            ["Fn:f Fit Finite Fixed", "Fn:f Fit Fixed Fixed"],
            Recorded("func f(x: ref/i32, y: ref/i32) -> (ref/i32 during x, ref/i32 during x)\n    let local = 1\n    let t = (local@ref, y)\n    return t\n", [$"{Unsatisfied} t", $"{Unproven} t", $"{nameof(DiagnosticCode.ComparisonLoanConflict_Kd)} let local = 1"], "t"));

    // A fixed-fixed relation the premises do not prove is a row like any other (R7-O1 H; it was Binding's to judge, A3 §7 until R7, with
    // no row), at a fit and at a clause, the clause's at the initializer that supplies its end (H11b D5).
    [Theory]
    [InlineData("func f(x: ref/i32, y: ref/i32) -> ref/i32 during y => x\n", "x", "Fn:f Fit Fixed Fixed")]
    [InlineData(Holder + "func f(a: ref/i32, b: ref/i32) -> i32\n    let h0 = H.init(a)\n    let h: H{x} = h0@move\n        origin x.s outlives b\n    return 0\n", "h0@move", "Fn:f Declared Fixed Fixed")]
    public void AFixedRelationIsARow(string source, string at, string row)
        => Assert.Equal([row], Recorded(source, [$"{Unproven} {at}"], at));

    // PLAN G900 (design 10.1; it was pinned as BU's `fncomp`, DECISIONS R4-M108's H11 list, while CheckTypeUse stopped at the first
    // differing Function Type component and the positions after it had no row): the fit's decomposition goes on past that component, so
    // the body chain `local@ref` over x has its row in either order, and A5's record of it at the value (R7-O1 H). The
    // records are the same in either order (G216 (a) U2.1, design-r2 §2 and Amendment 1; SPEC 15.6.1, 23.1.2): the Function component's
    // failed condition is one UnprovenOriginContract_Kd at the value (it was an UnprovenOriginRelation_Kd per member position), beside
    // the borrow's UnsatisfiedOriginRelation_Kd.
    [Theory]
    // The Function component's relation is Binding's contract record (OJ4), so it forms no row (G820, H11b D2: a pure FitsTypeAt forms
    // none; its Fixed-Fixed row judged it a second time).
    [InlineData("(g, local@ref)", "(ref/((ref/i32 during x) -> i32), ref/i32 during x)", "Fn:f Fit Finite Fixed", "UnsatisfiedOriginRelation_Kd t|UnprovenOriginContract_Kd t")]
    [InlineData("(local@ref, g)", "(ref/i32 during x, ref/((ref/i32 during x) -> i32))", "Fn:f Fit Finite Fixed", "UnsatisfiedOriginRelation_Kd t|UnprovenOriginContract_Kd t")]
    public void APositionBesideADifferingFunctionComponentHasItsRow(string value, string result, string rows, string records)
    {
        var source = $"func f(x: ref/i32, y: ref/i32, g: ref/((ref/i32 during y) -> i32)) -> {result}\n    let local = 1\n    let t = {value}\n    return t\n";
        Assert.Equal(rows.Split('|'), Recorded(source, records.Split('|'), "t"));
    }

    // SPEC 5.7 with R4-M108 (DECISIONS BU-24; design-final §13 A2): a raw fit recorded at a body chain has its rows like any fit, their ends
    // the regions of the raw Origins (a shared view's label, a Place borrow's anchor met with the pointer's region), and a record whose end
    // is Unstated or the holder of a `during self` layer has none, so no row end is Shared, Holder or Unstated. A recorded row's relation
    // is A5's one record at the value (R7-O1 H; the twin at `return` went). A raw result is not "the borrow or a Copy or Reborrow" of the
    // local's Borrow (SPEC 15.6.5), so rule W derives nothing there: the Loan conflict at the local's storage end, which the failed
    // return's Opaque node hid, is independent and shown (Q13 rule 3, the Middle's (iii)). A write into a holder's `during self` layer
    // (`b.data = fresh`) is no fit since SPEC 5.7 h31 (raw-c C1a): UnsafeBlockRequired_Kd outside an unsafe context, and no row.
    [Theory]
    [InlineData("func f(x: ref/i32) -> raw/i32 during static\n    let n = 1\n    let r = n@ref\n    return r@follow@raw\n", "ComparisonLoanConflict_Kd let n = 1|UnsatisfiedOriginRelation_Kd r@follow@raw", "Fn:f Fit Finite Fixed r@follow@raw")]
    [InlineData(RawPlaceBorrow, "UnsatisfiedOriginRelation_Kd item@move", "Fn:f Fit Inferred Fixed item@move")]
    [InlineData("func f(x: ref/i32, p: raw/i32) -> raw/i32 during x => p\n", "UnsatisfiedOriginRelation_Kd p", "")]
    [InlineData("struct B\n    internal var data: raw/u8 during self\n    public init() => self.data = null\nfunc f(fresh: raw/u8)\n    var b = B.init()\n    b.data = fresh\n", "UnsafeBlockRequired_Kd b.data = fresh", "")]
    public void ARawFitsRowsEndAtRegions(string source, string records, string rows)
    {
        Assert.Empty(Recorded(source, records.Split('|'), string.Empty));
        var c = MirBuildTest.Compile(source + Main);
        var all = new List<string>();
        foreach (var body in Rows(c, false).Select(static x => x.Body).Distinct())
        {
            var slice = c.Types.OriginRows(body);
            all.AddRange(slice.Rows.Select(x => $"{Describe(body)} {x.Source} {slice.Atoms[x.Longer].Kind} {slice.Atoms[x.Shorter].Kind} {Site(c, x)}"));
        }

        Assert.Equal(rows.Length == 0 ? [] : [rows], all);
    }

    // DECISIONS R4-M152 (R4-M126 P8): a Closure result over call-local storage is the fit of its returned value to the published call
    // result, a body chain (the twin, R4-M108) whose row runs from the Borrow's finite Origin to the Closure's call result, fixed in its
    // body. It had no row while CallLocalOrigin failed the Closure (R5-M63's finding A). A5's is the one record (R7-O1 H).
    [Fact]
    public void AClosureResultOverCallLocalStorageIsItsReturnedValuesRow()
        => Assert.Equal(["Closure Fit Finite Fixed"], Recorded("public func main()\n    let f = func (x: i32) => x@ref\n    let r = f(1)\n", [$"{Unsatisfied} x@ref"], "x@ref", main: false));

    // Pooled: a warm rebind of a program with recorded body chains, and the view's reads of their rows, allocate nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RecordedChainsRowsRebindWithoutAllocating()
    {
        var c = MirBuildTest.Compile(Bad + LocalClause + Main);
        var bodies = Rows(c, false).Select(static x => x.Body).Distinct().ToArray();
        var count = Read();
        Assert.NotEqual(0, count);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Binding.Bind(BindingMode.Final);
            _ = Read();
        }));
        Assert.Equal(count, Read());

        int Read()
        {
            var rows = 0;
            foreach (var body in bodies)
            {
                rows += c.Types.OriginRows(body).Rows.Count;
            }

            return rows;
        }
    }

    // The program's records, each `Code location` in any order, and the rows at `site`, each `body source longer-class shorter-class` in
    // slice order.
    private static List<string> Recorded(string source, string[] records, string site, bool main = true)
    {
        source += main ? Main : string.Empty;
        var errors = DiagnosticCorpus.Check(source).Diagnostics.Select(x => $"{x.Code} {(x.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty)}");
        Assert.Equal(records.Order(StringComparer.Ordinal), errors.Order(StringComparer.Ordinal));
        var c = MirBuildTest.Compile(source);
        // Binding records no body relation (R7-O1 H, F-H1-5); a contract record stays Binding's (OJ4).
        Assert.DoesNotContain(c.Binding.Issues, static x => x.Code is DiagnosticCode.UnsatisfiedOriginRelation_Kd or DiagnosticCode.UnprovenOriginRelation_Kd);
        var rows = new List<string>();
        foreach (var body in Rows(c, false).Select(static x => x.Body).Distinct())
        {
            var slice = c.Types.OriginRows(body);
            foreach (var row in slice.Rows.Where(x => Site(c, x) == site))
            {
                rows.Add($"{Describe(body)} {row.Source} {slice.Atoms[row.Longer].Kind} {slice.Atoms[row.Shorter].Kind}");
            }
        }

        return rows;
    }
}
