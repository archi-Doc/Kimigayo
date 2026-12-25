// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Verification;
using Xunit;

namespace XunitTest;

public class FunctionReferenceRankingTest(ITestOutputHelper output)
{
    private const string Types = "func fail(value: i32) -> Never => $abort(\"not called\")\n";

    // SPEC 10.4 step 3: a generic reference that every signature fits beside one with no generic parameters of its own. SPEC 3.8 makes
    // `(i32) -> Never` no subtype of `(i32) -> i32`, so a reference parameter of the latter Type fits no `(i32) -> Never` input.
    private const string Broad = "func choose<F>(value: F) -> i32 => 0\n";
    private const string Narrow = "func choose(value: (i32) -> Never) -> i32 => 42\n";

    // Generic functions whose slot a signature meets at one place, or at two.
    private const string OneSlot = "func f<U>(a: U) -> U => a@move\n";
    private const string TwoOfOneSlot = "func f<U>(a: U, b: U) -> () => ()\n";
    private const string Container = "struct Holder<V>\n    public let v: V\n    public init(v: V) => self.v = v@move\n    public func conv<W>(a: V, b: W) -> () => ()\n";
    // Two generic functions of which neither is better at an input `(i32, i32)`; at `(i64, i32)` the first alone fits, at `string` none.
    private const string Tie = "func choose<T>(value: (T, i32)) -> () => ()\nfunc choose<T>(value: (i32, T)) -> () => ()\n";
    // The same tie at an input `(ref/i32, i32)` whose Origin is `use`'s, which `apply`'s S takes from `h`'s own input.
    private const string TieOfAnOrigin = "func g<T>(a: (T, i32)) -> () => ()\nfunc g<T>(a: (ref/i32 during o, T)) -> () => ()\nfunc h(a: ref/i32) -> () => ()\nlet z = 1\nfunc use(r: ref/i32) -> () => apply(g, h)\n";
    private const string TieOfResults = "func pick<T>(value: (T, i32)) -> i32 => 0\nfunc pick<T>(value: (i32, T)) -> i64 => 1\n";

    private const string TwoRuns = "func run<T>(p: {0}, x: T) -> () => ()\nfunc run(p: {1}, x: i32) -> () => ()\n";
    private const string Pick = "func f(a: i32) -> () => ()\nfunc f(a: i64) -> () => ()\n";
    private const string Closed = "func f(a: i32, b: i32) -> () => ()\nfunc f(a: bool) -> () => ()\n";
    private const string Empty = "func empty<U>() -> Option<U> => .None\nfunc wrap<V>(v: V) -> Option<V> => .Some(v@move)\n";
    private const string ItemOfSource = "contract HasItem\n    associate Item\nstruct Source\n    Self is HasItem\n    associate HasItem.Item is i32\n    public init() => ()\n";
    private const string LayerBesideItem = ItemOfSource + "func f<s/W, V>(a: s/W, b: s/Option<i32> during static, c: V, d: V.Item) -> ()\n    V is HasItem\n    return ()\n";
    private const string Items = ItemOfSource +
        "func f<U, V>(a: V, b: V.Item) -> Option<U>\n    V is HasItem\n    return .None\n";

    private const string SplitLayer = "func f<s/W>(m: s/W, n: s/i32) -> i32 => 0\n";
    private const string SplitOwner = "func f<W>(m: W, n: string) -> i32 => 1\n";
    // A generic `f` whose Constraint is Unknown where S's first input holds `p`, and where the group is referenced.
    private const string Unknown = "func f<T>(a: T, b: i32) -> i32\n    T is Owned\n    return 0\n";
    private const string UnknownWide = "func f<T>(a: T, b: i32) -> i64\n    T is Owned\n    return 0\n";
    private const string OfOption = "func f<T, U>(a: Option<ref/T during x>, b: U) -> ";
    private const string AtOption = "let z = 1\nfunc host(p: ref/i32) -> i32\n    let g: (Option<ref/i32 during p>, i32) -> i32 = f\n    return 0\n";
    private const string AtRuns = "let z = 1\nfunc run(g: (Option<ref/i32 during k>, i32) -> i32, n: i32, w: ref/i32 during k) -> i32 => 0\nfunc run(g: (i32, i32) -> i32, n: i64, w: ref/i32) -> i32 => 1\nfunc host(p: ref/i32) -> i32\n    return run(f, 1, p)\n";
    private const string UnknownLength = "func f<length N, T>(a: [(N * 2) of T], b: [N of i32]) -> i32\n    T is Owned\n    return 0\n";
    private const string AtLength = "let z = 1\nfunc host(p: ref/i32) -> i32\n    let g: ([5 of Option<ref/i32 during p>], [2 of i32]) -> i32 = f\n    return 0\n";
    private const string Inv = "let z = 1\nstruct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\n";
    private const string UnknownTwice = Inv + "func f<T>(a: T, b: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: Inv<ref/i32 during x>, b: Inv<ref/i32 during y>) -> i32 => 1\n";
    private const string View = "let z = 1\nstruct View {a}\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\nfunc keep<T>(value: T) -> i32\n    T is Owned\n    return 0\n";
    private const string AtView = "func outer(x: ref/i32) -> i32\n    let h: (View during x) -> i32 = keep\n    return 0\n";
    private const string Box = "let z = 1\nstruct Box<T>\n    public init() => ()\n    public func g(a: i32) -> i32\n        T is Owned\n        return a\nfunc apply<F>(f: F) -> i32\n    F is Callable<(i32) -> i32>\n    return 0\nfunc host(p: ref/i32) -> i32\n    ";

    private const string Take = "let z = 1\nfunc take<Z, T>(z: Z, t: T, p: {0}) -> i32 => 0\nfunc call<t/U>(m: t/U, u: U) -> i32\n    t is owner or ref\n    U is Owned\n    return ";
    private const string Layer = Lend + "func f<s/W, U>(m: s/W, n: s/Option<U> during static) -> () => ()\n";
    private const string Lend = "func lend<V>(v: V) -> ref/V during static => $abort(\"unused\")\n";
    private const string OwnerLayer = "func f<s/W>(m: s/W, n: s/Option<i32> during static) -> ()\n    s is owner\n    return ()\n";
    private const string Pair = Lend + "func f<s/W>(m: s/W) -> s/W => m@move\n";
    private const string PairLayer = Lend + "func f<s/W>(m: s/W, n: s/i32 during static) -> s/i32 during static\n    s is owner or ref\n    return n@move\n";
    private const string LengthResult = "func f<length N>(a: ref/[N of i32]) -> [N of i32] => $abort(\"unused\")\n";
    private const string TwoResults = "func f<U>(a: U) -> (U, U) => $abort(\"unused\")\n";
    private const string Same = "func same<length K, E>(a: [K of E]) -> [K of E] => a@move\n";
    private const string Lengths = "func f<length N>(a: ref/[N of i32], b: ref/[N of i32]) -> () => ()\n" + Same;
    private const string TwiceLast = Same + "func f<length N>(a: [N of i32], b: [(N * 2) of i32]) -> () => ()\n";
    private const string TwiceFirst = Same + "func f<length N>(a: [(N * 2) of i32], b: [N of i32]) -> () => ()\n";
    private const string OneMore = Same + "func f<length N>(a: [N of i32], b: [(N + 1) of i32]) -> () => ()\n";
    private const string RunsOfLength = "func run<length M>(p: {0}, x: [M of i32]) -> () => ()\nfunc run(p: {1}, x: [2 of i32]) -> () => ()\n";

