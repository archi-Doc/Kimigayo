// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class ContextualClosureTest(ITestOutputHelper output)
{
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("String", "let text = \"owned\"\nlet f: () -> bool = func [text@move] () => text == \"owned\"\nrequire f() and f() else => $abort(\"capture\")", 1, 24, "")]
    [InlineData("Large", "let a: i64 = 1\nlet b: i64 = 2\nlet c: i64 = 3\nlet f: () -> i64 = func [a, b, c] () => a + b + c\nrequire f() == 6 else => $abort(\"capture\")", 1, 24, "")]
    [InlineData("Parameter", "func make(offset: i32) -> (i32) -> i32 => func [offset] (value) => value + offset\nlet f = make(7)\nrequire f(2) == 9 else => $abort(\"parameter\")", 0, 0, "")]
    [InlineData("Argument", "func use(f: () -> bool) -> bool => f()\nlet text = \"owned\"\nrequire use(func [text@move] () => text == \"owned\") else => $abort(\"argument\")", 1, 24, "")]
    public void DirectExpectedFunctionsUseOwnedConcreteEnvironments(string name, string source, int count, int bytes, string stdout)
        => NativeAllocationAudit.WriteFixture("ContextualClosure" + name, source, count, count, bytes, stdout);

    // An expected Function Type's environment of 8 bytes holding an obj handle, which needs destruction, is stored in the Function value's
    // word (PD19, IMPL 21.1.3; DECISIONS R5-M104, R5-M112), so the object is the one allocation, of 20 bytes.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AnObjectCaptureOfAnExpectedFunctionTypeIsReleasedOnce()
    {
        const string Source = "struct Item\n    public let id: i32 = 7\n    drop => Console.writeLine(\"drop\")\n" +
            "let owner = Kimi.Intrinsics.makeObj(Item.init())\nlet f: () -> i32 = func [owner@move] () => owner.id\n" +
            "require f() == 7 and f() == 7 else => $abort(\"capture\")";
        NativeAllocationAudit.WriteFixture("ContextualClosureObject", Source, 1, 1, 20, "drop\n");
    }

    [Theory]
    [InlineData("let text = \"owned\"\nlet f: () -> bool = func [text] () => text == \"owned\"")]
    [InlineData("let n = 7\nlet f: () -> i32 = func [n@ref] () => n + 1")]
    [InlineData("let n = 7\nlet f: () -> i32 = func [var n] () -> i32\n    n += 1\n    return n")]
    [InlineData("let text = \"owned\"\nlet f: () -> string = func [text@move] () => text@move")]
    [InlineData("let text = \"owned\"\nlet f: () -> bool = func [text@move] () => text == \"owned\"\nConsole.writeLine(text)")]
    public void CommonConversionPreservesCaptureAndReceiverRules(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete && c.Analysis.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    // SPEC 15.2.3: an Owned failure is a Constraint record whose Note names the cause; the receiver conditions stay Type mismatches,
    // shown by their sides.
    [InlineData("let n = 7\nlet f: () -> i32 = func [n@ref] () => n + 1", "Owned environment", "UnsatisfiedConstraint_Kd")]
    [InlineData("let n = 7\nlet f: () -> i32 = func [var n] () -> i32\n    n += 1\n    return n", "expected () -> i32, found closure () -> i32")]
    [InlineData("let text = \"owned\"\nlet f: () -> string = func [text@move] () => text@move", "expected () -> string, found closure () -> string")]
    [InlineData("let n = 7\nlet outer: () -> (() -> i32) = func [n] () => func [n@move] () => n", ", found closure () -> ")]
    public void ErasureFailuresExplainTheFailedContract(string source, string cause, string code = "TypeMismatch_Kd")
    {
        var path = Path.GetFullPath("contextual-closure.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(code, error.Code);
        Assert.StartsWith("func [", source.Substring(error.Span!.Value.Start, error.Span.Value.Length), StringComparison.Ordinal);
        Assert.Contains(cause, code == "TypeMismatch_Kd" ? error.Label : error.Note, StringComparison.Ordinal);
        Assert.Null(code == "TypeMismatch_Kd" ? error.Note : null);
        Assert.Null(error.Repairs);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains(cause, console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(WorkspaceCheck.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(error.Display!.Range, sent.Range);
            Assert.Contains(cause, sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }

        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(result, c.Diagnostics.Finalize());
    }

    [Fact]
    public void CaptureErrorsKeepTheirCausesBesideIndependentErrors()
    {
        const string Source = "let text = \"owned\"\nlet f: () -> bool = func [text] () => text == \"owned\"\nlet wrong: i32 = true";
        var c = MinimalEmissionTest.Analyze(Source);
        c.Binding.ReportDiagnostics();
        var result = c.Diagnostics.Finalize();
        Assert.Equal(2, result.Diagnostics.Length);
        var capture = Assert.Single(result.Diagnostics, x => x.Code == "TransferRequired_Kd");
        Assert.Equal("text", Source.Substring(capture.Span!.Value.Start, capture.Span.Value.Length));
        Assert.Contains("neither proven Copy", capture.Note, StringComparison.Ordinal);
        Assert.Single(result.Diagnostics, x => x.Code == "TypeMismatch_Kd");
    }

    // SPEC 10.5, 23.1.2: at a Type that is no callable an anonymous function has its header's misfit, and its body, which that Type would
    // have given nothing, its own records (fail-before: the misfit alone). A valid body and an omitted parameter Type add none.
    [Theory]
    [InlineData("let r = if c => (func () => nope)..3 else => 0..3", true)]
    [InlineData("let r = if c => (func () => nope) + 3 else => 1", true)]
    [InlineData("let r = if c => ((func () => nope), 1) else => (2, 3)", true)]
    [InlineData("let r = if c => (func () => nope) else => 1", true)]
    [InlineData("let r: i32 = func (x) => nope", true)]
    [InlineData("let r = if c => (func () => 1)..3 else => 0..3", false)]
    [InlineData("let r: i32 = func (x) => x", false)]
    public void AnAnonymousFunctionAtNoCallableKeepsItsBodysRecords(string statement, bool body)
    {
        var records = $"TypeMismatch_Kd: {statement}" + (body ? $" | UnresolvedBinding_Kd: {statement}" : string.Empty);
        CompilationTestHelper.AssertRecordsAtLines(statement, $"func f(c: bool) -> ()\n    {statement}\npublic func main() => ()\n", records);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmContextualBindingAndEmissionReuseTheirPlans()
    {
        var c = MinimalEmissionTest.Analyze("let text = \"owned\"\nlet f: () -> bool = func [text@move] () => text == \"owned\"\nrequire f() else => $abort(\"call\")");
        Assert.True(c.Generate(TextWriter.Null), MinimalEmissionTest.Describe(c));
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        c.Binding.CheckStartup(OutputKind.Application);
        Assert.True(c.Analyze().IsVerified);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid);
    }

    // SPEC 7.7.4, 23.1: a closure that fails its conversion at a call argument or a default is shown by its signature at the closure,
    // exactly as the same closure at a let annotation (N29a; it was "found closure "). Owned failures are Constraint records
    // (ErasureOwnedDiagnosticTest).
    [Theory]
    [InlineData("func call(action: (i32) -> i32, x: i32) -> i32\n    return action(x)\n\npublic func main() -> ()\n    let c: i32 = 0\n    require call(func [var c] (n) -> i32\n        c += 1\n        return n + c\n    , 1) == 2 else => $abort(\"k2\")\n", "func [var c]", "expected (i32) -> i32, found closure (i32) -> i32")]
    [InlineData("public func main() -> ()\n    let c = func [] (n: i32) -> i32 => n\n    let g: (i64) -> i32 = c\n", "c\n", "expected (i64) -> i32, found closure (i32) -> i32")]
    public void AFailedClosureConversionShowsTheClosure(string source, string at, string label)
    {
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.TypeMismatch_Kd), label, (string?)null), (error.Code, error.Label, error.Note));
        Assert.StartsWith(at, source[error.Span!.Value.Start..], StringComparison.Ordinal);
        var result = new Kimi.Diagnostics.DiagnosticResult([error], DiagnosticCorpus.Check(source).Sources);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains(label, console.Text, StringComparison.Ordinal);
    }
}
