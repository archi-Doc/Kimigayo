// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 15.3.6, 15.6.5 (PLAN G2973): a region whose candidate leaves out a bound that gives nothing outlives that candidate only where a reader takes the
// candidate as the region's value, and a nested body is told it only where the region has one.
public partial class LocalRegionInferenceTest
{
    // Both stores give t's region a bound without a candidate that y outlives, beside its candidate x.
    private const string TakenPut = "    var t = x\n    put(t@uniq, y)\n";
    private const string TakenEnd = "    let g: Option<Dt{k}> = .None\n    let z: ref/i32 during k.s = y\n    var t = x\n";
    private const string TakenSlot = TakenEnd + "    t = z\n";

    private const string TakenTypes = "struct Dt {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" +
        "func put(slot: uniq/(ref/i32 during (a and b)), v: ref/i32 during (a and b)) -> ()\n    slot@follow = v\nfunc same(p: uniq/(ref/i32 during a), q: uniq/(ref/i32 during a)) -> () => ()\nfunc owned<X>(value: X) -> i32\n    X is Owned\n    return 0\n" +
        "func pick<X>(value: X, n: bool) -> i32\n    X is Owned\n    return 0\nfunc pick<X>(value: X, n: i32) -> i32 => 1\n";

    private const string ToldTypes = "struct Hook {input}\n    public let call: Option<(ref/i32 during input) -> i32>\n    public init() => self.call = .None\n" +
        "struct Conv {i, o}\n    public let call: (ref/i32 during i) -> ref/i32 during o\n    public init(call: (ref/i32 during i) -> ref/i32 during o) => self.call = call@move\n" +
        "struct Box {b}\n    public var v: ref/i32 during b\n    public init(v: ref/i32 during b) => self.v = v\n" +
        "func idc() -> Conv{k}\n    origin k.i outlives k.o\n    return Conv.init(func [] (y: ref/i32) -> ref/i32 during y => y)\n";

