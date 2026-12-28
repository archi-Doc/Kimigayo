// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

// A5-F4's verdicts on the OriginProof families (2a0-D §10's 2a-4): the twin of OriginProofScalingTest and OriginObligationVerdictTest,
// which read the published records and Binding's judge; and X-5 N3's relations by variance between fixed Origins.
public sealed partial class MirOriginsTest
{
    // X-5 N3's callers after Holder and Callback (line 7 on): a covariant `Option` value at a call, a contravariant value call (C's slot
    // is named only by a stored Function Type Field's parameter), an invariant `uniq` target at a call, the same three at a `return` fit
    // and a callee with a clause.
    private const string CovariantCall = "func put(slot: uniq/ref{origin t}/i32, value: Option<ref{t}/i32>) => ()\n" +
        "func run(slot: uniq/ref{origin a}/i32, value: Option<ref{origin b}/i32>)\n";

    private const string ContravariantCall = "func run(value: C{origin b}, k: (C{a}) -> (), anchor: ref{origin a}/i32)\n";

    private const string InvariantCall = "func tie(slot: uniq/ref{origin t}/i32, other: uniq/Option<ref{t}/i32>) => ()\n" +
        "func run(slot: uniq/ref{origin a}/i32, other: uniq/Option<ref{origin b}/i32>)\n";

    private const string CovariantFit = "func run(value: Option<ref{origin b}/i32>) -> Option<ref{origin a}/i32>\n";

    private const string ContravariantFit = "func run(value: C{origin b}) -> C{origin a}\n";

    private const string InvariantFit = "func run(value: uniq{origin c}/ref{origin b}/i32) -> uniq{c}/ref{origin a}/i32\n";

    private const string Link = "func link(x: uniq/ref{origin u}/i32, y: uniq/ref{origin w}/i32)\n";

    private const string LinkReturnAndCaller = "    return\nfunc run(p: uniq/ref{origin a}/i32, q: uniq/ref{origin b}/i32)\n";

    private const string PutMove = "    put(slot, value@move)\n";

    private const string ReturnMove = "    return value@move\n";

    // SPEC 15.3.4-15.3.7, 15.6.1, 15.6.5: on the MIR side a relation the visible premises prove is accepted and one they do not is one
    // UnprovenOriginRelation_Kd per unproven conjunct, A5's (R7-O1 H: Binding judges no body relation).
    [Theory]
    [MemberData(nameof(OriginProofScalingTest.Families), MemberType = typeof(OriginProofScalingTest))]
    public void OriginProofFamiliesHaveTheirOutcomeOnTheMir(string family, string? code)
    {
        foreach (var size in new[] { 1, 2, 8 })
        {
            var c = MinimalEmissionTest.Analyze(Verification.OriginProofWorkloads.Create(family, size));
            Assert.Equal(code?.Split(' ') ?? [], MirTargetSide.MirSide(c).Select(static x => x.Code.ToString()));
        }
    }

