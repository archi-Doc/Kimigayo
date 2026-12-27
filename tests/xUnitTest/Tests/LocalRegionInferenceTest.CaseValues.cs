// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

public partial class LocalRegionInferenceTest
{
    private const string LentOnce = "struct E {s}\n    public let call: Option<(ref/i32 during s) -> i32>\n    public init(call: Option<(ref/i32 during s) -> i32>) => self.call = call@move\n" +
        "func tell(e: E during m, x: ref/i32 during m) -> i32 => 1\nfunc pick(a: E during m) -> E during m => a@move\nfunc out(a: E during m) -> Option<ref/i32 during m> => .None\n" +
        "func pass(v: Option<ref/i32 during g0>) -> Option<ref/i32 during g0>\n    return v\n";

    private const string NamedByAType = "func h(v: ref/i64 during c) -> ref/i64 during c => v\nfunc pick<s/V>(u: s/V during a, w: ref/i64 during a) -> ref/i64 during a\n    s is owner or ref\n    return w\n" +
        "func call(g: (ref/i64 during c) -> ref/i64 during c, v: ref/i64 during c) -> ref/i64 during c => g(v)\nfunc turned(v: ref/i64 during c, g: (ref/i64 during c) -> ref/i64 during c) -> ref/i64 during c => g(v)\n" +
        "func both(g: (ref/i64 during c) -> ref/i64 during c, k: (ref/i64 during c) -> ref/i64 during c, v: ref/i64 during c) -> ref/i64 during c => k(g(v))\n" +
        "func generic<T>(g: (T) -> T, v: T) -> T => g(v@move)\n";

    // `«...»` marks each Type at the pair layer, which ALetSlotIsFixedInEachCaseFromThatCaseAlone writes at `owner`, at `ref` and as it stands.
    private const string InCases = "func k<s/T>(f0: ref/i32 during f, g0: ref/i32 during g, h0: ref/i32 during h, n: ref/i32, q0: ref/i32 during q, m0: «s/i32 during h») -> i32\n    s is owner or ref\n";

    private const string SlotInCases = "    let cf: Option<C during f> = .None\n    let ch: Option<(«s/i32 during h») -> i32> = .None\n    let x1: (Option<C{x}>, Option<(«s/i32 during x.s») -> i32>) = (cf@move, ch@move)\n";

    private const string Bare = "    let v0: Option<D{x0}> = .None\n    let j1: Option<(«s/i32 during h») -> i32> = .None\n    let y1: (Option<D{y}>, Option<(«s/i32 during y.s») -> i32>) = (v0, j1@move)\n    let cc: Option<ref/i32 during x0.s> = .None\n";

    private const string OverAVar = "    var b: Option<D{r}> = .None\n        origin g outlives r.s\n    let cw: Option<«s/i32 during f»> = .None\n    let y1: (Option<C{k}>, Option<«s/i32 during k.s»>) = (.None, cw@move)\n        origin k.s outlives r.s\n    let v: Option<D{w}> = .None\n        origin k.s outlives w.s\n        origin q outlives w.s\n    let d = func [v] (z: ref/i32 during f) -> ref/i32 during w.s => z\n    return 0\n";

    private const string ReadAtQ = "    let e1: Option<ref/(ref/i32 during y.s) during q> = .None\n    return 0\n";

