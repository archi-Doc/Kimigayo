// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

// SPEC 7.7.1, 14.9: anonymous functions, with an indented or a single-item body, share result-source inference, including
// unreachable returns and structural end Unit. A call of a captured value or of a parameter supplies the callee's result, never the
// callee's own Type (PLAN G2046: CapturedCall to ParameterCall).
public sealed class BlockClosureInferenceTest
{
    [Theory]
    [InlineData("Returns", "let f = func [] (flag: bool)\n    if flag => return 1\n    return 2\nrequire f(true) == 1 and f(false) == 2 else => $abort(\"returns\")")]
    [InlineData("WideFirst", "let f = func [] (flag: bool, n: i64)\n    if flag => return n\n    return 1\nrequire f(false, 5000000000) == 1 else => $abort(\"wide\")")]
    [InlineData("WideLast", "let f = func [] (flag: bool, n: i64)\n    if flag => return 1\n    return n\nrequire f(false, 5000000000) == 5000000000 else => $abort(\"wide\")")]
    [InlineData("LocalEvidence", "let f = func [] (flag: bool)\n    if flag => return 1\n    let n: i64 = 5000000000\n    return n\nrequire f(false) == 5000000000 else => $abort(\"local\")")]
    [InlineData("InferredLocalEvidence", "func wide() -> i64 => 5000000000\nlet f = func [] (flag: bool)\n    if flag => return 1\n    let n = wide()\n    return n\nrequire f(false) == 5000000000 else => $abort(\"local\")")]
    [InlineData("DiscardedTail", "let f = func [] ()\n    7\nf()")]
    [InlineData("NestedBoundary", "let f = func [] ()\n    func inner() -> string => \"s\"\n    let g = func [] ()\n        return \"nested\"\n    _ = inner()\n    _ = g()\n    return 3\nrequire f() == 3 else => $abort(\"boundary\")")]
    [InlineData("Owned", "let text = \"owned\"\nlet f = func [text@move] ()\n    return text@move\nlet result = f@move()\nrequire result == \"owned\" else => $abort(\"owned\")")]
    [InlineData("InputBorrow", "let f = func [] (value: ref/i32)\n    return value\nlet n: i32 = 7\nrequire f(n@ref)@follow == 7 else => $abort(\"borrow\")")]
    [InlineData("InputCallBorrow", "func first(value: ref/i32) -> ref/i32 => value\nlet f = func [] (value: ref/i32)\n    return first(value)\nlet n: i32 = 7\nrequire f(n@ref)@follow == 7 else => $abort(\"borrow call\")")]
    [InlineData("CallReadEvidence", "func first(value: ref/i64) -> ref/i64 => value\nlet f = func [] (flag: bool, value: ref/i64)\n    if flag => return 1\n    return first(value)\nlet n: i64 = 5000000000\nrequire f(false, n@ref) == 5000000000 else => $abort(\"read evidence\")")]
    [InlineData("MeetBorrow", "let f = func [] (a: ref/i32, b: ref/i32, flag: bool)\n    if flag => return a\n    return b\nlet a: i32 = 4\nlet b: i32 = 7\nrequire f(a@ref, b@ref, false)@follow == 7 else => $abort(\"meet\")")]
    [InlineData("FixedBorrow", "let n: i32 = 7\nlet r = n@ref\nlet f = func [r] ()\n    return r\nrequire f()@follow == 7 else => $abort(\"fixed\")")]
    [InlineData("Erased", "let f = func [] (n: i32)\n    return n + 1\nlet g: (i32) -> i32 = f\nrequire g(4) == 5 else => $abort(\"erased\")")]
    [InlineData("UnreachableConsistent", "let f = func [] ()\n    return 1\n    return 2\nrequire f() == 1 else => $abort(\"unreachable\")")]
    [InlineData("GenericContext", "func apply<F, T>(f: ref/F) -> T\n    F is Callable<() -> T>\n    return f()\nlet f = func [] ()\n    return 7\nrequire apply(f) == 7 else => $abort(\"generic\")")]
    [InlineData("Selection", "let f = func [] (flag: bool, n: i64)\n    return if flag => 1 else => n\nrequire f(false, 5000000000) == 5000000000 else => $abort(\"selection\")")]
    [InlineData("Try", "func wrap(n: i32) -> i32? => .Some(n)\nlet f = func [] (value: i32?)\n    let n = try value\n    return wrap(n + 1)\nmatch f(.Some(4))\n    .Some(let n) => require n == 5 else => $abort(\"try\")\n    .None => $abort(\"none\")\nmatch f(.None)\n    .None => ()\n    .Some(let n) => $abort(\"failure\")")]
    [InlineData("TryQualifiedResult", "let f = func [] (value: i32?)\n    let n = try value\n    return Option<i32>.Some(n + 1)\nmatch f(.Some(4))\n    .Some(let n) => require n == 5 else => $abort(\"try\")\n    .None => $abort(\"none\")\nmatch f(.None)\n    .None => ()\n    .Some(let n) => $abort(\"failure\")")]
    [InlineData("NestedTransfers", "let f = func [] (flag: bool)\n    let n = label done: do\n        if flag => exit to done 2\n        exit to done 3\n    defer => ()\n    return n\nrequire f(true) == 2 else => $abort(\"transfers\")")]
    [InlineData("LengthItemResult", "func keep<length N>(a: [N of i32]) -> [N of i32] => a\nlet factory = func [] ()\n    return keep<2>\nlet f = factory()\nrequire f([4, 7])[1] == 7 else => $abort(\"item\")")]
    [InlineData("EmptyArray", "let f = func [] (flag: bool, a: [0 of i32])\n    if flag => return []\n    return a\nlet empty: [0 of i32] = []\nrequire f(true, empty).length == 0 else => $abort(\"array\")")]
    [InlineData("ExpressionReturn", "let f = func [] (flag: bool, n: i64) => if flag => n else => (return 1)\nrequire f(true, 5000000000) == 5000000000 and f(false, 5000000000) == 1 else => $abort(\"expression\")")]
    [InlineData("ExpressionReturnOnly", "let f = func [] () => (return 1)\nrequire f() == 1 else => $abort(\"return\")")]
    [InlineData("ExpressionTry", "let f = func [] (value: i32?) => Option<i32>.Some((try value) + 1)\nmatch f(.Some(4))\n    .Some(let n) => require n == 5 else => $abort(\"try\")\n    .None => $abort(\"none\")\nmatch f(.None)\n    .None => ()\n    .Some(let n) => $abort(\"failure\")")]
    [InlineData("CapturedCall", "let n: i32 = 4\nlet d = func [n] () => n\nlet g = func [d] () => d()\nlet h = func [g@move] () => g()\nrequire h() == 4 else => $abort(\"captured\")")]
    [InlineData("CapturedCallReturned", "let n: i32 = 4\nlet d = func [n] (x: i32) => n + x\nlet g = func [d] (x: i32)\n    return d(x)\nrequire g(3) == 7 else => $abort(\"captured\")")]
    [InlineData("CapturedCallBesideLiteral", "let n: i64 = 5000000000\nlet d = func [n] () => n\nlet g = func [d] (flag: bool) => if flag => d() else => 1\nrequire g(true) == 5000000000 and g(false) == 1 else => $abort(\"captured\")")]
    [InlineData("ParameterCall", "func pick<F>(f: F, flag: bool) -> i32\n    F is Callable<() -> i32>\n    func inner(k: F, flag: bool) -> i32\n        let r = if flag => k() else => 2\n        return r\n    return inner(f@move, flag)\nlet d = func [] () => 7\nrequire pick(d, true) == 7 and pick(d, false) == 2 else => $abort(\"parameter\")")]
    public void AnonymousBlocksInferAndExecuteTheirResult(string name, string source)
        => ScalarEmissionTest.EmitFixture("BlockClosureInference" + name, source, string.Empty);