    // X-5 N3 (SPEC 15.3.5, 15.6.1): each Origin position relates by its variance, at a call and at a fit between fixed Origins, and A5
    // alone judges it (R7-M66): `outlives` at a covariant position (A, D: an `Option` value, a local's annotation at its initializer), the
    // reverse at a contravariant one (B, E: a value call, a solved Type parameter, a `return` fit and under a Type argument; C's slot is
    // named only by a stored Function Type Field's parameter, hence contravariant, SPEC 15.3.5 and the owner's O-536 (a)) and `==` at an
    // invariant one (C, F: a `uniq` target, one record failing both ways, else its failing direction). A substituted clause stands at the
    // first input naming its longer Origin (G); G3 is 15.6.1's "several fixed Origins" sentence, reached through two clauses that make two Origins equal. A pair
    // layer's target is invariant where `uniq` is admitted (H3: the only A5 row for a generic pair layer's invariant target, the verdict's
    // layer since R7-M66), and a case's well-formedness premise serves the case that requires it (H4, SPEC 15.6.5). Each I row is one
    // record per failing position and nothing else (SPEC 23.1.2), but where a check over a marked variable repeats the failed equality
    // at another input (DECISIONS R7-M617): G3's failing row (`b outlives a` at p too), a dependent record (Q13; PLAN's class-4 row).
    // The Unknown part's R7Inv, Phantom,
    // h0@move, SlotBound, r7-subst, c2, c22 and j-pick rows hold the other cells.
    [Theory]
    [InlineData(CovariantCall + "    origin b outlives a\n" + PutMove)]
    [InlineData(CovariantCall + PutMove, "value@move: b > a")]
    [InlineData(CovariantCall + "    origin a outlives b\n" + PutMove, "value@move: b > a")]
    [InlineData(ContravariantCall + "    origin a outlives b\n    k(value@move)\n")]
    [InlineData(ContravariantCall + "    k(value@move)\n", "value@move: a > b")]
    [InlineData(ContravariantCall + "    origin b outlives a\n    k(value@move)\n", "value@move: a > b")]
    [InlineData("func put<T>(slot: uniq/T, value: T) => ()\nfunc run(slot: uniq/C{origin a}, value: C{origin b})\n    origin b outlives a\n" + PutMove, "value@move: a > b")]
    [InlineData(InvariantCall + "    origin a outlives b\n    origin b outlives a\n    tie(slot, other)\n")]
    [InlineData(InvariantCall + "    tie(slot, other)\n", "other: b == a")]
    [InlineData(InvariantCall + "    origin b outlives a\n    tie(slot, other)\n", "other: a > b")]
    [InlineData(InvariantCall + "    origin a outlives b\n    tie(slot, other)\n", "other: b > a")]
    [InlineData(CovariantFit + "    origin b outlives a\n" + ReturnMove)]
    [InlineData(CovariantFit + ReturnMove, "value@move: b > a")]
    [InlineData(CovariantFit + "    origin a outlives b\n" + ReturnMove, "value@move: b > a")]
    [InlineData("func run(value: Option<ref{origin b}/i32>, anchor: ref{origin a}/i32) -> i32\n    let k: Option<ref{a}/i32> = value@move\n    return 0\n", "value@move: b > a")]
    [InlineData(ContravariantFit + "    origin a outlives b\n" + ReturnMove)]
    [InlineData(ContravariantFit + ReturnMove, "value@move: a > b")]
    [InlineData(ContravariantFit + "    origin b outlives a\n" + ReturnMove, "value@move: a > b")]
    [InlineData("func run(value: Option<C{origin b}>) -> Option<C{origin a}>\n" + ReturnMove, "value@move: a > b")]
    [InlineData(InvariantFit + "    origin a outlives b\n    origin b outlives a\n" + ReturnMove)]
    [InlineData(InvariantFit + ReturnMove, "value@move: b == a")]
    [InlineData(InvariantFit + "    origin b outlives a\n" + ReturnMove, "value@move: a > b")]
    [InlineData(InvariantFit + "    origin a outlives b\n" + ReturnMove, "value@move: b > a")]
    [InlineData(Link + "    origin u outlives w\n" + LinkReturnAndCaller + "    origin a outlives b\n    link(p, q)\n")]
    [InlineData(Link + "    origin u outlives w\n" + LinkReturnAndCaller + "    link(p, q)\n", "p: a > b")]
    [InlineData(Link + "    origin u outlives w\n" + LinkReturnAndCaller + "    origin b outlives a\n    link(p, q)\n", "p: a > b")]
    [InlineData(Link + "    origin u outlives w\n    origin w outlives u\n" + LinkReturnAndCaller + "    origin a outlives b\n    link(p, q)\n", "q: b > a", "p: b > a")]
    [InlineData(Link + "    origin w outlives u\n" + LinkReturnAndCaller + "    link(p, q)\n", "q: b > a")]
    [InlineData("func run<m/T>(value: m{origin c}/ref{origin b}/i32) -> m{c}/ref{origin a}/i32\n    m is owner or uniq\n    origin a outlives b\n" + ReturnMove, "value@move: b > a")]
    [InlineData("struct Box<E>\n    public let item: E\nfunc pick<m/T>(b: ref{origin c}/Box<m{origin a}/T>, x: ref{a}/i32) -> ref{c}/i32\n" +
        "    m is ref\n    return x\n")]
    public void AnOriginPositionRelatesByItsVariance(string source, params string[] expected)
    {
        var c = MirBuildTest.Compile(Holder + Callback + source + Main);
        Assert.Equal([.. expected.Select(static _ => nameof(DiagnosticCode.UnprovenOriginRelation_Kd))], MirTargetSide.MirSide(c).Select(static x => x.Code.ToString()));
        Assert.Equal(expected, Unknowns(c));
    }
}
