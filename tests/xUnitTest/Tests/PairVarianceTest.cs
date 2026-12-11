// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Globalization;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.3.5 (O-576 (a)): a pair layer whose binder admits uniq, obj, objuniq or raw is invariant in its target, as the concrete
// exclusive layer is, so a relation between its targets must hold as an equality, in a generic body and, for an `s/U` other than the
// original `s/T`, in declaration variance; the original counts as covariant in declaration variance, since it carries the argument's
// own layers, and a binder admitting only shared or owning Semantics keeps the covariant target.
public sealed class PairVarianceTest
{
    // The `ref` holder whose `uniq` layer a pair Field's `s/Rh<...>` stores, and P's {a, b} Field over it (owner-q-pair.md's programs).
    private const string RhStruct = "struct Rh<h/V>\n    h is ref\n    public var r: h/V\n    public init(r: h/V) => self.r = r\n";

    private const string HeldFields = "    origin a outlives b\n    public let held: s/Rh<ref/i32 during a> during b\n    public init(held: s/Rh<ref/i32 during a> during b) => self.held = held@move\n";

    private const string Generic = "func smuggle<s/T>(t: s/T, longer: s/(ref/i32 during a)) -> s/(ref/i32 during b) during b\n    {0}\n    origin a outlives b\n    return longer@move\n" +
        "public func main() -> ()\n    let outer: i32 = 1\n    var holder = outer@ref\n    var n: i32 = 0\n    let shorter = smuggle(n@uniq, holder@uniq)\n    Console.writeLine(\"\\(shorter@follow@follow)\")\n";

    private const string Concrete = "func smuggle(t: uniq/i32, longer: uniq/(ref/i32 during a)) -> uniq/(ref/i32 during b) during b\n    origin a outlives b\n    return longer@move\n" +
        "public func main() -> ()\n    let outer: i32 = 1\n    var holder = outer@ref\n    var n: i32 = 0\n    let shorter = smuggle(n@uniq, holder@uniq)\n    Console.writeLine(\"\\(shorter@follow@follow)\")\n";

    // A covariant shortening of V's, Outer's and Outer<i32>'s one slot, and V's second Field over a `uniq` target beside a `ref` one.
    private const string ShortenV = "func shorten(x: V<i32> during a, y: ref/i32 during b) -> V<i32> during b\n    origin a outlives b\n    return x@move";

    private const string ShortenOuter = "func shorten(x: Outer during a, y: ref/i32 during b) -> Outer during b\n    origin a outlives b\n    return x@move";

    private const string ShortenGeneric = "func shorten(x: Outer<i32> during a, y: ref/i32 during b) -> Outer<i32> during b\n    origin a outlives b\n    return x@move";

    private const string UniqTargetV = "    origin a outlives c\n    public let x: uniq/(s/T during a) during c\n    public let k: ref/i32 during a\n" +
        "func shorten(x: V<i32>{w}, y: ref/i32 during e) -> V<i32>{z}\n    origin w.a outlives e\n    origin w.c outlives e\n    origin z.a == e\n    origin z.c == e\n    return x@move";

    // A shared Field over View's one slot, the target of P's and Q's pair arguments (PLAN G1466).
    private const string View = "struct View {v}\n    let r: ref/i32 during v\n";

    // Iterators whose Item names their Origin covariantly (Cursor) and contravariantly (Cv), and a declaration storing a stored projection
    // of its Type argument (PLAN G1466).
    private const string Cursor = "struct Cursor {at}\n    Self is Iterator\n    associate Iterator.Item is ref/i32 during at\n    let r: ref/i32 during at\n" +
        "    public func next(self: uniq/Self) -> Option<ref/i32 during at> => .None\n";

    private const string ContraItem = "struct Cv {at}\n    Self is Iterator\n    associate Iterator.Item is (ref/i32 during at) -> i32\n    let v: ref/i32 during at\n" +
        "    public func next(self: uniq/Self) -> Option<(ref/i32 during at) -> i32> => .None\n";

    private const string KeepItem = "struct Keep<I>\n    I is Iterator\n    let item: Option<I.Item>\n";

