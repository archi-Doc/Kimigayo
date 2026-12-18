// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

public class AcquisitionCorrelationTest
{
    private const string Tuple = "struct C<T>\n    public init(value: (T, i32), code: i32) => ()\n    public init(value: ref/(i64, T), name: string) => ()\n";
    private const string Crossed = Tuple + "let x: (i64, i32) = (1, 2)\n";
    private const string Body = "func k() -> ()\n";
    private const string Wrappers = "struct Tag<T>\n    public init() => ()\nstruct Box<T>\n    public init() => ()\n";
    private const string Pairs = "struct P<A, B>\n    public init() => ()\nstruct C<T>\n    public init(value: P<T, i32>, code: i32) => ()\n    public init(value: ref/P<i64, T>, name: string) => ()\n";
    private const string Methods = "struct S\n    public init() => ()\n    public func m<U>(self: ref/Self, value: (U, i32), code: i32) => ()\n    public func m<U>(self: ref/Self, value: ref/(i64, U), name: string) => ()\n";
    private const string Waiting = "struct Item<T>\n    public init(value: T, code: i32, f: (T) -> ()) => ()\n    public init(value: T, name: string, f: () -> ()) => ()\n";
    private const string Signatures = "func h<T, F>(value: T, code: i32, action: F) -> ()\n    F is Callable<(T) -> ()>\n    return\nfunc h<T, F>(value: T, name: string, action: F) -> ()\n";
    private const string Elements = "struct C<T>\n    public init(value: T, code: i32, w: ((T, i32), i32)) => ()\n    public init(value: T, name: string, w: ((i64, T), i64)) => ()\n";
    private const string Results = "func f<T>(value: T, code: i32) -> (T, i32) => (value@move, 0)\nfunc f<T>(value: T, name: string) -> (i64, T) => (0, value@move)\n";
    private const string JoinGroup = "func g<T>(x: Option<T>, y: T, z: Option<i64>) -> i32 => 0\nfunc g<U>(x: Option<i64>, y: U, z: Option<bool>) -> i32 => 1\n";
    private const string Joins = JoinGroup + "func k(c: bool, v: i64, b: Option<bool>) -> i32\n";
    private const string Never = "func fail() -> Never => $abort(\"no value\")\n";
    private const string Record = "func record<T>(value: T, code: i32) -> (T, i32) => (value@move, code)\nfunc record<T>(value: T, name: string) -> (i64, T) => (0, value@move)\n";
    private const string Choice = Record + "func k(c: bool, x: i32) -> ()\n";
    private const string Make = "func make<U>() -> U => $abort(\"no value\")\n";
    private const string Applied = "    return\nfunc g(v: i32) -> () => ()\n" + Body + "    let n: i32 = 42\n    h(n, 0, g)";

