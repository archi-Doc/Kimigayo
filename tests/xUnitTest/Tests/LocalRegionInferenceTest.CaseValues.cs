// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

public partial class LocalRegionInferenceTest
{
    private const string LentOnce = "struct E {origin s}\n    public let call: Option<(ref{s}/i32) -> i32>\n    public init(call: Option<(ref{s}/i32) -> i32>) => self.call = call@move\n" +
        "func tell(e: E{origin m}, x: ref{m}/i32) -> i32 => 1\nfunc pick(a: E{origin m}) -> E{m} => a@move\nfunc out(a: E{origin m}) -> Option<ref{m}/i32> => .None\n" +
        "func pass(v: Option<ref{origin g0}/i32>) -> Option<ref{g0}/i32>\n    return v\n";

    private const string NamedByAType = "func h(v: ref{origin c}/i64) -> ref{c}/i64 => v\nfunc pick<s/V>(u: s{origin a}/V, w: ref{a}/i64) -> ref{a}/i64\n    s is owner or ref\n    return w\n" +
        "func call(g: (ref{c}/i64) -> ref{c}/i64, v: ref{origin c}/i64) -> ref{c}/i64 => g(v)\nfunc turned(v: ref{origin c}/i64, g: (ref{c}/i64) -> ref{c}/i64) -> ref{c}/i64 => g(v)\n" +
        "func both(g: (ref{c}/i64) -> ref{c}/i64, k: (ref{c}/i64) -> ref{c}/i64, v: ref{origin c}/i64) -> ref{c}/i64 => k(g(v))\n" +
        "func generic<T>(g: (T) -> T, v: T) -> T => g(v@move)\n";

    // `«...»` marks each Type at the pair layer, which ALetSlotIsFixedInEachCaseFromThatCaseAlone writes at `owner`, at `ref` and as it stands.
    private const string InCases = "func k<s/T>(f0: ref{origin f}/i32, g0: ref{origin g}/i32, h0: ref{origin h}/i32, n: ref/i32, q0: ref{origin q}/i32, m0: «s{h}/i32») -> i32\n    s is owner or ref\n";

    private const string SlotInCases = "    let cf: Option<C{f}> = .None\n    let ch: Option<(«s{h}/i32») -> i32> = .None\n    let x1: (Option<C{origin x}>, Option<(«s{x}/i32») -> i32>) = (cf@move, ch@move)\n";

    private const string Bare = "    let v0: Option<D{origin x0}> = .None\n    let j1: Option<(«s{h}/i32») -> i32> = .None\n    let y1: (Option<D{origin y}>, Option<(«s{y}/i32») -> i32>) = (v0, j1@move)\n    let cc: Option<ref{x0}/i32> = .None\n";

    private const string OverAVar = "    var b: Option<D{origin r}> = .None\n    let b0: Option<ref{r}/ref{g}/i32> = .None\n    let cr: Option<C{r}> = .None\n    let cw: Option<«s{f}/i32»> = .None\n    let y1: (Option<C{origin k}>, Option<«s{k}/i32»>) = (cr@move, cw@move)\n    let kq: Option<D{k and q}> = .None\n    let v: Option<D{origin w}> = kq\n    let d = func [v] (z: ref{f}/i32) -> ref{w}/i32 => z\n    return 0\n";

    private const string ReadAtQ = "    let e1: Option<ref{q}/ref{y}/i32> = .None\n    return 0\n";

