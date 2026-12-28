// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// A region that a Closure carries outlives its candidate in the region's own body, whatever the Closure does with the value (SPEC 15.6.5; the owner's O-1215 (A)), so
// an input of the inferred result is published with every end that it leads to (15.8.2; Binding.BindCarried; PLAN G3429).
public partial class ClosureResultOriginTest
{
    private const string OpenEnds = "var hh: Option<C{origin h}> = .None|var cc: Option<C{origin c}> = .None|let e4: Option<ref{h}/ref{c}/i32> = .None|let e0: Option<ref{";
    private const string OpenCarried = "var rr: Option<D{origin r}> = .Some(D.init(q))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32) -> ref{";

    // c, contravariant, has the lower bound b, and leads through h to r, which a Closure that carries it reads as o. No premise orders b and o, so c has no candidate and is a fixed
    // Origin of its own, which b does not outlive. Published as b, the result gave b's value out at o (99 for 7 at O0 and O2 on dev). With `b outlives o` c is b, and each is valid.
    // r may get its value behind the Closure (late), be reached through one more region (in-turn), or be carried one body further in (two-deep); the result may be a value beside it. Labels: blind, sets 1225-m-uh and -ui.
    [Theory]
    [InlineData("direct", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32) -> ref{o}/i32 => z", "return m(b)", "return m(b)")]
    [InlineData("stored", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32, t: uniq/ref{o}/i32) => t@follow = z", "var y: ref{o}/i32 = o|m(b, y@uniq)|return y", "m(b, y@uniq)")]
    [InlineData("invariant", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (s: uniq/ref{c}/i32) -> ref{o}/i32 => s@follow", "var y: ref{b}/i32 = b|return m(y@uniq)", "return m(y@uniq)")]
    [InlineData("inferred-inside", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32)|    let y: ref{o}/i32 = z|    return y", "return m(b)", "return m(b)")]
    [InlineData("late", "var rr: Option<D{origin r}> = .None|let e7: Option<ref{r}/ref{h}/i32> = .None|let g1 = func [e4, e7] (z: ref{c}/i32) -> ref{o}/i32 => z|rr = .Some(D.init(o))|return g1@move", "return m(b)", "return m(b)")]
    [InlineData("in-turn", "var rr: Option<D{origin r}> = .Some(D.init(o))|var gg: Option<C{origin g}> = .None|let e5: Option<ref{g}/ref{h}/i32> = .None|let e7: Option<ref{r}/ref{g}/i32> = .None|return func [e4, e5, e7] (z: ref{c}/i32) -> ref{o}/i32 => z", "return m(b)", "return m(b)")]
    [InlineData("two-deep", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7, o] ()|    return func [e4, e7] (z: ref{c}/i32) -> ref{o}/i32 => z", "let g = m()|return g(b)", "return g(b)")]
    [InlineData("beside", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|let g1 = func [e4, e7] (z: ref{c}/i32) -> ref{o}/i32 => z|let g2 = func [g1] ()|    let y = g1|    return y|return (g1, g2@move)", "let g = m.1()|return g(b)", "return g(b)")]
    [InlineData("read-alone", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32) -> i32 => z@follow", "let n = m(b)|return o", "let n = m(b)")]
    public void AnInputIsPublishedWithWhatACarriedRegionLeadsTo(string form, string lines, string use, string record)
    {
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", CarriedProgram(string.Empty, lines, use), $"UnprovenOriginRelation_Kd: {record}");
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", CarriedProgram("    origin b outlives o\n", lines, use), string.Empty);
    }

    // The Origin of its own asks nothing of a result that is not called, nor of a value that names no Origin, at an exclusive input too; only `static` data outlives it, o does not.
    // A definition with a pair says the same in each case, and a bound that holds in each holds in all of them. Labels: blind VALID .86 to .89, set 1225-m-uj; filled and static-alone on the author's.
    [Theory]
    [InlineData("uncalled", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32) -> ref{o}/i32 => z", "return o", "")]
    [InlineData("both-places", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32, t: uniq/(Option<ref{c}/i32>)) -> ref{o}/i32 => z", "return o", "")]
    [InlineData("exclusive", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (s: uniq/ref{c}/i32) -> ref{o}/i32 => s@follow", "return o", "")]
    [InlineData("empty", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: uniq/(Option<ref{c}/i32>)) -> i32 => 1", "var y: Option<ref/i32> = .None|let n = m(y@uniq)|return o", "")]
    [InlineData("filled", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: uniq/(Option<ref{c}/i32>)) -> i32 => 1", "var y: Option<ref/i32> = .Some(o)|let n = m(y@uniq)|return o", "UnprovenOriginRelation_Kd: let n = m(y@uniq)")]
    [InlineData("static-alone", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32) -> ref{o}/i32 => z", "return m(o)", "UnprovenOriginRelation_Kd: return m(o)")]
    public void AnInputWithoutACandidateIsAFixedOriginOfItsOwn(string form, string lines, string use, string records)
    {
        CompilationTestHelper.AssertRecordsAtLines(form, CarriedProgram(string.Empty, lines, use), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-pair", CarriedProgram(string.Empty, lines, use, "<s/T>", ", w: ref/(s/T)"), records);
    }

    // What the Closure stores through an exclusive input is asked of what the input is published as: y takes that Origin, which every Origin is outlived by, so a b stored there would come out at o.
    // Where a nested body supplies it at an exclusive input alone, the position is the located limit (HeldValue). Labels: the author's.
    [Theory]
    [InlineData("beside-an-input", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7, b] (z: Option<ref{c}/i32>, t: uniq/(Option<ref{c}/i32>)) => t@follow = .Some(b)", "m(.None, y@uniq)", "UnprovenOriginRelation_Kd: return func [e4, e7, b] (z: Option<ref{c}/i32>, t: uniq/(Option<ref{c}/i32>)) => t@follow = .Some(b)")]
    [InlineData("alone", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7, b] (t: uniq/(Option<ref{c}/i32>)) => t@follow = .Some(b)", "m(y@uniq)", "Unsupported_Kd: var cc: Option<C{origin c}> = .None | UnprovenOriginRelation_Kd: return func [e4, e7, b] (t: uniq/(Option<ref{c}/i32>)) => t@follow = .Some(b)")]
    [InlineData("handed-on", "var rr: Option<D{origin r}> = .Some(D.init(o))|let e7: Option<ref{r}/ref{h}/i32> = .None|let g1 = func [e4, b] (t: uniq/(Option<ref{c}/i32>)) => t@follow = .Some(b)|return func [e4, e7, g1] (z: Option<ref{c}/i32>, t: uniq/(Option<ref{c}/i32>)) => g1(t)", "m(.None, y@uniq)", "UnprovenOriginRelation_Kd: let g1 = func [e4, b] (t: uniq/(Option<ref{c}/i32>)) => t@follow = .Some(b) | UnprovenOriginRelation_Kd: return func [e4, e7, g1] (z: Option<ref{c}/i32>, t: uniq/(Option<ref{c}/i32>)) => g1(t)")]
    public void WhatIsStoredAtSuchAnInputIsAskedOfItsOrigin(string form, string lines, string call, string records)
    {
        var use = $"var y: Option<ref/i32> = .None|{call}|match y|    .Some(let x) => return x|    .None => return o";
        CompilationTestHelper.AssertRecordsAtLines($"{form}-i", CarriedProgram(string.Empty, lines, use), records);
        CompilationTestHelper.AssertRecordsAtLines($"{form}-v", CarriedProgram("    origin b outlives o\n", lines, use), string.Empty);
    }

    // q, a region of f's body, has no answer yet where the nested body's result is published: it is a fixed Origin equal to its candidate there (15.6.5), which each Origin that is
    // recorded as outliving it outlives, whatever f's body adds later. So c, with the bounds X and q, is X where X outlives o (ordered, in-turn, one-end); where no bound says so, or it
    // reads its lower bounds (lower, where it is h) or is bounded behind the nested body alone (bound-afterwards, where it is p; valid where ordered, 15.6.5, blind .88), it is the located limit, never an Origin of its own. A later line that shortens q is asked of what comes out (shortened-later, in-a-loop).
    // Labels: blind, set 1226-m-uz, for ordered, one-end, one-region and lower; the author's for the others.
    [Theory]
    [InlineData("ordered", "var q = o", OpenEnds + "b}/ref{c}/i32> = .None|" + OpenCarried + "o}/i32 => z", "", "return g(b)", "Unsupported_Kd: var cc: Option<C{origin c}> = .None", "")]
    [InlineData("in-turn", "var q2 = o|var q = q2", OpenEnds + "b}/ref{c}/i32> = .None|" + OpenCarried + "o}/i32 => z", "", "return g(b)", "Unsupported_Kd: var cc: Option<C{origin c}> = .None", "")]
    [InlineData("one-end", "var q = o", OpenEnds + "o}/ref{c}/i32> = .None|" + OpenCarried + "o}/i32 => z", "", "return g(o)", "", "")]
    [InlineData("one-region", "var q = o", "var hh: Option<C{origin h}> = .None|let e0: Option<ref{o}/ref{h}/i32> = .None|let e7: Option<ref{q}/ref{h}/i32> = .None|return func [e7] (z: ref{h}/i32) -> i32 => z@follow", "", "let n = g(o)|return o", "", "")]
    [InlineData("shortened-later", "var q = o", OpenEnds + "o}/ref{c}/i32> = .None|" + OpenCarried + "q}/i32 => z", "q = b", "return g(o)", "UnprovenOriginRelation_Kd: return g(o)", "")]
    [InlineData("in-a-loop", "var q = o|var n = 0|while n < 2|    n = n + 1|    let g2 = func [q, b, o] ()|        return func [q] (z: ref{o}/i32) -> ref{q}/i32 => z|    let y0 = g2()|    q = y0(o)|    q = b", OpenEnds + "o}/ref{c}/i32> = .None|" + OpenCarried + "q}/i32 => z", "", "return g(o)", "UnprovenOriginRelation_Kd: return g(o)", "")]
    [InlineData("lower", "var hh: Option<C{origin h}> = .None|var rr: Option<D{origin r}> = .Some(D.init(o))|let q: Option<ref{r}/ref{h}/i32> = .None", "var cc: Option<C{origin c}> = .None|let e0: Option<ref{b}/ref{c}/i32> = .None|let e4: Option<ref{h}/ref{c}/i32> = .None|return func [e4, q] (z: ref{c}/i32) -> ref{o}/i32 => z", "", "return g(b)", "Unsupported_Kd: var cc: Option<C{origin c}> = .None", "Unsupported_Kd: var cc: Option<C{origin c}> = .None")]
    [InlineData("bound-afterwards", "var dd: Option<D{origin p}> = .None|let q: Option<ref{p}/i32> = .None", OpenEnds + "b}/ref{c}/i32> = .None|var rr: Option<D{origin r}> = .None|let y: Option<ref{r}/i32> = q|let e7: Option<ref{r}/ref{h}/i32> = .None|return func [e4, e7] (z: ref{c}/i32) -> ref{o}/i32 => z", "dd = .Some(D.init(o))", "return g(b)", "Unsupported_Kd: var cc: Option<C{origin c}> = .None", "Unsupported_Kd: var cc: Option<C{origin c}> = .None")]
    public void ARegionOfAnOuterBodyWithoutAnAnswerIsReadByItsBounds(string form, string outer, string inner, string later, string use, string records, string ordered)
    {
        foreach (var (premise, expected) in new[] { (string.Empty, records), ("    origin b outlives o\n", ordered) })
        {
            var program = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32) -> ref{{o}}/i32\n{premise}    let f = func [o, b] ()\n        {outer.Replace("|", "\n        ")}\n        let g1 = func [q, b, o] ()\n" +
                $"            {inner.Replace("|", "\n            ")}\n        {later}\n        return g1@move\n    let m = f@move()\n    let g = m()\n    {use.Replace("|", "\n    ")}\npublic func main() => ()\n";
            CompilationTestHelper.AssertRecordsAtLines($"{form}{premise}", program, expected);
        }
    }

    // q lies within p, a second region of f's body without an answer, so h, which leads to both, is p in the nested body, whatever a later line adds; that line is asked of what comes
    // out. Labels: blind, set 1225-m-vi, for the first; the author's for the others.
    [Theory]
    [InlineData("", "o", "")]
    [InlineData("q = b", "o", "")]
    [InlineData("q = b", "b", "UnprovenOriginRelation_Kd: return g(b)")]
    [InlineData("p = b", "b", "UnprovenOriginRelation_Kd: return func [e7] (z: ref{h}/i32) -> ref{o}/i32 => z")]
    public void AnOpenOuterRegionOutlivesOneThatItBounds(string later, string argument, string records)
    {
        foreach (var (premise, expected) in new[] { (string.Empty, records), ("    origin b outlives o\n", string.Empty) })
        {
            var program = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32) -> ref{{o}}/i32\n{premise}    let f = func [o, b] ()\n        var p = o\n        var q = p\n        let g1 = func [p, q, o] ()\n" +
                "            var hh: Option<C{origin h}> = .None\n            let e0: Option<ref{p}/ref{h}/i32> = .None\n            let e7: Option<ref{q}/ref{h}/i32> = .None\n" +
                $"            return func [e7] (z: ref{{h}}/i32) -> ref{{o}}/i32 => z\n        {later}\n        return g1@move\n    let m = f@move()\n    let g = m()\n    return g({argument})\npublic func main() => ()\n";
            CompilationTestHelper.AssertRecordsAtLines($"{later}, {argument}, {premise}", program, expected);
        }
    }

    // With a source, no candidate and an exclusive input alone, 15.8.2 publishes the source, which no rule here reads yet: the located limit, never an error of the language, in whatever case the source
    // or the bounds stand; without a source c is a fixed Origin of its own. Valid: b outlives o, l and p. Labels: blind, set 1226-m-uz, for source-in-ref; the author's for the others.
    [Theory]
    [InlineData("every-case", "ref", "Option<ref{c}/i32> = .Some(b)", "Option<s{b}/i32> = x@move", "Unsupported_Kd: var cc: Option<C{origin c}> = .None")]
    [InlineData("source-in-ref", "ref", "Option<s{c}/i32> = x@move", "Option<ref{b}/i32> = .None", "Unsupported_Kd: var cc: Option<C{origin c}> = .None")]
    [InlineData("both-in-ref", "s", "Option<s{c}/i32> = x@move", "Option<ref{b}/i32> = .None", "Unsupported_Kd: var cc: Option<C{origin c}> = .None")]
    [InlineData("two-sources", "ref", "Option<s{c}/i32> = x@move", "Option<z{c}/i32> = x2@move", "Unsupported_Kd: var cc: Option<C{origin c}> = .None")]
    [InlineData("no-source", "ref", "Option<s{b}/i32> = x@move", "Option<z{b}/i32> = x2@move", "")]
    public void ASourceBesideLowerBoundsAtAnExclusiveInputIsTheLocatedLimit(string form, string bound, string first, string second, string records)
    {
        var program = $"{SupplyTypes}func k<s/T, z/W>(b: ref/i32, o: ref/i32, l: ref/i32, p: ref/i32, x: Option<s{{b}}/i32>, x2: Option<z{{b}}/i32>, w: ref/(s/T), w2: ref/(z/W)) -> ref{{o}}/i32\n" +
            "    s is owner or ref\n    z is owner or ref\n    origin b outlives l\n    origin b outlives p\n    origin b outlives o\n    let f = func [b, l, p, x@move, x2@move] ()\n        var cc: Option<C{origin c}> = .None\n" +
            $"        let e1: Option<{bound}{{l}}/ref{{c}}/i32> = .None\n        let e2: Option<{bound}{{p}}/ref{{c}}/i32> = .None\n        let r1: {first}\n        let r2: {second}\n" +
            "        return func [r1@move, r2@move] (t: uniq/(Option<ref{c}/i32>)) => ()\n    let m = f@move()\n    var y: Option<ref/i32> = .None\n    m@move(y@uniq)\n    match y\n        .Some(let v) => return v\n        .None => return o\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // c in the meet of each of two exclusive inputs: neither names it whole, so each is the located limit without the clause (99 for 7 on dev). Label: Q-1628's reader.
    [Theory]
    [InlineData("", "Unsupported_Kd: var cc: Option<C{origin c}> = .None | UnprovenOriginRelation_Kd: m(x@uniq, y@uniq, z@uniq)")]
    [InlineData("    origin b outlives o\n", "")]
    public void AnInputInTwoMeetsIsReadWithWhatACarriedRegionLeadsTo(string premise, string records)
    {
        var program = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32, p: ref/i32) -> ref{{o}}/i32\n{premise}    let f = func [o, b, p] ()\n        var hh: Option<C{{origin h}}> = .None\n        var cc: Option<C{{origin c}}> = .None\n" +
            "        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e4: Option<ref{h}/ref{c}/i32> = .None\n        var rr: Option<D{origin r}> = .Some(D.init(o))\n        let e7: Option<ref{r}/ref{h}/i32> = .None\n" +
            "        return func [e4, e7] (s: uniq/ref{c and o}/i32, u: uniq/ref{c and p}/i32, t: uniq/ref{o}/i32) => t@follow = s@follow\n" +
            "    let m = f@move()\n    var x: ref/i32 = b\n    var y: ref/i32 = p\n    var z: ref{o}/i32 = o\n    m(x@uniq, y@uniq, z@uniq)\n    return z\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(premise, program, records);
    }

    // What a nested body supplies at a slot that waits for its value reaches an input's meet with no clause between b and o (nr-slot; blind VALID, set 1225-m-uo). The input is published at the
    // supplied region as an Origin of its own, not as the region's source, so the store is refused: the price of the slot's leak that the owner accepted (O-1239 (A)), with h stated equal to b, by a Type for each direction, as the way out.
    [Theory]
    [InlineData("", "UnprovenOriginRelation_Kd: return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2")]
    [InlineData("        let k0: Option<ref{b}/ref{h}/i32> = .None\n        let k1: Option<ref{h}/ref{b}/i32> = .None\n", "")]
    public void AStoreOfASuppliedValueAtAMeetOfAnExclusiveInputNeedsItsClause(string relation, string records)
    {
        var program = $"{SupplyTypes}func k(b: ref/i32, o: ref/i32, p: ref/i32) -> ref{{o}}/i32\n    let f = func [o, b, p] ()\n        var hh: Option<C{{origin h}}> = .None\n{relation}        let tt: Option<C{{origin t}}> = .None\n        let e1: Option<ref{{h}}/ref{{t}}/i32> = .None\n" +
            "        var cc: Option<C{origin c}> = .None\n        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e4: Option<ref{t}/ref{c}/i32> = .None\n        let w = func [e4] (z: ref{b}/i32) -> ref{t}/i32 => z\n" +
            "        let r = w(b)\n        let r2: ref{h and o}/i32 = r\n        return func [r2] (s: uniq/ref{h and o}/i32) => s@follow = r2\n    let g = f@move()\n    var x: ref/i32 = o\n    g(x@uniq)\n    return o\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines($"nr-slot {relation}", program, records);
    }

    // k returns at o; f's body has the regions h and c of two `.None` locals, c above b and h, and `lines`; m is f's result.
    private static string CarriedProgram(string premise, string lines, string use, string pair = "", string input = "")
        => $"{SupplyTypes}func k{pair}(b: ref/i32, o: ref/i32{input}) -> ref{{o}}/i32\n{premise}    let f = func [o, b] ()\n        var hh: Option<C{{origin h}}> = .None\n        var cc: Option<C{{origin c}}> = .None\n" +
            "        let e0: Option<ref{b}/ref{c}/i32> = .None\n        let e4: Option<ref{h}/ref{c}/i32> = .None\n" +
            $"        {lines.Replace("|", "\n        ")}\n    let m = f@move()\n    {use.Replace("|", "\n    ")}\npublic func main() => ()\n";
}