    [Theory]
    [InlineData("let c = C.init(x, 0)")]
    [InlineData("let c = C.init(x, code: 0)")]
    [InlineData("let c = C.init(x)")]
    [InlineData("let c: C<i64> = C.init(x, 0)")]
    public void WholeGroupCorrelationPrecedesApplicability(string call)
    {
        var c = MinimalEmissionTest.Analyze(Crossed + call);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingFailure.UnprovenAcquisitionCorrelation);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Failure == BindingFailure.ParameterShapeMismatch);
    }

    [Fact]
    public void ExplicitConstructionFixesTheCorrelation()
    {
        var c = MinimalEmissionTest.Analyze(Crossed + "let c = C<i64>.init(x, 0)");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("let item = Item.init(42, 0)")]
    [InlineData("let n: i64 = 42\nlet item = Item.init(n, 0)")]
    [InlineData("let item: Item<i64> = Item.init(42, 0)")]
    [InlineData("let item = Item.init([1, 2], 0)")]
    public void SharedIndependentOrUnresolvedInputsEstablishTheContract(string use)
    {
        var c = MinimalEmissionTest.Analyze("struct Item<T>\n    public init(value: T, code: i32) => ()\n    public init(value: T, name: string) => ()\n" + use);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 7.4.4: at a bare slot a Tuple, array, fill or Dictionary literal, or a selection, `do` or `loop`, whose parts or sources
    // other than Never are all literals or independently typable, is one evidence, whose Type need not be formed (SPEC's own example).
    [Theory]
    [InlineData(Record + "let entry = record([1, 2], 0)")]
    [InlineData(Choice + "    let e = record((x, [1]), 0)")]
    [InlineData(Choice + "    let e = record(if c => (x, [1]) else => (x, [2]), 0)")]
    [InlineData(Choice + "    let e = record(if c => (x, 1) else => (x, 2), 0)")]
    [InlineData(Choice + "    let e = record(if c => [1] else => [2], 0)")]
    [InlineData(Choice + "    let e = record([if c => x else => 1], 0)")]
    [InlineData(Choice + "    let e = record([2 of 1], 0)")]
    [InlineData(Choice + "    let e = record([\"a\": 1], 0)")]
    [InlineData(Choice + "    let e = record(do => [1, 2], 0)")]
    [InlineData(Choice + "    let e = record(loop => exit [1, 2], 0)")]
    [InlineData(Never + Choice + "    let e = record(if c => [1, 2] else => fail(), 0)")]
    public void AWholeOfSuchPartsIsOneEvidenceAtABareSlot(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 7.4.4 ("before candidates are filtered"; "candidate elimination ... never establish[es] a correlation"), 10.8: a candidate that
    // an argument refuses still takes T from the parts after the misfit (an element, a Field's Type, a length, a call signature or a
    // closure's header), as the other candidate does, so the expected result fills T in neither; two refused candidates likewise.
    [Theory]
    [InlineData("value: (i32, T)", "value: (i64, T)", "t")]
    [InlineData("value: (i32, T)", "value: (i64, T)", "(x, x)")]
    [InlineData("value: ((i32, i32), T)", "value: ((i32, i64), T)", "(t, x)")]
    [InlineData("value: ((i32, i32), T)", "value: (Option<i32>, T)", "(t, x)")]
    [InlineData("value: Dictionary<i32, T>", "value: Dictionary<i64, T>", "[x: x]")]
    [InlineData("value: [2 of T]", "value: [3 of T]", "a")]
    [InlineData("value: (i32) -> T", "value: (i64) -> T", "one")]
    [InlineData("value: (i32) -> T", "value: (i32, i32) -> T", "one")]
    [InlineData("value: (i32) -> T", "value: (i64) -> T", "func [] (q: i32) -> i32 => q")]
    [InlineData("value: (i32) -> T", "value: (i32, i32) -> T", "func [] (q: i32) -> i32 => q")]
    public void ARefusedCandidateTakesTheEvidencePastItsMisfit(string fits, string misfits, string argument)
    {
        const string End = " => $abort(\"no value\")\n";
        var source = $"func g<T>(v: T, {fits}, code: i32) -> (T, i32){End}func g<T>(v: T, {misfits}, code: i32) -> (i32, T){End}func one(a: i32) -> i32 => a\n" +
            $"func k(c: bool, x: i32, t: (i32, i32), a: [2 of i32]) -> ()\n    let r: (i32, i32) = g(1, {argument}, 0)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 7.4.4: two candidates the same argument refuses are a compared pair too, beside the one that is selected; with none selected
    // the contract holds and no candidate applies.
    [Theory]
    [InlineData("", "(i32, T)", "(i64, T)", "(u8, T)", "t")]
    [InlineData("", "[2 of T]", "[3 of T]", "[4 of T]", "a")]
    [InlineData("NoApplicableOverload_Kd", "(string, T)", "(i64, T)", "(u8, T)", "t")]
    public void RefusedCandidatesCompareTheSameEvidence(string code, string first, string second, string third, string argument)
    {
        const string End = " => $abort(\"no value\")\n";
        var source = $"func g<T>(v: T, value: {first}, code: i32) -> (T, i32){End}func g<T>(v: T, value: {second}, code: i32) -> (i32, T){End}" +
            $"func g<T>(v: T, value: {third}, code: i32) -> (T, i32){End}func k(t: (i32, i32), a: [2 of i32]) -> ()\n    let r: (i32, i32) = g(1, {argument}, 0)";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(code, string.Join(", ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // SPEC 7.4.4, 10.8: a callable input whose signature misfits refuses the candidate, and the next one's still binds T.
    [Theory]
    [InlineData("T", "")]
    [InlineData("i32", "UnprovenAcquisitionCorrelation_Kd")]
    public void ASignaturePastAMisfittingOneIsEvidence(string result, string code)
    {
        const string End = "    return $abort(\"no value\")\n";
        var source = "func g<T, F, H>(v: T, p: F, q: H, code: i32) -> (T, i32)\n    F is Callable<(i32) -> ()>\n    H is Callable<(i32) -> T>\n" + End +
            "func g<T, F, H>(v: T, p: F, q: H, code: i64) -> (i32, T)\n    F is Callable<(i64) -> ()>\n    H is Callable<(i32) -> " + result + ">\n" + End +
            "func h(a: i32) -> () => ()\nfunc one(a: i32) -> i32 => a\n" + Body + "    let r: (i32, i32) = g(1, h, one, 0)";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(code, string.Join(", ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // SPEC 10.1 (TryCandidate's first refusal): a candidate its argument count refuses gives the record no later fact, though its trial
    // goes on to the call signature that misfits; one a missing parameter refuses keeps that fact, met before its refusal.
    [Theory]
    [InlineData("f(h, 1, 2)", false)]
    [InlineData("f(h)", true)]
    public void ARefusedCandidatesFactsAreItsFirstRefusals(string call, bool signature)
    {
        var path = Path.GetFullPath("FirstRefusal.kimi");
        var c = MinimalEmissionTest.Analyze("func h(q: string) -> () => ()\nfunc f<F>(a: F, b: i32)\n    F is Callable<(i32) -> ()>\n    return\n" + Body + "    " + call, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var record = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal("NoApplicableOverload_Kd", record.Code);
        Assert.Equal(signature, record.Note?.Contains("known call signature is (string) -> ()", StringComparison.Ordinal) == true);
    }

    // SPEC 7.4.4, then 10.5.1 paragraph 2 and 10.8: the same such whole correlates the slot, and inference then decides: a selection of
    // wholes, a whole of typed parts (10.5.1 paragraph 2's `consume([n, "x"])`) or a selection with no common Type leaves no
    // candidate applicable, and `[]` or a whole holding Never leaves T unbound.
    [Theory]
    [InlineData("NoApplicableOverload_Kd", Record + "func k(c: bool, x: i32, y: i64) -> ()\n    let e = record(if c => [x] else => [y], 0)")]
    [InlineData("NoApplicableOverload_Kd", Record + "func k(c: bool, x: i32, y: i64) -> ()\n    let e = record(if c => x else => y, 0)")]
    [InlineData("NoApplicableOverload_Kd", Record + "func k(c: bool, x: i32, y: i64) -> ()\n    let e = record([x, y], 0)")]
    [InlineData("UnboundTypeArgument_Kd", Choice + "    let e = record([], 0)")]
    [InlineData("UnboundTypeArgument_Kd", Never + Choice + "    let e = record([1, fail()], 0)")]
    public void TheCorrelationHoldsAndInferenceDecides(string code, string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(code, Assert.Single(TestDiagnostics.Of(c)).Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAdditionalWitnessCannotMasqueradeAsACommonUnresolvedSymbol(bool constructor)
    {
        var group = constructor
            ? "struct Item<T>\n    public init(value: T, witness: Tag<T>) => ()\n    public init(value: T, witness: Tag<ref/T>) => ()\n"
            : "func pick<T>(value: T, witness: Tag<T>) => ()\nfunc pick<T>(value: T, witness: Tag<ref/T>) => ()\n";
        var source = "struct Tag<T>\n    public init() => ()\n" + group + "let witness = Tag<ref/i32>.init()\n" + (constructor ? "let item = Item.init" : "pick") + "(42, witness)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingFailure.UnprovenAcquisitionCorrelation);
    }

    // SPEC 7.4.4: an equal Type that a typed argument gives along another structural path, or through an extra source, is no
    // correlation evidence: a Tuple element, a struct's Type argument, an Option payload, a generic structure, a method's and a
    // function's own slot, an expected result beside the argument, a ModeOnly pair's witness, a function reference, an anonymous
    // header's written Type (SPEC 10.5.4), a call signature (G512), a selection of typed sources at a structured slot (an extra
    // source for T in g<T> only) and a literal argument's part, a Tuple's element or a Dictionary's value (SPEC 10.5.1; G980-5
    // acq-dict); an expected result that fills the slot beside a such whole, and a whole at a bare slot holding a part that is not
    // such; and a part checked against the expected Type, a call or a contextual Case, alone or as a selection's source.
    [Theory]
    [InlineData(Tuple + Body + "    let x: (i32, i32) = (1, 2)\n    let c = C.init(x, 0)")]
    [InlineData(Pairs + Body + "    let c = C.init(P<i32, i32>.init(), 0)")]
    [InlineData("struct C<T>\n    public init(value: (T, Option<i32>), code: i32) => ()\n    public init(value: ref/(i64, Option<T>), name: string) => ()\n" + Body + "    let o: Option<i32> = .Some(2)\n    let x: (i32, Option<i32>) = (1, o)\n    let c = C.init(x, 0)")]
    [InlineData(Wrappers + "struct C<T>\n    public init(value: Box<(T, i32)>, code: i32) => ()\n    public init(value: ref/Box<(i64, T)>, name: string) => ()\n" + Body + "    let c = C.init(Box<(i32, i32)>.init(), 0)")]
    [InlineData(Methods + Body + "    let s = S.init()\n    let x: (i32, i32) = (1, 2)\n    s.m(x, 0)")]
    [InlineData("func f<U>(value: (U, i32), code: i32) => ()\nfunc f<U>(value: ref/(i64, U), name: string) => ()\n" + Body + "    let x: (i32, i32) = (1, 2)\n    f(x, 0)")]
    [InlineData(Tuple + Body + "    let x: (i32, i32) = (1, 2)\n    let c: C<i32> = C.init(x, 0)")]
    [InlineData(Wrappers + "struct Item<T>\n    public init(value: T, code: i32, witness: Tag<T>) => ()\n    public init(value: T, name: string, witness: Tag<Box<T>>) => ()\n" + Body + "    let n: i32 = 42\n    let item = Item.init(n, 0, Tag<i32>.init())")]
    [InlineData(Waiting + "func g(v: i32) -> () => ()\n" + Body + "    let n: i32 = 42\n    let item = Item.init(n, 0, g)")]
    [InlineData("struct Item<T>\n    public init(value: T, code: i32, f: (T) -> ()) => ()\n    public init(value: T, name: string, f: (i64) -> ()) => ()\n" + Body + "    let n: i32 = 42\n    let item = Item.init(n, 0, func [] (v: i32) => ())")]
    [InlineData(Signatures + "    F is Callable<((T, i32)) -> ()>\n" + Applied)]
    [InlineData(Elements + Body + "    let n: i32 = 42\n    let p: (i32, i32) = (1, 2)\n    let c = C.init(n, 0, (p, 1))")]
    [InlineData("struct C<T>\n    public init(value: T, code: i32, w: Dictionary<string, (T, i32)>) => ()\n    public init(value: T, name: string, w: Dictionary<string, (i64, T)>) => ()\n" + Body + "    let n: i32 = 42\n    let p: (i32, i32) = (1, 2)\n    let c = C.init(n, 0, [\"k\": p])")]
    [InlineData("func identity<T>(value: T) -> T => value@move\n" + Results + Body + "    let r: (i32, i32) = f(identity(1), 0)")]
    [InlineData(Results + Body + "    let r: (i32, i32) = f(42, 0)")]
    [InlineData(Choice + "    let r: ([2 of i32], i32) = record([2 of 1], 0)")]
    [InlineData(Choice + "    let r: (Dictionary<string, i32>, i32) = record([\"a\": 1], 0)")]
    [InlineData(Choice + "    let r: (Array<i32>, i32) = record(do => [1, 2], 0)")]
    [InlineData(Choice + "    let r: (Array<i32>, i32) = record(loop => exit [1, 2], 0)")]
    [InlineData(Never + Choice + "    let r: (Array<i32>, i32) = record(if c => [1, 2] else => fail(), 0)")]
    [InlineData(Choice + "    let e = record([func [] (v: i32) => ()], 0)")]
    [InlineData(Make + Choice + "    let e = record([x, make()], 0)")]
    [InlineData(Make + Choice + "    let e = record([if c => x else => make()], 0)")]
    [InlineData("func identity<U>(value: U) -> U => value@move\n" + Choice + "    let e = record(identity(1), 0)")]
    [InlineData(Make + Choice + "    let e = record(make(), 0)")]
    [InlineData(Make + Choice + "    let e = record(if c => 1 else => make(), 0)")]
    [InlineData(Make + Choice + "    let e = record(if c => make() else => 1, 0)")]
    [InlineData(JoinGroup + "func k(c: bool, v: i64, a: Option<i32>, b: Option<i64>) -> i32\n    return g(if c => a else => b, v, .None)")]
    [InlineData(Choice + "    let e = record(.Some(x), 0)")]
    public void EvidenceAlongAnotherPathIsNoCorrelation(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingFailure.UnprovenAcquisitionCorrelation);
    }

    // SPEC 7.4.4, 23.3: where both candidates bind the slot, from typed sources along different structural paths (the Elements row
    // above), the record shows the slot's two bindings, the group contract's then the corresponding declaration's, with the two
    // declarations (R7-E3 E3b-1, ruling 9's C-3).
    [Fact]
    public void BothBindingsKnownShowTheSlotsPair()
    {
        var path = Path.GetFullPath("AcquisitionCorrelation.kimi");
        var c = MinimalEmissionTest.Analyze(Elements + Body + "    let n: i32 = 42\n    let p: (i32, i32) = (1, 2)\n    let c = C.init(n, 0, (p, 1))", path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var record = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal("UnprovenAcquisitionCorrelation_Kd", record.Code);
        Assert.Equal(["T", "i32", "i32"], record.Reason!.Select(static x => x.Value));
        Assert.Equal(["Group contract", "Corresponding declaration"], record.Related!.Select(static x => x.Label));
    }

    // SPEC 10.5.1, 10.8: a waiting part, whole, as a Tuple element or as a join's results, and a Never part are never evidence, so a
    // parameter that only they reach does not break the correlation, for a Literal or a typed source alike.
    [Theory]
    [InlineData(Waiting + Body + "    let item = Item.init(42, 0, func [] (v) => ())")]
    [InlineData(Waiting + Body + "    let n: i32 = 42\n    let item = Item.init(n, 0, func [] (v) => ())")]
    [InlineData("struct Item<T>\n    public init(value: T, code: i32, w: (i32, (T) -> ())) => ()\n    public init(value: T, name: string, w: (i32, () -> ())) => ()\n" + Body + "    let n: i32 = 42\n    let item = Item.init(n, 0, (1, func [] (v) => ()))")]
    [InlineData(Joins + "    return g(if c => .None else => .None, v, b)")]
    [InlineData(Never + "struct C<T>\n    public init(value: (T, i32), code: i32, w: T) => ()\n    public init(value: ref/(i64, T), name: string, w: T) => ()\n" + Body + "    let n: i32 = 42\n    let c = C.init(fail(), 0, n)")]
    [InlineData(Never + Elements + Body + "    let n: i32 = 42\n    let c = C.init(n, 0, (fail(), 1))")]
    [InlineData(Make + Choice + "    let e = record(if c => x else => make(), 0)")]
    public void WaitingAndNeverPartsGiveNoEvidence(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 23.1.2 (DECISIONS BU-78 site 3; PLAN G1939): a failed part, as a join's source or alone at a bare slot, makes its position
    // wait, so it is no evidence and adds no record; nor does it where a whole at a bare slot holds it, at any depth.
    [Theory]
    [InlineData(Joins + "    return g(if c => undefinedName else => .None, v, b)")]
    [InlineData(Choice + "    let e = record(undefinedName, 0)")]
    [InlineData(Choice + "    let e = record([undefinedName], 0)")]
    [InlineData(Choice + "    let e = record((undefinedName, 1), 0)")]
    [InlineData(Choice + "    record(if c => [undefinedName] else => [1], 0)")]
    [InlineData(Choice + "    let e = record([2 of undefinedName], 0)")]
    public void AFailedPartIsNoEvidence(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal("UnresolvedBinding_Kd", Assert.Single(TestDiagnostics.Of(c)).Code);
    }

    // SPEC 7.4.4, 23.1.2: whatever a failed part were, the correlation still fails independently: beside a waiting part, at a structured
    // slot whose occurrences differ, and beside a place that only a literal reaches, which the expected result fills.
    [Theory]
    [InlineData(Make + Choice + "    let e = record([undefinedName, make()], 0)")]
    [InlineData(Tuple + Body + "    let c = C.init((undefinedName, 1), 0)")]
    [InlineData(Choice + "    let r: ((i32, i32), i32) = record((undefinedName, 1), 0)")]
    public void AFailedPartHidesNoIndependentFailure(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(["UnprovenAcquisitionCorrelation_Kd", "UnresolvedBinding_Kd"], TestDiagnostics.Of(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
    }

    // SPEC 10.2.2 item 2, 10.8.1, 12.3.1 (PLAN G924, K's revision; F's rulings 68 and 74): at an expected `ref/U` a returned value that is
    // no borrow value is matched against U. So `(T, i32)` at `ref/(i32, i32)` is filled at `(i32, i32)`, the Literal correlates T, and
    // the result is one owner temporary, borrowed (before G924 the reference matched nothing and no candidate applied).
    [Fact]
    public void AnExpectedReferenceFillsAReturnedValueAtItsReferent()
    {
        var c = MinimalEmissionTest.Analyze(Results + Body + "    let r: ref/(i32, i32) = f(42, 0)");
        c.Binding.ReportDiagnostics();
        Assert.Empty(TestDiagnostics.Of(c));
    }

    // SPEC 10.8, 10.3: an expected result is evidence only at the occurrences its structural fill reaches: none of a result it does not
    // match, and only Tuple.0 of `(T, Option<T>)` against `(i32, Box<i32>)`. So the Literal alone, or with the same reached path,
    // correlates T, and the call reports only that no candidate fits the expected result.
    [Theory]
    [InlineData(Results + Body + "    let r: i64 = f(42, 0)")]
    [InlineData(Wrappers + "func f<T>(value: T, code: i32) -> (T, Option<T>) => (value@move, .None)\nfunc f<T>(value: T, name: string) -> (T, Option<i64>) => (value@move, .None)\n" + Body + "    let r: (i32, Box<i32>) = f(42, 0)")]
    public void AnExpectedResultIsEvidenceOnlyWhereItsFillReaches(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal("NoApplicableOverload_Kd", Assert.Single(TestDiagnostics.Of(c)).Code);
    }

    // SPEC 7.4.4, 10.8, 10.5.1: the same witness or call-signature path, a Tuple element at its own position below a `ref/` layer
    // one candidate has, an expected result that fills nothing an argument binds, and a fixed explicit binding establish the contract.
    [Theory]
    [InlineData("struct C<T>\n    public init(value: T, code: i32, w: ref/(T, i32)) => ()\n    public init(value: T, name: string, w: (T, i64)) => ()\n" + Body + "    let n: i32 = 42\n    let c = C.init(n, 0, (n, 1))")]
    [InlineData(Wrappers + "struct Item<T>\n    public init(value: T, code: i32, witness: Tag<T>) => ()\n    public init(value: T, name: string, witness: Tag<T>) => ()\n" + Body + "    let n: i32 = 42\n    let item = Item.init(n, 0, Tag<i32>.init())")]
    [InlineData(Signatures + "    F is Callable<(T) -> ()>\n" + Applied)]
    [InlineData(Results + Body + "    let n: i32 = 42\n    let r: (i32, i32) = f(n, 0)")]
    [InlineData("func f<T>(value: T, code: i32) -> (T, i32) => (value@move, 0)\nfunc f<T>(value: T, name: string) -> (T, i32) => (value@move, 0)\n" + Body + "    let n: i32 = 42\n    let r: (i32, i32) = f(n, 0)")]
    [InlineData(Methods + Body + "    let s = S.init()\n    let x: (i32, i32) = (1, 2)\n    s.m<i32>(x, 0)")]
    [InlineData(Pairs + Body + "    let c = C<i32>.init(P<i32, i32>.init(), 0)")]
    public void TheSameEvidenceOrAFixedBindingEstablishesTheContract(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // A rejected correlation, and a whole that is such (SPEC 7.4.4's example), re-bind with no allocation.
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData(Crossed + "let c = C.init(x, 0)", false)]
    [InlineData(Record + "let entry = record([1, 2], 0)", true)]
    public void RejectedCorrelationReusesContractsAndFacts(string source, bool complete)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var same = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => same &= c.Bind().IsComplete == complete));
        Assert.True(same);
        Assert.Equal(!complete, c.Binding.Issues.Any(x => x.Failure == BindingFailure.UnprovenAcquisitionCorrelation));
    }
}
