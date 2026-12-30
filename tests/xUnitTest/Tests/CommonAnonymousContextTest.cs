// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class CommonAnonymousContextTest(ITestOutputHelper output)
{
    private const string Opened = "alias One\nalias Two\n";
    private const string First = "internal group One\n    internal func apply<F>(action: F) -> i32\n        F is Callable<owner, (i32) -> i32>\n        return action@move(42)\n";
    private const string Second = "internal group Two\n    internal func apply<G>(action: G, extra: i32 = 0) -> i32\n        G is Callable<owner, (i32) -> i32>\n        return 0\n";
    private const string Overloads = Opened + First + Second;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CommonContextLetsOrdinaryRankingSelectBeforeTheBody(bool reversed, bool borrow)
    {
        var source = (reversed ? Opened + Second + First : Overloads) + "require apply(func [] (x) => x) == 42 else => $abort(\"selection\")";
        if (borrow)
        {
            source = source.Replace("action: F", "action: ref/F", StringComparison.Ordinal).Replace("action: G", "action: ref/G", StringComparison.Ordinal)
                .Replace("Callable<owner,", "Callable<", StringComparison.Ordinal).Replace("action@move(", "action(", StringComparison.Ordinal);
        }

        ScalarEmissionTest.EmitFixture("CommonAnonymousDefaults" + reversed + borrow, source, string.Empty);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void OrdinaryRankingSelectsOneOfDifferentContextsBeforeTheBody(bool reversed, bool borrow)
    {
        var alternative = Second.Replace("(i32) -> i32", "(bool) -> bool", StringComparison.Ordinal);
        var source = Opened + (reversed ? alternative + First : First + alternative) + "require apply(func [] (x) => x) == 42 else => $abort(\"selection\")";
        if (borrow)
        {
            source = source.Replace("action: F", "action: ref/F", StringComparison.Ordinal).Replace("action: G", "action: ref/G", StringComparison.Ordinal)
                .Replace("Callable<owner,", "Callable<", StringComparison.Ordinal).Replace("action@move(", "action(", StringComparison.Ordinal);
        }

        ScalarEmissionTest.EmitFixture("DifferentAnonymousDefaults" + reversed + borrow, source, string.Empty);
    }

    [Fact]
    public void NamedArgumentsCompareTheirOwnPositions()
    {
        const string Source = "alias One\nalias Two\ninternal group One\n    internal func apply<F>(value: i32, action: F) -> i32\n        F is Callable<owner, (i32) -> i32>\n        return action@move(value)\n" +
            "internal group Two\n    internal func apply<G>(value: i32, action: G, extra: i32 = 0) -> i32\n        G is Callable<owner, (i32) -> i32>\n        return 0\n" +
            "require apply(action: func [] (x) => x, value: 42) == 42 else => $abort(\"named\")";
        ScalarEmissionTest.EmitFixture("CommonAnonymousNamed", Source, string.Empty);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapturesKeepConcreteStorageAndCleanup(bool different)
    {
        var overloads = Opened + First + (different ? Second.Replace("(i32) -> i32", "(bool) -> bool", StringComparison.Ordinal) : Second);
        var source = overloads + "struct Item\n    public let value: i32 = 7\n    drop => Console.writeLine(\"drop\")\nlet item = Item.init()\nrequire apply(func [item@move] (x) => x + item.value) == 49 else => $abort(\"capture\")\nConsole.writeLine(\"done\")";
        ScalarEmissionTest.EmitFixture("CommonAnonymousCapture" + different, source, "drop\ndone\n");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SelectedBodyFailureKeepsItsOwnCause(bool independent, bool different)
    {
        var overloads = Opened + First + (different ? Second.Replace("(i32) -> i32", "(bool) -> bool", StringComparison.Ordinal) : Second);
        var source = overloads + "let result = apply(func [] (x) => true)" + (independent ? "\nlet bad: i32 = false" : string.Empty);
        var path = Path.GetFullPath("common-context.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(independent ? 2 : 1, result.Diagnostics.Length);
        foreach (var error in result.Diagnostics)
        {
            Assert.Equal("TypeMismatch_Kd", error.Code);
            Assert.Equal(DiagnosticCategory.Language, error.Category);
            Assert.Equal(DiagnosticSeverity.Error, error.Severity);
            Assert.Equal("expected i32, found bool", error.Label);
            Assert.Null(error.Repairs);
        }

        Assert.Contains(result.Diagnostics, error => source.Substring(error.Span!.Value.Start, error.Span.Value.Length) == "true");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(result.Diagnostics.Length, sent.Length);
            Assert.All(sent, error => Assert.Contains("expected i32, found bool", error.Message, StringComparison.Ordinal));
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    // SPEC 10.1, 10.5.4 (PLAN G924 AF-2; F's ruling 90): a call that selected nothing is bound again when its result is used, and that
    // attempt equals the first: the anonymous function of an unselected call stays unbound, so its body never selects (the first is
    // 10.5.4's own example with its result used). Both were accepted by the check, and stopped by an internal invariant at emission,
    // while the unselected call's anonymous function was bound on its own.
    [Theory]
    [InlineData("func run(action: () -> ()) -> i32 => 0\nfunc run(action: () -> i32) -> i32 => 1\nfunc compute() -> i32 => 3\npublic func main() -> ()\n    let v = run(func () => compute())\n    Console.writeLine(\"\\(v)\")\n", "run(func () => compute())")]
    [InlineData("func ap(f: (i32) -> i64) -> i32 => 0\nfunc ap(f: (i32) -> i32) -> i32 => 1\npublic func main() -> ()\n    let v = ap(func (x: i32) => x)\n    Console.writeLine(\"\\(v)\")\n", "ap(func (x: i32) => x)")]
    public void AnUnselectedCallBoundAgainSelectsNothing(string source, string call)
    {
        var output = DiagnosticCorpus.Check(source);
        Assert.False(output.Accepted);
        var error = Assert.Single(output.Diagnostics);
        Assert.Equal((nameof(DiagnosticCode.AmbiguousBinding_Kd), call), (error.Code, source.Substring(error.Span!.Value.Start, error.Span.Value.Length)));
    }

    // SPEC 10.5.4, 23.1.2 (PLAN R1e): the call is ambiguous before any body is looked at; the unselected call's body is then checked
    // on its own, unpublished, so its independent failure (`missing`) is reported beside the call's record.
    [Fact]
    public void DifferentContextsNeverProbeBodiesToSelect()
    {
        var source = Opened + First.Replace("action: F)", "action: F, other: bool = false)", StringComparison.Ordinal) +
            Second.Replace("(i32) -> i32", "(bool) -> bool", StringComparison.Ordinal) + "let result = apply(func [] (x) => missing)";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        var errors = TestDiagnostics.Of(c);
        Assert.Equal(2, errors.Length);
        Assert.Contains(errors, static x => x.Code == "AmbiguousBinding_Kd");
        Assert.Equal("missing", source.Substring(Assert.Single(errors, static x => x.Code == "UnresolvedBinding_Kd").Span.Start, "missing".Length));
        Assert.Null(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsAnonymous).ClosureOf());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EqualCandidatesReportAmbiguityBeforeLookingAtTheBody(bool different)
    {
        var alternative = different ? Second.Replace("(i32) -> i32", "(bool) -> bool", StringComparison.Ordinal) : Second;
        var source = Opened + First.Replace("action: F)", "action: F, other: bool = false)", StringComparison.Ordinal) + alternative + "let result = apply(func [] (x) => missing)";
        var path = Path.GetFullPath("common-ambiguous.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(2, result.Diagnostics.Length); // SPEC 23.1.2 (PLAN R1e): the body's own UnresolvedBinding_Kd beside the call's.
        var unresolved = Assert.Single(result.Diagnostics, static x => x.Code == "UnresolvedBinding_Kd");
        Assert.Equal("missing", source.Substring(unresolved.Span!.Value.Start, unresolved.Span.Value.Length));
        var error = Assert.Single(result.Diagnostics, static x => x.Code == "AmbiguousBinding_Kd");
        Assert.Equal(DiagnosticSeverity.Error, error.Severity);
        Assert.Equal(DiagnosticCategory.Language, error.Category);
        Assert.Equal("no unique best candidate among 2 candidates", error.Label);
        Assert.NotNull(error.Label);
        Assert.Equal("2", Assert.Single(error.Reason!).Value);
        Assert.Equal([3, 7], error.Related!.Select(x => x.Range!.Value.Start.Line));
        Assert.Null(error.Repairs);
        Assert.Null(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsAnonymous).ClosureOf());
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        output.WriteLine(System.Text.Json.JsonSerializer.Serialize(error));
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var placed = DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity];
            Assert.Equal(result.Diagnostics.Length, placed.Length);
            var sent = Assert.Single(placed, x => x.Message.Contains(error.Label!, StringComparison.Ordinal));
            Assert.Equal(error.Display!.Range, sent.Range);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Fact]
    public void ReceiverConformanceFailureNeverFallsBackToAnotherCandidate()
    {
        var source = Opened + First.Replace("Callable<owner,", "Callable<", StringComparison.Ordinal) + Second +
            "func consume(value: string, result: i32) -> i32 => result\nlet item = \"owned\"\nlet result = apply(func [item@move] (x) => consume(item@move, x))";
        var path = Path.GetFullPath("common-receiver.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize(rejected: true);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal("NoApplicableOverload_Kd", error.Code);
        Assert.Equal("none of 1 candidates applies", error.Label);
        Assert.Equal("1", Assert.Single(error.Reason!).Value);
        Assert.Equal(3, Assert.Single(error.Related!).Range!.Value.Start.Line);
        Assert.Contains("closure requires owner; Callable requires ref", error.Note, StringComparison.Ordinal);
        Assert.Contains("Another overload is not selected", error.Note, StringComparison.Ordinal);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Contains("closure requires owner; Callable requires ref", sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmContextSelectionBindingAndEmissionAllocateNothing(bool different)
    {
        var overloads = Opened + First + (different ? Second.Replace("(i32) -> i32", "(bool) -> bool", StringComparison.Ordinal) : Second);
        var c = MinimalEmissionTest.Analyze(overloads + "let result = apply(func [] (x) => x)");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Analyze().IsVerified));
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Generate(TextWriter.Null)));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void EachAnonymousArgumentUsesItsOwnCommonSignature()
    {
        const string Source = "alias One\nalias Two\ninternal group One\n    internal func apply<F, G>(first: F, second: G) -> i32\n        F is Callable<owner, (i32) -> i32>\n        G is Callable<owner, (bool) -> bool>\n        require second@move(true) else => $abort(\"second\")\n        return first@move(42)\n" +
            "internal group Two\n    internal func apply<F, G>(first: F, second: G, extra: i32 = 0) -> i32\n        F is Callable<owner, (i32) -> i32>\n        G is Callable<owner, (bool) -> bool>\n        return 0\n" +
            "require apply(func [] (x) => x, func [] (x) => x) == 42 else => $abort(\"first\")";
        ScalarEmissionTest.EmitFixture("CommonAnonymousMultiple", Source, string.Empty);
    }
}
