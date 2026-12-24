// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Reflection;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public partial class OriginProofScalingTest
{
    // RS-3 (the region table, RegionSolution Rule 4; design §3.2's cross-check; SPEC 15.3.6, 15.6.5, 8.15.2): a row of the table does not depend
    // on which read filled it. For each local region of a valid program and each case k within its pair binders, the request's row (At,
    // Ceiling and its reading: Binding.Table's Request(region, k)) and the floor (Floor(region, k): its entries, reading and meet, behind the
    // oracle's gate) are read at Final in one order, then in a fresh compilation after each region's case-free value (D1) and in the reverse
    // order of (region, k): equal.
    public class RegionTableTest
    {
        // OriginProofScalingTest's programs at small sizes, each valid: a `var` ring under one binder (every slot judged), the lower floor at
        // two bits (x1 a `var`; with a reading-cycle partner; x1 a `let`), the floor whose request is neither exact nor dominated, and the
        // reading-cycle ladder with kept members; and the design's named kinds (RS-3 ruling 14 C4 (a); labels below): a split ring
        // (mid-ring-v), the mixed row's V twin (q14-pos-v) and a call-fixed region beside a case with no value (cf-none-v); and a split ring of
        // three members (split-ring3-v; PLAN G2208): where s is owner, a0, a1 and a2 are one variable and b another, parts of the variable
        // they join where s is ref, so each of the three fills its own floor there, in the order of its own read, whichever is read first.
        public static TheoryData<string> Programs => new()
        {
            "ring", "floor-var", "floor-partner", "floor-let", "every", "ladder", "mid-ring-v", "q14-pos-v", "cf-none-v", "split-ring3-v",
        };

        // SPEC 15.3.6, 15.6.5, 8.15.2 (one expectation per row kind from its label; the owner case is BorrowPattern.None, the ref case s's
        // borrow, All): the value in each case of the region of the local `region` (x.s is h's, y.s b's, x.r x1's), `-` for none; Input0 is
        // f's first parameter (a, or q in q14-pos-v), Input1 its second (b), a meet its operands.
        public static TheoryData<string, string, string, string> Values => new()
        {
            // A split ring (rs-f5/check.md): where s is ref, k0 and k1 make x.s and m one variable, whose candidate is a (m = a); where s is
            // owner only x.s outlives m (k0), and x.s, without a bound there, has no candidate and gives m none (SPEC 15.3.6 as revised for O-1106): a.
            { "mid-ring-v", "m", "Input0", "Input0" },
            // The mixed row (rs-f5/coverage.md): y.s outlives q and q outlives y.s, so y.s is q in each case, covariant where s is owner,
            // invariant where s is ref.
            { "q14-pos-v", "b", "Input0", "Input0" },
            // A case with no value (labels.md): where s is ref, k gives `a outlives x.s`, so x.s is a; where s is owner no fixed or finite
            // Origin reaches x.s (15.3.6: no candidate, never `static`), while g's region is fixed at same's call (R7-M256).
            { "cf-none-v", "h", "-", "Input0" },
            // A lower row with a reading-cycle partner (rs-3/impl-c3/labels.md): x.r reads its lower bounds, a in every case and b where s is
            // ref (k), and wz, whose upper bound x.r is, leads to no end below it; `b outlives a`, so the strongest is a, then b (Input1).
            { "lower-partner-v", "x1", "Input0", "Input1" },
            // A published `let` (15.4.4; labels.md): x1's declaration fixes x.r at its one lower bound a in each case, and k's later bound
            // where s is ref (`a outlives b`) does not reopen it.
            { "let-pub-v", "x1", "Input0", "Input0" },
            // A call's region, the call-fixed column's row (rs-6g/build-prep/labels.md §2; R7-M369, rs-6g ruling (i)): g5's call region has
            // the source p (Input0) in every case and lv where s is ref, lv read in turn as m (Parameter0). Over the owner case's up-set lv is
            // not proven to outlive p where it appears, so the region is no Origin of its sources there and its Value is the region itself
            // (its k-read, p, before G2175's rule reached the column); the ref case alone is their meet, in which lv stands by its name (SPEC 15.3.6:
            // "a bound that is another variable stays that variable, whose own candidate is read in turn").
            { "cnf-v", "call", "call", "(Input0 and lv)" },
        };

        // SPEC 15.6.5, 15.3.6 (the owner's O-730 (A); labels: rs-3/impl-c4/labels.md): the floor of the region of the local `region` in the
        // owner and ref cases, what a nested body is told that it outlives there, as `<Reading> [<entries' Origins, a set, sorted>]`, named
        // as Label names them; `or` separates the texts SPEC allows where equal lower bounds each are the candidate. A floor filled into the
        // solver's scratch list (valueAtoms) lost a lower row's told ends, which StrongestEnd removed with its own range (RS-3 c2c).
        public static TheoryData<string, string, string, string> Floors => new()
        {
            { "lower-partner-v", "x1", "Contravariant [Input0]", "Contravariant [Input1]" },
            { "floor-var", "x1", AnyOf("Input0", "Input7", "Input9"), AnyOf("Input0", "Input1", "Input4", "Input7", "Input9") },
            { "floor-partner", "x1", AnyOf("Input0", "Input7", "Input9"), AnyOf("Input0", "Input1", "Input4", "Input7", "Input9") },
            { "every", "x1", "Contravariant [Input1]", "Covariant [Input2, Input4]" },
        };

        // RS-6b B1 (the table's Binders column, M's rulings 1.1 and rs-6a 6.2; SPEC 8.15.2, 15.3.6), one expectation per row kind from design
        // §2 (bits by number, `.`-joined, s = 0): a row that may read its lower bounds, its request's bits (x1's x.r: k's Condition s; h's
        // x.s: k under s); a row reading its upper bounds, its run's Split and bound Conditions (m: the ring's Split s; b: also t, the
        // Condition of the bound x of k.s, a fellow its floor keeps as itself, rs-6b/c1b/labels.md); a published `let` value, none (x1's x.r,
        // fixed at a); a call's region, read by its sources, their Conditions (cr-src-v's call of g6, its region labelled `call` (Label),
        // which t's `let` row publishes: v's bound u2 under s; artifacts/units/g2191/impl/twins/labels.md); a raw anchor, which no reader keyed by Binders reads by its sources (PLAN G2191;
        // DECISIONS R7-M359 as amended), none (la-v's `(*p)@ref`); a meet, read as its operands, and a Borrow's Origin, read as itself, none
        // (lr-inv-v's `(k.s and y)`; adapt-poke-v's `slot@objuniq/Base`, golden/adaptations' poke; M's rs-6b ruling 7); a row that may read
        // its lower bounds, also every input of its ends' comparisons in any case (M's rs-6b ruling 11.1): a premise under a Condition (pv-v's
        // h: hv's `v outlives w` where s is ref), and a relation of the body that orders a raw Borrow's region among its ends (la-v's h:
        // `(u and y)`, whose u2 outlives u where s is ref, which with `w outlives u2` orders w above it there alone; PLAN G2477, M 12-18 22:05).
        public static TheoryData<string, string, string> Binders => new()
        {
            { "lower-partner-v", "x1", "0" },
            { "cf-none-v", "h", "0" },
            { "mid-ring-v", "m", "0" },
            { "p2a-none-t-v", "b", "0.1" },
            { "cr-src-v", "call", "0" },
            { "la-v", "Anchor0", string.Empty },
            { "la-v", "h", "0" },
            { "pv-v", "h", "0" },
            { "lr-inv-v", "(Input3 and kk)", string.Empty },
            { "adapt-poke-v", "slot@", string.Empty },
            { "let-pub-v", "x1", string.Empty },
            // A published value that names a `var` region of its body, which stands there by its name and is read in turn (SPEC 15.3.6): that region's, x.r's
            // (v.r has the bound z where s is ref). The premise graph of x.r's row interns nx's region, whose pairs are written by its entries' own numbers
            // (AddRegionPairs); by its Binders the two would ask each other (CheckFaulted_Kd).
            { "let-var-v", "nx", "0" },
            // D-1's pair (rs-6g/build-prep/labels.md §1): la-v with a second binder t and the anchor's third source u3 under t. A raw anchor
            // is no row read by its sources (SourcesAreValue; rs-7 ruling 44.3, DECISIONS R7-M376), so its Binders are none, as
            // la-v's; h's name s and t, under which the body orders the anchor (as la-v's h).
            { "la2-v", "Anchor0", string.Empty },
            { "la2-v", "h", "0.1" },
            // C-a (rs-6g ruling 03:0x item 4): a row of the call-fixed column with no published value is read by a floor proof where a source has a
            // Condition. ca-two-v's call region has the source p in every case and lv where s is ref, read in turn as m, and the premise
            // `m outlives p` at its use holds where t is ref alone, so its value over the owner case's up-set needs both binders. ca-pre-v's has one
            // source, the `var` local c's region, which the call's published value names and which is read in turn, as let-var-v's: that region's,
            // under which hv's `v outlives w` holds where s is ref only. ca-pub-v passes v itself: the call
            // publishes its value v, whose entry has no Condition.
            { "ca-two-v", "call", "0.1" },
            { "ca-pre-v", "call", "0" },
            { "ca-pub-v", "call", string.Empty },
            // cnf-v with a third kind: lv is a source where s is ref, so the row's value over the up-set of `owner` is the region itself and over that
            // of `raw`, above which s is no borrow, p: both numbers of s, `0o` the one of its other kinds.
            { "cnf-raw-v", "call", "0.0o" },
        };

        // The programs of Programs and of Values, and RS-6a c3-1c's twins whose ends read a region of the body in turn (Named: lr-inv-v's x.s
        // through its meet end's operand k.s, an upper one in lr-up-v; lr-leak2-i rejected, Read), and the cover sweep's (M's
        // rs-6b ruling 11; artifacts/units/rs-6b/cover/sweep.md): a meet end with a raw anchor that the mask case does not keep (la-v), a premise
        // under a Condition that decides the ends' comparison (pv-v), and an anchor beside a call's region, covered before (ta5-i, rejected);
        // a call's region read by its sources (cr-src-v; PLAN G2191).
        public static TheoryData<string> AllPrograms => new()
        {
            "ring", "floor-var", "floor-partner", "floor-let", "every", "ladder", "mid-ring-v", "q14-pos-v", "cf-none-v", "lower-partner-v", "let-pub-v",
            "p2a-none-t-v", "lr-inv-v", "lr-up-v", "lr-leak2-i", "la-v", "pv-v", "ta5-i", "cr-src-v", "cnf-v", "cnf-raw-v", "la2-v", "ca-two-v", "ca-pre-v", "ca-pub-v",
            "let-var-v",
        };

        [Theory]
        [MemberData(nameof(Binders))]
        public void ARowKindsBindersAreWhatItsValueDependsOn(string program, string region, string binders)
        {
            var c = Read(program);
            var regions = Regions(c.Binding);
            var row = Array.Find(regions, x => Label(x) == region);
            Assert.True(row is not null, string.Join(", ", regions.Select(Label)));
            Assert.Equal(binders, Bits(c.Binding.Table.Binders(row!)));
        }

        // RS-6b B1 (the column's contract, "the binders At(region, ·) depends on"): in every case k within a region's pair binders its value
        // is its value at k's borrows on its Binders, which lie within those binders; for a call's region, read by its sources, so is its
        // sources' meet (SourcesValue; rs-6a ruling 6.2; PLAN G2191: a raw anchor is no such row).
        [Theory]
        [MemberData(nameof(AllPrograms))]
        public void ARegionsValueInEachCaseIsItsValueOnItsBinders(string program)
        {
            var b = Read(program).Binding;
            foreach (var region in Regions(b))
            {
                var (mask, binders, k) = (region.Binder is { } binder ? b.ScopeNumbers(binder) : BorrowPattern.None, b.Table.Binders(region), BorrowPattern.None);
                Assert.True(binders.Less(mask).IsNone, $"{Text(region)}: {Bits(binders)} outside {Bits(mask)}");
                do
                {
                    Assert.Equal(Text(b.Table.At(region, new(k & binders))), Text(b.Table.At(region, new(k))));
                    if (CallRegion(b, region))
                    {
                        Assert.Equal(Text(b.SourcesValue(region, k & binders)), Text(b.SourcesValue(region, k)));
                    }
                }
                while (!(k = k.Next(mask)).IsNone);
            }
        }

        [Theory]
        [MemberData(nameof(Programs))]
        public void ARowsValueDoesNotDependOnTheReadThatFilledIt(string program)
        {
            var source = Source(program);
            var forward = Reads(Compiled(source), false);
            Assert.Contains(forward.Values, static x => x.Contains("|C"));
            Assert.Equal(forward, Reads(Compiled(source), true));
        }

        [Theory]
        [MemberData(nameof(Values))]
        public void ARowKindsValueInEachCaseIsSpecs(string program, string region, string owner, string reference)
        {
            var c = Compiled(Named(program));
            var regions = Regions(c.Binding);
            var row = Array.Find(regions, x => Label(x) == region);
            Assert.True(row is not null, string.Join(", ", regions.Select(Label)));
            Assert.Equal((owner, reference), (Label(c.Binding.Table.At(row!, RegionCases.Every)), Label(c.Binding.Table.At(row!, new(BorrowPattern.All)))));
        }

        // RS-6b c2a (rescope-c2 §1.1; M's ruling 14.1): a request is a set of cases (RegionCases), and a lower row's value is the
        // strongest end at Fixed where every case of the set has one. floor-none-v (MirOriginsTest's AVarRegionsLowerBoundsAreWhatItsRelationsLeadTo)
        // with q.s bounded by hq.s, not known to outlive hm.s: m.s reads its lower bounds where s is owner and its upper bounds, q.s among them, where s is ref, so over the up-set of the
        // case with no borrow it has no value (the ref case has no strongest end), while over the owner class's case set, s fixed as no
        // borrow, it has the owner case's value, as the owner case alone does (SPEC 15.3.6, 8.15.2).
        [Fact]
        public void AClassReadsALowerRowOverItsCaseSet()
        {
            var c = Carried("public func main() => ()\nstruct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
                "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n" +
                "func f<s/T>(t0: ref/i32, hm: C, hd: D, hq: D) -> i32\n    s is owner or ref\n    origin hm.s outlives t0\n    origin hd.s outlives hm.s\n" +
                "    origin hd.s outlives t0\n    origin hq.s outlives t0\n    var mk: C{m} = hm@move\n    var nk: D{n} = hd@move\n" +
                "    var qk: Option<D{q}> = .Some(hq@move)\n    let e1: Option<ref/(ref/i32 during n.s) during m.s> = .None\n    let e2: Option<s/(ref/i32 during m.s) during n.s> = .None\n" +
                "    let e3: Option<ref/(ref/i32 during q.s) during n.s> = .None\n    let d = func [mk@move] (y: ref/i32 during m.s) -> ref/i32 during t0 => y\n    return 0\n");
            c.Bind();
            c.Binding.CheckStartup(OutputKind.Application);
            c.Analyze();
            var row = Array.Find(Regions(c.Binding), static x => Label(x) == "mk");
            Assert.True(row is not null, string.Join(", ", Regions(c.Binding).Select(Label)));
            var owner = Label(c.Binding.Table.At(row!, new(BorrowPattern.None, BorrowPattern.Of(0))));
            Assert.Equal("-", Label(c.Binding.Table.At(row!, RegionCases.Every)));
            Assert.NotEqual("-", owner);
            Assert.Equal(Label(c.Binding.Table.At(row!, new(BorrowPattern.None, BorrowPattern.All))), owner);
        }

        // SPEC 15.3.6, 15.6.5 (RS-6b c2a rv4 R1, PLAN G2175; labels rs-6b/q13-c2a/labels.md addendum 2, rs-6b/rv4/design.md §3): over every case, the
        // value of x.s (h's), which reads its lower bounds, and its ceiling, the Origin that its exact test proves above x.s in each case. x.s outlives t, g6's
        // result over the `var` cc: "it gives neither itself nor its candidate". So m5x2-v's is the other bound w, and m5x11-i's, which has none, is none (I).
        // As "an operand of a meet alone" cc gives itself: meet-v's value is `(ha and cc)` as recorded, and its ceiling that meet with cc read in turn as y;
        // where v is ref meet-case-v's cc is `(ha and y)`, so no one read stands above x.s in each case and the ceiling is none.
        [Theory]
        [InlineData("m5x2-v", "Input1", "Input1")]
        [InlineData("m5x11-i", "-", "-")]
        [InlineData("meet-v", "(Input0 and cc)", "(Input0 and Input1)")]
        [InlineData("meet-case-v", "(Input0 and cc)", "-")]
        public void AnUpSetsCeilingIsTheReadItProvesAboveEachCase(string program, string value, string ceiling)
        {
            var c = Read(program);
            var row = Array.Find(Regions(c.Binding), static x => Label(x) == "h");
            Assert.True(row is not null, string.Join(", ", Regions(c.Binding).Select(Label)));
            var (at, every, _) = c.Binding.Table.Request(row!, RegionCases.Every);
            Assert.Equal((value, ceiling), (Label(at), Label(every)));
        }

        [Theory]
        [MemberData(nameof(Floors))]
        public void ALowerRowsFloorInEachCaseIsWhatANestedBodyIsTold(string program, string region, string owner, string reference)
        {
            var c = Compiled(Source(program));
            var regions = Regions(c.Binding);
            var row = Array.Find(regions, x => Label(x) == region);
            Assert.True(row is not null, string.Join(", ", regions.Select(Label)));
            Assert.Contains(Floor(BorrowPattern.None), owner.Split(" or "));
            Assert.Contains(Floor(BorrowPattern.All), reference.Split(" or "));

            string Floor(BorrowPattern k)
            {
                var floor = c.Binding.Table.Floor(row!, k);
                var origins = floor.Entries.ToArray().Select(static x => Label(x.Origin)).Distinct().Order(StringComparer.Ordinal);
                return $"{floor.Reading} [{string.Join(", ", origins)}]";
            }
        }

        // B1 (design §3.2; SPEC 15.4.3 rule 4, 15.4.4, R7-O2 O2-F): a default completed between two reads. MirBorrowsTest's vb1v, valid: b's
        // region holds c's result, whose header default Final proves and completes as `static`. The reads at Final with the completion undone
        // (completedDefaults 0, as before the proof: rows are written there) differ from a fresh compilation's, and once it is restored (the
        // table's key moves) equal them, so no row filled before the proof is read after it.
        [Fact]
        public void ARowReadBeforeADefaultIsCompletedIsNotReadAfterIt()
        {
            const string source = "struct Box {a}\n    public let v: ref/i32 during a\n    public init(v: ref/i32 during a) => self.v = v\npublic func main() => ()\n" +
                "func f(p: ref/i32 during static) -> i32\n    let n: i32 = 1\n    var r = p\n    let c = func (k: Option<ref/i32 during r>) -> Box => Box.init(r)\n" +
                "    r = p\n    var b = c(.None)\n    b = Box.init(p)\n    return 0\n";
            var c = Compiled(source);
            var completed = typeof(Binding).GetField("completedDefaults", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var proven = (int)completed.GetValue(c.Binding)!;
            Assert.NotEqual(0, proven);
            completed.SetValue(c.Binding, 0);
            var before = Reads(c, false);
            completed.SetValue(c.Binding, proven);
            var fresh = Reads(Compiled(source), false);
            Assert.NotEqual(fresh, before);
            Assert.Equal(fresh, Reads(c, false));
        }

        // B2 (design §3.2, rev 1b's K3; SPEC 15.3.6 (D-1641), 15.6.5): a ring operand read in turn, then its plain request. RS-F3's r4 rows
        // (labels.md): mring-v, two meets naming each other's region; mring2-v, the same ring read by a Closure that carries z (d); mutual-v, a
        // ring through two Closures' carried regions; each valid. The ring's regions, named from the program (the locals whose Types hold
        // them: z.s and w.s, or z.s and r.s), are on one reading cycle in some case (they share one set of the partition's body-time entries,
        // RS-4b R1; no key part of a row names a ring since RS-4b c2), and every (region, case) read forward, in reverse after each D1, and
        // each ring region's requests alone in a fresh compilation are equal. The same three orders equal the parent's (ebe512f68) on RS-1's
        // 10,485 programs (rs-3/impl-c1r/probe-*.tsv).
        [Theory]
        [InlineData("mring-v", "ka kb")]
        [InlineData("mring2-v", "ka kb")]
        [InlineData("mutual-v", "zk rk")]
        public void ARingOperandReadInTurnLeavesItsPlainRequestAsAFreshReadGivesIt(string program, string regions)
        {
            const string head = "struct Sink {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n";
            var body = program switch
            {
                "mring-v" => "func f(x: ref/i32, sa: Sink, sb: Sink, a: ref/i32, b: ref/i32) -> i32\n    origin x outlives sa.s\n    origin x outlives sb.s\n" +
                    "    var ka: Sink{z} = sa@move\n    var kb: Sink{w} = sb@move\n    let m: ref/i32 during (w.s and a) = x\n    let n: ref/i32 during (z.s and b) = x\n" +
                    "    var q: ref/i32 during z.s = x\n    let m2: ref/i32 during (w.s and a) = q\n    var r: ref/i32 during w.s = x\n    let n2: ref/i32 during (z.s and b) = r\n    return 0\n",
                "mring2-v" => "func f(x: ref/i32, y: ref/i32, sa: Sink, sb: Sink, a: ref/i32, b: ref/i32) -> ref/i32 during a\n    origin x outlives sa.s\n    origin sa.s outlives a\n" +
                    "    origin y outlives sb.s\n    origin y outlives a\n    origin y outlives b\n    var ka: Sink{z} = sa@move\n    var kb: Sink{w} = sb@move\n" +
                    "    let d = func [ka@move] (v: ref/i32 during x) -> ref/i32 during z.s => v\n    let wv: ref/i32 during w.s = y\n    let n: ref/i32 during (z.s and b) = wv\n" +
                    "    let m: ref/i32 during (w.s and a) = d(x)\n    return m\n",
                _ => "func f(x: ref/i32, hz: Sink, hr: Sink, t: ref/i32, t2: ref/i32) -> ref/i32 during (hr.s and t)\n    origin x outlives hz.s\n    origin hz.s outlives hr.s\n" +
                    "    origin hr.s outlives t2\n    var zk: Sink{z} = hz@move\n    var rk: Sink{r} = hr@move\n    let e: Option<ref/(ref/i32 during r.s) during (z.s and t2)> = .None\n" +
                    "    let d = func [zk@move] (y: ref/i32 during x) -> ref/i32 during z.s => y\n    let m: ref/i32 during (r.s and t) = d(x)\n" +
                    "    let g = func [rk@move, m] () -> ref/i32 during (hr.s and t) => m\n    return g()\n",
            };
            var source = head + body + "public func main() => ()\n";
            var c = Compiled(source);
            var forward = Reads(c, false);
            var ring = OnOneReadingCycle(c, regions.Split(' '));
            Assert.Equal(forward, Reads(Compiled(source), true));
            foreach (var region in ring)
            {
                Assert.All(Reads(Compiled(source), false, region), x => Assert.Equal(forward[x.Key], x.Value));
            }
        }

        // B2's `let` fix (RS-4b c3b): a `let` close reads rows at its own key, and none of them is read after it (the steps of the key). RS-2's
        // pub-d1-v (valid; SPEC 15.6.5, 15.8.2): u's declaration is fixed by reading the published position of d, a classified Closure whose
        // body holds the `var` regions y.s and w.s; its reads are the same in both orders.
        [Fact]
        public void ALetsFixOverAClassifiedClosureLeavesEachReadAsItIs()
        {
            const string source = "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
                "func f<s/T>(t0: ref/i32, hq: C, z0: ref/i32) -> i32\n    s is owner or ref\n    origin hq.s outlives t0\n    let d = func [hq@move, z0] ()\n" +
                "        var yk: C{y} = hq@move\n        var w: ref/i32 = z0\n        let e2: Option<s/(ref/i32 during y.s) during w> = .None\n" +
                "        let r: Option<ref/i32 during y.s> = .None\n        return r\n    let u: Option<ref/i32 during t0> = d@move()\n    return 0\npublic func main() => ()\n";
            Assert.Equal(Reads(Compiled(source), false), Reads(Compiled(source), true));
        }

        // The local regions of b's program (its localRegions rows, read by reflection).
        internal static BoundOrigin[] Regions(Binding b)
            => ((Dictionary<BoundOrigin, Binding.LocalRegion>)typeof(Binding).GetField("localRegions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(b)!).Keys.ToArray();

        // A region's case-free value (D1): the request for no case (RegionValue, read by reflection), which PositionValue alone asks.
        internal static BoundOrigin? CaseFreeValue(Binding b, BoundOrigin region)
            => (((BoundOrigin? Value, BoundOrigin?, bool))typeof(Binding).GetMethod("RegionValue", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(b, [region, null])!).Value;

        // A program by its name: OriginProofScalingTest's at small sizes (Programs) or a named kind's.
        private static string Source(string program) => program switch
        {
            "ring" => VarRing(4, 1, 3),
            "floor-var" => PerCaseLowerBounds(2, 2, "var"),
            "floor-partner" => PerCaseLowerBounds(2, 2, "partner"),
            "floor-let" => PerCaseLowerBounds(2, 2, "let"),
            "every" => EveryFloor(2),
            "ladder" => OwnedLadder(4, 2),
            "la-v" => AnchorTwin(),
            "cnf-raw-v" => Source("cnf-v").Replace("owner or ref\n", "owner or ref or raw\n"),
            _ => Named(program),
        };

        // An Origin by the local whose Type holds it or the parameter it is, a Borrow's by the local it borrows and `@`, a call's region as
        // `call`, a meet by its operands, `-` for none.
        private static string Label(BoundOrigin? origin) => origin switch
        {
            null => "-",
            { Binder: InvocationKoto } => "call",
            { Kind: OriginKind.Intersection } => $"({string.Join(" and ", origin.Operands.Select(Label))})",
            { Kind: OriginKind.Projection, Binder: VariableKoto { NameKoto: var borrowed } } => $"{borrowed}@",
            { Binder: VariableKoto { NameKoto: var name } } => name.ToString()!,
            { Kind: OriginKind.Input } => $"Input{origin.InputIndex}",
            _ => $"{origin.Kind}{origin.Slot}",
        };

        // A one-entry lower floor whose entry may be any of `origins` (equal lower bounds, each the candidate).
        private static string AnyOf(params string[] origins) => string.Join(" or ", origins.Select(static x => $"Contravariant [{x}]"));

        // The named kinds' programs (artifacts/units: rs-3/coverage-c2c3/p/mid-ring-v and cf-none-v, rs-f5/q14-pos-v, rs-3/impl-c3/labels.md's
        // two, rs-6b/c1b/p/lr-inv-v and lr-up-v, rs-6b/q13-c2a/p/m5x2-v, g2191/impl/twins' cr-src-v, rs-6g/build-prep/p/cnf-v,
        // rs-6g/impl/p595's two), each valid, rs-6b/rv4/p/m5x11-i, and rs-6a/c3/p/lr-leak2-i, rejected (Read), rs-6b/c1b/labels.md's p2a-none-t-v (blind .92, set 1225-m-zl), and
        // rs-6g/build-prep/p/la2-v, valid; let-var-v is g2199/u1/review/f/cpmix-0022-clet-v made small, y and z ordered.
        private static string Named(string program)
        {
            const string d = "struct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\n";
            const string c = "struct C {r}\n    public let keep: (ref/i32 during r) -> i32\n    public init(keep: (ref/i32 during r) -> i32) => self.keep = keep@move\n";
            const string lower = "    let k: Option<s/(ref/i32 during x.r) during b> = .None\n";
            var body = program switch
            {
                "lower-partner-v" => c + "func f<s/T>(a: ref/i32, b: ref/i32, z: ref/i32) -> i32\n    s is owner or ref\n    origin b outlives a\n" +
                    "    var x1: Option<C{x}> = .None\n        origin x.r outlives a\n" + lower +
                    "    var wz: ref/i32 = z\n    let az: Option<ref/(ref/i32 during x.r) during wz> = .None\n    return 0\n",
                "let-pub-v" => c + "func f<s/T>(a: ref/i32, b: ref/i32) -> i32\n    s is owner or ref\n    origin a outlives b\n" +
                    "    let x1: Option<C{x}> = .None\n        origin x.r outlives a\n" + lower + "    return 0\n",
                "let-var-v" => c + "func f<s/T>(y: ref/i32, z: ref/i32) -> i32\n    s is owner or ref\n    origin z outlives y\n    let ml: Option<C{l}> = .None\n" +
                    "    var mv: Option<C{v}> = .None\n    var mq: Option<C{q}> = .None\n    var mx: Option<C{x}> = .None\n" +
                    "    let e1: Option<ref/(ref/i32 during v.r) during y> = .None\n    let e2: Option<ref/(ref/i32 during q.r) during (v.r and x.r)> = .None\n" +
                    "    let e3: Option<ref/(ref/i32 during x.r) during (q.r and l.r)> = .None\n    let e4: Option<s/(ref/i32 during v.r) during z> = .None\n" +
                    "    let nx = mx@move\n    let d = func [nx@move] () -> i32 => 0\n    return 0\n",
                "mid-ring-v" => "func f<s/T>(a: ref/i32, t0: ref/i32, p2: ref/i32) -> i32\n    s is owner or ref\n    origin a outlives t0\n    var m: ref/i32 = a\n" +
                    "    var h: Option<D{x}> = .None\n    let k0: Option<ref/(ref/i32 during x.s) during m> = .None\n    let k1: Option<s/(ref/i32 during m) during x.s> = .None\n" +
                    "    let d = func [h@move] (w: Option<ref/(ref/i32 during p2) during x.s>) -> i32\n        let q: Option<s/(ref/i32 during p2) during t0> = .None\n" +
                    "        return 0\n    return 0\n",
                "split-ring3-v" => "func f<s/T>(p0: ref/i32, p1: ref/i32, p2: ref/i32, q: ref/i32) -> i32\n    s is owner or ref\n    var a0 = p0\n    var a1 = a0\n" +
                    "    a1 = p1\n    var a2 = a1\n    a2 = p2\n    a0 = a2\n    var b = q\n    let k0: Option<ref/(ref/i32 during b) during a0> = .None\n" +
                    "    let k1: Option<s/(ref/i32 during a0) during b> = .None\n    return 0\n",
                "p2a-none-t-v" => "struct C {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n" +
                    "func f<s/T, t/U>(x: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin y outlives x\n" +
                    "    var b: ref/i32 = y\n    var kk: Option<C{k}> = .None\n    let e1: Option<ref/(ref/i32 during k.s) during b> = .None\n" +
                    "    let w: Option<s/(ref/i32 during b) during k.s> = .None\n    let w2: Option<t/(ref/i32 during x) during k.s> = .None\n" +
                    "    let d = func [b@move] () -> ref/i32 during x => b\n    return 0\n",
                "lr-inv-v" => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct E {s}\n    public let v: ref/i32 during s\n    public let call: (ref/i32 during s) -> i32\n    public init(v: ref/i32 during s, call: (ref/i32 during s) -> i32)\n        self.v = v\n        self.call = call@move\nfunc f<s/T>(q0: ref/i32, w: ref/i32, ha: ref/i32, y: ref/i32, u2: ref/i32) -> i32\n    s is owner or ref\n    origin w outlives ha\n    origin u2 outlives w\n    origin y outlives w\n    origin q0 outlives w\n    origin q0 outlives u2\n    var kk: Option<E{k}> = .None\n    var h: Option<C{x}> = .None\n    let a0: Option<ref/(ref/i32 during k.s) during ha> = .None\n    let b1: Option<s/(ref/i32 during u2) during k.s> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (k.s and y)> = .None\n    let d = func [h@move] (z: ref/i32 during q0) -> ref/i32 during x.s => z\n    return 0\n",
                "adapt-poke-v" => "open struct Base\n    public let value: i32 = 9\nstruct Derived: Base\n    public init() => ()\nfunc poke<s/T>(value: s/Derived) -> ()\n" +
                    "    s is obj or objuniq\n    var slot = value@move\n    _ = slot@objuniq/Base\n",
                "lr-up-v" => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct V {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nfunc f<s/T>(w: ref/i32, y: ref/i32, u1: ref/i32, u2: ref/i32) -> i32\n    s is owner or ref\n    origin u1 outlives y\n    origin y outlives w\n    origin w outlives u2\n    var kk: Option<V{k}> = .None\n    var h: Option<C{x}> = .None\n    let b0: Option<ref/(ref/i32 during u1) during k.s> = .None\n    let b1: Option<s/(ref/i32 during u2) during k.s> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (k.s and y)> = .None\n    let d = func [h@move] (z: ref/i32 during x.s) -> ref/i32 during w => z\n    return 0\n",
                "lr-leak2-i" => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(q0: ref/i32, w: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32) -> i32\n    s is owner or ref\n    origin tt outlives ha\n    origin w outlives ha\n    origin tt outlives w\n    origin y outlives w\n    origin q0 outlives w\n    var kk: Option<C{k}> = .None\n    var h: Option<C{x}> = .None\n    let a0: Option<ref/(ref/i32 during k.s) during ha> = .None\n    let a1: Option<s/(ref/i32 during k.s) during tt> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let e1: Option<ref/(ref/i32 during x.s) during (k.s and y)> = .None\n    let d = func [h@move] (z: ref/i32 during q0) -> ref/i32 during x.s => z\n    return 0\n",
                "pv-v" => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc f<s/T>(v: ref/i32, w: ref/i32, zz: ref/i32, hv: Option<s/(ref/i32 during v) during w>, hz: Option<s/(ref/i32 during w) during zz>) -> i32\n    s is owner or ref\n    origin w outlives v\n    var h: Option<C{x}> = .None\n    let k1: Option<ref/(ref/i32 during x.s) during v> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    let d = func [h@move] (z: ref/i32 during x.s) -> ref/i32 during w => z\n    return 0\n",
                "ta5-i" => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nfunc g6(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\nfunc f<s/T, v/U>(q0: ref/i32, w: ref/i32, ha: ref/i32, tt: ref/i32, y: ref/i32, z0: ref/i32, p: ref/i32, m: ref/i32, up: raw/i32, hq: Option<s/(ref/i32 during q0) during tt>, hz: Option<v/(ref/i32 during q0) during z0>) -> i32\n    s is owner or ref\n    v is owner or ref\n    origin tt outlives ha\n    origin w outlives ha\n    origin tt outlives w\n    origin y outlives w\n    origin q0 outlives ha\n    origin z0 outlives tt\n    origin z0 outlives y\n    origin p outlives w\n    origin w outlives m\n    origin tt outlives p\n    origin y outlives p\n    let ty = g6(.Some(y))\n    let e0 = p\n    var h: Option<C{x}> = .None\n    unsafe\n        let u = (*up)@ref\n        let c0: Option<ref/(ref/i32 during tt) during u> = .None\n        let c1: Option<s/(ref/i32 during ha) during u> = .None\n        let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n        let k3: Option<ref/(ref/i32 during x.s) during e0> = .None\n        let e1: Option<ref/(ref/i32 during x.s) during (u and ty)> = .None\n        let b1: Option<v/(ref/i32 during x.s) during u> = .None\n        let b2: Option<v/(ref/i32 during x.s) during z0> = .None\n        let d = func [h@move] (zq: ref/i32 during q0) -> ref/i32 during x.s => zq\n    return 0\n",
                "meet-v" or "meet-case-v" => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
                    (program == "meet-v" ? "func f(ha: ref/i32, y: ref/i32) -> i32\n    var cc = y\n" :
                    "func f<v/U>(ha: ref/i32, y: ref/i32, z: v/U during m) -> i32\n    v is owner or ref\n    var cc = y\n    let u1: Option<v/(ref/i32 during ha) during cc> = .None\n") +
                    "    var h: Option<C{x}> = .None\n    let k3: Option<ref/(ref/i32 during x.s) during (cc and ha)> = .None\n    return 0\n",
                "m5x2-v" => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
                    "func g6(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x@move\n        .Some(let vv) => vv\n        .None => $abort(\"no\")\n" +
                    "func f<v/U>(p: ref/i32, w: ref/i32, ha: ref/i32, y: ref/i32, z: v/U during m) -> i32\n    v is owner or ref\n    origin p outlives w\n" +
                    "    origin w outlives ha\n    origin y outlives p\n    var cc = y\n    let u1: Option<v/(ref/i32 during ha) during cc> = .None\n" +
                    "    let t = g6(.Some(cc))\n    var h: Option<C{x}> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n" +
                    "    let k3: Option<ref/(ref/i32 during x.s) during t> = .None\n    let d = func [h@move] (zz: ref/i32 during x.s) -> ref/i32 during w => zz\n" +
                    "    let e = func [d@move] (vv: ref/i32 during y) -> ref/i32 during w => d(vv)\n    let r = e(y)\n    return 0\n",
                "m5x11-i" => "struct C {s}\n" +
                    "    public let call: (ref/i32 during s) -> i32\n" +
                    "    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
                    "func g6(x: Option<ref/i32 during q>) -> ref/i32 during q\n" +
                    "    return match x@move\n" +
                    "        .Some(let vv) => vv\n" +
                    "        .None => $abort(\"no\")\n" +
                    "func f<v/U>(p: ref/i32, w: ref/i32, ha: ref/i32, y: ref/i32, z: v/U during m) -> i32\n" +
                    "    v is owner or ref\n" +
                    "    origin p outlives w\n" +
                    "    origin w outlives ha\n" +
                    "    origin y outlives p\n" +
                    "    var cc = y\n" +
                    "    let u1: Option<v/(ref/i32 during ha) during cc> = .None\n" +
                    "    let t = g6(.Some(cc))\n" +
                    "    cc = p\n" +
                    "    var h: Option<C{x}> = .None\n" +
                    "    let k3: Option<ref/(ref/i32 during x.s) during t> = .None\n" +
                    "    let d = func [h@move] (zz: ref/i32 during x.s) -> ref/i32 during w => zz\n" +
                    "    let e = func [d@move] (vv: ref/i32 during y) -> ref/i32 during w => d(vv)\n" +
                    "    let r = e(y)\n" +
                    "    return 0\n",
                "cnf-v" => "func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
                    "func k<s/T>(p: ref/i32, z: s/i32 during m, x0: s/T during static, t0: ref/i32) -> i32\n    s is owner or ref\n    origin p outlives t0\n" +
                    "    origin m outlives t0\n    let f = func [p, z@move] (x2: s/T during static)\n        var lv: s/i32 = z@move\n" +
                    "        let t = g5<s/i32>(.Some(p), lv@move)\n        return t\n    let g = f@move(x0@move)\n    let h: ref/i32 during t0 = g\n    return 0\n",
                "ca-two-v" => "func g5<s2/U>(x: Option<ref/i32 during q>, y: s2/U during q) -> ref/i32 during q\n    s2 is owner or ref\n    return $abort(\"no\")\n" +
                    "func k<s/T, t/V>(p: ref/i32, z: s/i32 during m, hm: Option<t/(ref/i32 during m) during p>) -> i32\n    s is owner or ref\n    t is owner or ref\n" +
                    "    var lv: s/i32 = z@move\n    let r = g5<s/i32>(.Some(p), lv@move)\n    return 0\n",
                "ca-pre-v" or "ca-pub-v" => "func g6(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return $abort(\"no\")\n" +
                    "func f<s/T>(v: ref/i32, w: ref/i32, hv: Option<s/(ref/i32 during v) during w>) -> i32\n    s is owner or ref\n" +
                    (program == "ca-pub-v" ? "    let t = g6(.Some(v))\n" : "    var c = v\n    let t = g6(.Some(c))\n") + "    return 0\n",
                "la2-v" => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
                    "func f<s/T, t/U>(w: ref/i32, y: ref/i32, u1: ref/i32, u2: ref/i32, u3: ref/i32, p: raw/i32) -> i32\n    s is owner or ref\n    t is owner or ref\n" +
                    "    origin u1 outlives y\n    origin y outlives w\n    origin w outlives u2\n    origin w outlives u3\n    var h: Option<C{x}> = .None\n" +
                    "    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n    unsafe\n        let u = (*p)@ref\n" +
                    "        let b0: Option<ref/(ref/i32 during u1) during u> = .None\n        let b1: Option<s/(ref/i32 during u2) during u> = .None\n" +
                    "        let b2: Option<t/(ref/i32 during u3) during u> = .None\n        let e1: Option<ref/(ref/i32 during x.s) during (u and y)> = .None\n" +
                    "        let d = func [h@move] (z: ref/i32 during x.s) -> ref/i32 during w => z\n    return 0\n",
                "cr-src-v" => "func g6(x: Option<ref/i32 during q>) -> ref/i32 during q\n    return match x@move\n        .Some(let vv) => vv\n" +
                    "        .None => $abort(\"no\")\nfunc f<s/T>(w: ref/i32, u2: ref/i32) -> i32\n    s is owner or ref\n    var v = w\n" +
                    "    let b1: Option<s/(ref/i32 during u2) during v> = .None\n    let t = g6(.Some(v))\n    return 0\n",
                "q14-pos-v" => "func f<s/T>(q: ref/i32, t0: ref/i32) -> i32\n    s is owner or ref\n    origin q outlives t0\n" +
                    "    var b: (Option<D{y}>, Option<(s/i32 during y.s) -> i32>) = (.None, .None)\n        origin y.s outlives q\n        origin q outlives y.s\n" +
                    "    let d = func [b@move] (z: ref/i32 during y.s) -> ref/i32 during t0 => z\n    return 0\n",
                _ => "func same(x: Option<Option<D during q>>) -> Option<D during q> => .None\nfunc f<s/T>(a: ref/i32, t0: ref/i32) -> i32\n    s is owner or ref\n" +
                    "    origin a outlives t0\n    var h: Option<D{x}> = .None\n    let k: Option<s/(ref/i32 during a) during x.s> = .None\n" +
                    "    var g: Option<D during t0> = same(.Some(h@move))\n    return 0\n",
            };
            return d + body + "public func main() => ()\n";
        }

        // RS-6b c1b's anchor twin (artifacts/units/rs-6b/c1b/p/la-v, labels.md; V): x.s told the meet of y and a raw anchor u, which has the
        // source u2 under s.
        private static string AnchorTwin()
            => "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\n" +
                "func f<s/T>(w: ref/i32, y: ref/i32, u1: ref/i32, u2: ref/i32, p: raw/i32) -> i32\n    s is owner or ref\n    origin u1 outlives y\n" +
                "    origin y outlives w\n    origin w outlives u2\n    var h: Option<C{x}> = .None\n    let k2: Option<ref/(ref/i32 during x.s) during w> = .None\n" +
                "    unsafe\n        let u = (*p)@ref\n        let b0: Option<ref/(ref/i32 during u1) during u> = .None\n" +
                "        let b1: Option<s/(ref/i32 during u2) during u> = .None\n        let e1: Option<ref/(ref/i32 during x.s) during (u and y)> = .None\n" +
                "        let d = func [h@move] (z: ref/i32 during x.s) -> ref/i32 during w => z\n    return 0\npublic func main() => ()\n";

        // One Bind, CheckStartup and Analyze of a valid program.
        private static Compilation Compiled(string source)
        {
            var c = Carried(source);
            _ = CarriedMetrics(c);
            return c;
        }

        // A program by its name compiled: a valid one (Compiled), or one still rejected at this commit, whose records, each UOR, are kept
        // (M's rs-6b ruling 6): an I twin (`-i`).
        private static Compilation Read(string program)
        {
            if (!program.EndsWith("-i", StringComparison.Ordinal))
            {
                return Compiled(Source(program));
            }

            var c = Carried(Source(program));
            c.Bind();
            c.Binding.CheckStartup(OutputKind.Application);
            c.Analyze();
            var records = c.Binding.Issues.Select(static x => x.Code.ToString()).Concat(c.Problems.Select(static x => x.Code.ToString())).ToList();
            Assert.NotEmpty(records);
            Assert.All(records, static x => Assert.Equal("UnprovenOriginRelation_Kd", x));
            return c;
        }

        // The places in the rows of the regions `labels` name (Label), asserted to share one set of the partition's body-time entries
        // (cycleWalk by member region, kept with the table; PLAN G2469) at some borrow pattern: on one reading cycle in that case (RS-4b R1).
        private static int[] OnOneReadingCycle(Compilation c, string[] labels)
        {
            var (b, flags) = (c.Binding, BindingFlags.Instance | BindingFlags.NonPublic);
            var walk = (Dictionary<(BoundOrigin, BorrowPattern), int>)typeof(Binding).GetField("cycleWalk", flags)!.GetValue(b)!;
            var variables = (Dictionary<BoundOrigin, int>)typeof(Binding).GetField("regionVariables", flags)!.GetValue(b)!;
            var regions = Regions(b);
            var places = labels.Select(name => Array.FindIndex(regions, x => Label(x) == name)).ToArray();
            var text = string.Join(", ", regions.Select(Label));
            Assert.True(places.All(x => x >= 0 && variables.ContainsKey(regions[x])), text);
            var members = places.Select(x => regions[x]).ToArray();
            Assert.True(walk.Keys.Any(k => members.All(x => walk.TryGetValue((x, k.Item2), out var set) && set == walk[(members[0], k.Item2)])), text);
            return places;
        }

        // A call's region, fixed at its call or open (Binding.SourcesAreValue): the row kind read by its sources (PLAN G2191).
        private static bool CallRegion(Binding b, BoundOrigin region)
            => (bool)typeof(Binding).GetMethod("SourcesAreValue", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(b, [region])!;

        // The reads of every (region, case) of c's own regions at Final, keyed by the region's place in the rows and the case; `reverse`: each
        // region's D1 first, then the reverse order; `only`: that region's alone.
        private static Dictionary<(int Region, BorrowPattern Case), string> Reads(Compilation c, bool reverse, int? only = null)
        {
            var b = c.Binding;
            var regions = Regions(b);
            var cases = new List<(int Region, BorrowPattern Case)>();
            for (var i = 0; i < regions.Length; i++)
            {
                if (only is { } one && one != i)
                {
                    continue;
                }

                var mask = regions[i].Binder is { } binder ? b.ScopeNumbers(binder) : BorrowPattern.None;
                var k = BorrowPattern.None;
                do
                {
                    cases.Add((i, k));
                }
                while (!(k = k.Next(mask)).IsNone);
            }

            if (reverse)
            {
                Array.ForEach(regions, x => CaseFreeValue(b, x));
                cases.Reverse();
            }

            var reads = new Dictionary<(int Region, BorrowPattern Case), string>();
            foreach (var (i, k) in cases)
            {
                var region = regions[i];
                var (value, every, lowers) = b.Table.Request(region, new(k));
                var read = b.Table.Floor(region, k);
                reads[(i, k)] = $"{Text(region)}|{Text(value)}|{Text(every)}|{lowers}|C{read.Reading} {Text(read.Meet)} [{Entries(read.Entries.ToArray())}]";
            }

            return reads;
        }

        // An Origin's text, the same in every compilation of one source: its kind, name, slot, its binder's kind and place, and a meet's operands.
        private static string Text(BoundOrigin? origin)
            => origin is null ? "-" : origin.Kind == OriginKind.Intersection ? $"({string.Join(" and ", origin.Operands.Select(Text))})"
                : $"{origin.Kind}:{origin.Name}:{origin.Slot}:{origin.InputIndex}:{origin.Open}:{origin.IsLocalInput}:{origin.Binder?.GetType().Name}@{origin.Binder?.Span}";

        private static string Entries(IEnumerable<Binding.RegionEntry> entries) => string.Join(", ", entries.Select(static x => $"{Text(x.Origin)} {Bits(x.Cases.Fixed)}"));

        private static string Bits(BorrowPattern condition) => string.Join('.', Enumerable.Range(0, 64).Where(j => BorrowPattern.Of(j).PresentIn(condition)).Select(static j => $"{j}")
            .Concat(Enumerable.Range(0, 64).Where(j => BorrowPattern.OtherOf(j).PresentIn(condition)).Select(static j => $"{j}o")));
    }
}
