// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// G216 (a) Part 1's U1.6h rows. Rule W (DECISIONS BU-79; the owner, 2026-11-02) supersedes FailedFit and its readers (BU-77): a
// failed part is a wildcard and no evidence, so a call beside it reports its own record, Ambiguous, UnboundTypeArgument or
// NoApplicable, a dependent record SPEC 23.1.2 allows; the rows that rested now pin it. The programs are R4's probes, copied as
// written; the comments below keep each unit's reasoning for its guards.
public partial class OriginRelationDiagnosticTest
{
    private const string HTx = "func h<T>(x: T, y: i32) -> i32 => 0\n";

    private const string FOptionTuples = "func f(x: (Option<i64>, i32)) -> i32 => 0\nfunc f(x: (Option<bool>, i32)) -> i32 => 1\n";

    private const string GOptionPairs = "func g(x: i64, y: Option<i64>) -> i32 => 0\nfunc g(x: i64, y: Option<bool>) -> i32 => 1\n";

    private const string GBool1 = "func f(x: bool) -> i32 => 1\n";

    private const string KDX = "func k(c: bool, d: bool, x: i64) -> i32\n";

    private const string KDEX = "func k(c: bool, d: bool, e: bool, x: i64) -> i32\n";

    private const string ApI64 = "func ap(f: (i64) -> i64) -> i32 => 0\n";

    private const string DeferredRecords = "NoApplicableOverload_Kd identity(4); TypeMismatch_Kd 8; UnresolvedBinding_Kd undefinedName";

    private const string GSlotPairs = "func g<T>(x: T, y: Option<i64>) -> i32 => 0\nfunc g<U>(x: U, y: Option<bool>) -> i32 => 1\n";

    private const string GOptionTuple = "func g<T>(x: (Option<T>, i32)) -> i32 => 0\n";

    private const string GOptionTuples = "func g<T>(x: ((Option<T>, i32), i32)) -> i32 => 0\n";

    private const string GOptionArray = "func g<T>(x: Array<Option<T>>) -> i32 => 0\n";

    private const string GTargetPairs = "func g<s/T>(x: T, y: Option<i64>) -> i32 => 0\nfunc g<r/U>(x: U, y: Option<bool>) -> i32 => 1\n";

    private const string GPairWholes = "func g<s/T>(x: s/T, y: Option<i64>) -> i32 => 0\nfunc g<r/U>(x: r/U, y: Option<bool>) -> i32 => 1\n";

    private const string GEquatables = "func g<T>(x: T, y: Option<i64>) -> i32\n    T is Equatable\n    return 0\nfunc g<U>(x: U, y: Option<bool>) -> i32\n    U is Equatable\n    return 1\n";

    private const string GAddables = "func g<T>(x: T, y: Option<i64>) -> i32\n    T is Addable<T>\n    return 0\nfunc g<U>(x: U, y: Option<bool>) -> i32\n    U is Addable<U>\n    return 1\n";

    private const string GEquatableAddable = "func g<T>(x: T, y: Option<i64>) -> i32\n    T is Equatable\n    T is Addable<T>\n    return 0\n";

    private const string GClauseSlots = "func g<T, X>(x: T, y: Option<X>, z: Option<i64>) -> i32\n    T is Addable<X>\n    return 0\nfunc g<U, W>(x: U, y: Option<W>, z: Option<bool>) -> i32\n    U is Addable<W>\n    return 1\n";

    private const string GDuplicateHeads = "func g<T, X, Y>(x: T, y: Option<i64>) -> i32\n    T is Addable<X>\n    T is Addable<Y>\n    return 0\nfunc g<U, W, Z>(x: U, y: Option<bool>) -> i32\n    U is Addable<W>\n    U is Addable<Z>\n    return 1\n";

    private const string GDifferentClauses = "func g<T>(x: T, y: Option<i64>) -> i32\n    T is Equatable\n    return 0\nfunc g<U>(x: U, y: Option<bool>) -> i32\n    U is Addable<U>\n    return 1\n";

    private const string GPermuted = "func g<T, U>(x: U, y: T) -> i32 => 0\nfunc g<V>(x: V, y: bool) -> i32 => 1\n";

    private const string GIncPairs = "func g<T>(x: (T, T), y: Option<i64>) -> i32 => 0\nfunc g<V, W>(x: (V, W), y: Option<bool>) -> i32 => 1\n";

    private const string GCounts = "func g<T>(x: T, y: Option<i64>) -> i32 => 0\nfunc g(x: i64, y: Option<bool>) -> i32 => 1\n";

    private const string SourceForms = "func same<T>(a: T, b: T) -> () => ()\nfunc keepu<T>(v: uniq/T) -> () => ()\nstruct Bx<T>\n    T is i32\n";

    private const string GSelectorA = "func g<s/T, U>(x: (U, T), y: Option<i64>) -> i32 => 0\n";

    private const string GNameCall = KHead + "    return g(if c => undefinedName else => identity(3), .None)\n";

    private const string GTwinCall = KHead + "    return g(if c => identity(4) else => identity(3), .None)\n";

    private const string GNameAmbiguous = "AmbiguousBinding_Kd g(if c => undefinedName else => identity(3), .None); UnresolvedBinding_Kd undefinedName";

    private const string GTwinAmbiguous = "AmbiguousBinding_Kd g(if c => identity(4) else => identity(3), .None)";

    private const string GTwinUnproven = "UnprovenAcquisitionCorrelation_Kd g(if c => identity(4) else => identity(3), .None)";

    private const string GTwinExplicitCall = KHead + "    return g<i64>(if c => identity(4) else => identity(3), .None)\n";

    private const string GTwinExplicitAmbiguous = "AmbiguousBinding_Kd g<i64>(if c => identity(4) else => identity(3), .None)";

    private const string GChain = "func g<T, X>(x: T, y: Option<X>, z: Option<i64>) -> i32\n    T is Addable<X>\n    X is Equatable\n    return 0\n";

    private const string GChainB = "func g<U, W>(x: U, y: Option<W>, z: Option<bool>) -> i32\n    U is Addable<W>\n    W is Equatable\n    return 1\n";

    private const string GMixed = "func g<T, X>(x: T, y: Option<X>, z: Option<i64>) -> i32\n    T is Equatable\n    T is Addable<X>\n    X is Copy\n    return 0\nfunc g<U, W>(x: U, y: Option<W>, z: Option<bool>) -> i32\n    U is Addable<W>\n    U is Equatable\n    return 1\n";

    private const string GSlotsNameCall = KHead + "    return g(if c => undefinedName else => identity(3), .Some(identity(5)), .None)\n";

    private const string GSlotsTwinCall = KHead + "    return g(if c => identity(4) else => identity(3), .Some(identity(5)), .None)\n";

    private const string GSlotsNameAmbiguous = "AmbiguousBinding_Kd g(if c => undefinedName else => identity(3), .Some(identity(5)), .None); UnresolvedBinding_Kd undefinedName";

    private const string GSlotsTwinUnproven = "UnprovenAcquisitionCorrelation_Kd g(if c => identity(4) else => identity(3), .Some(identity(5)), .None)";

    private const string GSlotsTwinExplicitCall = KHead + "    return g<i64, i64>(if c => identity(4) else => identity(3), .Some(identity(5)), .None)\n";

    private const string GSlotsTwinExplicitAmbiguous = "AmbiguousBinding_Kd g<i64, i64>(if c => identity(4) else => identity(3), .Some(identity(5)), .None)";

    private const string GPairSlots = "func g<s/T, r/U>(x: (U, T), y: Option<i64>) -> i32 => 0\nfunc g<p/V, q/W>(x: (V, W), y: Option<bool>) -> i32 => 1\n";

    private const string GPairSlotRecords = "OwnershipCaseLimit_Kd g<p/V, q/W>(x: (V, W), y: Option<bool>) -> i32; OwnershipCaseLimit_Kd g<s/T, r/U>(x: (U, T), y: Option<i64>) -> i32; UnprovenConstraint_Kd T; UnprovenConstraint_Kd U; UnprovenConstraint_Kd V; UnprovenConstraint_Kd W";

    private const string GWholeSelector = "func g<s/T, U>(x: (U, s/T), y: Option<i64>) -> i32 => 0\n";

    private const string KM = "func k(c: bool, m: i64) -> i32\n";

    private const string GEvidenceFixed = "func g<T>(x: Option<T>, y: T, z: Option<i64>) -> i32 => 0\n";

