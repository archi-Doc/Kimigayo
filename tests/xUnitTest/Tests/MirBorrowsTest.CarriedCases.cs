// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Xunit;

namespace XunitTest;

/// <summary>The Semantics cases in which a region's slot exists (SPEC 8.1.2, 8.15.2) and those in which a Closure carries the region (SPEC
/// 15.6.5): each case has its own complete Types, so a pair layer's outer Origin is named in its binder's borrow cases alone (DECISIONS
/// RS-F6). A record is stated as <c>Code@line</c>, none for a valid program.</summary>
public sealed partial class MirBorrowsTest
{
    // `var c: D{x}` gives the covariant region x.s.
    private const string CaseD = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n";

    // `C{x}` gives the contravariant region x.s.
    private const string CaseC = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";

    private const string CaseNeed = "func need<T>(t: ref/T) -> i32\n    T is Owned\n    return 0\n";

    private const string CaseW = "struct W<T>\n    T is Owned\n    public let v: T\n";

    private const string CaseF = "func f<s/T>(p: ref/i32) -> i32\n    s is owner or ref\n";

    private const string CaseStatic = "func f<s/T>(p: ref/i32 during static) -> i32\n    s is owner or ref\n";

    // x.s is p in every case, and b names it where s is a borrow alone.
    private const string CaseSlot = "    var c: D{x} = D.init(v: p)\n    var b: Option<s/i32 during x.s> = .None\n";

    // y.s is hy.s in every case, and x.s is bounded below by y.s,
    private const string CaseLower = "    t is owner or ref\n    var cy: C{y} = hy@move\n    var b: Option<C{x}> = .None\n        origin x.s outlives y.s\n";

    // and by `static` where t is ref: there its candidate names no region.
    private const string CaseAbove = "    var g: Option<t/(ref/i32 during x.s) during static> = .None\n";

    private const string CaseEnd = "    return 0\npublic func main() => ()\n";

    // SPEC 15.2.3, 8.15.2, 8.1.2: `T is Owned` of a Type whose pair layer names x.s asks x.s to be `static` in the cases that have the slot
    // alone: over an own region, `static` there (ownslot-v; ownslot2-v in a Closure), both rejected before, and over a region carried
    // there alone (the owned and hdr rows; two binders, ow2-v and own-np-v; a Function Type's input, oft-v; the original `s/T`, oorig-v).
    // Invalid: a slot that every case has (ownslot-i), a parameter's Origin, whose one judgment is made whatever its slot is
    // (owned-param-i), and a region that is not `static` where the slot exists (owned-slot-i).
    [Theory]
    [InlineData("ownslot-v", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let k: Option<t/i32 during x.s> = .None\n    return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("ownslot2-v", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let d = func [b@move] () -> i32\n        let k: Option<t/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("owned-slot-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("owned-let-v", CaseD + CaseNeed + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("hdr-slot-v", CaseD + CaseW + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] (o: Option<W<s/i32 during x.s>>) -> i32 => 0\n" + CaseEnd, "")]
    [InlineData("ow2-v", CaseD + CaseNeed + "func f<s/T, t/U>(p: ref/i32 during static) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var b: (Option<s/i32 during x.s>, Option<t/i32 during x.s>) = (.None, .None)\n    let d = func [b@move] () -> i32\n        let k: Option<t/i32 during x.s> = .None\n        return need(k@ref)\n" + CaseEnd, "")]
    [InlineData("own-np-v", CaseD + CaseNeed + "func f<s/T, t/U>(p: ref/i32 during static) -> i32\n    s is owner or ref\n    t is owner or ref\n    var c: D{x} = D.init(v: p)\n    var b: Option<s/(t/i32 during x.s) during x.s> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("hdr2b-v", CaseD + CaseW + CaseStatic + "    let c: D{x} = D.init(v: p)\n    let b: Option<s/i32 during x.s> = .None\n    let d = func [b@move] () -> i32\n        let k: Option<ref/i32 during x.s> = .None\n        let e = func [k@move] (o: Option<W<s/i32 during x.s>>) -> i32 => 0\n        return 0\n" + CaseEnd, "")]
    [InlineData("oft-v", CaseD + CaseNeed + CaseStatic + CaseSlot + "    let d = func [b@move] () -> i32\n        let z: Option<(Option<s/i32 during x.s>) -> i32> = .None\n        return need(z@ref)\n" + CaseEnd, "")]
    [InlineData("oorig-v", CaseD + CaseNeed + CaseStatic + "    T is Owned\n    var c: D{x} = D.init(v: p)\n    var b: Option<s/T during x.s> = .None\n    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "")]
    [InlineData("ownslot-i", CaseC + CaseNeed + "func f<t/U>(hy: C) -> i32\n" + CaseLower + CaseAbove + "    let k: Option<ref/i32 during x.s> = .None\n    return need(k@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@14")]
    [InlineData("owned-param-i", CaseD + CaseNeed + "func f<s/T>(p: ref/i32, o: Option<s/i32 during p>) -> i32\n    s is owner or ref\n    return need(o@ref)\npublic func main() => ()\n", "UnprovenConstraint_Kd@9")]
    [InlineData("owned-slot-i", CaseD + CaseNeed + CaseF + CaseSlot + "    let d = func [b@move] () -> i32 => need(b@ref)\n" + CaseEnd, "UnprovenConstraint_Kd@11")]
    public void ASlotsOriginIsOwnedInTheCasesThatHaveIt(string form, string program, string record)
        => AssertCaseRecord(form, program, record);

    private static void AssertCaseRecord(string form, string program, string record)
        => CompilationTestHelper.AssertRecordsAtLines(
            form, program, record.Split('@') is [var code, var line] ? $"{code}: {program.Split('\n')[int.Parse(line, CultureInfo.InvariantCulture) - 1].Trim()}" : record);
}