    // SPEC 15.3.6 ("Contravariant: a lower bound proven to outlive every other lower bound"), 15.6.4 (PLAN G1421): a call's region at a contravariant input alone is the strongest of its
    // lower bounds, where one of them is a `let` region without a candidate too, so its result, a `let` slot after it and a Closure that captures the slot read it as that one. In lat and
    // pass m is p.s, so p.s must outlive w; in cap the Closure takes a value during p.s alone. Before, the region had no candidate: the -i of lat and pass were accepted, cap-v was refused.
    [Theory]
    [InlineData("lat-v", "    origin p.s outlives w\n", "    let e0 = E.init(.None)\n    let r = pick(if c => a@move else => e0@move)\n    let k0: Option<ref/i32 during r.s> = .None\n    let m0: Option<ref/i32 during w> = k0\n    return 0\n", "")]
    [InlineData("lat-i", "", "    let e0 = E.init(.None)\n    let r = pick(if c => a@move else => e0@move)\n    let k0: Option<ref/i32 during r.s> = .None\n    let m0: Option<ref/i32 during w> = k0\n    return 0\n", "UnprovenOriginRelation_Kd: let m0: Option<ref/i32 during w> = k0")]
    [InlineData("pass-v", "    origin p.s outlives q.s\n    origin p.s outlives w\n", "    let r = pass(out(if c => a@move else => b@move))\n    let m0: Option<ref/i32 during w> = r\n    return 0\n", "")]
    [InlineData("pass-i", "    origin p.s outlives q.s\n", "    let r = pass(out(if c => a@move else => b@move))\n    let m0: Option<ref/i32 during w> = r\n    return 0\n", "UnprovenOriginRelation_Kd: let m0: Option<ref/i32 during w> = r")]
    [InlineData("cap-v", "", "    let e0 = E.init(.None)\n    let r = pick(if c => a@move else => e0@move)\n    let h = func [r@move] (z: ref/i32 during p.s) -> i32 => tell(r@move, z)\n    return h@move(v)\n", "")]
    [InlineData("cap-i", "", "    let e0 = E.init(.None)\n    let r = pick(if c => a@move else => e0@move)\n    let h = func [r@move] (z: ref/i32 during w) -> i32 => tell(r@move, z)\n    return h@move(w)\n", "UnprovenOriginRelation_Kd: let h = func [r@move] (z: ref/i32 during w) -> i32 => tell(r@move, z)")]
    public void ACallsRegionOfLowerBoundsAloneIsTheStrongest(string form, string premises, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, LentOnce + "func f(a: E{p}, b: E{q}, v: ref/i32 during p.s, w: ref/i32, c: bool) -> i32\n" + premises + body + "public func main() => ()\n", records);