    private const string KV = "func k(c: bool, v: i64) -> i32\n";

    private const string FFunctions = "func idg<T>(v: T) -> T => v@move\nfunc f(x: (i64) -> i64, y: Option<i64>) -> i32 => 0\nfunc f(x: (bool) -> bool, y: Option<bool>) -> i32 => 1\n";

    private const string GHeads = "func g<T>(x: Option<T>, y: Option<i64>) -> i32 => 0\nfunc g<U>(x: Array<U>, y: Option<bool>) -> i32 => 1\n";

    private const string GLengths = "func g(x: [2 of i64], y: Option<i64>) -> i32 => 0\nfunc g(x: [3 of i64], y: Option<bool>) -> i32 => 1\n";

    // U1.6h-1 (SPEC 23.1.2, 10.8; R4's C15, C22): the selected candidate's unsolved slots rest on a failed part only when every one occurs
    // in the candidate's pattern at a failed part, whose Type could have bound it. So `T` at the name's position is no record (g028, and
    // the first call of s1, s2 and s4), while a slot no failed part sits at keeps it: `T` at `Option<T>` beside the name at i64 (h4b; h4,
    // with a literal, from U1.6h-5's site 4: before it the literal join rested at classification), and `U` beside the name at `T` (h7);
    // their twins without the name give the same record (h4b_t, h7_t). FailedFit lives in its call's evaluation: another call of `h`
    // keeps its independent record, in the same function (s1), in another (s2) and with `T` bound by its other argument in the failing
    // call (s4), and a call nested in the failing call's outer call keeps the outer's (s3). A Case payload is a waiting form, never
    // evidence and never walked for FailedFit, so `.Some(undefinedName)` leaves `T` unsolved (n13, R4's N13). So in a join's results,
    // which an unselected call completes as its argument parts (CompleteJoinResults, U1.6 fix C), the name keeps its record in a Tuple
    // (n13b, n13b_deep nested, n13b_match) and an array (n13c) beside an independent UnboundTypeArgument_Kd: a context-typed Case waits
    // for its call's expectation (SPEC 10.5.1), so it is no evidence for `T` with a typed payload either, which the typed twins pin
    // (n13b_v, n13b_deep_v, n13b_match_v, n13c_v). A slot that only a nested join's failed part sits at rests too (n2_nested_slot, R4's
    // Q4). PLAN G924 AF-2: a nested call whose own resolution failed is such a failed part, with its own record (c2a), also as a
    // Tuple element, where only the slot at its element rests (c2h); so is a construction that rests on its anonymous function, whose
    // parameter has no Type (d1; d2 beside an independent slot).
    [Theory]
    [InlineData("U1.6h-1", "g028", IdentityT + "func g<T>(x: (T, i32)) -> i32 => 0\n" + KD + "    return g((if c => .None else if d => undefinedName else => identity(.Some(3)), 3))\n", "UnboundTypeArgument_Kd identity(.Some(3)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-5", "h4", "func h<T>(x: i64, y: Option<T>) -> i32 => 0\n" + KHead + "    return h(if c => undefinedName else => 3, .None)\n", "UnboundTypeArgument_Kd h(if c => undefinedName else => 3, .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-1", "h4b", IdentityT + "func h<T>(x: i64, y: Option<T>) -> i32 => 0\n" + KHead + "    return h(if c => undefinedName else => identity(3), .None)\n", "UnboundTypeArgument_Kd h(if c => undefinedName else => identity(3), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-1", "h4b_t", IdentityT + "func h<T>(x: i64, y: Option<T>) -> i32 => 0\n" + KHead + "    return h(if c => identity(4) else => identity(3), .None)\n", "UnboundTypeArgument_Kd h(if c => identity(4) else => identity(3), .None)")]
    [InlineData("U1.6h-1", "h7", IdentityT + "func h<T, U>(x: T, y: Option<U>) -> i32 => 0\n" + KHead + "    return h(if c => undefinedName else => identity(3), .None)\n", "UnboundTypeArgument_Kd h(if c => undefinedName else => identity(3), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("G924 AF-2", "c2a", IdentityT + "func h<T, U>(x: T, y: Option<U>) -> i32 => 0\n" + KHead + "    return h(identity(.Some(3)), .None)\n", "UnboundTypeArgument_Kd h(identity(.Some(3)), .None); UnboundTypeArgument_Kd identity(.Some(3))")]
    [InlineData("G924 AF-2", "c2h", IdentityT + "func h3<T, U>(x: (T, Option<U>)) -> i32 => 0\n" + KHead + "    return h3((identity(.Some(3)), .None))\n", "UnboundTypeArgument_Kd h3((identity(.Some(3)), .None)); UnboundTypeArgument_Kd identity(.Some(3))")]
    [InlineData("G924 AF-2", "d1", "func hx<T>(x: T, y: i32) -> i32 => 0\n" + KHead + "    return hx(Option.Some(func [] (v) => v), 1)\n", "UnresolvedBinding_Kd v")]
    [InlineData("G924 AF-2", "d2", "func h<T, U>(x: T, y: Option<U>) -> i32 => 0\n" + KHead + "    return h(Option.Some(func [] (v) => v), .None)\n", "UnboundTypeArgument_Kd h(Option.Some(func [] (v) => v), .None); UnresolvedBinding_Kd v")]
    [InlineData("U1.6h-1", "h7_t", IdentityT + "func h<T, U>(x: T, y: Option<U>) -> i32 => 0\n" + KHead + "    return h(if c => identity(4) else => identity(3), .None)\n", "UnboundTypeArgument_Kd h(if c => identity(4) else => identity(3), .None)")]
    [InlineData("U1.6h-1", "s1", IdentityT + HTx + KHead + "    let a = h(if c => undefinedName else => identity(3), 1)\n    return h(identity(4), 2)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-1", "s2", IdentityT + HTx + KHead + "    let a = h(if c => undefinedName else => identity(3), 1)\n    return 0\nfunc m() -> i32\n    return h(identity(4), 2)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-1", "s3", IdentityT + HTx + "func g<U>(x: i32, y: Option<U>) -> i32 => 0\n" + KHead + "    return g(h(if c => undefinedName else => identity(3), 1), .None)\n", "UnboundTypeArgument_Kd g(h(if c => undefinedName else => identity(3), 1), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-5", "n13", GOptionTuple + KHead + "    return g((.Some(undefinedName), 3))\n", "UnboundTypeArgument_Kd g((.Some(undefinedName), 3)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-1", "n2_nested_slot", IdentityT + "func first<T>(value: (T, i64)) -> () => ()\nfunc k(c: bool, d: bool, x: i64) -> ()\n    first(if c => ((if d => undefinedName else => identity(3)), x) else => (identity(4), x))\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-1", "s4", IdentityT + "func h<T>(x: T, y: Option<T>) -> i32 => 0\n" + KHead + "    let a = h(if c => undefinedName else => identity(3), .None)\n    let b = h(identity(4), .None)\n    return a\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 fix C", "n13b", GOptionTuple + KHead + "    return g(if c => (.Some(undefinedName), 3) else => (.None, 4))\n", "UnboundTypeArgument_Kd g(if c => (.Some(undefinedName), 3) else => (.None, 4)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 fix C", "n13b_v", GOptionTuple + KX + "    return g(if c => (.Some(x), 3) else => (.None, 4))\n", "UnboundTypeArgument_Kd g(if c => (.Some(x), 3) else => (.None, 4))")]
    [InlineData("U1.6 fix C", "n13b_deep", GOptionTuples + KHead + "    return g(if c => ((.Some(undefinedName), 3), 1) else => ((.None, 4), 1))\n", "UnboundTypeArgument_Kd g(if c => ((.Some(undefinedName), 3), 1) else => ((.None, 4), 1)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 fix C", "n13b_deep_v", GOptionTuples + KX + "    return g(if c => ((.Some(x), 3), 1) else => ((.None, 4), 1))\n", "UnboundTypeArgument_Kd g(if c => ((.Some(x), 3), 1) else => ((.None, 4), 1))")]
    [InlineData("U1.6 fix C", "n13b_match", GOptionTuple + KHead + "    return g(match c\n        true => (.Some(undefinedName), 3)\n        false => (.None, 4)\n    )\n", "UnboundTypeArgument_Kd g(match c; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 fix C", "n13b_match_v", GOptionTuple + KX + "    return g(match c\n        true => (.Some(x), 3)\n        false => (.None, 4)\n    )\n", "UnboundTypeArgument_Kd g(match c")]
    [InlineData("U1.6 fix C", "n13c", GOptionArray + KHead + "    return g(if c => [.Some(undefinedName)] else => [.None])\n", "UnboundTypeArgument_Kd g(if c => [.Some(undefinedName)] else => [.None]); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 fix C", "n13c_v", GOptionArray + KX + "    return g(if c => [.Some(x)] else => [.None])\n", "UnboundTypeArgument_Kd g(if c => [.Some(x)] else => [.None])")]
    public void AnUnsolvedSlotRestsOnlyWhereEveryOneIsAtAFailedPart(string unit, string form, string body, string records)
        => AssertRecords($"{form} [{unit}]", body, records, null);

    // U1.6h-2 (SPEC 23.1.2, 10.4; the owner's rule of 2026-11-02, superseding C16): an ambiguity rests on a failed part only where the
    // kept candidates' patterns there mismatch with certainty, a head mismatch outside every own slot and Function Type that the
    // adaptation rules bridge in neither direction, such as Option<T> against Array<U>. In rh_head, whose typed twin is valid, the
    // open fit removes g<U>: `.None` names no Case of Array, so identity(.None) misfits Array<U> (SPEC 14.9.2 step 1, 10.5.1; PLAN
    // G814-6, Q13 class 4); identity's own unbound T, solved only from g's resting T, is still reported (PLAN G814-R). The ambiguity is
    // reported only where two or more kept candidates remain (SPEC 10.4; PLAN G924 AF-3b, ArgFlow ruling 123): a non-failed source or
    // part removes each candidate at whose Type it does not check or adapt (10.5.1), so an integer source against bool at the join's
    // position (n1_ov, h3c), as an element (f2_ov) and at a child position (e3_ov), Option<i64> against Option<bool> in a nested join
    // (g238, g238g) and [2 of i64] against [3 of i64] (rl_len, whose typed twin is valid) keep one candidate, whose verdict rests on the
    // failed part's own record. Every other ambiguity is reported: i64 against i64 (h3e, h3, h3b), own slots (h8, perm, p1, p2,
    // sel3_order, sel3_swap, sel6), an evidence-fixed slot (pe1: y fixes T, so the name cannot
    // separate them; pe3), clauses, which are not compared (c1-c4, c7_chain, c9_mixed), and a Function Type, whose value's own header
    // decides its fit (fe: a generic reference fits both); literal-only joins (b3f) too. Each twin is Ambiguous, but pe1's typed
    // twins, whose join at x is an extra source in g<T> only, and the twins whose group relies on x's correlation (h8, p1, c1-c7, c9),
    // whose join of nested calls checked against the expected Type is no evidence: the call contract fails first (SPEC 7.4.4, G512;
    // R7-I2 f); their twins with explicit Type arguments (h8_x, c1_x-c7_x, c9_x), exempt from the contract, keep the selection's
    // ambiguity (SPEC 10.4; I2D2-67). Toward reporting, a
    // dependent record SPEC 23.1.2 allows: Equatable against Addable (c6), own slots that meet (inc_pair, c5, sel2_order) and c3_same,
    // c7_same and c8_order_chain, as dev gives. The selector rows keep their declarations' records, as p2's do; two pair slots per
    // function hit OwnershipCaseLimit_Kd (sel2_order), so no wholly valid selector form exists.
    [Theory]
    [InlineData("U1.6h-2", "n1_ov", IdentityT + FScalars + KHead + "    return f(if c => undefinedName else => identity(1))\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-2", "f2_ov", IdentityT + FTuples + KHead + "    return f((if c => identity(1) else => undefinedName, 3))\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-2", "e3_ov", IdentityT + FTuples + KHead + "    return f(if c => (identity(1), 2) else => (undefinedName, 3))\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-2", "g238", IdentityT + FOptionTuples + KD + "    return f((if c => (if d => .None else => identity(.Some(4))) else => undefinedName, 3))\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-2", "g238g", IdentityT + FOptionTuples + "func k(c1: bool, c2: bool, c3: bool, c4: bool, c5: bool, c6: bool) -> i32\n    return f((if c5 => (if c3 => .Some(6) else if c4 => (if c1 => .None else if c2 => identity(.Some(4)) else => undefinedName) else => .None) else if c6 => .Some(8) else => .None, 3))\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-2", "h3e", IdentityT + GOptionPairs + KHead + "    return g(if c => undefinedName else => identity(3), .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => identity(3), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-2", "h3e_t", IdentityT + GOptionPairs + KHead + "    return g(if c => identity(4) else => identity(3), .None)\n", "AmbiguousBinding_Kd g(if c => identity(4) else => identity(3), .None)")]
    [InlineData("U1.6h-2", "h8", IdentityT + GSlotPairs + KHead + "    return g(if c => undefinedName else => identity(3), .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => identity(3), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-2", "h8_t", IdentityT + GSlotPairs + GTwinCall, GTwinUnproven)]
    [InlineData("U1.6h-2", "h8_x", IdentityT + GSlotPairs + GTwinExplicitCall, GTwinExplicitAmbiguous)]
    [InlineData("U1.6h-2", "b3f", "func g(x: i64) -> i32 => 0\nfunc g(x: i32) -> i32 => 1\n" + KHead + "    return g(if c => (if c => 5 else => 6) else => 7)\n", "AmbiguousBinding_Kd g(if c => (if c => 5 else => 6) else => 7)")]
    [InlineData("U1.6h-5", "h3", GOptionPairs + KHead + "    return g(if c => undefinedName else => 3, .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => 3, .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-5", "h3b", "func g(x: (i64, Option<i64>)) -> i32 => 0\nfunc g(x: (i64, Option<bool>)) -> i32 => 1\n" + KHead + "    return g((if c => undefinedName else => 3, .None))\n", "AmbiguousBinding_Kd g((if c => undefinedName else => 3, .None)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-2", "h3c", "func g(x: i64, y: Option<i64>) -> i32 => 0\nfunc g(x: bool, y: Option<bool>) -> i32 => 1\n" + KHead + "    return g(if c => undefinedName else => 3, .None)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "perm", IdentityT + GPermuted + KHead + "    return g(if c => undefinedName else => identity(3), true)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => identity(3), true); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "perm_t", IdentityT + GPermuted + KHead + "    return g(if c => identity(4) else => identity(3), true)\n", "AmbiguousBinding_Kd g(if c => identity(4) else => identity(3), true)")]
    [InlineData("U1.6 cert", "p2", IdentityT + GTargetPairs + GNameCall, "AmbiguousBinding_Kd g(if c => undefinedName else => identity(3), .None); UnprovenConstraint_Kd T; UnprovenConstraint_Kd U; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "p2_t", IdentityT + GTargetPairs + GTwinCall, GTwinAmbiguous + "; UnprovenConstraint_Kd T; UnprovenConstraint_Kd U")]
    [InlineData("U1.6 cert", "p1", IdentityT + GPairWholes + GNameCall, GNameAmbiguous)]
    [InlineData("U1.6 cert", "p1_t", IdentityT + GPairWholes + GTwinCall, GTwinUnproven)]
    [InlineData("U1.6 cert", "c1", IdentityT + GEquatables + GNameCall, GNameAmbiguous)]
    [InlineData("U1.6 cert", "c1_t", IdentityT + GEquatables + GTwinCall, GTwinUnproven)]
    [InlineData("U1.6 cert", "c1_x", IdentityT + GEquatables + GTwinExplicitCall, GTwinExplicitAmbiguous)]
    [InlineData("U1.6 cert", "c2", IdentityT + GAddables + GNameCall, GNameAmbiguous)]
    [InlineData("U1.6 cert", "c2_t", IdentityT + GAddables + GTwinCall, GTwinUnproven)]
    [InlineData("U1.6 cert", "c2_x", IdentityT + GAddables + GTwinExplicitCall, GTwinExplicitAmbiguous)]
    [InlineData("U1.6 cert", "c3_order", IdentityT + GEquatableAddable + "func g<U>(x: U, y: Option<bool>) -> i32\n    U is Addable<U>\n    U is Equatable\n    return 1\n" + GNameCall, GNameAmbiguous)]
    [InlineData("U1.6 cert", "c3_t", IdentityT + GEquatableAddable + "func g<U>(x: U, y: Option<bool>) -> i32\n    U is Addable<U>\n    U is Equatable\n    return 1\n" + GTwinCall, GTwinUnproven)]
    [InlineData("U1.6 cert", "c3_x", IdentityT + GEquatableAddable + "func g<U>(x: U, y: Option<bool>) -> i32\n    U is Addable<U>\n    U is Equatable\n    return 1\n" + GTwinExplicitCall, GTwinExplicitAmbiguous)]
    [InlineData("U1.6 cert", "c3_same", IdentityT + GEquatableAddable + "func g<U>(x: U, y: Option<bool>) -> i32\n    U is Equatable\n    U is Addable<U>\n    return 1\n" + GNameCall, GNameAmbiguous)]
    [InlineData("U1.6 cert", "c4", IdentityT + GClauseSlots + GSlotsNameCall, GSlotsNameAmbiguous)]
    [InlineData("U1.6 cert", "c4_t", IdentityT + GClauseSlots + GSlotsTwinCall, GSlotsTwinUnproven)]
    [InlineData("U1.6 cert", "c4_x", IdentityT + GClauseSlots + GSlotsTwinExplicitCall, GSlotsTwinExplicitAmbiguous)]
    [InlineData("U1.6 cert", "c7_chain", IdentityT + GChain + "func g<U, W>(x: U, y: Option<W>, z: Option<bool>) -> i32\n    U is Addable<W>\n    return 1\n" + GSlotsNameCall, GSlotsNameAmbiguous)]
    [InlineData("U1.6 cert", "c7_t", IdentityT + GChain + "func g<U, W>(x: U, y: Option<W>, z: Option<bool>) -> i32\n    U is Addable<W>\n    return 1\n" + GSlotsTwinCall, GSlotsTwinUnproven)]
    [InlineData("U1.6 cert", "c7_x", IdentityT + GChain + "func g<U, W>(x: U, y: Option<W>, z: Option<bool>) -> i32\n    U is Addable<W>\n    return 1\n" + GSlotsTwinExplicitCall, GSlotsTwinExplicitAmbiguous)]
    [InlineData("U1.6 cert", "c7_same", IdentityT + GChain + GChainB + GSlotsNameCall, GSlotsNameAmbiguous)]
    [InlineData("U1.6 cert", "c8_order_chain", IdentityT + "func g<T, X>(x: T, y: Option<X>, z: Option<i64>) -> i32\n    X is Equatable\n    T is Addable<X>\n    return 0\n" + GChainB + GSlotsNameCall, GSlotsNameAmbiguous)]
    [InlineData("U1.6 cert", "c9_mixed", IdentityT + GMixed + GSlotsNameCall, GSlotsNameAmbiguous)]
    [InlineData("U1.6 cert", "c9_t", IdentityT + GMixed + GSlotsTwinCall, GSlotsTwinUnproven)]
    [InlineData("U1.6 cert", "c9_x", IdentityT + GMixed + GSlotsTwinExplicitCall, GSlotsTwinExplicitAmbiguous)]
    [InlineData("U1.6 cert", "c5", IdentityT + GDuplicateHeads + GNameCall, GNameAmbiguous)]
    [InlineData("U1.6 cert", "c5_t", IdentityT + GDuplicateHeads + GTwinCall, GTwinUnproven)]
    [InlineData("U1.6 cert", "c5_x", IdentityT + GDuplicateHeads + KHead + "    return g<i64, i64, i64>(if c => identity(4) else => identity(3), .None)\n", "AmbiguousBinding_Kd g<i64, i64, i64>(if c => identity(4) else => identity(3), .None)")]
    [InlineData("U1.6 cert", "c6", IdentityT + GDifferentClauses + GNameCall, GNameAmbiguous)]
    [InlineData("U1.6 cert", "c6_t", IdentityT + GDifferentClauses + GTwinCall, GTwinUnproven)]
    [InlineData("U1.6 cert", "c6_x", IdentityT + GDifferentClauses + GTwinExplicitCall, GTwinExplicitAmbiguous)]
    [InlineData("U1.6 cert", "sel3_order", IdentityT + GSelectorA + "func g<V, p/W>(x: (V, W), y: Option<bool>) -> i32 => 1\n" + KHead + "    return g(if c => undefinedName else => (identity(3), identity(4)), .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => (identity(3), identity(4)), .None); UnprovenConstraint_Kd T; UnprovenConstraint_Kd W; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "sel3_t", IdentityT + GSelectorA + "func g<V, p/W>(x: (V, W), y: Option<bool>) -> i32 => 1\n" + KHead + "    return g(if c => (identity(5), identity(6)) else => (identity(3), identity(4)), .None)\n", "AmbiguousBinding_Kd g(if c => (identity(5), identity(6)) else => (identity(3), identity(4)), .None); UnprovenConstraint_Kd T; UnprovenConstraint_Kd W")]
    [InlineData("U1.6 cert", "sel3_swap", IdentityT + GSelectorA + "func g<V, p/W>(x: (W, V), y: Option<bool>) -> i32 => 1\n" + KHead + "    return g(if c => undefinedName else => (identity(3), identity(4)), .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => (identity(3), identity(4)), .None); UnprovenConstraint_Kd T; UnprovenConstraint_Kd W; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "sel3_swap_t", IdentityT + GSelectorA + "func g<V, p/W>(x: (W, V), y: Option<bool>) -> i32 => 1\n" + KHead + "    return g((identity(3), identity(4)), .None)\n", "AmbiguousBinding_Kd g((identity(3), identity(4)), .None); UnprovenConstraint_Kd T; UnprovenConstraint_Kd W")]
    [InlineData("U1.6 cert", "sel2_order", IdentityT + GPairSlots + KHead + "    return g(if c => undefinedName else => (identity(3), identity(4)), .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => (identity(3), identity(4)), .None); " + GPairSlotRecords + "; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "sel2_t", IdentityT + GPairSlots + KHead + "    return g(if c => (identity(5), identity(6)) else => (identity(3), identity(4)), .None)\n", "AmbiguousBinding_Kd g(if c => (identity(5), identity(6)) else => (identity(3), identity(4)), .None); " + GPairSlotRecords)]
    [InlineData("U1.6 cert", "sel6_whole_join", IdentityT + GWholeSelector + "func g<V, p/W>(x: (V, p/W), y: Option<bool>) -> i32 => 1\n" + KM + "    return g(if c => undefinedName else => (identity(3), m), .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => (identity(3), m), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "sel6_swap", IdentityT + GWholeSelector + "func g<p/W, V>(x: (p/W, V), y: Option<bool>) -> i32 => 1\n" + KM + "    return g(if c => undefinedName else => (identity(3), m), .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => (identity(3), m), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "sel6_t", IdentityT + GWholeSelector + "func g<V, p/W>(x: (V, p/W), y: Option<bool>) -> i32 => 1\n" + KM + "    return g(if c => (identity(4), m) else => (identity(3), m), .None)\n", "AmbiguousBinding_Kd g(if c => (identity(4), m) else => (identity(3), m), .None)")]
    [InlineData("U1.6 cert", "pe1", GEvidenceFixed + "func g<U>(x: Option<i64>, y: U, z: Option<bool>) -> i32 => 1\n" + KV + "    return g(if c => undefinedName else => .None, v, .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => .None, v, .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "pe1_t", GEvidenceFixed + "func g<U>(x: Option<i64>, y: U, z: Option<bool>) -> i32 => 1\n" + "func k(c: bool, v: i64, w: Option<i64>) -> i32\n    return g(if c => w else => .None, v, .None)\n", "UnprovenAcquisitionCorrelation_Kd g(if c => w else => .None, v, .None)")]
    [InlineData("U1.6 cert", "pe1_d", GEvidenceFixed + "func g<U>(x: Option<i64>, y: U, z: Option<bool>) -> i32 => 1\n" + "func k(c: bool, v: i64, w: Option<bool>) -> i32\n    return g(if c => w else => .None, v, .None)\n", "UnprovenAcquisitionCorrelation_Kd g(if c => w else => .None, v, .None)")]
    [InlineData("U1.6 cert", "pe3", GEvidenceFixed + "func g<U>(x: Option<U>, y: U, z: Option<bool>) -> i32 => 1\n" + KV + "    return g(if c => undefinedName else => .None, v, .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => .None, v, .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "pe3_t", GEvidenceFixed + "func g<U>(x: Option<U>, y: U, z: Option<bool>) -> i32 => 1\n" + "func k(c: bool, v: i64, w: Option<i64>) -> i32\n    return g(if c => w else => .None, v, .None)\n", "AmbiguousBinding_Kd g(if c => w else => .None, v, .None)")]
    [InlineData("U1.6 cert", "fe", IdentityT + FFunctions + KHead + "    return f(if c => undefinedName else => idg, .None)\n", "AmbiguousBinding_Kd f(if c => undefinedName else => idg, .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "fe_t", IdentityT + FFunctions + KHead + "    return f(if c => idg else => idg, .None)\n", "AmbiguousBinding_Kd f(if c => idg else => idg, .None)")]
    [InlineData("U1.6 cert", "rh_head", IdentityT + GHeads + KHead + "    return g(if c => undefinedName else => identity(.None), .None)\n", "UnboundTypeArgument_Kd identity(.None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "rh_head_t", IdentityT + GHeads + "func k(c: bool, o: Option<i64>) -> i32\n    return g(if c => o else => identity(.None), .None)\n", "")]
    [InlineData("U1.6 cert", "rl_len", IdentityT + GLengths + KHead + "    return g(if c => undefinedName else => identity([1, 2]), .None)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "rl_len_t", IdentityT + GLengths + "func k(c: bool, a: [2 of i64]) -> i32\n    return g(if c => a else => identity([1, 2]), .None)\n", "")]
    [InlineData("U1.6 cert", "inc_pair", IdentityT + GIncPairs + KHead + "    return g(if c => undefinedName else => (identity(3), identity(4)), .None)\n", "AmbiguousBinding_Kd g(if c => undefinedName else => (identity(3), identity(4)), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "inc_pair_t", IdentityT + GIncPairs + KHead + "    return g((3, true), .None)\n", "")]
    [InlineData("U1.6 cert", "cnt", IdentityT + GCounts + GNameCall, "AmbiguousBinding_Kd g(if c => undefinedName else => identity(3), .None); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6 cert", "cnt_t", IdentityT + GCounts + KHead + "    return g(true, .None)\n", "")]
    public void AnAmbiguityRestsOnlyWhereTheKeptCandidatesDifferAtAFailedPart(string unit, string form, string body, string records)
        => AssertRecords($"{form} [{unit}]", body, records, null);

    // U1.6h-3 (SPEC 23.1.2, 14.9.2, 10.5.1): a failed source takes no part in its join's kind; the join records it as its cause and
    // rests on it at its verdict (DecideRest), so its siblings keep their kinds and meet the selected candidate's Type: identity(4) and
    // 8 at bool give their own records beside the name's (fp2_root_deferred, fp2_tupleElem_deferred, fp_seed_g026m), a Tuple join fits
    // no candidate whatever the name is (n1_typ), and a slot no failed part sits at is recorded (h5, as h4b). The join no longer binds
    // its literal at its default without a Type, so a default that cannot hold it writes nothing (lit_big; its twin lit_big_t is
    // valid), and a waited Closure's body is bound, so its own error is reported (clo_body, clo_body_typed; and clo_body_t, whose
    // Closure fits ap's `(i64) -> i64` beside twice: SPEC 14.9.2 step 1, DECISIONS R7-M212). An unselected call publishes only what its waiting join judged (B4): the literal-only and Tuple joins b3a-b3e keep
    // their call's record alone. Over f(i64) and f(bool) a literal source removes f(bool), so h2_ovl_lit, n5, n4c and n4 keep one
    // candidate and the name's record alone, as h2_one (the kept-candidates rule of AnAmbiguityRestsOnlyWhereTheKeptCandidatesDiffer);
    // the join, Dependent with the literal's candidate, is typed i64 (G103 C), so `let s: bool = r` gives its own record in h2_one and
    // h2_ovl_lit (fail-before: lost, as every repair selects f(i64) or none).
    [Theory]
    [InlineData("U1.6h-3", "fp2_root_deferred", IdentityT + GBool1 + "func k(c: bool, d: bool, x: i64) -> i32\n    return f(if c => (if d => undefinedName else => identity(4)) else => 8)\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => identity(4)) else => 8); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3", "fp2_tupleElem_deferred", IdentityT + "func f(x: (bool, i32)) -> i32 => 1\nfunc k(c: bool, d: bool, x: i64) -> i32\n    return f((if c => (if d => undefinedName else => identity(4)) else => 8, 3))\n", "NoApplicableOverload_Kd f((if c => (if d => undefinedName else => identity(4)) else => 8, 3)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3", "fp_seed_g026m", IdentityT + GBool1 + KD + "    return f(if c => (if d => undefinedName else => identity(4)) else => 8)\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => identity(4)) else => 8); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3", "n1_typ", IdentityT + FScalars + KX + "    return f(if c => (undefinedName, 1) else => (x, 2)).0\n", "NoApplicableOverload_Kd f(if c => (undefinedName, 1) else => (x, 2)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3", "h5", "func h<T>(x: (i64, Option<T>)) -> i32 => 0\n" + KHead + "    return h(if c => (undefinedName, .None) else => (3, .None))\n", "UnboundTypeArgument_Kd h(if c => (undefinedName, .None) else => (3, .None)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3", "lit_big", "func f(x: u128) -> i32 => 0\n" + KHead + "    return f(if c => undefinedName else => 100000000000000000000)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3", "lit_big_t", "func f(x: u128) -> i32 => 0\nfunc k(c: bool, y: u128) -> i32\n    return f(if c => y else => 100000000000000000000)\n", "")]
    [InlineData("U1.6h-3", "clo_body", ApI64 + KHead + "    return ap(if c => undefinedName else => func [] (v) => undefinedBody)\n", "UnresolvedBinding_Kd undefinedBody; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3", "clo_body_typed", ApI64 + KHead + "    return ap(if c => undefinedName else => func [] (v: i64) -> i64 => undefinedBody)\n", "UnresolvedBinding_Kd undefinedBody; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3", "clo_body_t", ApI64 + "func twice(v: i64) -> i64 => v\n" + KHead + "    return ap(if c => twice else => func [] (v) => undefinedBody)\n", "UnresolvedBinding_Kd undefinedBody")]
    [InlineData("U1.6h-3", "b3a", GBool1 + KHead + "    return f(if c => 5 else => 2.5)\n", "NoApplicableOverload_Kd f(if c => 5 else => 2.5)")]
    [InlineData("U1.6h-3", "b3b", "func f(x: (bool, i64)) -> i32 => 1\n" + KX + "    return f(if c => (5, x) else => (2.5, x))\n", "NoApplicableOverload_Kd f(if c => (5, x) else => (2.5, x))")]
    [InlineData("U1.6h-3", "b3c", "func g(x: (f64, Option<i64>)) -> i32 => 0\nfunc g(x: (f64, Option<bool>)) -> i32 => 1\n" + KHead + "    return g(if c => (5, .None) else => (2.5, .None))\n", "NoApplicableOverload_Kd g(if c => (5, .None) else => (2.5, .None))")]
    [InlineData("U1.6h-3", "b3d", "func h<T>(x: (i64, Option<T>)) -> i32 => 0\n" + KHead + "    return h(if c => (3, .None) else => (4, .None))\n", "UnboundTypeArgument_Kd h(if c => (3, .None) else => (4, .None))")]
    [InlineData("U1.6h-3", "b3e", "func f(x: (bool, i64)) -> i32 => 1\nfunc k(c: bool, d: bool, x: i64) -> i32\n    return f(if c => (if d => (5, x) else => (2.5, x)) else => (7, x))\n", "NoApplicableOverload_Kd f(if c => (if d => (5, x) else => (2.5, x)) else => (7, x))")]
    [InlineData("U1.6h-3'", "h2_one", "func f(x: i64) -> i64 => x\n" + KHead + "    let r = f(if c => undefinedName else => 8)\n    let s: bool = r\n    return 0\n", "TypeMismatch_Kd r; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3'", "h2_ovl_lit", "func f(x: i64) -> i64 => x\nfunc f(x: bool) -> bool => x\n" + KHead + "    let r = f(if c => undefinedName else => 8)\n    let s: bool = r\n    return 0\n", "TypeMismatch_Kd r; UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3'", "n5", "func f(x: i64) -> i64 => x\nfunc f(x: bool) -> bool => x\n" + KHead + "    let r = f(if c => undefinedName else => 8)\n    return 0\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3'", "n4c", "func f(x: i64) -> i64 => x\nfunc f(x: bool) -> bool => x\n" + KD + "    let r = f(if c => (if d => undefinedName else => 8) else => 9)\n    return 0\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3'", "n4", "func f(x: i64) -> i64 => x\nfunc f(x: bool) -> bool => x\nfunc k(c: bool, d: bool, e: bool) -> i32\n    let r = f(if c => (if d => (if e => undefinedName else => 7) else => 8) else => 9)\n    return 0\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3'", "h2_ok", "func f(x: i64) -> i64 => x\nfunc f(x: bool) -> bool => x\n" + KHead + "    let r = f(if c => 7 else => 8)\n    let s: i64 = r\n    return 0\n", "")]
    [InlineData("U1.6h-3'", "fp1_joinChildTuple_literal", "func f(x: (bool, i32)) -> i32 => 1\n" + KX + "    return f(if c => (undefinedName, 3) else => (8, 4))\n", "NoApplicableOverload_Kd f(if c => (undefinedName, 3) else => (8, 4)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3'", "fp1_joinChildTuple_typed", "func f(x: (bool, i32)) -> i32 => 1\n" + KX + "    return f(if c => (undefinedName, 3) else => (x, 4))\n", "NoApplicableOverload_Kd f(if c => (undefinedName, 3) else => (x, 4)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-3'", "g259", "func f(x: (bool, i32)) -> i32 => 1\nfunc k(c1: bool, c2: bool) -> i32\n    return f(if c2 => (4, 4) else => ((if c1 => undefinedName else => 3), 3))\n", "NoApplicableOverload_Kd f(if c2 => (4, 4) else => ((if c1 => undefinedName else => 3), 3)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-5", "fp1_root_literal", GBool1 + KX + "    return f(if c => undefinedName else => 8)\n", "NoApplicableOverload_Kd f(if c => undefinedName else => 8); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-5", "fp_seed_g026m2", GBool1 + KHead + "    return f(if c => undefinedName else => 8)\n", "NoApplicableOverload_Kd f(if c => undefinedName else => 8); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-5", "fp1_tupleElem_literal", "func f(x: (bool, i32)) -> i32 => 1\n" + KX + "    return f((if c => undefinedName else => 8, 3))\n", "NoApplicableOverload_Kd f((if c => undefinedName else => 8, 3)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-5", "fp2_root_inlit_literal", GBool1 + KD + "    return f(if c => (if d => undefinedName else => 5) else => 8)\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => 5) else => 8); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-5", "fp2_tupleElem_inlit_literal", "func f(x: (bool, i32)) -> i32 => 1\n" + KD + "    return f((if c => (if d => undefinedName else => 5) else => 8, 3))\n", "NoApplicableOverload_Kd f((if c => (if d => undefinedName else => 5) else => 8, 3)); UnresolvedBinding_Kd undefinedName")]
    public void AFailedSourceRestsItsJoinOnlyAtItsVerdict(string unit, string form, string body, string records)
        => AssertRecords($"{form} [{unit}]", body, records, null);

    // G368 (1) (SPEC 14.9.2 step 2, 10.5.1, 23.1.2; DECISIONS BU-78 as amended): a typed join, one of whose sources supplied a candidate
    // and one failed, is its call's Join, as a literal one is (site 4): the call selects with the failed part a wildcard, and the
    // typed source meets the selected candidate's Type on its own, at a named and a value call, a Tuple and an array element and beside a
    // failed operator source. A typed join nested in it rests at its verdict, and its typed sources meet the selected Type when the root
    // binds it (BindWaitedSources: a resting join's bound sources keep their records), also where every typed part lies in nested joins
    // (two_nested, nested_failed, nested_never, tuple_two_nested). Such a nested join waits for its position, so its typed sources meet
    // the call's Type under its one candidate (SPEC 14.9.2 step 1, DECISIONS R7-M212): x (i64) does not adapt to bool, and the call has
    // no applicable candidate (two_nested, nested_failed, tuple_two_nested; nested_never, as w2). An inner literal that fits the tree's
    // own Type then meets the selected
    // one too, a dependent record rule W allows (inlit_fb's 5, deferred_fb's identity(4), nested_typed_fb's 8). Its twins: the name
    // repaired as `true` (w1) and as Never (w2) leave x, which does not adapt to the one candidate's bool, so the call has no applicable
    // candidate (10.5.1; PLAN G924 AF-3b, design-af3 R2.1); x fitting the one candidate (fi) keeps the name's record alone, and a literal
    // sibling (lit_sib) is checked at the one candidate's bool, which 8 does not fit (12.3), so the call has none. Over f(i64) and f(bool)
    // x removes f(bool), so fov keeps one candidate and the name's record alone (the kept-candidates rule of
    // AnAmbiguityRestsOnlyWhereTheKeptCandidatesDiffer). Outside a call's argument probe no call decides such a join later, so it
    // decides alone at step 2 (DECISIONS R7-M212): as an array or Dictionary literal's element beside a literal, x's i64 is the
    // element Type (SPEC 4.3) and the name's record stands alone (fa1-arr, fa1-arrl, fa1-dict).
    [Theory]
    [InlineData("fb", GBool1 + KX + "    return f(if c => undefinedName else => x)\n", "NoApplicableOverload_Kd f(if c => undefinedName else => x); UnresolvedBinding_Kd undefinedName")]
    [InlineData("value_fb", "func fh(x: bool) -> i32 => 0\n" + KX + "    let h = fh\n    return h(if c => undefinedName else => x)\n", "TypeMismatch_Kd x; UnresolvedBinding_Kd undefinedName")]
    [InlineData("tupleElem_fb", "func f(x: (bool, i32)) -> i32 => 1\n" + KX + "    return f((if c => undefinedName else => x, 3))\n", "NoApplicableOverload_Kd f((if c => undefinedName else => x, 3)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("arrayElem_fb", "func f(x: Array<bool>) -> i32 => 1\n" + KX + "    return f([if c => undefinedName else => x, true])\n", "NoApplicableOverload_Kd f([if c => undefinedName else => x, true]); UnresolvedBinding_Kd undefinedName")]
    [InlineData("inlit_fb", GBool1 + KDX + "    return f(if c => (if d => undefinedName else => 5) else => x)\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => 5) else => x); UnresolvedBinding_Kd undefinedName")]
    [InlineData("deferred_fb", IdentityT + GBool1 + KDX + "    return f(if c => (if d => undefinedName else => identity(4)) else => x)\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => identity(4)) else => x); UnresolvedBinding_Kd undefinedName")]
    [InlineData("nested_typed_fb", GBool1 + KDX + "    return f(if c => (if d => undefinedName else => x) else => 8)\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => x) else => 8); UnresolvedBinding_Kd undefinedName")]
    [InlineData("nested_two_typed_fb", GBool1 + "func k(c: bool, d: bool, x: i64, y: i64) -> i32\n    return f(if c => (if d => undefinedName else => x) else => y)\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => x) else => y); UnresolvedBinding_Kd undefinedName")]
    [InlineData("nested_tupleElem_fb", "func f(x: (bool, i32)) -> i32 => 1\n" + KDX + "    return f((if c => (if d => undefinedName else => x) else => 8, 3))\n", "NoApplicableOverload_Kd f((if c => (if d => undefinedName else => x) else => 8, 3)); UnresolvedBinding_Kd undefinedName")]
    [InlineData("two_nested", GBool1 + KDEX + "    return f(if c => (if d => undefinedName else => x) else => (if e => undefinedName2 else => x))\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => x) else => (if e => undefinedName2 else => x)); UnresolvedBinding_Kd undefinedName; UnresolvedBinding_Kd undefinedName2")]
    [InlineData("nested_failed", GBool1 + KDX + "    return f(if c => (if d => undefinedName else => x) else => undefinedName2)\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => x) else => undefinedName2); UnresolvedBinding_Kd undefinedName; UnresolvedBinding_Kd undefinedName2")]
    [InlineData("nested_never", "func stop() -> Never => $abort(\"stop\")\n" + GBool1 + KDX + "    return f(if c => (if d => undefinedName else => x) else => stop())\n", "NoApplicableOverload_Kd f(if c => (if d => undefinedName else => x) else => stop()); UnresolvedBinding_Kd undefinedName")]
    [InlineData("tuple_two_nested", "func f(x: (bool, i32)) -> i32 => 1\n" + KDEX + "    return f((if c => (if d => undefinedName else => x) else => (if e => undefinedName2 else => x), 3))\n", "NoApplicableOverload_Kd f((if c => (if d => undefinedName else => x) else => (if e => undefinedName2 else => x), 3)); UnresolvedBinding_Kd undefinedName; UnresolvedBinding_Kd undefinedName2")]
    [InlineData("operator_fb", GBool1 + KX + "    return f(if c => 1 + true else => x)\n", "NoApplicableOverload_Kd f(if c => 1 + true else => x); NonNumericOperand_Kd 1 + true")]
    [InlineData("fov", FScalars + KX + "    return f(if c => undefinedName else => x)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("fi", "func f(x: i64) -> i32 => 0\n" + KX + "    return f(if c => undefinedName else => x)\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("lit_sib", GBool1 + "func k(c: bool, d: bool, x: bool) -> i32\n    return f(if c => undefinedName else if d => x else => 8)\n", "NoApplicableOverload_Kd f(if c => undefinedName else if d => x else => 8); UnresolvedBinding_Kd undefinedName")]
    [InlineData("w1", GBool1 + KX + "    return f(if c => true else => x)\n", "NoApplicableOverload_Kd f(if c => true else => x)")]
    [InlineData("w2", "func stop() -> Never => $abort(\"stop\")\n" + GBool1 + KX + "    return f(if c => stop() else => x)\n", "NoApplicableOverload_Kd f(if c => stop() else => x)")]
    [InlineData("fa1-arr", KX + "    let a = [if c => undefinedName else => x, 1]\n    return 0\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("fa1-arrl", KX + "    let a = [1, if c => undefinedName else => x]\n    return 0\n", "UnresolvedBinding_Kd undefinedName")]
    [InlineData("fa1-dict", KX + "    let m = [\"a\": if c => undefinedName else => x, \"b\": 1]\n    return 0\n", "UnresolvedBinding_Kd undefinedName")]
    public void ATypedJoinWithAFailedSourceIsItsCallsJoin(string form, string body, string records)
        => AssertRecords($"{form} [G368 (1)]", body, records, null);

    // U1.6h-4 (SPEC 14.9.2 steps 1-3, 10.5.1, 23.1.2; DECISIONS R7-M212): a failed source takes no part in whether its join's sources
    // await (SourcesAwait, BoundSince), and one that fails when its join decides is the join's cause. At f's argument every nested join
    // holding a part that awaits the call waits for its position, so the anonymous functions are checked at f's `(bool) -> bool` under its
    // one candidate, never at twice's Item Type, and twice, which no erasure fits there, leaves f no applicable candidate: g192 keeps the
    // call's record beside the name's. Its twins: without the name (t1), with C2's header at (bool) -> bool (t2), with twice (t3) or an
    // unwritten header (t4) for C2; each has the call's record (and the name's), and no record at an anonymous function.
    [Theory]
    [InlineData("U1.6h-4", "g192", "undefinedName", "func [] (v: i64) -> i64 => v", "NoApplicableOverload_Kd f(label lp: if c3 => (if c2 => twice else => (if c1 => undefinedName else => func [] (v) => v)) else => func [] (v: i64) -> i64 => v); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-4", "g192t1", "twice", "func [] (v: i64) -> i64 => v", "NoApplicableOverload_Kd f(label lp: if c3 => (if c2 => twice else => (if c1 => twice else => func [] (v) => v)) else => func [] (v: i64) -> i64 => v)")]
    [InlineData("U1.6h-4", "g192t2", "undefinedName", "func [] (v: bool) -> bool => v", "NoApplicableOverload_Kd f(label lp: if c3 => (if c2 => twice else => (if c1 => undefinedName else => func [] (v) => v)) else => func [] (v: bool) -> bool => v); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-4", "g192t3", "undefinedName", "twice", "NoApplicableOverload_Kd f(label lp: if c3 => (if c2 => twice else => (if c1 => undefinedName else => func [] (v) => v)) else => twice); UnresolvedBinding_Kd undefinedName")]
    [InlineData("U1.6h-4", "g192t4", "undefinedName", "func [] (v) => v", "NoApplicableOverload_Kd f(label lp: if c3 => (if c2 => twice else => (if c1 => undefinedName else => func [] (v) => v)) else => func [] (v) => v); UnresolvedBinding_Kd undefinedName")]
    public void AFailedSourceTakesNoPartInWhetherItsJoinAwaits(string unit, string form, string inner, string outer, string records)
        => AssertRecords(
            $"{form} [{unit}]",
            $"{Twice}func f(x: (bool) -> bool) -> i32 => 1\nfunc k(c1: bool, c2: bool, c3: bool) -> i32\n    return f(label lp: if c3 => (if c2 => twice else => (if c1 => {inner} else => func [] (v) => v)) else => {outer})\n",
            records,
            null);

    // G103 R1 option C (SPEC 14.9.2, 23.1.2; DECISIONS BU-79): a Dependent join one of whose sources supplied a candidate, with none
    // pending, completes with the Type it formed, so the checks that read it report their own records: the result's (P10, L6 of typed parts,
    // and N3 above a nested join resting on its failed part), the operator's (T3) and the double move's (T7). D1v is D1's valid twin. A join
    // whose sources supply no candidate (P1n, P11; in D1 and L1 to L5 literals, or values with no Type but their own (step 3), stand beside
    // the failed one) or whose Type is its annotation's (P1f) keeps the names' records alone. An enclosing join is
    // such a reader (R7-I2 g-3): the nested join supplies it the Type it formed, at which a literal sibling is checked (N1, N1n: no
    // record beside the failed source's) and with which a typed sibling conflicts at the enclosing join (N2); its own formed Type is read
    // as any join's (N3), and under a call it waits for the parameter Type, which the nested join's typed source does not fit (N4).
    [Theory]
    [InlineData("P10", "func f(c: bool, x: bool) -> i32\n    let v = if c => undefinedName else => x\n    return v\n", "TypeMismatch_Kd v; UnresolvedBinding_Kd undefinedName")]
    [InlineData("T3", "func f(c: bool) -> i32\n    return (if c => undefinedName else => 1) + true\n", "NonNumericOperand_Kd (if c => undefinedName else => 1) + true; UnresolvedBinding_Kd undefinedName")]
    [InlineData("T7", "func take(v: string) -> i32 => 0\nfunc f(c: bool, s: string) -> i32\n    return other + (if c => take(s@move) + take(s@move) else => missing)\n", "MovedPlace_Kd s; UnresolvedBinding_Kd missing; UnresolvedBinding_Kd other")]
    [InlineData("D1", "func f(c: bool, d: bool) -> bool\n    let v = if c => (if d => 1 else => missing) else => missing2\n    return v\n", "UnresolvedBinding_Kd missing; UnresolvedBinding_Kd missing2")]
    [InlineData("L1", "func f(c: bool) -> i64\n    let v = if c => 0 else => missing\n    return v\n", "UnresolvedBinding_Kd missing")]
    [InlineData("L2", "func f(c: bool) -> i64\n    let v = if c => (1, 2) else => missing\n    return v.0\n", "UnresolvedBinding_Kd missing")]
    [InlineData("L3", "func make<T>(v: T) -> T => v@move\nfunc f(c: bool) -> i64\n    let v = if c => make(1) else => missing\n    return v\n", "UnresolvedBinding_Kd missing")]
    [InlineData("L4", "func f(c: bool) -> i64\n    let v = func [] (d: bool) => if d => 1 else => missing\n    return v(c)\n", "UnresolvedBinding_Kd missing")]
    [InlineData("L5", "func f(c: bool, d: bool) -> i64\n    let v = if c => 1 else => (if d => 2 else => missing)\n    return v\n", "UnresolvedBinding_Kd missing")]
    [InlineData("L6", "func f(c: bool, x: i64) -> bool\n    let v = if c => (x, x) else => missing\n    return v.1\n", "TypeMismatch_Kd v.1; UnresolvedBinding_Kd missing")]
    [InlineData("D1v", "func f(c: bool, d: bool) -> i32\n    let v = if c => (if d => 1 else => 2) else => 3\n    return v\n", "")]
    [InlineData("N1", "func f(c: bool, d: bool, x: i64)\n    let v = if c => (if d => x else => missing) else => 1\n", "UnresolvedBinding_Kd missing")]
    [InlineData("N1n", "func f(c: bool, d: bool, t: (i64, i32))\n    let v = if c => (if d => t.0 else => null) else => 1\n", "UnresolvedBinding_Kd null")]
    [InlineData("N2", "func f(c: bool, d: bool, x: i64, y: i32)\n    let v = if c => (if d => x else => missing) else => y\n", "TypeMismatch_Kd if c => (if d => x else => missing) else => y; UnresolvedBinding_Kd missing")]
    [InlineData("N3", "func f(c: bool, d: bool, x: i64) -> bool\n    let v = if c => (if d => x else => missing) else => missing2\n    return v\n", "TypeMismatch_Kd v; UnresolvedBinding_Kd missing; UnresolvedBinding_Kd missing2")]
    [InlineData("N4", "func use(v: i32) => ()\nfunc f(c: bool, d: bool, t: (i64, i32))\n    use(if c => (if d => t.0 else => null) else => missing)\n", "TypeMismatch_Kd (if d => t.0 else => null); UnresolvedBinding_Kd missing; UnresolvedBinding_Kd null")]
    [InlineData("P1f", "func f(c: bool)\n    let v: i32 = if c => 1 else => missing\n", "UnresolvedBinding_Kd missing")]
    [InlineData("P1n", "func f(c: bool) -> i32\n    let v: i32 = if c => missing else => missing2\n    return v\n", "UnresolvedBinding_Kd missing; UnresolvedBinding_Kd missing2")]
    [InlineData("P11", "func f(c: bool) -> Option<i32>\n    let v: i32 = try missing()\n    return .Some(v)\n", "UnresolvedBinding_Kd missing")]
    public void ADependentJoinWithACandidateIsTypedByTheTypeItFormed(string form, string body, string records)
        => AssertRecords($"{form} [G103 C]", body, records, null);

    // SPEC 14.9.1, 14.9.2, 23.1.2 (DECISIONS BU-78): a body that the parser refused is a failed source of its join, as an unknown name is, at any
    // depth: the join has the Type that its other sources formed, so the check of a later line that reads it reports its own record (P10).
    // Where the other arm leaves or has a literal alone, no source supplies a candidate, and a later line reports its independent failures alone.
    [Theory]
    [InlineData("a match's arm", "func rule(level: i32) -> i32\n    let strict = match level\n        0 => true\n        else => false\n    return strict\n", "ExpectedSyntax_Kd: else => false | TypeMismatch_Kd: return strict")]
    [InlineData("an if's else", "func limit(size: i32) => ()\nfunc rule(level: i32)\n    let strict = if level == 0 => true else false\n    limit(strict)\n", "ExpectedSyntax_Kd: let strict = if level == 0 => true else false | NoApplicableOverload_Kd: limit(strict)")]
    [InlineData("a literal alone", "func rule(level: i32, sizes: ref/Array<i32>) -> isize\n    let count = match level\n        0 => 0\n        else => sizes.length\n    return count\n", "ExpectedSyntax_Kd: else => sizes.length")]
    [InlineData("in a nested join", "func rule(level: i32, wide: i64, strict: bool) -> i64\n    let size = if strict => (if level == 0 => 1 else wide) else => 3\n    return size\n", "ExpectedSyntax_Kd: let size = if strict => (if level == 0 => 1 else wide) else => 3")]
    [InlineData("in an array's element", "func rule(level: i32, wide: i64) -> i64\n    let sizes = [if level == 0 => 1 else wide]\n    return sizes[0]\n", "ExpectedSyntax_Kd: let sizes = [if level == 0 => 1 else wide]")]
    [InlineData("the other arm leaves", "func rule(level: i32) -> i32\n    match level\n        0 => return 1\n        else => 5\n    let text = \"a\"\n    let other: i32 = text\n    return other\n", "ExpectedSyntax_Kd: else => 5 | TypeMismatch_Kd: let other: i32 = text")]
    public void ABodyThatTheParserRefusedIsAFailedSourceOfItsJoin(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // SPEC 14.9.1, 14.9.2 step 2 (R7-I2 g-3): a source no join collects is its join's source all the same, by its form. A recovery is
    // bound without its meaning (DIAGNOSTICS §4.3): a misplaced nested `if` (MisplacedSyntax_Kd) as a body value (ra1-ra3) or a `return`
    // operand (ra6), and a transfer the parser kept with its operand (TransferOperandExpected_Kd), `return : 1` (ra4) and `exit : 1` (ra5).
    // A recovery's program does not parse clean, so the records are positions. The pa rows' arms, over an unproven Subject Type
    // (UnprovenConstraint_Kd at `Bx<U>`), were such sources until PLAN G2104 bound them (dev: Unsupported_Kd at the arm besides): collected,
    // they give their joins what their forms gave. The literal beside `r` makes the enclosing join i32 (step 2's read Type), so `return v`
    // does not fit ref/i32 (pa1), `same(v, x)` applies (pa2) and `keepu(v@move)` does not (pa3); so does a literal join in the arm (pa5).
    // A transfer in the arm is its target's source: `return 1` its anonymous function's (pa4), `exit 1` its loop's (pa6).
    [Theory]
    [InlineData("pa1", "func f1<U>(d: i32, value: Bx<U>, r: ref/i32) -> ref/i32\n    let v = match d\n        0 => match value\n            _ => 1\n        _ => r\n    return v\n", "UnprovenConstraint@5:27 ComparisonLoanConflict@6:5 UnsatisfiedOriginRelation@10:12")]
    [InlineData("pa2", "func f2<U>(d: i32, value: Bx<U>, r: ref/i32, x: i32) -> ()\n    let v = match d\n        0 => match value\n            _ => 1\n        _ => r\n    same(v, x)\n", "UnprovenConstraint@5:27")]
    [InlineData("pa3", "func f3<U>(d: i32, value: Bx<U>, r: uniq/i32) -> ()\n    let v = match d\n        0 => match value\n            _ => 1\n        _ => r@move\n    keepu(v@move)\n", "UnprovenConstraint@5:27 NoApplicableOverload@10:5")]
    [InlineData("pa4", "func f4<U>(value: Bx<U>, r: ref/i32, x: i32) -> ()\n    let g = func ()\n        match value\n            _ => return 1\n        return r\n    same(g(), x)\n", "UnprovenConstraint@5:19 TransferRequired@6:13")]
    [InlineData("pa5", "func f5<U>(c: bool, d: i32, value: Bx<U>, r: ref/i32, x: i32) -> ()\n    let v = match d\n        0 => match value\n            _ => if c => 1 else => 2\n        _ => r\n    same(v, x)\n", "UnprovenConstraint@5:36")]
    [InlineData("pa6", "func f6<U>(c: bool, value: Bx<U>, r: ref/i32, x: i32) -> ()\n    let v = loop\n        if c => exit r\n        match value\n            _ => exit 1\n    same(v, x)\n", "UnprovenConstraint@5:28")]
    [InlineData("ra1", "func r1(c: bool, q: bool, r: ref/i32) -> ref/i32\n    let v = if c => r else => if q => 1 else => 2\n    return v\n", "ComparisonLoanConflict@6:5 MisplacedSyntax@6:31 UnsatisfiedOriginRelation@7:12")]
    [InlineData("ra2", "func r1k(c: bool, q: bool, r: uniq/i32) -> ()\n    let v = if c => r@move else => if q => 1 else => 2\n    keepu(v@move)\n", "MisplacedSyntax@6:36 NoApplicableOverload@7:5")]
    [InlineData("ra3", "func m1(c: bool, q: bool, r: ref/i32, x: i32) -> ()\n    let v = if c => r else => if q => 1 else => 2\n    same(v, x)\n", "MisplacedSyntax@6:31")]
    [InlineData("ra4", "func r2s(c: bool, r: ref/i32, x: i32) -> ()\n    let g = func ()\n        if c => return : 1\n        return r\n    same(g(), x)\n", "TransferOperandExpected@7:24")]
    [InlineData("ra5", "func r4(c: bool, r: ref/i32, x: i32) -> ()\n    let v = loop\n        if c => exit r\n        exit : 1\n    same(v, x)\n", "TransferOperandExpected@8:14")]
    [InlineData("ra6", "func r3(c: bool, q: bool, r: ref/i32, x: i32) -> ()\n    let g = func ()\n        if c => return if q => 1 else => 2\n        return r\n    same(g(), x)\n", "MisplacedSyntax@7:24")]
    public void ASourceNoJoinCollectsIsItsJoinsSourceByItsForm(string form, string body, string records)
        => AssertPositions($"{form} [R7-I2 g-3]", SourceForms + body, records);
}
