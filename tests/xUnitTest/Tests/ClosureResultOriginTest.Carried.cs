// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// A region that a Closure carries outlives its candidate in the region's own body, whatever the Closure does with the value (SPEC 15.6.5; the owner's O-1215 (A)), so
// an input of the inferred result is published with every end that it leads to (15.8.2; Binding.BindCarried; PLAN G3429).
public partial class ClosureResultOriginTest
{
    // c.s, contravariant, has the lower bound b, and leads through h.s to r.s, which a Closure that carries it reads as o. No premise orders b and o, so c.s has no candidate and is a fixed
    // Origin of its own, which b does not outlive. Published as b, the result gave b's value out at o (99 for 7 at O0 and O2 on dev). With `b outlives o` c.s is b, and each is valid.
    // r.s may get its value behind the Closure (late), be reached through one more region (in-turn), or be carried one body further in (two-deep); the result may be a value beside it. Labels: blind, sets 1225-m-uh and -ui.
    [Theory]
    [InlineData("direct", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z", "return m(b)", "return m(b)")]
    [InlineData("stored", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: ref/i32 during c.s, t: uniq/(ref/i32 during o)) => t@follow = z", "var y: ref/i32 during o = o|m(b, y@uniq)|return y", "m(b, y@uniq)")]
    [InlineData("invariant", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (s: uniq/(ref/i32 during c.s)) -> ref/i32 during o => s@follow", "var y: ref/i32 during b = b|return m(y@uniq)", "return m(y@uniq)")]
    [InlineData("inferred-inside", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: ref/i32 during c.s)|    let y: ref/i32 during o = z|    return y", "return m(b)", "return m(b)")]
    [InlineData("late", "var rr: Option<D{r}> = .None|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|let g1 = func [e4, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z|rr = .Some(D.init(o))|return g1@move", "return m(b)", "return m(b)")]
    [InlineData("in-turn", "var rr: Option<D{r}> = .Some(D.init(o))|var gg: Option<C{g}> = .None|let e5: Option<ref/(ref/i32 during h.s) during g.s> = .None|let e7: Option<ref/(ref/i32 during g.s) during r.s> = .None|return func [e4, e5, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z", "return m(b)", "return m(b)")]
    [InlineData("two-deep", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7, o] ()|    return func [e4, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z", "let g = m()|return g(b)", "return g(b)")]
    [InlineData("beside", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|let g1 = func [e4, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z|let g2 = func [g1] ()|    let y = g1|    return y|return (g1, g2@move)", "let g = m.1()|return g(b)", "return g(b)")]
    [InlineData("read-alone", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: ref/i32 during c.s) -> i32 => z@follow", "let n = m(b)|return o", "let n = m(b)")]
    public void AnInputIsPublishedWithWhatACarriedRegionLeadsTo(string form, string lines, string use, string record)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", CarriedProgram(string.Empty, lines, use), $"UnprovenOriginRelation_Kd: {record}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", CarriedProgram("    origin b outlives o\n", lines, use), string.Empty);
    }

    // The Origin of its own asks nothing of a result that is not called, nor of a value that names no Origin, at an exclusive input too; only `static` data outlives it, o does not.
    // A definition with a pair says the same in each case, and a bound that holds in each holds in all of them. Labels: blind VALID .86 to .89, set 1225-m-uj; filled and static-alone on the author's.
    [Theory]
    [InlineData("uncalled", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z", "return o", "")]
    [InlineData("both-places", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: ref/i32 during c.s, t: uniq/(Option<ref/i32 during c.s>)) -> ref/i32 during o => z", "return o", "")]
    [InlineData("exclusive", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (s: uniq/(ref/i32 during c.s)) -> ref/i32 during o => s@follow", "return o", "")]
    [InlineData("empty", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: uniq/(Option<ref/i32 during c.s>)) -> i32 => 1", "var y: Option<ref/i32> = .None|let n = m(y@uniq)|return o", "")]
    [InlineData("filled", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: uniq/(Option<ref/i32 during c.s>)) -> i32 => 1", "var y: Option<ref/i32> = .Some(o)|let n = m(y@uniq)|return o", "UnprovenOriginRelation_Kd: let n = m(y@uniq)")]
    [InlineData("static-alone", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7] (z: ref/i32 during c.s) -> ref/i32 during o => z", "return m(o)", "UnprovenOriginRelation_Kd: return m(o)")]
    public void AnInputWithoutACandidateIsAFixedOriginOfItsOwn(string form, string lines, string use, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, CarriedProgram(string.Empty, lines, use), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-pair", CarriedProgram(string.Empty, lines, use, "<s/T>", ", w: ref/(s/T)"), records);
    }

    // What the Closure stores through an exclusive input is asked of what the input is published as: y takes that Origin, which every Origin is outlived by, so a b stored there would come out at o.
    // Where a nested body supplies it at an exclusive input alone, the position is the located limit (HeldValue). Labels: the author's.
    [Theory]
    [InlineData("beside-an-input", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7, b] (z: Option<ref/i32 during c.s>, t: uniq/(Option<ref/i32 during c.s>)) => t@follow = .Some(b)", "m(.None, y@uniq)", "UnprovenOriginRelation_Kd: return func [e4, e7, b] (z: Option<ref/i32 during c.s>, t: uniq/(Option<ref/i32 during c.s>)) => t@follow = .Some(b)")]
    [InlineData("alone", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|return func [e4, e7, b] (t: uniq/(Option<ref/i32 during c.s>)) => t@follow = .Some(b)", "m(y@uniq)", "Unsupported_Kd: var cc: Option<C{c}> = .None | UnprovenOriginRelation_Kd: return func [e4, e7, b] (t: uniq/(Option<ref/i32 during c.s>)) => t@follow = .Some(b)")]
    [InlineData("handed-on", "var rr: Option<D{r}> = .Some(D.init(o))|let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None|let g1 = func [e4, b] (t: uniq/(Option<ref/i32 during c.s>)) => t@follow = .Some(b)|return func [e4, e7, g1] (z: Option<ref/i32 during c.s>, t: uniq/(Option<ref/i32 during c.s>)) => g1(t)", "m(.None, y@uniq)", "UnprovenOriginRelation_Kd: let g1 = func [e4, b] (t: uniq/(Option<ref/i32 during c.s>)) => t@follow = .Some(b) | UnprovenOriginRelation_Kd: return func [e4, e7, g1] (z: Option<ref/i32 during c.s>, t: uniq/(Option<ref/i32 during c.s>)) => g1(t)")]
    public void WhatIsStoredAtSuchAnInputIsAskedOfItsOrigin(string form, string lines, string call, string records)
    {
        var use = $"var y: Option<ref/i32> = .None|{call}|match y|    .Some(let x) => return x|    .None => return o";
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", CarriedProgram(string.Empty, lines, use), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", CarriedProgram("    origin b outlives o\n", lines, use), string.Empty);
    }

    // With a source, no candidate and an exclusive input alone, 15.8.2 publishes the source, which no rule here reads yet: the located limit, never an error of the language (valid: b outlives o, l and p).
    [Fact]
    public void ASourceBesideLowerBoundsAtAnExclusiveInputIsTheLocatedLimit()
    {
        var program = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32, l: ref/i32, p: ref/i32) -> ref/i32 during o\n    origin b outlives l\n    origin b outlives p\n    origin b outlives o\n    let f = func [b, l, p] ()\n" +
            "        var cc: Option<C{c}> = .None\n        let e1: Option<ref/(ref/i32 during c.s) during l> = .None\n        let e2: Option<ref/(ref/i32 during c.s) during p> = .None\n        let r1: Option<ref/i32 during c.s> = .Some(b)\n" +
            "        return func [r1] (t: uniq/(Option<ref/i32 during c.s>)) => t@follow = r1\n    let m = f@move()\n    var y: Option<ref/i32> = .None\n    m(y@uniq)\n    match y\n        .Some(let x) => return x\n        .None => return o\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines("source", program, "Unsupported_Kd: var cc: Option<C{c}> = .None");
    }

    // c.s in the meet of each of two exclusive inputs: neither names it whole, so each is the located limit without the clause (99 for 7 on dev). Label: Q-1628's reader.
    [Theory]
    [InlineData("", "Unsupported_Kd: var cc: Option<C{c}> = .None | UnprovenOriginRelation_Kd: m(x@uniq, y@uniq, z@uniq)")]
    [InlineData("    origin b outlives o\n", "")]
    public void AnInputInTwoMeetsIsReadWithWhatACarriedRegionLeadsTo(string premise, string records)
    {
        var program = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32, p: ref/i32) -> ref/i32 during o\n{premise}    let f = func [o, b, p] ()\n        var hh: Option<C{{h}}> = .None\n        var cc: Option<C{{c}}> = .None\n" +
            "        let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n        let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n        var rr: Option<D{r}> = .Some(D.init(o))\n        let e7: Option<ref/(ref/i32 during h.s) during r.s> = .None\n" +
            "        return func [e4, e7] (s: uniq/(ref/i32 during (c.s and o)), u: uniq/(ref/i32 during (c.s and p)), t: uniq/(ref/i32 during o)) => t@follow = s@follow\n" +
            "    let m = f@move()\n    var x: ref/i32 = b\n    var y: ref/i32 = p\n    var z: ref/i32 during o = o\n    m(x@uniq, y@uniq, z@uniq)\n    return z\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(premise, program, records);
    }

    // What a nested body supplies at a slot that waits for its value reaches an input's meet with no clause between b and o (nr-slot). Label: blind VALID, set 1225-m-uo.
    [Fact]
    public void AStoreOfASuppliedValueAtAMeetOfAnExclusiveInputIsValid()
    {
        var program = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32, p: ref/i32) -> ref/i32 during o\n    let f = func [o, b, p] ()\n        var hh: Option<C{{h}}> = .None\n        let tt: Option<C{{t}}> = .None\n            origin t.s outlives h.s\n" +
            "        var cc: Option<C{c}> = .None\n        let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n        let e4: Option<ref/(ref/i32 during c.s) during t.s> = .None\n        let w = func [e4] (z: ref/i32 during b) -> ref/i32 during t.s => z\n" +
            "        let r = w(b)\n        let r2: ref/i32 during (h.s and o) = r\n        return func [r2] (s: uniq/(ref/i32 during (h.s and o))) => s@follow = r2\n    let g = f@move()\n    var x: ref/i32 = o\n    g(x@uniq)\n    return o\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines("nr-slot", program, string.Empty);
    }

    // k returns at o; f's body has the regions h.s and c.s of two `.None` locals, c.s above b and h.s, and `lines`; m is f's result.
    private static string CarriedProgram(string premise, string lines, string use, string pair = "", string input = "")
        => $"{SupplyTypes}func k{pair}(b: ref/i32, o: ref/i32{input}) -> ref/i32 during o\n{premise}    let f = func [o, b] ()\n        var hh: Option<C{{h}}> = .None\n        var cc: Option<C{{c}}> = .None\n" +
            "        let e0: Option<ref/(ref/i32 during c.s) during b> = .None\n        let e4: Option<ref/(ref/i32 during c.s) during h.s> = .None\n" +
            $"        {lines.Replace("|", "\n        ")}\n    let m = f@move()\n    {use.Replace("|", "\n    ")}\npublic func main() => ()\n";
}
