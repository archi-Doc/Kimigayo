// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

/// <summary>A5's drop-liveness (DECISIONS R4-M153): a holder kept live only by a Drop past the destruction walk's bound is drop-live, the
/// check sets' second tier, so a conflict only it gives is <c>OwnershipDepthLimit_Kd</c> at that holder's declaration, never a Language
/// record, and it hides no real conflict.</summary>
public sealed partial class MirBorrowsTest
{
    // SPEC 23.1.1, IMPL 21.3.2 (R4-M153): the drop tier beside the other rules, at depth 40 with its twin at 10. A borrowed deep root whose
    // write conflicts only through its drop-liveness has one record, Locations' and the drop tier's at one subject (borrowed); a real use
    // after the write keeps the Language conflict beside the record at d (used); a Loan reached through the closure of d's Loan on x is
    // found from d (reached; at depth 10 d's Drop is shallow, so nothing); err(ended)'s γ kept only by a drop-live holder is the record at
    // that holder (guard), and kept by a real use it stays the Language problem at the candidate, beside Locations' records at the now
    // borrowed holder's two Drops past the bound, its old value's in the guard ({w}) and its own (guardUsed). A call that only reads has no record
    // of its own, whatever its operand holds past a bound: it leaves no Loan anywhere (SPEC 15.6.4; guardUsed, and guardless, which is valid).
    [Theory]
    [InlineData("borrowed", 40, "{d} OwnershipDepthLimit_Kd")]
    [InlineData("used", 40, "value = 99 ComparisonLoanConflict_Kd|{d} OwnershipDepthLimit_Kd")]
    [InlineData("reached", 40, "{d} OwnershipDepthLimit_Kd")]
    [InlineData("reached", 10, "")]
    [InlineData("guard", 40, "{d} OwnershipDepthLimit_Kd")]
    [InlineData("guard", 10, "")]
    [InlineData("guardUsed", 40, "let d ComparisonLoanConflict_Kd|{w} OwnershipDepthLimit_Kd|{d} OwnershipDepthLimit_Kd")]
    [InlineData("guardless", 32, "")]
    public void AConflictOnlyDropLivenessGivesIsTheDepthLimit(string form, int depth, string expected)
    {
        var (declaration, body) = form switch
        {
            "borrowed" => ($"let d = {Nested("value@ref", depth)}", "    let r = d@ref\n    value = 99\n"),
            "used" => ($"let d = {Nested("value@ref", depth)}", "    value = 99\n    inspect(d@ref)\n"),
            "reached" => ($"let d = {Nested("x@ref", depth)}", "    value = 99\n"),
            "guard" => ($"var saved = {Nested("fallback@ref", depth)}", GuardBody(depth)),
            "guardUsed" => ($"var saved = {Nested("fallback@ref", depth)}", GuardBody(depth) + "    inspect(saved@ref)\n"),
            "guardless" => ($"var saved = {Nested("fallback@ref", depth)}", "    inspect(saved@ref)\n"),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
        };
        var lead = form.StartsWith("guard", StringComparison.Ordinal)
            ? "    let fallback = Data.init()\n    let packet: Packet = .Data(Data.init())\n" : "    var value = 42\n    let x = value@ref\n";
        var c = CompileDepthForm(Prelude + "func f()\n" + lead + $"    {declaration}\n" + body + "    return\n");
        var rows = expected.Replace("{d}", declaration, StringComparison.Ordinal).Replace("{w}", Write(depth), StringComparison.Ordinal);
        Assert.Equal(Rows(rows), DepthRecords(c, Analyze(c), "f").Select(static x => $"{x.Line} {x.Code}"));

        static string Write(int depth) => $"saved = {Nested("d", depth)}";

        static string GuardBody(int depth)
            => $"    match packet\n        .Data(let d) if (label g: do\n            {Write(depth)}\n            exit to g true\n        ) => ()\n        _ => ()\n";
    }

    // SPEC 5.2.1, 23.1.1 (raw-c A1, M3; raw C A3a, S1-h18): a pointer formed through an own step holds no Loan, so a holder past the
    // bound keeping it is no drop-live holder of a Loan, and a write replacing the owner records nothing: d, 40 deep, keeps the pointer p
    // formed through b's own step, and `b@follow = …` replaces b's owning value, whether d's destruction uses p (owndtor: a Reader whose
    // drop releases it, p entering it by a body write) or not (ownpast: a Tuple of the pointer).
    [Theory]
    [InlineData("owndtor", "")]
    [InlineData("ownpast", "")]
    public void AnOwnStepOnlyViewsDropPastTheBoundGivesNoRecord(string form, string expected)
    {
        const string Reader = "struct Reader\n    internal var p: raw/i32\n    public init(p: raw/i32) => unsafe => self.p = p\n    drop\n" +
            "        unsafe => Raw.release(self.p)\n";
        var (declarations, setup, declaration) = form switch
        {
            "owndtor" => (Reader, "    var rd = Reader.init(p: null)\n    rd.p = p\n", $"let d = {Nested("rd@move", 40)}"),
            "ownpast" => (string.Empty, string.Empty, $"let d = {Nested("p", 40)}"),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
        };
        var c = CompileDepthForm(Prelude + RawShapes + OwnStepShapes + declarations +
            $"func f(b: uniq/Buf<i32>)\n    let p = b.data\n{setup}    {declaration}\n    b@follow = Buf<i32>.init(1)\n    return\n");
        Assert.Equal(Rows(expected), DepthRecords(c, Analyze(c), "f").Select(static x => $"{x.Line} {x.Code}"));
    }