    // A pair's original stated only in a stored Function Type's input, held by Feed, and the fits over Feed's and User's one slot (G1466b).
    private const string SinkFeed = "struct Sink<s/T>\n    s is ref\n    let call: (s/T) -> i32\nstruct Feed {f}\n    let sink: Sink<ref/i32 during f>\n";

    private const string LengthenFeed = "func lengthen(x: Feed during b, y: ref/i32 during a) -> Feed during a\n    origin a outlives b\n    return x@move";

    private const string ShortenUser = "func shorten(x: User during a, y: ref/i32 during b) -> User during b\n    origin a outlives b\n    return x@move";

    // The target of an exclusive-admitting layer is invariant: the result fit requires a == b, as the concrete uniq form does.
    [Theory]
    [InlineData("s is owner or uniq")]
    [InlineData("s is uniq")]
    [InlineData("s is owner or objuniq")]
    public void AnExclusiveAdmittingLayerRequiresEqualTargets(string premise)
    {
        var generic = Relations(DiagnosticCorpus.Check(Generic.Replace("{0}", premise, StringComparison.Ordinal)));
        Assert.Contains(("outlives", "b", "a"), generic); // A5 names the failing direction of the `==` row (R7-O1 H; F-H-11's rule).
        Assert.Contains(("outlives", "longer", "b"), generic);
        Assert.Equal(Relations(DiagnosticCorpus.Check(Concrete)), generic);
    }

    // A layer admitting only shared or owning Semantics keeps the covariant target: `a outlives b` suffices, so no equality is required.
    [Theory]
    [InlineData("s is owner or ref")]
    [InlineData("s is ref")]
    [InlineData("s is owner")]
    public void ASharedOrOwningLayerKeepsTheCovariantTarget(string premise)
    {
        var relations = Relations(DiagnosticCorpus.Check(Generic.Replace("{0}", premise, StringComparison.Ordinal)));
        Assert.DoesNotContain(relations, static x => x.Relation == "==");
    }

