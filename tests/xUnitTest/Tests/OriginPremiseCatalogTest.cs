// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

// PLAN G74: every premise rule of the catalog (OriginPremiseRule) is extracted from real source: a program the rule's premise
// proves, and the same relation where no visible contract supplies that premise.
public partial class OriginPremiseCatalogTest
{
    private const string Main = "public func main() => ()\n";

    private const string Holder = "struct Holder {origin a}\n    public let item: ref{a}/i32\n    public init(item: ref{a}/i32) => self.item = item\n";

    private const string Viewed = "contract KV\n    associate View{origin a, origin b}\n        origin a outlives b\n";

    private const string Nested = "contract C\n    associate Item{origin a, origin b} is ref{b}/ref{a}/i32\nstruct S\n    Self is C\n";

    // View<s/T> {a} formed at the pair layer ref/i32 during t0 and during a0, input Origins that nothing relates.
    private const string UseView = "func use(pt: ref{origin t0}/i32, pa: ref{origin a0}/i32) -> i32\n    let h: Option<View<ref{t0}/i32>{a0}> = .None\n    return 0\n";

    private const string Box = "public struct Box<E>\n    public let item: E\n    public init(item: E) => self.item = item@move\n";

    private const string PairHolder = "struct Holder<s/T>\n    s is ref or uniq\n    public let value: s/T\n    public init(value: s/T) => self.value = value@move\n";

    private const string Peek = "func peek<s/T>(b: ref/Box<s/T>) -> ref/T\n    s is ref or uniq\n    return b.item@follow@ref\n";

    // A.1c: `o` relates to `c` only through the borrowed input `y`.
    private const string Pick = "func f<s/T>(x: s/T, y: ref{origin c}/Box<s/T>) -> ref{c}/T\n    s is ref\n    return x@follow@ref\n";

    // R3: the result's well-formedness relates `o` to `p`.
    private const string Leak = "func leak<s/T>(p: ref/i32, x: s/T) -> (Option<ref{p}/Box<s/T>>, ref{p}/T)\n    s is ref\n    return (.None, x@follow@ref)\n";

    // Seven pair binders, the last one's slot stored below a borrow; six admit one Semantics each.
    private const string Seven = "func f<a/A, b/B, c/C, d/D, e/E, g/G, h/H>(x: ref{origin r}/Box<h{origin q}/H>, y: ref{q}/i32) -> ref{r}/i32\n" +
        "    a is ref\n    b is ref\n    c is ref\n    d is ref\n    e is ref\n    g is ref\n";

    // PLAN G491: `z` borrows the local `x`, so a nested signature naming `z` names `Projection[x]`.
    private const string Outer = "func outer(p: ref/i64, q: ref/i64) -> i32\n    let x = p\n    let z = x@ref\n";

    private const string Annotated = "func outer(p: ref/i64, q: ref/i64) -> i32\n    let x: ref{p}/i64 = p\n    let z = x@ref\n";

    private const string Converted = "func g(w: ref{origin b}/ref{origin a}/i64, v: ref{origin c}/i64) -> ref{b}/i64\n    origin c outlives b\n    return v\n";

    private const string Compared = "func h(w: ref{origin a}/i64, v: ref{origin c}/i64) -> ref{c}/i64\n    origin a outlives c\n    return w\n";

    // PLAN G491 (C-80's x1): a condition on its own inputs; `Lent` borrows a second local, `y`, in Outer.
    private const string Ranked = "func g3(s: ref{origin b}/ref{origin a}/i64, v: ref{origin c}/i64, u: ref{origin d}/i64) -> ref{d}/i64\n" +
        "    origin c outlives d\n    return u\n";

    private const string Lent = "    let y = q\n    let w = y@ref\n";

    private const string Two = "struct Two {origin a, origin b}\n    origin b outlives a\n    public let both: ref{a}/ref{b}/i64\n" +
        "    public init(both: ref{a}/ref{b}/i64) => self.both = both\n";

    // Box2<S{a, b}> is well formed where S{a, b} is K, whose binding needs `a outlives b`.
    private const string Evident = "contract K\n    associate Item\nstruct S {origin a, origin b}\n    Self is K\n    associate K.Item is Option<ref{b}/ref{a}/i32>\n    public let x: ref{a}/i32\n    public let y: ref{b}/i32\n" +
        "struct Box2<T>\n    T is K\n    public let v: Option<T>\n";

    private const string Formed = "    let t: Option<Box2<S{a: origin uA, b: origin uB}>> = .None\n        origin uA == p\n        origin uB == q\n    return 0\n";