    // Without a premise the program has `records`; with `y outlives x` it has none. free-*: no reader takes t's candidate. leaves: t is given out at r, which y
    // does not outlive. The takers: a Closure, also one made before the store (15.6.5: "Statements after the nested body count"), and a
    // Constraint proof. not-chosen: the proof is another overload's, which the call does not choose; chosen: it is the call's own.
    // cycle, equal: the proof reads q, one variable with t (15.3.6), whose bound is the one left out (a native leak: 91 for 7 at O0).
    // Labels: blind .79 to .93, set 1225-m-yy (free-*, leaves).
    [Theory]
    [InlineData("free-put", "i32", "", TakenPut + "    return t@follow\n", "")]
    [InlineData("free-slot", "i32", "", TakenSlot + "    return t@follow\n", "")]
    [InlineData("leaves", "ref/i32 during r", "    origin x outlives r\n", TakenSlot + "    return t\n", "UnprovenOriginRelation_Kd: return t")]
    [InlineData("closure", "ref/i32 during x", "", TakenSlot + "    let d = func [t] () -> ref/i32 during x => t\n    return d()\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("closure-before", "ref/i32 during x", "", "    var t = x\n    let d = func [t] () -> ref/i32 during x => t\n    put(t@uniq, y)\n    return d()\n", "UnprovenOriginRelation_Kd: put(t@uniq, y)")]
    [InlineData("proof", "i32", "    origin x outlives static\n", TakenSlot + "    return owned(t)\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("cycle", "i32", "    origin x outlives static\n", TakenEnd + "    var q = t\n    t = z\n    q = t\n    t = q\n    return owned(q)\n", "UnprovenOriginRelation_Kd: t = z")]
    [InlineData("equal", "i32", "    origin x outlives static\n", TakenEnd + "    var q = t\n    same(t@uniq, q@uniq)\n    t = z\n    return owned(q)\n", "UnprovenOriginRelation_Kd: t = z")]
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
    // is known: the region of a maker's result, in a local and in the call itself, and of a `.None` local.
    [Theory]
    [InlineData("maker", "wb: Conv{h}", "h.o", "    let e = idc()\n", "e@move", "    let c = func [h@move] (w: ref/i32 during y.input) -> ref/i32 during a => w\n    return c(p)\n")]
    [InlineData("inline", "wb: Conv{h}", "h.o", "", "idc()", "    let c = func [h@move] (w: ref/i32 during y.input) -> ref/i32 during a => w\n    return c(p)\n")]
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

    // h.o is a0, whose value is the maker's own region where s is an owner and a beside it where s is a borrow: the limit of the one case leaves the bound of every
    // case in the solution (8.15.2), so nothing more is asked of it. -i: p does not outlive r. Labels: blind VALID .90, .87 (`k-eo-let-let-{ret,ci}-v`).
    [Theory]
    [InlineData("result", "    return t\n")]
    [InlineData("closure", "    let c = func [t] () => t\n    return c()\n")]
    public void ALimitOfOneCaseLeavesTheBoundOfEveryCase(string form, string use)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", Program(string.Empty), "UnprovenOriginRelation_Kd: let t = join(p, wa@move, g@move, r)");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", Program("    origin p outlives r\n"), string.Empty);

        string Program(string more)
            => $"{ToldTypes}func join<s2/U>(w: ref/i32 during p0, wa: s2/U during a0, wb: Conv{{h}}, z: ref/i32 during z0) -> ref/i32 during q\n    s2 is owner or ref\n" +
                "    origin p0 outlives h.i\n    origin h.o == a0\n    origin a0 outlives q\n    origin z0 outlives q\n    let c = wb.call@move\n    return c(w)\n" +
                $"func f<s/T>(p: ref/i32, wm: Option<s/(ref/i32 during p) during a>, wa: s/i32 during a, r: ref/i32) -> ref/i32 during r\n    s is owner or ref\n    origin a outlives r\n{more}" +
                $"    let g = idc()\n    let t = join(p, wa@move, g@move, r)\n{use}public func main() => ()\n";
    }

    // As above with nothing that says of p what the limit asks: h.o gives a0 nothing, so where s is a borrow a0 is the limit, which h.o, and so p, owes to
    // outlive (the owner's O-1126 (A)), as with `ref` written; with two limits in the case it is their meet, so either premise is enough.
    [Theory]
    [InlineData("a", "", "", "")]
    [InlineData("static", "", "", "")]
    [InlineData("a", ", wc: s2/U during a0", ", wc: s/i32 during c", ", wc@move")]
    [InlineData("c", ", wc: s2/U during a0", ", wc: s/i32 during a", ", wc@move")]
    public void ABoundOfEveryCaseThatGivesNothingOutlivesTheLimitOfOneCase(string limit, string parameter, string second, string argument)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{limit}{second}-i", Program(string.Empty), $"UnprovenOriginRelation_Kd: return sink(p, wa@move{argument}, g@move)");
        CompilationTestHelper.AssertRecordsAtLines($"{limit}{second}-v", Program($"    origin p outlives {limit}\n"), string.Empty);

        string Program(string more)
            => $"{ToldTypes}func sink<s2/U>(w: ref/i32 during p0, wa: s2/U during a0{parameter}, wb: Conv{{h}}) -> i32\n    s2 is owner or ref\n    origin p0 outlives h.i\n    origin h.o == a0\n    return 7\n" +
                $"func f<s/T>(p: ref/i32, wa: s/i32 during {limit}{second}) -> i32\n    s is owner or ref\n{more}    let g = idc()\n    return sink(p, wa@move{argument}, g@move)\npublic func main() => ()\n";
    }

    // SPEC 8.15.2, 15.3.6, 15.6.4 step 3: such a relation is asked of the one value a0 has for every case. Asking it of each Origin that bounds a0, in the cases where
    // it does, loses a debt: `y outlives a` leaves y, or a chain up to it, out of that value, and where s is an owner y owes to outlive the callee's m.input, or z, the
    // whole of a0 there (wf, value, equal, result: native leaks, 91). The debt may come from a second variable or a later call (late), and a0 may be held by the
    // result or an argument (result, uniq). The twins that state it are valid and refused too (PLAN G834-b).
    [Theory]
    [InlineData("wf", "wy: ref/i32 during w0", "ref/i32 during m.input", "", "", "return sink(z, y, wa@move, g@move, wd@move)")]
    [InlineData("value", "wy: ref/i32 during w0", "ref/i32 during m.input", "", "", "let k = sink<s/i32>\n    return k(z, y, wa@move, g@move, wd@move)")]
    [InlineData("equal", "wp: ref/i32 during p0", "ref/i32 during m.input", "    origin p0 outlives h.i\n", "", "return sink(z, y, wa@move, g@move, wd@move)")]
    [InlineData("turn", "wl: u2/X during x0, wq: v2/W during x0", "u2/X during m.input", "    origin a0 outlives x0\n    origin x0 outlives m.input\n", "", "return sink(z, wl@move, wq@move, wa@move, g@move, wd@move)")]
    [InlineData("result", "wq: ref/i32", "Conv{r}", "    origin r.i == a0\n    origin r.o == m.input\n", "", "let k = sink(z, z@follow, wa@move, g@move, wd@move)\n    let c = k.call@ref\n    return c@follow(y)")]
    [InlineData("late", "wk: uniq/Cell{t}", "i32", "    origin t.r outlives a0\n", "    origin y outlives c.input\n", "var e = Cell.init()\n    let n = sink(z, e@uniq, wa@move, g@move, wd@move)\n    let n0 = tie(d@uniq, e@uniq)\n    let c = d.call@ref\n    return c@follow(y)")]
    [InlineData("uniq", "wk: uniq/Conv{j}", "i32", "    origin j.i outlives a0\n", "    origin y outlives c.input\n", "let n = sink(z, d@uniq, wa@move, g@move, wd@move)\n    let c = d.call@ref\n    return c@follow(y)")]
    public void ARelationIsAskedOfAFoldedVariablesWholeValue(string name, string input, string result, string relations, string premise, string body)
    {
        var turn = name == "turn";
        CompilationTestHelper.AssertRecordsAtLines(
            name,
            $"{ToldTypes}struct Cell {{r}}\n    public var v: Option<ref/i32 during r>\n    public init() => self.v = .None\nfunc tie(wk: uniq/Conv{{j}}, wt: uniq/Cell{{t}}) -> i32\n    origin j.i outlives t.r\n    return 1\n" +
            $"func sink<s2/U{(turn ? ", u2/X, v2/W" : string.Empty)}>(wz: ref/(ref/i32 during w0) during a0, {input}, wa: s2/U during a0, wb: Conv{{h}}, wd: Hook{{m}}) -> {result}\n    s2 is owner or ref\n{(turn ? "    u2 is owner or ref\n    v2 is owner or ref\n" : string.Empty)}" +
            $"    origin h.o == a0\n    origin a0 outlives m.input\n{relations}    return $abort(\"no\")\n" +
            $"func f<s/T{(turn ? ", u/X, v/W" : string.Empty)}>(z: ref/(ref/i32 during w), y: ref/i32, wa: s/i32 during a, wm: Option<s/(ref/i32 during a) during c.input>, wd: Hook{{c}}{(turn ? ", wl: u/i32 during l, wq: v/i32 during static" : string.Empty)}) -> " +
            $"{(turn ? "u/i32" : "ref/i32")} during c.input\n    s is owner or ref\n{(turn ? "    u is owner or ref\n    v is owner or ref\n    origin l outlives a\n" : string.Empty)}    origin z outlives c.input\n    origin y outlives a\n{premise}" +
            $"    let g = idc()\n    var d = idc()\n    {body}\npublic func main() => ()\n",
            $"UnprovenOriginRelation_Kd: {body.Split('\n').First(x => x.Contains("(z, ", StringComparison.Ordinal)).Trim()}");
    }
}
