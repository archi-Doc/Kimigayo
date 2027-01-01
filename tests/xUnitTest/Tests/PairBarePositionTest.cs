// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 3.5, 8.14, 8.15, 13.5.5: the remaining bare positions of a pair-layer Place. A bare argument at a by-value parameter and a
// bare result or arm are acquired by each Semantics case as the case Type is; a write through a pair element of a writable Tuple
// has the owner case's Write; a bare element whose case Type is an exclusive reference is accepted.
public sealed class PairBarePositionTest
{
    private const string Sink = "func takeOR<t/U>(y: t/U)\n    t is owner or ref\n    U is Copy\n    return\n" +
        "func takeOU<t/U>(y: t/U)\n    t is owner or uniq\n    U is Copy\n    return\n";

    private const string Main = "public func main() -> ()\n    var m: i32 = 1\n    f(m)\n";

    private const string Six = "func f<a/A, b/B, c/C, d/D, e/E, g/G>(va: a/A, vb: b/B, vc: c/C, vd: d/D, ve: e/E, vg: g/G) -> ()\n" +
        "    a is owner or ref\n    b is owner or ref\n    c is owner or ref\n    d is owner or ref\n    e is owner or ref\n    g is owner or {0}\n" +
        "    A is Copy\n    B is Copy\n    C is Copy\n    D is Copy\n    E is Copy\n    G is Copy\n    let t = (va, vg)\n    let u = t\n    let w = t\n" +
        "public func main() -> ()\n    return\n";

    private const string Receiver = "struct H<s/T>\n    s is owner or {0}\n    T is Copy\n    var item: (s/T, i32)\n    var other: (s/T, i32)\n" +
        "    public init(item: (s/T, i32))\n        self.item = item@move\n        self.other = self.item@move\n        self.item = self.other{1}\n" +
        "public func main() -> ()\n    return\n";

    [Theory]
    [InlineData("func keep<F>(f: F) -> F => f@move\nfunc f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    let kept = keep(value)\n    _ = kept@follow\n")]
    [InlineData("func f<s/T>(value: s/T) -> s/T\n    s is owner or uniq\n    T is Copy\n    return value\n")]
    [InlineData("func f<s/T>(value: s/T, c: bool) -> s/T\n    s is owner or uniq\n    T is Copy\n    return if c => value else => value\n")]
    [InlineData("func f<s/T>(value: s/T, x: T) -> ()\n    s is owner or uniq\n    T is Copy\n    var p = (value@move, 1)\n    p.0@follow = x\n    _ = p.0@follow\n")]
    public void ABarePositionIsAcquiredPerCase(string definition)
    {
        var c = MinimalEmissionTest.Analyze(definition + "public func main() -> ()\n    var n: i32 = 1\n    _ = f(n" + (definition.Contains("x: T", StringComparison.Ordinal) ? ", 9" : definition.Contains("c: bool", StringComparison.Ordinal) ? ", true" : string.Empty) + ")\n");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
    }

    // The old analysis's located limit at the bare element (Unsupported_Kd at `arr[0]`) went with the MIR deciding acceptance (H5; 1a,
    // the owner 2026-11-03): check accepts the program with no record, and a Library build generates f's instance that main calls.
    [Fact]
    public void ABareElementOfAnExclusiveCaseIsAccepted()
    {
        var source = "func f<s/T>(value: s/T, other: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    var arr: [2 of s/T] = [value@move, other@move]\n    let e = arr[0]\n    _ = e@follow\npublic func main() -> ()\n    var n: i32 = 1\n    var m: i32 = 2\n    f(n, m)\n";
        var check = DiagnosticCorpus.Check(source);
        Assert.True(check.Accepted && check.Diagnostics.Length == 0, string.Join("; ", check.Diagnostics.Select(static x => x.Code)));
        Assert.Contains("f", MinimalEmissionTest.GeneratedBodies(source, OutputKind.Library, accepted: true));
    }