    public static TheoryData<string, string, string> Rows => new()
    {
        // R1, SPEC 15.3.3: an enclosing function's clause.
        {
            nameof(OriginPremiseRule.Declaration),
            "func g(a: ref/i32, x: ref/i32) -> i32\n    origin a outlives x\n    let k: ref{x}/i32 = a\n    return k@follow\n" + Main,
            "func g(a: ref/i32, x: ref/i32) -> i32\n    let k: ref{x}/i32 = a\n    return k@follow\n" + Main
        },

        // R2, SPEC 15.3.4, 15.6.1: the Origins stored in a borrowed input outlive its borrow.
        {
            nameof(OriginPremiseRule.Input),
            Holder + "func g(p: ref/Holder) -> ref{p}/i32 => p.item\n" + Main,
            Holder + "func g(p: Holder, q: ref/i32) -> ref{q}/i32 => p.item\n" + Main
        },

        // R3, SPEC 15.3.7: the result Type's well-formedness is a premise of its definition.
        {
            nameof(OriginPremiseRule.Result),
            "func leak(p: ref/i32, q: ref/i32) -> (Option<ref{p}/ref{q}/i32>, ref{p}/i32)\n    return (.None, q)\n" + Main,
            "func leak(p: ref/i32, q: ref/i32) -> (Option<ref{p}/i32>, ref{p}/i32)\n    return (.None, q)\n" + Main
        },

        // R4, SPEC 8.5.4, 15.3.7: the formation condition of an associated application in a signature is a premise there and an
        // obligation of each call.
        {
            nameof(OriginPremiseRule.Associated),
            Nested + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32) -> S.Item{a, b}\n    $abort(\"unused\")\n" + Main,
            Nested + "func f(x: ref{origin a}/i32, y: ref{origin b}/i32, keep: uniq/ref{b}/i32) -> S.Item{a, b}\n    $abort(\"unused\")\n" +
                "func g(x: ref{origin c}/i32, y: ref{origin d}/i32, keep: uniq/ref{d}/i32) -> i32\n    let r = f(x, y, keep)\n    return 0\n" + Main
        },
        // SPEC 8.5.4, 15.6.1 (PLAN G2498): the domain of an associated Type applied among a nested signature's inputs is a relation of the
        // signature, which its body assumes.
        {
            nameof(OriginPremiseRule.Domain),
            Viewed + "func f<X>(x: ref{origin a}/i32, y: ref{origin b}/i32, h: (Option<X.(KV).View{a, b}>) -> i32) -> ref{b}/i32\n    X is KV\n    return x\n" + Main,
            Viewed + "func f<X>(x: ref{origin a}/i32, y: ref{origin b}/i32, h: (Option<i32>) -> i32) -> ref{b}/i32\n    X is KV\n    return x\n" + Main
        },
        // SPEC 15.6.1, 8.6.1 (PLAN G2242): what a signature's Types use as conformance evidence is a premise of its body.
        {
            nameof(OriginPremiseRule.Evidence),
            Evident + "func f(p: ref/i32, q: ref/i32, w: Option<Box2<S{a: p, b: q}>>) -> i32\n" + Formed + Main,
            Evident + "func f(p: ref/i32, q: ref/i32, w: Option<S{a: p, b: q}>) -> i32\n" + Formed + Main
        },
        {
            // R6, SPEC 8.2.3: OwnedOrigins(U) is OwnedOrigins(T), which outlive t's Origin (R2).
            nameof(OriginPremiseRule.Identity),
            "func f<T, U>(t: ref/T) -> i32\n    U is T\n    let u: ref{t}/U = t\n    return 0\n" + Main,
            "func f<T, U>(t: ref/T, b: ref/i32) -> i32\n    U is T\n    let u: Option<ref{b}/U> = .None\n    return 0\n" + Main
        },
    };

