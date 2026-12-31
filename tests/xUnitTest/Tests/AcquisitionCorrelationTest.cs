// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Diagnostics;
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
    private const string Two = "func h<T>(a: T, b: T, code: i32) -> () => ()\nfunc h<T>(a: T, b: T, name: string) -> () => ()\nstruct Node\n    public init() => ()\n";
    private const string Conflict = "func g<A, T>(a: ref/Array<i32>, b: ref/Array<i64>, w: T, code: i32) -> (T, A) => $abort(\"no value\")\nfunc g<A, T>(a: ref/A, b: ref/A, w: T, code: i32) -> (A, T) => $abort(\"no value\")\nfunc k(x: i32, z: i64) -> ()\n";
    private const string ConflictHang = "func g<A, s/T>(a: ref/Array<i32>, b: ref/Array<i64>, w: s/T, spare: s/Option<i32>, code: i32) -> (s/T, A)\n    s is owner or ref\n    return $abort(\"no value\")\nfunc g<A, s/T>(a: ref/A, b: ref/A, w: s/T, spare: s/Option<i32>, code: i32) -> (A, s/T)\n    s is owner or ref\n    return $abort(\"no value\")\nfunc k(x: i32, z: i64) -> ()\n";
    private const string Pair = "func pair<T>(a: T, b: T, code: i32) -> (T, i32) => (a@move, code)\nfunc pair<T>(a: T, b: T, name: string) -> (i64, T) => (0, a@move)\n";
    private const string PairHang = "func pair<s/T>(a: s/T, b: s/T, spare: s/Option<i32>, code: i32) -> (s/T, i32)\n    s is owner or ref\n    return $abort(\"no value\")\nfunc pair<s/T>(a: s/T, b: s/T, spare: s/Option<i32>, name: string) -> (i64, s/T)\n    s is owner or ref\n    return $abort(\"no value\")\nfunc k(x: i32) -> ()\n";
    private const string Refusable = "func f<U>(value: (U, i32), code: i32) => ()\nfunc f<U>(value: ref/(i64, U), name: string) => ()\nfunc k(x: (i64, i32)) -> ()\n";
    private const string Items = "struct Item<T>\n    public init(value: T, code: i32) => ()\n    public init(value: T, name: string) => ()\n";
    private const string Structures = "func f<T>(value: Array<T>, code: i32) -> Option<T> => $abort(\"no value\")\nfunc f<T>(value: Array<T>, name: string) -> Option<T> => $abort(\"no value\")\nfunc t<T>(value: (T, i32), code: i32) -> Option<T> => $abort(\"no value\")\nfunc t<T>(value: (T, i32), name: string) -> Option<T> => $abort(\"no value\")\nfunc cl<T>(value: Array<(T) -> i32>, code: i32) -> Option<T> => $abort(\"no value\")\n";
    private const string Applied = "    return\nfunc g(v: i32) -> () => ()\n" + Body + "    let n: i32 = 42\n    h(n, 0, g)";
    private const string AppliedAlone = "    return\nfunc g(v: i32) -> () => ()\n" + Make + Body + "    h(make(), 0, g)";
    private const string Hang = "func f<s/T>(value: s/T, spare: s/Option<i32>, code: i32) -> (s/T, i32)\n    s is owner or ref\n    return $abort(\"no value\")\nfunc f<s/T>(value: s/T, spare: s/Option<i32>, name: string) -> (i64, s/T)\n    s is owner or ref\n    return $abort(\"no value\")\n";
    private const string HangChoice = Hang + "func k(c: bool, x: i32) -> ()\n";
    private const string Largest = "func largest<T>(a: T, b: T) -> T\n    T is PrimitiveInteger\n    return if a > b => a else => b\nfunc largest<T>(a: T, b: T, c: T) -> T\n    T is PrimitiveInteger\n    return largest(largest(a, b), c)\n";
    private const string Clamp = "func clamp<T>(value: T, high: T) -> T\n    T is PrimitiveInteger\n    return if value > high => high else => value\nfunc clamp<T>(value: T, low: T, high: T) -> T\n    T is PrimitiveInteger\n    return if value < low => low else if value > high => high else => value\n";
    private const string Note = "func note<s/T>(value: s/T, last: s/Option<i32>) -> i32\n    s is owner or ref\n    return 1\nfunc note<s/T>(value: s/T, last: s/Option<i32>, next: s/T) -> i32\n    s is owner or ref\n    return 2\n";
    private const string Pick = "func pick<s/T>(spare: s/Option<i32>, a: s/T) -> s/T\n    s is owner or ref\n    return a@move\nfunc pick<s/T>(spare: s/Option<i32>, a: s/T, b: s/T) -> s/T\n    s is owner or ref\n    return b@move\n";
    private const string Witness = "struct Tag<T>\n    public init() => ()\nstruct Item<T>\n    public let value: T\n    public init(value: T, witness: Tag<T>, code: i32) => self.value = value@move\n    public init(value: T, witness: Tag<ref/T>, name: string) => self.value = value@move\n";
    private const string Take = "func same<V>(v: V) -> V => v@move\nfunc take<T>(x: T, y: T.(Indexable<isize>).Element) -> i32\n    T is Indexable<isize>\n    return 1\nfunc take<T>(x: T, y: T.(Indexable<isize>).Element, z: T) -> i32\n    T is Indexable<isize>\n    return 2\n";
    private const string Task = "func task<s/T, F>(job: F, y: s/Option<i32>) -> i32\n    s is owner or ref\n    F is Callable<() -> s/T>\n    return 1\nfunc task<s/T, F>(job: F, y: s/Option<i32>, z: s/T) -> i32\n    s is owner or ref\n    F is Callable<() -> s/T>\n    return 2\nfunc erased<s/T>(job: () -> s/T, y: s/Option<i32>) -> i32\n    s is owner or ref\n    return 1\nfunc erased<s/T>(job: () -> s/T, y: s/Option<i32>, z: s/T) -> i32\n    s is owner or ref\n    return 2\nfunc five() -> i32 => 5\nfunc stop() -> Never => $abort(\"stop\")\n";
    private const string Holder = "struct Job<F>\n    public let work: F\n    public init(work: F) => self.work = work@move\nfunc runOr<T, F>(job: ref/Job<F>, other: T, ready: bool) -> T\n    F is Callable<() -> T>\n    if ready => return job.work()\n    return other@move\nfunc runOr<T, F>(jobs: ref/Array<F>, other: T, ready: bool) -> T\n    F is Callable<() -> T>\n    if ready => return jobs[0]()\n    return other@move\nfunc obeys<T, F>(rule: ref/Job<F>, value: T) -> bool\n    F is Callable<(T) -> bool>\n    return rule.work(value@move)\nfunc obeys<T, F>(rule: ref/Job<F>, value: T, times: i32) -> bool\n    F is Callable<(ref/T) -> bool>\n    return rule.work(value@ref)\nfunc five() -> i32 => 5\nfunc bigAt(n: ref/i32) -> bool => n@follow > 4\n";
    private const string Listener = "func each<T>(v: T, act: (T) -> (), at: i32) -> string\n    T is PrimitiveInteger\n    act(v)\n    return \"number\"\nfunc each<T>(v: T, act: (T) -> (), at: string) -> string\n    act(v@move)\n    return \"name\"\nfunc show(n: ref/i32) => ()\nfunc tell(t: ref/string) => ()\n";
    private const string OrElse = "func larger<T>(a: T, b: T) -> T\n    T is PrimitiveInteger\n    return if a > b => a else => b\nfunc orElse<T, F>(value: T, ready: bool, make: F) -> T\n    F is Callable<() -> T>\n    return if ready => value@move else => make()\nfunc orElse<T, F>(value: T, name: string, make: F) -> T\n    F is Callable<() -> T>\n    return value@move\nfunc stop() -> Never => $abort(\"stop\")\n";
    private const string Main = "public func main()\n    let k: i32 = 5\n    let n = k@ref\n    let c = k > 3\n    let last: Option<i32> = .Some(1)\n";

    [Theory]
    [InlineData("let c = C.init(x, 0)")]
    [InlineData("let c = C.init(x, code: 0)")]
    [InlineData("let c = C.init(x)")]
    [InlineData("let c: C<i64> = C.init(x, 0)")]
    public void WholeGroupCorrelationPrecedesApplicability(string call)
    {
        var c = MinimalEmissionTest.Analyze(Crossed + call);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingRequirement.UnprovenAcquisitionCorrelation);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Failure == BindingRequirement.ParameterShapeMismatch);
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
    [InlineData(Choice + "    let e = record(x..10, 0)")]
    [InlineData(Choice + "    let e = record(if c => x..10 else => x..20, 0)")] // O-1256 (A): a join of mixed ranges
    [InlineData(Choice + "    let e = record(if c => x..10 else => 0..3, 0)")]
    [InlineData(Choice + "    let e = record(loop => exit x..=10, 0)")]
    [InlineData(Items + "func k(c: bool, x: i32) -> ()\n    let e = Item.init(do => x..10, 0)")]
    public void AWholeOfSuchPartsIsOneEvidenceAtABareSlot(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 7.4.4, 10.2.2 item 1: one candidate's Constraint makes T a read Type, which binds what the reference layers of the evidence end in. Evidence
    // without a layer at T, a literal, a whole, an owned value or a borrow at `ref/T`, binds T alike in both; a borrowed value at a bare T is read
    // through in one alone, so it is no common source, and `n` at `ref/T` beside it is one (DECISIONS Q155).
    [Theory]
    [InlineData("PrimitiveInteger", "put(1, n, 0)", "clean")]
    [InlineData("PrimitiveInteger", "put(n, n, \"a\")", "clean")]
    [InlineData("PrimitiveInteger", "put(n, r, 0)", "clean")]
    [InlineData("PrimitiveInteger", "put(if c => n else => 2, r, \"a\")", "clean")]
    [InlineData("PrimitiveInteger", "put([1, 2], [3], \"a\")", "clean")]
    [InlineData("Position", "put(^1, ^2, 0)", "clean")]
    [InlineData("PrimitiveInteger", "put(\"x\", \"y\", 0)", "1*NoApplicableOverload_Kd")]
    [InlineData("PrimitiveInteger", "put(r, n, 0)", "clean")]
    [InlineData("PrimitiveInteger", "put(r, make(), 0)", "1*UnprovenAcquisitionCorrelation_Kd")]
    [InlineData("PrimitiveInteger", "put(if c => r else => r, make(), 0)", "1*UnprovenAcquisitionCorrelation_Kd")]
    public void AReadTypeBindsItsSlotAsAnyOtherWhereNoLayerIsRead(string contract, string call, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"func put<T>(v: T, by: ref/T, at: i32)\n    T is {contract}\n    return\nfunc put<T>(v: T, by: ref/T, at: string) => ()\n{Make}func go(c: bool, n: i32, r: ref/i32) => {call}"));

    // SPEC 7.4.4 ("before candidates are filtered"; "candidate elimination ... never establish[es] a correlation"), 10.8: a candidate that
    // an argument refuses still takes T from the parts after the misfit (an element, a Field's Type, a length, a call signature or a
    // closure's header), as the other candidate does, so the expected result fills T in neither; two refused candidates likewise.
    [Theory]
    [InlineData("value: (i32, T)", "value: (i64, T)", "t")]
    [InlineData("value: (i32, T)", "value: (i64, T)", "(x, x)")]
    [InlineData("value: (i32, T)", "value: (i64, T)", "if c => t else => (x, x)")]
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
            "func h(a: i32) -> () => ()\nfunc one(a: i32) -> i32 => a\n" + Make + Body + "    let r: (i32, i32) = g(make(), h, one, 0)";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(code, string.Join(", ", TestDiagnostics.Of(c).Select(static x => x.Code)));
    }

    // SPEC 10.1 (TryCandidate's first refusal): a candidate its argument count refuses gives the record no later fact, though its trial
    // goes on to the call signature that misfits; one a missing parameter refuses keeps that fact, met before its refusal. The misfit
    // is a fact only at a part of S holding an unbound slot (SPEC 10.8; PLAN G2824): `(i32) -> ()` holds none, so h's signature is no
    // evidence there and the record names none (it named the misfit before), while `(T) -> T` misfits at T, bound to string.
    [Theory]
    [InlineData("f(h, 1, 2)", "<T, F>", "(T) -> T", false)]
    [InlineData("f(h)", "<T, F>", "(T) -> T", true)]
    [InlineData("f(h)", "<F>", "(i32) -> ()", false)]
    public void ARefusedCandidatesFactsAreItsFirstRefusals(string call, string slots, string required, bool signature)
    {
        var path = Path.GetFullPath("FirstRefusal.kimi");
        var c = MinimalEmissionTest.Analyze("func h(q: string) -> () => ()\nfunc f" + slots + "(a: F, b: i32)\n    F is Callable<" + required + ">\n    return\n" + Body + "    " + call, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var record = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal("NoApplicableOverload_Kd", record.Code);
        Assert.Equal(signature, record.Note?.Contains("known call signature is (string) -> ()", StringComparison.Ordinal) == true);
    }

    // SPEC 10.8, 10.1 step 4 (PLAN G1884): the expected result fills only an unbound slot, so it is no evidence for one a typed part binds,
    // alone, in a whole whose every place holds one, across the wholes of two arguments, or past the wholes another slot's conflict refuses.
    [Theory]
    [InlineData(Choice + "    let r: (i32, i32) = record(x, 0)")]
    [InlineData(Choice + "    let r: (Array<i32>, i32) = record([x], 0)")]
    [InlineData(Choice + "    let r: (Array<i32>, i32) = record([x, 1], 0)")]
    [InlineData(Choice + "    let r: ((i32, i32), i32) = record((x, x), 0)")]
    [InlineData(Pair + "func k(x: i32, y: i32) -> ()\n    let r: ((i32, i32), i32) = pair((x, 1), (2, y), 0)")]
    [InlineData(Conflict + "    let r: (Array<i32>, Array<i32>) = g([x], [z], [x], 0)")]
    public void AnExpectedResultFillsOnlyWhatNoTypedEvidenceBinds(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 7.4.4, then 10.5.1 paragraph 2 and 10.8: the same such whole correlates the slot, and inference then decides: a selection of
    // wholes, a whole of typed parts (10.5.1 paragraph 2's `consume([n, "x"])`) or a selection with no common Type leaves no
    // candidate applicable, and `[]` or a whole holding Never leaves T unbound. So do two arguments that disagree at T ("equal complete
    // Types are not required"), a count or a later argument no candidate takes beside a typed part at T, and two candidates one
    // argument refuses at another part.
    [Theory]
    [InlineData("NoApplicableOverload_Kd", Record + "func k(c: bool, x: i32, y: i64) -> ()\n    let e = record(if c => [x] else => [y], 0)")]
    [InlineData("NoApplicableOverload_Kd", Record + "func k(c: bool, x: i32, y: i64) -> ()\n    let e = record(if c => x else => y, 0)")]
    [InlineData("NoApplicableOverload_Kd", Record + "func k(c: bool, x: i32, y: i64) -> ()\n    let e = record([x, y], 0)")]
    [InlineData("NoApplicableOverload_Kd", Two + "func k(a: i32, b: i64) -> ()\n    h(a, b, 0)")]
    [InlineData("NoApplicableOverload_Kd", Two + "func k(r: ref/Node, n: i32) -> ()\n    h(r, n, 0)")]
    [InlineData("NoApplicableOverload_Kd", Choice + "    let r: (i32, i32) = record(x)")]
    [InlineData("NoApplicableOverload_Kd", Choice + "    let r: (Array<i32>, i32) = record([x])")]
    [InlineData("NoApplicableOverload_Kd", Choice + "    let r: (Array<i32>, i32) = record([x], true)")]
    [InlineData("NoApplicableOverload_Kd", Items + Body + "    let item: Item<i64> = Item.init(42)")]
    [InlineData("NoApplicableOverload_Kd", "func g<T>(v: T, value: (u8, T), code: i32) -> (T, i32) => (v@move, 0)\nfunc g<T>(v: T, value: (i64, T), code: i32) -> (i32, T) => (0, v@move)\nfunc k(t: (i32, i32)) -> ()\n    let r: (i32, i32) = g(1, t, 0)")]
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
        var source = "struct Tag<T>\n    public init() => ()\n" + Make + group + "let witness = Tag<ref/i32>.init()\n" + (constructor ? "let item = Item.init" : "pick") + "(make(), witness)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingRequirement.UnprovenAcquisitionCorrelation);
    }

    // SPEC 7.4.4 (DECISIONS Q155: each call has an argument that hangs on the slot and is itself no common source): an equal Type that a
    // typed argument gives along another structural path, or through an extra source, is no
    // correlation evidence: a Tuple element, a struct's Type argument, an Option payload, a generic structure, a method's and a
    // function's own slot, an expected result beside the argument, two witnesses of equal modes alone, a function reference, an anonymous
    // header's written Type (SPEC 10.5.4), a call signature (G512), a selection of typed sources at a structured slot (an extra
    // source for T in g<T> only) and a literal argument's part, a Tuple's element or a Dictionary's value (SPEC 10.5.1; G980-5
    // acq-dict); an expected result that fills the slot beside a literal or a such whole with a place only literals reach (SPEC 4.3.1),
    // whatever refuses the candidates, and a whole at a bare slot holding a part that is not such; a Never argument, which is none (SPEC
    // 10.8); and a part checked against the expected Type, a call or a contextual Case, alone or as a selection's source.
    [Theory]
    [InlineData(Tuple + Body + "    let x: (i32, i32) = (1, 2)\n    let c = C.init(x, 0)")]
    [InlineData(Pairs + Body + "    let c = C.init(P<i32, i32>.init(), 0)")]
    [InlineData("struct C<T>\n    public init(value: (T, Option<i32>), code: i32) => ()\n    public init(value: ref/(i64, Option<T>), name: string) => ()\n" + Body + "    let o: Option<i32> = .Some(2)\n    let x: (i32, Option<i32>) = (1, o)\n    let c = C.init(x, 0)")]
    [InlineData(Wrappers + "struct C<T>\n    public init(value: Box<(T, i32)>, code: i32) => ()\n    public init(value: ref/Box<(i64, T)>, name: string) => ()\n" + Body + "    let c = C.init(Box<(i32, i32)>.init(), 0)")]
    [InlineData(Methods + Body + "    let s = S.init()\n    let x: (i32, i32) = (1, 2)\n    s.m(x, 0)")]
    [InlineData("func f<U>(value: (U, i32), code: i32) => ()\nfunc f<U>(value: ref/(i64, U), name: string) => ()\n" + Body + "    let x: (i32, i32) = (1, 2)\n    f(x, 0)")]
    [InlineData(Tuple + Body + "    let x: (i32, i32) = (1, 2)\n    let c: C<i32> = C.init(x, 0)")]
    [InlineData(Wrappers + "struct Item<T>\n    public init(value: T, code: i32, witness: Tag<T>) => ()\n    public init(value: T, name: string, witness: Tag<Box<T>>) => ()\n" + Make + Body + "    let item = Item.init(make(), 0, Tag<i32>.init())")]
    [InlineData(Waiting + "func g(v: i32) -> () => ()\n" + Make + Body + "    let item = Item.init(make(), 0, g)")]
    [InlineData("struct Item<T>\n    public init(value: T, code: i32, f: (T) -> ()) => ()\n    public init(value: T, name: string, f: (i64) -> ()) => ()\n" + Make + Body + "    let item = Item.init(make(), 0, func [] (v: i32) => ())")]
    [InlineData(Signatures + "    F is Callable<((T, i32)) -> ()>\n" + AppliedAlone)]
    [InlineData(Elements + Make + Body + "    let p: (i32, i32) = (1, 2)\n    let c = C.init(make(), 0, (p, 1))")]
    [InlineData("struct C<T>\n    public init(value: T, code: i32, w: Dictionary<string, (T, i32)>) => ()\n    public init(value: T, name: string, w: Dictionary<string, (i64, T)>) => ()\n" + Make + Body + "    let p: (i32, i32) = (1, 2)\n    let c = C.init(make(), 0, [\"k\": p])")]
    [InlineData("func identity<T>(value: T) -> T => value@move\n" + Results + Body + "    let r: (i32, i32) = f(identity(1), 0)")]
    [InlineData(HangChoice + "    let r: (i32, i32) = f(42, .None, 0)")]
    [InlineData(HangChoice + "    let r: (i32, i32) = f(42, .None)")]
    [InlineData(HangChoice + "    let r: (i32, i32) = f(42, .None, true)")]
    [InlineData(HangChoice + "    let r: (i32, i32) = f(42, .None, other: 0)")]
    [InlineData(HangChoice + "    let r: (Array<i32>, i32) = f([1, 2], .None, 0)")]
    [InlineData(HangChoice + "    let r: ((i32, i32), i32) = f((x, 1), .None, 0)")]
    [InlineData(HangChoice + "    let r: (Array<(i32, i32)>, i32) = f([(x, 1)], .None, 0)")]
    [InlineData(HangChoice + "    let r: (Dictionary<i32, i32>, i32) = f([x: 1], .None, 0)")]
    [InlineData(PairHang + "    let r: ((i32, i32), i32) = pair((x, 1), (2, 3), .None, 0)")]
    [InlineData(ConflictHang + "    let r: (Array<i32>, Array<i32>) = g([x], [z], [1], .None, 0)")]
    [InlineData(Never + Choice + "    let e = record(fail(), 0)")]
    [InlineData(HangChoice + "    let r: ([2 of i32], i32) = f([2 of 1], .None, 0)")]
    [InlineData(HangChoice + "    let r: (Dictionary<string, i32>, i32) = f([\"a\": 1], .None, 0)")]
    [InlineData(HangChoice + "    let r: (Array<i32>, i32) = f(do => [1, 2], .None, 0)")]
    [InlineData(HangChoice + "    let r: (Array<i32>, i32) = f(loop => exit [1, 2], .None, 0)")]
    [InlineData(Never + HangChoice + "    let r: (Array<i32>, i32) = f(if c => [1, 2] else => fail(), .None, 0)")]
    [InlineData(Choice + "    let e = record([func [] (v: i32) => ()], 0)")]
    [InlineData(Make + Choice + "    let e = record((x, make()), 0)")]
    [InlineData("func identity<U>(value: U) -> U => value@move\n" + Choice + "    let e = record(identity(1), 0)")]
    [InlineData(Make + Choice + "    let e = record(make(), 0)")]
    [InlineData(Make + Choice + "    let e = record(if c => 1 else => make(), 0)")]
    [InlineData(Make + Choice + "    let e = record(if c => make() else => 1, 0)")]
    [InlineData(Make + Choice + "    let e = record(if c => x..10 else => make()..3, 0)")]
    [InlineData(JoinGroup + Make + "func k(c: bool, a: Option<i32>, b: Option<i64>) -> i32\n    return g(if c => a else => b, make(), .None)")]
    [InlineData(Choice + "    let e = record(.Some(x), 0)")]
    public void EvidenceAlongAnotherPathIsNoCorrelation(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Contains(c.Binding.Issues, x => x.Failure == BindingRequirement.UnprovenAcquisitionCorrelation);
    }

    // SPEC 7.4.4, 23.3: where both candidates bind the slot, from typed sources along different structural paths (the Elements row
    // above), the record shows the slot's two bindings, the group contract's then the corresponding declaration's, with the two
    // declarations (R7-E3 E3b-1, ruling 9's C-3).
    [Fact]
    public void BothBindingsKnownShowTheSlotsPair()
    {
        var path = Path.GetFullPath("AcquisitionCorrelation.kimi");
        var c = MinimalEmissionTest.Analyze(Elements + Make + Body + "    let p: (i32, i32) = (1, 2)\n    let c = C.init(make(), 0, (p, 1))", path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var record = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal("UnprovenAcquisitionCorrelation_Kd", record.Code);
        Assert.Equal(["T", "i32", "i32"], record.Reason!.Select(static x => x.Value));
        Assert.Equal(["Group contract", "Corresponding declaration"], record.Related!.Select(static x => x.Label));
    }

    // SPEC 7.4.4, 10.1 step 3: the pair is each candidate's solution: a candidate an argument refuses keeps what the others bind, in
    // either argument order; a constructor whose arguments do not map has no construction to solve, so its record names T alone.
    [Theory]
    [InlineData(Tuple + "func k(x: (i64, i32)) -> ()\n    let c = C.init(x)", new[] { "T" })]
    [InlineData(Refusable + "    f(x, 0)", new[] { "U", "i64", "i32" })]
    [InlineData(Refusable + "    f(code: 0, value: x)", new[] { "U", "i64", "i32" })]
    public void ARefusedCandidatesPairIsItsSolution(string source, string[] reason)
    {
        var path = Path.GetFullPath("RefusedPair.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var record = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics);
        Assert.Equal("UnprovenAcquisitionCorrelation_Kd", record.Code);
        Assert.Equal(reason, record.Reason!.Select(static x => x.Value));
    }

    // SPEC 7.4.4, 10.5.1 (the owner's O-949 (B)): a selection or a literal with a part that awaits its call is evidence at a bare slot
    // where the slot binds from it: every place without a literal holds a typed part. The expected result then finds the slot bound
    // and is no source, whatever the paths of the results.
    [Theory]
    [InlineData("if c => x else => make()", "i32")]
    [InlineData("if c => o else => .None", "Option<i32>")]
    [InlineData("if c => q@move else => func [] (v: i32) -> i32 => v", "(i32) -> i32")]
    [InlineData("[x, make()]", "Array<i32>")]
    [InlineData("[if c => x else => make()]", "Array<i32>")]
    [InlineData("if c => [x] else => [make()]", "Array<i32>")]
    [InlineData("if c => make() else => [x, make()]", "Array<i32>")]
    [InlineData("if c => (x, make()) else => (make(), x)", "(i32, i32)")]
    public void AWholeWithATypedPartAtEachPlaceIsEvidence(string argument, string type)
        => CorrelatesABareSlot(argument, type, "clean");

    // SPEC 7.4.4, 10.5.1, 10.8: where a place holds only a literal or a part that awaits its call, or a place holds Never, the slot does
    // not bind from the whole and not every part is such, so the whole is no evidence and the result Types decide: one path in every
    // result (a construction's owner Type included) correlates the slot; two paths, or no expected result, do not.
    [Theory]
    [InlineData("(x, make())", "(i32, i32)")]
    [InlineData("if c => (x, make()) else => (x, make())", "(i32, i32)")]
    [InlineData("if c => 1 else => make()", "i32")]
    [InlineData("[1, make()]", "Array<i32>")]
    [InlineData("([x, make()], 1)", "(Array<i32>, i32)")]
    public void AWholeWithAnOpenPlaceLeavesTheResultPathsToDecide(string argument, string type)
        => CorrelatesABareSlot(argument, type, "1*UnprovenAcquisitionCorrelation_Kd");

    // SPEC 10.5.1, 14.9.2 (PLAN G2551): below a written structure, a literal source beside a waiting one is classified by its parts, as
    // at a bare slot: a typed part, a written header or, after selection, a literal's default is evidence at its place in every candidate,
    // in any source order and through `do`; a literal beside a reference part there meets it at its read Type (4.3.1), so the expected
    // `Option<i32>` fits, and a lone reference part binds the reference Type, which it does not; parts that do not meet make no candidate
    // apply; where nothing is typed each waiting part fails on its own; and where a part failed, no place is evidence, though a mixed
    // range beside a literal with such a part is, and no literal fits its Type (SPEC 4.6.2, 23.1.2).
    [Theory]
    [InlineData("let r = f(if c => [x] else => make(), 0)", "clean")]
    [InlineData("let r = f(if c => make() else => [x], 0)", "clean")]
    [InlineData("let r = f(if c => [1] else => make(), 0)", "clean")]
    [InlineData("let r = f(do => if c => [x] else => make(), 0)", "clean")]
    [InlineData("let r = t(if c => (x, 2) else => make(), 0)", "clean")]
    [InlineData("let r = cl(if c => [func [] (v: i32) -> i32 => v] else => make(), 0)", "clean")]
    [InlineData("let r: Option<i32> = f(if c => [n, 1] else => make(), 0)", "clean")]
    [InlineData("let r: Option<i32> = f(if c => [n] else => (if d => [1] else => make()), 0)", "clean")]
    [InlineData("let r: Option<i32> = t(if c => (n, 2) else => (if d => (1, 2) else => make()), 0)", "clean")]
    [InlineData("let r = f(if c => [n] else => (if d => [1] else => make()), 0)", "clean")]
    [InlineData("let r: Option<i32> = f(if c => [n] else => make(), 0)", "1*NoApplicableOverload_Kd")]
    [InlineData("let r = f(if c => [x] else => (if d => [z] else => make()), 0)", "1*NoApplicableOverload_Kd")]
    [InlineData("let r = f(if c => [make()] else => make(), 0)", "2*UnboundTypeArgument_Kd")]
    [InlineData("let r = f([[make()], make()], 0)", "2*UnboundTypeArgument_Kd")]
    [InlineData("let r = f([make(), [make()]], 0)", "2*UnboundTypeArgument_Kd")]
    [InlineData("let r = f([make(), (make(), 1)], 0)", "2*UnboundTypeArgument_Kd")]
    [InlineData("let r = f([(make(), 1), make()], 0)", "2*UnboundTypeArgument_Kd")]
    [InlineData("let r = f([(make(), 1), (make(), 1), make()], 0)", "3*UnboundTypeArgument_Kd")]
    [InlineData("let r = f([[make()], make(), [1]], 0)", "clean")]
    [InlineData("let r = f([[1], make(), [make()]], 0)", "clean")]
    [InlineData("let r = f(if c => [x] else => undefinedName, 0)", "1*UnresolvedBinding_Kd")]
    [InlineData("let r = t((if c => (undefinedName, 1) else => x..10, 2), 0)", "1*NoApplicableOverload_Kd 1*UnresolvedBinding_Kd")]
    public void APlaceBelowAStructureIsEvidenceBesideAWaitingSource(string use, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(Structures + Make + $"func k(c: bool, d: bool, x: i32, z: i64, n: ref/i32) -> ()\n    {use}"));

    // SPEC 4.3.1, 10.5.1 ¶2, 14.9.2 step 2 (PLAN G858's call form, G2551): at a slot, a literal beside reference parts makes their meet the
    // read Type they reach, as `let a = [n, 1]` is `Array<i32>`: `consume([n, 1])` binds `T = i32`, in a literal and in a selection, and
    // the expected `Option<ref/i32>` then does not fit, nor does another argument's `ref/i32`; beside `consume(value: Array<ref{origin
    // a}/i32>)` the call is ambiguous at 10.4 step 1, as G858's row states. A slot the candidate fixes, by an explicit Type argument or the
    // receiver's, keeps its Type and each element is fitted to it (10.8, 10.5.1 ¶2).
    [Theory]
    [InlineData("let r: Option<i32> = f([n, 1], 0)", "clean")]
    [InlineData("let r: Option<i32> = f(if c => [n] else => [1], 0)", "clean")]
    [InlineData("let r: Option<i32> = b(if c => n else => 1, 0)", "clean")]
    [InlineData("let r: Option<ref/i32> = b(if c => n else => 1, 0)", "1*NoApplicableOverload_Kd")]
    [InlineData("let r = cc([n, 1])", "1*AmbiguousBinding_Kd")]
    [InlineData("let r = hh([n, 1], n)", "1*NoApplicableOverload_Kd")]
    [InlineData("let r = f<ref/i32>([n, 1], 0)", "clean")]
    [InlineData("let r: Option<ref/i32> = f<ref/i32>([n, 1], 0)", "clean")]
    [InlineData("let r = hh<ref/i32>([n, 1], n)", "clean")]
    [InlineData("let r = Bx<ref/i32>.init().put([n, 1])", "clean")]
    public void ALiteralBesideReferencesMeetsThemAtTheirReadType(string use, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(Structures + "func b<T>(value: T, code: i32) -> Option<T> => $abort(\"no value\")\nfunc cc<T>(value: Array<T>) -> i32 => 0\nfunc cc(value: Array<ref{origin a}/i32>) -> i32 => 1\n" +
            "func hh<T>(value: Array<T>, other: T) -> () => ()\nstruct Bx<E>\n    public init() => ()\n    public func put(self, values: Array<E>) -> () => ()\n" +
            $"func k(c: bool, n: ref/i32) -> ()\n    {use}"));

    // SPEC 7.4.4, 10.5.4 (DECISIONS BU-2; PLAN G541): the sources of one selection are one argument, whichever candidate states the
    // Callable Constraint that gives them S, so the Constraint in one of them is no additional source.
    [Theory]
    [InlineData("    F is Callable<(i32) -> i32>\n", "")]
    [InlineData("", "    F is Callable<(i32) -> i32>\n")]
    public void ASelectionOfWaitingCallablesKeepsTheResultPath(string left, string right)
        => Assert.Equal("clean", DiagnosticCorpus.RecordProfile($"func f<F>(value: F, code: i32) -> Option<F>\n{left}    return $abort(\"no\")\nfunc f<F>(value: F, name: string) -> Option<F>\n{right}    return $abort(\"no\")\n" +
            "func k(c: bool) -> ()\n    let r: Option<(i32) -> i32> = f(if c => func [] (v: i32) -> i32 => v else => func [] (v: i32) -> i32 => v, 0)"));

    // SPEC 7.4.4, 10.8: the call signature of a selection's sources is evidence as a lone callable's is, so a Callable Constraint that
    // names T in one candidate only is an additional source for T.
    [Theory]
    [InlineData("g")]
    [InlineData("if c => g else => g")]
    [InlineData("if c => g else => func [] (v: i32) => ()")]
    public void ASelectionsCallSignatureIsEvidence(string action)
        => Assert.Equal("1*UnprovenAcquisitionCorrelation_Kd", DiagnosticCorpus.RecordProfile(Signatures + $"    return\nfunc g(v: i32) -> () => ()\n{Make}func k(c: bool) -> ()\n    h(make(), 0, {action})"));

    // SPEC 8.1.2, 10.8, 7.4.4: the expected result fills T through a pair layer of the results as its binder, fixed by another argument,
    // forms it, so it correlates T along one path through the layer, where no argument is evidence, and not along two: at `ref/i32` an
    // `s/T` that s forms as an owner Type gives T = ref/i32 and a returned T gives i32 (SPEC 10.2.2 item 2). Where s admits owner alone,
    // `s/T` is T (SPEC 13.5.5, 10.8; the owner's Q102), so the two results are one and correlate along one path.
    [Theory]
    [InlineData("clean", "s/T", "s/T", "    let r: i32 = g(x, ARG, 0)")]
    [InlineData("clean", "(s/T, i32)", "(s/T, i64)", "    let r: (i32, i32) = g(x, ARG, 0)")]
    [InlineData("clean", "Option<s/T>", "Option<s/T>", "    let r: Option<i32> = g(x, ARG, 0)")]
    [InlineData("clean", "s/Option<T>", "s/Option<T>", "    let r: Option<i32> = g(x, ARG, 0)")]
    [InlineData("clean", "s/T", "s/T", "    take(g(x, ARG, 0))")]
    [InlineData("1*UnprovenAcquisitionCorrelation_Kd", "(s/T, i32)", "(i32, s/T)", "    let r: (i32, i32) = g(x, ARG, 0)")]
    [InlineData("clean", "(s/T, i32)", "(i32, s/T)", "    let r: (i32, i32) = g(x, 42, 0)")]
    [InlineData("1*UnprovenAcquisitionCorrelation_Kd", "s/T", "T", "    let r: ref/i32 = g(x, ARG, 0)", "s is owner or ref")]
    [InlineData("1*UnprovenAcquisitionCorrelation_Kd", "T", "s/T", "    let r: ref/i32 = g(x, ARG, 0)", "s is owner or ref")]
    [InlineData("clean", "s/T", "T", "    let r: ref/i32 = g(x, ARG, 0)")]
    [InlineData("clean", "T", "s/T", "    let r: ref/i32 = g(x, 42, 0)")]
    [InlineData("clean", "T", "T", "    let r: ref/i32 = g(x, ARG, 0)")]
    public void AnExpectedResultCorrelatesThroughAPairLayerAsItFills(string records, string left, string right, string use, string clause = "s is owner")
    {
        var group = $"func g<s/Q, T>(m: s/Q, value: T, code: i32) -> {left}\n    {clause}\n    return $abort(\"no\")\nfunc g<s/Q, T>(m: s/Q, value: T, name: string) -> {right}\n    {clause}\n    return $abort(\"no\")\n";
        foreach (var argument in new[] { "fail()", "make()" })
        {
            Assert.Equal(records, DiagnosticCorpus.RecordProfile(group + Make + "func fail() -> Never => $abort(\"never\")\nfunc take(v: i32) -> () => ()\nfunc k(x: i32) -> ()\n" + use.Replace("ARG", argument, StringComparison.Ordinal)));
        }
    }

    // SPEC 8.1.2, 10.5.1, 10.8 (PLAN G2353): a nested call waits for its position where only the expected result can fix the pair binder
    // its results' layer is formed under, as it does where the results hold T plainly.
    [Theory]
    [InlineData("let r: (i32, i64) = g(make(), 0)")]
    [InlineData("take(g(make(), 0))")]
    public void ANestedCallWaitsForThePairBinderItsResultFixes(string use)
        => Assert.Equal("clean", DiagnosticCorpus.RecordProfile("func g<s/Q, T>(value: T, code: i32) -> (s/Q, s/T)\n    s is owner\n    return $abort(\"no\")\nfunc g<s/Q, T>(value: T, name: string) -> (s/Q, s/T)\n    s is owner\n    return $abort(\"no\")\n" +
            Make + "func take(v: (i32, i64)) -> () => ()\nfunc k() -> ()\n    " + use));

    // SPEC 10.8.1, 7.4.4 (step 2's "same construction-target slot"): the expected Type of a construction is evidence at its owner Type's
    // slots, along the same path in every constructor, where no argument is; whatever refuses a constructor then is its own record.
    [Theory]
    [InlineData("clean", "    let r: Item<i32> = Item.init(make(), 0)")]
    [InlineData("clean", "    let r: Item<Option<i32>> = Item.init(.None, 0)")]
    [InlineData("clean", "    take(Item.init(make(), 0))")]
    [InlineData("clean", "    let r: ref/Item<i32> = Item.init(make(), 0)")]
    [InlineData("clean", "    let r: (Item<i32>, i32) = (Item.init(make(), 0), x)")]
    [InlineData("1*NoApplicableOverload_Kd", "    let r: Item<i32> = Item.init(make())")]
    [InlineData("1*UnprovenAcquisitionCorrelation_Kd", "    let r = Item.init(make(), 0)")]
    public void AConstructionsExpectedTypeIsEvidenceAtItsOwnerType(string code, string use)
        => Assert.Equal(code, DiagnosticCorpus.RecordProfile(Items + Make + "func take(v: Item<i32>) -> () => ()\nfunc k(x: i32) -> ()\n" + use));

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
    [InlineData(HangChoice + "    let r: ((i32, i32), i32) = f((undefinedName, 1), .None, 0)")]
    public void AFailedPartHidesNoIndependentFailure(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(["UnprovenAcquisitionCorrelation_Kd", "UnresolvedBinding_Kd"], TestDiagnostics.Of(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
    }

    // SPEC 10.2.2 item 2, 10.8.1, 12.3.1 (PLAN G924, K's revision; F's rulings 68 and 74), 7.4.4: at an expected `ref/U` a returned value
    // that is no borrow value is matched against U, in the fill and in the call contract alike, so the `ref/` changes no verdict: along
    // one path of the results it correlates T, and along two it is an additional source beside the Literal, as at a plain U, which fails for an
    // argument that hangs on the slot (DECISIONS Q155).
    [Theory]
    [InlineData("clean", "func f<T>(value: T, code: i32) -> Option<T> => .None\nfunc f<T>(value: T, name: string) -> Option<T> => .None\n", "Option<i32>", "make()")]
    [InlineData("clean", "func f<T>(value: T, code: i32) -> Option<T> => .None\nfunc f<T>(value: T, name: string) -> Option<T> => .None\n", "Option<i32>", "42")]
    [InlineData("1*UnprovenAcquisitionCorrelation_Kd", Hang, "(i32, i32)", "42, .None")]
    public void AnExpectedReferenceFillsAReturnedValueAtItsReferent(string code, string group, string type, string argument)
    {
        Assert.Equal(code, DiagnosticCorpus.RecordProfile(group + Make + Body + $"    let r: {type} = f({argument}, 0)"));
        Assert.Equal(code, DiagnosticCorpus.RecordProfile(group + Make + Body + $"    let r: ref/{type} = f({argument}, 0)"));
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

    // SPEC 7.4.4 (DECISIONS Q155): one common source that fixes the slot's Type is enough, whatever else a candidate has for the slot; a
    // literal that the slot takes whole fixes none, so beside a source that is not common an argument that both candidates take and that is
    // itself no common source fails. (form, program, records); the verdict comes from SPEC.
    [Theory]
    // A source that fixes T, or s, in both, a literal with a Type of its own among them: what the second has more agrees, or refuses it.
    [InlineData("typed-v", Note + Main + "    let a = note(n, last, 1)\n", "")]
    [InlineData("typed-read-i", Note + Main + "    let a = note(n, last, \"x\")\n", "NoApplicableOverload_Kd: let a = note(n, last, \"x\")")]
    [InlineData("text-v", Note + Main + "    let a = note(\"a\", last, \"b\")\n", "")]
    [InlineData("witness-v", Witness + Main + "    let a = Item.init(k, Tag<ref/i32>.init(), \"a\")\n", "")]
    [InlineData("witness-i", Witness + Main + "    let a = Item.init(k, Tag<ref/i32>.init(), 0)\n", "NoApplicableOverload_Kd: let a = Item.init(k, Tag<ref/i32>.init(), 0)")]
    [InlineData("selection-v", Note + Main + "    let a = note(if c => n else => n, last, n)\n", "")]
    [InlineData("holder-v", Holder + Main + "    let jobs = [five]\n    let a = runOr(jobs, k, true)\n", "")]
    [InlineData("holder-i", Holder + Main + "    let jobs = [five]\n    let a = runOr(jobs, \"x\", true)\n", "NoApplicableOverload_Kd: let a = runOr(jobs, \"x\", true)")]
    [InlineData("rule-v", Holder + Main + "    let a = obeys(Job.init(bigAt), k, 2)\n", "")]
    [InlineData("signature-v", Task + Main + "    let a = task(five, last, 7)\n", "")]

    // A literal fixes nothing: enough where no argument of both candidates hangs on the slot, whatever the names of the parameters.
    [InlineData("literal-v", Largest + Main + "    let a = largest(3, 7, 5)\n", "")]
    [InlineData("literal-i", Note + Main + "    let a = note(1, last, n)\n", "UnprovenAcquisitionCorrelation_Kd: let a = note(1, last, n)")]
    [InlineData("crossed-v", Clamp + Main + "    let a = clamp(200, 0, 100)\n", "")]
    [InlineData("crossed-i", Clamp + Main + "    let a = clamp(200, 0, \"x\")\n", "NoApplicableOverload_Kd: let a = clamp(200, 0, \"x\")")]
    [InlineData("selection-i", Note + Main + "    let a = note(if c => 1 else => 2, last, n)\n", "UnprovenAcquisitionCorrelation_Kd: let a = note(if c => 1 else => 2, last, n)")]

    // A literal that the slot takes whole, a part that waits in it: the literals of all arguments form its Type (4.3.1).
    [InlineData("whole-v", Take + Main + "    let a = take([n, same(1)], k)\n", "")]
    [InlineData("whole-i", Take + Main + "    let a = take([n, same(1)], k, [1])\n", "UnprovenAcquisitionCorrelation_Kd: let a = take([n, same(1)], k, [1])")]

    // A signature whose result is Never gives the slot nothing (10.8), at F, written in a header and at a common Function Type.
    [InlineData("never-i", Task + Main + "    let a = task(stop, last, n)\n", "UnprovenAcquisitionCorrelation_Kd: let a = task(stop, last, n)")]
    [InlineData("never-late-i", OrElse + Main + "    let a = orElse(larger(3, 7), c, stop)\n", "UnprovenAcquisitionCorrelation_Kd: let a = orElse(larger(3, 7), c, stop)")]
    [InlineData("never-late-v", OrElse + Main + "    let a: i32 = orElse(larger(3, 7), c, stop)\n", "")]
    [InlineData("never-header-i", Task + Main + "    let a = task(func () -> Never => $abort(\"stop\"), last, n)\n", "UnprovenAcquisitionCorrelation_Kd: let a = task(func () -> Never => $abort(\"stop\"), last, n)")]
    [InlineData("never-erased-i", Task + Main + "    let a = erased(stop, last, n)\n", "UnprovenAcquisitionCorrelation_Kd: let a = erased(stop, last, n)")]
    [InlineData("erased-v", Task + Main + "    let a = erased(five, last, 7)\n", "")]

    // A listener kept under its Type is matched by structure: T is ref/i32 in both, a read Type or none (PLAN G4156).
    [InlineData("listener-v", Listener + Main + "    let act: (ref/i32) -> () = show\n    let a = each(5, act@move, \"a\")\n", "")]
    [InlineData("listener-lent-v", Listener + Main + "    let act: (ref/i32) -> () = show\n    let a = each(n, act@move, \"a\")\n", "")]
    [InlineData("listener-i", Listener + Main + "    let act: (ref/string) -> () = tell\n    let a = each(n, act@move, \"a\")\n", "NoApplicableOverload_Kd: let a = each(n, act@move, \"a\")")]

    // The expected result is a source where it fills the slot (10.1 step 4): one that fills it in both fixes it.
    [InlineData("expected-v", Pick + Main + "    let a: i32 = pick(last, 1, 2)\n", "")]
    [InlineData("expected-none-i", Pick + Main + "    let a = pick(last, 1, 2)\n", "UnprovenAcquisitionCorrelation_Kd: let a = pick(last, 1, 2)")]
    [InlineData("expected-one-i", Pick + Main + "    let a: i32 = pick(last, 1, n)\n", "UnprovenAcquisitionCorrelation_Kd: let a: i32 = pick(last, 1, n)")]
    [InlineData("expected-crossed-v", Clamp + Main + "    let a: i64 = clamp(200, 0, 100)\n", "")]
    public void OneCommonSourceThatFixesTheSlotIsEnough(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 7.4.4, 10.4: the overload that the counts and the Types choose runs, each argument as its parameter takes it.
    [Fact]
    public void ACallOfOneCommonSourceRunsTheOverloadThatFits()
        => ScalarEmissionTest.EmitFixture("AcquisitionCorrelationOneSource", Largest + Clamp + Note + Pick + Witness + Holder + Main + "    let jobs = [five]\n    let made = Item.init(k, Tag<ref/i32>.init(), \"a\")\n    let r: i64 = clamp(200, 0, 100)\n    let s: i32 = pick(last, 1, 2)\n    Console.writeLine(\"\\(largest(3, 7, 5)) \\(note(n, last, 1)) \\(note(1, last)) \\(made.value) \\(r) \\(clamp(3, k, 100)) \\(s)\")\n    Console.writeLine(\"\\(runOr(jobs, 0, true)) \\(runOr(Job.init(five), 0, false)) \\(obeys(Job.init(bigAt), k, 2))\")\n", "7 2 1 5 100 5 2\n5 0 true\n");

    // A rejected correlation, and a whole that is such (SPEC 7.4.4's example), re-bind with no allocation.
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData(Crossed + "let c = C.init(x, 0)", false)]
    [InlineData(Record + "let entry = record([1, 2], 0)", true)]
    [InlineData(Choice + "    let r: (Array<i32>, i32) = record([x], 0)", true)]
    public void RejectedCorrelationReusesContractsAndFacts(string source, bool complete)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var same = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => same &= c.Bind().IsComplete == complete));
        Assert.True(same);
        Assert.Equal(!complete, c.Binding.Issues.Any(x => x.Failure == BindingRequirement.UnprovenAcquisitionCorrelation));
    }

    // A whole at a bare slot over one path of the results, a construction's owner Type, two paths, and without an expected result.
    private static void CorrelatesABareSlot(string argument, string type, string otherwise)
    {
        const string End = " => $abort(\"no value\")\n";
        const string Same = "func f<T>(value: T, code: i32) -> Option<T>" + End + "func f<T>(value: T, name: string) -> Option<T>" + End;
        const string Crossing = "func f<T>(value: T, code: i32) -> (T, i32)" + End + "func f<T>(value: T, name: string) -> (i32, T)" + End;
        const string K = Never + Make + "func k(c: bool, x: i32, o: Option<i32>, q: (i32) -> i32) -> ()\n";
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(Same + K + $"    let r: Option<{type}> = f({argument}, 0)"));
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(Items + K + $"    let r: Item<{type}> = Item.init({argument}, 0)"));
        Assert.Equal(otherwise, DiagnosticCorpus.RecordProfile(Crossing + K + $"    let r: ({type}, i32) = f({argument}, 0)"));
        Assert.Equal(otherwise, DiagnosticCorpus.RecordProfile(Same + K + $"    let r = f({argument}, 0)"));
        Assert.Equal(otherwise, DiagnosticCorpus.RecordProfile(Record + K + $"    let e = record({argument}, 0)"));
    }
}
