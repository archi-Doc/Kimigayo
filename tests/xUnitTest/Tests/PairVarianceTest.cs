// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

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

    // SPEC 5.7, 15.3.5: a raw layer's Origin is a covariant position, so a slot a Loan<ref/...> Field and a raw layer state stays
    // covariant.
    [Fact]
    public void ARawOriginIsACovariantPosition()
    {
        var c = CompilationTestHelper.BindSuccess("struct W {s}\n    let keep: Loan<ref/i32 during s>\n    let p: raw/i32 during s\n");
        var schema = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.StructKoto>().Single().SymbolOf()!.Schema!;
        Assert.Equal((OriginVariance.Covariant, new SlotRequirement(LoanRequirement.Ref, default)), (schema.Origins[0].Variance, schema.Origins[0].Requirement));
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
        var slot = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<Kimi.Compiler.Parsing.StructKoto>().Single().SymbolOf()!.Schema!.Origins[0];
        var requirement = slot.Requirement;
        Assert.Equal((LoanRequirement.None, binder, -1, (weakest, strongest)), (requirement.Unconditional, requirement.Binders.Next(0), requirement.Binders.Next(1), c.Binding.RequirementAt(slot, null)));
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
    public void AVariancePositionCountsInEveryCase(string declarations, bool unproven)
        => Assert.Equal(
            unproven ? [nameof(DiagnosticCode.UnprovenOriginRelation_Kd)] : [],
            DiagnosticCorpus.Check(declarations + "\npublic func main() => ()\n").Diagnostics.Select(static x => x.Code));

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