    // SPEC 13.5.6: an exclusive short adaptation borrows the written slot, which must be writable.
    [Fact]
    public void AnExclusiveShorthandNeedsAWritableWrittenSlot()
    {
        var source = "func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    let v = value@s\n    _ = v@move\npublic func main() -> ()\n    var n: i32 = 1\n    f(n)\n    f(n@uniq)\n";
        Assert.Contains(DiagnosticCorpus.Check(source).Diagnostics, static x => x.Code == nameof(DiagnosticCode.InvalidAssignment_Kd));
        var valid = source.Replace("let v = value@s", "var slot = value@move\n    let v = slot@s", StringComparison.Ordinal);
        var c = MinimalEmissionTest.Analyze(valid);
        Assert.True(c.Binding.Result.IsComplete && c.Analysis.IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        NativeAllocationAudit.WriteFixture("GenericAdaptationWritableSlot", valid, 0, 0, 0);
    }

    // SPEC 8.14, 8.15.2 (G642): an acquisition's Copy evidence is the 8.3 proof of the complete Type in each Semantics case, at every
    // reader: a bare Place (a Tuple, a Closure), a Consuming call (7.7.3), `@copy` (13.5.3), a special receiver's part (6.3.4), and at
    // 64 cases, the bound, inclusive, and an omitted capture list (7.7.2, BU-84 S3; PLAN G748). Labels from SPEC: rows 1, 2 and 5-9 are
    // valid (owner or ref, T is Copy: an omitted list's Copy, nested too, `(T, i32)`, `(ref/T, i32)` and the Closure over them); each
    // other row is invalid in one case (a uniq case, or an owner case without Copy evidence, 3.5.2) with its record.
    [Theory]
    [InlineData("func f<s/T>(value: s/T) -> ()\n    s is owner or ref\n    T is Copy\n    let g = func () -> i32\n        let z = value\n        return 0\n    _ = g()\n", "")]
    [InlineData(
        "func f<s/T>(value: s/T) -> ()\n    s is owner or ref\n    T is Copy\n    let g = func () -> i32\n        let k = func () -> i32\n" +
        "            let z = value@follow\n            return 0\n        return k()\n    _ = g()\n",
        "")]
    [InlineData(
        "func f<s/T>(value: s/T) -> ()\n    s is owner or ref\n    let g = func () -> i32\n        let z = value\n        return 0\n    _ = g()\n",
        nameof(DiagnosticCode.TransferRequired_Kd))]
    [InlineData(
        "func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    let g = func () -> i32\n        _ = value\n        return 0\n    _ = g()\n",
        nameof(DiagnosticCode.TransferRequired_Kd))]
    [InlineData("func f<s/T>(value: s/T) -> ()\n    s is owner or ref\n    T is Copy\n    let t = (value, 1)\n    let u = t\n    let w = t\n", "")]
    [InlineData(
        "func f<s/T>(value: s/T) -> ()\n    s is owner or ref\n    T is Copy\n    let c = func [value] () -> ()\n        takeOR(value@move)\n" +
        "    let d = c\n    c()\n    c()\n",
        "")]
    [InlineData(
        "func f<s/T>(value: s/T) -> ()\n    s is owner or ref\n    T is Copy\n    let t = (value, 1)\n    let u = t@copy\n    let w = value@copy\n",
        "")]
    [InlineData("receiver ref", "")]
    [InlineData("six ref", "")]
    [InlineData(
        "func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    let c = func [value] () -> ()\n        takeOU(value@move)\n    c()\n",
        nameof(DiagnosticCode.TransferRequired_Kd))]
    [InlineData(
        "func f<s/T>(value: s/T) -> ()\n    s is owner or ref\n    let t = (value@move, 1)\n    let u = t\n",
        nameof(DiagnosticCode.TransferRequired_Kd))]
    [InlineData("func f<s/T>(value: s/T) -> ()\n    s is owner or uniq\n    T is Copy\n    let u = value@copy\n", nameof(DiagnosticCode.NonCopyOperand_Kd))]
    [InlineData("receiver uniq", nameof(DiagnosticCode.InvalidAssignment_Kd))]
    [InlineData("six uniq", nameof(DiagnosticCode.TransferRequired_Kd))]
    public void ACopyInEveryCaseIsTheAcquisitionsEvidence(string program, string code)
    {
        var source = program switch
        {
            "receiver ref" => string.Format(CultureInfo.InvariantCulture, Receiver, "ref", string.Empty),
            "receiver uniq" => string.Format(CultureInfo.InvariantCulture, Receiver, "uniq", "@move"),
            "six ref" => string.Format(CultureInfo.InvariantCulture, Six, "ref"),
            "six uniq" => string.Format(CultureInfo.InvariantCulture, Six, "uniq"),
            _ => Sink + program + Main,
        };
        AssertCheck(source, code);
    }

    // SPEC 13.5.5, 8.14, 8.15.2 (PLAN G755): `p@s` under `s is objref or objuniq` is a pair layer (the application `s/Node`, PLAN G759)
    // whose bare acquisition is planned per case (objref Copies, objuniq Reborrows), its PairAcquire naming the binder in MIR. Labels from
    // SPEC: the first four are valid (a `let`, sequential Reborrows, a call argument, a discard); the others are invalid in the objuniq
    // case, a Reborrow of `y` while an earlier one lives (8.15.2), with that case's Loan conflict. The last two rows keep an adaptation
    // family, `s is uniq or objuniq` (the uniq case borrows `p`'s slot), with the same labels.
    [Theory]
    [InlineData("    let z = y\n    return 0\n", "")]
    [InlineData("    let z = y\n    _ = z\n    let w = y\n    _ = w\n    return 0\n", "")]
    [InlineData("    return h(y)\n", "")]
    [InlineData("    _ = y\n    return 0\n", "")]
    [InlineData("    let z = y\n    let w = y\n    _ = z\n    _ = w\n    return 0\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let z = y\n    _ = y\n    _ = z\n    return 0\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let z = y\n    _ = h(y)\n    _ = z\n    return 0\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let z = y\n    _ = z\n    let w = y\n    _ = w\n    return 0\n", "", "s is uniq or objuniq")]
    [InlineData("    let z = y\n    let w = y\n    _ = z\n    _ = w\n    return 0\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "s is uniq or objuniq")]
    public void AnAdaptationFamilyIsAcquiredPerCase(string body, string code, string premise = "s is objref or objuniq")
        => AssertCheck(
            "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\nfunc h<U>(u: U) -> i32 => 0\n" +
            $"func f<s/T>(m: s/T, o: obj/Node) -> i32\n    {premise}\n    var p = o@move\n    let y = p@s\n" + body +
            "public func main()\n    Console.writeLine(\"p\")\n",
            code);

    // SPEC 15.6.7, 8.14 (A3 E13 (4); PLAN G755): a pair layer `p@s` passed as a call's input is exclusive only by case and reserves where
    // it is acquired, so the call's later operand may read `p` (f5); a pair layer a call result keeps is that result's Loan (f6, f7).
    // Labels from SPEC: the first two are valid; the third moves `p` while `r`, which keeps the objuniq case's Reborrow, lives. The last
    // two rows keep an adaptation family (`s is uniq or objuniq`, PLAN G759), invalid as the third and valid as the second.
    [Theory]
    [InlineData("    return h2(p@s, p.n)\n", "")]
    [InlineData("    let r = id(p@s)\n    _ = r\n    let q = p@move\n    return 0\n", "")]
    [InlineData("    let r = id(p@s)\n    let q = p@move\n    _ = r\n    return 0\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let r = id(p@s)\n    let q = p@move\n    _ = r\n    return 0\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "s is uniq or objuniq")]
    [InlineData("    let r = id(p@s)\n    _ = r\n    let q = p@move\n    return 0\n", "", "s is uniq or objuniq")]
    public void AFamilyCallInputReservesWhereItIsAcquired(string body, string code, string premise = "s is objref or objuniq")
        => AssertCheck(
            "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\nfunc h2<U>(u: U, k: i32) -> i32 => 0\n" +
            $"func id<V>(x: V) -> V => x@move\nfunc f<s/T>(m: s/T, o: obj/Node) -> i32\n    {premise}\n    var p = o@move\n" + body +
            "public func main()\n    Console.writeLine(\"p\")\n",
            code);

    // SPEC 8.15.2, 15.6 (PLAN G3008): a family in a struct's own pair slot is read in its case, as one that a call is handed: `r` keeps the
    // Reborrow that the objuniq case put there, so moving `p` before its last use is refused, once, beside the slot's missing evidence for
    // its Object Target (SPEC 8.7.3), at the Field and at the parameter.
    [Fact]
    public void AFamilyInAStructsPairSlotIsReadInItsCase()
        => Assert.Equal(
            [nameof(DiagnosticCode.UnprovenConstraint_Kd), nameof(DiagnosticCode.UnprovenConstraint_Kd), nameof(DiagnosticCode.ComparisonLoanConflict_Kd)],
            DiagnosticCorpus.Check(
                "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\nstruct Box<q/V> {origin a}\n    q is uniq or objuniq\n" +
                "    public let item: q{a}/V\n    public init(item: q{a}/V) => self.item = item@move\n" +
                "func f<s/T>(m: s/T, o: obj/Node) -> i32\n    s is uniq or objuniq\n    var p = o@move\n    let r = Box.init(p@s)\n" +
                "    let q = p@move\n    _ = r@move\n    return 0\npublic func main()\n    Console.writeLine(\"p\")\n").Diagnostics.Select(static x => x.Code));

    // SPEC 13.5.6, 3.4.2 (PLAN G756): `y@ref` and `y@uniq` borrow the written slot `y` whatever it stores, an adaptation family `p@s`
    // too, as for the concrete `p@objref` and `p@objuniq`. Labels from SPEC: the first three are valid (a shared borrow of a `let` slot,
    // used later; an exclusive one of a `var` slot); the others are invalid with the concrete layer's records: `@uniq` of a `let` slot
    // (13.5.5's example), and, while the shared borrow `r` of `y` lives, an exclusive borrow of `y`, a Move of its source `p`, a
    // replacement of `y` and a Move of `y` (15.6). Under `s is objref or objuniq` `p@s` is the application `s/Node` (PLAN G759); the
    // four rows after them keep a family, `s is uniq or objuniq`, whose uniq case borrows `p`'s slot (`uniq/(obj/Node)`), with the same labels. The last three
    // have the family in a Tuple, which is used as its parts (SPEC 15.6): the number beside it after `p` is gone, and not the borrow.
    [Theory]
    [InlineData("    let y = p@s\n    let r = y@ref\n", "")]
    [InlineData("    let y = p@s\n    let r = y@ref\n    let k = r\n    _ = k\n    _ = r\n", "")]
    [InlineData("    var y = p@s\n    let u = y@uniq\n", "")]
    [InlineData("    let y = p@s\n    let u = y@uniq\n", nameof(DiagnosticCode.InvalidAssignment_Kd))]
    [InlineData("    var y = p@s\n    let r = y@ref\n    let u = y@uniq\n    let k = r\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let y = p@s\n    let r = y@ref\n    let q = p@move\n    let k = r\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    var y = p@s\n    let r = y@ref\n    y = p@s\n    let k = r\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let y = p@s\n    let r = y@ref\n    let w = y@move\n    let k = r\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd))]
    [InlineData("    let y = p@s\n    let r = y@ref\n", "", "s is uniq or objuniq")]
    [InlineData("    var y = p@s\n    let u = y@uniq\n", "", "s is uniq or objuniq")]
    [InlineData("    let y = p@s\n    let u = y@uniq\n", nameof(DiagnosticCode.InvalidAssignment_Kd), "s is uniq or objuniq")]
    [InlineData("    var y = p@s\n    let r = y@ref\n    let u = y@uniq\n    let k = r\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "s is uniq or objuniq")]
    [InlineData("    let y = (p@s, 1)\n    let r = y.0@ref\n", "", "s is uniq or objuniq")]
    [InlineData("    let y = (p@s, 1)\n    let q = p@move\n    let k = y.1\n", "", "s is uniq or objuniq")]
    [InlineData("    let y = (p@s, 1)\n    let q = p@move\n    let r = y.0@ref\n", nameof(DiagnosticCode.ComparisonLoanConflict_Kd), "s is uniq or objuniq")]
    public void AnAdaptationFamilySlotIsBorrowed(string body, string code, string premise = "s is objref or objuniq")
        => AssertCheck(
            "struct Node\n    public var n: i32\n    public init(n: i32) => self.n = n\n" +
            $"func f<s/T>(m: s/T, o: obj/Node) -> i32\n    {premise}\n    var p = o@move\n" + body + "    return 0\n" +
            "public func main()\n    Console.writeLine(\"p\")\n",
            code);

    // SPEC 7.7.2, 3.5, 8.2.3: a bare entry of a written exclusive layer Reborrows whatever its referent, an identity premise on the
    // referent included, and a written shared layer Copies (dev's verdict, kept by PLAN G748/G755, which plan node-form pair layers only).
    [Theory]
    [InlineData("var g = func [x] () -> i32 => 0", "uniq", "\n    U is i32")]
    [InlineData("var g = func [x] () -> i32 => 0", "uniq", "")]
    [InlineData("var g = func [x] () -> i32 => 0", "uniq", "\n    U is (i32, i32)")]
    [InlineData("let g = func [x] () -> i32 => 0", "ref", "\n    U is i32")]
    public void AWrittenLayerUnderAnIdentityPremiseIsCapturedAsWritten(string closure, string layer, string premise)
        => AssertCheck($"func f<U>(x: {layer}{{origin a}}/U) -> i32{premise}\n    {closure}\n    return g()\npublic func main()\n    Console.writeLine(\"p\")\n", string.Empty);

    private static void AssertCheck(string source, string code)
    {
        var check = DiagnosticCorpus.Check(source);
        var codes = string.Join("; ", check.Diagnostics.Select(static x => x.Code));
        Assert.True(
            code.Length == 0 ? check.Accepted && check.Diagnostics.Length == 0 : !check.Accepted && codes.Contains(code, StringComparison.Ordinal),
            codes);
    }
}
