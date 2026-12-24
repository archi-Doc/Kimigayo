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
    private const string Lend = "func lend<V>(v: V) -> ref/V during static => $abort(\"unused\")\n";
    private const string Pair = Lend + "func f<s/W>(m: s/W) -> s/W => m@move\n";
    private const string PairLayer = Lend + "func f<s/W>(m: s/W, n: s/i32 during static) -> s/i32 during static\n    s is owner or ref\n    return n@move\n";
    private const string LengthResult = "func f<length N>(a: ref/[N of i32]) -> [N of i32] => $abort(\"unused\")\n";
    private const string TwoResults = "func f<U>(a: U) -> (U, U) => $abort(\"unused\")\n";
    private const string Lengths = "func f<length N>(a: ref/[N of i32], b: ref/[N of i32]) -> () => ()\nfunc same<length K, E>(a: [K of E]) -> [K of E] => a@move\n";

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
    // (atoms-*, result-two), a length (length-*), and it is no evidence for a pair binder (result-pair, result-layer). The reference is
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

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmReferenceRankingReusesCandidateStorage(bool borrowed)
    {
        var c = MinimalEmissionTest.Analyze(VerificationWorkloads.FunctionReferenceRanking(borrowed));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