    // SPEC 8.3.4, 15.3.5 (R7-T3 M1): a use-site fit reads a pair layer's variance at the use, as the relation's walk does. A member clause
    // `s is ref` narrows Holder's {ref, uniq} to {ref} there, so `s/(ref/i32)`'s target is covariant and a `var` of a local region takes
    // both values (c3, valid); `s is uniq` (c3p) and no clause (c3pp) keep uniq, so the target is invariant and each value's `==` fails
    // (p == q is unproven). The controls are valid: `s is ref` at Holder (c3-ctl) and c3's clause with fixed Origins (c3-fix). A `when`
    // list narrows its block's members as a member clause does (8.8.1): `when s is ref` is valid (m1-w), `when s is uniq` keeps c3p's
    // records (m1-wi). Below Reader's contravariant parameter, `s is ref` leaves both fits contravariant, so `origin p outlives q` proves
    // them (m1-r2, valid, 15.3.6), while `s is uniq` keeps the target invariant (m1-ri).
    [Theory]
    [InlineData("ref or uniq", "", "        s is ref\n", "{0}", false, "")] // c3
    [InlineData("ref or uniq", "", "        s is uniq\n", "{0}", false, "UnprovenOriginRelation_Kd 7:39 x@move|UnprovenOriginRelation_Kd 8:13 z@move")] // c3p
    [InlineData("ref or uniq", "", "", "{0}", false, "UnprovenOriginRelation_Kd 6:39 x@move|UnprovenOriginRelation_Kd 7:13 z@move")] // c3pp
    [InlineData("ref", "", "", "{0}", false, "")] // c3-ctl
    [InlineData("ref or uniq", "", "        s is ref\n", "{0}", true, "")] // c3-fix
    [InlineData("ref or uniq", "s is ref", "", "{0}", false, "")] // m1-w
    [InlineData("ref or uniq", "s is uniq", "", "{0}", false, "UnprovenOriginRelation_Kd 7:43 x@move|UnprovenOriginRelation_Kd 8:17 z@move")] // m1-wi
    [InlineData("ref or uniq", "", "        s is ref\n        origin p outlives q\n", "Reader<{0}>", false, "")] // m1-r2
    [InlineData("ref or uniq", "", "        s is uniq\n", "Reader<{0}>", false, "UnprovenOriginRelation_Kd 7:47 x@move|UnprovenOriginRelation_Kd 8:13 z@move")] // m1-ri
    public void AUseSiteFitReadsAPairLayersVarianceAtTheUse(string admitted, string when, string clause, string layer, bool fixedOrigins, string records)
    {
        var (extra, origins, target) = fixedOrigins
            ? (", w: ref/i32 during r", "        origin p outlives r\n        origin q outlives r\n        origin r outlives o\n", "ref/i32 during r")
            : (string.Empty, string.Empty, "ref/i32");
        var (block, pad) = when.Length == 0 ? (string.Empty, string.Empty) : ($"    Self is Probe when {when}\n", "    ");
        var source = $"struct Holder<s/T> {{a}}\n    s is {admitted}\n    let item: s/T during a\n\n{block}" +
            $"{pad}    func probe(self: ref/Self, x: {Pair("ref/i32 during p")}, z: {Pair("ref/i32 during q")}{extra}) -> i32\n" +
            $"{clause}{origins}{pad}        var y: {Pair(target)} = x@move\n{pad}        y = z@move\n{pad}        return 0\n\n" +
            "public func main() => ()\ncontract Probe\n" + DeclaredOriginSlotTest.Reader;
        Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source)));

        string Pair(string referent) => string.Format(CultureInfo.InvariantCulture, layer, $"s/({referent}) during o");
    }

    // SPEC 15.3.5 (DECISIONS BU-44): a slot only a conditional pair slot uses publishes no unconditional requirement and its binder, and
    // its declaration's cases range from the binder's weakest to its strongest class; a binder admitting no borrow is no member.
    [Theory]
    [InlineData("uniq", 0, LoanRequirement.Uniq, LoanRequirement.Uniq)]
    [InlineData("owner or uniq", 0, LoanRequirement.None, LoanRequirement.Uniq)]
    [InlineData("ref or uniq", 0, LoanRequirement.Ref, LoanRequirement.Uniq)]
    [InlineData("owner", -1, LoanRequirement.None, LoanRequirement.None)]
    public void AConditionalSlotPublishesItsBinder(string semantics, int binder, LoanRequirement weakest, LoanRequirement strongest)
    {
        var c = CompilationTestHelper.BindSuccess($"struct H<s/T> {{a}}\n    s is {semantics}\n    let item: s/T during a\n");
        var declaration = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.StructKoto>().Single();
        var slot = declaration.SymbolOf()!.Schema!.Origins[0];
        var requirement = slot.Requirement;
        var range = c.Binding.RequirementAt(slot, null, c.Binding.ConstraintScope(declaration), declaration);
        Assert.Equal((LoanRequirement.None, binder, -1, new Binding.SlotRange(weakest, strongest, null, false)), (requirement.Unconditional, requirement.Binders.Next(0), requirement.Binders.Next(1), range));
    }

    // SPEC 15.3.5, 8.15.2 (DECISIONS R7-M265; PLAN G1801 (12)): a slot's Occurrence names where its declaration's storage names it, at
    // every position Variance reads, a stored signature's included, where Requirement reads stored uses only: in every case where the
    // position is at no pair slot (the first row), at the binder's slot where it is (the second); a slot no position reaches, closed as
    // Invariant by the requirement fixed point's last phase, in every case, as an Unused slot is read (the third; DECISIONS R7-M280; PLAN
    // G1801 (12): none before R7-M280, fail-first).
    [Theory]
    [InlineData("struct H {a}\n    public let call: (ref/i32 during a) -> i32\n", true, -1)]
    [InlineData("struct H<s/T> {a}\n    s is owner or ref\n    public let call: (s/T during a) -> i32\n", false, 0)]
    [InlineData("struct H {a}\n    public let n: i32\n", true, -1)]
    public void ASlotsOccurrenceNamesTheCasesItsStorageNamesItIn(string declaration, bool everyCase, int binder)
    {
        var c = CompilationTestHelper.BindSuccess(declaration);
        var slot = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.StructKoto>().Single().SymbolOf()!.Schema!.Origins[0];
        Assert.Equal(
            (LoanRequirement.None, everyCase, binder, -1),
            (slot.Requirement.Unconditional, slot.Occurrence.Unconditional != LoanRequirement.None, slot.Occurrence.Binders.Next(0), slot.Occurrence.Binders.Next(binder + 1)));
    }

    // SPEC 15.3.5 (DECISIONS BU-44): variance stays one per declaration, so every leaf and nested position counts toward it whatever
    // case an instance selects, and a Type's slot that is Phantom in every admitted case is invariant as Phantom: its covariant
    // shortening is unproven for a binder admitting no borrow (`s is owner`), a nested slot Phantom in its only case (`Inner<i32>`) or
    // through an outer binder admitting no borrow, as for the concrete twin; a slot used in some case stays covariant, and an invariant
    // position (a raw or `uniq` target) stays invariant beside another use of the slot, a leaf's whose binder admits no borrow included.
    [Theory]
    [InlineData("struct V<s/T> {a}\n    s is owner\n    public let item: s/T during a\n" + ShortenV, true)]
    [InlineData("struct V<s/T> {a}\n    s is owner or uniq\n    public let item: s/T during a\n" + ShortenV, false)]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer {a}\n    public let j: Inner<i32> during a\n" + ShortenOuter, true)]
    [InlineData("struct Inner {b}\n    public let x: i32\nstruct Outer {a}\n    public let j: Inner during a\n" + ShortenOuter, true)]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer<q/U> {a}\n    q is owner or uniq\n    public let j: Inner<q/U> during a\n" + ShortenGeneric, false)]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer<q/U> {a}\n    q is owner\n    public let j: Inner<q/U> during a\n" + ShortenGeneric, true)]
    [InlineData(
        "struct Inner<r/U> {b}\n    r is owner or uniq\n    public let x: raw/(r/U during b)\nstruct Outer {a}\n    public let j: Inner<i32> during a\n    public let k: ref/i32 during a\n" + ShortenOuter,
        true)]
    [InlineData(
        "struct Inner<r/U> {b, c}\n    r is owner or uniq\n    origin b outlives c\n    public let x: uniq/(r/U during b) during c\nstruct Outer {a, d}\n    origin a outlives d\n" +
        "    public let j: Inner<i32>{v}\n        origin v.b == a\n        origin v.c == d\n    public let k: ref/i32 during a\nfunc shorten(x: Outer{w}, y: ref/i32 during e) -> Outer{z}\n" +
        "    origin w.a outlives e\n    origin w.d outlives e\n    origin z.a == e\n    origin z.d == e\n    return x@move",
        true)]
    [InlineData("struct V<s/T> {a, c}\n    s is owner\n" + UniqTargetV, true)]
    [InlineData("struct V<s/T> {a, c}\n    s is owner or uniq\n" + UniqTargetV, true)]
    // A slot Phantom in every case that a stored Function Type's signature reaches takes its variance from storage, contravariant in
    // its input, so its lengthening holds (SPEC 15.3.5; PLAN G1456).
    [InlineData("struct V<s/T> {a}\n    s is owner\n    public let call: (s/T during a) -> i32\nfunc lengthen(x: V<i32> during b, y: ref/i32 during a) -> V<i32> during a\n    origin a outlives b\n    return x@move", false)]
    // An applied `s/U` whose binder admits uniq is invariant in its target in every case, so even the owner case `P<i32>` cannot
    // shorten `a` (pairApplyCovOk, I by O-576 (a)); a binder admitting only `owner or ref` keeps `a` covariant (pairRefRead).
    [InlineData(
        RhStruct + "struct P<s/T> {a}\n    s is owner or uniq\n    public let held: s/Rh<ref/i32 during a> during a\n    public init(held: s/Rh<ref/i32 during a> during a) => self.held = held@move\n" +
        "func view(x: ref/i32, w: ref/i32) -> ()\n    origin x outlives w\n    let px: P<i32> during x = P<i32>.init(Rh<ref/i32 during x>.init(x))\n    let p: P<i32> during w = px@move\n    _ = p@move",
        true)]
    [InlineData(
        RhStruct + "struct P<s/T> {a, b}\n    s is owner or ref\n" + HeldFields + "func read(p: P<ref/i32 during t>{q}, w: ref/i32, t: ref/i32) -> ref/i32 during w\n    origin q.a == w\n" +
        "    return p.held@follow.r\nfunc leak(px: P<ref/i32 during t>{k}, t: ref/i32) -> i32\n    let gone = 2\n    return read(px@move, gone@ref, t)@follow",
        false)]
    // A Type argument takes its variance where its declaration stores the parameter (O-541 (i); PLAN G1466): Feed's slot, which only
    // Reader's signature reaches, is contravariant, and Tagged's, which Marker stores nowhere, invariant. Every occurrence of a pair slot
    // counts, the original and its bare target (SPEC 8.1.1): P, storing the target in Option<T>, is covariant in its slot, and Q, which
    // states it in a stored Function Type's parameter beside the covariant original, invariant.
    [InlineData(DeclaredOriginSlotTest.Reader + "struct Feed {f}\n    let reader: Reader<ref/i32 during f>\nfunc shorten(x: Feed during a, y: ref/i32 during b) -> Feed during b\n    origin a outlives b\n    return x@move", true)]
    [InlineData(DeclaredOriginSlotTest.Reader + "struct Feed {f}\n    let reader: Reader<ref/i32 during f>\nfunc lengthen(x: Feed during b, y: ref/i32 during a) -> Feed during a\n    origin a outlives b\n    return x@move", false)]
    [InlineData(DeclaredOriginSlotTest.Marker + "struct Tagged {a}\n    let marker: Marker<ref/i32 during a>\nfunc shorten(x: Tagged during a, y: ref/i32 during b) -> Tagged during b\n    origin a outlives b\n    return x@move", true)]
    [InlineData(DeclaredOriginSlotTest.Marker + "struct Tagged {a}\n    let marker: Marker<ref/i32 during a>\nfunc lengthen(x: Tagged during b, y: ref/i32 during a) -> Tagged during a\n    origin a outlives b\n    return x@move", true)]
    [InlineData(
        View + DeclaredOriginSlotTest.PairTarget + "func shorten(x: P<ref/(View during a) during c>, y: ref/i32 during b) -> P<ref/(View during b) during c>\n    origin a outlives b\n    return x@move",
        false)]
    [InlineData(
        View + DeclaredOriginSlotTest.PairTarget + "func lengthen(x: P<ref/(View during b) during c>, y: ref/i32 during a) -> P<ref/(View during a) during c>\n    origin a outlives b\n    return x@move",
        true)]
    [InlineData(
        View + "struct Q<s/T> {q}\n    s is ref\n    let w: s/T during q\n    let call: (T) -> i32\n" +
        "func shorten(x: Q<ref/(View during a) during c> during d, y: ref/i32 during b) -> Q<ref/(View during b) during c> during d\n    origin a outlives b\n    return x@move",
        true)]
    [InlineData(
        View + "struct Q<s/T> {q}\n    s is ref\n    let w: s/T during q\n" +
        "func shorten(x: Q<ref/(View during a) during c> during d, y: ref/i32 during b) -> Q<ref/(View during b) during c> during d\n    origin a outlives b\n    return x@move",
        false)]
    // A pair argument's outer Origin joins its slot's variance where its declaration stores the original (SPEC 8.1.1, 8.1.2, 15.3.5;
    // G1466b): Feed's f, which only Sink's input reaches, is contravariant, so lengthening holds and shortening fails. An annotated
    // original keeps its own Origin in the outer Origin's place, so W's is Phantom and invariant, in a signature (Sink {a}) or stored
    // (Holder4), while HP's unannotated original is covariant; beside P's stored bare target the slot's one variance is invariant.
    [InlineData(SinkFeed + LengthenFeed, false)]
    [InlineData(SinkFeed + "func shorten(x: Feed during a, y: ref/i32 during b) -> Feed during b\n    origin a outlives b\n    return x@move", true)]
    [InlineData("struct Sink<s/T> {a}\n    s is ref\n    let call: (s/T during a) -> i32\nstruct Feed {f}\n    let sink: Sink<ref/i32 during f> during static\n" + LengthenFeed, true)]
    [InlineData(DeclaredOriginSlotTest.PairTarget + "    let call: (s/T) -> i32\nstruct Feed {f}\n    let p: P<ref/i32 during f>\n" + LengthenFeed, true)]
    [InlineData("struct Holder4<s/T> {a}\n    s is owner or ref\n    let item: s/T during a\nstruct User {r}\n    let h: Holder4<ref/i32 during r> during static\n" + ShortenUser, true)]
    [InlineData("struct HP<s/T>\n    s is owner or ref\n    let item: s/T\nstruct User {r}\n    let h: HP<ref/i32 during r>\n" + ShortenUser, false)]
    public void AVariancePositionCountsInEveryCase(string declarations, bool unproven)
        => Assert.Equal(
            unproven ? [nameof(DiagnosticCode.UnprovenOriginRelation_Kd)] : [],
            DiagnosticCorpus.Check(declarations + "\npublic func main() => ()\n").Diagnostics.Select(static x => x.Code));

    // A Type slot or Origin reached through a stored associated projection's base is held Invariant: the projection's base and Contract
    // reference pass at sign 0 (SPEC 15.3.5; the owner's O-594 (a), PLAN G1466p-V). fv (Item uses the Origin contravariantly), r65-twice
    // (twice) and r65-none (not at all) are invalid fits that dev accepts (Q17 class 1); fv-pair, the pair target's form, keeps dev's
    // rejection. r65's branches differ only in an invariant Origin, so the selection's join relates its Origins (SPEC 14.9.2 step 2):
    // `q outlives p` is a premise and `p outlives q` is unproven, one UnprovenOriginRelation_Kd (dev: FailJoin's located Unsupported_Kd,
    // PLAN G1547). The rest are valid by SPEC 15.3.5 under
    // O-580 (c); held Invariant by the owner's O-594 (a) until PLAN G1466p-V: the projection alone, beside its base, nested, in a stored
    // Function Type's signature, and beside a pair original.
    [Theory]
    [InlineData(ContraItem + KeepItem + "func f(k: Keep<Cv during long>) -> Keep<Cv during short>\n    origin long outlives short\n    return k@move", "UnprovenOriginRelation_Kd")]
    [InlineData(
        "struct Cw {at}\n    Self is Iterator\n    associate Iterator.Item is (ref/i32 during at, (ref/i32 during at) -> i32)\n    let r: ref/i32 during at\n" +
        "    public func next(self: uniq/Self) -> Option<(ref/i32 during at, (ref/i32 during at) -> i32)> => .None\n" + KeepItem +
        "func pick(c: bool, x: Keep<Cw during p>, y: Keep<Cw during q>) -> Keep<Cw during p>\n    origin q outlives p\n    let k = if c => x@move else => y@move\n    return k@move",
        "UnprovenOriginRelation_Kd")] // R7-I2 e1 (I2D2-51 item 2, class 2 under F3): the Origins-only join relates its Origins, one unproven direction.
    [InlineData(
        "struct Cn2 {at}\n    Self is Iterator\n    associate Iterator.Item is i32\n    let r: ref/i32 during at\n    public func next(self: uniq/Self) -> Option<i32> => .None\n" + KeepItem +
        "func pick(c: bool, x: Keep<Cn2 during p>, y: Keep<Cn2 during q>) -> Keep<Cn2 during p>\n    origin q outlives p\n    let k = if c => x@move else => y@move\n    return k@move",
        "UnprovenOriginRelation_Kd")] // R7-I2 e1 (I2D2-51 item 2, class 2 under F3): as Cw, one unproven direction.
    [InlineData(
        ContraItem + "struct KeepP<s/T>\n    s is ref\n    T is Iterator\n    let item: Option<T.Item>\n" +
        "func fp(k: KeepP<ref/(Cv during long) during c>) -> KeepP<ref/(Cv during short) during c>\n    origin long outlives short\n    return k@move",
        "UnprovenOriginRelation_Kd")]
    [InlineData(Cursor + KeepItem + "func g(k: Keep<Cursor during long>) -> Keep<Cursor during short>\n    origin long outlives short\n    return k@move", "UnprovenOriginRelation_Kd")]
    [InlineData(
        Cursor + "struct Keep2<I>\n    I is Iterator\n    let it: I\n    let item: Option<I.Item>\n" +
        "func g(k: Keep2<Cursor during long>) -> Keep2<Cursor during short>\n    origin long outlives short\n    return k@move",
        "UnprovenOriginRelation_Kd")]
    [InlineData(
        Cursor + KeepItem + "struct User {a}\n    let keep: Keep<Cursor during a>\nfunc g(u: User during long) -> User during short\n    origin long outlives short\n    return u@move",
        "UnprovenOriginRelation_Kd")]
    [InlineData(
        Cursor + "struct KF<I>\n    I is Iterator\n    let f: (I.Item) -> i32\nfunc g(k: KF<Cursor during short>) -> KF<Cursor during long>\n    origin long outlives short\n    return k@move",
        "UnprovenOriginRelation_Kd")]
    [InlineData(
        Cursor + "struct KP2<s/T> {q}\n    s is ref\n    T is Iterator\n    let w: s/T during q\n    let item: Option<T.Item>\n" +
        "func shorten(x: KP2<ref/(Cursor during a) during c> during d, y: ref/i32 during b) -> KP2<ref/(Cursor during b) during c> during d\n" +
        "    origin a outlives b\n    return x@move",
        "UnprovenOriginRelation_Kd")]
    public void AStoredProjectionsBaseIsHeldInvariant(string declarations, string code)
        => Assert.Equal([code], DiagnosticCorpus.Check(declarations + "\npublic func main() => ()\n").Diagnostics.Select(static x => x.Code));

    // SPEC 15.3.5 (O-576 (a)), pairUniqLeak: in P's uniq case `write` stores `w` through `held`'s `uniq` layer into the caller's Rh, so
    // `a` is invariant and `leak` cannot shorten `k.a` to its local `gone`: the borrow cannot outlive it, and its loan conflicts.
    [Fact]
    public void AnAppliedPairLayerAdmittingUniqKeepsItsTargetInvariant()
    {
        const string source = RhStruct + "struct P<s/T> {a, b}\n    s is owner or uniq\n" + HeldFields +
            "func write(p: P<uniq/i32 during t>{q}, w: ref/i32, t: ref/i32) -> ()\n    origin q.a == w\n    p.held@follow.r = w\n" +
            "func leak(px: P<uniq/i32 during t>{k}, t: ref/i32) -> ()\n    let gone = 2\n    write(px@move, gone@ref, t)\n" +
            "func caller(keep: ref/i32) -> i32\n    var c = Rh<ref/i32 during keep>.init(keep)\n    leak(P<uniq/i32 during keep>.init(c@uniq), keep)\n    return c.r@follow\n" +
            "public func main() => ()\n";
        Assert.Equal(
            ["ComparisonLoanConflict_Kd let gone = 2", "UnsatisfiedOriginRelation_Kd gone@ref"],
            DiagnosticCorpus.Check(source).Diagnostics.Select(static x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}").Order(StringComparer.Ordinal));
    }

    private static List<(string Relation, string Longer, string Shorter)> Relations(CheckOutput output)
    {
        var relations = new List<(string, string, string)>();
        foreach (var record in output.Diagnostics)
        {
            if (record.Code != nameof(DiagnosticCode.UnprovenOriginRelation_Kd) || record.Reason is not { } facts)
            {
                continue;
            }

            relations.Add((Fact(facts, "relation"), Fact(facts, "longer"), Fact(facts, "shorter")));
        }

        relations.Sort();
        return relations;
    }

    private static string Fact(DiagnosticValue[] facts, string name)
    {
        foreach (var fact in facts)
        {
            if (fact.Name == name)
            {
                return fact.Value;
            }
        }

        return string.Empty;
    }
}
