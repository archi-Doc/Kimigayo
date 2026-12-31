// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// R7-P1: the call pipeline's acceptance rows, as CompilationTestHelper.AssertRecordsAtLines reads them: (unit, form, program, records),
// each verdict from SPEC. A marker other than guard names the unit or PLAN row that the row came with: an Explicit row names the PLAN row
// it waits for and is Explicit until that row closes and its unit removes the marker; a guard row holds on dev and must keep holding.
public partial class ApplicabilityChainRegressionTest
{
    private const string Take2 = "func take(v: i32, w: i32) -> () => ()\nfunc f() -> ()\n";

    private const string CTie = "func c(a: bool, b: i32) -> () => ()\nfunc c(a: bool, b: i64) -> () => ()\nfunc f() -> ()\n";

    // PLAN G354 (p23, p24 and their single-candidate twins): the generic candidate's F is refuted (T is bound by `t`; the Closure's
    // result borrows its hidden receiver, SPEC 8.10); U stays unbound and G's Constraint is not judged (10.8). With the overload it is
    // the only applicable candidate; alone, the call has none.
    private const string MakeFirstOne =
        "func make<T, U, V, F, G>(f: ref/F, g: ref/G, t: T, v: V) -> i32\n    F is Callable<() -> T>\n    G is Callable<() -> U>\n    return 0\n";

    private const string MakeFirst = MakeFirstOne + "func make<F, G>(f: ref/F, g: ref/G, t: i32, v: i64) -> i32 => 1\n";

    private const string MakeSecondOne =
        "func make<T, U, V, F, G>(g: ref/G, f: ref/F, t: T, v: V) -> i32\n    F is Callable<() -> T>\n    G is Callable<() -> U>\n    return 0\n";

    private const string MakeSecond = MakeSecondOne + "func make<F, G>(g: ref/G, f: ref/F, t: i32, v: i64) -> i32 => 1\n";

    private const string MakeBody =
        "func k() -> i32\n    let values: Array<i32> = [11, 22]\n    let others: Array<i32> = [33, 44]\n" +
        "    let c = func [values@move] () => values@ref\n    let e = func [others@move] () => others@ref\n    let n: i32 = 4\n";

    private const string Find = "func find(items: ref/[3 of i32], test: (i32) -> bool) -> i32 => 0\nfunc k(items: ref/[3 of i32]) -> i32\n    let target: i32 = 6\n";

    private const string FindBool = "func find(items: ref/[3 of i32], test: (bool) -> bool) -> i32 => 0\nfunc k(items: ref/[3 of i32]) -> i32\n    let target: i32 = 6\n";

    private const string ValueCallee = "func k(h: ((i32) -> i32, i32) -> i32) -> i32\n";

    // PLAN R1e's twins: two candidates whose parameter Types share no expectation (SPEC 10.5.4), and the forms around them.
    private const string ApplyPair = "func apply(f: (i32) -> i32) -> i32 => f(1)\nfunc apply(f: (i64) -> i64) -> i64 => f(1)\n";

    private const string GroupApplyPair = "    func apply(f: (i32) -> i32) -> i32 => f(1)\n    func apply(f: (i64) -> i64) -> i64 => f(1)\n";

    private const string Outer = "func outer<T>(v: T) -> T => v@move\n";

    private const string Apply2 =
        "func apply2<F, G>(f: ref/F, g: ref/G, extra: i32 = 0) -> i32\n    F is Callable<() -> ref/i32>\n    G is Callable<(i32) -> i32>\n    let r = f()\n    return g(r@follow)\n";

    private const string Apply2One =
        "alias One\nalias Two\ninternal group One\n    internal func apply2<F, G>(f: ref/F, g: ref/G, extra: i32 = 0) -> i32\n        F is Callable<() -> ref/i32>\n        G is Callable<(i32) -> i32>\n        let r = f()\n        return g(r@follow)\n";

    private const string Apply2Pair = Apply2One + "internal group Two\n    internal func apply2<F, G>(f: ref/F, g: ref/G) -> i32 => 0\n";

    private const string CommonPair =
        "alias One\nalias Two\ninternal group One\n    internal func apply<F>(action: F, other: bool = false) -> i32\n        F is Callable<owner, (i32) -> i32>\n        return action@move(42)\n" +
        "internal group Two\n    internal func apply<G>(action: G, extra: i32 = 0) -> i32\n        G is Callable<owner, (i32) -> i32>\n        return 0\n";

    // A pair layer t whose owner case Reborrows its target beside an invariant case, which Binding.Captures' interim row refuses at a written entry (PLAN G1355).
    private const string Keep = "func keep<U>(u: U) -> i32 => 0\nfunc f<s/T>(m: s/T, t: s{origin a}/uniq{origin b}/i32, w: ref{a}/i32, z: ref{b}/i32) -> ()\n    s is owner or uniq\n";

    private const string Sink = "func sink<s/T>(q: s/T) -> i32 => 0\n";

    private const string MethodTie =
        "struct H\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func m(self: ref/Self, a: bool, b: i32) -> () => ()\n" +
        "    public func m(self: ref/Self, a: bool, b: i64) -> () => ()\nfunc f(h: ref/H) -> ()\n";

    private const string MethodOne =
        "struct H\n    public var n: i32\n    public init(n: i32) => self.n = n\n    public func m(self: ref/Self, a: i32, b: i32) -> () => ()\nfunc f(h: ref/H) -> ()\n";

    private const string InitTie =
        "struct P\n    public var a: i32\n    public init(a: bool, b: i32) => self.a = b\n    public init(a: bool, b: i64) => self.a = 0\nfunc k() -> ()\n";

    private const string InitOne = "struct P\n    public var a: i32\n    public init(a: i32, b: i32) => self.a = b\nfunc k() -> ()\n";

    private const string ValueTwo = "func f(g: (i32, i32) -> ()) -> ()\n";

    private const string CallableTie = "func both<F>(action: ref/F) -> i32\n    F is Callable<(bool, i32) -> i32>\n    F is Callable<(bool, i64) -> i32>\n";