    // SPEC 10.4 step 3: of two fitting references, the one with no generic parameters of its own is selected, in either declaration order,
    // at an erasure and for a Callable bound, by value and borrowed.
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void ANonGenericReferenceRanksAboveAGenericOne(bool reverse, bool erased, bool borrowed)
    {
        var use = erased ? "let action: ((i32) -> Never) -> i32 = choose\nlet value: (i32) -> Never = fail\nrequire action(value@move) == 42 else => $abort(\"reference\")" :
            "func apply<F>(action: ref/F) -> i32\n    F is Callable<((i32) -> Never) -> i32>\n    let value: (i32) -> Never = fail\n    return action(value@move)\nrequire apply(choose) == 42 else => $abort(\"reference\")";
        var source = Types + (reverse ? Narrow + Broad : Broad + Narrow) + use;
        if (borrowed)
        {
            source = VerificationWorkloads.BorrowFunctionReferenceInputs(source);
        }

        ScalarEmissionTest.EmitFixture("FunctionReferenceRanking" + reverse + erased + borrowed, source, string.Empty);
    }

    [Fact]
    public void UnsafeBestReferenceDoesNotFallBack()
    {
        var c = MinimalEmissionTest.Analyze(Types + Broad + "unsafe " + Narrow + "let action: ((i32) -> Never) -> i32 = choose");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(DiagnosticCode.DirectCallFunctionValue_Kd, Assert.Single(c.Binding.Issues).Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAmbiguousReferenceReportsOnlyTheFittingCandidates(bool independent)
    {
        // SPEC 10.4: both generic candidates fit with identical parameter Types (steps 2 and 3 tie); the bool one does not fit.
        const string Declarations = "func choose<T>(a: T, b: T) -> i32 => 1\nfunc choose<T, U>(a: T, b: U) -> i32 => 2\nfunc choose(a: bool) -> i32 => 3\n";
        var source = Declarations + "let action: ((i32) -> i32, (i32) -> i32) -> i32 = choose" + (independent ? "\nlet bad: i32 = false" : string.Empty);
        var path = Path.GetFullPath("reference-ranking.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(independent ? 2 : 1, result.Diagnostics.Length);
        var error = Assert.Single(result.Diagnostics, x => x.Code == "AmbiguousBinding_Kd");
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal("choose", source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal("no unique best candidate among 2 candidates", error.Label);
        Assert.Equal("2", Assert.Single(error.Reason!).Value);
        Assert.Equal([0, 1], error.Related!.Select(x => x.Range!.Value.Start.Line));
        Assert.All(error.Related!, x => Assert.Contains("callable signature", x.Label, StringComparison.Ordinal));
        Assert.All(error.Related!, x => Assert.DoesNotContain("…", x.Label, StringComparison.Ordinal));
        Assert.Contains("Results do not rank candidates", error.Note, StringComparison.Ordinal);
        Assert.Null(error.Repairs);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(result.Diagnostics.Length, sent.Length);
            Assert.Contains(sent, x => x.Message.Contains("Results do not rank candidates", StringComparison.Ordinal));
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    // SPEC 10.5.3 ("against the closed parts"), 10.8 (Unbound slots), Binding.OpenSlots (PLAN G1747): while candidates are compared, a slot of
    // S that the outer candidate leaves unbound holds against any part of a referenced function, whatever else binds that function's slot: a
    // second parameter or the result (same-*, result-*), a written argument (expl-*), the container's (container), another unbound slot
    // (atoms-*, result-two), a length (length-*), alone or in a compound one that the function writes before it or after it (length-twice*,
    // length-more; SPEC 4.4.2), and it is no evidence for a pair binder (result-pair, result-layer). The reference is
    // matched again once S is closed, so slots bound to different Types, lengths or Semantics fail there (*-i; apart-i has two unbound
    // slots at one place, `i32` and `f64` by their defaults). Each program passes the reference directly and as a Tuple literal's part;
    // before, the Tuple form of every valid row but result-length had no applicable candidate.
    [Theory]
    [InlineData("same-res", OneSlot, "T", "(i32) -> T", "x: T", "f", "1", true)]
    [InlineData("same-ti", TwoOfOneSlot, "T", "(T, i32) -> ()", "x: T", "f", "1", true)]
    [InlineData("same-it", TwoOfOneSlot, "T", "(i32, T) -> ()", "x: T", "f", "1", true)]
    [InlineData("same-late-i", TwoOfOneSlot, "T", "(T, i64) -> ()", "x: T", "f", "1", false)]
    [InlineData("expl", TwoOfOneSlot + "func f<U>(a: U) -> () => ()\n", "T", "(T) -> ()", "x: T", "f<i32>", "1", true)]
    [InlineData("expl-i", TwoOfOneSlot + "func f<U>(a: U) -> () => ()\n", "T", "(T) -> ()", "x: T", "f<i64>", "1", false)]
    [InlineData("expl-opt", "func f<U>(a: Option<U>) -> () => ()\nfunc f<U>(a: string, b: U) -> () => ()\n", "T", "(Option<T>) -> ()", "x: T", "f<i32>", "1", true)]
    [InlineData("container", Container, "T", "(T, T) -> ()", "x: T", "Holder<i32>.conv", "1", true)]
    [InlineData("container-i", Container, "T", "(T, T) -> ()", "x: T", "Holder<bool>.conv", "1", false)]
    [InlineData("atoms-2", TwoOfOneSlot, "T, R", "(T, R) -> ()", "x: T, y: R", "f", "1, 2", true)]
    [InlineData("atoms-in", TwoOfOneSlot, "T, R", "((T, i32), (i32, R)) -> ()", "x: T, y: R", "f", "1, 2", true)]
    [InlineData("apart-i", TwoOfOneSlot, "T, R", "(T, R) -> ()", "x: T, y: R", "f", "1, 2.0", false)]
    [InlineData("apart-res-i", OneSlot, "T, R", "(T) -> R", "x: T, y: R", "f", "1, 2.0", false)]
    [InlineData("length", Lengths, "length M, E", "(ref/[M of E], ref/[2 of i32]) -> ()", "x: [M of E]", "f", "same([1, 2])", true)]
    [InlineData("length-i", Lengths, "length M, E", "(ref/[M of E], ref/[2 of i32]) -> ()", "x: [M of E]", "f", "same([1, 2, 3])", false)]
    [InlineData("length-2", Lengths, "length M, length K, E", "(ref/[M of E], ref/[K of E]) -> ()", "x: [M of E], y: [K of E]", "f", "same([1, 2]), same([3, 4])", true)]
    [InlineData("length-2-i", Lengths, "length M, length K, E", "(ref/[M of E], ref/[K of E]) -> ()", "x: [M of E], y: [K of E]", "f", "same([1, 2]), same([3])", false)]
    [InlineData("length-twice", TwiceLast, "length M", "([M of i32], [4 of i32]) -> ()", "x: [M of i32]", "f", "same([1, 2])", true)]
    [InlineData("length-twice-first", TwiceFirst, "length M", "([4 of i32], [M of i32]) -> ()", "x: [M of i32]", "f", "same([1, 2])", true)]
    [InlineData("length-more", OneMore, "length M", "([M of i32], [3 of i32]) -> ()", "x: [M of i32]", "f", "same([1, 2])", true)]
    [InlineData("length-twice-i", TwiceLast, "length M", "([M of i32], [6 of i32]) -> ()", "x: [M of i32]", "f", "same([1, 2])", false)]
    [InlineData("result-two", TwoResults, "T, R", "(i32) -> (T, R)", "x: T, y: R", "f", "1, 2", true)]
    [InlineData("result-two-i", TwoResults, "T, R", "(i32) -> (T, R)", "x: T, y: R", "f", "1, 2.0", false)]
    [InlineData("result-part", OneSlot, "T", "(Option<i32>) -> Option<T>", "x: T", "f", "1", true)]
    [InlineData("result-part-i", OneSlot, "T", "(Option<i32>) -> Option<T>", "x: T", "f", "true", false)]
    [InlineData("result-length", LengthResult, "length M", "(ref/[2 of i32]) -> [M of i32]", "x: [M of i32]", "f", "[1, 2]", true)]
    [InlineData("result-length-i", LengthResult, "length M", "(ref/[2 of i32]) -> [M of i32]", "x: [M of i32]", "f", "[1, 2, 3]", false)]
    [InlineData("result-pair", Pair, "T", "(ref/i32 during static) -> T", "x: T", "f", "lend(1)", true)]
    [InlineData("result-pair-owner", Pair, "T", "(i32) -> T", "x: T", "f", "1", true)]
    [InlineData("result-pair-i", Pair, "T", "(i32) -> T", "x: T", "f", "lend(1)", false)]
    [InlineData("result-pair-owner-i", Pair, "T", "(ref/i32 during static) -> T", "x: T", "f", "1", false)]
    [InlineData("result-layer", PairLayer, "T", "(ref/i32 during static, ref/i32 during static) -> T", "x: T", "f", "lend(1)", true)]
    [InlineData("result-layer-i", PairLayer, "T", "(ref/i32 during static, ref/i32 during static) -> T", "x: T", "f", "1", false)]
    public void AnUnboundSlotOfTheExpectedSignatureHoldsAgainstAnyPart(string form, string functions, string slots, string signature, string parameters, string reference, string arguments, bool valid)
    {
        foreach (var (type, argument) in new[] { (signature, reference), ($"({signature}, i32)", $"({reference}, 1)") })
        {
            var use = $"run({argument}, {arguments})";
            CompilationTestHelper.AssertRecordsAtLines(form, $"{functions}func run<{slots}>(p: {type}, {parameters}) -> () => ()\n{use}\n", valid ? string.Empty : "NoApplicableOverload_Kd: " + use);
        }
    }

    // SPEC 10.5.1 ("ambiguous at that expected Type does not check there"), 10.5.3 (PLAN G1747): at a closed S the reference is selected under
    // each outer candidate, and one where no function fits or none is best drops the outer candidate, wherever the reference stands (an
    // argument, a literal's part, a join's arm, a Case's payload, an initializer's argument), and where S takes an Origin of the call
    // (origin-*). Where S is open, one that no function fits by the closed parts (open-nofit) or that is no Function Type (open-shape) drops
    // it too. A row's records are the ones after the outer selection; before, every row but the guards was AmbiguousBinding_Kd
    // (open-one-nofit-i UnboundTypeArgument_Kd, result-closed-by-context NoApplicableOverload_Kd). Guards: selects, selects-reverse,
    // open-one-shape-i, both-best-i, payload-let-i, payload-unset-i, late-join-i.
    [Theory]
    [InlineData("tie-one", Tie + "func apply(action: ((i32, i32)) -> ()) -> () => ()\nfunc apply(action: ((i64, i32)) -> ()) -> () => ()\napply(choose)\n", "")]
    [InlineData("tie-one-reverse", Tie + "func apply(action: ((i64, i32)) -> ()) -> () => ()\nfunc apply(action: ((i32, i32)) -> ()) -> () => ()\napply(choose)\n", "")]
    [InlineData("selects", Tie + "func apply(action: ((i32, i32)) -> ()) -> bool => true\nfunc apply(action: ((i64, i32)) -> ()) -> i32 => 0\nlet r: i32 = apply(choose)\n", "")]
    [InlineData("selects-reverse", Tie + "func apply(action: ((i64, i32)) -> ()) -> i32 => 0\nfunc apply(action: ((i32, i32)) -> ()) -> bool => true\nlet r: i32 = apply(choose)\n", "")]
    [InlineData("selects-i", Tie + "func apply(action: ((i32, i32)) -> ()) -> bool => true\nfunc apply(action: ((i64, i32)) -> ()) -> i32 => 0\nlet r = apply(choose)\nlet z: bool = r\n", "TypeMismatch_Kd: let z: bool = r")]
    [InlineData("tuple", Tie + "func apply(action: (((i32, i32)) -> (), i32)) -> () => ()\nfunc apply(action: (((i64, i32)) -> (), i32)) -> () => ()\napply((choose, 1))\n", "")]
    [InlineData("join", Tie + "func apply(action: ((i32, i32)) -> ()) -> () => ()\nfunc apply(action: ((i64, i32)) -> ()) -> () => ()\nfunc use(c: bool) -> () => apply(if c => choose else => choose)\nuse(true)\n", "")]
    [InlineData("payload", Tie + "func apply(action: Option<((i32, i32)) -> ()>) -> () => ()\nfunc apply(action: Option<((i64, i32)) -> ()>) -> () => ()\napply(.Some(choose))\n", "")]
    [InlineData("initializer", Tie + "struct Holder\n    public var tag: i32\n    public init(action: ((i32, i32)) -> ()) => self.tag = 1\n    public init(action: ((i64, i32)) -> ()) => self.tag = 2\nlet h = Holder.init(choose)\n", "")]
    [InlineData("result-closed-by-context", Tie + "func mk<T>(action: ((i32, i32)) -> T) -> T => $abort(\"unused\")\nfunc mk(action: ((i64, i32)) -> ()) -> () => ()\nfunc outer(v: ()) -> () => ()\nouter(mk(choose))\n", "")]
    [InlineData("origin", TieOfAnOrigin + "func apply<V>(p: ((V, i32)) -> (), q: (V) -> ()) -> () => ()\nfunc apply<V>(p: ((V, bool)) -> (), q: (V) -> ()) -> () => ()\n", "")]
    [InlineData("origin-i", TieOfAnOrigin + "func apply<V>(p: ((V, i32)) -> (), q: (V) -> ()) -> () => ()\n", "NoApplicableOverload_Kd: func use(r: ref/i32) -> () => apply(g, h)")]
    [InlineData("open-nofit", Tie + "func run<T>(action: (string) -> T) -> () => ()\nfunc run(action: ((i64, i32)) -> ()) -> () => ()\nrun(choose)\n", "")]
    [InlineData("open-shape", Tie + "func run<T>(p: Option<T>) -> () => ()\nfunc run(p: ((i64, i32)) -> ()) -> () => ()\nrun(choose)\n", "")]
    [InlineData("tie-single-i", Tie + "func apply(action: ((i32, i32)) -> ()) -> () => ()\napply(choose)\n", "NoApplicableOverload_Kd: apply(choose)")]
    [InlineData("tie-single-tuple-i", Tie + "func apply(a: (((i32, i32)) -> (), i32)) -> () => ()\napply((choose, 1))\n", "NoApplicableOverload_Kd: apply((choose, 1))")]
    [InlineData("tie-both-i", "func choose<T>(a: T, b: T) -> i32 => 0\nfunc choose<T, U>(a: T, b: U) -> i32 => 1\nfunc apply(action: (i32, i32) -> i32) -> () => ()\nfunc apply(action: (i64, i64) -> i32) -> () => ()\napply(choose)\n", "NoApplicableOverload_Kd: apply(choose)")]
    [InlineData("open-one-nofit-i", Tie + "func run<T>(action: (string) -> T) -> () => ()\nrun(choose)\n", "NoApplicableOverload_Kd: run(choose)")]
    [InlineData("open-one-shape-i", Tie + "func run<T>(p: Option<T>) -> () => ()\nrun(choose)\n", "AmbiguousBinding_Kd: run(choose)")]
    [InlineData("both-best-i", Tie + "func choose(value: (i32, i32)) -> () => ()\nfunc apply(action: ((i32, i32)) -> ()) -> () => ()\nfunc apply(action: ((i64, i32)) -> ()) -> () => ()\napply(choose)\n", "AmbiguousBinding_Kd: apply(choose)")]
    [InlineData("payload-let-i", Tie + "let a: Option<((i32, i32)) -> ()> = .Some(choose)\n", "AmbiguousBinding_Kd: let a: Option<((i32, i32)) -> ()> = .Some(choose)")]
    [InlineData("payload-unset-i", Tie + "enum Two<T>\n    One(((T, i32)) -> (), T)\nlet a = Two.One(choose, 1@i32)\n", "AmbiguousBinding_Kd: let a = Two.One(choose, 1@i32)")]
    [InlineData("late-join-i", Tie + "func use(c: bool, f: ((i32, i32)) -> ()) -> ()\n    let g = if c => f@move else => choose\n    g((1, 2))\nlet z = 1\n", "AmbiguousBinding_Kd: let g = if c => f@move else => choose")]
    public void AReferenceWithoutABestCandidateAtItsPositionDropsTheOuterCandidate(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 15.6.1, 10.4 (PLAN G379 (b), G1745): a function that an Origin alone parts from S ties with another one or is the better one
    // beside a third whose Constraint is Unknown, in either order, as a default and under each outer candidate; a function without slots of
    // its own is compared before its container's clause is proven, which is then its record beside its contract's (cont-org2-i; SPEC
    // 23.1.2). Before, cont-org2-i was accepted with the function that the Origin left, and mask-*-i named the Unknown Constraint of `g<U>`
    // alone (mask-out-i: ambiguous before too). Guard: mask-box-v.
    [Theory]
    [InlineData("mask-box-i", "struct Box<T>\n    public init() => ()\n    public func g(a: Option<T>) -> i32 => 0\n    public func g(a: Option<ref/i32 during x>) -> i32 => 1\n    public func g<U>(a: U) -> i32\n        U is Owned\n        return 2\nfunc host(p: ref/i32) -> i32\n    let f: (Option<ref/i32 during p>) -> i32 = Box<ref/i32 during static>.g\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:48")]
    [InlineData("mask-box-v", "struct Box<T>\n    public init() => ()\n    public func g(a: Option<T>) -> i32 => 0\n    public func g(a: Option<ref/i32 during x>) -> i32 => 1\n    public func g<U>(a: U) -> i32\n        U is Owned\n        return 2\nfunc host(p: ref/i32) -> i32\n    let f: (Option<ref/i32 during p>) -> i32 = Box<i64>.g\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mask-swap-i", "struct Box<T>\n    public init() => ()\n    public func g(a: Option<ref/i32 during x>) -> i32 => 1\n    public func g<U>(a: U) -> i32\n        U is Owned\n        return 2\n    public func g(a: Option<T>) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    let f: (Option<ref/i32 during p>) -> i32 = Box<ref/i32 during static>.g\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:48")]
    [InlineData("mask-def-i", "struct Box<T>\n    public init() => ()\n    public func g(a: Option<T>) -> i32 => 0\n    public func g(a: Option<ref/i32 during x>) -> i32 => 1\n    public func g<U>(a: U) -> i32\n        U is Owned\n        return 2\nfunc use(x: ref/i32, h: (Option<ref/i32 during x>) -> i32 = Box<ref/i32 during static>.g) -> i32 => 0\nfunc host(p: ref/i32) -> i32 => use(p)\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:61")]
    [InlineData("mask-out-i", "func f<length N, T>(a: [(N * 2) of T], b: [N of i32]) -> i32\n    T is Owned\n    return 0\nfunc f(a: [5 of Option<ref/i32 during static>], b: [2 of i32]) -> i32 => 1\nfunc f(a: [5 of Option<ref/i32 during x>], b: [3 of i32]) -> i32 => 2\nfunc run(g: ([5 of Option<ref/i32 during k>], [2 of i32]) -> i32, n: i32, w: ref/i32 during k) -> i32 => 0\nfunc run(g: ([5 of Option<ref/i32 during k>], [3 of i32]) -> i32, n: i64, w: ref/i32 during k) -> i32 => 1\nfunc host(p: ref/i32) -> i32\n    return run(f, 1, p)\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:12")]
    [InlineData("cont-org2-i", "struct Box<T>\n    public init() => ()\n    public func g(a: ref/i32 during static, n: i32) -> i32\n        T is Copy\n        return 0\n    public func g<U>(a: ref/U, n: i32) -> i32 => 1\nfunc host<X>(x: X) -> i32\n    X is Owned\n    let f: (ref/i32, i32) -> i32 = Box<X>.g\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 9:36 | UnprovenOriginContract_Kd 9:36")]
    [InlineData("org-ng2-v", "func f<T>(a: ref/i32 during static, b: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: ref/i32, b: Option<ref/i32 during x>) -> i32 => 1\nfunc host(q: ref/i32) -> i32\n    let g: (ref/i32, Option<ref/i32 during q>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    public void AnOriginDropsNoFunctionBesideAnUnknownConstraint(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 23.1.2 (PLAN G1745): a reference selected with an Unknown Constraint has that record and owes nothing after it: neither a
    // clause that the bounds of the body refute later, its own (later-two-i) or a dropped candidate's (sofar-two-i), nor its clause again at
    // the node within its parentheses (par-F-i). Before, the first two had an InternalInvariant_Kd beside the record, the third two records.
    [Theory]
    [InlineData("later-two-i", "func g<T, U>(t: T, u: U) -> i32\n    T is Owned\n    U is Copy\n    return 0\nfunc use<A, F, Y>(a: A, h: F, y: Y) -> i32\n    F is Callable<(A, Y) -> i32>\n    return 0\nfunc host<X>(x: X, s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    let r = use(v, g, x@move)\n    v = b\n    return r\npublic func main() => ()\n", "UnprovenConstraint_Kd 10:20")]
    [InlineData("sofar-two-i", "struct Bx<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\nstruct Cp<T>\n    Self is Copy when T is Copy\n    public let v: T\n    public init(v: T) => self.v = v@move\nfunc sel<T, U>(t: Bx<T>, u: Bx<Cp<U>>) -> i32\n    T is not Owned\n    return 1\nfunc sel<T, U>(t: Bx<ref/T during q>, u: Bx<U>) -> i32\n    U is Copy\n    return 2\nfunc use<A, F, Y>(a: A, h: F, y: Y) -> i32\n    F is Callable<(A, Y) -> i32>\n    return 0\nfunc host<X>(x: Bx<Cp<X>>, s: ref/i32 during static, b: ref/i32 during b1) -> i32\n    var v = s\n    let r = use(Bx.init(v), sel, x@move)\n    v = b\n    return r\npublic func main() => ()\n", "UnprovenConstraint_Kd 19:29")]
    [InlineData("par-F-i", "func use<A, F, Y>(a: A, h: F, y: Y) -> i32\n    F is Callable<(A, Y) -> i32>\n    return 0\nfunc g<T, U>(a: T, w: U) -> i32\n    U is Copy\n    return 0\nfunc host<X>(x: X, k: ref/i32 during p) -> i32\n    return use(k, (g), x@move)\npublic func main() => ()\n", "UnprovenConstraint_Kd 8:19")]
    public void AReferenceWithAnUnknownConstraintOwesNothing(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.5.3, 10.8 (Unbound slots; PLAN G1747): while S is open, in a parameter Type (parameter-*) or in its result (result-*), the
    // functions are matched against the closed parts of S. Where none can fit, by its arity, a parameter Type, its result, a projection of a
    // bound slot, a Constraint of one or the target of a layer whose binder waits (*-layer-*), the reference does not check and the outer
    // candidate drops out; a layer that waits leaves the other parts compared (parameter-layer-beside*). Any other reference waits, also where one function is best (result-best) or rests on a split (parameter-split),
    // and is judged at the closed S after selection. A slot that no closed part binds waits, also one that no S could bind (slot-unnamed).
    // The direct argument and a Tuple literal's part answer alike; before, in most rows they did not: the direct form of a valid row was
    // ambiguous, or the Tuple form of a waiting one was accepted or had no applicable candidate. Guards, which answered so before in both
    // forms: parameter-fits, parameter-layer-owner, parameter-split*, parameter-one*, parameter-late-i, parameter-layer-i, result-part-i,
    // result-best*, result-slot-named, result-slot-i, result-tie, result-tie-i, result-tie-two and slot-written.
    [Theory]
    [InlineData("parameter-type", Closed + TwoRuns, "(T, string) -> ()", "(i32, i32) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-fits", Closed + TwoRuns, "(T, i32) -> ()", "(i32, i32) -> ()", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("parameter-arity", Closed + TwoRuns, "(T, i32, i32) -> ()", "(i32, i32) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-arity-two", Pick + "func run<T>(p: {0}, x: T) -> () => ()\nfunc run<T>(p: {1}, x: T) -> () => ()\n", "(T, T) -> ()", "(T) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-shape", Pick + "func run<T>(p: {0}, x: T) -> () => ()\nfunc run<T>(p: {1}, x: T) -> () => ()\n", "((T, T)) -> ()", "(T) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-generic", "func f<U>(a: U, b: i32) -> () => ()\n" + TwoRuns, "(T, string) -> ()", "(i32, i32) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-result", "func f<U>(a: U, b: i32) -> () => ()\n" + TwoRuns, "(T, i32) -> string", "(i32, i32) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-generic-fits", "func f<U>(a: U, b: U) -> () => ()\n" + TwoRuns, "(T, i32) -> ()", "(i32, i32) -> ()", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("parameter-layer-owner", Layer + "func run<T>(p: {0}, x: T) -> () => ()\n", "(T, Option<i32>) -> ()", "", "f", "run({0}, 1)", "")]
    [InlineData("parameter-layer-target", "func f<s/W>(m: s/W, n: s/Option<i32> during static) -> () => ()\n" + TwoRuns, "(T, Array<i32>) -> ()", "(i32, Option<i32>) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-layer-target-i", "func f<s/W>(m: s/W, n: s/Option<i32> during static) -> () => ()\n" + TwoRuns, "(T, Option<i32>) -> ()", "(i32, Option<i32>) -> ()", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("parameter-layer-borrow", "func f<s/W>(m: s/W, n: s/Option<i32> during static) -> () => ()\n" + TwoRuns, "(T, ref/Array<i32> during static) -> ()", "(i32, Option<i32>) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-layer-borrow-i", "func f<s/W>(m: s/W, n: s/Option<i32> during static) -> () => ()\n" + TwoRuns, "(T, ref/Option<i32> during static) -> ()", "(i32, Option<i32>) -> ()", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("parameter-layer-two", "func f<s/W>(m: s/W, n: s/Option<i32> during static, k: s/Option<i32> during static) -> () => ()\n" + TwoRuns, "(T, ref/Option<i32> during static, Option<i32>) -> ()", "(i32, Option<i32>, Option<i32>) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-layer-two-i", "func f<s/W>(m: s/W, n: s/Option<i32> during static, k: s/Option<i32> during static) -> () => ()\n" + TwoRuns, "(T, Option<i32>, Option<i32>) -> ()", "(i32, Option<i32>, Option<i32>) -> ()", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("parameter-length", TwiceLast + RunsOfLength, "([M of i32], [4 of i32]) -> ()", "([2 of i32], [6 of i32]) -> ()", "f", "run({0}, same([1, 2]))", "")]
    [InlineData("parameter-length-i", TwiceLast + RunsOfLength, "([M of i32], [4 of i32]) -> ()", "([2 of i32], [4 of i32]) -> ()", "f", "run({0}, same([1, 2]))", "AmbiguousBinding_Kd")]
    [InlineData("parameter-length-first-i", TwiceFirst + RunsOfLength, "([4 of i32], [M of i32]) -> ()", "([4 of i32], [2 of i32]) -> ()", "f", "run({0}, same([1, 2]))", "AmbiguousBinding_Kd")]
    [InlineData("parameter-layer-beside", LayerBesideItem + TwoRuns, "(T, T, Source, string) -> ()", "(i32, Option<i32>, Source, i32) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-layer-beside-i", LayerBesideItem + TwoRuns, "(T, T, Source, i32) -> ()", "(i32, Option<i32>, Source, i32) -> ()", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("parameter-layer-constraint", OwnerLayer + TwoRuns, "(T, ref/Option<i32> during static) -> ()", "(i32, Option<i32>) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-layer-constraint-i", OwnerLayer + TwoRuns, "(T, Option<i32>) -> ()", "(i32, Option<i32>) -> ()", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("result-layer-slot", "func f<s/W>(a: i32, n: s/Option<i32>) -> Option<s/W> => .None\n" + TwoRuns, "(i32, Array<i32>) -> T", "(i32, Option<i32>) -> Option<i32>", "f", "run({0}, 1)", "")]
    [InlineData("result-layer-slot-i", "func f<s/W>(a: i32, n: s/Option<i32>) -> Option<s/W> => .None\n" + TwoRuns, "(i32, Option<i32>) -> T", "(i32, Option<i32>) -> Option<i32>", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("result-part-misfit", "func f<U>(a: i32) -> Array<U> => $abort(\"n\")\n" + TwoRuns, "(i32) -> Option<T>", "(i32) -> Array<i32>", "f", "run({0}, 1)", "")]
    [InlineData("result-constraint", "func f<U>(a: U) -> U\n    U is PrimitiveInteger\n    return a@move\n" + TwoRuns, "(string) -> T", "(i32) -> i32", "f", "run({0}, 1)", "")]
    [InlineData("result-constraint-waiting", "func f<U, V>(a: U) -> Option<V>\n    U is PrimitiveInteger\n    return .None\n" + TwoRuns, "(string) -> T", "(i32) -> Option<i32>", "f", "run({0}, 1)", "")]
    [InlineData("result-part-i", "func f<U>(a: i32) -> Array<U> => $abort(\"n\")\n" + TwoRuns, "(i32) -> Array<T>", "(i32) -> Array<i32>", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("result-constraint-i", "func f<U>(a: U) -> U\n    U is PrimitiveInteger\n    return a@move\n" + TwoRuns, "(i64) -> T", "(i32) -> i32", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("result-constraint-waiting-i", "func f<U, V>(a: U) -> Option<V>\n    U is PrimitiveInteger\n    return .None\n" + TwoRuns, "(i64) -> T", "(i32) -> Option<i32>", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("result-projection", Items + TwoRuns, "(Source, string) -> T", "(Source, i32) -> Option<i32>", "f", "run({0}, 1)", "")]
    [InlineData("result-projection-i", Items + TwoRuns, "(Source, i32) -> T", "(Source, i32) -> Option<i32>", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("parameter-split", SplitLayer + SplitOwner + Take, "(Z, T) -> i32", "", "f", "take(u@move, \"\", {0})", "")]
    [InlineData("parameter-split-reverse", SplitOwner + SplitLayer + Take, "(Z, T) -> i32", "", "f", "take(u@move, \"\", {0})", "")]
    [InlineData("parameter-split-i", SplitLayer + SplitOwner + Take, "(Z, T) -> i32", "", "f", "take(u@move, true, {0})", "NoApplicableOverload_Kd")]
    [InlineData("result-best", Empty + "func f(a: i32) -> i32 => a\nfunc f<U>(a: i32) -> Option<U> => .None\nfunc run<T>(p: {0}, x: T) -> () => ()\n", "(i32) -> T", "", "f", "run({0}, wrap(1))", "")]
    [InlineData("result-best-i", Empty + "func f(a: i32) -> i32 => a\nfunc f<U>(a: i32) -> Option<U> => .None\nfunc run<T>(p: {0}, x: T) -> () => ()\n", "(i32) -> T", "", "f", "run({0}, true)", "NoApplicableOverload_Kd")]
    [InlineData("slot-written", "func f<U>(a: i32) -> i32 => a\nfunc f(a: string) -> i32 => 0\n" + TwoRuns, "(i32) -> T", "(string) -> i32", "f<i32>", "run({0}, 1)", "")]
    [InlineData("slot-unnamed", "func f<U>(a: i32) -> () => ()\nfunc f(a: string) -> () => ()\n" + TwoRuns, "(i32) -> T", "(string) -> ()", "f", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("parameters-closed", Closed + TwoRuns, "(i32, string) -> T", "(i32, i32) -> ()", "f", "run({0}, 1)", "")]
    [InlineData("parameter-one", Closed + "func run<T>(p: {0}, x: T) -> () => ()\n", "(T, i32) -> ()", "", "f", "run({0}, 1)", "")]
    [InlineData("parameter-one-i", Closed + "func run<T>(p: {0}, x: T) -> () => ()\n", "(T, string) -> ()", "", "f", "run({0}, 1)", "NoApplicableOverload_Kd")]
    [InlineData("parameter-late-i", Closed + "func run<T>(p: {0}, x: T) -> () => ()\n", "(T, i32) -> ()", "", "f", "run({0}, true)", "NoApplicableOverload_Kd")]
    [InlineData("parameter-tie", Tie + "func run<T>(p: {0}, x: T) -> () => ()\n", "(T) -> ()", "", "choose", "run({0}, (1, \"\"))", "")]
    [InlineData("parameter-tie-i", Tie + "func run<T>(p: {0}, x: T) -> () => ()\n", "(T) -> ()", "", "choose", "run({0}, (1, 2))", "NoApplicableOverload_Kd")]
    [InlineData("parameter-layer", Layer + "func run<T>(p: {0}, x: T) -> () => ()\n", "(T, ref/Option<i32> during static) -> ()", "", "f", "run({0}, lend(1))", "")]
    [InlineData("parameter-layer-i", Layer + "func run<T>(p: {0}, x: T) -> () => ()\n", "(T, Option<i32>) -> ()", "", "f", "run({0}, lend(1))", "NoApplicableOverload_Kd")]
    [InlineData("result-slot", Empty + "func orElse<T>(p: {0}, x: T) -> T => x@move\nlet r = ", "() -> T", "", "empty", "orElse({0}, wrap(5))", "")]
    [InlineData("result-slot-named", Empty + "func orElse<T>(p: {0}, x: T) -> T => x@move\nlet x = wrap(5)\nlet r = ", "() -> T", "", "empty", "orElse({0}, x)", "")]
    [InlineData("result-slot-i", Empty + "func orElse<T>(p: {0}, x: T) -> T => x@move\nlet r = ", "() -> T", "", "empty", "orElse({0}, 5)", "NoApplicableOverload_Kd")]
    [InlineData("result-slot-two", Empty + TwoRuns, "() -> T", "() -> Option<i32>", "empty", "run({0}, 1)", "AmbiguousBinding_Kd")]
    [InlineData("result-tie", TieOfResults + "func run<T>(p: {0}, x: T) -> () => ()\n", "((i32, i32)) -> T", "", "pick", "run({0}, 1)", "")]
    [InlineData("result-tie-i", TieOfResults + "func run<T>(p: {0}, x: T) -> () => ()\n", "((i32, i32)) -> T", "", "pick", "run({0}, \"\")", "NoApplicableOverload_Kd")]
    [InlineData("result-tie-same-i", "func pick<T>(value: (T, i32)) -> i32 => 0\nfunc pick<T>(value: (i32, T)) -> i32 => 1\nfunc run<T>(p: {0}, x: T) -> () => ()\n", "((i32, i32)) -> T", "", "pick", "run({0}, 1)", "NoApplicableOverload_Kd")]
    [InlineData("result-tie-two", Tie + "func only<T>(p: {0}) -> () => ()\nfunc only(p: {1}) -> () => ()\n", "((i32, i32)) -> T", "((i64, i32)) -> ()", "choose", "only({0})", "AmbiguousBinding_Kd")]
    public void AReferenceWaitsWhereAnOpenSignatureDoesNotDecideIt(string form, string functions, string open, string closed, string reference, string use, string code)
    {
        foreach (var part in new[] { "{0}", "({0}, 1)" })
        {
            string Type(string type) => part == "{0}" ? type : $"({type}, i32)";
            var call = use.Replace("{0}", part.Replace("{0}", reference, StringComparison.Ordinal), StringComparison.Ordinal);
            var program = functions.Replace("{0}", Type(open), StringComparison.Ordinal).Replace("{1}", Type(closed), StringComparison.Ordinal) + call + "\n";
            CompilationTestHelper.AssertRecordsAtLines(form, program, code.Length == 0 ? string.Empty : $"{code}: {program.Split('\n')[^2].Trim()}");
        }
    }

    // SPEC 10.5.3, 10.8 (Unbound slots), 15.3.6 (PLAN G1747): while S is open, a Constraint is judged at what the parts of S give each position of
    // a slot by now, a value or one name, so two open slots of S at one slot (two-open-*), or Origins that are apart in an equality (apart-*), refute
    // nothing, and the outer candidate stays beside another; one that every entry agrees with does (least-static-v, the guard). Before, all but
    // the guard had the opposite verdict: X's Origin is the outer call's own, open until its solve, and the common Type of the parts was asked for.
    [Theory]
    [InlineData("two-open-v", "func f<T, U>(a: T, b: U, c: U) -> i32\n    U is Copy\n    return 0\nfunc run<X, R1, R2>(h: (X, R1, R2) -> i32, x: X, y: R1, z: R2) -> i32 => 0\nfunc host(s: ref/i32 during static, q: ref/i32, k: i64) -> i32\n    return run(f, s, 1, 2)\npublic func main() => ()\n", "")]
    [InlineData("two-open-i", "func f<T, U>(a: T, b: U, c: U) -> i32\n    U is Copy\n    return 0\nfunc run<X, R1, R2>(h: (X, R1, R2) -> i32, x: X, y: R1, z: R2) -> i32 => 0\nfunc run<X, Z>(h: (X, i32, i32) -> i32, x: X, y: i32, z: Z) -> i32 => 1\nfunc host(s: ref/i32 during static, q: ref/i32, k: i64) -> i32\n    return run(f, s, 1, 2)\npublic func main() => ()\n", "AmbiguousBinding_Kd 7:12")]
    [InlineData("apart-p-static-i", "struct W<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T, c: i32) -> i32\n    T is not Owned\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, 1, p, q)\nfunc run<R>(h: (W<ref/i32 during p>, W<ref/i32 during static>, R) -> i32, x: R, p: ref/i32, q: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32, q: ref/i32) -> i32 => 1\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:12")]
    [InlineData("apart-p-q-i", "struct W<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T, c: i32) -> i32\n    T is Owned\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, 1, p, q)\nfunc run<R>(h: (W<ref/i32 during p>, W<ref/i32 during q>, R) -> i32, x: R, p: ref/i32, q: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32, q: ref/i32) -> i32 => 1\npublic func main() => ()\n", "AmbiguousBinding_Kd 9:12")]
    [InlineData("least-static-v", "struct W<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T, c: i32) -> i32\n    T is not Owned\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, 1, p, q)\nfunc run<R>(h: (W<ref/i32 during p>, W<ref/i32 during static>, R) -> i32, x: R, p: ref/i32, q: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32, q: ref/i32) -> i32 => 1\npublic func main() => ()\n", "")]
    public void AnOpenSignatureRefutesNoConstraintThatItsPartsLeaveOpen(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 10.4 (PLAN G1745): a function whose Constraint is Unknown at S is compared and ranked like any other, so a better function
    // is selected beside it (view, option), one that ties with it is ambiguous (tie-i, origin-*-i, whose Unknown function an Origin alone
    // parts from S), and a misfit of its shape drops it (len-*: 5 is not N * 2 at N = 2, a length that its comparison checks once N is
    // bound), which drops an outer candidate too (len-out-v). Only the selected function's Unknown Constraint is a record, its own or its
    // container's (view-i, container-*). Before, every row but the guards was UnprovenConstraint_Kd (len-out-v: AmbiguousBinding_Kd).
    // Guards: view-i, misfit, misfit-i, outer-*, twice-*, container-*. outer-not-i: an outer candidate is not dropped by a tie with a function
    // whose Constraint a region of the body refutes (x is static, so `T is not Owned` fails and one `f` fits at both `run`).
    [Theory]
    [InlineData("view", View + "func keep(value: View) -> i32 => 0\n" + AtView, "")]
    [InlineData("view-i", View + AtView, "UnprovenConstraint_Kd: let h: (View during x) -> i32 = keep")]
    [InlineData("option", "let z = 1\nfunc f<T>(a: T) -> i32\n    T is Owned\n    return 0\nfunc f(a: Option<ref/i32 during x>) -> i32 => 1\nfunc host(p: ref/i32) -> i32\n    let g: (Option<ref/i32 during p>) -> i32 = f\n    return 0\n", "")]
    [InlineData("misfit", UnknownWide + OfOption + "i32 => 1\n" + AtOption, "")]
    [InlineData("misfit-i", UnknownWide + OfOption + "i64 => 1\n" + AtOption, "NoApplicableOverload_Kd: let g: (Option<ref/i32 during p>, i32) -> i32 = f")]
    [InlineData("len-mis-v", UnknownLength + "func f(a: [5 of Option<ref/i32 during x>], b: [2 of i32]) -> i32 => 1\n" + AtLength, "")]
    [InlineData("len-mis-i", UnknownLength + AtLength, "TypeMismatch_Kd: let g: ([5 of Option<ref/i32 during p>], [2 of i32]) -> i32 = f")]
    [InlineData("len-out-v", UnknownLength + "let z = 1\nfunc f(a: [5 of Option<ref/i32 during x>], b: [3 of i32]) -> i32 => 1\nfunc run(g: ([5 of Option<ref/i32 during k>], [2 of i32]) -> i32, n: i32, w: ref/i32 during k) -> i32 => 0\nfunc run(g: ([5 of Option<ref/i32 during k>], [3 of i32]) -> i32, n: i64, w: ref/i32 during k) -> i32 => 1\nfunc host(p: ref/i32) -> i32\n    return run(f, 1, p)\n", "")]
    [InlineData("tie-i", Unknown + OfOption + "i32 => 1\n" + AtOption, "AmbiguousBinding_Kd: let g: (Option<ref/i32 during p>, i32) -> i32 = f")]
    [InlineData("outer-i", Unknown + AtRuns, "AmbiguousBinding_Kd: return run(f, 1, p)")]
    [InlineData("outer-not-i", "let z = 1\nfunc f<T>(a: (T, i32)) -> ()\n    T is not Owned\nfunc f<T, U>(a: (T, U)) -> () => ()\nfunc run<T>(x: T, g: ((T, i32)) -> ()) -> () => ()\nfunc run<T>(x: T, g: ((i64, T)) -> ()) -> () => ()\nfunc make() -> ref/i32 during static => $abort(\"unused\")\nfunc host() -> ()\n    let x = make()\n    run(x, f)\n", "AmbiguousBinding_Kd: run(x, f)")]
    [InlineData("origin-i", Inv + "func f<T>(a: ref/i32 during static, b: T) -> i32\n    T is Owned\n    return 0\nfunc f<U, V>(a: ref/U, b: Inv<ref/V during y>) -> i32 => 1\nfunc host(q: ref/i32) -> i32\n    let g: (ref/i32, Inv<ref/i32 during q>) -> i32 = f\n    return 0\n", "AmbiguousBinding_Kd: let g: (ref/i32, Inv<ref/i32 during q>) -> i32 = f")]
    [InlineData("origin-generic-i", Inv + "func f<T, W>(a: ref/W during static, b: T) -> i32\n    T is Owned\n    return 0\nfunc f<U>(a: ref/i32, b: Inv<ref/U during y>) -> i32 => 1\nfunc host(q: ref/i32) -> i32\n    let g: (ref/i32, Inv<ref/i32 during q>) -> i32 = f\n    return 0\n", "AmbiguousBinding_Kd: let g: (ref/i32, Inv<ref/i32 during q>) -> i32 = f")]
    [InlineData("twice", UnknownTwice + "func host(p: ref/i32, q: ref/i32) -> i32\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\n", "")]
    [InlineData("twice-static", UnknownTwice + "func host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during p>, Inv<ref/i32 during q>) -> i32 = f\n    return 0\n", "")]
    [InlineData("twice-static-last", UnknownTwice + "func host(p: ref/i32, q: ref/i32) -> i32\n    origin p outlives static\n    let g: (Inv<ref/i32 during q>, Inv<ref/i32 during p>) -> i32 = f\n    return 0\n", "")]
    [InlineData("container", Box + "let f: (i32) -> i32 = Box<i32>.g\n    return 0\n", "")]
    [InlineData("container-i", Box + "let f: (i32) -> i32 = Box<ref/i32 during p>.g\n    return 0\n", "UnprovenConstraint_Kd: let f: (i32) -> i32 = Box<ref/i32 during p>.g")]
    [InlineData("container-callable", Box + "return apply(Box<i32>.g)\n", "")]
    [InlineData("container-callable-i", Box + "return apply(Box<ref/i32 during p>.g)\n", "UnprovenConstraint_Kd: return apply(Box<ref/i32 during p>.g)")]
    public void AnUnknownConstraintIsTheObligationOfTheSelectedReference(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 10.1, 23.3 (PLAN G1745): a tie names its functions by their call signatures alone. The first one's Constraint is Unknown, so no
    // text calls it refuted.
    [Fact]
    public void AnAmbiguousReferenceNamesNoUnknownConstraint()
    {
        var error = Assert.Single(CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(Unknown + OfOption + "i32 => 1\n" + AtOption)));
        Assert.Equal(["f: callable signature (T, i32) -> i32", "f: callable signature (Option<ref/T>, U) -> i32"], error.Related!.Select(static x => x.Label));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void WarmReferenceRankingReusesCandidateStorage(bool borrowed, bool argument)
    {
        // As an argument the group is ranked at the S of each of two outer candidates, inside their trials; at an open S its rows are matched
        // there: none fits (run), one fits and waits (late), a slot of its own waits (orElse; PLAN G1747).
        var c = MinimalEmissionTest.Analyze(argument ? Tie + "func apply(action: ((i32, i32)) -> ()) -> () => ()\nfunc apply(action: ((i64, i32)) -> ()) -> () => ()\napply(choose)\n" +
            "func run<T>(p: (T, T) -> (), x: T) -> () => ()\nfunc run(p: ((i64, i32)) -> (), x: i32) -> () => ()\nrun(choose, 1)\n" +
            "func late<T>(p: ((T, i32)) -> (), x: T) -> () => ()\nlate(choose, \"\")\n" +
            Empty + "func orElse<T>(p: () -> T, x: T) -> T => x@move\nlet r = orElse(empty, wrap(5))\n" :
            VerificationWorkloads.FunctionReferenceRanking(borrowed));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