    // SPEC 14.9.2, 23.1.2 (PLAN G274, R7-P1): a return whose operand fails to bind supplies no result Type, so the result comes from the
    // other returns and the failure is the program's one record; no later phase reports an Internal record at the other return. failsrc is
    // the 2c-5 probe; failsrc-v its value twin. Both hold on dev 43fc18f6c (G274's symptom no longer occurs): guard rows for R7-P8.
    [Theory]
    [InlineData("guard", "failsrc", "func inspect(value: ref/i32) => ()\nfunc k() -> ()\n    let n: i32 = 4\n    let c = func [n] (flag: bool)\n        if flag\n            return missing@ref\n        return n@ref\n    inspect(c(true))\n", "UnresolvedBinding_Kd: return missing@ref")]
    [InlineData("guard", "failsrc-v", "func inspect(value: i32) => ()\nfunc k() -> ()\n    let n: i32 = 4\n    let c = func [n] (flag: bool)\n        if flag\n            return missing\n        return n\n    inspect(c(true))\n", "UnresolvedBinding_Kd: return missing")]
    public void AFailedReturnSuppliesNoResultType(string unit, string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines($"{form} [{unit}]", program + "()", records);

    // SPEC 10.5.4, 7.7.1, 23.1.2 (PLAN G2100): a literal's body binds once per pass. A Closure argument at a callee's Type parameter whose
    // capture or returned operand fails is not bound again by the argument's adaptation, so its result stays the `return` sources' and
    // no later phase reports an Internal record at the `return`; the failures are the program's records. `parenthesized` pins the rule in
    // BindClosure, which every re-entry passes, not in BindClosureArgument; `valid` is the guard.
    [Theory]
    [InlineData("capture", "func s1(value: Bx) -> ()\n    let h = id(func ()\n        let q = value.x\n        return ()\n    )\n", "TransferRequired_Kd: let h = id(func ()")]
    [InlineData("parenthesized", "func s1(value: Bx) -> ()\n    let h = id((func ()\n        let q = value.x\n        return ()\n    ))\n", "TransferRequired_Kd: let h = id((func ()")]
    [InlineData("operand", "func s1(value: Bx, w: i32) -> ()\n    let h = id(func [value@move] ()\n        return w\n    )\n", "InvalidCaptureBinding_Kd: return w")]
    [InlineData("result-slot", "func ag<T>(f: () -> T) -> () => ()\nfunc s1(value: Bx) -> ()\n    ag(func ()\n        let q = value.x\n        return ()\n    )\n", "TransferRequired_Kd: ag(func () | UnboundTypeArgument_Kd: ag(func ()")]
    [InlineData("valid", "func s1(value: i32) -> ()\n    let h = id(func ()\n        let q = value\n        return q\n    )\n", "")]
    public void AClosureArgumentBindsItsBodyOnce(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, "func id<T>(v: T) -> T => v@move\nstruct Bx\n    public var x: i32 = 1\n" + program + "()", records);

    [Theory]
    [InlineData("let f = func [] ()\n    $abort(\"unused\")", true)]
    [InlineData("let f = func [] ()\n    loop => continue", true)]
    [InlineData("let f = func [] ()\n    return", false)]
    [InlineData("let f = func [] ()\n    ()", false)]
    public void NeverRequiresNoValueSourceAndNoEndArrival(string source, bool never)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var closure = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), static x => x.IsAnonymous);
        Assert.Same(never ? BoundType.Never : BoundType.Unit, closure.SymbolOf()!.Type);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("let f = func [] ()\n    return 1\n    return \"bad\"")]
    [InlineData("let d = func [] () => 1\nlet f = func [d] (flag: bool)\n    if flag => return d()\n    return \"bad\"")]
    [InlineData("let f = func [] (flag: bool)\n    if flag => return 1")]
    [InlineData("let f = func [] ()\n    if true => return 1")]
    [InlineData("let f = func [] (flag: bool)\n    if flag => return func [] () => 1\n    return func [] () => 2")]
    [InlineData("let f = func [] (flag: bool)\n    if flag => return (func [] ()\n        return 1\n    )\n    return func [] ()\n        return 2")]
    [InlineData("func named()\n    return 1")]
    [InlineData("let f = func [] (flag: bool, n: i64) => if flag => n else => (return true)")]
    [InlineData("let f = func [] (flag: bool, n: i64) -> i64 => if flag => n else => (return true)")]
    public void AllWrittenResultsAndStructuralFallthroughConstrainTheType(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        Assert.Contains(TestDiagnostics.Of(c), static x => x.Code == nameof(DiagnosticCode.TypeMismatch_Kd));
        Assert.DoesNotContain(TestDiagnostics.Of(c), static x => x.Code == nameof(DiagnosticCode.Unsupported_Kd));
    }

    [Fact]
    public void AnUnreachableNonNeverSourceStillFixesTheResult()
    {
        var c = MinimalEmissionTest.Analyze("let f = func [] ()\n    loop => continue\n    return 1");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var closure = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), static x => x.IsAnonymous);
        Assert.Same(BoundType.I32, closure.SymbolOf()!.Type);
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    // SPEC 14.9.1, 14.9.2: a single-item body's value and each self-targeted return operand are the sources, so the operand takes the
    // Target Result Type: the common Type of the sources, or the declared or expected result; a diverging operand supplies no candidate,
    // and a diverging body none either.
    [Theory]
    [InlineData("let f = func [] (flag: bool, n: i64) => if flag => n else => (return 1)", "i64", "i64")]
    [InlineData("let f = func [] (flag: bool, n: i64) => if flag => 1 else => (return n)", "i64", "i64")]
    [InlineData("let f = func [] (flag: bool, n: i64) -> i64 => if flag => n else => (return 1)", "i64", "i64")]
    [InlineData("let f: (bool, i64) -> i64 = func [] (flag, n) => if flag => n else => (return 1)", "i64", "i64")]
    [InlineData("func stop() -> Never => $abort(\"stop\")\nlet f = func [] (flag: bool, n: i64) => if flag => n else => (return stop())", "i64", "Never")]
    [InlineData("let f = func [] () => (return 1)", "i32", "i32")]
    public void ASingleItemBodyJoinsItsValueWithItsReturnOperands(string source, string type, string operand)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var closure = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), static x => x.IsAnonymous);
        Assert.Equal(type, TyCtxt.Name(closure.SymbolOf()!.Type!));
        var returned = Assert.Single(KotoTree.Walk(closure).OfType<ReturnKoto>());
        Assert.Equal(operand, TyCtxt.Name(HirTables.TypeOf(returned.Expression!)!));
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("let f = func [] ()\n    let n: i32 = 1\n    return n@ref")]
    [InlineData("let f = func [] (n: i32)\n    return n@ref")]
    [InlineData("let f = func [] (flag: bool, value: ref/i32)\n    if flag => return value\n    let n: i32 = 1\n    return n@ref")]
    public void AnInferredResultCannotBorrowTheCallsOwnStorage(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified); // R7-O1 H: the analysis rejects it (A5's record; Binding judges no body relation, F-H1-5).
        var error = Assert.Single(CompilationTestHelper.PublishedErrors(c)); // R7-O1 H: A5's published record (Binding judges no body relation).
        Assert.Equal(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), error.Code);
        Assert.Equal("n@ref", error.Text);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("b")]
    public void AResultMeetRetainsBothInputLoans(string owner)
    {
        var c = MinimalEmissionTest.Analyze("let f = func [] (a: ref/i32, b: ref/i32, flag: bool)\n    if flag => return a\n    return b\nvar a: i32 = 4\nvar b: i32 = 7\nlet r = f(a@ref, b@ref, false)\n" + owner + " = 9\n_ = r@follow");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Contains(c.Problems, static x => x.Code.IsLoanConflict());
        Assert.DoesNotContain(c.Problems, static x => x.Code == DiagnosticCode.Unsupported_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void LocalResultFailureExplainsTheBorrowInCliAndLsp()
    {
        const string Source = "let f = func [] ()\n    let n: i32 = 1\n    return n@ref";
        var path = Path.GetFullPath("BlockResult.kimi");
        var c = MinimalEmissionTest.Check(Source, path); // As the CLI and the LSP check it: Binding's and the analysis's records published.
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var record = Assert.Single(result.Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), record.Code);
        Assert.Equal(DiagnosticCategory.Language, record.Category);
        Assert.Equal("n@ref", Source.Substring(record.Span!.Value.Start, record.Span.Value.Length));
        Assert.Contains(record.Related!, static r => r.Role == "origin");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(record.Code, sent.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
        }
    }

    [Fact]
    public void EditingTheBodyInvalidatesItsInferredContract()
    {
        var c = MinimalEmissionTest.Analyze("let f = func [] ()\n    return 1\nlet n: i32 = f()");
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var closure = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), static x => x.IsAnonymous);
        var donor = MinimalEmissionTest.Analyze("let f = func [] ()\n    return \"s\"");
        var replacement = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>(), static x => x.IsAnonymous);
        Assert.True(KotoHelper.Replace(closure, closure.Body!, ParseTestHelper.Detach(replacement.Body!, new CodeBlockKoto(closure.CodeContext))));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(c.Bind().IsComplete);
        Assert.Same(BoundType.String, closure.SymbolOf()!.Type);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData("let f = func [] (flag: bool, n: i64)\n    if flag => return 1\n    return n\n_ = f(false, 5000000000)")]
    [InlineData("func wide() -> i64 => 5000000000\nlet f = func [] (flag: bool)\n    if flag => return 1\n    let n = wide()\n    let m = n\n    return m\n_ = f(false)")]
    [InlineData("let f = func [] (flag: bool, n: i64) => if flag => n else => (return 1)\n_ = f(false, 5000000000)")]
    public void WarmBlockInferenceReusesItsResultContexts(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }
}
