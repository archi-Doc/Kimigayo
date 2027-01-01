// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class AnonymousArgumentInferenceTest(ITestOutputHelper output)
{
    private const string Consume = "func consume<T, F>(action: F) -> T\n    F is Callable<owner, () -> T>\n    return action@move()\n";

    private const string Apply = "func apply<F, U>(f: F, v: ref/i32) -> U\n    F is Callable<(ref{v}/i32) -> U>\n    return f(v)\n";

    [Theory]
    [InlineData("Shared", "func [] () -> i32 => 42", "require result == 42 else => $abort(\"value\")", "")]
    [InlineData("Owned", "func [value@move] () -> string => value@move", "Console.writeLine(result)", "owned\n")]
    [InlineData("Parentheses", "(func [] () -> i32 => 42)", "require result == 42 else => $abort(\"value\")", "")]
    public void WrittenSignaturesInferBeforeConcreteClosureAcquisition(string name, string expression, string check, string output)
    {
        var source = Consume + "let value = \"owned\"\nlet result = consume(" + expression + ")\n" + check;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.CallOf()?.Target.Name == "consume");
        Assert.Equal(BoundTypeKind.Closure, call.CallOf()!.TypeArguments[1]!.Kind);
        Assert.Null(call.ArgumentNodes[0].ErasedTypeOf());
        ScalarEmissionTest.EmitFixture("AnonymousArgument" + name, source, output);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentEvidenceSuppliesOmittedHeadersInEitherArgumentOrder(bool reversed)
    {
        var parameters = reversed ? "value: T, action: F" : "action: F, value: T";
        var arguments = reversed ? "42, func [] (x) => x" : "func [] (x) => x, 42";
        var source = "func apply<T, F>(" + parameters + ") -> T\n    F is Callable<owner, (T) -> T>\n    return action@move(value@move)\nlet result = apply(" + arguments + ")\nrequire result == 42 else => $abort(\"context\")";
        ScalarEmissionTest.EmitFixture("AnonymousArgumentOrder" + reversed, source, string.Empty);
    }

    [Fact]
    public void AnUnconstrainedClosureSlotKeepsItsOwnInferredResult()
    {
        const string Source = "func identity<F>(value: F) -> F => value@move\nlet action = identity(func [] () => 42)\nrequire action() == 42 else => $abort(\"result\")";
        ScalarEmissionTest.EmitFixture("AnonymousArgumentIdentity", Source, string.Empty);
    }

    [Theory]
    [InlineData("Input", "func [] (x: i32) => x")]
    [InlineData("Result", "func [] (x) -> i32 => x")]
    public void EachWrittenPartSuppliesSignatureEvidence(string name, string expression)
    {
        var source = "func apply<T, F>(action: F, value: T) -> T\n    F is Callable<owner, (T) -> T>\n    return action@move(value@move)\nlet result = apply(" + expression + ", 42)\nrequire result == 42 else => $abort(\"partial\")";
        ScalarEmissionTest.EmitFixture("AnonymousArgumentPartial" + name, source, string.Empty);
    }

    [Fact]
    public void AnInlineConcreteClosureCanBeMaterializedForSharedAcquisition()
    {
        const string Source = "func invoke<T, F>(action: ref/F) -> T\n    F is Callable<() -> T>\n    return action()\nrequire invoke(func [] () -> i32 => 42) == 42 else => $abort(\"borrow\")";
        ScalarEmissionTest.EmitFixture("AnonymousArgumentBorrow", Source, string.Empty);
    }

    // SPEC 10.5, 10.8: a written header over per-call inputs is structural evidence at a common Function parameter or a Callable
    // slot. Its own inputs stand for the expected inputs, a slot is solved from their referents (keeping an open region where only a
    // per-call Origin occurs), and the bound closure then fits the expectation after selection by instantiating its per-call inputs.
    [Theory]
    [InlineData("Common", "func call(action: (ref/i32) -> ref/i32, x: ref/i32) -> ref{x}/i32\n    return action(x)\n", "require call(func (n: ref/i32) => n, x@ref)@follow == 5 else => $abort(\"call\")")]
    [InlineData("Callable", "func apply<F>(action: ref/F, x: ref/i32) -> ref{x}/i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return action(x)\n", "require apply(func (n: ref/i32) -> ref/i32 => n, x@ref)@follow == 5 else => $abort(\"apply\")")]
    [InlineData("Exclusive", "func bump<F>(action: ref/F, x: uniq/i32) -> ()\n    F is Callable<(uniq/i32) -> ()>\n    action(x)\n", "var y: i32 = 4\nbump(func (n: uniq/i32) => n@follow += 1, y@uniq)\nrequire y == 5 else => $abort(\"bump\")")]
    [InlineData("SlotFromHeader", "func run<T, F>(action: ref/F) -> i32\n    F is Callable<(ref/T) -> i32>\n    return 7\n", "require run(func (n: ref/i32) -> i32 => n@follow) == 7 else => $abort(\"run\")")]
    [InlineData("GenericCommon", "func run<T>(value: ref/T, action: (ref/T) -> i32) -> i32\n    return action(value)\n", "require run(x@ref, func (n: ref/i32) => n@follow) == 5 else => $abort(\"run\")")]
    [InlineData("TwoInputs", "func both<F>(action: ref/F, p: ref/i32, q: ref/i32) -> i32\n    F is Callable<(a: ref/i32, b: ref/i32) -> ref{a and b}/i32>\n    return action(p, q)@follow\n", "let w: i32 = 6\nrequire both(func (a: ref/i32, b: ref/i32) -> ref{a and b}/i32 => a, x@ref, w@ref) == 5 else => $abort(\"both\")")]
    [InlineData("SlotStructure", "func run<T, F>(action: ref/F) -> i32\n    F is Callable<(T) -> ()>\n    return 7\n", "require run(func (n: ref/i32) => ()) == 7 else => $abort(\"slot\")")]
    [InlineData("FixedInput", "", "let r: ref/i32 = x@ref\nlet g: (ref{r}/i32) -> i32 = func (n: ref/i32) => n@follow\nrequire g(r) == 5 else => $abort(\"fixed\")")]
    public void WrittenPerCallHeadersAreSignatureEvidence(string name, string declarations, string use)
        => ScalarEmissionTest.EmitFixture("AnonymousArgumentPerCall" + name, declarations + "let x: i32 = 5\n" + use, string.Empty);

    // SPEC 10.8: a header whose layers differ from the expected ones gives no evidence, and the candidate does not apply. A per-call
    // Origin of the header leaves the slot's Origin open instead (the SlotStructure row above).
    [Fact]
    public void AHeaderMustMatchTheExpectedLayers()
    {
        var c = MinimalEmissionTest.Analyze("func run<T, F>(action: ref/F) -> i32\n    F is Callable<(ref/T) -> i32>\n    return 7\nlet r = run(func (n: i32) => n)");
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal((nameof(DiagnosticCode.NoApplicableOverload_Kd), "run(func (n: i32) => n)"), (error.Code, error.Text));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPerCallHeaderBindingAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("func apply<F>(action: ref/F, x: ref/i32) -> ref{x}/i32\n    F is Callable<(ref/i32) -> ref/i32>\n    return action(x)\nlet x: i32 = 5\nrequire apply(func (n: ref/i32) => n, x@ref)@follow == 5 else => $abort(\"apply\")");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // SPEC 10.8: the body is checked with the closed parts of S, and its inferred i32 result never binds T; the call is the
    // inference-boundary record of the SPEC 10.8 `consume` example.
    [Fact]
    public void AWaitingBodyCannotInferAnotherOuterSlot()
    {
        var c = MinimalEmissionTest.Analyze(Consume + "let result = consume(func [] () => 42)");
        Assert.False(c.Binding.Result.IsComplete);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>(), x => x.Method is IdentifierNameKoto { IdentifierName: "consume" });
        Assert.Null(call.CallOf());
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal(nameof(DiagnosticCode.UnboundTypeArgument_Kd), error.Code);
    }

    [Fact]
    public void CompetingCandidatesNeverUseTheBodyToSelectAResult()
    {
        const string Source = "func apply<F>(value: i32, action: F)\n    F is Callable<() -> i32>\n    return\nfunc apply<F>(value: bool, action: F)\n    F is Callable<() -> bool>\n    return\napply(42, func [] () => true)";
        var path = Path.GetFullPath("anonymous-argument.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("TypeMismatch_Kd", error.Code);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal("true", Source.Substring(error.Span!.Value.Start, error.Span.Value.Length));
        Assert.Equal("expected i32, found bool", error.Label);
        Assert.NotNull(error.Label);
        Assert.Contains(error.Reason!, x => x.Name == "actual" && x.Value == "bool");
        Assert.Contains(error.Reason!, x => x.Name == "expected" && x.Value == "i32");
        Assert.Null(error.Repairs);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        Assert.Contains(error.Label, console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains(error.Label, sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Fact]
    public void SelectedOuterCandidateChecksItsBodyOnce()
    {
        const string Source = "alias One\nalias Two\ninternal group One\n    internal func apply<F>(action: F)\n        F is Callable<() -> i32>\n        return\ninternal group Two\n    internal func apply<F>(action: F, value: i32 = 0)\n        F is Callable<() -> i32>\n        return\napply(func [] () => missing)";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c));
        Assert.Equal("UnresolvedBinding_Kd", error.Code);
        Assert.Equal("missing", error.Text);
        var closure = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsAnonymous);
        Assert.NotNull(closure.ClosureOf());
    }

    // SPEC 10.5.4, 10.8 (DECISIONS R7-M667): the parts a header writes are sources as a known signature's are, read again once another part of the
    // header, another header or an argument fixes the binder of a layer they met, in either order.
    [Theory]
    [InlineData("head-one-v", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, s/T) -> i32>\n    return 0\nfunc use() -> i32 => apply(func (a: Option<i32>, b: i64) -> i32 => 0)\n", "clean")]
    [InlineData("head-one-vs", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/T, s/Option<X>) -> i32>\n    return 0\nfunc use() -> i32 => apply(func (a: i64, b: Option<i32>) -> i32 => 0)\n", "clean")]
    [InlineData("head-one-i", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, s/T) -> i32>\n    return 0\nfunc use() -> i32 => apply(func (a: bool, b: i64) -> i32 => 0)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("head-two-v", "func apply<F, G, s/T, X>(f: ref/F, h: ref/G) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    G is Callable<(s/T) -> i32>\n    return 0\nfunc use() -> i32 => apply(func (a: Option<i32>) -> i32 => 0, func (b: i64) -> i32 => 0)\n", "clean")]
    [InlineData("head-two-i", "func apply<F, G, s/T, X>(f: ref/F, h: ref/G) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    G is Callable<(s/T) -> i32>\n    return 0\nfunc use() -> i32 => apply(func (a: bool) -> i32 => 0, func (b: i64) -> i32 => 0)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("head-input-v", "func apply<F, s/T, X>(f: ref/F, y: s/T) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    return 0\nfunc use() -> i32\n    let k: i64 = 1\n    return apply(func (a: Option<i32>) -> i32 => 0, k@move)\n", "clean")]
    [InlineData("head-input-i", "func apply<F, s/T, X>(f: ref/F, y: s/T) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    return 0\nfunc use() -> i32\n    let k: i64 = 1\n    return apply(func (a: bool) -> i32 => 0, k@move)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("head-nest-v", "func apply<F, s/T, X>(p: (F, s/T)) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    return 0\nfunc use() -> i32\n    let k: i64 = 1\n    return apply((func (a: Option<i32>) -> i32 => 0, k@move))\n", "clean")]
    [InlineData("head-nest-i", "func apply<F, s/T, X>(p: (F, s/T)) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    return 0\nfunc use() -> i32\n    let k: i64 = 1\n    return apply((func (a: bool) -> i32 => 0, k@move))\n", "1*NoApplicableOverload_Kd")]
    [InlineData("head-ref-v", "func apply<F, s/T, X>(f: ref/F, y: s/T) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, i32) -> i32>\n    return 0\nfunc use(k: ref/i64) -> i32 => apply(func (a: ref/Option<i32>, b: i32) -> i32 => 0, k)\n", "clean")]
    [InlineData("head-ref-i", "func apply<F, s/T, X>(f: ref/F, y: s/T) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, i32) -> i32>\n    return 0\nfunc use(k: ref/i64) -> i32 => apply(func (a: ref/bool, b: i32) -> i32 => 0, k)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("head-refone-v", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, s/T) -> i32>\n    return 0\nfunc use() -> i32 => apply(func (a: ref/Option<i32>, b: ref/i64) -> i32 => 0)\n", "clean")]
    [InlineData("head-refone-i", "func apply<F, s/T, X>(f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, s/T) -> i32>\n    return 0\nfunc use() -> i32 => apply(func (a: ref/bool, b: ref/i64) -> i32 => 0)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("head-sig-v", "func apply<F, G, s/T, X>(f: ref/F, h: ref/G) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    G is Callable<(s/T) -> i32>\n    return 0\nfunc gk(b: i64) -> i32 => 0\nfunc use() -> i32 => apply(func (a: Option<i32>) -> i32 => 0, gk)\n", "clean")]
    [InlineData("head-sig-vs", "func apply<F, G, s/T, X>(h: ref/G, f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    G is Callable<(s/T) -> i32>\n    return 0\nfunc gk(b: i64) -> i32 => 0\nfunc use() -> i32 => apply(gk, func (a: Option<i32>) -> i32 => 0)\n", "clean")]
    [InlineData("head-sig-i", "func apply<F, G, s/T, X>(f: ref/F, h: ref/G) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    G is Callable<(s/T) -> i32>\n    return 0\nfunc gk(b: i64) -> i32 => 0\nfunc use() -> i32 => apply(func (a: bool) -> i32 => 0, gk)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("head-read-v", "func put<F, s/T, X, Y>(f: ref/F, y: Y, a: s/T) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, ref/Y) -> i32>\n    return 0\nfunc use(k: i64) -> i32 => put(func [] (o: Option<i32>, r: ref/i32) -> i32 => 0, 5, k@move)\n", "clean")]
    [InlineData("head-read-vs", "func put<F, s/T, X, Y>(a: s/T, y: Y, f: ref/F) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>, ref/Y) -> i32>\n    return 0\nfunc use(k: i64) -> i32 => put(k@move, 5, func [] (o: Option<i32>, r: ref/i32) -> i32 => 0)\n", "clean")]
    [InlineData("hf-in-v", "func stop() -> Never => $abort(\"stop\")\nfunc put<s/T, X>(f: (s/Option<X>) -> i32, b: s/T) -> i32\n    s is owner or ref\n    return 0\nfunc use(k: i64) -> i32\n    return put(func (a: Option<i32>) -> i32 => 0, k@move)\n", "clean")]
    [InlineData("hf-in-vs", "func stop() -> Never => $abort(\"stop\")\nfunc put<s/T, X>(b: s/T, f: (s/Option<X>) -> i32) -> i32\n    s is owner or ref\n    return 0\nfunc use(k: i64) -> i32\n    return put(k@move, func (a: Option<i32>) -> i32 => 0)\n", "clean")]
    [InlineData("hf-in-i", "func stop() -> Never => $abort(\"stop\")\nfunc put<s/T, X>(f: (s/Option<X>) -> i32, b: s/T) -> i32\n    s is owner or ref\n    return 0\nfunc use(k: i64) -> i32\n    return put(func (a: i32) -> i32 => 0, k@move)\n", "1*NoApplicableOverload_Kd")]
    [InlineData("hl-none-v", "func stop() -> Never => $abort(\"stop\")\nfunc put<F, s/T, X>(p: (F, s{origin e}/Option<i32>), b: s/T) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    return 0\nfunc use(k: i64) -> i32\n    return put((func (a: Option<i32>) -> i32 => 0, .None), k@move)\n", "clean")]
    [InlineData("hl-none-vs", "func stop() -> Never => $abort(\"stop\")\nfunc put<F, s/T, X>(b: s/T, p: (F, s{origin e}/Option<i32>)) -> i32\n    s is owner or ref\n    F is Callable<(s/Option<X>) -> i32>\n    return 0\nfunc use(k: i64) -> i32\n    return put(k@move, (func (a: Option<i32>) -> i32 => 0, .None))\n", "clean")]
    public void AHeaderIsReadAgainOnceItsLayerIsFormed(string form, string source, string records)
        => Assert.Equal((form, records), (form, DiagnosticCorpus.RecordProfile(source)));

    // SPEC 7.7.1, 10.5, 15.4.3: a written result that omits its Origin takes the one that the omitted parameter's expected input gives (rule 2), `static`
    // where that input is no borrow (rule 3), while the call reads the header for its own result Type, which the closure alone gives.
    [Theory]
    [InlineData("function", Apply + "func t(n: ref/i32) -> ref/i32 => apply(func (x) -> ref/i32 => x, n)\npublic func main() => ()\n", "")]
    [InlineData("function-i", Apply + "func t(n: ref/i32) -> ref{static}/i32 => apply(func (x) -> ref/i32 => x, n)\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: func t(n: ref/i32) -> ref{static}/i32 => apply(func (x) -> ref/i32 => x, n)")]
    [InlineData("method", "struct Bx {origin a}\n    public let v: ref{a}/i32\n    public init(v: ref{a}/i32) => self.v = v\n    public func map<F, U>(self: ref/Self, f: F) -> U\n        F is Callable<(ref{a}/i32) -> U>\n        return f(self.v)\nfunc t(b: ref/Bx) -> ref{b.a}/i32 => b.map(func (x) -> ref/i32 => x)\npublic func main() => ()\n", "")]
    [InlineData("owned", "func apply<F, U>(f: F) -> U\n    F is Callable<(i32) -> U>\n    return f(1)\nfunc t() -> ref{static}/i32 => apply(func (x) -> ref/i32 => $abort(\"x\"))\npublic func main() => ()\n", "")]
    public void AClosuresOmittedResultOriginIsTheOneItsExpectedInputGives(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsInEveryOrder(form, program, records);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmInlineCaptureBindingAndEmissionAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Consume + "let value = \"owned\"\nlet result = consume(func [value@move] () -> string => value@move)\nConsole.writeLine(result)");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