    // SPEC 15.3.6 ("outside a contract comparison made there, a bound that is that region is instead its candidate"): x, y and p are one Origin to a call but in a comparison, so the call's
    // region is the slot that a Function Type names, whichever argument stands first (one-*, order-*), and p where two Types name two slots (two-*). A
    // comparison reads such a slot as its candidate p too (15.6.1), at either end (up-v, down-v; the located limit of the owner's O-400 (b) until Q-1589), so the call's region is p; a `var`
    // that takes a second value keeps its own region (down-var-i, two-var-i), and no result outlives p (two-turned-q-i). at-*: x is q where s is owner and `o and q` where it is ref. An argument
    // y with such a value stands above the class as the slot, x that a Type `(x) -> x` names on both sides (arg-*; slot-v: through a Type slot).
    // Labels: blind for arg-* (`artifacts/units/r7-start/labels-b1225ek.tsv`: x-xyr-v .92, x-xyt-v .92, x-xyr-i .94) and for down-*, two-* and two-turned-* (set 1225hg, .89 to .93), the others the author's.
    [Theory]
    [InlineData("one-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    return call(f@move, x)\n", "")]
    [InlineData("one-i", "", "p", "    let w = q\n    let x = p\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    return call(f@move, w)\n", "UnprovenOriginRelation_Kd: return call(f@move, w)")]
    [InlineData("order-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref/i64 during y) -> ref/i64 during y = h\n    return call(f@move, x)\n", "")]
    [InlineData("order-turned-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref/i64 during y) -> ref/i64 during y = h\n    return turned(x, f@move)\n", "")]
    [InlineData("two-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    let k: (ref/i64 during y) -> ref/i64 during y = h\n    return both(f@move, k@move, p)\n", "")]
    [InlineData("two-var-i", "", "p", "    let y = p\n    var x = y\n    x = q\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    let k: (ref/i64 during y) -> ref/i64 during y = h\n    return both(f@move, k@move, p)\n", "UnprovenOriginRelation_Kd: return both(f@move, k@move, p)")]
    [InlineData("two-turned-v", "", "p", "    let y = p\n    let x = y\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    let k: (ref/i64 during y) -> ref/i64 during y = h\n    return both(k@move, f@move, p)\n", "")]
    [InlineData("two-turned-q-i", "", "q", "    let y = p\n    let x = y\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    let k: (ref/i64 during y) -> ref/i64 during y = h\n    return both(k@move, f@move, p)\n", "UnprovenOriginRelation_Kd: return both(k@move, f@move, p)")]
    [InlineData("up-v", "", "p", "    let x = p\n    let f: (ref/i64 during x) -> ref/i64 during p = h\n    return call(f@move, p)\n", "")]
    [InlineData("down-v", "", "p", "    let x = p\n    let f: (ref/i64 during p) -> ref/i64 during x = h\n    return call(f@move, p)\n", "")]
    [InlineData("down-var-i", "", "p", "    var x = p\n    x = q\n    let f: (ref/i64 during p) -> ref/i64 during x = h\n    return call(f@move, p)\n", "UnprovenOriginRelation_Kd: return call(f@move, p)")]
    [InlineData("at-v", "    origin o outlives q\n", "q", "    let x = pick(v@move, q)\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    return call(f@move, x)\n", "")]
    [InlineData("at-i", "", "q", "    let x = pick(v@move, q)\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    return call(f@move, x)\n", "UnprovenOriginRelation_Kd: return call(f@move, x)")]
    [InlineData("arg-v", "", "(o and q)", "    let y = pick(v@move, q)\n    let x = y\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    return call(f@move, y)\n", "")]
    [InlineData("arg-turned-v", "", "(o and q)", "    let y = pick(v@move, q)\n    let x = y\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    return turned(y, f@move)\n", "")]
    [InlineData("arg-i", "", "q", "    let y = pick(v@move, q)\n    let x = y\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    return call(f@move, y)\n", "UnprovenOriginRelation_Kd: return call(f@move, y)")]
    [InlineData("slot-v", "", "(o and q)", "    let y = pick(v@move, q)\n    let x = y\n    let f: (ref/i64 during x) -> ref/i64 during x = h\n    return generic(f@move, y)\n", "")]
    public void ACallsRegionThatASlotFixesIsTheSlotsName(string form, string premise, string result, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, NamedByAType + "func outer<s/V>(v: s/V during o, p: ref/i64, q: ref/i64) -> ref/i64 during " + result + "\n    s is owner or ref\n" + premise + body + "public func main() => ()\n", records);

    // SPEC 15.3.6, 15.6.5, 8.15.2: y.s is u where s is owner, and its bound `static`, of fs, stands where s is a borrow, so u, to which the bound is handed on,
    // has it in no case (HandBounds), and the body's relations, which v.s's lower bounds c and (u and r0) read, hand it to the premise graph
    // (GraphCases; before, a Debug build stopped there). v.s is c exactly where c outlives r0.
    // Labels: `artifacts/units/region-solution/t1b/attack/labels4.tsv`, lowmeetpre (V 0.7, I 0.68), without what d does not read.
    [Theory]
    [InlineData("lowmeetpre-v", "    origin c outlives r0\n", "")]
    [InlineData("lowmeetpre-i", "", "UnprovenOriginRelation_Kd: let d = func [k0@move] (w: ref/i32 during c) -> ref/i32 during v.s => w")]
    public void ABoundHandedToAValueOfOtherCasesIsReadByTheBodysRelations(string form, string premise, string records)
    {
        var program = Callback + "func use(y: ref/i32) -> i32 => 0\nfunc k<s/T>(x: ref/i32 during c, r0: ref/i32, rp: raw/i32, fc: C, fs: (s/i32 during static) -> i32) -> i32\n    s is owner or ref\n    origin fc.s == c\n" + premise +
            "    unsafe\n        let u = (*rp)@uniq\n        let cb: C{w} = C.init(use)\n            origin w.s == u\n        let w0: (C{y}, (s/i32 during y.s) -> i32) = (cb@move, fs@move)\n" +
            "        var k0: Option<C{v}> = .Some(fc@move)\n        let e: Option<ref/(ref/i32 during v.s) during (u and r0)> = .None\n" +
            "        let d = func [k0@move] (w: ref/i32 during c) -> ref/i32 during v.s => w\n    return 0\npublic func main() => ()\n";
        CompilationTestHelper.AssertRecordsAtLines(form, program, records);
    }

