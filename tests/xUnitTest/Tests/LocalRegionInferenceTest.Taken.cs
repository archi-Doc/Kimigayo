// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.3.6, 15.6.5 (PLAN G2973): a region whose candidate leaves out a bound that gives nothing outlives that candidate only where a reader takes the
// candidate as the region's value, and a nested body is told it only where the region has one.
public partial class LocalRegionInferenceTest
{
    // Both stores give t's region a bound without a candidate that y outlives, beside its candidate x.
    private const string TakenPut = "    var t = x\n    put(t@uniq, y)\n";
    private const string TakenSlot = "    let g: Option<Dt{k}> = .None\n    let z: ref/i32 during k.s = y\n    var t = x\n    t = z\n";

    private const string TakenTypes = "struct Dt {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" +
        "func put(slot: uniq/(ref/i32 during (a and b)), v: ref/i32 during (a and b)) -> ()\n    slot@follow = v\nfunc owned<X>(value: X) -> i32\n    X is Owned\n    return 0\n" +
        "func pick<X>(value: X, n: bool) -> i32\n    X is Owned\n    return 0\nfunc pick<X>(value: X, n: i32) -> i32 => 1\n";

    private const string ToldTypes = "struct Hook {input}\n    public let call: Option<(ref/i32 during input) -> i32>\n    public init() => self.call = .None\n" +
        "struct Conv {i, o}\n    public let call: (ref/i32 during i) -> ref/i32 during o\n    public init(call: (ref/i32 during i) -> ref/i32 during o) => self.call = call@move\n" +
        "struct Box {b}\n    public var v: ref/i32 during b\n    public init(v: ref/i32 during b) => self.v = v\n" +
        "func idc() -> Conv{k}\n    origin k.i outlives k.o\n    return Conv.init(func [] (y: ref/i32) -> ref/i32 during y => y)\n";

    // Without a premise the program has `records`; with `y outlives x` it has none. free-*: no reader takes t's candidate. leaves: t is given out at r, which y
    // does not outlive. The takers: a Closure, also one made before the store (15.6.5: "Statements after the nested body count"), and a
    // Constraint proof. not-chosen: the proof is another overload's, which the call does not choose; chosen: it is the call's own.
    // Labels: blind .79 to .93, set 1225-m-yy (free-*, leaves).
    [Theory]
    [InlineData("free-put", "i32", "", TakenPut + "    return t@follow\n", "")]
    [InlineData("free-slot", "i32", "", TakenSlot + "    return t@follow\n", "")]
    [InlineData("leaves", "ref/i32 during r", "    origin x outlives r\n", TakenSlot + "    return t\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("closure", "ref/i32 during x", "", TakenSlot + "    let d = func [t] () -> ref/i32 during x => t\n    return d()\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("closure-before", "ref/i32 during x", "", "    var t = x\n    let d = func [t] () -> ref/i32 during x => t\n    put(t@uniq, y)\n    return d()\n", "UnprovenOriginRelation_Kd: put(t@uniq, y)")]
    [InlineData("proof", "i32", "    origin x outlives static\n", TakenSlot + "    return owned(t)\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("chosen", "i32", "    origin x outlives static\n", TakenPut + "    return pick(t, true)\n", "UnprovenOriginRelation_Kd: put(t@uniq, y)")]
    [InlineData("not-chosen", "i32", "    origin x outlives static\n", TakenPut + "    return pick(t, 1)\n", "")]
    public void ARegionOutlivesItsCandidateWhereItIsTaken(string form, string result, string premise, string body, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program(string.Empty), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    origin y outlives x\n"), string.Empty);

        string Program(string more) => $"{TakenTypes}func mt(x: ref/i32, y: ref/i32, r: ref/i32) -> {result}\n{premise}{more}{body}public func main() => ()\n";
    }

    // y.input outlives the call's region a0, whose value is a where s is a borrow and which has none where s is an owner. So a nested body may be told that y.input
    // outlives a in the one case alone (a native leak: 91 for 7 at O0 and O2), and with a borrow in every case in all (-v). What a0 has beside a, of which nothing
    // is known: the region of a maker's result and of a `.None` local.
    [Theory]
    [InlineData("maker", "wb: Conv{h}", "h.o", "    let e = idc()\n", "e@move", "    let c = func [h@move] (w: ref/i32 during y.input) -> ref/i32 during a => w\n    return c(p)\n")]
    [InlineData("none", "wb: Option<ref/i32 during e0>", "e0", "    let b: Option<Box{y0}> = .None\n    let e: Option<ref/i32 during y0.b> = .None\n", "e", "    let u: ref/i32 during y.input = p\n    let c = func [u, h@move] () -> ref/i32 during a => u\n    return c()\n")]
    public void ANestedBodyIsToldACallsValueOnlyWhereItHasOne(string form, string parameter, string end, string locals, string argument, string use)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program("s/", "s/", "    s is owner or ref\n"), $"UnprovenOriginRelation_Kd: {use.Split('\n')[^3].Trim()}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program(string.Empty, "ref/", string.Empty), string.Empty);

        string Program(string layer, string spelled, string clause)
            => $"{ToldTypes}func mkh<{layer}U>(wa: {spelled}U during a0, {parameter}) -> Hook{{k}}\n{clause}    origin {end} outlives a0\n    origin k.input outlives a0\n    return Hook.init()\n" +
                $"func f<{layer}T>(p: ref/i32, wm: Option<{spelled}(ref/i32 during p) during a>, wa: {spelled}i32 during a) -> ref/i32 during a\n{clause}{locals}" +
                $"    var h: Hook{{y}} = mkh(wa@move, {argument})\n{use}public func main() => ()\n";
    }
}
