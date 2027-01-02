// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.Json;
using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public partial class CallableOriginForwardingTest
{
    [Theory]
    [InlineData("i32", "42", "value")]
    [InlineData("(i32, i32)", "(20, 22)", "value.0 + value.1")]
    public void EquivalentPerCallContractsForward(string type, string value, string read)
    {
        var source = "func invoke(f: (ref/" + type + ") -> i32, value: ref/" + type + ") -> i32 => f(value)\n" +
            "func forward(f: (ref/" + type + ") -> i32, value: ref/" + type + ") -> i32 => invoke(f@move, value)\n" +
            "let callback = func (value: ref/" + type + ") -> i32 => " + read + "\n" +
            "let f: (ref/" + type + ") -> i32 = callback\nlet value = " + value + "\n" +
            "require forward(f@move, value@ref) == 42 else => $abort(\"forward\")";
        ScalarEmissionTest.EmitFixture("CallableOriginForward" + (type == "i32" ? "Scalar" : "Tuple"), source, string.Empty);
    }

    [Fact]
    public void GenericForwardingKeepsThePerCallBinderLocal()
    {
        const string Source = "func invoke<T>(f: (ref/T) -> i32, value: ref/T) -> i32 => f(value)\n" +
            "func forward<T>(f: (ref/T) -> i32, value: ref/T) -> i32 => invoke(f@move, value)\n" +
            "let callback = func (value: ref/(i32, i32)) -> i32 => value.0 + value.1\n" +
            "let f: (ref/(i32, i32)) -> i32 = callback\nlet value = (20, 22)\n" +
            "require forward(f@move, value@ref) == 42 else => $abort(\"generic\")";
        ScalarEmissionTest.EmitFixture("CallableOriginForwardGeneric", Source, string.Empty);
    }

    [Fact]
    public void ExclusiveInputsKeepTheirAccessRequirement()
    {
        const string Source = "func invoke(f: (uniq/(i32, i32)) -> i32, value: uniq/(i32, i32)) -> i32 => f(value)\n" +
            "func forward(f: (uniq/(i32, i32)) -> i32, value: uniq/(i32, i32)) -> i32 => invoke(f@move, value)\n" +
            "let callback = func (value: uniq/(i32, i32)) -> i32\n    value.0 += 1\n    return value.0 + value.1\n" +
            "let f: (uniq/(i32, i32)) -> i32 = callback\nvar value = (20, 21)\n" +
            "require forward(f@move, value@uniq) == 42 and value.0 == 21 else => $abort(\"exclusive\")";
        ScalarEmissionTest.EmitFixture("CallableOriginForwardExclusive", Source, string.Empty);
    }

    // A mode or a parameter shape misfits structurally, so no candidate applies; a fixed Origin is the selected candidate's whole-contract
    // comparison, recorded at the argument after selection (SPEC 10.1, 15.6.1; DECISIONS R4-M155, landing review B1).
    [Theory]
    [InlineData("ref{static}/i32", DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData("uniq/i32", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("ref/bool", DiagnosticCode.NoApplicableOverload_Kd)]
    [InlineData("ref/i32, ref/i32", DiagnosticCode.NoApplicableOverload_Kd)]
    public void ForwardingCannotEraseFixedOriginsModesOrParameterShapes(string input, DiagnosticCode code)
    {
        var c = MinimalEmissionTest.Analyze("func accept(f: (ref/i32) -> i32) => ()\nfunc forward(f: (" + input + ") -> i32) => accept(f@move)");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == code);
        Assert.False(c.Generate(TextWriter.Null));
    }

    private const string Main = "public func main() => ()\n";

    private const string FixedFunctionValue = "func use(x: ref/i32, f: (ref{x}/i32) -> ref{x}/i32) -> i32\n    let g: (ref/i32) -> ref/i32 = f@move\n" +
        "    let local: i32 = 5\n    return g(local@ref)@follow\n";

    private const string StoringCallable = "func callIt<F is Callable<uniq, (ref/i32) -> ref/i32>>(f: uniq/F, x: ref/i32) -> i32\n    if x@follow > 0\n" +
        "        let local: i32 = 5\n        f(local@ref)\n    let r = f(x)\n    return r@follow\nfunc use(x: ref/i32) -> i32\n    let start: ref{x}/i32 = x\n" +
        "    var c = func [var start] (n: ref{x}/i32) -> ref{x}/i32\n        let old = start\n        start = n\n        return old\n    return callIt(c@uniq, x)\n";

    private const string ReadingCallable = "func callIt<F is Callable<(ref/i32) -> i32>>(f: ref/F, x: ref/i32) -> i32\n    let local: i32 = 5\n    return f(local@ref)\n" +
        "func use(x: ref/i32) -> i32\n    let c = func (n: ref{x}/i32) => n@follow\n    return callIt(c@ref, x)\n";

    // F1 (PLAN G65): an implementation input written over a fixed Origin of the enclosing body is no per-call input, even at its own
    // slot (SPEC 8.10, 10.7), so it never fits a required per-call input. A Callable proof (whose Unknown Origin part is the Constraint
    // record at the argument, SPEC 8.3, 15.6.1), a closure erasure and a Function value conversion each reject it; the closure that
    // stored its argument let a dead stack slot be read.
    [Theory]
    [InlineData(StoringCallable, nameof(DiagnosticCode.UnprovenConstraint_Kd), "c@uniq")]
    [InlineData(ReadingCallable, nameof(DiagnosticCode.UnprovenConstraint_Kd), "c@ref")]
    [InlineData("func use(x: ref/i32) -> i32\n    let c = func (n: ref{x}/i32) => n@follow\n    let g: (ref/i32) -> i32 = c\n    let local: i32 = 5\n    return g(local@ref)\n", nameof(DiagnosticCode.UnprovenOriginContract_Kd), "c")]
    [InlineData(FixedFunctionValue, nameof(DiagnosticCode.UnprovenOriginContract_Kd), "f@move")]
    public void AFixedImplementationNeverFitsAPerCallRequirement(string body, string code, string text)
    {
        var source = body + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((code, text), (error.Code, error.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty));
    }

    // SPEC 23.1: a per-call Origin of the required Function Type has no name; it is displayed as omitted at its input Type occurrence,
    // which is related.
    [Fact]
    public void AnUnnamedPerCallInputIsDisplayedAsOmitted()
    {
        var output = DiagnosticCorpus.Check(FixedFunctionValue + Main);
        var record = Assert.Single(output.Diagnostics);
        var result = new DiagnosticResult(output.Diagnostics, output.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("the 1st parameter requires the omitted Origin of ref/i32 outlives x, which is not proven", console.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("self", console.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("{name}", console.Text, StringComparison.Ordinal);
        Assert.Equal("ref/i32", (FixedFunctionValue + Main).Substring(record.Related![0].Span!.Value.Start, record.Related[0].Span!.Value.Length));
        var json = JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("{\"name\":\"longer\",\"kind\":\"Origin\",\"value\":\"ref/i32\",\"elided\":false,\"origin\":\"omitted\"}", json, StringComparison.Ordinal);
    }

    // SPEC 10.7, 15.6.1, 23.1: a common Function conversion whose signatures match structurally and whose Origin contract is not
    // proven is one UnprovenOriginContract_Kd at the converted value. Its member is the failing parameter or the result, and its ends
    // are rigid symbols of the comparison, displayed as the required contract writes them, never a call-time Origin of the implementation.
    [Theory]
    [InlineData("func use(x: ref/i32) -> i32\n    let c = func (n: ref{x}/i32) => n@follow\n    let g: (ref/i32) -> i32 = c\n    return g(x)\n", "c", "the 1st parameter requires the omitted Origin of ref/i32 outlives x, which is not proven")]
    [InlineData("func use(x: ref/i32, f: (ref{x}/i32, ref/i32) -> i32) -> i32\n    let g: (ref/i32, ref/i32) -> i32 = f@move\n    let local: i32 = 5\n    return g(local@ref, local@ref)\n", "f@move", "the 1st parameter requires the omitted Origin of ref/i32 outlives x, which is not proven")]
    [InlineData("func id(x: ref/i32) -> ref/i32 => x\nfunc use() -> ()\n    let f: (ref/i32) -> ref{static}/i32 = id\n", "id", "the result requires the omitted Origin of ref/i32 outlives static, which is not proven")]
    [InlineData("func id(n: ref/i32) -> ref/i32 => n\nfunc use(x: ref/i32) -> ref{x}/i32\n    let g: (ref/i32) -> ref{x}/i32 = id\n    let local: i32 = 5\n    return g(local@ref)\n", "id", "the result requires the omitted Origin of ref/i32 outlives x, which is not proven")]
    public void AConversionReportsItsOriginContract(string body, string text, string label)
    {
        var source = body + "public func main() => ()\n";
        var output = DiagnosticCorpus.Check(source);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.UnprovenOriginContract_Kd), DiagnosticCategory.Proof, text), (error.Code, error.Category, error.Span is { } span ? source.Substring(span.Start, span.Length) : string.Empty));
        var result = new DiagnosticResult(output.Diagnostics, output.Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains(label, console.Text, StringComparison.Ordinal);
        Assert.Contains(" = origin: ", console.Text, StringComparison.Ordinal);
        var json = JsonSerializer.Serialize(result, DiagnosticJsonContext.Default.DiagnosticResult);
        Assert.Contains("{\"name\":\"comparison\",\"kind\":\"Text\",\"value\":\"conversion\",\"elided\":false}", json, StringComparison.Ordinal);
    }

    // The same conversions with a fitting contract are accepted: the required input written over the fixed Origin, or a static result.
    [Theory]
    [InlineData("func use(x: ref/i32) -> i32\n    let c = func (n: ref{x}/i32) => n@follow\n    let g: (ref{x}/i32) -> i32 = c\n    return g(x)\n")]
    [InlineData("func id(n: ref/i32) -> ref/i32 => n\nfunc use(x: ref/i32) -> ref{x}/i32\n    let g: (ref{x}/i32) -> ref{x}/i32 = id\n    return g(x)\n")]
    public void AFittingContractConverts(string body)
        => Assert.Empty(DiagnosticCorpus.Check(body + "public func main() => ()\n").Diagnostics);

    private const string Add = "func add(a: ref/i32, b: ref/i32) -> i32 => a@follow + b@follow\n";

    // SPEC 10.7, 15.3.7: each input that the implementation binds per call is instantiated at the required input in the same position,
    // per call or fixed, and every other input is compared as written; a result is compared under that instantiation. Signatures that
    // mix fixed and per-call inputs therefore fit position by position (a 9f8022d8 regression, found by review).
    [Theory]
    [InlineData("FunctionValue", Add + "func use(x: ref/i32) -> i32\n    let f: (ref{x}/i32, ref/i32) -> i32 = add\n    let g: (ref{x}/i32, ref/i32) -> i32 = f@move\n    let local: i32 = 5\n    return g(x, local@ref)\nlet p: i32 = 1\nrequire use(p@ref) == 6 else => $abort(\"value\")")]
    [InlineData("Forwarded", Add + "func invoke(x: ref/i32, f: (ref{x}/i32, ref/i32) -> i32) -> i32\n    let local: i32 = 5\n    return f(x, local@ref)\nfunc use(x: ref/i32) -> i32\n    let f: (ref{x}/i32, ref/i32) -> i32 = add\n    return invoke(x, f@move)\nlet p: i32 = 1\nrequire use(p@ref) == 6 else => $abort(\"forward\")")]
    [InlineData("CallableSlot", "func callIt<T, F is Callable<(T, ref/i32) -> i32>>(v: T, f: ref/F) -> i32\n    let local: i32 = 5\n    return f(v@move, local@ref)\nfunc use(x: ref/i32) -> i32\n    let c = func (n: ref{x}/i32, m: ref/i32) => n@follow + m@follow\n    return callIt(x, c@ref)\nlet p: i32 = 1\nrequire use(p@ref) == 6 else => $abort(\"callable\")")]
    [InlineData("WrittenHeader", "func use(x: ref/i32, y: ref/i32) -> i32\n    let g: (ref/i32, ref{y}/i32) -> i32 = func (a: ref/i32, b: ref{y}/i32) => a@follow + b@follow\n    let local: i32 = 5\n    return g(local@ref, y)\nlet p: i32 = 1\nlet q: i32 = 2\nrequire use(p@ref, q@ref) == 7 else => $abort(\"written\")")]
    [InlineData("ContextualHeader", "func use(x: ref/i32, y: ref/i32) -> i32\n    let g: (ref/i32, ref{y}/i32) -> i32 = func (a, b) => a@follow + b@follow\n    let local: i32 = 5\n    return g(local@ref, y)\nlet p: i32 = 1\nlet q: i32 = 2\nrequire use(p@ref, q@ref) == 7 else => $abort(\"contextual\")")]
    [InlineData("FixedHeader", "func use(x: ref/i32) -> i32\n    let g: (ref{x}/i32) -> i32 = func (n: ref{x}/i32) => n@follow\n    return g(x)\nlet a: i32 = 4\nrequire use(a@ref) == 4 else => $abort(\"fixed\")")]
    [InlineData("FixedResult", "func use(x: ref/i32, y: ref/i32) -> i32\n    x outlives y\n    let g: (ref{x}/i32, i32) -> ref{y}/i32 = func (n, k) => n\n    return g(x, 5)@follow\nlet a: i32 = 4\nrequire use(a@ref, a@ref) == 4 else => $abort(\"result\")")]
    public void MixedFixedAndPerCallInputsFit(string name, string source)
        => ScalarEmissionTest.EmitFixture("CallableInstance" + name, source, string.Empty);

    // SPEC 10.4 step 3, 15.6.1, 10.8 (PLAN G379 (a)): a Closure erased at both candidates fits each by its structural part, so step 3 selects
    // the non-generic candidate and the caller's clause proves its erasure after selection; the base dropped it by the Origin part and ran
    // the generic one (wrong code: `k` returned 1).
    [Fact]
    public void AClosuresOriginPartNeverSelectsACandidate()
        => ScalarEmissionTest.EmitFixture("CallableOriginForwardSelection", "func h(f: (ref{a}/i32) -> i32, a: ref/i32, b: ref/i32, n: i32) -> i32 => 0\nfunc h<T>(f: (ref{b}/i32) -> i32, a: ref/i32, b: ref/i32, n: T) -> i32 => 1\nfunc k(a: ref/i32, b: ref/i32) -> i32\n    a outlives b\n    let c = func [] (z: ref{b}/i32) -> i32 => z@follow\n    let v: i32 = 1\n    return h(c@move, a, b, v)\nlet x: i32 = 5\nrequire k(x@ref, x@ref) == 0 else => $abort(\"h1\")", string.Empty);

    // SPEC 15.6.1, 10.4, 10.5.3 (PLAN G379 (b)): a referenced function applies by the structure of its signature: its Origins, those that its
    // slots take from S and its origin clauses drop it for no other function (ref-nongen, slot-result, clause-*) and drop no outer candidate
    // (*-outer). The selected one is judged after: by its slots (slot-arg), else by its erasure at the reference. Before, ref-nongen-i,
    // ref-outer-i, slot-outer-i, slot-result-i and every clause-*-i were accepted with the other function, and slot-arg-i was
    // NoApplicableOverload_Kd at the call.
    [Theory]
    [InlineData("ref-nongen-i", "func f(v: ref/i32) -> ref/i32 => v\nfunc f<T is Owned>(v: ref/T) -> ref{static}/T\n    return $abort(\"x\")\nfunc host() -> i32\n    let g: (ref/i32) -> ref{static}/i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 5:43")]
    [InlineData("ref-nongen-v", "func f(v: ref/i32) -> ref/i32 => v\nfunc f<T is Owned>(v: ref/T) -> ref{static}/T\n    return $abort(\"x\")\nfunc host() -> i32\n    let g: (ref/i32) -> ref/i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("ref-outer-i", "func run(f: (ref/i32) -> ref{static}/i32, n: i32) -> i32 => 0\nfunc run(f: (ref/i32) -> ref/i32, n: i64) -> i32 => 1\nfunc first<T>(v: ref/T) -> ref/T => v\nfunc host() -> i32\n    return run(first, 1)\npublic func main() => ()\n", "AmbiguousBinding_Kd 5:12")]
    [InlineData("ref-outer-v", "func run(f: (ref/i32) -> ref{static}/i32, n: i32) -> i32 => 0\nfunc run(f: (ref/i32) -> ref/i32, n: i64) -> i32 => 1\nfunc first<T>(v: ref/T) -> ref/T => v\nfunc host() -> i32\n    return run(first, 1@i64)\npublic func main() => ()\n", "")]
    [InlineData("slot-outer-i", "func run(f: (ref/i32) -> ref/i32, n: i32) -> i32 => 0\nfunc run(f: (i32) -> i32, n: i64) -> i32 => 1\nfunc identity<T>(v: T) -> T => v@move\nfunc host() -> i32\n    return run(identity, 1)\npublic func main() => ()\n", "AmbiguousBinding_Kd 5:12")]
    [InlineData("slot-outer-v", "func run(f: (ref/i32) -> ref/i32, n: i32) -> i32 => 0\nfunc run(f: (i32) -> i32, n: i64) -> i32 => 1\nfunc identity<T>(v: T) -> T => v@move\nfunc host() -> i32\n    return run(identity, 1@i64)\npublic func main() => ()\n", "")]
    [InlineData("slot-result-i", "func f<T>(v: ref/i32) -> T => $abort(\"x\")\nfunc f<T>(v: ref/T) -> ref/T => v\nfunc host() -> i32\n    let g: (ref/i32) -> ref/i32 = f\n    return 0\npublic func main() => ()\n", "AmbiguousBinding_Kd 4:35")]
    [InlineData("slot-result-v", "func f<T>(v: ref/i32) -> T => $abort(\"x\")\nfunc f<T>(v: ref/T) -> ref/T => v\nfunc host() -> i32\n    let g: (ref/i64) -> ref/i64 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("slot-arg-i", "func use(f: (ref/i32) -> ref/i32) -> i32 => 0\nfunc identity<T>(v: T) -> T => v@move\nfunc first<T>(v: ref/T) -> ref/T => v\nfunc host() -> i32\n    return use(identity)\npublic func main() => ()\n", "MissingOriginBinding_Kd 5:16")]
    [InlineData("slot-arg-v", "func use(f: (ref/i32) -> ref/i32) -> i32 => 0\nfunc identity<T>(v: T) -> T => v@move\nfunc first<T>(v: ref/T) -> ref/T => v\nfunc host() -> i32\n    return use(first)\npublic func main() => ()\n", "")]
    [InlineData("clause-static-i", "func f(a: ref/i32) -> i32\n    a outlives static\n    return 0\nfunc f<T>(a: ref/T) -> i32 => 1\nfunc host() -> i32\n    let g: (ref/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 6:31")]
    [InlineData("clause-static-v", "func f(a: ref/i32) -> i32\n    a outlives static\n    return 0\nfunc f<T>(a: ref/T) -> i32 => 1\nfunc host() -> i32\n    let g: (ref{static}/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("clause-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f {origin y} (a: ref/i32, b: Inv<ref{y}/i32>) -> i32\n    a outlives y\n    return 0\nfunc f<T>(a: ref/T, b: Inv<ref/T>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref{p}/i32, Inv<ref{q}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 9:51")]
    [InlineData("clause-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f {origin y} (a: ref/i32, b: Inv<ref{y}/i32>) -> i32\n    a outlives y\n    return 0\nfunc f<T>(a: ref/T, b: Inv<ref/T>) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref{p}/i32, Inv<ref{p}/i32>) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("clause-res-i", "func f(a: ref/i32, b: ref/i32) -> ref{b}/i32\n    a outlives b\n    return b\nfunc f<T>(a: ref/T, b: ref/T) -> ref{a}/T => a\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    let g: (ref{p}/i32, ref{q}/i32) -> ref{p}/i32 = f\n    return 0\npublic func main() => ()\n", "UnprovenOriginContract_Kd 6:53")]
    [InlineData("clause-alone-v", "func f(a: ref/i32, b: ref/i32) -> i32\n    a outlives b\n    return 0\nfunc host() -> i32\n    let g: (ref/i32, ref/i32) -> i32 = f\n    return 0\npublic func main() => ()\n", "")]
    public void AReferencesOriginNeverDecidesASelection(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.5, 15.6.1, 8.3 (PLAN G379 (b)): the same reference at an `F`, `ref/F`, a join there or the container's `F` is not erased, so the
    // call's Callable proof judges it: a Constraint record at the argument, as for any other Item there (before, an Origin record at the
    // reference). A slot that would hold a per-call Origin is the reference's own record (slot-F).
    [Theory]
    [InlineData("ref-F-i", "func apply<F is Callable<(ref/i32) -> i32>>(f: F) -> i32\n    return 0\nfunc st<T>(v: ref{static}/T) -> i32 => 0\nfunc host() -> i32\n    return apply(st)\npublic func main() => ()\n", "UnprovenConstraint_Kd 5:18")]
    [InlineData("ref-F-v", "func apply<F is Callable<(ref/i32) -> i32>>(f: F) -> i32\n    return 0\nfunc any<T>(v: ref/T) -> i32 => 0\nfunc host() -> i32\n    return apply(any)\npublic func main() => ()\n", "")]
    [InlineData("slot-F-i", "func apply<F is Callable<(ref/i32) -> i32>>(f: F) -> i32\n    return 0\nfunc idt<T>(v: T) -> i32 => 0\nfunc host() -> i32\n    return apply(idt)\npublic func main() => ()\n", "MissingOriginBinding_Kd 5:18")]
    [InlineData("slot-F-v", "func apply<F is Callable<(ref/i32) -> i32>>(f: F) -> i32\n    return 0\nfunc any<T>(v: ref/T) -> i32 => 0\nfunc host() -> i32\n    return apply(any)\npublic func main() => ()\n", "")]
    [InlineData("tr-F-i", "func apply<F is Callable<(T) -> i32>, T>(f: F, x: T) -> i32\n    return 0\nfunc st<T>(v: ref{static}/T) -> i32 => 0\nfunc host() -> i32\n    let n: i32 = 1\n    return apply(st, n@ref)\npublic func main() => ()\n", "UnprovenConstraint_Kd 6:18")]
    [InlineData("tr-F-v", "func apply<F is Callable<(T) -> i32>, T>(f: F, x: T) -> i32\n    return 0\nfunc any<T>(v: ref/T) -> i32 => 0\nfunc host() -> i32\n    let n: i32 = 1\n    return apply(any, n@ref)\npublic func main() => ()\n", "")]
    [InlineData("tr-refF-i", "func apply<F is Callable<(T) -> i32>, T>(f: ref/F, x: T) -> i32\n    return 0\nfunc st<T>(v: ref{static}/T) -> i32 => 0\nfunc host() -> i32\n    let n: i32 = 1\n    return apply(st, n@ref)\npublic func main() => ()\n", "UnprovenConstraint_Kd 6:18")]
    [InlineData("tr-refF-v", "func apply<F is Callable<(T) -> i32>, T>(f: ref/F, x: T) -> i32\n    return 0\nfunc any<T>(v: ref/T) -> i32 => 0\nfunc host() -> i32\n    let n: i32 = 1\n    return apply(any, n@ref)\npublic func main() => ()\n", "")]
    [InlineData("tr-p-i", "func apply<F is Callable<(T) -> i32>, T>(f: F, x: T) -> i32\n    return 0\nfunc st<T>(v: ref{static}/T) -> i32 => 0\nfunc host(p: ref/i32) -> i32\n    return apply(st, p)\npublic func main() => ()\n", "UnprovenConstraint_Kd 5:18")]
    [InlineData("tr-join-i", "func apply<F is Callable<(T) -> i32>, T>(f: F, x: T) -> i32\n    return 0\nfunc st<T>(v: ref{static}/T) -> i32 => 0\nfunc host(c: bool) -> i32\n    let n: i32 = 1\n    return apply(if c => st else => st, n@ref)\npublic func main() => ()\n", "UnprovenConstraint_Kd 6:18")]
    [InlineData("tr-join-v", "func apply<F is Callable<(T) -> i32>, T>(f: F, x: T) -> i32\n    return 0\nfunc any<T>(v: ref/T) -> i32 => 0\nfunc host(c: bool) -> i32\n    let n: i32 = 1\n    return apply(if c => any else => any, n@ref)\npublic func main() => ()\n", "")]
    [InlineData("tr-box-i", "struct Box<F is Callable<(T) -> i32>, T>\n    public let x: T\n    public init(f: F, x: T) => self.x = x@move\nfunc st<T>(v: ref{static}/T) -> i32 => 0\nfunc host() -> i32\n    let n: i32 = 1\n    let k = Box.init(st, n@ref)\n    return 0\npublic func main() => ()\n", "UnprovenConstraint_Kd 7:22")]
    [InlineData("tr-box-v", "struct Box<F is Callable<(T) -> i32>, T>\n    public let x: T\n    public init(f: F, x: T) => self.x = x@move\nfunc any<T>(v: ref/T) -> i32 => 0\nfunc host() -> i32\n    let n: i32 = 1\n    let k = Box.init(any, n@ref)\n    return 0\npublic func main() => ()\n", "")]
    public void AReferencesOriginAtACallableParameterIsTheCallsProof(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.5.1, 10.5.3, 10.8, 15.6.1 (PLAN G379 (b)): parts of S that one slot takes agree in structure alone, so an outer candidate stands
    // where the reference fits it so, at a closed S (outer-inv) and at one with an open result (open-*). Before, outer-inv-i and open-tup-i were
    // accepted with the second `run`. open-not, open-mix: a Constraint that asks the Origins of S's closed
    // parts alone, `T is not Owned`, drops no outer candidate, whatever they are (the owner's O-1242 (A)): ambiguous. u2g-v: the valid twin of AClosuresOwnCheckWaitsForTheSolve's u2g.
    [Theory]
    [InlineData("u2g-v", "func use(f: (ref/i32) -> ref{static}/i32) -> i32 => 0\nfunc st<T is Owned>(v: ref/T) -> ref{static}/T\n    return $abort(\"x\")\nfunc host() -> i32\n    return use(st)\npublic func main() => ()\n", "")]
    [InlineData("outer-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc run {origin j, origin k} (f: (Inv<ref{j}/i32>, Inv<ref{k}/i32>) -> i32, x: ref{j}/i32, y: ref{k}/i32, r: i32, n: i32) -> i32 => 0\nfunc run(f: (i32, i32) -> i32, x: ref/i32, y: ref/i32, r: i32, n: i64) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, p, q, 1, 1)\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    [InlineData("open-inv-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc run<R> {origin j, origin k} (f: (Inv<ref{j}/i32>, Inv<ref{k}/i32>) -> R, x: ref{j}/i32, y: ref{k}/i32, r: R, n: i32) -> i32 => 0\nfunc run(f: (i32, i32) -> i32, x: ref/i32, y: ref/i32, r: i32, n: i64) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, p, q, 1, 1)\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    [InlineData("open-inv-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<ref/T>, b: Inv<ref/U>) -> i32 => 0\nfunc run<R> {origin j, origin k} (f: (Inv<ref{j}/i32>, Inv<ref{k}/i32>) -> R, x: ref{j}/i32, y: ref{k}/i32, r: R, n: i32) -> i32 => 0\nfunc run(f: (i32, i32) -> i32, x: ref/i32, y: ref/i32, r: i32, n: i64) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, p, q, 1, 1)\npublic func main() => ()\n", "")]
    [InlineData("open-tup-i", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T>(a: T, b: T) -> i32 => 0\nfunc run<R> {origin j, origin k} (f: ((Inv<ref{j}/i32>, Inv<ref{k}/i32>) -> R, i32), x: ref{j}/i32, y: ref{k}/i32, r: R, n: i32) -> i32 => 0\nfunc run(f: ((i32, i32) -> i32, i32), x: ref/i32, y: ref/i32, r: i32, n: i64) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run((f, 1), p, q, 1, 1)\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    [InlineData("open-tup-v", "struct Inv<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T, U>(a: Inv<ref/T>, b: Inv<ref/U>) -> i32 => 0\nfunc run<R> {origin j, origin k} (f: ((Inv<ref{j}/i32>, Inv<ref{k}/i32>) -> R, i32), x: ref{j}/i32, y: ref{k}/i32, r: R, n: i32) -> i32 => 0\nfunc run(f: ((i32, i32) -> i32, i32), x: ref/i32, y: ref/i32, r: i32, n: i64) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run((f, 1), p, q, 1, 1)\npublic func main() => ()\n", "")]
    [InlineData("open-outer-i", "func identity<T>(v: T) -> T => v@move\nfunc run<R>(f: (ref/i32) -> R, r: R, n: i32) -> i32 => 0\nfunc run(f: (i32) -> i32, r: i32, n: i64) -> i32 => 1\nfunc host() -> i32\n    return run(identity, 1, 1)\npublic func main() => ()\n", "AmbiguousBinding_Kd 5:12")]
    [InlineData("open-outer-v", "func identity(v: ref/i32) -> i32 => v\nfunc run<R>(f: (ref/i32) -> R, r: R, n: i32) -> i32 => 0\nfunc run(f: (i32) -> i32, r: i32, n: i64) -> i32 => 1\nfunc host() -> i32\n    return run(identity, 1, 1)\npublic func main() => ()\n", "")]
    [InlineData("open-not-v", "struct W<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T is not Owned>(a: T, b: T, c: i32) -> i32\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, 1, p, q)\nfunc run<R>(h: (W<ref{static}/i32>, W<ref{p}/i32>, R) -> i32, x: R, p: ref/i32, q: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32, q: ref/i32) -> i32 => 1\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    [InlineData("open-not-i", "struct W<T>\n    public let g: Option<(T) -> i32>\n    public init() => self.g = .None\nfunc f<T is not Owned>(a: T, b: T, c: i32) -> i32\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, 1, p, q)\nfunc run<R>(h: (W<ref{p}/i32>, W<ref{p}/i32>, R) -> i32, x: R, p: ref/i32, q: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32, q: ref/i32) -> i32 => 1\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    [InlineData("open-mix-i", "struct W<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T is not Owned>(a: W<T>, b: W<T>, c: W<i32>) -> i32\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, 1, p, q)\nfunc run<R>(h: (W<(i32, ref{static}/i32)>, W<(R, ref{p}/i32)>, W<i32>) -> i32, x: R, p: ref/i32, q: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32, q: ref/i32) -> i32 => 1\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    [InlineData("open-mix-sw-i", "struct W<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T is not Owned>(a: W<T>, b: W<T>, c: W<i32>) -> i32\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, 1, p, q)\nfunc run<R>(h: (W<(R, ref{p}/i32)>, W<(i32, ref{static}/i32)>, W<i32>) -> i32, x: R, p: ref/i32, q: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32, q: ref/i32) -> i32 => 1\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    [InlineData("open-mix-v", "struct W<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T is not Owned>(a: W<T>, b: W<T>, c: W<i32>) -> i32\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32, q: ref/i32) -> i32\n    return run(f, 1, p, q)\nfunc run<R>(h: (W<(i32, ref{static}/i32)>, W<(R, ref{static}/i32)>, W<i32>) -> i32, x: R, p: ref/i32, q: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32, q: ref/i32) -> i32 => 1\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    [InlineData("open-mix3-i", "struct W<T>\n    public let g: Option<(T) -> T>\n    public init() => self.g = .None\nfunc f<T is not Owned>(a: W<T>, b: W<T>, c: W<T>) -> i32\n    return 0\nfunc f(a: i32) -> i32 => 1\nfunc host(p: ref/i32) -> i32\n    return run(f, 1, p)\nfunc run<R>(h: (W<(R, ref{static}/i32)>, W<(R, ref{p}/i32)>, W<(i32, ref{static}/i32)>) -> i32, x: R, p: ref/i32) -> i32 => 0\nfunc run(h: (i32) -> i32, x: i32, p: ref/i32) -> i32 => 1\npublic func main() => ()\n", "AmbiguousBinding_Kd 8:12")]
    public void PartsOfOneSlotDropNoOuterCandidate(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    // SPEC 10.1, 10.8, 15.3.6, 15.6.1 (PLAN G379 (b)): a Callable proof that fails by a slot's per-call Origin alone is Unknown, so its candidate
    // applies: a lone one is refused after selection, at the call (callable-i), and beside another it leaves the call ambiguous
    // (callable-two-i). Every row answered so before.
    [Theory]
    [InlineData("callable-i", "func take<T, F is Callable<(ref/i32) -> T>>(f: F) -> i32\n    return 0\nfunc pick(n: ref/i32) -> ref/i32 => n\nfunc host() -> i32\n    return take(pick)\npublic func main() => ()\n", "MissingOriginBinding_Kd 5:12")]
    [InlineData("callable-v", "func take<T, F is Callable<(ref/i32) -> T>>(f: F) -> i32\n    return 0\nfunc pick(n: ref/i32) -> i32 => 0\nfunc host() -> i32\n    return take(pick)\npublic func main() => ()\n", "")]
    [InlineData("callable-two-i", "func take<T, F is Callable<(ref/i32) -> T>>(f: F, n: i32) -> i32\n    return 0\nfunc take<F is Callable<(ref/i32) -> ref/i32>>(f: F, n: i64) -> i32\n    return 1\nfunc pick(n: ref/i32) -> ref/i32 => n\nfunc host() -> i32\n    return take(pick, 1)\npublic func main() => ()\n", "AmbiguousBinding_Kd 7:12")]
    [InlineData("callable-two-v", "func take<T, F is Callable<(ref/i32) -> T>>(f: F, n: i32) -> i32\n    return 0\nfunc take<F is Callable<(ref/i32) -> ref/i32>>(f: F, n: i64) -> i32\n    return 1\nfunc pick(n: ref/i32) -> ref/i32 => n\nfunc host() -> i32\n    return take(pick, 1@i64)\npublic func main() => ()\n", "")]
    public void APerCallOriginOfASlotDropsNoCallableCandidate(string id, string program, string records)
        => Assert.Equal((id, records), (id, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program).Select(static x => string.Join(' ', x.Split(' ').Take(2))))));

    private const string HoldStruct = "struct Hold<T, U>\n    public let f: (T) -> U\n    public init(f: (T) -> U) => self.f = f@move\nfunc hold<T, U>(f: (T) -> U) -> Hold<T, U> => Hold<T, U>.init(f@move)\n";

    // SPEC 8.10, 15.3.4, 15.3.7: the signature in `Callable` has the Origins that its inputs omit, as a Function Type has; a function that fixes or ties one of
    // them does not satisfy it. A result over such an Origin of a held function keeps the argument's Loan (15.6).
    [Theory]
    [InlineData("key-v", "struct Named {origin n}\n    public let name: ref{n}/string\n    public init(name: ref{n}/string) => self.name = name\nfunc first<T, F is Callable<(ref/T) -> i32>>(data: ref/Array<T>, key: F) -> i32\n    return key(data[0]@ref)\nfunc go(list: ref/Array<Named>) -> i32 => first(list, func [] (x: ref/Named) => 4)\n", "")]
    [InlineData("premise-v", "func inner {origin b} (x: ref/ref{b}/i32) -> ref{b}/i32 => x@follow\nfunc peek(x: ref/(ref/i32), get: (ref/(ref/i32)) -> ref/i32) -> i32 => get(x)@follow\nfunc go(r: ref/i32) -> i32 => peek(r@ref, inner)\n", "")]
    [InlineData("fixed-i", "func run<F is Callable<(Option<ref/i32>) -> i32>>(use: F) -> i32\n    let one: i32 = 1\n    return use(.Some(one@ref))\nfunc go(p: ref/i32) -> i32\n    let f = func [] (o: Option<ref{p}/i32>) -> i32 => 0\n    return run(f@move)\n", "UnprovenConstraint_Kd: return run(f@move)")]
    [InlineData("tied-i", "func put {origin k} (list: uniq/Array<ref{k}/i32>, item: ref{k}/i32) => list.append(item)\nfunc addLocal<F is Callable<(uniq/Array<ref/i32>, ref/i32) -> ()>>(list: uniq/Array<ref/i32>, add: F)\n    let one: i32 = 1\n    add(list, one@ref)\nfunc go(kept: uniq/Array<ref/i32>) => addLocal(kept, put)\n", "UnprovenConstraint_Kd: func go(kept: uniq/Array<ref/i32>) => addLocal(kept, put)")]
    [InlineData("held-i", HoldStruct + "func go() -> i32\n    let n: i32 = 7\n    let m: i32 = 8\n    var v = n@ref\n    let h = hold(func [] (p: ref/ref/i32) -> ref/ref/i32 => p)\n    let z = h.f(v@ref)\n    v = m@ref\n    return z@follow@follow\n", "ComparisonLoanConflict_Kd: v = m@ref")]
    public void ACallablesInputOmitsAnOriginOfItsOwn(string name, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(name, program + Main, records);

    // SPEC 10.8, 15.6: a header's result over the callee's Origin and over a written Origin below a per-call one ends its Loan with its use.
    [Fact]
    public void AHeadersResultEndsItsLoanWithItsUse()
    {
        const string Source = """
            func first<B> {origin o} (f: (ref{o}/i32) -> B, x: ref{o}/i32) -> B => f(x)
            func pass<T, B>(f: (ref/T) -> B, x: ref/T) -> B => f(x)
            func under {origin s} (a: ref{s}/i32, b: ref{s}/i32) -> i32
                var v = a
                let z = pass(func [] (n: ref/ref{s}/i32) -> ref{s}/i32 => n@follow, v@ref)
                v = b
                return z@follow
            public func main()
                var m: Array<i32> = [7, 8]
                let r = first(func [] (n: ref/i32) -> ref/i32 => n, m[0]@ref)@follow
                m = [1, 2]
                Console.writeLine("\(r) \(under(m[0]@ref, m[1]@ref))")
            """;
        ScalarEmissionTest.EmitFixture("CallableOriginForwardHeader", Source, "7 1\n");
    }

    // SPEC 10.7: a per-call implementation fits a required input written over a fixed Origin by instantiating its call-time Origin.
    [Fact]
    public void APerCallImplementationFitsAFixedInput()
        => ScalarEmissionTest.EmitFixture("CallableInstanceFixedInput", "func use(x: ref/i32) -> i32\n    let c = func (n: ref/i32) => n@follow\n    let g: (ref{x}/i32) -> i32 = c\n    return g(x)\nlet a: i32 = 3\nrequire use(a@ref) == 3 else => $abort(\"fixed input\")", string.Empty);

    // SPEC 8.10, 10.7, 15.3.7: a Callable premise on F gives each condition that a callable of its signature satisfies: a result at a shorter Origin, an input at a longer one, a stronger receiver;
    // its negation denies each that would satisfy it. Fail-before: only the premise itself was read, so the valid ones were refused too (UnprovenConstraint_Kd).
    [Theory]
    [InlineData("a call", "Callable<() -> ref{x}/i32>", "return need(f, y)")]
    [InlineData("a written Type", "Callable<() -> ref{x}/i32>", "let none: Option<Maker<F>{y}> = .None")]
    [InlineData("an input", "Callable<(ref{y}/i32) -> ()>", "feed(f, x)")]
    [InlineData("a denied one", "not Callable<() -> ref{y}/i32>", "deny(f, x)")]
    public void APremiseGivesEachSignatureThatItsOwnFits(string asks, string premise, string use)
    {
        CompilationTestHelper.AssertRecordsAtLines(asks, Generic(premise, "x outlives y", use), string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(asks, Generic(premise, "y outlives x", use), "UnprovenConstraint_Kd: " + use);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("owner, ", "UnprovenConstraint_Kd: return need(f, x)")]
    public void APremiseServesAStrongerReceiverAlone(string receiver, string record)
        => CompilationTestHelper.AssertRecordsAtLines(receiver, Generic("Callable<" + receiver + "() -> ref{x}/i32>", "x outlives y", "return need(f, x)"), record);

    // SPEC 15.6.1, 15.6.5, 8.10: a comparison made in a body leaves to it each relation with an end that is a region, of that body or of one around it, or the Origin of a Borrow that the body formed, whoever states the
    // callable: a premise as a function's own Type. The relation is judged with the body's others: a chain that ends at a Borrow of the body holds, one from it to an Origin of the signature does not.
    [Theory]
    [InlineData("a maker lent a number of the body", "() -> ref{a}/i32", "let m = Maker.init(f, near@ref)", "")]
    [InlineData("its number given out", "() -> ref{a}/i32", "let m = Maker.init(f, near@ref)\n    if near > 2 => return m.last", "UnsatisfiedOriginRelation_Kd: if near > 2 => return m.last")]
    [InlineData("a maker over a function's Type", "() -> i32", "let m = Maker.init(h@move, near@ref)", "")]
    [InlineData("a number of the body fed", "(ref{a}/i32) -> ()", "feed(f@ref, near@ref)", "UnprovenConstraint_Kd: feed(f@ref, near@ref)")]
    [InlineData("a variable of two numbers", "(ref{a}/i32) -> ()", "var r = x\n    feed(f@ref, r)\n    r = x", "")]
    [InlineData("one of them of the body", "(ref{a}/i32) -> ()", "var r = x\n    feed(f@ref, r)\n    r = near@ref", "UnsatisfiedOriginRelation_Kd: feed(f@ref, r)")]
    [InlineData("a variable around a Closure", "(ref{a}/i32) -> ()", "var r = x\n    let g = func [f, r] () -> () => feed(f@ref, r)\n    g()", "")]
    [InlineData("around it, one number of the body", "(ref{a}/i32) -> ()", "var r = x\n    r = near@ref\n    let g = func [f, r] () -> () => feed(f@ref, r)\n    g()", "UnprovenOriginRelation_Kd: let g = func [f, r] () -> () => feed(f@ref, r)")]
    [InlineData("a Type at the variable's Origin", "() -> i32", "var r = x\n    let g = func [r] () -> ()\n        let e: (ref{a}/i32) -> () = func [] (y: ref{a}/i32) -> () => ()\n        Eater<(ref{a}/i32) -> ()>{r}.give(e@ref, r)\n    g()", "")]
    [InlineData("a number that came back", "(ref/i32) -> ref/i32", "let two = 2\n    let r = either(f@ref, near@ref, two@ref)\n    near = 9", "")]
    [InlineData("written before it is read", "(ref/i32) -> ref/i32", "let two = 2\n    let r = either(f@ref, near@ref, two@ref)\n    near = 9\n    let s = r@follow", "ComparisonLoanConflict_Kd: near = 9")]
    public void AComparisonLeavesTheBodyItsOwnRelations(string does, string signature, string body, string records)
        => CompilationTestHelper.AssertRecordsAtLines(does, Lending("Callable<" + signature + ">", body), records);

    // SPEC 8.10: a result cannot borrow the hidden callable receiver, which each call chooses, so no relation of the body gives it, whatever the other end is there.
    [Theory]
    [InlineData("let m = Maker.init(c, near@ref)")]
    [InlineData("let m = Maker.init(c, r)")]
    public void ANumberOfTheEnvironmentIsLeftToNoBody(string use)
        => CompilationTestHelper.AssertRecordsAtLines(use, Lending("Copy", "var r = x\n    let own = 5\n    let c = func [own] () => own@ref\n    " + use), "UnprovenConstraint_Kd: " + use);

    // SPEC 8.10, 15.4.4 (PLAN G4441, harm): nor does an Origin that an initializer leaves open take it as its bound, which takes a number from outside. Fail-before: accepted, and a number that had gone was read.
    [Theory]
    [InlineData("of(c@ref)")]
    [InlineData("beside(c@ref, r)")]
    public void AnOpenOriginTakesNoNumberOfTheEnvironment(string call)
    {
        var use = "let k = Keep<ref/i32>." + call;
        CompilationTestHelper.AssertRecordsAtLines(call, Lending("Copy", "let r = x\n    let own = 5\n    let c = func [own] () => own@ref\n    " + use), "UnprovenConstraint_Kd: " + use);
        CompilationTestHelper.AssertRecordsAtLines(call, Lending("Copy", "let r = x\n    let c = func [x] () -> ref{a}/i32 => x\n    " + use), string.Empty);
    }

    // SPEC 8.10: what is left to the body is compared at a receiver that serves alone.
    [Theory]
    [InlineData("ref, ", "")]
    [InlineData("owner, ", "UnprovenConstraint_Kd: let m = Maker.init(f, near@ref)")]
    public void OnlyAReceiverThatServesLeavesTheBodyARow(string receiver, string records)
        => CompilationTestHelper.AssertRecordsAtLines(receiver, Lending("Callable<" + receiver + "() -> ref{a}/i32>", "let m = Maker.init(f, near@ref)"), records);

    // SPEC 15.6.4: what f may keep is what the premise lets it keep, by whatever condition it is handed on.
    [Fact]
    public void AFunctionHandedOnKeepsWhatItsPremiseLetsItKeep()
    {
        var program = Generic("Callable<uniq, (ref{y}/i32) -> ()>", "x outlives y", "feed(f, p@follow@ref)\n    p@follow = 5").Replace("y: ref", "p: uniq/i32, y: ref", StringComparison.Ordinal).Replace("x outlives y", "p outlives y", StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines("written behind it", program, "ComparisonLoanConflict_Kd: p@follow = 5");
        CompilationTestHelper.AssertRecordsAtLines("no more written", program.Replace("    p@follow = 5\n", string.Empty, StringComparison.Ordinal), string.Empty);
    }

    // SPEC 15.6.4, 15.6.5: so it may where a callback of the body hands it on, at any depth and through what the callback has: a relation that a nested body forms belongs to the Type of its callable.
    [Theory]
    [InlineData("by a helper", "tell(h, r)")]
    [InlineData("from a variable of the callback", "var t = r\n            tell(h, t)\n            t = r")]
    [InlineData("by a callback in it, from a variable of its own", "let s = r\n            let k = h@follow@uniq\n            var e = func [k@move, s] () -> () => tell(k, s)\n            e()")]
    [InlineData("by a callback in it, from a note", "let s = Note.init(r)\n            let k = h@follow@uniq\n            var e = func [k@move, s@move] () -> () => tell(k, s.text)\n            e()")]
    [InlineData("by a callback in it, by a teller that holds the function", "var t = Teller.init(h@follow@uniq)\n            var e = func [t@uniq, r] () -> () => t@follow.say(r)\n            e()")]
    public void AFunctionHandedOnInACallbackKeepsWhatItsPremiseLetsItKeep(string how, string callback)
    {
        const string Write = "    x@follow = [\"third\"]\n";
        CompilationTestHelper.AssertRecordsAtLines(how + ", then the list replaced", Walk(string.Empty, Write), "ComparisonLoanConflict_Kd: x@follow = [\"third\"]");
        CompilationTestHelper.AssertRecordsAtLines(how + ", the list replaced before", Walk(Write, string.Empty), string.Empty);

        string Walk(string before, string after)
            => "struct Note {origin n}\n    public let text: ref{n}/string\n    public init(text: ref{n}/string) => self.text = text\n" +
                "struct Teller<F is Callable<uniq, (ref{s}/string) -> ()>> {origin s, origin t}\n    let f: uniq{t}/F\n    public init(f: uniq{t}/F) => self.f = f@move\n" +
                "    public func say(self: uniq/Self, v: ref{s}/string) => self.f@follow(v)\n" +
                "func tell<F is Callable<uniq, (ref{r}/string) -> ()>>(f: uniq/F, r: ref/string) -> () => f(r)\n" +
                "func walk<F is Callable<uniq, (ref{a}/string) -> ()>> {origin a} (f: uniq/F, x0: ref{a}/string, x: uniq{a}/Array<string>) -> ()\n" + before +
                "    var r = x0\n    r = x@follow[0]@ref\n    do\n        let h = f@follow@uniq\n        var g = func [h@move, r] () -> ()\n            " + callback + "\n        g()\n" + after +
                "public func main() => ()\n";
    }

    // SPEC 15.6.4, 15.6.5 (PLAN G4442, harm): so it may of what came through two projections, one behind the other. Fail-before: accepted, and the text that had gone was read.
    [Fact]
    public void AFunctionHandedOnInACallbackKeepsWhatTwoProjectionsGave()
    {
        const string Write = "    z@follow = v@move\n";
        CompilationTestHelper.AssertRecordsAtLines("the guest given anew behind it", Show(string.Empty, Write), "ComparisonLoanConflict_Kd: z@follow = v@move");
        CompilationTestHelper.AssertRecordsAtLines("the guest given anew before", Show(Write, string.Empty), string.Empty);

        static string Show(string before, string after)
            => "contract Lender\n    associate Lent{origin o} for ref{o}/Self\n    func lend(self: ref/Self) -> Self.Lent{self}\n" +
                "contract Viewer\n    associate View{origin o}\n    func view(self: ref/Self, x: ref/string) -> Self.View{x}\n" +
                "func near<s/W>(m: s/W, b: i32) -> ref/string => $abort(\"none\")\nspecialize func near<ref/string>(m: ref/string, b: i32) -> ref/string => m\n" +
                "func tell<F is Callable<uniq, (ref{r}/string) -> ()>>(f: uniq/F, r: ref/string) -> () => f(r)\n" +
                "func walk<T is Viewer and Owned, U is Lender and Owned, F is Callable<uniq, (ref{z}/string) -> ()>>(f: uniq/F, t: ref{z}/T, z: uniq/U, v: U) -> ()\n" + before +
                "    let k = near(z@follow@ref.lend(), 5)\n    let r = near(t.view(k), 5)\n    do\n        let h = f@follow@uniq\n        var g = func [h@move, r] () -> () => tell(h, r)\n        g()\n" + after +
                "public func main() => ()\n";
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmForwardingDoesNotAllocate()
    {
        const string Source = "func invoke(f: (ref/i32) -> i32, value: ref/i32) -> i32 => f(value)\n" +
            "let callback = func (value: ref/i32) -> i32 => value\n" +
            "let f: (ref/i32) -> i32 = callback\nlet value = 42\ninvoke(f@move, value@ref)";
        var c = MinimalEmissionTest.Analyze(Source);
        var valid = true;
        var allocated = AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, allocated);
    }

    private static string Lending(string premise, string body)
        => "struct Maker<F is Callable<() -> ref{a}/i32>> {origin a}\n    public let make: F\n    public let last: ref{a}/i32\n" +
            "    public init(make: F, last: ref{a}/i32)\n        self.make = make@move\n        self.last = last\n" +
            "struct Eater<F is Callable<(ref{a}/i32) -> ()>> {origin a}\n    public func give(f: ref/F, r: ref{a}/i32) -> () => f(r)\n" +
            "func feed<F is Callable<(ref{r}/i32) -> ()>>(f: ref/F, r: ref/i32) -> ()\n    f(r)\n" +
            "struct Keep<T>\n    public let item: T\n    public init(item: T) => self.item = item@move\n    public func of<F is Callable<() -> T>>(f: ref/F) -> Keep<T> => Keep<T>.init(f())\n" +
            "    public func beside<F is Callable<() -> T>>(f: ref/F, last: T) -> Keep<T> => Keep<T>.init(f())\n" +
            "func either<F is Callable<(ref{x}/i32) -> ref{y}/i32>>(f: ref/F, x: ref/i32, y: ref/i32) -> ref{y}/i32\n    return if y@follow > 3 => y else => f(x)\n" +
            $"func work<F is Copy and {premise}> {{origin a}} (f: F, h: () -> ref{{a}}/i32, x: ref{{a}}/i32) -> ref{{a}}/i32\n    var near = 3\n    {body}\n    return x\npublic func main() => ()\n";

    private static string Generic(string premise, string relation, string use)
        => "struct Maker<F is Callable<() -> ref{a}/i32>> {origin a}\n    public let make: F\n    public init(make: F) => self.make = make@move\n" +
            "func need<F is Callable<uniq, () -> ref{x}/i32>>(f: uniq/F, x: ref/i32) -> i32\n    return f()@follow\n" +
            "func feed<F is Callable<uniq, (ref{x}/i32) -> ()>>(f: uniq/F, x: ref/i32) -> ()\n    f(x)\n" +
            "func deny<F is not Callable<() -> ref{x}/i32>>(f: uniq/F, x: ref/i32) -> ()\n    ()\n" +
            $"func pick<F is {premise}>(f: uniq/F, x: ref/i32, y: ref/i32) -> i32\n    {relation}\n    {use}\n{(use.StartsWith("return", StringComparison.Ordinal) ? string.Empty : "    return 1\n")}public func main() => ()\n";
}