    private const string CallableBoth = "func both<F>(action: ref/F) -> i32\n    F is Callable<(i32, i32) -> i32>\n    F is Callable<(i64, i64) -> i32>\n";

    private const string CallableOne = "func one<F>(action: ref/F) -> i32\n    F is Callable<(i32, i32) -> i32>\n";

    // Two Indexable conformances whose keys a literal fits alike (SPEC 4.7.1's own example: "pair[1] is ambiguous; write pair[1@i64]").
    private const string IndexPair =
        "struct Pair\n    Self is Indexable<i32>\n    Self is Indexable<i64>\n    associate Indexable<i32>.Element is i32\n    associate Indexable<i64>.Element is i32\n" +
        "    var a: i32 = 1\n    public init() => ()\n    public func index(self, key: ref/i32) -> ref{self}/i32 => self.a@ref\n" +
        "    public func index(self, key: ref/i64) -> ref{self}/i32 => self.a@ref\nfunc k(pair: ref/Pair) -> i32\n";

    private const string IndexOne =
        "struct One\n    Self is Indexable<i64>\n    associate Element is i32\n    var a: i32 = 1\n    public init() => ()\n" +
        "    public func index(self, key: ref/i64) -> ref{self}/i32 => self.a@ref\nfunc k(one: ref/One) -> i32\n";

    // Two Addable conformances whose counterparts a literal fits alike (SPEC 13.3.4: candidates are never ranked).
    private const string AddPair =
        "struct V\n    Self is Addable<i32>\n    Self is Addable<i64>\n    associate Addable<i32>.Output is i32\n    associate Addable<i64>.Output is i32\n" +
        "    public init() => ()\n    public func added(self: ref/Self, right: ref/i32) -> i32 => 0\n" +
        "    public func added(self: ref/Self, right: ref/i64) -> i32 => 1\nfunc k(v: ref/V) -> i32\n";

    // A generic function, a generic constructor and Option's Cases, each with an argument that binds T or none.
    private const string Slots =
        "func mk<T>(v: T) -> Option<T> => .Some(v@move)\nfunc none<T>() -> Option<T> => .None\n" +
        "struct Bin<T>\n    public var v: T\n    public init(v: T) => self.v = v@move\nfunc k() -> ()\n    let n: i32 = 1\n";

    // A pair `q` with owner evidence from `n`, an abstract `U` (no fixed outer Semantics) at `V` only, and `s` left to the expected result
    // (the literal at `m` is no evidence): one overload, two (`code`, `name`), and the result's two orders.
    private const string PairSig = "func g<s/Q, q/R, T, V>(m: s{origin mOrigin}/Q, n: q{origin nOrigin}/R, value: T, other: V, ";
    private const string PairBody = "    s is owner or uniq\n    q is owner or uniq\n    return $abort(\"no\")\n";
    private const string PairCall = "func make<U>() -> U => $abort(\"no value\")\nfunc k<U>(x: i32, u: U, w: U) -> ()\n    U is Owned\n";
    private const string PairOne = PairSig + "code: i32) -> (q{mOrigin and nOrigin}/V, s{mOrigin and nOrigin}/T)\n" + PairBody + PairCall;
    private const string PairQs = PairSig + "name: string) -> (q{mOrigin and nOrigin}/V, s{mOrigin and nOrigin}/T)\n" + PairBody + PairOne;
    private const string PairSq = PairSig + "code: i32) -> (s{mOrigin and nOrigin}/T, q{mOrigin and nOrigin}/V)\n" + PairBody + PairSig + "name: string) -> (s{mOrigin and nOrigin}/T, q{mOrigin and nOrigin}/V)\n" + PairBody + PairCall;

    // PLAN G2793: `s is owner or uniq` over a pair whose binder `n: s/i64` (SelArg) or the expected result through `s/T` (SelExp) fixes while a
    // Literal waits at its target; SelTwo adds a second candidate with no Constraint. Under owner alone `n: s/i64` is `n: i64` (13.5.5), which fixes owner (Q102).
    private const string SelArg = "func g<s/T>(m: s/T, n: s/i64) -> i32\n    s is owner or uniq\n    return 0\n";
    private const string SelTwo = "alias One\nalias Two\ninternal group One\n    internal func g<s/T>(m: s/T, n: s/i64) -> i32\n        s is owner or uniq\n        return 0\ninternal group Two\n    internal func g<s/T>(m: s/T, n: s/i64, tag: i32 = 0) -> i32 => 0\n";
    private const string SelExp = "func g<s/Q, T>(m: s/Q, value: T) -> s/T\n    s is owner or uniq\n    return $abort(\"no\")\n";

