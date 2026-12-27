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
    // The `ref` holder whose `uniq` layer a pair Field's `s/Rh<...>` stores, and P's Field at a and b over it (owner-q-pair.md's programs).
    private const string RhStruct = "struct Rh<h/V>\n    h is ref\n    public var r: h/V\n    public init(r: h/V) => self.r = r\n";

    private const string HeldFields = "    origin a outlives b\n    public let held: s{b}/Rh<ref{a}/i32>\n    public init(held: s{b}/Rh<ref{a}/i32>) => self.held = held@move\n";

    private const string Generic = "func smuggle<s/T>(t: s/T, longer: s/ref{origin a}/i32) -> s{origin b}/ref{b}/i32\n    {0}\n    origin a outlives b\n    return longer@move\n" +
        "public func main() -> ()\n    let outer: i32 = 1\n    var holder = outer@ref\n    var n: i32 = 0\n    let shorter = smuggle(n@uniq, holder@uniq)\n    Console.writeLine(\"\\(shorter@follow@follow)\")\n";

    private const string Concrete = "func smuggle(t: uniq/i32, longer: uniq/ref{origin a}/i32) -> uniq{origin b}/ref{b}/i32\n    origin a outlives b\n    return longer@move\n" +
        "public func main() -> ()\n    let outer: i32 = 1\n    var holder = outer@ref\n    var n: i32 = 0\n    let shorter = smuggle(n@uniq, holder@uniq)\n    Console.writeLine(\"\\(shorter@follow@follow)\")\n";

    // A covariant shortening of V's, Outer's and Outer<i32>'s one slot, and V's second Field over a `uniq` target beside a `ref` one.
    private const string ShortenV = "func shorten(x: V<i32>{origin a}, y: ref{origin b}/i32) -> V<i32>{b}\n    origin a outlives b\n    return x@move";

    private const string ShortenOuter = "func shorten(x: Outer{origin a}, y: ref{origin b}/i32) -> Outer{b}\n    origin a outlives b\n    return x@move";

    private const string ShortenGeneric = "func shorten(x: Outer<i32>{origin a}, y: ref{origin b}/i32) -> Outer<i32>{b}\n    origin a outlives b\n    return x@move";

    private const string UniqTargetV = "    origin a outlives c\n    public let x: uniq{c}/s{a}/T\n    public let k: ref{a}/i32\n" +
        "func shorten(x: V<i32>{a: origin wA, c: origin wC}, y: ref{origin e}/i32) -> V<i32>{a: e, c: e}\n    origin wA outlives e\n    origin wC outlives e\n    return x@move";

    // A shared Field over View's one slot, the target of P's and Q's pair arguments (PLAN G1466).
    private const string View = "struct View {origin v}\n    let r: ref{v}/i32\n";

    // Iterators whose Item names their Origin covariantly (Cursor) and contravariantly (Cv), and a declaration storing a stored projection
    // of its Type argument (PLAN G1466).
    private const string Cursor = "struct Cursor {origin at}\n    Self is Iterator\n    associate Iterator.Item is ref{at}/i32\n    let r: ref{at}/i32\n" +
        "    public func next(self: uniq/Self) -> Option<ref{at}/i32> => .None\n";

    private const string ContraItem = "struct Cv {origin at}\n    Self is Iterator\n    associate Iterator.Item is (ref{at}/i32) -> i32\n    let v: ref{at}/i32\n" +
        "    public func next(self: uniq/Self) -> Option<(ref{at}/i32) -> i32> => .None\n";

    private const string KeepItem = "struct Keep<I>\n    I is Iterator\n    let item: Option<I.Item>\n";

    // A Contract whose associated Type takes an Origin, its conforming Type S binding it contravariantly, the same binding fixed by a Contract
    // (KV, KS) or by a child Contract (K1), and the fits over H's one slot (PLAN G2270).
    private const string FamilyK = "contract K\n    associate X{origin step}\n";

    private const string Snk = "struct Snk {origin c}\n    public let f: (ref{c}/i32) -> i32\n";

    private const string FamilyS = FamilyK + Snk + "struct S\n    Self is K\n    associate X{origin step} is Snk{step}\n";

    private const string FixedV = "contract KV\n    associate View{origin a} is ref{a}/i32\nstruct S\n    Self is KV\n";

    private const string FixedS = Snk + "contract KS\n    associate View{origin a} is Snk{a}\nstruct S\n    Self is KS\n";

    private const string ChildV = FamilyK + "contract K1: K\n    associate K.X{origin b} is ref{b}/i32\nstruct S\n    Self is K1\n";

    private const string FixedE = "contract KE<E>\n";

    private const string HeadE = "struct S {origin z}\n    Self is KE<ref{z}/i32>\n    public let r: ref{z}/i32\nstruct H<E, P>\n    P is KE<E>\n    public let v: Option<E>\n    public let x: Option<P.(KE<E>).X>\n    public let s: Option<P>\n" +
        "func k(h: H<ref{origin p}/i32, S{p}>) -> H<ref{origin q}/i32, S{q}>\n    origin p outlives q\n    return h@move";

    private const string HeadH = "struct H<P> {origin a}\n    P is K\n    public let v: ref{a}/i32\n";

    private const string ShortenH = "func k(h: H<S>{origin p}) -> H<S>{origin q}\n    origin p outlives q\n    return h@move";

    private const string LengthenH = "func k(h: H<S>{origin q}) -> H<S>{origin p}\n    origin p outlives q\n    return h@move";

    // A pair's original stated only in a stored Function Type's input, held by Feed, and the fits over Feed's and User's one slot (G1466b).
    private const string SinkFeed = "struct Sink<s/T>\n    s is ref\n    let call: (s/T) -> i32\nstruct Feed {origin f}\n    let sink: Sink<ref{f}/i32>\n";

    private const string LengthenFeed = "func lengthen(x: Feed{origin b}, y: ref{origin a}/i32) -> Feed{a}\n    origin a outlives b\n    return x@move";

    private const string ShortenUser = "func shorten(x: User{origin a}, y: ref{origin b}/i32) -> User{b}\n    origin a outlives b\n    return x@move";

    // The declarations of the input-premise rows (SPEC 15.3.5, Input premises; G2213): the owner's S with its fit's head, and the
    // declarations two rows share.
    private const string OwnerS = "struct S {origin r, origin o, origin a}\n    public var call: (ref{o}/ref{r}/i32, ref{a}/i32) -> ref{o}/i32\n    public init(call: (ref{o}/ref{r}/i32, ref{a}/i32) -> ref{o}/i32) => self.call = call@move\nfunc widen(s: S{r: origin eR, o: origin eO, a: origin eA}) -> S";

    private const string PremiseC = "struct C<s2/U> {origin r}\n    s2 is owner or ref\n    public var call: (s2{r}/U) -> i32\n    public init(call: (s2{r}/U) -> i32) => self.call = call@move\n";

    private const string PremiseD = "struct D {origin x, origin y}\n    origin y outlives x\n    public let p: ref{x}/i32\n    public let q: ref{y}/i32\n";

    private const string PremiseE = "struct E {origin a, origin b}\n    let call: (D{x: a, y: b}) -> i32\n";

    private const string PremiseEFit = "func widen(s: E{a: origin eA, b: origin eB}) -> E";

    private const string PremiseD2 = "struct D2 {origin x, origin y}\n    origin x == y\n    public let p: ref{x}/i32\n    public let q: ref{y}/i32\n";

    private const string PremiseMS = "struct MS {origin r, origin q}\n    let call: (ref{r}/ref{r and q}/i32) -> i32\nfunc widen(s: MS{r: origin eR, q: origin eQ}) -> MS";

    private const string PremiseME = "struct ME {origin r, origin q}\n    let call: (D2{x: r, y: r and q}) -> i32\nfunc widen(s: ME{r: origin eR, q: origin eQ}) -> ME";

    private const string PremiseN = "struct N {origin r, origin o}\n    let call: ((ref{o}/ref{r}/i32) -> i32) -> i32\n";

    private const string PremiseP = "struct P<s/T> {origin r, origin o}\n    s is owner or ref\n    let call: (ref{o}/s{r}/T) -> i32\nfunc widen(s: P<i32>{r: origin eR, o: origin eO}) -> P<i32>";

    private const string PremiseR3 = "struct R3 {origin r, origin o}\n    let call: (Reader<ref{o}/ref{r}/i32>) -> i32\n";

    private const string PremiseAN = "struct AN<s/T> {origin b}\n    s is ref\n    let call: (s{b}/T) -> i32\n";

    private const string PremiseOF = "struct OF {origin r, origin o}\n    let call: Option<(ref{o}/ref{r}/i32) -> i32>\nfunc widen(s: OF{r: origin eR, o: origin eO}) -> OF";

    private const string PremiseHF = "struct HF {origin x, origin o}\n    let call: (ref{o}/((ref{x}/i32) -> i32)) -> ()\n";

    private const string PremiseR = "struct R<T> {origin b}\n    let d: ref{b}/T\nstruct G {origin a, origin c}\n    let call: (R<ref{a}/i32>{c}) -> i32\nfunc widen(s: G{a: origin eA, c: origin eC}) -> G";

    // The declarations of the virtual-slot rows (SPEC 15.3.5, Virtual slots; PLAN G2278): open structs storing T or {a} (or H's pair slot,
    // S's (T) -> i32, Base's T and (U) -> i32), the Contract C whose Item makes its Constraints give premises, the fits over them, and the
    // override D of the I/V pairs.
    private const string VStoredT = "open struct Base<T>\n    public let t: Option<T>\n    public init() => self.t = .None\n";

    private const string VShortenT = "func f(h: objref/Base<ref{static}/i32>) -> objref/Base<ref{origin w}/i32> => h";

    private const string VStoredA = "open struct Base {origin a}\n    public let t: Option<ref{a}/i32>\n    public init() => self.t = .None\n";

    private const string VShortenA = "func f(h: objref/Base{static}) -> objref/Base{origin w} => h";

    // An associated Type whose domain relates its arguments, S0 that binds it, and an open struct that names it by its Type parameter.
    private const string VDomain = "contract KV\n    associate View{origin q, origin r}\n        origin q outlives r\ncontract KW: KV\n    associate KV.View{_, _} is i32\nstruct S0\n    Self is Copy\n    Self is KW\n    associate KV.View{_, _} is i32\n    public init() => ()\nopen struct Base<X> {origin a}\n    X is KW\n    public let t: Option<ref{a}/i32>\n    public init(t: Option<ref{a}/i32>) => self.t = t\n";

    private const string VShortenX = "func f<X>(h: objref/Base<X>{static}) -> objref/Base<X>{origin w}\n    X is KW\n    return h";

    // `pr` holds both views, so an invariant Origin gives o's what q's takes: n's Loan.
    private const string VMeet = "func see(b: objref/Base<S0>) => ()\nfunc gone(b: obj/Base<S0>) => ()\nfunc run()\n    var n = 1\n    let o = Base<S0>.init(.None)@obj\n    let q = Base<S0>.init(.Some(n@ref))@obj\n    var pr = (o@objref, 1)\n    pr.0 = q@objref\n    gone(q@move)\n";

    // A use in a virtual's body supplies the ancestor Contract's premise `T is C<ref{a}/i32>` to the original's scope; `pr` as VMeet's.
    private const string VSupply = "contract C<E>\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\ncontract B<E>: C<E>\n    associate Other\n    func ot(self: ref/Self) -> Self.Other\nstruct W {origin s}\n    Self is B<ref{s}/i32>\n    public let p: Option<ref{s}/i32>\n    public init() => self.p = .None\n    public func mk(self: ref/Self) -> i32 => 0\n    public func ot(self: ref/Self) -> i32 => 0\nopen struct Base<T> {origin a}\n    T is B<ref{a}/i32>\n    public let t: Option<T>\n    public let q: Option<ref{a}/i32>\n    public init(q: Option<ref{a}/i32>)\n        self.t = .None\n        self.q = q\n    public virtual func see(self: objref/Self) -> i32\n        let x: Option<T.Other> = .None\n        return 0\nfunc look(b: objref/Base<W{k}>{origin k}) => ()\nfunc gone(b: obj/Base<W{k}>{origin k}) => ()\nfunc make(q: Option<ref{origin k}/i32>) -> obj/Base<W{k}>{k} => $abort(\"make\")\nfunc run()\n    var n = 1\n    let o = make(.None)\n    let q = make(.Some(n@ref))\n    var pr = (o@objref, 1)\n    pr.0 = q@objref\n    gone(q@move)\n    n = 2\n    look(o@objref)";

    private const string VContractC = "contract C<E>\n    associate Item\n    func mk(self: ref/Self) -> Self.Item\nstruct W {origin s}\n    Self is C<ref{s}/i32>\n    public let p: Option<ref{s}/i32>\n    public init() => self.p = .None\n    public func mk(self: ref/Self) -> i32 => 0\n";

    private const string VShortenW = "func f(h: objref/Base<W{static}>) -> objref/Base<W{origin w}> => h";

    // A projection of T whose Origins are T's own (VShortenW's W, whose Next stands between the two parts), or its argument's (View).
    private const string VNext = "contract K\n    associate Next\nstruct W {origin s}\n    Self is K\n    associate K.Next is ";

    private const string VNextEnd = "\n    public let p: Option<ref{s}/i32>\n    public init() => self.p = .None\n";

    private const string VContractV = "contract V\n    associate View{origin q}\nstruct Fam\n    Self is V\n    associate V.View{origin q} is ref{q}/i32\nopen struct Base<T> {origin a}\n    public let t: Option<T>\n    public let q: Option<ref{a}/i32>\n    public init()\n        self.t = .None\n        self.q = .None\n";

    private const string VKeepE = "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n        T is K\n";

    private const string VShortenV = "func f(h: objref/Base<Fam>{static}) -> objref/Base<Fam>{origin w} => h";

    // Q stands contravariantly in its Origin, as S's T does (VSignatureT).
    private const string VContractQ = "contract C<E>\n    associate Item\nstruct Q {origin s}\n    Self is C<ref{s}/i32>\n    associate C<ref{s}/i32>.Item is i32\n    public let f: Option<(ref{s}/i32) -> i32>\n    public init() => self.f = .None\n";

    private const string VSignatureT = "open struct S<T>\n    public let f: Option<(T) -> i32>\n    public init() => self.f = .None\n";

    private const string VLengthenS = "func lengthen(h: objref/S<ref{origin w}/i32>) -> objref/S<ref{static}/i32> => h";

    private const string VKeepT = "    public virtual func keep(self: objref/Self, e: T) -> i32 => 0\n";

    private const string VGiveT = "    public virtual func give(self: objref/Self) -> Option<T> => .None\n";

    private const string VPairH = "open struct H<s/T> {origin a}\n    s is owner or ref\n    public let item: Option<s{a}/T>\n    public init() => self.item = .None\n";

    private const string VShortenH = "func f(h: objref/H<i32>{static}) -> objref/H<i32>{origin w} => h";

    private const string VMarker = "struct Marker<T>\n    public let count: i32\n    public init() => self.count = 0\n";

    private const string VStoredTU = "open struct Base<T, U>\n    public let t: Option<T>\n    public let f: Option<(U) -> i32>\n    public init()\n        self.t = .None\n        self.f = .None\n";

    private const string VLengthenTU = "func lengthen(h: objref/Base<i32, ref{origin w}/i32>) -> objref/Base<i32, ref{static}/i32> => h";

    private const string VOverride = "struct D: Base{static}\n    public let n: i32\n    public init() => self.n = 1\n";

    private const string VOverrideTU = "struct D: Base<ref{static}/i32, ref{static}/i32>\n    public let n: i32\n    public init() => self.n = 1\n    override func keep(self: objref/Self, e: ref{static}/i32) -> Option<ref{static}/i32> => .Some(e)\n";

    private const string VTwo = "    public let t: Option<T>\n    public let u: Option<U>\n    public init()\n        self.t = .None\n        self.u = .None\n    public virtual func keep(self: objref/Self, e: T) -> Option<ref{static}/i32> => .None\n    public virtual func give(self: objref/Self) -> Option<U> => .None\n";

    // A virtual whose Constraints follow, over T and b, and the ends of a view of it.
    private const string VNamed = "contract C<A, B>\ncontract M1\ncontract Mk\ncontract V\n    associate View{origin a}\nstruct W {origin s}\n    public let p: Option<ref{s}/i32>\nopen struct Base<T> {origin b}\n    public let t: Option<T>\n    public let q: Option<ref{b}/i32>\n    public init()\n        self.t = .None\n        self.q = .None\n";

    private const string VKeepX = "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n";

    private const string VBoth = "objref/Base<ref{static}/i32>{static}";

    private const string VTypeW = "objref/Base<ref{w}/i32>{static}";

    private const string VOriginW = "objref/Base<ref{static}/i32>{w}";

    private const string VBothSet = "objref/Base<W{static}>{static}";

    private const string VSetW = "objref/Base<W{w}>{static}";

    // The same over a Function Type: Call is per call in its input, Fixed is not, and Short is Call with a shorter free Origin.
    private const string VHas = "contract Has<G>\ncontract Mk\ncontract K\n    associate Next\nstruct Cell<F>\n    public let f: F\n";

    private const string VStoredG = "open struct Base<T, V>\n    public let g: Option<T>\n    public init() => self.g = .None\n";

    private const string VKeepV = "    public virtual func keep(self: objref/Self) -> i32\n";

    private const string Call = "(ref/i32) -> ref{static}/i32";

    private const string Fixed = "(ref{static}/i32) -> ref{static}/i32";

    private const string Short = "(ref/i32) -> ref{w}/i32";

    // The same beside a free Origin, W's, in an open struct that has an `==`.
    private const string VJoined = VHas + "struct W {origin s}\n    public let p: Option<ref{s}/i32>\nstruct Pr<A, B>\n    public let a: A\n    public let b: B\n" +
        "open struct Base<T, V>\n    Self is Equatable\n    public let g: Option<T>\n    public init() => self.g = .None\n    public func equals(self: ref/Self, other: ref/Self) -> bool => true\n    public func size(self: objref/Self) -> i32 => 5\n" + VKeepV + "        V is Has<T>\n        return 0\n";

    private const string VObject = "    let o = (D.init())@obj\n";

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
    [InlineData("ref or uniq", "", "        s is uniq\n", "{0}", false, "UnprovenOriginRelation_Kd 7:31 x@move|UnprovenOriginRelation_Kd 8:13 z@move")] // c3p
    [InlineData("ref or uniq", "", "", "{0}", false, "UnprovenOriginRelation_Kd 6:31 x@move|UnprovenOriginRelation_Kd 7:13 z@move")] // c3pp
    [InlineData("ref", "", "", "{0}", false, "")] // c3-ctl
    [InlineData("ref or uniq", "", "        s is ref\n", "{0}", true, "")] // c3-fix
    [InlineData("ref or uniq", "s is ref", "", "{0}", false, "")] // m1-w
    [InlineData("ref or uniq", "s is uniq", "", "{0}", false, "UnprovenOriginRelation_Kd 7:35 x@move|UnprovenOriginRelation_Kd 8:17 z@move")] // m1-wi
    [InlineData("ref or uniq", "", "        s is ref\n        origin p outlives q\n", "Reader<{0}>", false, "")] // m1-r2
    [InlineData("ref or uniq", "", "        s is uniq\n", "Reader<{0}>", false, "UnprovenOriginRelation_Kd 7:39 x@move|UnprovenOriginRelation_Kd 8:13 z@move")] // m1-ri
    public void AUseSiteFitReadsAPairLayersVarianceAtTheUse(string admitted, string when, string clause, string layer, bool fixedOrigins, string records)
    {
        var (extra, origins, target) = fixedOrigins
            ? (", w: ref{origin r}/i32", "        origin p outlives r\n        origin q outlives r\n        origin r outlives o\n", "ref{r}/i32")
            : (string.Empty, string.Empty, "ref/i32");
        var (block, pad) = when.Length == 0 ? (string.Empty, string.Empty) : ($"    Self is Probe when {when}\n", "    ");
        var source = $"struct Holder<s/T> {{origin a}}\n    s is {admitted}\n    let item: s{{a}}/T\n\n{block}" +
            $"{pad}    func probe(self: ref/Self, x: {Pair("ref{origin p}/i32", "origin o")}, z: {Pair("ref{origin q}/i32")}{extra}) -> i32\n" +
            $"{clause}{origins}{pad}        var y: {Pair(target)} = x@move\n{pad}        y = z@move\n{pad}        return 0\n\n" +
            "public func main() => ()\ncontract Probe\n" + DeclaredOriginSlotTest.Reader;
        Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source)));

        string Pair(string referent, string origin = "o") => string.Format(CultureInfo.InvariantCulture, layer, $"s{{{origin}}}/{referent}");
    }

    // SPEC 15.3.5 (DECISIONS BU-44): a slot only a conditional pair slot uses is stored in no unconditional case and in its binder's; a
    // binder admitting no borrow is no member.
    [Theory]
    [InlineData("uniq", 0)]
    [InlineData("owner or uniq", 0)]
    [InlineData("ref or uniq", 0)]
    [InlineData("owner", -1)]
    public void AConditionalSlotPublishesItsBinder(string semantics, int binder)
    {
        var c = CompilationTestHelper.BindSuccess($"struct H<s/T> {{origin a}}\n    s is {semantics}\n    let item: s{{a}}/T\n");
        var declaration = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.StructKoto>().Single();
        var stored = declaration.SymbolOf()!.Schema!.Origins[0].Stored;
        Assert.Equal((false, binder, -1), (stored.Unconditional, stored.Binders.Next(0), stored.Binders.Next(1)));
    }

    // SPEC 15.3.5, 8.15.2 (DECISIONS R7-M265; PLAN G1801 (12)): a slot's Occurrence names where its declaration's storage names it, at
    // every position Variance reads, a stored signature's included, where Stored reads stored uses only: in every case where the
    // position is at no pair slot (the first row), at the binder's slot where it is (the second); a slot no position reaches, closed as
    // Invariant by the slot fixed point's last phase, in every case, as an Unused slot is read (the third; DECISIONS R7-M280; PLAN
    // G1801 (12): none before R7-M280, fail-first).
    [Theory]
    [InlineData("struct H {origin a}\n    public let call: (ref{a}/i32) -> i32\n", true, -1)]
    [InlineData("struct H<s/T> {origin a}\n    s is owner or ref\n    public let call: (s{a}/T) -> i32\n", false, 0)]
    [InlineData("struct H {origin a}\n    public let n: i32\n", true, -1)]
    public void ASlotsOccurrenceNamesTheCasesItsStorageNamesItIn(string declaration, bool everyCase, int binder)
    {
        var c = CompilationTestHelper.BindSuccess(declaration);
        var slot = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.StructKoto>().Single().SymbolOf()!.Schema!.Origins[0];
        Assert.Equal(
            (false, everyCase, binder, -1),
            (slot.Stored.Unconditional, slot.Occurrence.Unconditional, slot.Occurrence.Binders.Next(0), slot.Occurrence.Binders.Next(binder + 1)));
    }

    // SPEC 15.3.5 (DECISIONS BU-44): variance stays one per declaration, so every leaf and nested position counts toward it whatever
    // case an instance selects, and a Type's slot that is Phantom in every admitted case is invariant as Phantom: its covariant
    // shortening is unproven for a binder admitting no borrow (`s is owner`), a nested slot Phantom in its only case (`Inner<i32>`) or
    // through an outer binder admitting no borrow, as for the concrete twin; a slot used in some case stays covariant, and an invariant
    // position (a raw or `uniq` target) stays invariant beside another use of the slot, a leaf's whose binder admits no borrow included.
    [Theory]
    [InlineData("struct V<s/T> {origin a}\n    s is owner\n    public let item: s{a}/T\n" + ShortenV, true)]
    [InlineData("struct V<s/T> {origin a}\n    s is owner or uniq\n    public let item: s{a}/T\n" + ShortenV, false)]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer {origin a}\n    public let j: Inner<i32>{a}\n" + ShortenOuter, true)]
    [InlineData("struct Inner {origin b}\n    public let x: i32\nstruct Outer {origin a}\n    public let j: Inner{a}\n" + ShortenOuter, true)]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer<q/U> {origin a}\n    q is owner or uniq\n    public let j: Inner<q/U>{a}\n" + ShortenGeneric, false)]
    [InlineData(PairAnnotationBindingTest.InnerOwnerUniq + "struct Outer<q/U> {origin a}\n    q is owner\n    public let j: Inner<q/U>{a}\n" + ShortenGeneric, true)]
    [InlineData(
        "struct Inner<r/U> {origin b}\n    r is owner or uniq\n    public let x: raw/r{b}/U\nstruct Outer {origin a}\n    public let j: Inner<i32>{a}\n    public let k: ref{a}/i32\n" + ShortenOuter,
        true)]
    [InlineData(
        "struct Inner<r/U> {origin b, origin c}\n    r is owner or uniq\n    origin b outlives c\n    public let x: uniq{c}/r{b}/U\nstruct Outer {origin a, origin d}\n    origin a outlives d\n" +
        "    public let j: Inner<i32>{b: a, c: d}\n    public let k: ref{a}/i32\nfunc shorten(x: Outer{a: origin wA, d: origin wD}, y: ref{origin e}/i32) -> Outer{a: e, d: e}\n" +
        "    origin wA outlives e\n    origin wD outlives e\n    return x@move",
        true)]
    [InlineData("struct V<s/T> {origin a, origin c}\n    s is owner\n" + UniqTargetV, true)]
    [InlineData("struct V<s/T> {origin a, origin c}\n    s is owner or uniq\n" + UniqTargetV, true)]
    // A slot Phantom in every case that a stored Function Type's signature reaches takes its variance from storage, contravariant in
    // its input, so its lengthening holds (SPEC 15.3.5; PLAN G1456).
    [InlineData("struct V<s/T> {origin a}\n    s is owner\n    public let call: (s{a}/T) -> i32\nfunc lengthen(x: V<i32>{origin b}, y: ref{origin a}/i32) -> V<i32>{a}\n    origin a outlives b\n    return x@move", false)]
    // An applied `s/U` whose binder admits uniq is invariant in its target in every case, so even the owner case `P<i32>` cannot
    // shorten `a` (pairApplyCovOk, I by O-576 (a)); a binder admitting only `owner or ref` keeps `a` covariant (pairRefRead).
    [InlineData(
        RhStruct + "struct P<s/T> {origin a}\n    s is owner or uniq\n    public let held: s{a}/Rh<ref{a}/i32>\n    public init(held: s{a}/Rh<ref{a}/i32>) => self.held = held@move\n" +
        "func view(x: ref/i32, w: ref/i32) -> ()\n    origin x outlives w\n    let px: P<i32>{x} = P<i32>.init(Rh<ref{x}/i32>.init(x))\n    let p: P<i32>{w} = px@move\n    _ = p@move",
        true)]
    [InlineData(
        RhStruct + "struct P<s/T> {origin a, origin b}\n    s is owner or ref\n" + HeldFields + "func read(p: P<ref{t}/i32>{a: w}, w: ref/i32, t: ref/i32) -> ref{w}/i32\n" +
        "    return p.held@follow.r\nfunc leak(px: P<ref{t}/i32>, t: ref/i32) -> i32\n    let gone = 2\n    return read(px@move, gone@ref, t)@follow",
        false)]
    // A Type argument takes its variance where its declaration stores the parameter (O-541 (i); PLAN G1466): Feed's slot, which only
    // Reader's signature reaches, is contravariant, and Tagged's, which Marker stores nowhere, invariant (covariant once it does). Every occurrence of a pair slot
    // counts, the original and its bare target (SPEC 8.1.1): P, storing the target in Option<T>, is covariant in its slot, and Q, which
    // states it in a stored Function Type's parameter beside the covariant original, invariant.
    [InlineData(DeclaredOriginSlotTest.Reader + "struct Feed {origin f}\n    let reader: Reader<ref{f}/i32>\nfunc shorten(x: Feed{origin a}, y: ref{origin b}/i32) -> Feed{b}\n    origin a outlives b\n    return x@move", true)]
    [InlineData(DeclaredOriginSlotTest.Reader + "struct Feed {origin f}\n    let reader: Reader<ref{f}/i32>\nfunc lengthen(x: Feed{origin b}, y: ref{origin a}/i32) -> Feed{a}\n    origin a outlives b\n    return x@move", false)]
    [InlineData(DeclaredOriginSlotTest.Marker + "struct Tagged {origin a}\n    let marker: Marker<ref{a}/i32>\nfunc shorten(x: Tagged{origin a}, y: ref{origin b}/i32) -> Tagged{b}\n    origin a outlives b\n    return x@move", true)]
    [InlineData(DeclaredOriginSlotTest.Marker + "    let value: T\nstruct Tagged {origin a}\n    let marker: Marker<ref{a}/i32>\nfunc shorten(x: Tagged{origin a}, y: ref{origin b}/i32) -> Tagged{b}\n    origin a outlives b\n    return x@move", false)]
    [InlineData(DeclaredOriginSlotTest.Marker + "struct Tagged {origin a}\n    let marker: Marker<ref{a}/i32>\nfunc lengthen(x: Tagged{origin b}, y: ref{origin a}/i32) -> Tagged{a}\n    origin a outlives b\n    return x@move", true)]
    [InlineData(
        View + DeclaredOriginSlotTest.PairTarget + "func shorten(x: P<ref{origin c}/View{origin a}>, y: ref{origin b}/i32) -> P<ref{c}/View{b}>\n    origin a outlives b\n    return x@move",
        false)]
    [InlineData(
        View + DeclaredOriginSlotTest.PairTarget + "func lengthen(x: P<ref{origin c}/View{origin b}>, y: ref{origin a}/i32) -> P<ref{c}/View{a}>\n    origin a outlives b\n    return x@move",
        true)]
    [InlineData(
        View + "struct Q<s/T> {origin q}\n    s is ref\n    let w: s{q}/T\n    let call: (T) -> i32\n" +
        "func shorten(x: Q<ref{origin c}/View{origin a}>{origin d}, y: ref{origin b}/i32) -> Q<ref{c}/View{b}>{d}\n    origin a outlives b\n    return x@move",
        true)]
    [InlineData(
        View + "struct Q<s/T> {origin q}\n    s is ref\n    let w: s{q}/T\n" +
        "func shorten(x: Q<ref{origin c}/View{origin a}>{origin d}, y: ref{origin b}/i32) -> Q<ref{c}/View{b}>{d}\n    origin a outlives b\n    return x@move",
        false)]
    // A pair argument's outer Origin joins its slot's variance where its declaration stores the original (SPEC 8.1.1, 8.1.2, 15.3.5;
    // G1466b): Feed's f, which only Sink's input reaches, is contravariant, so lengthening holds and shortening fails. An annotated
    // original keeps its own Origin in the outer Origin's place, so W's is Phantom and invariant, in a signature (Sink {origin a}) or
    // stored (Holder4), while HP's unannotated original is covariant; beside P's stored bare target the slot's one variance is invariant.
    [InlineData(SinkFeed + LengthenFeed, false)]
    [InlineData(SinkFeed + "func shorten(x: Feed{origin a}, y: ref{origin b}/i32) -> Feed{b}\n    origin a outlives b\n    return x@move", true)]
    [InlineData("struct Sink<s/T> {origin a}\n    s is ref\n    let call: (s{a}/T) -> i32\nstruct Feed {origin f}\n    let sink: Sink<ref{f}/i32>{static}\n" + LengthenFeed, true)]
    [InlineData(DeclaredOriginSlotTest.PairTarget + "    let call: (s/T) -> i32\nstruct Feed {origin f}\n    let p: P<ref{f}/i32>\n" + LengthenFeed, true)]
    [InlineData("struct Holder4<s/T> {origin a}\n    s is owner or ref\n    let item: s{a}/T\nstruct User {origin r}\n    let h: Holder4<ref{r}/i32>{static}\n" + ShortenUser, true)]
    [InlineData("struct HP<s/T>\n    s is owner or ref\n    let item: s/T\nstruct User {origin r}\n    let h: HP<ref{r}/i32>\n" + ShortenUser, false)]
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
    [InlineData(ContraItem + KeepItem + "func f(k: Keep<Cv{origin long}>) -> Keep<Cv{origin short}>\n    origin long outlives short\n    return k@move", "UnprovenOriginRelation_Kd")]
    [InlineData(
        "struct Cw {origin at}\n    Self is Iterator\n    associate Iterator.Item is (ref{at}/i32, (ref{at}/i32) -> i32)\n    let r: ref{at}/i32\n" +
        "    public func next(self: uniq/Self) -> Option<(ref{at}/i32, (ref{at}/i32) -> i32)> => .None\n" + KeepItem +
        "func pick(c: bool, x: Keep<Cw{origin p}>, y: Keep<Cw{origin q}>) -> Keep<Cw{p}>\n    origin q outlives p\n    let k = if c => x@move else => y@move\n    return k@move",
        "UnprovenOriginRelation_Kd")] // R7-I2 e1 (I2D2-51 item 2, class 2 under F3): the Origins-only join relates its Origins, one unproven direction.
    [InlineData(
        "struct Cn2 {origin at}\n    Self is Iterator\n    associate Iterator.Item is i32\n    let r: ref{at}/i32\n    public func next(self: uniq/Self) -> Option<i32> => .None\n" + KeepItem +
        "func pick(c: bool, x: Keep<Cn2{origin p}>, y: Keep<Cn2{origin q}>) -> Keep<Cn2{p}>\n    origin q outlives p\n    let k = if c => x@move else => y@move\n    return k@move",
        "UnprovenOriginRelation_Kd")] // R7-I2 e1 (I2D2-51 item 2, class 2 under F3): as Cw, one unproven direction.
    [InlineData(
        ContraItem + "struct KeepP<s/T>\n    s is ref\n    T is Iterator\n    let item: Option<T.Item>\n" +
        "func fp(k: KeepP<ref{origin c}/Cv{origin long}>) -> KeepP<ref{c}/Cv{origin short}>\n    origin long outlives short\n    return k@move",
        "UnprovenOriginRelation_Kd")]
    [InlineData(Cursor + KeepItem + "func g(k: Keep<Cursor{origin long}>) -> Keep<Cursor{origin short}>\n    origin long outlives short\n    return k@move", "UnprovenOriginRelation_Kd")]
    [InlineData(
        Cursor + "struct Keep2<I>\n    I is Iterator\n    let it: I\n    let item: Option<I.Item>\n" +
        "func g(k: Keep2<Cursor{origin long}>) -> Keep2<Cursor{origin short}>\n    origin long outlives short\n    return k@move",
        "UnprovenOriginRelation_Kd")]
    [InlineData(
        Cursor + KeepItem + "struct User {origin a}\n    let keep: Keep<Cursor{a}>\nfunc g(u: User{origin long}) -> User{origin short}\n    origin long outlives short\n    return u@move",
        "UnprovenOriginRelation_Kd")]
    [InlineData(
        Cursor + "struct KF<I>\n    I is Iterator\n    let f: (I.Item) -> i32\nfunc g(k: KF<Cursor{origin short}>) -> KF<Cursor{origin long}>\n    origin long outlives short\n    return k@move",
        "UnprovenOriginRelation_Kd")]
    [InlineData(
        Cursor + "struct KP2<s/T> {origin q}\n    s is ref\n    T is Iterator\n    let w: s{q}/T\n    let item: Option<T.Item>\n" +
        "func shorten(x: KP2<ref{origin c}/Cursor{origin a}>{origin d}, y: ref{origin b}/i32) -> KP2<ref{c}/Cursor{b}>{d}\n" +
        "    origin a outlives b\n    return x@move",
        "UnprovenOriginRelation_Kd")]
    public void AStoredProjectionsBaseIsHeldInvariant(string declarations, string code)
        => Assert.Equal([code], DiagnosticCorpus.Check(declarations + "\npublic func main() => ()\n").Diagnostics.Select(static x => x.Code));

    // SPEC 15.3.5 (Fixed points), 8.2.3, 8.5.4 (PLAN G2270): a stored projection is the Type that a premise of its declaration identifies it
    // with (a Contract's fixed right-hand side, a child Contract's `associate`, an identity Constraint), so its Origin arguments have
    // that Type's variance; an Origin argument of one that stays a projection is an invariant occurrence, wherever the Type holds it,
    // since no declaration states its variance. Its subject and its Contract's arguments are held so too (the rows above, "a Contract's
    // argument"). "covariant instance" is valid by the owner's O-580 (c), the instance's own binding being covariant: the known limit of
    // the owner's O-594 (a) until PLAN G1466p-V.
    [Theory]
    [InlineData("opt", FamilyS + HeadH + "    public let x: Option<P.(K).X{a}>\n" + ShortenH, true)]
    [InlineData("field", FamilyS + HeadH + "    public let x: P.(K).X{a}\n" + ShortenH, true)]
    [InlineData("fn", FamilyS + HeadH + "    public let x: (P.(K).X{a}) -> i32\n" + ShortenH, true)]
    [InlineData("unstored", FamilyS + "struct Mk<T>\n    public let n: i32\n" + HeadH + "    public let x: Mk<P.(K).X{a}>\n" + ShortenH, true)]
    [InlineData("payload", FamilyS + "enum H<P> {origin a}\n    P is K\n    One(ref{a}/i32)\n    Two(P.(K).X{a})\n" + ShortenH, true)]
    [InlineData("base", FamilyS + "open struct B<P> {origin b}\n    P is K\n    public let v: ref{b}/i32\n    public let x: Option<P.(K).X{b}>\nstruct H<P> {origin a}: B<P>{a}\n    P is K\n" + ShortenH, true)]
    [InlineData("nested", FamilyS + "struct H<P> {origin a}\n    P is K\n    public let i: In<P>{a}\nstruct In<P> {origin b}\n    P is K\n    public let v: ref{b}/i32\n    public let x: Option<P.(K).X{b}>\n" + ShortenH, true)]
    [InlineData("pair", FamilyS + "struct H<s/T> {origin a}\n    s is owner or ref\n    T is K\n    public let v: ref{a}/i32\n    public let x: Option<T.(K).X{a}>\n" + ShortenH, true)]
    [InlineData("abstract", FamilyS + HeadH + "    public let x: Option<P.(K).X{a}>\nfunc k<Q>(h: H<Q>{origin p}) -> H<Q>{origin q}\n    Q is K\n    origin p outlives q\n    return h@move", true)]
    [InlineData("meet", FamilyS + "struct H<P> {origin a, origin b}\n    P is K\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public let x: Option<P.(K).X{a and b}>\nfunc k(h: H<S>{a: origin eA, b: origin eB}) -> H<S>{a: eA, b: origin w}\n    origin eB outlives w\n    return h@move", true)]
    [InlineData("lengthen", FamilyS + "struct H<P> {origin a}\n    P is K\n    public let c: (ref{a}/i32) -> i32\n    public let x: Option<P.(K).X{a}>\n" + LengthenH, true)]
    [InlineData("two names", FamilyS + "contract K9\n    associate Y{origin step}\nstruct H<P> {origin a}\n    P is K and K9\n    P.(K).X{a} is P.(K9).Y{a}\n    public let v: ref{a}/i32\n    public let x: Option<P.(K9).Y{a}>\nfunc k<Q>(h: H<Q>{origin p}) -> H<Q>{origin q}\n    Q is K and K9\n    Q.(K).X{p} is Q.(K9).Y{p}\n    Q.(K).X{q} is Q.(K9).Y{q}\n    origin p outlives q\n    return h@move", true)]
    [InlineData("fixed, contravariant", FixedS + "struct H<P> {origin a}\n    P is KS\n    public let v: ref{a}/i32\n    public let x: Option<P.(KS).View{a}>\n" + ShortenH, true)]
    [InlineData("fixed, declared last", "contract KS\n    associate View{origin a} is Snk{a}\nstruct S\n    Self is KS\nstruct H<P> {origin a}\n    P is KS\n    public let v: ref{a}/i32\n    public let x: Option<P.(KS).View{a}>\n" + Snk + ShortenH, true)]
    [InlineData("fixed, a function", FixedV + "struct H<P> {origin a}\n    P is KV\n    public let v: ref{a}/i32\n    public let c: (P.(KV).View{a}) -> i32\n" + ShortenH, true)]
    [InlineData("child, contravariant", FamilyK + Snk + "contract K1: K\n    associate K.X{origin b} is Snk{b}\nstruct S\n    Self is K1\nstruct H<P> {origin a}\n    P is K1\n    public let v: ref{a}/i32\n    public let x: Option<P.(K).X{a}>\n" + ShortenH, true)]
    [InlineData("covariant instance", FamilyK + "struct S\n    Self is K\n    associate X{origin step} is ref{step}/i32\n" + HeadH + "    public let x: Option<P.(K).X{a}>\n" + ShortenH, true)]
    [InlineData("a Contract's argument", "contract K1<E>\n    associate X\nstruct S {origin z}\n    Self is K1<ref{z}/i32>\n    associate X is (ref{z}/i32) -> i32\n    public let r: ref{z}/i32\nstruct H<P> {origin a}\n    P is K1<ref{a}/i32>\n    public let v: ref{a}/i32\n    public let x: Option<P.(K1<ref{a}/i32>).X>\nfunc k(h: H<S{p}>{origin p}) -> H<S{q}>{origin q}\n    origin p outlives q\n    return h@move", true)]
    [InlineData("fixed, a Contract's argument, contravariant", FixedE + "    associate X is (E) -> i32\n" + HeadE, true)]
    [InlineData("same Origin", FamilyS + HeadH + "    public let x: Option<P.(K).X{a}>\nfunc k(h: H<S>{origin p}) -> H<S>{p} => h@move", false)]
    [InlineData("equal Origins", FamilyS + HeadH + "    public let x: Option<P.(K).X{a}>\nfunc k(h: H<S>{origin p}) -> H<S>{origin q}\n    origin p == q\n    return h@move", false)]
    [InlineData("another slot", FamilyS + "struct H<P> {origin a, origin b}\n    P is K\n    public let v: ref{a}/i32\n    public let w: ref{b}/i32\n    public let x: Option<P.(K).X{a}>\nfunc k(h: H<S>{a: origin eA, b: origin eB}) -> H<S>{a: eA, b: origin w}\n    origin eB outlives w\n    return h@move", false)]
    [InlineData("static", FamilyS + HeadH + "    public let x: Option<P.(K).X{static}>\n" + ShortenH, false)]
    [InlineData("fixed", FixedV + "struct H<P> {origin a}\n    P is KV\n    public let v: ref{a}/i32\n    public let x: Option<P.(KV).View{a}>\n" + ShortenH, false)]
    [InlineData("fixed, alone", FixedV + "struct H<P> {origin a}\n    P is KV\n    public let x: Option<P.(KV).View{a}>\n" + ShortenH, false)]
    [InlineData("fixed, contravariant, alone", FixedS + "struct H<P> {origin a}\n    P is KS\n    public let x: Option<P.(KS).View{a}>\n" + LengthenH, false)]
    [InlineData("fixed, nested", FixedV + "struct H<P> {origin a}\n    P is KV\n    public let i: In<P>{a}\nstruct In<P> {origin b}\n    P is KV\n    public let x: Option<P.(KV).View{b}>\n" + ShortenH, false)]
    [InlineData("fixed, a function", FixedV + "struct H<P> {origin a}\n    P is KV\n    public let d: (ref{a}/i32) -> i32\n    public let c: (P.(KV).View{a}) -> i32\n" + LengthenH, false)]
    [InlineData("child", ChildV + "struct H<P> {origin a}\n    P is K1\n    public let x: Option<P.(K).X{a}>\n" + ShortenH, false)]
    [InlineData("no Origin", "struct Cur\n    Self is Iterator\n    associate Iterator.Item is i32\n    public func next(self: uniq/Self) -> Option<i32> => .None\nstruct H<P> {origin a}\n    P is Iterator\n    P is Owned\n    public let v: ref{a}/i32\n    public let x: Option<P.(LendingIterator).LentItem{a}>\nfunc k(h: H<Cur>{origin p}) -> H<Cur>{origin q}\n    origin p outlives q\n    return h@move", false)]
    [InlineData("identity", FamilyK + "struct S\n    Self is K\n    associate X{origin step} is ref{step}/i32\nstruct H<P> {origin a}\n    P is K\n    P.(K).X{a} is ref{a}/i32\n    public let v: ref{a}/i32\n    public let x: Option<P.(K).X{a}>\n" + ShortenH, false)]
    [InlineData("a parameter", FamilyK + "struct N\n    Self is K\n    associate X{_} is i32\nstruct H<P, T> {origin a}\n    P is K\n    T is Option<ref{a}/i32>\n    public let v: ref{a}/i32\n    public let x: (T, Option<P.(K).X{static}>)\nfunc k(h: H<N, Option<ref{p}/i32>>{origin p}) -> H<N, Option<ref{q}/i32>>{origin q}\n    origin p outlives q\n    return h@move", false)]
    [InlineData("fixed, a Contract's argument", FixedE + "    associate X is E\n" + HeadE, false)]
    [InlineData("fixed, whatever the subject", "contract K0\n    associate X is i32\nstruct S {origin z}\n    Self is K0\n    public let r: ref{z}/i32\nstruct H<P>\n    P is K0\n    public let v: Option<P>\n    public let x: Option<P.(K0).X>\nfunc k(h: H<S{origin p}>) -> H<S{origin q}>\n    origin p outlives q\n    return h@move", false)]
    public void AProjectionsOriginArgumentHasItsDeclaredTypesVariance(string row, string declarations, bool unproven)
    {
        Assert.NotEmpty(row);
        Assert.Equal(unproven ? [nameof(DiagnosticCode.UnprovenOriginRelation_Kd)] : [], DiagnosticCorpus.Check(declarations + "\npublic func main() => ()\n").Diagnostics.Select(static x => x.Code));
    }

    // SPEC 15.3.5 (O-576 (a)), pairUniqLeak: in P's uniq case `write` stores `w` through `held`'s `uniq` layer into the caller's Rh, so
    // `a` is invariant and `leak` cannot shorten `px.a` to its local `gone`: the borrow cannot outlive it, and the relation that fails passes no
    // Loan (SPEC 15.6.5; DECISIONS Q34).
    [Fact]
    public void AnAppliedPairLayerAdmittingUniqKeepsItsTargetInvariant()
    {
        const string source = RhStruct + "struct P<s/T> {origin a, origin b}\n    s is owner or uniq\n" + HeldFields +
            "func write(p: P<uniq{t}/i32>{a: w}, w: ref/i32, t: ref/i32) -> ()\n    p.held@follow.r = w\n" +
            "func leak(px: P<uniq{t}/i32>, t: ref/i32) -> ()\n    let gone = 2\n    write(px@move, gone@ref, t)\n" +
            "func caller(keep: ref/i32) -> i32\n    var c = Rh<ref{keep}/i32>.init(keep)\n    leak(P<uniq{keep}/i32>.init(c@uniq), keep)\n    return c.r@follow\n" +
            "public func main() => ()\n";
        Assert.Equal(
            ["UnsatisfiedOriginRelation_Kd gone@ref"],
            DiagnosticCorpus.Check(source).Diagnostics.Select(static x => $"{x.Code} {source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}").Order(StringComparer.Ordinal));
    }

    // SPEC 15.3.5, Input premises (the owner's O-795 (D''), O-796, O-797; G2213): a premise `L outlives R` that a stored Function Type's
    // or Closure's input supplies to its body is a covariant occurrence of L and a contravariant one of R in that signature, an equality
    // both ways: S's r, a slot below a per-call layer (pc), meets on L, nested signatures, a conditional pair layer (one variance per
    // declaration), a Closure's signature, a Type parameter as L (gen, c-u, ann), declared relations and equalities of an input's Type
    // (dcl, eq) and a Reader instance written inside the input (r3) turn invariant (I rows, accepted before G2213); R, a meet on R, and a
    // contravariant end stay contravariant (V). A premise a Type argument of the declaration guarantees at its instance's formation (an
    // original pair's own layer, a premise inside an argument: rdx, r4, rd-dcl, sink-nest) and one proven from no premises (`a outlives a`,
    // `static outlives o`) contribute none (O-797). A written Function Type fit keeps SPEC 3.8's comparison (cmp-v), a named function's own
    // signature has no Function Type part (own-v), and a Reader instance's formation proves its argument's premise (rdx-wf-i, r4-wf-i). A
    // Field condition (form) is an input premise once its declaration publishes it (O-757 C1, PLAN G2138: form-i is rejected). A Closure
    // Type's instantiation Origin (clo) and a held slot of a Type-held definition's Closure, an Origin (held) or a Type (heldg), take the
    // same occurrences, in an owner instance of a conditional pair layer too (pairh: one variance per declaration). Further sources of a
    // premise: a held Function Type's fixed Origin, its result's included (hfnr), a Slice layer (slice), the one direction of an equality
    // with `static` that no rule proves (eq-static) and a clause of a Type declared later (dcl-order). A meet as L is one premise per
    // operand (SPEC 15.3.6): `(r and q) outlives r` is `q outlives r`, so r stays contravariant and q is invariant, whether the input's
    // layer (meet-self), a clause between the two (dcl-v, dcl-i: a is r, b is q) or an equality (meet-eq) states it, and in a Closure
    // Type's signature (clo-meet). A chain of layers relates each stored Origin to the next layer's (chain), through a `static` layer too,
    // and a pair's target to the layer above the pair's own (pown).
    [Theory]
    [InlineData(OwnerS + "{r: static, o: eO, a: eA}\n    return s@move", "UnprovenOriginRelation_Kd 5:12")] // s-r-i
    [InlineData(OwnerS + "{r: eR, o: eO, a: eA}\n    return s@move", "")] // s-r-v
    [InlineData(OwnerS + "{r: eR, o: eO, a: static}\n    return s@move", "")] // s-a-v
    [InlineData(PremiseC + "func f<s/T>(t: ref/i32, b: ref/i32, h1: C<s/T>{origin e}, w: Option<(s{b}/T) -> i32>) -> i32\n    s is owner or ref\n    origin b outlives e\n    origin t outlives b\n    var h: C<s/T>{origin x} = h1@move\n    let d = func [h@move] () -> i32\n        let q: Option<s{x}/ref{t}/i32> = .None\n        return 0\n    return 0", "")] // c-line9-v
    [InlineData(PremiseC + "func widen(p: ref/i32, s: C<ref{p}/i32>{origin e}) -> C<ref{static}/i32>{e}\n    return s@move", "UnprovenOriginRelation_Kd 6:12")] // c-u-i
    [InlineData(PremiseC + "func widen(p: ref/i32, s: C<ref{p}/i32>) -> C<ref{p}/i32>{static}\n    return s@move", "")] // c-u-v
    [InlineData("struct V<T>\n    let call: (ref/T) -> i32\nfunc widen(p: ref/i32, s: V<ref{p}/i32>) -> V<ref{static}/i32>\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // gen-i
    [InlineData("struct V<T>\n    let call: (ref/T) -> i32\nfunc keep(p: ref/i32, s: V<ref{p}/i32>) -> V<ref{p}/i32>\n    return s@move", "")] // gen-v
    [InlineData("struct V2 {origin a}\n    let call: (ref/ref{a}/i32) -> i32\nfunc widen(s: V2) -> V2{static}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // pc-i
    [InlineData("struct M {origin r, origin q, origin o}\n    let call: (ref{o}/ref{r and q}/i32) -> i32\nfunc widen(s: M{r: origin eR, o: origin eO}) -> M{r: eR, q: static, o: eO}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // meet-i
    [InlineData("struct M2 {origin r, origin o, origin p}\n    let call: (ref{o and p}/ref{r}/i32) -> i32\nfunc widen(s: M2{r: origin eR, o: origin eO}) -> M2{r: eR, o: eO, p: static}\n    return s@move", "")] // meet-v
    [InlineData(PremiseMS + "{r: static, q: eQ}\n    return s@move", "")] // meet-self
    [InlineData(PremiseMS + "{r: eR, q: static}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // meet-self-i
    [InlineData(PremiseD2 + PremiseME + "{r: static, q: eQ}\n    return s@move", "")] // meet-eq-v
    [InlineData(PremiseD2 + PremiseME + "{r: eR, q: static}\n    return s@move", "UnprovenOriginRelation_Kd 8:12")] // meet-eq-i
    [InlineData(PremiseN + "func widen(s: N{r: origin eR, o: origin eO}, q: ref/i32) -> N{r: q, o: eO}\n    origin eR outlives q\n    return s@move", "UnprovenOriginRelation_Kd 5:12")] // nest-i
    [InlineData(PremiseN + "func widen(s: N{r: origin eR, o: origin eO}, q: ref/i32) -> N{r: eR, o: q}\n    origin eO outlives q\n    return s@move", "")] // nest-v
    [InlineData(PremiseP + "{r: static, o: eO}\n    return s@move", "UnprovenOriginRelation_Kd 5:12")] // pair-i
    [InlineData(PremiseP + "{r: eR, o: static}\n    return s@move", "")] // pair-v
    [InlineData("struct HookP {origin r, origin o}\n    let call: (ref{o}/ref{r}/i32) -> i32\nfunc widen(s: HookP{o: origin e}) -> HookP{r: static, o: e}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // hookp-i
    [InlineData("struct Callback {origin input}\n    let call: (ref{input}/i32) -> i32\nfunc widen(s: Callback) -> Callback{static}\n    return s@move", "")] // cb-v
    [InlineData(PremiseD + PremiseE + PremiseEFit + "{a: eA, b: static}\n    return s@move", "UnprovenOriginRelation_Kd 8:12")] // dcl-i
    [InlineData(PremiseD + PremiseE + PremiseEFit + "{a: static, b: eB}\n    return s@move", "")] // dcl-v
    [InlineData(PremiseE + PremiseD + PremiseEFit + "{a: eA, b: static}\n    return s@move", "UnprovenOriginRelation_Kd 8:12")] // dcl-order-i
    [InlineData(PremiseD2 + "struct E2 {origin a, origin b}\n    let call: (D2{x: a, y: b}) -> i32\nfunc widen(s: E2{b: origin e}) -> E2{a: static, b: e}\n    return s@move", "UnprovenOriginRelation_Kd 8:12")] // eq-i
    [InlineData(PremiseD2 + "struct ES {origin a}\n    let call: (D2{x: a, y: static}) -> i32\nfunc widen(s: ES) -> ES{static}\n    return s@move", "UnprovenOriginRelation_Kd 8:12")] // eq-static-i
    [InlineData(DeclaredOriginSlotTest.Reader + PremiseR3 + "func widen(s: R3{r: origin eR, o: origin eO}, q: ref/i32) -> R3{r: eR, o: q}\n    origin eO outlives q\n    return s@move", "UnprovenOriginRelation_Kd 7:12")] // r3-i
    [InlineData(DeclaredOriginSlotTest.Reader + PremiseR3 + "func widen(s: R3{r: origin eR, o: origin eO}, q: ref/i32) -> R3{r: q, o: eO}\n    origin eR outlives q\n    return s@move", "")] // r3-v
    [InlineData(PremiseAN + "func widen(p: ref/i32, q: ref/i32, s: AN<ref{q}/ref{p}/i32>{origin e}) -> AN<ref{q}/ref{static}/i32>{e}\n    return s@move", "UnprovenOriginRelation_Kd 5:12")] // ann-i
    [InlineData(PremiseAN + "func widen(p: ref/i32, s: AN<ref{p}/i32>) -> AN<ref{p}/i32>{static}\n    return s@move", "")] // ann-v
    [InlineData(PremiseOF + "{r: static, o: eO}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // opt-i
    [InlineData(PremiseOF + "{r: eR, o: static}\n    return s@move", "")] // opt-v
    [InlineData(PremiseHF + "func widen(s: HF{o: origin e}) -> HF{x: static, o: e}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // hfn-i
    [InlineData(PremiseHF + "func shorten(s: HF{x: origin eX, o: origin eO}, q: ref/i32) -> HF{x: q, o: eO}\n    origin eX outlives q\n    return s@move", "")] // hfn-v
    [InlineData("struct HR {origin x, origin o}\n    let call: (ref{o}/((ref/i32) -> ref{x}/i32)) -> ()\nfunc widen(s: HR{o: origin e}) -> HR{x: static, o: e}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // hfnr-i
    [InlineData("struct SLI {origin r, origin o}\n    let call: (Slice<ref{r}/i32>{o}) -> i32\nfunc widen(s: SLI{o: origin e}) -> SLI{r: static, o: e}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // slice-i
    [InlineData("struct SL {origin o}\n    let call: (ref{o}/ref{static}/i32) -> i32\nfunc widen(s: SL) -> SL{static}\n    return s@move", "")] // stat-v
    [InlineData("struct SA {origin a}\n    let call: (ref{a}/ref{a}/i32) -> i32\nfunc widen(s: SA) -> SA{static}\n    return s@move", "")] // self-a
    [InlineData(DeclaredOriginSlotTest.Reader + "func widen(r: ref/i32, o: ref/i32, s: Reader<ref{o}/ref{r}/i32>) -> Reader<ref{o}/ref{static}/i32>\n    return s@move", "")] // rdx-v
    [InlineData(DeclaredOriginSlotTest.Reader + "func make(p: ref/i32, q: ref/i32) -> i32\n    let z: Option<Reader<ref{q}/ref{p}/i32>> = .None\n    return 0", "UnprovenOriginRelation_Kd 4:26")] // rdx-wf-i
    [InlineData(DeclaredOriginSlotTest.Reader + "struct R4<U>\n    let call: (Reader<U>) -> i32\nfunc shorten(r: ref/i32, o: ref/i32, q: ref/i32, s: R4<ref{o}/ref{r}/i32>) -> R4<ref{q}/ref{r}/i32>\n    origin o outlives q\n    return s@move", "")] // r4-v
    [InlineData(DeclaredOriginSlotTest.Reader + "struct R4<U>\n    let call: (Reader<U>) -> i32\nfunc make(p: ref/i32, q: ref/i32) -> i32\n    let z: Option<R4<ref{q}/ref{p}/i32>> = .None\n    return 0", "UnprovenOriginRelation_Kd 6:22")] // r4-wf-i
    [InlineData(DeclaredOriginSlotTest.Reader + PremiseD + "func widen(s: Reader<D{x: origin k}>) -> Reader<D{x: k, y: static}>\n    return s@move", "")] // rd-dcl
    [InlineData("struct Sink<s/T>\n    s is ref\n    let call: (s/T) -> i32\nstruct F4 {origin r, origin o}\n    origin r outlives o\n    let sink: Sink<ref{o}/ref{r}/i32>\nfunc widen(s: F4{o: origin e}) -> F4{r: static, o: e}\n    return s@move", "")] // sink-nest-v
    [InlineData(PremiseR + "{a: static, c: eC}\n    return s@move", "UnprovenOriginRelation_Kd 6:12")] // form-i
    [InlineData(PremiseR + "{a: eA, c: static}\n    return s@move", "")] // form-v
    [InlineData("func f(r: ref/i32, o: ref/i32, g: (ref{o}/ref{r}/i32) -> i32) -> i32\n    origin r outlives o\n    let h: (ref{o}/ref{static}/i32) -> i32 = g@move\n    return 0", "")] // cmp-v
    [InlineData("func g(x: ref{origin o}/ref{origin r}/i32) -> ref{o}/i32\n    return x@follow\nfunc use(p: ref/i32) -> i32\n    let pp = p@ref\n    let y = g(pp)\n    return y@follow", "")] // own-v
    [InlineData("func use(p: ref/i32, q: ref/i32) -> i32\n    let outer = func (x: ref/i32) => func [] (y: ref/ref{x}/i32) -> i32 => 0\n    var k = outer(p)\n    k = outer(q)\n    return 0", "UnprovenOriginRelation_Kd 3:13")] // clo-i
    [InlineData("func use(p: ref/i32, q: ref/i32) -> i32\n    let outer = func (x: ref/i32) => func [] (y: ref/ref{x}/i32) -> i32 => 0\n    var k = outer(p)\n    k = outer(p)\n    return 0", "")] // clo-v
    [InlineData("func use(p: ref/i32, q: ref/i32, s: ref/i32) -> i32\n    let outer = func (x: ref/i32, z: ref/i32) => func [] (y: ref{x}/ref{x and z}/i32) -> i32 => 0\n    var k = outer(p, q)\n    k = outer(s, q)\n    return 0", "")] // clo-meet-v
    [InlineData("func use(p: ref/i32, q: ref/i32, s: ref/i32) -> i32\n    let outer = func (x: ref/i32, z: ref/i32) => func [] (y: ref{x}/ref{x and z}/i32) -> i32 => 0\n    var k = outer(p, q)\n    k = outer(p, s)\n    return 0", "UnprovenOriginRelation_Kd 3:13")] // clo-meet-i
    [InlineData("func use(p: ref/i32, q: ref/i32) -> i32\n    let outer = func (x: ref/i32) => func [] () => func [] (y: ref/ref{x}/i32) -> i32 => 0\n    var k = outer(p)\n    k = outer(p)\n    return 0", "")] // clo2-v
    [InlineData("func use(p: ref/i32, q: ref/i32) -> i32\n    let outer = func (x: ref/i32) => func [] () => func [] (y: ref/ref{x}/i32) -> i32 => 0\n    var k = outer(p)\n    k = outer(q)\n    return 0", "UnprovenOriginRelation_Kd 3:13")] // clo2-i
    [InlineData("func use(p: ref/i32, q: ref/i32, s: ref/i32) -> i32\n    let outer = func (x: ref/i32, z: ref/i32) => func [] () => func [] (y: ref{x}/ref{x and z}/i32) -> i32 => 0\n    var k = outer(p, q)\n    k = outer(s, q)\n    return 0", "")] // clo2m-v
    [InlineData("func use(p: ref/i32, q: ref/i32, s: ref/i32) -> i32\n    let outer = func (x: ref/i32, z: ref/i32) => func [] () => func [] (y: ref{x}/ref{x and z}/i32) -> i32 => 0\n    var k = outer(p, q)\n    k = outer(p, s)\n    return 0", "UnprovenOriginRelation_Kd 3:13")] // clo2m-i
    [InlineData("func use(p: ref/i32, q: ref/i32) -> i32\n    let outer = func (x: ref/i32) => func [] () => func [] (y: ref{x}/i32) -> Option<ref{x}/i32> => .None\n    var k = outer(p)\n    k = outer(q)\n    return 0", "UnprovenOriginRelation_Kd 3:13")] // m-clomix-i
    [InlineData("func use(p: ref/i32, q: ref/i32) -> i32\n    let outer = func (x: ref/i32) => func [] () => func [] () -> Option<ref{x}/i32> => .None\n    var k = outer(p)\n    k = outer(q)\n    return 0", "")] // m-clocov-v
    [InlineData("func use<s/T>(c: bool, p: ref/i32, q: ref/i32, t: s/T) -> i32\n    s is ref or uniq\n    let outer = func (x: ref/i32) => func [] () -> Option<s{x}/ref{x}/i32> => .None\n    let k = if c => outer(p) else => outer(p)\n    return 0", "")] // nb-v
    [InlineData("func use<s/T>(c: bool, p: ref/i32, q: ref/i32, t: s/T) -> i32\n    s is ref or uniq\n    let outer = func (x: ref/i32) => func [] () -> Option<s{x}/ref{x}/i32> => .None\n    let k = if c => outer(p) else => outer(q)\n    return 0", "UnprovenOriginRelation_Kd 4:13 | UnprovenOriginRelation_Kd 4:13")] // nb-i
    [InlineData("func use<s/T>(c: bool, p: ref/i32, q: ref/i32, t: s/T) -> i32\n    s is ref\n    let outer = func (x: ref/i32) => func [] () -> Option<s{x}/ref{x}/i32> => .None\n    let k = if c => outer(p) else => outer(q)\n    return 0", "")] // nb-cov-v
    [InlineData("struct HookP {origin r, origin o}\n    public let call: (ref{o}/ref{r}/i32) -> i32\nfunc pick(s: ref/HookP{o: origin e}, t: ref/HookP{o: e}) -> i32\n    var c = s@follow.call@ref\n    c = t@follow.call@ref\n    return 0", "UnprovenOriginContract_Kd 5:9")] // held-i
    [InlineData("struct HookP {origin r, origin o}\n    public let call: (ref{o}/ref{r}/i32) -> i32\nfunc pick(s: ref/HookP{r: origin eR, o: origin eO}, t: ref/HookP{r: eR, o: eO}) -> i32\n    var c = s@follow.call@ref\n    c = t@follow.call@ref\n    return 0", "")] // held-v
    [InlineData("struct HG<T> {origin r}\n    public let call: (ref/ref{r}/T) -> i32\nfunc pick(p: ref/i32, q: ref/i32, s: ref/HG<ref{p}/i32>{origin e}, t: ref/HG<ref{q}/i32>{e}) -> i32\n    var c = s@follow.call@ref\n    c = t@follow.call@ref\n    return 0", "UnprovenOriginContract_Kd 5:9")] // heldg-i
    [InlineData("struct HG<T> {origin r}\n    public let call: (ref/ref{r}/T) -> i32\nfunc pick(p: ref/i32, q: ref/i32, s: ref/HG<ref{p}/i32>{origin e}, t: ref/HG<ref{q}/i32>{e}) -> i32\n    origin p == q\n    var c = s@follow.call@ref\n    c = t@follow.call@ref\n    return 0", "")] // heldg-v
    [InlineData("struct L3 {origin r, origin q, origin o}\n    let call: (ref{o}/ref{q}/ref{r}/i32) -> i32\nfunc widen(s: L3{q: origin eQ, o: origin eO}) -> L3{r: static, q: eQ, o: eO}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // chain-r-i
    [InlineData("struct L3 {origin r, origin q, origin o}\n    let call: (ref{o}/ref{q}/ref{r}/i32) -> i32\nfunc widen(s: L3{r: origin eR, o: origin eO}) -> L3{r: eR, q: static, o: eO}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // chain-q-i
    [InlineData("struct L3 {origin r, origin q, origin o}\n    let call: (ref{o}/ref{q}/ref{r}/i32) -> i32\nfunc widen(s: L3{r: origin eR, q: origin eQ}) -> L3{r: eR, q: eQ, o: static}\n    return s@move", "")] // chain-o-v
    [InlineData("struct LS {origin r, origin o}\n    let call: (ref{o}/ref{static}/ref{r}/i32) -> i32\nfunc widen(s: LS{o: origin e}) -> LS{r: static, o: e}\n    return s@move", "UnprovenOriginRelation_Kd 4:12")] // chain-static-i
    [InlineData("struct L<s/T> {origin o}\n    s is ref\n    let call: (ref{o}/(s/T)) -> i32\nfunc keep(p: ref/i32, s1: L<ref{p}/ref{p}/i32>{origin e}) -> L<ref{p}/ref{static}/i32>{e}\n    return s1@move", "UnprovenOriginRelation_Kd 5:12")] // pown-i
    [InlineData("struct L<s/T> {origin o}\n    s is ref\n    let call: (ref{o}/(s/T)) -> i32\nfunc keep(p: ref/i32, s1: L<ref{p}/ref{p}/i32>{origin e}) -> L<ref{p}/ref{p}/i32>{e}\n    return s1@move", "")] // pown-v
    public void AnInputPremiseIsAnOccurrenceOfItsEnds(string declarations, string records)
        => Assert.Equal(
            records,
            string.Join(" | ", DiagnosticCorpus.LocatedRecords(declarations + "\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));

    // SPEC 15.3.5, Virtual slots (the owner's O-839 (A); PLAN G2278): a struct's variance counts each virtual slot it declares as a stored
    // Function Type of the original's signature without its receiver (sink, slot, self: a non-receiver objref/Self; receiver, per-call,
    // give stay covariant), with the premises its body is given: its result's well-formedness (result), its clauses (clause, an equality
    // both ways), and what its Constraints name (constraint, identity; PLAN G3447): one that names an Origin which a call chooses fixes each Type
    // parameter and Origin in it, below a projection and in its arguments too, in both directions (contravariant), one that names none fixes none
    // (static, longer, no Origin, its own, owned), and so its Block's (block condition); the struct's own never counts (struct constraint). What
    // the second kind keeps: AVirtualsConstraintKeepsPerCallOrigins. A virtual in a conditional Block counts (block); an inherited slot counts through the base, once or twice (inherited);
    // an override adds no occurrence (override). The domain of an associated Type that its signature applies is a relation of it as a clause is
    // (domain; 8.5.4, Q-1606), whatever the application resolves to at an instance (domain, met). A premise that a use in its body supplies to
    // its scope is no Constraint of it (body's use; Q-1606). A virtual slot is no storage for Phantom status (Phantom Origins' last sentence): a Phantom
    // Origin slot or an unstored T keeps its invariance (phantom, unstored: no gain), while a slot a stored signature reaches takes the
    // virtual's occurrences (signature), as a slot stored in a pair's borrow case alone does at an owner instance (pair). A nested Type
    // invariant in T makes T invariant (marker); an input Function Type reverses twice (function input). A virtual whose declaration failed
    // declares no slot (failed: its own generic parameter, not public; 6.4.1, 23.1.2), while an admitted one counts whatever else of it
    // fails (incomplete: an unresolved input; body).
    [Theory]
    [InlineData("sink", VStoredT + "    public virtual func accept(self: objref/Self, value: T) -> () => ()\n" + VShortenT, "UnprovenOriginRelation_Kd 5:78")]
    [InlineData("give", VStoredT + VGiveT + VShortenT, "")]
    [InlineData("slot", VStoredA + "    public virtual func keep(self: objref/Self, e: ref{a}/i32) -> i32 => 0\n" + VShortenA, "UnprovenOriginRelation_Kd 5:60")]
    [InlineData("per-call", VStoredA + "    public virtual func pass(self: objref/Self, e: ref{origin q}/i32) -> Option<ref{q}/i32> => .Some(e)\n" + VShortenA, "")]
    [InlineData("self", VStoredA + "    public virtual func steal(self: objref/Self, other: objref/Self) -> i32 => 0\n" + VShortenA, "UnprovenOriginRelation_Kd 5:60")]
    [InlineData("receiver", VStoredA + "    public virtual func first(self: objref/Self) -> i32 => 0\n" + VShortenA, "")]
    [InlineData("clause", VStoredA + "    public virtual func pick(self: objref/Self, e: ref{origin b}/i32) -> Option<ref{b}/i32>\n        origin a outlives b\n        return .None\n" + VShortenA, "")]
    [InlineData("clause, shorter", VStoredA + "    public virtual func pick(self: objref/Self, e: ref{origin b}/i32) -> i32\n        origin b outlives a\n        return 0\n" + VShortenA, "UnprovenOriginRelation_Kd 7:60")]
    [InlineData("equality", VStoredA + "    public virtual func pick(self: objref/Self, e: ref{origin b}/i32) -> i32\n        origin b == a\n        return 0\n" + VShortenA, "UnprovenOriginRelation_Kd 7:60")]
    [InlineData("domain", VDomain + "    public virtual func pick(self: objref/Self, x: ref{origin b}/i32, e: Option<X.(KV).View{a, b}>) -> i32 => 0\n" + VShortenX, "")]
    [InlineData("domain, shorter", VDomain + "    public virtual func pick(self: objref/Self, x: ref{origin b}/i32, e: Option<X.(KV).View{b, a}>) -> i32 => 0\n" + VShortenX, "UnprovenOriginRelation_Kd 18:12")]
    [InlineData("domain, result", VDomain + "    public virtual func pick(self: objref/Self, x: ref{origin b}/i32) -> Option<X.(KV).View{b, a}> => .None\n" + VShortenX, "UnprovenOriginRelation_Kd 18:12")]
    [InlineData("domain, met", VDomain + "    public virtual func pick(self: objref/Self, x: ref{origin b}/i32, e: Option<X.(KV).View{b, a}>) -> i32 => 0\n" + VMeet + "    n = 2\n    see(o@objref)", "ComparisonLoanConflict_Kd 25:5")]
    [InlineData("domain, met before", VDomain + "    public virtual func pick(self: objref/Self, x: ref{origin b}/i32, e: Option<X.(KV).View{b, a}>) -> i32 => 0\n" + VMeet + "    see(o@objref)\n    gone(o@move)\n    n = 2", "")]
    [InlineData("domain, met by none", VDomain + "    public virtual func pick(self: objref/Self, x: ref{origin b}/i32, e: Option<i32>) -> i32 => 0\n" + VMeet + "    n = 2\n    see(o@objref)", "")]
    [InlineData("body's use", VSupply, "")]
    [InlineData("result", VStoredA + "    public virtual func pick(self: objref/Self, e: ref{origin b}/i32) -> Option<ref{b}/ref{a}/i32> => .None\n" + VShortenA, "")]
    [InlineData("result, shorter", VStoredA + "    public virtual func pick(self: objref/Self, e: ref{origin b}/i32) -> Option<ref{a}/ref{b}/i32> => .None\n" + VShortenA, "UnprovenOriginRelation_Kd 5:60")]
    [InlineData("constraint", VContractC + VStoredT + "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n        T is C<ref{e}/i32>\n        return 0\n" + VShortenW, "UnprovenOriginRelation_Kd 15:66")]
    [InlineData("constraint, static", VContractC + VStoredT + "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n        T is C<ref{static}/i32>\n        return 0\n" + VShortenW, "")]
    [InlineData("constraint, longer", VContractC + VStoredTU + "    public virtual func see(self: objref/Self) -> i32\n        T is C<U>\n        return 0\n" + VLengthenTU, "")]
    [InlineData("constraint, no Origin", VContractC + VStoredTU + "    public virtual func see(self: objref/Self) -> i32\n        T is C<i32>\n        return 0\n" + VLengthenTU, "")]
    [InlineData("constraint, contravariant", VContractQ + VSignatureT + "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n        T is C<ref{e}/i32>\n        return 0\nfunc f(h: objref/S<Q{static}>) -> objref/S<Q{origin w}> => h", "UnprovenOriginRelation_Kd 14:60")]
    [InlineData("constraint, contravariant, lengthened", VContractQ + VSignatureT + "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n        T is C<ref{e}/i32>\n        return 0\nfunc f(h: objref/S<Q{origin w}>) -> objref/S<Q{static}> => h", "UnprovenOriginRelation_Kd 14:60")]
    [InlineData("constraint, contravariant, static", VContractQ + VSignatureT + "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n        T is C<ref{static}/i32>\n        return 0\nfunc f(h: objref/S<Q{static}>) -> objref/S<Q{origin w}> => h", "")]
    [InlineData("identity", VNext + "ref{s}/i32" + VNextEnd + VStoredT + VKeepE + "        T.(K).Next is ref{e}/i32\n        return 0\n" + VShortenW, "UnprovenOriginRelation_Kd 15:66")]
    [InlineData("identity, no Origin", VNext + "i32" + VNextEnd + VStoredT + VKeepE + "        T.(K).Next is i32\n        return 0\n" + VShortenW, "")]
    [InlineData("identity, its own", VNext + "ref{s}/i32" + VNextEnd + "open struct Base<T, U>\n    public let t: Option<T>\n    public let u: Option<U>\n    public init()\n        self.t = .None\n        self.u = .None\n    public virtual func see(self: objref/Self) -> i32\n        T is K\n        T.(K).Next is U\n        return 0\nfunc f(h: objref/Base<W{static}, ref{static}/i32>) -> objref/Base<W{origin w}, ref{w}/i32> => h", "")]
    [InlineData("identity, supplied", VNext + "ref{s}/i32\n    Self is K1<ref{s}/i32, Self>" + VNextEnd + "contract K1<E, F>\n    F is K\n    F.(K).Next is E\n" + VStoredT + VKeepE + "        T is K1<ref{e}/i32, T>\n        return 0\n" + VShortenW, "UnprovenOriginRelation_Kd 19:66")]
    [InlineData("identity, an argument", VContractV + "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n        T is V\n        T.(V).View{a} is ref{e}/i32\n        return 0\n" + VShortenV, "UnprovenOriginRelation_Kd 16:70")]
    [InlineData("identity, longer", VContractV + "    public virtual func keep(self: objref/Self, x: ref{origin e}/i32) -> i32\n        T is V\n        T.(V).View{e} is ref{a}/i32\n        return 0\n" + VShortenV, "UnprovenOriginRelation_Kd 16:70")]
    [InlineData("constraint, a projection", VNext + "N{s}" + VNextEnd + "contract C<E>\n    associate Item\nstruct N {origin s}\n    Self is C<ref{s}/i32>\n    associate C<ref{s}/i32>.Item is i32\n    public let p: Option<ref{s}/i32>\n" + VStoredT + VKeepE + "        T.(K).Next is C<ref{e}/i32>\n        return 0\n" + VShortenW, "UnprovenOriginRelation_Kd 21:66")]
    [InlineData("struct constraint", VContractC + "open struct Base<T> {origin a}\n    T is C<ref{a}/i32>\n    public let t: Option<T>\n    public let q: Option<ref{a}/i32>\n    public init()\n        self.t = .None\n        self.q = .None\n    public virtual func see(self: objref/Self) -> i32 => 0\nfunc f(h: objref/Base<W{static}>{static}) -> objref/Base<W{w}>{origin w} => h", "")]
    [InlineData("block condition", VContractC + "contract Mk\nopen struct Base<T> {origin a}\n    public let t: Option<T>\n    public let q: Option<ref{a}/i32>\n    public init()\n        self.t = .None\n        self.q = .None\n    Self is Mk when T is C<ref{a}/i32>\n        public virtual func see(self: objref/Self) -> i32 => 0\nfunc f(h: objref/Base<W{static}>{static}) -> objref/Base<W{w}>{origin w} => h", "")]
    [InlineData("owned", VSignatureT + "    public virtual func g(self: objref/Self) -> i32\n        T is Owned\n        return 0\n" + VLengthenS, "")]
    [InlineData("owned, refined", "contract K: Owned\n" + VSignatureT + "    public virtual func g(self: objref/Self) -> i32\n        T is K\n        return 0\n" + VLengthenS, "")]
    [InlineData("no constraint", VSignatureT + "    public virtual func g(self: objref/Self) -> i32 => 0\n" + VLengthenS, "")]
    [InlineData("block", "contract Mk\n" + VStoredT + "    Self is Mk when T is Copy\n    " + VKeepT + VShortenT, "UnprovenOriginRelation_Kd 7:78")]
    [InlineData("inherited", VStoredT + VKeepT + "open struct M0<T>: Base<T>\n    public init() => ()\nfunc f(h: objref/M0<ref{static}/i32>) -> objref/M0<ref{origin w}/i32> => h", "UnprovenOriginRelation_Kd 7:74")]
    [InlineData("inherited twice", VStoredT + VKeepT + "open struct M0<T>: Base<T>\n    public init() => ()\nopen struct M1<T>: M0<T>\n    public init() => ()\nfunc f(h: objref/M1<ref{static}/i32>) -> objref/M1<ref{origin w}/i32> => h", "UnprovenOriginRelation_Kd 9:74")]
    [InlineData("inherited, given", VStoredT + VGiveT + "open struct M0<T>: Base<T>\n    public init() => ()\nfunc f(h: objref/M0<ref{static}/i32>) -> objref/M0<ref{origin w}/i32> => h", "")]
    [InlineData("override", VStoredT + VKeepT + "open struct D2<X>: Base<X>\n    X is Copy\n    public let x: Option<X>\n    public init() => self.x = .None\n    override func keep(self: objref/Self, e: X) -> i32 => 0\nfunc f(h: objref/D2<ref{static}/i32>) -> objref/D2<ref{origin w}/i32> => h", "UnprovenOriginRelation_Kd 10:74")]
    [InlineData("override, given", VStoredT + VGiveT + "open struct D2<X>: Base<X>\n    X is Copy\n    public let x: Option<X>\n    public init() => self.x = .None\n    override func give(self: objref/Self) -> Option<X> => self.x\nfunc f(h: objref/D2<ref{static}/i32>) -> objref/D2<ref{origin w}/i32> => h", "")]
    [InlineData("phantom", VMarker + "open struct P<T> {origin a}\n    public let t: Option<T>\n    public let m: Marker<ref{a}/i32>\n    public init()\n        self.t = .None\n        self.m = Marker<ref{a}/i32>.init()\n    public virtual func see(self: objref/Self, x: ref{a}/i32) -> i32 => 0\nfunc lengthen(h: objref/P<i32>{origin w}) -> objref/P<i32>{static} => h", "UnprovenOriginRelation_Kd 11:71")]
    [InlineData("unstored", "open struct Sink<T>\n    public init() => ()\n    public virtual func put(self: objref/Self, e: T) -> i32 => 7\nfunc f(h: objref/Sink<ref{origin w}/i32>) -> objref/Sink<ref{static}/i32> => h", "UnprovenOriginRelation_Kd 4:78")]
    [InlineData("unstored, given", "open struct Source<T>\n    public init() => ()\n    public virtual func next(self: objref/Self) -> Option<T> => .None\nfunc f(h: objref/Source<ref{static}/i32>) -> objref/Source<ref{origin w}/i32> => h", "UnprovenOriginRelation_Kd 4:82")]
    [InlineData("signature", "open struct Cb {origin input}\n    public let call: Option<(ref{input}/i32) -> i32>\n    public init() => self.call = .None\n    public virtual func give(self: objref/Self) -> Option<ref{input}/i32> => .None\nfunc lengthen(h: objref/Cb{origin w}) -> objref/Cb{static} => h", "UnprovenOriginRelation_Kd 5:63")]
    [InlineData("signature, alone", "open struct Cb {origin input}\n    public let call: Option<(ref{input}/i32) -> i32>\n    public init() => self.call = .None\nfunc lengthen(h: objref/Cb{origin w}) -> objref/Cb{static} => h", "")]
    [InlineData("signature, a Type", VSignatureT + "    public virtual func peek(self: objref/Self) -> Option<T> => .None\n" + VLengthenS, "UnprovenOriginRelation_Kd 5:79")]
    [InlineData("marker", VMarker + VStoredT + "    public virtual func see(self: objref/Self, m: Marker<T>) -> i32 => 0\n" + VShortenT, "UnprovenOriginRelation_Kd 8:78")]
    [InlineData("pair", VPairH + "    public virtual func keep(self: objref/Self, e: ref{a}/i32) -> i32 => 0\n" + VShortenH, "UnprovenOriginRelation_Kd 6:64")]
    [InlineData("pair, clause", VPairH + "    public virtual func keep(self: objref/Self, e: ref{origin b}/i32) -> i32\n        origin b == a\n        return 0\n" + VShortenH, "UnprovenOriginRelation_Kd 8:64")]
    [InlineData("pair, given", VPairH + "    public virtual func give(self: objref/Self) -> Option<ref{a}/i32> => .None\n" + VShortenH, "")]
    [InlineData("function input", VStoredT + "    public virtual func each(self: objref/Self, f: (T) -> i32) -> i32 => 0\n" + VShortenT, "")]
    [InlineData("failed, generic", VStoredT + "    public virtual func keep<U>(self: objref/Self, e: T, u: U) -> i32 => 0\n" + VShortenT, "InvalidVirtualDeclaration_Kd 4:12")]
    [InlineData("failed, not public", VStoredT + "    virtual func keep(self: objref/Self, e: T) -> i32 => 0\n" + VShortenT, "InvalidVirtualDeclaration_Kd 4:5")]
    [InlineData("incomplete", VStoredT + "    public virtual func keep(self: objref/Self, e: T, n: Nope) -> i32 => 0\n" + VShortenT, "UnresolvedBinding_Kd 4:58 | UnprovenOriginRelation_Kd 5:78")]
    [InlineData("body", VStoredT + "    public virtual func keep(self: objref/Self, e: T) -> i32 => missing\n" + VShortenT, "UnresolvedBinding_Kd 4:65 | UnprovenOriginRelation_Kd 5:78")]
    public void AStructsVarianceCountsItsVirtualSlots(string row, string declarations, string records)
    {
        Assert.NotEmpty(row);
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(declarations + "\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));
    }

    // SPEC 15.3.5, Virtual slots, 15.3.4 (PLAN G3447; `g3443`): a Constraint of a virtual that names an Origin which each call chooses, written, omitted
    // (omitted) or through a set that a clause ties to one (set), fixes every Type parameter and Origin that it names, at any depth (bound, projection),
    // with Self written out (Self), an enclosing declaration's included (enclosing), also where the rest stands in a conditional Block's condition
    // (Block). `kept`, its valid half, changes what the Constraint does not name, or nothing; a set that no clause ties fixes none (set,
    // its own), nor does a set of the Block, which holds for every choice (set, a Block's).
    [Theory]
    [InlineData("Type", VNamed + VKeepX + "        T is C<ref{e}/i32, i32>\n        return 0\n", VBoth, VTypeW, VOriginW)]
    [InlineData("Origin", VNamed + VKeepX + "        T is C<ref{e}/i32, ref{b}/i32>\n        return 0\n", VBoth, VOriginW, VBoth)]
    [InlineData("omitted", VNamed + "    public virtual func keep(self: objref/Self, x: ref/i32) -> i32\n        T is C<ref{x}/i32, i32>\n        return 0\n", VBoth, VTypeW, VOriginW)]
    [InlineData("bound", VNamed + VKeepX + "        T is C<ref{b}/ref{e}/i32, i32>\n        return 0\n", VBoth, VOriginW, VBoth)]
    [InlineData("projection", VNamed + VKeepX + "        T is V\n        T.(V).View{e} is M1\n        return 0\n", VBoth, VTypeW, VOriginW)]
    [InlineData("Self", VNamed + VKeepX + "        T is V\n        T.(V).View{e} is Self\n        return 0\n", VBoth, VOriginW, VBoth)]
    [InlineData("Block", VNamed + "    Self is Mk when T is V\n    " + VKeepX + "            T.(V).View{e} is M1\n            return 0\n", VBoth, VTypeW, VOriginW)]
    [InlineData("set", VNamed + VKeepX + "        T is W{e}\n        return 0\n", VBothSet, VSetW, VBothSet)]
    [InlineData("set, longer", VNamed + VKeepX + "        origin e outlives k\n        T is W{origin k}\n        return 0\n", VBothSet, VSetW, VBothSet)]
    [InlineData("set, a Block's", VNamed + "    Self is Mk when T is W{origin k}\n    " + VKeepX + "            origin k == e\n            return 0\n", VBothSet, null, VSetW)]
    [InlineData("set, its own", VNamed + VKeepX + "        T is W{origin k}\n        return 0\n", VBothSet, null, VSetW)]
    [InlineData("enclosing Type", "contract C<A, B>\nstruct Outer<T>\n    public open struct Base<U>\n        public let q: Option<T>\n        public init() => self.q = .None\n    " + VKeepX + "            U is C<ref{e}/i32, T>\n            return 0\n", "objref/Outer<ref{static}/i32>.Base<i32>", "objref/Outer<ref{w}/i32>.Base<i32>", "objref/Outer<ref{static}/i32>.Base<i32>")]
    [InlineData("enclosing Origin", "contract C<A, B>\nstruct Outer {origin b}\n    public open struct Base<T>\n        public let q: Option<ref{b}/i32>\n        public init() => self.q = .None\n    " + VKeepX + "            T is C<ref{e}/i32, ref{b}/i32>\n            return 0\n", "objref/Outer{static}.Base<i32>", "objref/Outer{w}.Base<i32>", "objref/Outer{static}.Base<i32>")]
    public void AVirtualsConstraintFixesWhatItNames(string row, string declarations, string given, string? refused, string kept)
        => AssertView(row, declarations, given, refused, kept, "UnprovenOriginRelation_Kd");

    // SPEC 15.3.5, Virtual slots (PLAN G3474; `g3443/k`): a Constraint that names no Origin of a call, a virtual's or its conditional Block's, lets a
    // view change every free Origin of the arguments that it names (kept), but not which Origins their Function Types leave to each call (refused),
    // an input's or the result's (result), at any depth (Option, Cell, pair), whatever names the parameter (identity, Self), through a derived class or a holder that passes its own parameter on
    // (between, held) and in a Function Type's input (input). Where no Constraint names the parameter the view may change that too (none, other).
    [Theory]
    [InlineData("argument", VHas + VStoredG + VKeepV + "        V is Has<T>\n        return 0\n", "objref/Base<" + Call + ", i32>", "objref/Base<" + Fixed + ", i32>", "objref/Base<" + Short + ", i32>")]
    [InlineData("result", VHas + VStoredG + VKeepV + "        V is Has<T>\n        return 0\n", "objref/Base<" + Call + ", i32>", "objref/Base<(ref/i32) -> ref/i32, i32>", "objref/Base<" + Short + ", i32>")]
    [InlineData("pair", VHas + "open struct Base<s/T, V>\n    s is owner or ref\n    public let g: Option<s/T>\n    public init() => self.g = .None\n" + VKeepV + "        V is Has<T>\n        return 0\n", "objref/Base<ref{static}/(" + Call + "), i32>", "objref/Base<ref{static}/(" + Fixed + "), i32>", "objref/Base<ref{static}/(" + Short + "), i32>")]
    [InlineData("subject", VHas + VStoredG + VKeepV + "        T is Owned\n        return 0\n", "objref/Base<" + Call + ", i32>", "objref/Base<" + Fixed + ", i32>", "objref/Base<" + Short + ", i32>")]
    [InlineData("none", VHas + VStoredG + VKeepV + "        return 0\n", "objref/Base<" + Call + ", i32>", null, "objref/Base<" + Fixed + ", i32>")]
    [InlineData("other", VHas + VStoredG + VKeepV + "        V is Has<i32>\n        return 0\n", "objref/Base<" + Call + ", i32>", null, "objref/Base<" + Fixed + ", i32>")]
    [InlineData("Option", VHas + VStoredG + VKeepV + "        V is Has<T>\n        return 0\n", "objref/Base<Option<" + Call + ">, i32>", "objref/Base<Option<" + Fixed + ">, i32>", "objref/Base<Option<" + Short + ">, i32>")]
    [InlineData("Cell", VHas + VStoredG + VKeepV + "        V is Has<T>\n        return 0\n", "objref/Base<Cell<" + Call + ">, i32>", "objref/Base<Cell<" + Fixed + ">, i32>", "objref/Base<Cell<" + Short + ">, i32>")]
    [InlineData("one of two", VHas + VStoredG + VKeepV + "        V is Has<T>\n        return 0\n", "objref/Base<(ref/i32, ref/i32) -> i32, i32>", "objref/Base<(ref{static}/i32, ref/i32) -> i32, i32>", "objref/Base<(ref/i32, ref/i32) -> i32, i32>")]
    [InlineData("identity", VHas + VStoredG + VKeepV + "        V is K\n        V.(K).Next is T\n        return 0\n", "objref/Base<" + Call + ", i32>", "objref/Base<" + Fixed + ", i32>", "objref/Base<" + Short + ", i32>")]
    [InlineData("Self", VHas + VStoredG + VKeepV + "        V is Has<Self>\n        return 0\n", "objref/Base<" + Call + ", i32>", "objref/Base<" + Fixed + ", i32>", "objref/Base<" + Short + ", i32>")]
    [InlineData("Block", VHas + VStoredG + "    Self is Mk when V is Has<T>\n    " + VKeepV + "            return 0\n", "objref/Base<" + Call + ", i32>", "objref/Base<" + Fixed + ", i32>", "objref/Base<" + Short + ", i32>")]
    [InlineData("enclosing", VHas + "struct Outer<T>\n    public open struct Base<V>\n        public let g: Option<T>\n        public init() => self.g = .None\n    " + VKeepV + "            V is Has<T>\n            return 0\n", "objref/Outer<" + Call + ">.Base<i32>", "objref/Outer<" + Fixed + ">.Base<i32>", "objref/Outer<" + Short + ">.Base<i32>")]
    [InlineData("between", VHas + "open struct Mid<T, V>: Base<T, V>\n    public init() => ()\n" + VStoredG + VKeepV + "        V is Has<T>\n        return 0\n", "objref/Mid<" + Call + ", i32>", "objref/Mid<" + Fixed + ", i32>", "objref/Mid<" + Short + ", i32>")]
    [InlineData("held", VHas + "struct Hold<T, V> {origin h}\n    public let o: objref{h}/Base<T, V>\n" + VStoredG + VKeepV + "        V is Has<T>\n        return 0\n", "ref/Hold<" + Call + ", i32>{static}", "ref/Hold<" + Fixed + ", i32>{static}", "ref/Hold<" + Short + ", i32>{static}")]
    [InlineData("input", VHas + VStoredG + VKeepV + "        V is Has<T>\n        return 0\n", "(objref/Base<" + Fixed + ", i32>) -> i32", "(objref/Base<" + Call + ", i32>) -> i32", "(objref/Base<" + Fixed + ", i32>) -> i32")]
    public void AVirtualsConstraintKeepsPerCallOrigins(string row, string declarations, string given, string? refused, string kept)
        => AssertView(row, declarations, given, refused, kept, "UnprovenOriginContract_Kd");

    // SPEC 15.3.5, Virtual slots, 14.9.2, 4.3.1, 13.4 (PLAN G3474; `g3443/rb/p` usrifx-v, usrarrx-v, joinmeet-v, `g3443/m/p` nj-eq-v): two views, `static`
    // and `w` in a free Origin of their arguments, have a common Type where the Function Type beside it keeps its per-call Origins, also for a reader
    // without a use: the arms of an `if`, an array's elements, a result's meet, an equality's operands. Two that leave other Origins to
    // each call have none (other).
    [Theory]
    [InlineData("if", "objref", Call, Call, "let b = if c => o else => q\n    return b.size()", "")]
    [InlineData("array", "objref", Call, Call, "let l = [o, q]\n    return l[0].size() + l[1].size()", "")]
    [InlineData("meet", "objref", "(ref/i32, ref/i32) -> ref/i32", "(ref/i32, ref/i32) -> ref/i32", "let b = if c => o else => q\n    return b.size()", "")]
    [InlineData("equality", "ref", Call, Call, "return if q == o => 1 else => 0", "")]
    [InlineData("if, other", "objref", Call, Fixed, "let b = if c => o else => q\n    return b.size()", "Unsupported_Kd 22:13")]
    [InlineData("equality, other", "ref", Call, Fixed, "return if q == o => 1 else => 0", "Unsupported_Kd 22:15")]
    public void ViewsJoinWhereTheirPerCallOriginsAgree(string row, string layer, string first, string second, string body, string records)
    {
        Assert.NotEmpty(row);
        var source = $"{VJoined}func f(o: {layer}{{origin w}}/Base<Pr<{first}, W{{static}}>, i32>, q: {layer}{{w}}/Base<Pr<{second}, W{{w}}>, i32>, c: bool) -> i32\n    {body}\npublic func main() => ()\n";
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(source).Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));
    }

    // SPEC 15.3.5, Virtual slots, 6.4.1 (PLAN G2278; `g2278/b2/r/p`): a view shortened where an override written for `static` may keep its
    // argument is an Error at the conversion, an Origin slot in either argument order, a clause's equality and the first or second Type slot
    // alike (pc, pc-sw, cleq, two, two-sw: each read freed memory natively before), a domain's
    // relation too (dom; Q-1606); its valid half shortens what the virtuals only give or
    // name per call.
    [Theory]
    [InlineData("pc-i", VStoredA + "    public virtual func keep(self: objref/Self, e: ref{a}/i32) -> Option<ref{static}/i32> => .None\n" + VOverride + "    override func keep(self: objref/Self, e: ref{static}/i32) -> Option<ref{static}/i32> => .Some(e)\nfunc k(e: ref{origin w}/i32) -> Option<ref{static}/i32>\n" + VObject + "    let b: objref/Base{w} = o@objref/Base{static}\n    return b.keep(e)", "UnprovenOriginRelation_Kd 11:29")]
    [InlineData("pc-v", VStoredA + "    public virtual func pass(self: objref/Self, e: ref{origin q}/i32) -> Option<ref{q}/i32> => .Some(e)\n" + VOverride + "    override func pass(self: objref/Self, e: ref{q}/i32) -> Option<ref{q}/i32> => .Some(e)\nfunc k(e: ref{origin w}/i32) -> Option<ref{w}/i32>\n" + VObject + "    let b: objref/Base{w} = o@objref/Base{static}\n    return b.pass(e)", "")]
    [InlineData("pc-sw-i", VStoredA + "    public virtual func keep(self: objref/Self, d: i32, e: ref{a}/i32) -> Option<ref{static}/i32> => .None\n" + VOverride + "    override func keep(self: objref/Self, d: i32, e: ref{static}/i32) -> Option<ref{static}/i32> => .Some(e)\nfunc k(e: ref{origin w}/i32) -> Option<ref{static}/i32>\n" + VObject + "    let b: objref/Base{w} = o@objref/Base{static}\n    return b.keep(1, e)", "UnprovenOriginRelation_Kd 11:29")]
    [InlineData("pc-sw-v", VStoredA + "    public virtual func pass(self: objref/Self, d: i32, e: ref{origin q}/i32) -> Option<ref{q}/i32> => .Some(e)\n" + VOverride + "    override func pass(self: objref/Self, d: i32, e: ref{q}/i32) -> Option<ref{q}/i32> => .Some(e)\nfunc k(e: ref{origin w}/i32) -> Option<ref{w}/i32>\n" + VObject + "    let b: objref/Base{w} = o@objref/Base{static}\n    return b.pass(1, e)", "")]
    [InlineData("cleq-i", VStoredA + "    public virtual func pick(self: objref/Self, e: ref{origin b}/i32) -> Option<ref{static}/i32>\n        origin b == a\n        return .None\n" + VOverride + "    override func pick(self: objref/Self, e: ref{b}/i32) -> Option<ref{static}/i32> => .Some(e)\nfunc k(e: ref{origin w}/i32) -> Option<ref{static}/i32>\n" + VObject + "    let b: objref/Base{w} = o@objref/Base{static}\n    return b.pick(e)", "UnprovenOriginRelation_Kd 13:29")]
    [InlineData("cl-v", VStoredA + "    public virtual func pick(self: objref/Self, e: ref{origin b}/i32) -> Option<ref{b}/i32>\n        origin a outlives b\n        return self.t\n" + VOverride + "    override func pick(self: objref/Self, e: ref{b}/i32) -> Option<ref{b}/i32> => .Some(e)\nfunc k(e: ref{origin w}/i32) -> Option<ref{w}/i32>\n" + VObject + "    let b: objref/Base{w} = o@objref/Base{static}\n    return b.pick(e)", "")]
    [InlineData("dom-i", VDomain + "    public virtual func pick(self: objref/Self, x: ref{origin b}/i32, e: Option<X.(KV).View{b, a}>) -> Option<ref{static}/i32> => .None\nstruct D: Base<S0>{static}\n    public init() : base(.None) => ()\n    override func pick(self: objref/Self, x: ref{b}/i32, e: Option<i32>) -> Option<ref{static}/i32> => .Some(x)\nfunc k(e: ref{origin w}/i32) -> Option<ref{static}/i32>\n" + VObject + "    let b: objref/Base<S0>{w} = o@objref/Base<S0>{static}\n    return b.pick(e, .None)", "UnprovenOriginRelation_Kd 21:33")]
    [InlineData("two-i", "open struct Base<T, U>\n" + VTwo + VOverrideTU + "func k(e: ref{origin w}/i32) -> Option<ref{static}/i32>\n" + VObject + "    let b: objref/Base<ref{w}/i32, ref{static}/i32> = o@objref/Base<ref{static}/i32, ref{static}/i32>\n    return b.keep(e)", "UnprovenOriginRelation_Kd 15:55")]
    [InlineData("two-v", "open struct Base<T, U>\n" + VTwo + VOverrideTU + "func k(e: ref{origin w}/i32) -> Option<ref{w}/i32>\n" + VObject + "    let b: objref/Base<ref{static}/i32, ref{w}/i32> = o@objref/Base<ref{static}/i32, ref{static}/i32>\n    match b.give()\n        .None => return .Some(e)\n        .Some(let x) => return .Some(x)", "")]
    [InlineData("two-sw-i", "open struct Base<U, T>\n" + VTwo + VOverrideTU + "func k(e: ref{origin w}/i32) -> Option<ref{static}/i32>\n" + VObject + "    let b: objref/Base<ref{static}/i32, ref{w}/i32> = o@objref/Base<ref{static}/i32, ref{static}/i32>\n    return b.keep(e)", "UnprovenOriginRelation_Kd 15:55")]
    [InlineData("two-sw-v", "open struct Base<U, T>\n" + VTwo + VOverrideTU + "func k(e: ref{origin w}/i32) -> Option<ref{w}/i32>\n" + VObject + "    let b: objref/Base<ref{w}/i32, ref{static}/i32> = o@objref/Base<ref{static}/i32, ref{static}/i32>\n    match b.give()\n        .None => return .Some(e)\n        .Some(let x) => return .Some(x)", "")]
    public void AShortenedObjectViewIsAnErrorWhereAnOverrideMayKeepItsArgument(string row, string declarations, string records)
    {
        Assert.NotEmpty(row);
        Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(declarations + "\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))));
    }

    // A view of `given` as `kept` has no record; as `refused`, where there is one, `code` at the value that is returned.
    private static void AssertView(string row, string declarations, string given, string? refused, string kept, string code)
    {
        Assert.NotEmpty(row);
        Assert.Empty(Records(kept).Records);
        if (refused is not null)
        {
            var (records, column) = Records(refused);
            Assert.Equal($"{code} {declarations.Count(static x => x == '\n') + 1}:{column}", Assert.Single(records));
        }

        (string[] Records, int Column) Records(string view)
        {
            var fit = $"func f(x: ref{{origin w}}/i32, h: {given}) -> {view} => ";
            return ([.. DiagnosticCorpus.LocatedRecords($"{declarations}{fit}h@move\npublic func main() => ()\n").Select(static x => string.Join(' ', x.Split(' ', 3).Take(2)))], fit.Length + 1);
        }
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