    [Theory]
    [MemberData(nameof(Rows))]
    public void EachPremiseRuleProvesItsProgram(string rule, string proven, string unproven)
    {
        var (codes, metrics, _) = Check(proven);
        Assert.Empty(codes);
        Assert.NotEqual(0, metrics.EdgesOf(Enum.Parse<OriginPremiseRule>(rule)));
        Assert.Contains(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), Check(unproven).Codes);
    }

    // R5, SPEC 15.6.1, 15.6.5: a borrow of a complete local Place is well-formed, so the Origins stored in the Place outlive the
    // borrow's Origin. That Origin is body-local, hence finite, so the body proves the relation without any premise: the program is
    // accepted and forms no premise closure. Changed by decision (PLAN G949 Stage 2 U3, design §8: the library pass leaves the
    // compilation; B's U3 ruling 43): the row was ABorrowedLocalPlaceSuppliesItsStoredOrigins, whose clause `EdgesOf(LocalPlace) != 0`
    // held only because the library pass shared the compilation's metrics (its 19 LocalPlace edges; this program forms none). R5's edge
    // stays pinned by the rows whose programs form it (ANestedBodyKeepsLocalPlaceForItsOwnLocals, AComparisonInTheDeclaringBodyKeepsLocalPlace).
    // No closure is formed: the library's one (o757 ruling 18, trace-s5; Storage.sliceUniq<E, R>'s premise fact, DECISIONS R7-M312) is gone
    // since O-757 C1 and PLAN G2334 publish its `UniqRemainder<E>.init` region's value, so it reads no meet
    // (OriginProofScalingTest.TheOriginsPremisesProveStaticAreFormedOncePerSignature).
    [Fact]
    public void ABorrowedLocalPlaceProvesItsRelationWithoutAPremise()
    {
        var source = "enum E<T>\n    Some(T)\n    None\nlet text = \"hello\"\nlet savedText = text@ref\nlet inner = (savedText, 42)\nlet input = inner@ref\n" +
            "let value: E<ref{input}/(ref{savedText}/string, i32)> = .Some(input)\nmatch value@ref\n    .Some((let saved, _)) => Console.writeLine(saved@follow)\n    .None => $abort(\"none\")\n";
        var (codes, metrics, _) = Check(source);
        Assert.Empty(codes);
        Assert.Equal(0, metrics.Closures);
    }

    // SPEC 15.2.2, 15.3.4, 15.6.1 (PLAN G491): R5 is the well-formedness obligation of the body that declares the local, never a premise
    // of a nested signature or body. A nested function's or anonymous function's inputs, or a comparison's required signature, may name
    // `z` (`Projection[x]`), but `p outlives z` stays outer's obligation, so `p outlives q` is Unknown there; in an anonymous function's
    // body, `x` and `z` are fixed Origins (SPEC 15.6.5, 15.8.2), so `x outlives z` is Unknown too. A required signature's own input
    // (`ref/(ref/i64 during x) during z`) still gives its condition. A meet whose operand names `z` does not make a comparison's relation
    // between fixed Origins a body's: `(p and z) outlives q` needs `p outlives q` (SPEC 15.3.6, 15.6.1), also where 15.3.6 solves it,
    // as `g5`'s `a := (p and z)` whose well-formedness needs `a outlives q` (r5, the inferred form of r1; SPEC 15.2.2 absorbs no meet
    // by a body relation). For `p outlives w`, `w = y@ref`, the values give `p outlives q`, Unknown, while the comparison reads w's slot as
    // its region, which may lie inside its value (the owner's O-363 (a)): only that region reading decides it, so it is the located limit
    // until the uses of a compared Type read the region (x1, and x1m with a meet; PLAN G492-a (ii), O-400 (b)). Where both operands are
    // `let` locals over a body local (`(x and z)`, `x = y@ref`; opc5) and `q` is fixed, the region reading is the value reading (a `let`
    // region outlives nothing its value does not): the Borrow of `y` cannot outlive `q`, the comparison's own record (SPEC 15.6.5).
    // Two requests of one comparison (g7's clauses, PLAN G1082, the Front's C-519 T1): `p outlives z` holds by R5 from its own shorter
    // end, and `p outlives q`, between fixed Origins, does not: a request's R5 never serves the next one in the shared environment.
    [Theory]
    [InlineData(Ranked + Outer + Lent + "    let f: (ref{q}/ref{z}/i64, ref{p}/i64, ref{w}/i64) -> ref{w}/i64 = g3\n    return 0\n", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData(Ranked + Outer + Lent + "    let f: (ref{q}/ref{z}/i64, ref{p}/i64, ref{q and w}/i64) -> ref{q and w}/i64 = g3\n    return 0\n", nameof(DiagnosticCode.Unsupported_Kd))]
    [InlineData("func g5(w: ref{origin b}/ref{origin a}/i64, v: ref{origin c}/i64) -> ref{b}/i64\n    origin c outlives a\n    return w@follow\n" + Outer + "    let f: (ref{q}/ref{z}/i64, ref{p}/i64) -> ref{q}/i64 = g5\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData(Converted + Outer + "    let f: (ref{q}/ref{z}/i64, ref{p and z}/i64) -> ref{q}/i64 = g\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData(Converted + "func outer(p: ref/i64, q: ref/i64) -> i32\n    let y: i64 = 1\n    let x = y@ref\n    let z = x@ref\n    let f: (ref{q}/ref{z}/i64, ref{x and z}/i64) -> ref{q}/i64 = g\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData("func h2(w: ref{origin b}/ref{origin a}/i64, v: ref{origin c}/i64) -> ref{c}/i64\n    origin a outlives c\n    return w@follow\n" + Outer + "    let f: (ref{z}/ref{x}/i64, ref{z}/i64) -> ref{z}/i64 = h2\n    return 0\n", null)]
    [InlineData(Outer + "    let f = func() -> i32\n        let w: ref{z}/i64 = x\n        return 0\n    return f()\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Outer + "    let f = func() -> ref{z}/i64 => x\n    let k = f()\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Outer + "    let inner = func [] (w: ref{q}/ref{z}/i64, v: ref{p}/i64) -> ref{q}/i64\n        return v\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Annotated + "    let inner = func [] (w: ref{q}/ref{z}/i64, v: ref{p}/i64) -> ref{q}/i64\n        return v\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Outer + "    let f = func(w: ref{q}/ref{z}/i64, v: ref{p}/i64) -> ref{q}/i64 => v\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Converted + Outer + "    let f: (ref{q}/ref{z}/i64, ref{p}/i64) -> ref{q}/i64 = g\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    [InlineData(Outer + "    let inner = func [] (w: ref{q}/ref{z}/i64, v: ref{q}/i64) -> ref{p}/i64\n        return v\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Converted + Outer + "    let f: (ref{q}/ref{p}/i64, ref{p}/i64) -> ref{q}/i64 = g\n    return 0\n", null)]
    [InlineData("func g7(u: ref{origin d}/i64, w: ref{origin b}/ref{origin a}/i64, v: ref{origin c}/i64) -> ref{b}/i64\n    origin c outlives d\n    origin c outlives b\n    return w@follow\n" + Outer + "    let f: (ref{z}/i64, ref{q}/ref{z}/i64, ref{p}/i64) -> ref{q}/i64 = g7\n    return 0\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd))]
    public void LocalPlaceIsNoPremiseOfANestedSignatureOrBody(string body, string? code)
        => Assert.Equal(code is null ? [] : [code], Check(body + Main).Codes);

    // PLAN G491, G492: an enclosing local named in a nested signature is a fixed Origin there (SPEC 15.3.4), so `x outlives q` is Unknown.
    // R5 no longer accepts it; the record at `return v` is not pinned, since its category is G492's.
    [Fact]
    public void ABorrowedLocalNamedInANestedSignatureIsRejectedAtItsUse()
    {
        var (codes, _, subjects) = Check("func outer(p: ref/i64, q: ref/i64) -> i32\n    let y: i64 = 1\n    let x = y@ref\n    let z = x@ref\n" +
            "    let inner = func [] (w: ref{q}/ref{z}/i64, v: ref{x}/i64) -> ref{q}/i64\n        return v\n    return 0\n" + Main);
        Assert.NotEmpty(codes);
        Assert.All(subjects, static x => Assert.Contains(x, new[] { "return v", "v" }));
    }

    // SPEC 15.6.4 step 3, 15.6.5: a nested function's or anonymous function's own local keeps R5 in that body (NestedField's form).
    [Theory]
    [InlineData(Two + "func outer(p: ref/i64) -> i32\n    func inner(q: ref/i64) -> i32\n        let r = q\n        let h = Two.init(r@ref)\n        return 0\n    return inner(p)\n")]
    [InlineData(Two + "func outer(p: ref/i64) -> i32\n    let f = func(q: ref/i64) -> i32\n        let r = q\n        let h = Two.init(r@ref)\n        return 0\n    return f(p)\n")]
    public void ANestedBodyKeepsLocalPlaceForItsOwnLocals(string body)
    {
        var (codes, metrics, _) = Check(body + Main);
        Assert.Empty(codes);
        Assert.NotEqual(0, metrics.EdgesOf(OriginPremiseRule.LocalPlace));
    }

    // SPEC 15.6.1, 15.6.5 (the owner's 「(b)にする」, PLAN G491, G492): a comparison in the body that declares the locals judges a
    // relation that requires an Origin to outlive one of their borrows as that body's, as the local fit `let w: ref/i64 during z = x`
    // is: R5 proves `x outlives z`, at a function's, a nested function's own and the top level's locals, and a meet operand by operand
    // (SPEC 15.3.6: `p outlives z` proves `p outlives (q and z)`).
    [Theory]
    [InlineData(Compared + Outer + "    let f: (ref{p}/i64, ref{q and z}/i64) -> ref{q and z}/i64 = h\n    return 0\n" + Main)]
    [InlineData(Ranked + Outer + Lent + "    let f: (ref{q}/ref{z}/i64, ref{q}/i64, ref{w}/i64) -> ref{w}/i64 = g3\n    return 0\n" + Main)]
    [InlineData(Compared + "func outer(p: ref/i64) -> i32\n    let x = p\n    let z = x@ref\n    let f: (ref{x}/i64, ref{z}/i64) -> ref{z}/i64 = h\n    return 0\n" + Main)]
    [InlineData(Compared + "func outer(p: ref/i64) -> i32\n    let y: i64 = 1\n    let x = y@ref\n    let z = x@ref\n    let f: (ref{x}/i64, ref{z}/i64) -> ref{z}/i64 = h\n    return 0\n" + Main)]
    [InlineData(Compared + "func outer(p: ref/i64) -> i32\n    let x = p\n    let z = x@ref\n    let f: (ref{p}/i64, ref{z}/i64) -> ref{z}/i64 = h\n    return 0\n" + Main)]
    [InlineData(Compared + "func outer(p: ref/i64) -> i32\n    func inner(q: ref/i64) -> i32\n        let x = q\n        let z = x@ref\n        let f: (ref{x}/i64, ref{z}/i64) -> ref{z}/i64 = h\n        return 0\n    return inner(p)\n" + Main)]
    [InlineData(Compared + "let y: i64 = 1\nlet x = y@ref\nlet z = x@ref\nlet f: (ref{x}/i64, ref{z}/i64) -> ref{z}/i64 = h\n")]
    public void AComparisonInTheDeclaringBodyKeepsLocalPlace(string source)
    {
        var (codes, metrics, _) = Check(source);
        Assert.Empty(codes);
        Assert.NotEqual(0, metrics.EdgesOf(OriginPremiseRule.LocalPlace));
    }

    // SPEC 15.6.5, 8.1.2: a pair layer's slot is stored only in its binder's borrow cases, so it is a premise only of a relation required
    // in those cases: a fit or Type occurrence at the same slot, also nested under two binders, and never an ordinary relation of a body
    // whose binder admits a value case (A.2: `a outlives c` holds only when `s` is ref).
    [Theory]
    [InlineData(Box + "func f<s/T>(b: ref{origin c}/Box<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n    s is owner\n    return x\n", 1)]
    [InlineData(Box + "func f<s/T>(b: ref{origin c}/Box<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n    s is owner or ref\n    return x\n", 1)]
    [InlineData(Box + "func f<s/T>(b: ref{origin c}/Box<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n    s is ref\n    return x\n", 0)]
    [InlineData(Box + "func f<s/T>(b: ref{origin c}/Box<s{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n    s is owner\n    return x\nfunc g(b: ref/Box<i32>) -> i32\n    var m: i32 = 5\n    let h = f<i32>\n    return h(b, m@ref)@follow\n", 1)]
    [InlineData("func f<s/T, t/U>(x: s{origin a}/t{origin b}/U, m: s/T) -> i32\n    s is owner or ref\n    t is owner or ref\n    let y: s{a}/t{b}/U = x@move\n    return 1\n", 0)]
    // ps196: also the owned-atom record of `s/(t/U during b)` (o757 ruling 9.2, group B, counted; SPEC 15.2.3, PLAN G2134).
    [InlineData("func f<s/T, t/U>(x: t{origin b}/U, m: s{origin a}/T) -> i32\n    s is owner or ref\n    t is owner or ref\n    let y: Option<s{a}/t{b}/U> = .None\n    return 1\n", 2)]
    [InlineData("func shorten<s/T>(x: ref{origin b}/s{origin a}/T, y: s{a}/T) -> s{b}/T\n    s is owner or ref\n    T is Copy\n    return y\n", 0)]
    [InlineData(Box + "func f<s/T>(b: ref{origin c}/Box<s{origin a}/ref{origin q}/i32>, w: s/T) -> ref{c}/i32\n    s is owner or ref\n    return b.item@follow\n", 0)]
    [InlineData(Box + "func f<s/T>(b: ref{origin c}/Box<s{origin a}/ref{origin q}/i32>, w: s/T, z: ref{origin d}/i32) -> ref{d}/i32\n    s is owner or ref\n    return b.item@follow\n", 1)]
    [InlineData(Box + Seven + "    h is ref\n    let z: ref{r}/Box<h{q}/H> = x\n    return y\n", 0)]
    [InlineData(Box + Seven + "    h is owner or ref\n    let z: ref{r}/Box<h{q}/H> = x\n    $abort(\"unused\")\n", 0)]
    [InlineData(Box + Seven + "    h is owner or ref\n    return y\n", 1)]
    public void APairSlotIsAPremiseOnlyInItsBorrowCases(string body, int unproven)
    {
        var codes = Check(body + Main).Codes;
        Assert.Equal(Enumerable.Repeat(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), unproven), codes);
    }

    // SPEC 10.7, 15.6.1, 15.6.5 (PLAN G831): at a fit between Function Types, the implementation's pair-layer input is proven well formed
    // in its binder's borrow cases, where the required input's own well-formedness proves it (also below a `ref` layer, and with `uniq`
    // admitted); without such a premise (the required `k` at the pair target) it stays unproven. A pair slot's own fit (`j outlives c`)
    // exists in those cases only, so `x`'s premise of those cases proves it, and never a relation that every case requires (plain `ref`).
    [Theory]
    [InlineData("owner or ref", "(t{c}/ref{j}/i32, ref{j}/i32) -> i32", "(t{c}/ref{j}/i32, ref{k}/i32) -> i32", "clean")]
    [InlineData("owner or uniq", "(t{c}/ref{j}/i32, ref{j}/i32) -> i32", "(t{c}/ref{j}/i32, ref{k}/i32) -> i32", "clean")]
    [InlineData("owner or ref", "(ref{d}/t{c}/ref{j}/i32, ref{j}/i32) -> i32", "(ref{d}/t{c}/ref{j}/i32, ref{k}/i32) -> i32", "clean")]
    [InlineData("owner or ref", "(t{c}/ref{j}/i32) -> i32", "(t{c}/ref{k}/i32) -> i32", "1*UnprovenOriginContract_Kd")]
    [InlineData("owner or ref", "(t{c}/ref{j}/i32) -> i32", "(t{j}/ref{j}/i32) -> i32", "clean", "x: t{c}/ref{j}/i32, ")]
    [InlineData("owner or uniq", "(t{c}/ref{j}/i32) -> i32", "(t{j}/ref{j}/i32) -> i32", "clean", "x: t{c}/ref{j}/i32, ")]
    [InlineData("owner or ref", "(t{c}/ref{j}/i32) -> i32", "(t{j}/ref{j}/i32) -> i32", "1*UnprovenOriginContract_Kd")]
    [InlineData("owner or ref", "(ref{c}/ref{j}/i32) -> i32", "(ref{j}/ref{j}/i32) -> i32", "1*UnprovenOriginContract_Kd", "x: t{c}/ref{j}/i32, ")]
    public void AFunctionTypesPairLayerIsProvenWellFormedInItsBorrowCases(string admitted, string written, string required, string records, string premise = "")
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"func g<t/U>(j: ref/i32, k: ref/i32, c: ref/i32, d: ref/i32, {premise}f: {written}) -> i32\n    t is {admitted}\n    origin k outlives j\n" +
            $"    origin j outlives d\n    let h: {required} = f@move\n    return 0\n"));

    // SPEC 8.1.1, 15.3.7, 15.6.5: the implicit outer Origin `o` of an original pair layer below a borrow layer is stored there in its
    // binder's borrow cases, so its relation to that layer is a premise of the definition (F14, A.9) and an obligation of each use, both
    // through a concrete argument (A.1c) and through a result premise; a pair without an enclosing borrow relates `o` to nothing, and a
    // binder admitting no borrow stores no `o`. A Field below a borrow proves the relation as its concrete twin does.
    [Theory]
    [InlineData(PairHolder + "    public func get(self: ref/Self) -> ref/T\n        return self.value@follow@ref\n", null)]
    // R7-O1 H: two A5 records at the value, as the two published before (Binding's issue list held the first only).
    [InlineData(PairHolder + "    public func get(self: ref/Self, q: ref/i32) -> ref{q}/T\n        return self.value@follow@ref\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "UnprovenOriginRelation_Kd self.value@follow@ref | UnprovenOriginRelation_Kd self.value@follow@ref")]
    [InlineData("struct Holder<s/T>\n    s is ref\n    public let value: s/T\n    public init(value: s/T) => self.value = value@move\n    public func get(self: ref/Self) -> ref/T\n        return self.value@follow@ref\n", null)]
    [InlineData(Box + Peek, null)]
    [InlineData(Box + "func peek<s/T>(b: ref/Box<s/T>, q: ref/i32) -> ref{q}/T\n    s is ref or uniq\n    return b.item@follow@ref\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "UnprovenOriginRelation_Kd b.item@follow@ref | UnprovenOriginRelation_Kd b.item@follow@ref")]
    [InlineData("func peek<s/T>(b: ref/(s/T, i32)) -> ref/T\n    s is ref or uniq\n    return b.0@follow@ref\n", null)]
    [InlineData("func g<s/T>(x: s/T, q: ref/i32) -> ref{q}/T\n    s is ref\n    return x@follow@ref\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData("func g<s/T>(x: s/T, q: ref/i32) -> ref{q}/T\n    s is ref or uniq\n    return x@follow@ref\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Box + Peek + "func outer<t/U>(b: ref/Box<t/U>) -> ref/U\n    t is ref or uniq\n    return peek(b)\n", null)]
    [InlineData(Box + Peek + "func outer<t/U>(b: ref/Box<t/U>, q: ref/i32) -> ref{q}/U\n    t is ref or uniq\n    return peek(b)\n", nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Box + Pick, null)]
    // Since H5 the Problems that Check reads also hold A5's records (`analysis`, each code and subject, exactly). Here, since PLAN G1115,
    // y's layer's premise over the pair's solution (its Origin the meet of m@ref's and `s`) bounds the call's `c` (SPEC 15.6.4 step 3,
    // 15.3.6), so the call's result carries m@ref's borrow to the result `during t`: A5's record of the Refuted relation at the returned
    // value (SPEC 15.6.5; R7-O1 H: Binding's twin at the `return` is gone), and the storage end's ComparisonLoanConflict_Kd at `m`
    // derived from it under rule W (F-H-9's class: listed, not published as an Error). It was the premise's failure at `q` with the
    // conflict derived from that one (a dependent record, DECISIONS Q13).
    [InlineData(Box + Pick + "func g(q: ref{origin t}/Box<ref{origin s}/i32>) -> ref{t}/i32\n    let m: i32 = 5\n    return f(m@ref, q)\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "UnsatisfiedOriginRelation_Kd f(m@ref, q) | ComparisonLoanConflict_Kd let m: i32 = 5")]
    [InlineData(Box + Leak, null)]
    // O-761 (a) (SPEC 15.6.4 step 3, 15.3.6): the call's `p` has two upper bounds, `q` and the result premise `M outlives p'` of
    // `ref/Box<ref/i32 during M> during p'`; its solution is their meet `q and M`, which proves that premise, so `g` is valid. The
    // obligation of each use stays observable at `h`, which returns `pair.1` (`during q and M`) as `during q` (SPEC 15.6.5): A5's
    // record at the returned value, and the storage end's ComparisonLoanConflict_Kd at `m` derived from it.
    [InlineData(Box + Leak + "func g(q: ref/i32) -> i32\n    let m: i32 = 5\n    let pair = leak(q, m@ref)\n    return 0\n", null)]
    [InlineData(Box + Leak + "func h(q: ref/i32) -> ref{q}/i32\n    let m: i32 = 5\n    let pair = leak(q, m@ref)\n    return pair.1\n", nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), "UnsatisfiedOriginRelation_Kd pair.1 | ComparisonLoanConflict_Kd let m: i32 = 5")]
    [InlineData(Box + "struct View<s/T> {origin a}\n    s is owner\n    public let b: ref{a}/Box<s/T>\n", null)]
    // A Field's relation is View's published formation (O-757 (A); o757 ruling 9.1, design §5): the declaration is valid, and the relation
    // of `o` is proven where View<ref/i32 during t0> is formed during a0 (the borrow case s = ref), one record there.
    [InlineData(Box + "struct View<s/T> {origin a}\n    s is ref\n    public let b: ref{a}/Box<s/T>\n", null)]
    [InlineData(Box + "struct View<s/T> {origin a}\n    s is owner or ref\n    public let b: ref{a}/Box<s/T>\n", null)]
    [InlineData(Box + "struct View<s/T> {origin a}\n    s is ref\n    public let b: ref{a}/Box<s/T>\n" + UseView, nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Box + "struct View<s/T> {origin a}\n    s is owner or ref\n    public let b: ref{a}/Box<s/T>\n" + UseView, nameof(DiagnosticCode.UnprovenOriginRelation_Kd))]
    [InlineData(Box + "struct View<s/T> {origin a, origin q}\n    s is ref\n    origin q outlives a\n    public let b: ref{a}/Box<s{q}/T>\n", null)]
    public void TheImplicitOuterOriginIsAPremiseBelowABorrowLayer(string body, string? code, string? analysis = null)
    {
        var source = body + Main;
        var codes = Check(source).Codes;
        if (analysis is null)
        {
            Assert.Equal(code is null ? [] : [code], codes);
        }
        else
        {
            // R7-O1 H: Binding judges no body relation, so every record of these programs is A5's: the codes are the analysis's.
            Assert.Equal(code, codes[0]);
            Assert.Equal(analysis.Split(" | ").Select(static x => x.Split(' ')[0]), codes);
            Assert.Equal(analysis, MinimalEmissionTest.Problems(MinimalEmissionTest.Analyze(source)));
        }
    }

    // SPEC 11.4, 11.5, 15.6.1 (DECISIONS BU-26): a computed Property's header is its getter's result, so a use in it has the getter's
    // premises: its inputs' (R2): a header the receiver covers is well formed (ReceiverShorthandTest's program; two slots; a Property
    // fulfilling a requirement); and its result's (R3, PLAN G214): a relation the receiver does not cover is assumed at the header and at
    // the getter's written result, and each read proves it (PropertyBindingTest).
    [Theory]
    [InlineData("struct S {origin source}\n    var item: ref{source}/i32\n        get() -> ref{self.source}/i32 => storage\n    computed view: ref/Self\n        get() -> ref{self}/Self => self\n", 0)]
    [InlineData("struct S {origin a, origin b}\n    var item: ref{a}/i32\n        get() -> ref{self.a}/i32 => storage\n    var other: ref{b}/i32\n        get() -> ref{self.b}/i32 => storage\n    computed view: ref/Self\n        get() -> ref{self}/Self => self\n", 0)]
    [InlineData("contract C\n    property view: ref/Self\n        get() -> ref/Self\nstruct S {origin source}\n    Self is C\n    var item: ref{source}/i32\n        get() -> ref{self.source}/i32 => storage\n    public computed view: ref/Self\n        get() -> ref{self}/Self => self\n", 0)]
    [InlineData("struct Two {origin a, origin b}\n    public let p: ref{a}/i32\n    public init(p: ref{a}/i32) => self.p = p\n    public computed y: Option<ref{a}/ref{b}/i32>\n        get() -> Option<ref{a}/ref{b}/i32> => Option.None\n", 0)]
    public void AComputedHeaderHasItsGettersInputPremises(string body, int unproven)
    {
        Assert.Equal(Enumerable.Repeat(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), unproven), Check(body + Main).Codes);
    }

    // SPEC 15.3.3, 15.6.1: a local's clause is an obligation, never a premise: it does not prove itself, and the enclosing clause
    // that would prove it does.
    [Fact]
    public void ALocalClauseDoesNotProveItself()
    {
        const string Box = "struct H {origin s}\n    public let item: ref{s}/i32\n    public init(item: ref{s}/i32) => self.item = item\n";
        var local = Box + "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    let h0 = H.init(a)\n    let h: H{origin x} = h0@move\n        origin x == b\n    return h.item\n" + Main;
        Assert.Contains(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), Check(local).Codes);
        Assert.Empty(Check(local.Replace("    let h0", "    origin a outlives b\n    let h0", StringComparison.Ordinal)).Codes);
    }

    // SPEC 15.6.1, 15.8.2 (DECISIONS R4-M152, PLAN G270): R2 holds a Closure body's receiver input `R/Env during ρ` well formed, so
    // under a borrowed receiver each Origin stored in an environment binding outlives ρ in the body (its oracle entails `p outlives ρ`,
    // which `fu(a@uniq)` needs); under `owner/Self` the input is `Env` by value, with no ρ to outlive.
    [Fact]
    public void AClosuresReceiverInputIsAPremiseOfItsBody()
    {
        const string Use = "func use(p: ref/i32) -> i32\n    let a = p\n";
        var (borrowed, body, receiver) = ClosureReceiver(Use + "    var c = func [var a] () -> ()\n        let r = a@uniq\n    c()\n    return 0\n");
        Assert.Equal(SemanticsKind.Uniq, receiver.Semantics);
        Assert.True(Entails(borrowed, body, receiver.Components[0].Components[0].Origin!, receiver.Origin!, BorrowPattern.None));
        Assert.False(Entails(borrowed, body, receiver.Origin!, receiver.Components[0].Components[0].Origin!, BorrowPattern.None));
        const string Text = "func makeText() -> string => \"a\"\nfunc consumeText(value: string) => ()\n";
        var owned = ClosureReceiver(Text + Use + "    let t = makeText()\n    let c = func [a, t@move] () -> ()\n        consumeText(t@move)\n    c@move()\n" +
            "    return 0\n").Receiver;
        Assert.Equal((BoundTypeKind.Closure, (BoundOrigin?)null), (owned.Kind, owned.Origin));
    }

    // SPEC 15.2.3, 15.6.1 (PLAN G2264): an input's and a result's layer over an unresolved projection is one edge, from the atom of what the
    // projection stores. A local's is no premise ("Clauses and well-formedness a body must establish are obligations, never premises"): where its
    // omitted layer is a region, a row keeps that atom, as the region's bound (`regions`; PLAN G2422), and there is no edge, for no input here has such
    // a layer beside it. None keeps it beside a fixed end: the premises state it, or its parts' rows stand for it. P's own owned atom (O-757 C1,
    // PLAN G2134) is another atom, whose rows are C1's.
    [Theory]
    [InlineData(nameof(OriginPremiseRule.Input), "func f<P>(t: ref{origin b}/P.(K).X{y}, y: ref/i32) -> ref{b}/P.(K).X{y}\n    P is K\n    return t\n", 0)]
    [InlineData(nameof(OriginPremiseRule.Result), "func f<P>(a: ref{origin b}/i32, y: ref/i32) -> Option<ref{b}/P.(K).X{y}>\n    P is K\n    return .None\n", 0)]
    [InlineData(nameof(OriginPremiseRule.Input), "func f<P>(y: ref/i32, t: P.(K).X{y}) -> i32\n    P is K\n    let u = t@ref\n    let w: ref/P.(K).X{y} = u\n    return 0\n", 1)]
    public void AProjectionsStoredOriginsAreOneEdgeAndARegionsBound(string rule, string program, int regions)
    {
        program = "contract K\n    associate X{origin step}\n" + program + Main;
        var (codes, metrics, _) = Check(program);
        Assert.Empty(codes);
        Assert.Equal(regions == 0, metrics.EdgesOf(Enum.Parse<OriginPremiseRule>(rule)) > 0);
        var rows = MinimalEmissionTest.Analyze(program).Binding.Obligations.Where(static x => x.Longer?.Projection is not null || x.Shorter?.Projection is not null).ToArray();
        Assert.Equal(regions, rows.Length);
        Assert.All(rows, static x => Assert.True(x.Shorter!.Binder is VariableKoto, $"{x.Longer} outlives {x.Shorter}"));
    }

    // A program's one Closure body and its receiver input's Type as its contract states it (`R/Env during ρ`, or `Env` under owner/Self;
    // the MIR body's receiver local, without ρ, gives Env).
    private static (Compilation Compilation, ExecutableBody Body, BoundType Receiver) ClosureReceiver(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        var closure = c.BuildMir().Bodies.ToArray().Single(static x => x.Key.Body.Definition?.Declaration is FunctionKoto { IsAnonymous: true });
        var local = closure.Locals[1].Type!;
        var environment = local.Kind == BoundTypeKind.Closure ? local : local.Components[0];
        return (c, closure.Key.Body, c.Binding.ClosureReceiver((FunctionKoto)closure.Key.Body.Definition!.Declaration, c.Types.ClosureReceiverIn(environment), environment));
    }

    private static bool Entails(Compilation c, ExecutableBody body, BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
    {
        using var oracle = c.Types.UniversalRelations(body);
        oracle.Close(shorter, condition);
        return oracle.Outlives(longer);
    }

    // The records' codes, the proof metrics and each record's subject (the first line of its syntax), Binding's issues before the analysis'.
    private static (string[] Codes, OriginProofMetrics Metrics, string[] Subjects) Check(string source)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.Kotonoha.AddSource(new SourceDocument("catalog.kimi", source));
        var metrics = new OriginProofMetrics();
        c.Binding.OriginProofMetrics = metrics;
        c.Bind();
        c.Binding.CheckStartup(OutputKind.Application);
        c.Analyze();
        var subjects = c.Binding.Issues.Select(static x => x.Node).Concat(c.Problems.Select(x => c.SyntaxOf(x.Subject))).Select(static x => x.ToString().Split('\n')[0].Trim());
        return (c.Binding.Issues.Select(static x => x.Code.ToString()).Concat(c.Problems.Select(static x => x.Code.ToString())).ToArray(), metrics, subjects.ToArray());
    }
}