    // SPEC 15.6.4: neither putAny nor putTwo relates its Type parameters, so nothing is passed to h, dd or m, and no call records a limit,
    // whatever its operands hold: h a stored raw layer that a Type argument supplies, dd m.1@uniq or k@ref (deepRef) 40 levels down. The one
    // record at 40 is dd's own, at its declaration: its destruction passes the bound of the destruction walk, a Resource limit (IMPL 21.3.2)
    // that no rule of where Loans go decides. At depth 10 there is none.
    [Theory]
    [InlineData("limit", 40, "")]
    [InlineData("deep", 40, "{dd} OwnershipDepthLimit_Kd")]
    [InlineData("deepRef", 40, "{dd} OwnershipDepthLimit_Kd")]
    [InlineData("limit+deep", 40, "{dd} OwnershipDepthLimit_Kd")]
    [InlineData("limit+deep", 10, "")]
    public void ACallOverAPartPastTheBoundRecordsNoLimitOfItsOwn(string form, int depth, string expected)
    {
        const string Wrap = "struct Wrap<E>\n    var value: E\n    public init(value: E) => self.value = value@move\n    public func put<U>(self: uniq/Self, v: U) => ()\n" +
            "func putAny<U, V>(t: uniq/U, v: V) => ()\nfunc putTwo<U, V, T>(a: uniq/U, b: uniq/V, v: T) => ()\n";
        const string Lead = "    var x = 1\n    var y = 2\n    var z = 3\n    var w: ref/i32 = x@ref\n    var r = w@uniq\n    let c = r@ref\n" +
            "    var h = Wrap.init(c@follow@follow@raw@raw/u8)\n    var k: ref/i32 = y@ref\n    var m = (k, 5)\n";
        var shared = form.EndsWith("Ref", StringComparison.Ordinal);
        var dd = $"var dd = {Nested(shared ? "k@ref" : "m.1@uniq", depth)}";
        var call = (shared ? form[..^3] : form) switch
        {
            "limit" => "h.put(z@ref)",
            "deep" => "putAny(dd@uniq, z@ref)",
            "limit+deep" => "putTwo(h@uniq, dd@uniq, z@ref)",
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, null),
        };
        var c = CompileDepthForm(Prelude + Wrap + "func f()\n" + Lead + $"    {dd}\n    {call}\n    z = 5\n    inspect(w)\n    inspect(k)\n");
        Assert.Equal(
            Rows(expected.Replace("{dd}", dd, StringComparison.Ordinal)),
            DepthRecords(c, Analyze(c), "f").Select(static x => $"{x.Line} {x.Code}"));
    }

    // SPEC 23.1.1 (R4-M153's revision 3, implementation review 3's B3 (i)): a destruction known to observe decides its check whatever lies
    // past the bound beside it, so the walk's answer is the Join of its parts', the same in either order: d, a Tuple of R (whose drop
    // observes the Loan of value) and a part past the bound, gives `value = 99`'s Language conflict and no depth limit, the observer first
    // or last; at depth 10 the same.
    [Theory]
    [InlineData("first", 40)]
    [InlineData("last", 40)]
    [InlineData("first", 10)]
    [InlineData("last", 10)]
    public void AnObserverDecidesBesideAPartPastTheBoundInEitherOrder(string observer, int depth)
    {
        var parts = observer == "first" ? $"R.init(r: value@ref), {Nested("0", depth)}" : $"{Nested("0", depth)}, R.init(r: value@ref)";
        var c = CompileDepthForm(Prelude + $"func f()\n    var value = 42\n    let d = ({parts})\n    value = 99\n    return\n");
        Assert.Equal(["value = 99 ComparisonLoanConflict_Kd"], DepthRecords(c, Analyze(c), "f").Select(static x => $"{x.Line} {x.Code}"));
    }

    // SPEC 23.1.1 (R4-M153's revision 3): the destruction walk enters a Type at the shallowest depth it meets it, so one Type at two depths
    // answers alike in either order: d holds R 41 levels down a Tuple and 9 levels down beside it, the deep one's tail being the shallow
    // one's Type; R's drop decides `value = 99`'s conflict, with no depth limit, the deep component first or last.
    [Theory]
    [InlineData("deep first")]
    [InlineData("shallow first")]
    public void AnObserversTypeMetPastAndWithinTheBoundDecidesInEitherOrder(string order)
    {
        var (deep, shallow) = (Nested("R.init(r: value@ref)", 40), Nested("R.init(r: value@ref)", 8));
        var parts = order == "deep first" ? $"{deep}, {shallow}" : $"{shallow}, {deep}";
        var c = CompileDepthForm(Prelude + $"func f()\n    var value = 42\n    let d = ({parts})\n    value = 99\n    return\n");
        Assert.Equal(["value = 99 ComparisonLoanConflict_Kd"], DepthRecords(c, Analyze(c), "f").Select(static x => $"{x.Line} {x.Code}"));
    }

    // SPEC 15.6, 16.3 (Q-1811): r's parts are used alone, each from itself, but the walk for the `drop`s goes from the whole r, and ends before the one
    // 33 levels down. It says so, so the end of r is the depth limit where y changes (accepted before, and the `drop` wrote y behind the change); x, which
    // only r.0 borrows, may change after its last use.
    [Theory]
    [InlineData("r.0", "y = 3", true)]
    [InlineData("r.1.1", "y = 3", true)]
    [InlineData("r.0", "x = 3", false)]
    public void ADropPastTheBoundOfTheWholeIsNotLostWhereAPartIsNamed(string read, string change, bool limit)
    {
        const string Guard = "struct Guard {origin q}\n    let n: uniq{q}/i32\n    public init(n: uniq{q}/i32) => self.n = n\n    drop => self.n@follow += 100\n";
        var declaration = $"let r = (x@ref, {Nested("Guard.init(y@uniq)", 32)})";
        Assert.Equal(
            limit ? "OwnershipDepthLimit_Kd " + declaration : string.Empty,
            Records(Guard + $"public func main()\n    var x: i32 = 7\n    var y: i32 = 1\n    {declaration}\n    let k = {read}\n    {change}\n"));
    }

    // SPEC 15.6, 15.6.4, 16.3.3 (R4-M150): at a referent store whose referent's destruction holds an abstract part not proven Copy and a part
    // past the bound, `a.clear()` composes the abstract part's erased destruction (BU-47's `0 Content store 0`). T.make's arguments are raw
    // pointers, which carry no Loan, so none stands in a, whatever lies past the bound beside the T, and `y = 5` is valid at each depth.
    [Theory]
    [InlineData("deep", 40)]
    [InlineData("deep", 10)]
    [InlineData("alone", 0)]
    public void AnAbstractPartBesideAPartPastTheBoundIsComposedAtAReferentStore(string form, int depth)
    {
        var (element, value) = form == "deep"
            ? ($"(T, {NestedType("i32", depth)})", $"(T.make(p: slot@raw, q: w@raw@raw/u8), {Nested("0", depth)})")
            : ("T", "T.make(p: slot@raw, q: w@raw@raw/u8)");
        var c = CompileDepthForm(Prelude + RawShapes + ReferentShapes + "func clearGen<T>()\n    T is MakeW\n    var y: i32 = 1\n" +
            $"    var w: ref/i32 = y@ref\n    var slot: raw/u8 = null\n    var a: Array<{element}> = []\n    a.append({value})\n    a.clear()\n" +
            "    consume(a@move)\n    usep(slot)\n    y = 5\n");
        Assert.Empty(DepthRecords(c, Analyze(c), "clearGen").Select(static x => $"{x.Line} {x.Code}"));
    }

    // SPEC 23.1.2 (R4-M153's revision 3, implementation review 3's N1): a limit record is one failure's, so independent checks at one
    // subject keep their own records: `s[0] = ..` destroys the old element in place, whose destruction passes the bound (err(destroy): the
    // depth limit), and s's own depth limit, at its declaration, is another verdict's (the drop tier). Valid at each depth (SPEC 5.4,
    // 15.6.4: c's last use ends r's Loan; s's raw layer carries nothing a write must judge, S2-h13).
    [Theory]
    [InlineData(40, "{write} OwnershipDepthLimit_Kd|{s} OwnershipDepthLimit_Kd")]
    [InlineData(10, "")]
    public void IndependentChecksAtOneSubjectKeepTheirOwnRecords(int depth, string expected)
    {
        const string Wrap = "struct Wrap<E>\n    var value: E\n    public init(value: E) => self.value = value@move\n";
        var value = $"(Wrap.init(c@follow@follow@raw@raw/u8), {Nested("z@ref", depth)})";
        var (s, write) = ($"var s = [{value}]", $"s[0] = {value}");
        var c = CompileDepthForm(Prelude + Wrap + "func f()\n    var x = 1\n    var z = 3\n    var w: ref/i32 = x@ref\n    var r = w@uniq\n" +
            $"    let c = r@ref\n    {s}\n    {write}\n    inspect(w)\n");
        Assert.Equal(
            Rows(expected.Replace("{write}", write, StringComparison.Ordinal).Replace("{s}", s, StringComparison.Ordinal)),
            DepthRecords(c, Analyze(c), "f").Select(static x => $"{x.Line} {x.Code}"));
    }
}