    // SPEC 15.3.6 ("Contravariant: a lower bound proven to outlive every other lower bound"), 15.6.4 (PLAN G1421): a call's region at a contravariant input alone is the strongest of its
    // lower bounds, where one of them is a `let` region without a candidate too, so its result, a `let` slot after it and a Closure that captures the slot read it as that one. In lat and
    // pass m is p, so p must outlive w; in cap the Closure takes a value `{p}` alone. Before, the region had no candidate: the -i of lat and pass were accepted, cap-v was refused.
    [Theory]
    [InlineData("lat-v", "    p outlives w\n", "    let e0 = E.init(.None)\n    let r = pick(if c => a@move else => e0@move)\n    let k0: Option<ref{r.s}/i32> = .None\n    let m0: Option<ref{w}/i32> = k0\n    return 0\n", "")]
    [InlineData("lat-i", "", "    let e0 = E.init(.None)\n    let r = pick(if c => a@move else => e0@move)\n    let k0: Option<ref{r.s}/i32> = .None\n    let m0: Option<ref{w}/i32> = k0\n    return 0\n", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = k0")]
    [InlineData("pass-v", "    p outlives q\n    p outlives w\n", "    let r = pass(out(if c => a@move else => b@move))\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "")]
    [InlineData("pass-i", "    p outlives q\n", "    let r = pass(out(if c => a@move else => b@move))\n    let m0: Option<ref{w}/i32> = r\n    return 0\n", "UnprovenOriginRelation_Kd: let m0: Option<ref{w}/i32> = r")]
    [InlineData("cap-v", "", "    let e0 = E.init(.None)\n    let r = pick(if c => a@move else => e0@move)\n    let h = func [r@move] (z: ref{p}/i32) -> i32 => tell(r@move, z)\n    return h@move(v)\n", "")]
    [InlineData("cap-i", "", "    let e0 = E.init(.None)\n    let r = pick(if c => a@move else => e0@move)\n    let h = func [r@move] (z: ref{w}/i32) -> i32 => tell(r@move, z)\n    return h@move(w)\n", "UnprovenOriginRelation_Kd: let h = func [r@move] (z: ref{w}/i32) -> i32 => tell(r@move, z)")]
    public void ACallsRegionOfLowerBoundsAloneIsTheStrongest(string form, string premises, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, LentOnce + "func f(a: E{origin p}, b: E{origin q}, v: ref{p}/i32, w: ref/i32, c: bool) -> i32\n" + premises + body + "public func main() => ()\n", records);

    // SPEC 15.3.6 ("outside a contract comparison made there, a bound that is that region is instead its candidate"): x, y and p are one Origin to a call but in a comparison, so the call's
    // region is the slot that a Function Type names, whichever argument stands first (one-*, order-*), and p where two Types name two slots (two-*). A
    // comparison reads such a slot as its candidate p too (15.6.1), at either end (up-v, down-v; the located limit of the owner's O-400 (b) until Q-1589), so the call's region is p; a `var`
    // that takes a second value keeps its own region (down-var-i, two-var-i), and no result outlives p (two-turned-q-i). at-*: x is q where s is owner and `o and q` where it is ref. An argument
    // y with such a value stands above the class as the slot, x that a Type `(x) -> x` names on both sides (arg-*; slot-v: through a Type slot).
    // Labels: blind for arg-* (`artifacts/units/r7-start/labels-b1225ek.tsv`: x-xyr-v .92, x-xyt-v .92, x-xyr-i .94) and for down-*, two-* and two-turned-* (set 1225hg, .89 to .93), the others the author's.
    [Theory]
    [InlineData("one-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    return call(f@move, x)\n", "")]
    [InlineData("one-i", "", "p", "    let w = q\n    let x = p\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    return call(f@move, w)\n", "UnprovenOriginRelation_Kd: return call(f@move, w)")]
    [InlineData("order-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref{y}/i64) -> ref{y}/i64 = h\n    return call(f@move, x)\n", "")]
    [InlineData("order-turned-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref{y}/i64) -> ref{y}/i64 = h\n    return turned(x, f@move)\n", "")]
    [InlineData("two-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    let k: (ref{y}/i64) -> ref{y}/i64 = h\n    return both(f@move, k@move, p)\n", "")]
    [InlineData("two-var-i", "", "p", "    let y = p\n    var x = y\n    x = q\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    let k: (ref{y}/i64) -> ref{y}/i64 = h\n    return both(f@move, k@move, p)\n", "UnprovenOriginRelation_Kd: return both(f@move, k@move, p)")]
    [InlineData("two-turned-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    let k: (ref{y}/i64) -> ref{y}/i64 = h\n    return both(k@move, f@move, p)\n", "")]
    [InlineData("two-turned-q-i", "", "q", "    let y = p\n    let x = y\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    let k: (ref{y}/i64) -> ref{y}/i64 = h\n    return both(k@move, f@move, p)\n", "UnprovenOriginRelation_Kd: return both(k@move, f@move, p)")]
    [InlineData("up-v", "", "p", "    let x = p\n    let f: (ref{x}/i64) -> ref{p}/i64 = h\n    return call(f@move, p)\n", "")]
    [InlineData("down-v", "", "p", "    let x = p\n    let f: (ref{p}/i64) -> ref{x}/i64 = h\n    return call(f@move, p)\n", "")]
    [InlineData("down-var-i", "", "p", "    var x = p\n    x = q\n    let f: (ref{p}/i64) -> ref{x}/i64 = h\n    return call(f@move, p)\n", "UnprovenOriginRelation_Kd: return call(f@move, p)")]
    [InlineData("at-v", "    o outlives q\n", "q", "    let x = pick(v@move, q)\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    return call(f@move, x)\n", "")]
    [InlineData("at-i", "", "q", "    let x = pick(v@move, q)\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    return call(f@move, x)\n", "UnprovenOriginRelation_Kd: return call(f@move, x)")]
    [InlineData("arg-v", "", "o and q", "    let y = pick(v@move, q)\n    let x = y\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    return call(f@move, y)\n", "")]
    [InlineData("arg-turned-v", "", "o and q", "    let y = pick(v@move, q)\n    let x = y\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    return turned(y, f@move)\n", "")]
    [InlineData("arg-i", "", "q", "    let y = pick(v@move, q)\n    let x = y\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    return call(f@move, y)\n", "UnprovenOriginRelation_Kd: return call(f@move, y)")]
    [InlineData("slot-v", "", "o and q", "    let y = pick(v@move, q)\n    let x = y\n    let f: (ref{x}/i64) -> ref{x}/i64 = h\n    return generic(f@move, y)\n", "")]
    public void ACallsRegionThatASlotFixesIsTheSlotsName(string form, string premise, string origin, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, NamedByAType + "func outer<s/V>(v: s{origin o}/V, p: ref/i64, q: ref/i64) -> ref{" + origin + "}/i64\n    s is owner or ref\n" + premise + body + "public func main() => ()\n", records);

    // SPEC 15.3.6, 15.6.5, 8.15.2: y is u where s is owner, and its bound `static`, of fs, stands where s is a borrow, so u, to which the bound is handed on,
    // has it in no case (HandBounds), and the body's relations, which v's lower bounds c and (u and r0) read, hand it to the premise graph
    // (GraphCases; before, a Debug build stopped there). v is c exactly where c outlives r0.
    // Labels: `artifacts/units/region-solution/t1b/attack/labels4.tsv`, lowmeetpre (V 0.7, I 0.68), without what d does not read.
    [Theory]
    [InlineData("lowmeetpre-v", "    c outlives r0\n", "")]
    [InlineData("lowmeetpre-i", "", "UnprovenOriginRelation_Kd: let d = func [k0@move] (w: ref{c}/i32) -> ref{v}/i32 => w")]
    public void ABoundHandedToAValueOfOtherCasesIsReadByTheBodysRelations(string form, string premise, string records)
    {
        var program = Callback + "func use(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: ref{origin c}/i32, r0: ref/i32, rp: raw/i32, fc: C, fs: (s{static}/i32) -> i32) -> i32\n    s is owner or ref\n    fc.s outlives c\n    c outlives fc.s\n" + premise +
            "    unsafe\n        let u = (*rp)@uniq\n        let cb: C{u} = C.init(use)\n        let w0: (C{origin y}, (s{y}/i32) -> i32) = (cb@move, fs@move)\n" +
            "        var k0: Option<C{origin v}> = .Some(fc@move)\n        let e: Option<ref{u and r0}/ref{v}/i32> = .None\n" +
            "        let d = func [k0@move] (w: ref{c}/i32) -> ref{v}/i32 => w\n    return 0\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.3.6 ("Each case keeps its own bounds and the premises of its proofs"), 8.15.2 (PLAN G3172): what a `let` slot's declaration fixes is formed in each Semantics case from that case
    // alone, so a program at a pair layer is accepted exactly where it is at `owner` and at `ref`. x is f where s is owner; where s is ref f and h are its lower bounds, in no order, and it
    // is a region without a candidate. lgc, lgd: y then is g there, so g must outlive q (before, the owner case's f answered for both). chain: the same in a later slot whose bound is x, with
    // no premise: y has no candidate in either case. bare: y is read as x0 where s is owner; where s is ref it is h. rec: where s is owner k, over the `var` region r
    // alone, has no candidate and gives w none, so g must outlive q; where s is ref it is f. Labels: blind for lgc-i, lgd-i (.84, .85), the others the author's, by the spelled forms.
    [Theory]
    [InlineData("lgc-v", "    f outlives g\n    f outlives q\n    g outlives q\n", "    let dx: Option<D{x}> = .None\n    let cg: Option<C{g}> = .None\n    let y1: (Option<C{origin y}>, Option<D{y}>) = (cg@move, dx)\n" + ReadAtQ, "", "")]
    [InlineData("lgc-i", "    f outlives g\n    f outlives q\n", "    let dx: Option<D{x}> = .None\n    let cg: Option<C{g}> = .None\n    let y1: (Option<C{origin y}>, Option<D{y}>) = (cg@move, dx)\n" + ReadAtQ, "", "let e1")]
    [InlineData("lgd-v", "    f outlives g\n    f outlives q\n    g outlives q\n", "    let dx: Option<D{x}> = .None\n    let cg: Option<C{g}> = .None\n    let y1: (Option<D{origin y}>, Option<C{y}>) = (dx, cg@move)\n" + ReadAtQ, "", "")]
    [InlineData("lgd-i", "    f outlives g\n    f outlives q\n", "    let dx: Option<D{x}> = .None\n    let cg: Option<C{g}> = .None\n    let y1: (Option<D{origin y}>, Option<C{y}>) = (dx, cg@move)\n" + ReadAtQ, "", "let e1")]
    [InlineData("chain-v", "", "    let cy: Option<C{x}> = .None\n    let cg: Option<C{g}> = .None\n    let y1: (Option<C{origin y}>, Option<C{y}>) = (cy@move, cg@move)\n" + ReadAtQ, "", "")]
    [InlineData("chain-i", "", "    let cy: Option<C{x}> = .None\n    let y1: Option<C{origin y}> = cy@move\n" + ReadAtQ, "let e1", "")]
    [InlineData("bare-v", "", Bare + "    let d = func [cc] (w: ref{y}/i32) -> ref{y}/i32 => w\n    return 0\n", "", "")]
    [InlineData("bare-i", "", Bare + "    let d = func [cc] (w: ref{y}/i32) -> ref{x0}/i32 => w\n    return 0\n", "", "let d")]
    [InlineData("rec-v", "    f outlives g\n    g outlives q\n", OverAVar, "", "")]
    [InlineData("rec-i", "    f outlives g\n", OverAVar, "let v: Option<D{origin w}>|let d", "")]
    public void ALetSlotIsFixedInEachCaseFromThatCaseAlone(string form, string premises, string body, string owner, string reference)
    {
        var program = CopyD + ContraSlot + InCases + premises + SlotInCases + body + "public func main() => ()\n";
        var bound = program.Replace("k<s/T>", "k").Replace("    s is owner or ref\n", string.Empty);
        AssertAt($"{form} owner", Regex.Replace(bound, "«[^»]*»", "i32"), owner);
        AssertAt($"{form} ref", bound.Replace("«s", "ref").Replace("»", string.Empty), reference);
        AssertAt($"{form} pair", program.Replace("«", string.Empty).Replace("»", string.Empty), owner.Length != 0 ? owner : reference);

        static void AssertAt(string form, string program, string at)
            => CompilationTestHelper.AssertRecordsAtLines(form, program, string.Join(" | ", at.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(a => "UnprovenOriginRelation_Kd: " + program.Split('\n').Single(x => x.Contains(a)).Trim())));
    }
}