    // SPEC 10.1, 10.4, 12.3.3, 23.1.2 (PLAN G377, G500): beside an unbound failed argument, a misfit or a tie that reads no Type of that
    // argument is an independent failure and keeps its record (G377: the unresolved name hid NoApplicable; w2's and w6's sources are lost,
    // these are the forms PLAN names). g377-tu contradicts ACallBesideAFailedPartReportsWhatReadsNoArgumentType's `take(true,
    // undefinedName)` row (UnresolvedBinding_Kd alone), which G377's unit moves with it; no existing row pins g377-ut's or g500-tie's form.
    [Theory]
    [InlineData("G377", "g377-tu", Take2 + "    take(true, undefinedName)\n", "NoApplicableOverload_Kd: take(true, undefinedName) | UnresolvedBinding_Kd: take(true, undefinedName)", Explicit = true)]
    [InlineData("G377", "g377-ut", Take2 + "    take(undefinedName, true)\n", "NoApplicableOverload_Kd: take(undefinedName, true) | UnresolvedBinding_Kd: take(undefinedName, true)", Explicit = true)]
    [InlineData("guard", "g377-t1", Take2 + "    take(true, 1)\n", "NoApplicableOverload_Kd: take(true, 1)")]
    [InlineData("guard", "g377-u1", Take2 + "    take(undefinedName, 1)\n", "UnresolvedBinding_Kd: take(undefinedName, 1)")]
    [InlineData("G500", "g500-tie", CTie + "    c(undefinedName, 1)\n", "AmbiguousBinding_Kd: c(undefinedName, 1) | UnresolvedBinding_Kd: c(undefinedName, 1)", Explicit = true)]
    [InlineData("guard", "g500-tie1", CTie + "    c(true, 1)\n", "AmbiguousBinding_Kd: c(true, 1)")]
    public void AnIndependentFailureBesideAFailedArgumentKeepsItsRecord(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // R7-P1's call classes (R7-P0's census: P3 makes the forms one pipeline), SPEC 10.1, 10.4, 12.3.3, 23.1.2: the same two rules at each
    // form that takes arguments, a method, a constructor, a function-typed value and a constraint-based value call (the direct form is
    // above): a tie that only a literal could break is ambiguous, and beside an unbound failed argument a misfit or a tie that reads no
    // Type of that argument keeps its record. On dev a763e10f7 the value calls keep a misfit's record (cf-v-mis-u, cf-f-mis-u), as the enum
    // Case form does (`E.A(true, undefinedName)` above), while the direct, method and constructor forms lose it and every form loses a tie.
    // With two Callable clauses the constraint-based call loses the misfit too (SPEC 8.10 "Several Constraints": `true` fits neither
    // signature, whatever the name is; PLAN G500 names these forms): cf-f2-tu and cf-f2-ut contradict the two `both` rows over
    // `(i32, i32)` and `(i64, i64)` of ACallBesideAFailedPartReportsWhatReadsNoArgumentType (UnresolvedBinding_Kd alone), which G500's unit
    // moves with them. No existing row pins the other Explicit rows' forms.
    [Theory]
    [InlineData("G500", "cf-f2-tu", CallableBoth + "    return action(true, undefinedName)\n", "NoApplicableOverload_Kd: return action(true, undefinedName) | UnresolvedBinding_Kd: return action(true, undefinedName)", Explicit = true)]
    [InlineData("G500", "cf-f2-ut", CallableBoth + "    return action(undefinedName, true)\n", "NoApplicableOverload_Kd: return action(undefinedName, true) | UnresolvedBinding_Kd: return action(undefinedName, true)", Explicit = true)]
    [InlineData("guard", "cf-m-tie", MethodTie + "    h.m(true, 1)\n", "AmbiguousBinding_Kd: h.m(true, 1)")]
    [InlineData("G500", "cf-m-tie-u", MethodTie + "    h.m(undefinedName, 1)\n", "AmbiguousBinding_Kd: h.m(undefinedName, 1) | UnresolvedBinding_Kd: h.m(undefinedName, 1)", Explicit = true)]
    [InlineData("guard", "cf-m-mis", MethodOne + "    h.m(true, 1)\n", "NoApplicableOverload_Kd: h.m(true, 1)")]
    [InlineData("G500", "cf-m-mis-u", MethodOne + "    h.m(true, undefinedName)\n", "NoApplicableOverload_Kd: h.m(true, undefinedName) | UnresolvedBinding_Kd: h.m(true, undefinedName)", Explicit = true)]
    [InlineData("guard", "cf-c-tie", InitTie + "    let p = P.init(true, 1)\n", "AmbiguousBinding_Kd: let p = P.init(true, 1)")]
    [InlineData("G500", "cf-c-tie-u", InitTie + "    let p = P.init(undefinedName, 1)\n", "AmbiguousBinding_Kd: let p = P.init(undefinedName, 1) | UnresolvedBinding_Kd: let p = P.init(undefinedName, 1)", Explicit = true)]
    [InlineData("guard", "cf-c-mis", InitOne + "    let p = P.init(true, 1)\n", "NoApplicableOverload_Kd: let p = P.init(true, 1)")]
    [InlineData("G500", "cf-c-mis-u", InitOne + "    let p = P.init(true, undefinedName)\n", "NoApplicableOverload_Kd: let p = P.init(true, undefinedName) | UnresolvedBinding_Kd: let p = P.init(true, undefinedName)", Explicit = true)]
    [InlineData("guard", "cf-v-mis", ValueTwo + "    g(true, 1)\n", "NoApplicableOverload_Kd: g(true, 1)")]
    [InlineData("guard", "cf-v-mis-u", ValueTwo + "    g(true, undefinedName)\n", "NoApplicableOverload_Kd: g(true, undefinedName) | UnresolvedBinding_Kd: g(true, undefinedName)")]
    [InlineData("guard", "cf-f-tie", CallableTie + "    return action(true, 1)\n", "AmbiguousBinding_Kd: return action(true, 1)")]
    [InlineData("G500", "cf-f-tie-u", CallableTie + "    return action(undefinedName, 1)\n", "AmbiguousBinding_Kd: return action(undefinedName, 1) | UnresolvedBinding_Kd: return action(undefinedName, 1)", Explicit = true)]
    [InlineData("guard", "cf-f-mis", CallableOne + "    return action(true, 1)\n", "NoApplicableOverload_Kd: return action(true, 1)")]
    [InlineData("guard", "cf-f-mis-u", CallableOne + "    return action(true, undefinedName)\n", "NoApplicableOverload_Kd: return action(true, undefinedName) | UnresolvedBinding_Kd: return action(true, undefinedName)")]
    public void EachCallFormTiesAndKeepsIndependentRecordsByOneRule(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // R7-P1's call classes, the synthesized forms (R7-P0's census: indexer and requirement/operator ride BindCall): a literal that fits
    // two conformances alike is ambiguous, and a key or counterpart that fits none is an error. SPEC 4.7.1 step 1 ("Exactly one
    // conformance must fit: none is a Type error and several are an ambiguity error"; its example `pair[1]`), 13.3.4 ("More than one
    // candidate is ambiguous: candidates are never ranked"), 12.3.3; each tie's typed twin is valid. ix-mis (PLAN G1252): with two
    // conformances dev reports `pair[true]`, which no key fits, as AmbiguousBinding_Kd; it contradicts the `Option<u8>` key row of
    // ContractBindingTest.ABoundReferenceIsTheTypeItsProjectionArgumentNames (AmbiguousBinding_Kd), which G1252's unit moves with it.
    // SPEC names no code: NoApplicableOverload_Kd (ix-mis1's) is G1252's unit's proposal, and dev gives 4.7.1's own `names[id]`
    // TypeMismatch_Kd at the key, so that unit chooses one record for every index that no conformance fits.
    [Theory]
    [InlineData("guard", "ix-tie", IndexPair + "    return pair[1]\n", "AmbiguousBinding_Kd: return pair[1]")]
    [InlineData("guard", "ix-typed", IndexPair + "    return pair[1@i64]\n", "")]
    [InlineData("G1252", "ix-mis", IndexPair + "    return pair[true]\n", "NoApplicableOverload_Kd: return pair[true]", Explicit = true)]
    [InlineData("guard", "ix-mis1", IndexOne + "    return one[true]\n", "NoApplicableOverload_Kd: return one[true]")]
    [InlineData("guard", "op-tie", AddPair + "    return v + 1\n", "ArithmeticSelection_Kd: return v + 1")]
    [InlineData("guard", "op-typed", AddPair + "    return v + 1@i64\n", "")]
    [InlineData("guard", "op-mis", AddPair + "    return v + true\n", "ArithmeticSelection_Kd: return v + true")]
    public void EachSynthesizedCallFormTiesAndMisfitsByOneRule(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // R7-P1's R-b at the other synthesized forms, each over a fixed callee whose argument or conformance fails: a view's key (4.7.1
    // step 1: on a UniqSlice the key is a position typed by 4.6.2), a substitution (12.4.2: it needs Utf8Format) and iteration
    // (14.6.2: a missing conformance is an error; 4.6.2's `0@i32..2@i64` is not iterable). Object creation's misfit (13.6.2's
    // `1@obj/i64`) is ObjectCreationAdaptationTest.InvalidOperationsKeepTheirSpecificCause's row, a range boundary's (`true..false`)
    // and a comparison's (`(0..3) == (0..=2)`) IntegerRangeTest.RejectsWhatTheRangeRulesDoNotAdmit's. Object creation has no tie: `@`
    // cannot be overloaded and never reselects (13.5, 13.5.2).
    [Theory]
    [InlineData("guard", "vw-mis", "func k() -> ()\n    var values: [3 of i32] = [1, 2, 3]\n    var view = values.sliceUniq()\n    let x = view[true]\n", "TypeMismatch_Kd: let x = view[true]")]
    [InlineData("guard", "vw-ok", "func k() -> ()\n    var values: [3 of i32] = [1, 2, 3]\n    var view = values.sliceUniq()\n    let x = view[0]\n", "")]
    [InlineData("guard", "fmt-mis", "struct S\n    public init() => ()\nfunc k() -> ()\n    let s = S.init()\n    let t = \"\\(s)\"\n", "NoApplicableOverload_Kd: let t = \"\\(s)\"")]
    [InlineData("guard", "fmt-ok", "func k() -> ()\n    let n: i32 = 1\n    let t = \"\\(n)\"\n", "")]
    [InlineData("guard", "it-mis", "func k() -> ()\n    for i in 0@i32..2@i64 => ()\n", "UnsatisfiedConstraint_Kd: for i in 0@i32..2@i64 => ()")]
    [InlineData("guard", "it-ok", "func k() -> ()\n    for i in 0..2 => ()\n", "")]
    public void EachFixedSynthesizedCallReportsItsMisfit(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // R7-P1's R-c: argument evidence binds a slot first and the expected result fills only unbound parts (SPEC 10.8, 10.1 step 4,
    // 10.3), at a generic function (rc-d-*) and a generic constructor (rc-c-*, 10.8.1 with its `takeBox(Box.init(1))`); a literal-only
    // argument is checked against the Type the expected result gives (10.8's `identity([2 of 1])`), and a slot nothing binds is an
    // error (10.8's `identity(stop())`). An enum Case takes the other order by its own rule (6.5.2 step 2: the expected Type's
    // arguments first, then the payloads adapt; its examples `Option.Some(1)` at `Option<i64>` and `Option.None`): rc-e-* state it.
    // The open slots' codes are dev's (UnboundTypeArgument_Kd at a function, UnresolvedBinding_Kd at a Case); P3's merge of the enum
    // Case path may move rc-e-open's code (a Q13 record move).
    // PLAN G2553 (R7-M442; 10.8 "only when no evidence binds it", 10.2.2 item 2): a binder an input sourced is formed before the
    // expected result is matched, so `U` at the bound `q/V` meets `V = U` and the expected result fills `s` and `T` through `s/T`
    // (rc-p-*, as rc-p-con with a concrete `V`); `U` at `n` gives `q` nothing (rc-p-hf). Under the owner's O-1023 (B) the bound owner `q/V`
    // is `V`, which the expected result fills with `ref/i64` (rc-p-oref). `s = ref` from the expected result refutes `s is owner or uniq` at step 5:
    // the candidate drops out where another applies (rc-p-drop), and a sole one is inapplicable (10.1 step 5; PLAN G2793: judged while its
    // target waits, so NoApplicableOverload_Kd, as an argument-given `s` records, never UnsatisfiedConstraint_Kd after selection) (rc-p-ref).
    [Theory]
    [InlineData("guard", "rc-d-arg", Slots + "    let a: Option<i64> = mk(n)\n", "NoApplicableOverload_Kd: let a: Option<i64> = mk(n)")]
    [InlineData("guard", "rc-d-lit", Slots + "    let a: Option<i64> = mk(1)\n", "")]
    [InlineData("guard", "rc-d-fill", Slots + "    let a: Option<i64> = none()\n", "")]
    [InlineData("guard", "rc-d-open", Slots + "    let a = none()\n", "UnboundTypeArgument_Kd: let a = none()")]
    [InlineData("guard", "rc-c-arg", Slots + "    let b: Bin<i64> = Bin.init(n)\n", "NoApplicableOverload_Kd: let b: Bin<i64> = Bin.init(n)")]
    [InlineData("guard", "rc-c-lit", Slots + "    let b: Bin<i64> = Bin.init(1)\n", "")]
    [InlineData("guard", "rc-e-arg", Slots + "    let o: Option<i64> = Option.Some(n)\n", "TypeMismatch_Kd: let o: Option<i64> = Option.Some(n)")]
    [InlineData("guard", "rc-e-lit", Slots + "    let o: Option<i64> = Option.Some(1)\n", "")]
    [InlineData("guard", "rc-e-open", Slots + "    let o = Option.None\n", "UnresolvedBinding_Kd: let o = Option.None")]
    [InlineData("G2553", "rc-p-lit", PairQs + "    let v: (U, i32) = g(1, x, make(), w@move, 0)\n", "")]
    [InlineData("G2553", "rc-p-sq", PairSq + "    let v: (i32, U) = g(1, x, x, w@move, 0)\n", "")]
    [InlineData("G2553", "rc-p-one", PairOne + "    let v: (U, i32) = g(1, x, make(), w@move, 0)\n", "")]
    [InlineData("G2553", "rc-p-i64", PairQs + "    let v: (U, i64) = g(1, x, make(), w@move, 0)\n", "")]
    [InlineData("guard", "rc-p-con", PairQs + "    let c: i64 = 2\n    let v: (i64, i32) = g(1, x, make(), c@move, 0)\n", "")]
    [InlineData("G2553", "rc-p-oref", "func h<s/Q, q/R, T, V>(m: s{origin mOrigin}/Q, n: q{origin nOrigin}/R, value: T, code: i32) -> (q{mOrigin and nOrigin}/V, s{mOrigin and nOrigin}/T)\n" + PairBody + PairCall + "    let v: (ref/i64, i32) = h(1, x, make(), 0)\n", "")]
    [InlineData("G2553", "rc-p-ref", PairQs + "    let v: (U, ref/i32) = g(1, x, make(), w@move, 0)\n", "NoApplicableOverload_Kd: let v: (U, ref/i32) = g(1, x, make(), w@move, 0)")]
    [InlineData("guard", "rc-p-drop", PairSig + "name: string) -> (q{mOrigin and nOrigin}/V, s{mOrigin and nOrigin}/T)\n" + PairBody + "func g<Q, q/R, T, V>(m: Q, n: q/R, value: T, other: V, id: i64) -> (q/V, ref{static}/i32)\n    q is owner\n    return $abort(\"no\")\n" + PairOne + "    let v: (U, ref/i32) = g(1, x, x, w@move, 0)\n", "")]
    [InlineData("guard", "rc-p-noexp", PairQs + "    let v = g(1, x, make(), w@move, 0)\n", "UnprovenAcquisitionCorrelation_Kd: let v = g(1, x, make(), w@move, 0)")]
    [InlineData("guard", "rc-p-hf", PairQs + "    let v: (U, i32) = g(x, u@move, make(), w@move, 0)\n", "NoApplicableOverload_Kd: let v: (U, i32) = g(x, u@move, make(), w@move, 0)")]
    public void ArgumentsBindSlotsBeforeTheExpectedResultFillsTheRest(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // PLAN G2793 (SPEC 10.8: "`s is reference` checks the Semantics projection", and only "Constraints needing the slot are not judged";
    // 8.1.1, 10.1 step 5): a Semantics clause over a pair whose binder a source fixed (an argument at `n: s/i64`, or the expected result
    // through `s/T`) is judged at step 5 while the pair's target still waits (a Literal, nothing). A sole refuted candidate is inapplicable
    // at the call wherever its binder came from (a-arg-lit, n-arg-unused, n-exp-lit-sv, the construction qc1-init-no), and beside another
    // candidate it drops out (n-two-arg-lit-ok, q-two-exp-sv-ok2, r2c-two-ok). The guards: a clause over the target stays unjudged until
    // the default (m-target-lit); a caller's abstract binder leaves an Unknown candidate in the comparison (q-two-unk) or a Proven one
    // selected with its target reached by nothing (qp4-abs-owner-no); a Proven clause selects (q-not-owner-ok, q-abs-prim-ok).
    [Theory]
    [InlineData("G2793", "a-arg-lit", SelArg + "func call(y: ref/i64) -> ()\n    let v = g(1, y)\n", "NoApplicableOverload_Kd: let v = g(1, y)")]
    [InlineData("G2793", "n-arg-unused", "func g<s/T>(n: s/i64) -> i32\n    s is owner or uniq\n    return 0\nfunc call(y: ref/i64) -> ()\n    let v = g(y)\n", "NoApplicableOverload_Kd: let v = g(y)")]
    [InlineData("G2793", "n-exp-lit-sv", SelExp + "func call(x: i32) -> ()\n    let v: ref/i32 = g(1, x)\n", "NoApplicableOverload_Kd: let v: ref/i32 = g(1, x)")]
    [InlineData("G2793", "qc1-init-no", "struct Box<s/T> {origin a}\n    s is owner or uniq\n    var m: s{a}/T\n    var n: s{a}/i64\n    public init(m: s{a}/T, n: s{a}/i64)\n        self.m = m@move\n        self.n = n@move\nfunc call(y: ref/i64) -> ()\n    let v = Box.init(1, y)\n", "NoApplicableOverload_Kd: let v = Box.init(1, y)")]
    [InlineData("G2793", "n-two-arg-lit-ok", SelTwo + "func call(y: ref/i64) -> ()\n    let v = g(1, y)\n", "")]
    [InlineData("G2793", "q-two-exp-sv-ok2", "alias One\nalias Two\ninternal group One\n    internal func g<s/Q, T>(m: s/Q, value: T) -> s/T\n        s is owner or uniq\n        return $abort(\"no\")\ninternal group Two\n    internal func g<s/Q, T>(m: s/Q, value: T, tag: i32 = 0) -> s/T\n        s is owner or ref\n        return $abort(\"no\")\nfunc call(x: i32) -> ()\n    let v: ref/i32 = g(1, x)\n", "")]
    [InlineData("G2793", "r2c-two-ok", "alias One\nalias Two\ninternal group One\n    internal func g<s/T>(m: s/T, k: s/T, n: s/i64) -> i32\n        s is ref\n        return 0\ninternal group Two\n    internal func g<s/T>(m: s/T, k: s/T, n: s/i64, tag: i32 = 0) -> i32\n        s is owner or uniq\n        return 0\nfunc call(y: ref/i64) -> ()\n    let v = g(1, 2, y)\n", "")]
    // Under owner alone `n` is i64 and reads `y` by value, evidence owner (DECISIONS Q102), so both candidates are applicable and neither is better.
    [InlineData("G2467", "r2c-two-own", "alias One\nalias Two\ninternal group One\n    internal func g<s/T>(m: s/T, k: s/T, n: s/i64) -> i32\n        s is ref\n        return 0\ninternal group Two\n    internal func g<s/T>(m: s/T, k: s/T, n: s/i64, tag: i32 = 0) -> i32\n        s is owner\n        return 0\nfunc call(y: ref/i64) -> ()\n    let v = g(1, 2, y)\n", "AmbiguousBinding_Kd: let v = g(1, 2, y)")]
    [InlineData("guard", "m-target-lit", "func g<T>(m: T) -> i32\n    T is not PrimitiveInteger\n    return 0\nfunc call() -> ()\n    let v = g(1)\n", "UnsatisfiedConstraint_Kd: let v = g(1)")]
    // q-two-unk: where t is ref the first candidate rests on the located limit (PLAN G1933), and where t is owner `s is owner or uniq` is
    // Unknown without it, so the candidate stays Unknown in the comparison and neither is better (SPEC 8.3.3 Limits: "`P and Q`, with `P`
    // resting on the limit and `Q` Unknown independently of it, is Unknown, an unproven requirement").
    [InlineData("guard", "q-two-unk", SelTwo + "func call<t/U>(y: t/i64, u: t/U) -> ()\n    let v = g(1, y)\n", "AmbiguousBinding_Kd: let v = g(1, y)")]
    [InlineData("guard", "qp4-abs-owner-no", "func g<s/T>(n: s/i64) -> i32\n    s is owner\n    return 0\nfunc call<t/U>(y: t/i64, u: t/U) -> ()\n    t is owner\n    let v = g(y)\n", "UnboundTypeArgument_Kd: let v = g(y)")]
    [InlineData("guard", "q-not-owner-ok", "func g<s/T>(m: s/T, n: s/i64) -> i32\n    s is not owner\n    return 0\nfunc call(y: ref/i64) -> ()\n    let v = g(1, y)\n", "")]
    [InlineData("guard", "q-abs-prim-ok", "func g<s/T, V>(m: s/T, n: s/V) -> i32\n    s is owner\n    return 0\nfunc call<X>(y: X) -> ()\n    X is PrimitiveInteger\n    let v = g(1, y)\n", "")]
    public void ASemanticsClauseOverAPairWhoseBinderASourceFixedIsJudgedAtStepFive(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.8 ("Unbound slots": Constraints needing the slot are not judged; traversal order never chooses), 10.1 step 5, 8.10 (PLAN
    // G354's remainder, DECISIONS BU-86): a judgment on the unbound U neither hides F's refutation nor depends on the argument order.
    // With the overload the call is valid (p24, p23); alone the generic candidate is inapplicable (p24n, p23n). The four contradict
    // CallableSignatureInferenceTest.TheEnvironmentJudgmentIsChosenBySlotOrder's rows (UnprovenConstraint_Kd, "no evidence for U"):
    // p24 and p23 its rows 3-4, p24n and p23n its rows 1-2, which G354's unit moves with them. G354's one-slot form (`make(c@ref, n, 2)`) is
    // that class's AnEnvironmentResultDecidesOnlyAnUnsolvedSlot row 1.
    [Theory]
    [InlineData("G354", "p24", MakeFirst + MakeBody + "    return make(c@ref, e@ref, n, 2)\n", "", Explicit = true)]
    [InlineData("G354", "p23", MakeSecond + MakeBody + "    return make(e@ref, c@ref, n, 2)\n", "", Explicit = true)]
    [InlineData("G354", "p24n", MakeFirstOne + MakeBody + "    return make(c@ref, e@ref, n, 2)\n", "NoApplicableOverload_Kd: return make(c@ref, e@ref, n, 2)", Explicit = true)]
    [InlineData("G354", "p23n", MakeSecondOne + MakeBody + "    return make(e@ref, c@ref, n, 2)\n", "NoApplicableOverload_Kd: return make(e@ref, c@ref, n, 2)", Explicit = true)]
    public void AJudgmentOnAnUnboundSlotHidesNoRefutation(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.5.4, 23.1.2 (PLAN R1e, F's ArgFlow ruling 90; DECISIONS BU-224): an anonymous function's own failure, which reads no
    // selection, is reported beside its unselected call: the body is checked once in the pass, unpublished and with its result undecided
    // (Binding.Closures' CheckUnselectedClosure). t-vc1m is the value call's arity form, hc1m and hc1r a written header's, op1m an
    // operand's, pr1t a top-level local's (6.1.1), n1m a nested deferred call's and par1 a parenthesized literal's. The guards: the
    // selected call keeps the body's record (r1e-mutsel), a valid or dependent body leaves the call's alone (r1e-mutok, t-vc1, hc1, n1),
    // and a literal in a stored Property's initializer reads the Property by its written Type (pr1g, pr2g) and reports its body's own
    // failure (pr3g; F's ruling R1E-6).
    // n1m's and n1's call record is NoApplicableOverload_Kd at `outer`, SPEC's record: a nested call ambiguous at the expected Type
    // does not check there (SPEC 10.5.1), so `outer` is inapplicable (F's ruling G1556-1). A row whose unit is "R1e (n)" is PLAN R1e's
    // remainder item (n): it pins today's records, short of, or beside, SPEC's (c6's and c6sel's Unsupported_Kd is the limit of the bare use `t` itself, PLAN G1355), and
    // that item moves them. r1e-mut is the mutation `overload-parameter-type` (tests/diagnostics/mutations.json) in small, a written
    // entry (remainder (4)): it stays Explicit with SPEC's records until that remainder closes, and the mutation keeps its expectation (NoApplicableOverload_Kd
    // alone). The receiver classification over an undecided body leaves no use unlisted (rcv-a, rcv-r, rcv-v: no InternalInvariant_Kd).
    // rcv-a's omitted list copies `p: s/T`, whose Copy needs declared evidence (SPEC 7.7.2), so SPEC's records add an independent Copy
    // failure at the literal (8.14, 23.1.2), judged only at publication, as oc1's (remainder (2)).
    [Theory]
    [InlineData("PLAN 3.9", "r1e-mut", Find + "    return find(items, func [target] (value: bool) => value == target)\n", "NoApplicableOverload_Kd: return find(items, func [target] (value: bool) => value == target) | TypeMismatch_Kd: return find(items, func [target] (value: bool) => value == target)", Explicit = true)]
    [InlineData("guard", "r1e-mutsel", FindBool + "    return find(items, func [target] (value: bool) => value == target)\n", "TypeMismatch_Kd: return find(items, func [target] (value: bool) => value == target)")]
    [InlineData("guard", "r1e-mutok", Find + "    return find(items, func [target] (value: i32) => value == target)\n", "")]
    [InlineData("R1e", "t-vc1m", ValueCallee + "    return h(func (x) => missing, 1, 2)\n", "NoApplicableOverload_Kd: return h(func (x) => missing, 1, 2) | UnresolvedBinding_Kd: return h(func (x) => missing, 1, 2)")]
    [InlineData("guard", "t-vc1", ValueCallee + "    return h(func (x) => x, 1, 2)\n", "NoApplicableOverload_Kd: return h(func (x) => x, 1, 2)")]
    [InlineData("R1e", "hc1m", ValueCallee + "    return h(func (v: i64) -> i64 => missing, 1, 2)\n", "NoApplicableOverload_Kd: return h(func (v: i64) -> i64 => missing, 1, 2) | UnresolvedBinding_Kd: return h(func (v: i64) -> i64 => missing, 1, 2)")]
    [InlineData("R1e", "hc1r", ValueCallee + "    return h(func (v: i64) -> i64 => true, 1, 2)\n", "NoApplicableOverload_Kd: return h(func (v: i64) -> i64 => true, 1, 2) | TypeMismatch_Kd: return h(func (v: i64) -> i64 => true, 1, 2)")]
    [InlineData("guard", "hc1", ValueCallee + "    return h(func (v: i64) -> i64 => v + 1, 1, 2)\n", "NoApplicableOverload_Kd: return h(func (v: i64) -> i64 => v + 1, 1, 2)")]
    [InlineData("R1e", "op1m", ApplyPair + "func m() -> ()\n    let n = 1 + apply(func [] (x) => missing)\n", "UnresolvedBinding_Kd: let n = 1 + apply(func [] (x) => missing)")] // SPEC 13.3.1 (G2977): the call takes i32 from `1`, which selects.
    [InlineData("R1e", "par1", ApplyPair + "func m() -> ()\n    let n = apply((func [] (x) => missing))\n", "AmbiguousBinding_Kd: let n = apply((func [] (x) => missing)) | UnresolvedBinding_Kd: let n = apply((func [] (x) => missing))")]
    [InlineData("R1e", "n1m", ApplyPair + Outer + "func m() -> ()\n    let n = outer(apply(func [] (x) => missing))\n", "NoApplicableOverload_Kd: let n = outer(apply(func [] (x) => missing)) | UnresolvedBinding_Kd: let n = outer(apply(func [] (x) => missing))")]
    [InlineData("guard", "n1", ApplyPair + Outer + "func m() -> ()\n    let n = outer(apply(func [] (x) => x + 1))\n", "NoApplicableOverload_Kd: let n = outer(apply(func [] (x) => x + 1))")]
    [InlineData("R1e", "pr1t", ApplyPair + "let n = apply(func [] (x: i32) -> i32 => n, 1, 2)\n", "NoApplicableOverload_Kd: let n = apply(func [] (x: i32) -> i32 => n, 1, 2) | UnresolvedBinding_Kd: let n = apply(func [] (x: i32) -> i32 => n, 1, 2)")]
    [InlineData("guard", "pr1g", "group G\n    let n: i32 = apply(func [] (x: i32) -> i32 => n, 1, 2)\n" + GroupApplyPair, "NoApplicableOverload_Kd: let n: i32 = apply(func [] (x: i32) -> i32 => n, 1, 2)")]
    [InlineData("guard", "pr2g", "group G\n    let n: i32 = apply(func [] (x: i32) => n, 1, 2)\n" + GroupApplyPair, "NoApplicableOverload_Kd: let n: i32 = apply(func [] (x: i32) => n, 1, 2)")]
    [InlineData("R1e", "pr3g", "group G\n    let n: i32 = apply(func [] (x: i32) -> i32 => missing, 1, 2)\n" + GroupApplyPair, "NoApplicableOverload_Kd: let n: i32 = apply(func [] (x: i32) -> i32 => missing, 1, 2) | UnresolvedBinding_Kd: let n: i32 = apply(func [] (x: i32) -> i32 => missing, 1, 2)")]
    [InlineData("R1e (4)", "cap1", "func run(action: () -> ()) -> i32 => 0\nfunc run(action: () -> i32) -> i32 => 1\nfunc compute() -> i32 => 3\nfunc m() -> ()\n    let v = run(func [nothere] () => compute())\n", "AmbiguousBinding_Kd: let v = run(func [nothere] () => compute())")]
    [InlineData("R1e (4)", "cap2", Apply2Pair + "func m() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1)\n", "InvalidCaptureBinding_Kd: let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1)")] // SPEC 10.1, 10.4 step 4: the second candidate is selected and owes nothing
    // SPEC 10.1, 23.1.2: a selected call owes its clauses also where a part failed after the selection; the one that reads the failed part alone is not judged (cap-alone-ok).
    [InlineData("O-1228", "cap2-more", Apply2One + "internal group Two\n    internal func apply2<F, G>(f: ref/F, g: ref/G, extra: i32 = 0, more: i32 = 0) -> i32 => 0\n" + "func m() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1)\n", "UnprovenConstraint_Kd: let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1) | InvalidCaptureBinding_Kd: let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1)")]
    [InlineData("O-1228", "cap-alone", Apply2 + "func m() -> ()\n    let n = 7\n    let f = func [n] () => n@ref\n    let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1)\n", "UnprovenConstraint_Kd: let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1) | InvalidCaptureBinding_Kd: let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1)")]
    [InlineData("O-1228", "cap-alone-ok", "func apply2<F, G>(f: ref/F, g: ref/G, extra: i32 = 0) -> i32\n    F is Callable<() -> i32>\n    G is Callable<(i32) -> i32>\n    let r = f()\n    return g(r)\nfunc m() -> ()\n    let n = 7\n    let f = func [n] () => 1\n    let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1)\n", "InvalidCaptureBinding_Kd: let v = apply2(f@ref, func [nothere] (k: i32) -> i32 => k + 1)")]
    [InlineData("O-1228", "cap-last", "func run<G>(g: (i32) -> i32, h: G) -> i32\n    G is Callable<(bool) -> i32>\n    return 1\nfunc use<Q>(q: Q, y: i32) -> i32\n    Q is Callable<(i64) -> i32>\n    let e = func [y@ref] (n: i32) -> i32 => n\n    return run(e@move, q@move)\n", "UnprovenConstraint_Kd: return run(e@move, q@move) | UnsatisfiedConstraint_Kd: return run(e@move, q@move)")]
    [InlineData("O-1228", "cap-owned", "func own<T>(t: T, g: (i32) -> i32) -> i32\n    T is Owned\n    return 1\nfunc host(r: ref/i32, s: ref{static}/i32, n: i32) -> i32\n    return own(r, func [nothere] (k: i32) -> i32 => k + 1)\n", "UnprovenConstraint_Kd: return own(r, func [nothere] (k: i32) -> i32 => k + 1) | InvalidCaptureBinding_Kd: return own(r, func [nothere] (k: i32) -> i32 => k + 1)")]
    [InlineData("O-1228", "cap-again", "func own<T>(t: T, g: (i32) -> i32) -> i32\n    T is Owned\n    return 1\nfunc takeo(x: Option<string>) -> i32 => 1\nfunc host(r: ref/i32) -> i32\n    return takeo(.Some(own(r, func [nothere] (k: i32) -> i32 => k + 1)))\n", "NoApplicableOverload_Kd: return takeo(.Some(own(r, func [nothere] (k: i32) -> i32 => k + 1))) | InvalidCaptureBinding_Kd: return takeo(.Some(own(r, func [nothere] (k: i32) -> i32 => k + 1)))")] // SPEC 10.5.1: bound again at the payload's Type, it selects none and owes nothing
    [InlineData("R1e (1)", "ce1", CommonPair + "let result = apply(func [] (x) => x + true)\n", "AmbiguousBinding_Kd: let result = apply(func [] (x) => x + true)")]
    [InlineData("R1e (2)", "oc1", "func makeText() -> string => \"a\"\n" + ApplyPair + "let text = makeText()\nlet n = apply(func (x) => text)\n", "AmbiguousBinding_Kd: let n = apply(func (x) => text)")]
    [InlineData("R1e (7)", "rc", "func run(action: (bool) -> i32) -> i32 => 0\nfunc run(action: (bool) -> i64) -> i32 => 1\nlet v = run(func (c: bool) => if c => return 1@i32 else => true)\n", "AmbiguousBinding_Kd: let v = run(func (c: bool) => if c => return 1@i32 else => true)")]
    [InlineData("R1e (2)", "c6", ApplyPair + Keep + "    let n = apply(func (x) => keep(t))\n", "AmbiguousBinding_Kd: let n = apply(func (x) => keep(t)) | Unsupported_Kd: let n = apply(func (x) => keep(t))")]
    [InlineData("R1e (2)", "c6ref", ApplyPair + Keep + "    let n = apply(func (x) => keep(t@ref))\n", "AmbiguousBinding_Kd: let n = apply(func (x) => keep(t@ref))")]
    [InlineData("guard", "c6sel", "func apply(f: (i32) -> i32) -> i32 => f(1)\n" + Keep + "    let n = apply(func (x) => keep(t))\n", "TransferRequired_Kd: let n = apply(func (x) => keep(t)) | Unsupported_Kd: let n = apply(func (x) => keep(t))")]
    [InlineData("guard", "c6selref", "func apply(f: (i32) -> i32) -> i32 => f(1)\n" + Keep + "    let n = apply(func (x) => keep(t@ref))\n", "TransferRequired_Kd: let n = apply(func (x) => keep(t@ref))")]
    [InlineData("R1e (2)", "rcv-a", ApplyPair + Sink + "func g<s/T>(p: s/T) -> ()\n    let n = apply(func (x) => sink(p))\n", "AmbiguousBinding_Kd: let n = apply(func (x) => sink(p)) | TransferRequired_Kd: let n = apply(func (x) => sink(p))")]
    [InlineData("guard", "rcv-r", ApplyPair + Sink + "func g<s/T>(p: s/T) -> ()\n    s is ref\n    let n = apply(func (x) => sink(p))\n", "AmbiguousBinding_Kd: let n = apply(func (x) => sink(p))")]
    [InlineData("guard", "rcv-v", ApplyPair + "func g<s/T>(p: s/T) -> ()\n    s is ref\n    let n = apply(func (x) => p)\n", "AmbiguousBinding_Kd: let n = apply(func (x) => p)")]
    public void AnAnonymousFunctionsOwnFailureIsReportedBesideItsCall(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);
}