    // SPEC 15.3.6 ("Each case keeps its own bounds and the premises of its proofs"), 8.15.2 (PLAN G3172): what a `let` slot's declaration fixes is formed in each Semantics case from that case
    // alone, so a program at a pair layer is accepted exactly where it is at `owner` and at `ref`. x.s is f where s is owner; where s is ref f and h are its lower bounds, in no order, and it
    // is a region without a candidate. lgc, lgd: y.s then is g there, so g must outlive q (before, the owner case's f answered for both). chain: the same in a later slot whose bound is x.s, with
    // no premise: y.s has no candidate in either case. bare: y.s is read as x0.s where s is owner; where s is ref it is h. rec: where s is owner k.s, over the `var` region r.s
    // alone, has no candidate and gives w.s none, so g must outlive q; where s is ref it is f. Labels: blind for lgc-i, lgd-i (.84, .85), the others the author's, by the spelled forms.
    [Theory]
    [InlineData("lgc-v", "    origin f outlives g\n    origin f outlives q\n    origin g outlives q\n", "    let dx: Option<D during x.s> = .None\n    let cg: Option<C during g> = .None\n    let y1: (Option<C{y}>, Option<D during y.s>) = (cg@move, dx)\n" + ReadAtQ, "", "")]
    [InlineData("lgc-i", "    origin f outlives g\n    origin f outlives q\n", "    let dx: Option<D during x.s> = .None\n    let cg: Option<C during g> = .None\n    let y1: (Option<C{y}>, Option<D during y.s>) = (cg@move, dx)\n" + ReadAtQ, "", "let e1")]
    [InlineData("lgd-v", "    origin f outlives g\n    origin f outlives q\n    origin g outlives q\n", "    let dx: Option<D during x.s> = .None\n    let cg: Option<C during g> = .None\n    let y1: (Option<D{y}>, Option<C during y.s>) = (dx, cg@move)\n" + ReadAtQ, "", "")]
    [InlineData("lgd-i", "    origin f outlives g\n    origin f outlives q\n", "    let dx: Option<D during x.s> = .None\n    let cg: Option<C during g> = .None\n    let y1: (Option<D{y}>, Option<C during y.s>) = (dx, cg@move)\n" + ReadAtQ, "", "let e1")]
    [InlineData("chain-v", "", "    let cy: Option<C during x.s> = .None\n    let cg: Option<C during g> = .None\n    let y1: (Option<C{y}>, Option<C during y.s>) = (cy@move, cg@move)\n" + ReadAtQ, "", "")]
    [InlineData("chain-i", "", "    let cy: Option<C during x.s> = .None\n    let y1: Option<C{y}> = cy@move\n" + ReadAtQ, "let e1", "")]
    [InlineData("bare-v", "", Bare + "    let d = func [cc] (w: ref/i32 during y.s) -> ref/i32 during y.s => w\n    return 0\n", "", "")]
    [InlineData("bare-i", "", Bare + "    let d = func [cc] (w: ref/i32 during y.s) -> ref/i32 during x0.s => w\n    return 0\n", "", "let d")]
    [InlineData("rec-v", "    origin f outlives g\n    origin g outlives q\n", OverAVar, "", "")]
    [InlineData("rec-i", "    origin f outlives g\n", OverAVar, "let v: Option<D{w}>|let d", "")]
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
