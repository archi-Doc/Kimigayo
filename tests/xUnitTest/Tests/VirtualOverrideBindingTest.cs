// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public class VirtualOverrideBindingTest(ITestOutputHelper output)
{
    [Theory]
    [InlineData("", "override func read(self: objref/Self) -> i32 => 2", "NoInheritedGroup")]
    [InlineData("public func read(self: objref/Self) -> i32 => 1", "override func read(self: objref/Self) -> i32 => 2", "NoMatchingInputs")]
    [InlineData("public virtual func read(self: objref/Self, n: i32) -> i32 => n", "override func read(self: objref/Self, n: bool) -> i32 => 2", "NoMatchingInputs")]
    public void AnOverrideNeedsOneMatchingVirtualTarget(string original, string implementation, string cause)
    {
        var source = "open struct Base\n    " + (original.Length == 0 ? "public func other() => ()" : original) + "\nstruct Derived : Base\n    " + implementation + "\n()";
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Contains(TestDiagnostics.Of(c), x => x.Code == "MissingOverrideTarget_Kd");
        var record = Assert.Single(c.Diagnostics.Finalize().Diagnostics, x => x.Code == "MissingOverrideTarget_Kd");
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, cause), Assert.Single(record.Reason!));
        Assert.Equal(source.LastIndexOf("override", StringComparison.Ordinal), record.Span!.Value.Start);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void AnOverrideWithoutABaseRetainsItsCauseAndLocation()
    {
        const string Source = "struct Derived\n    override func read(self: objref/Self) -> i32 => 2\n()";
        var c = MinimalEmissionTest.Analyze(Source);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(c.Diagnostics.Finalize().Diagnostics, x => x.Code == "MissingOverrideTarget_Kd");
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, "NoBase"), Assert.Single(record.Reason!));
        Assert.Equal(Source.IndexOf("override", StringComparison.Ordinal), record.Span!.Value.Start);
        Assert.Empty(record.Related ?? []); // D3, Q13 M3: no base declaration to relate; the cause NoBase is the fact the removed Note stated
        Assert.Null(record.Note);
    }

    [Fact]
    public void BoundOverloadsRemainDistinctWhenTheirInputsCoincide()
    {
        const string Source = "open struct Base<T>\n    public virtual func read(self: objref/Self, value: ref/T) -> i32 => 1\n    public virtual func read(self: objref/Self, value: ref/i32) -> i32 => 2\nstruct Derived : Base<i32>\n    override func read(self: objref/Self, value: ref/i32) -> i32 => 3\n()";
        var c = MinimalEmissionTest.Analyze(Source);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(c.Diagnostics.Finalize().Diagnostics, x => x.Code == "AmbiguousOverrideTarget_Kd");
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, "AmbiguousInputs"), Assert.Single(record.Reason!));
        Assert.Equal(2, record.Related!.Length);
        Assert.Equal("override", Assert.Single(TestDiagnostics.Of(c), x => x.Code == record.Code).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DuplicateImplementationsAcrossFragmentsHaveOneSlot(bool generic)
    {
        const string Source = "open struct Base\n    public virtual func read(self: objref/Self) -> i32 => 1\nstruct Derived : Base\n    override func read(self: objref/Self) -> i32 => 2\nstruct Derived\n    override func read(self: objref/Self) -> i32 => 3\n()";
        var c = MinimalEmissionTest.Analyze(generic ? Source.Replace("struct Base", "struct Base<T>", StringComparison.Ordinal).Replace(": Base", ": Base<i32>", StringComparison.Ordinal) : Source);
        c.Binding.ReportDiagnostics();
        var record = Assert.Single(c.Diagnostics.Finalize().Diagnostics, x => x.Code == "DuplicateOverride_Kd");
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, "DuplicateSlot"), Assert.Single(record.Reason!));
        Assert.Equal(2, record.Related!.Length);
        Assert.Equal("override", Assert.Single(TestDiagnostics.Of(c), x => x.Code == record.Code).Text);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateBinding_Kd);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOverrideKeepsTheOriginalBoundContractAndOtherOverloads(bool reversed)
    {
        const string Base = "open struct Base<T>\n    public virtual func read(self: objref/Self, value: ref/T) -> i32 => 1\n    public func read(self: objref/Self, value: ref/bool) -> i32 => 2\n";
        const string Child = "open struct Middle<U> : Base<U>\nstruct Derived : Middle<i32>\n    override func read(self: objref/Self, value as renamed: ref/i32) -> i32 => 3\n";
        var c = MinimalEmissionTest.Analyze((reversed ? Child + Base : Base + Child) + "()");
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsOverride);
        Assert.True(c.Binding.TryGetVirtualOverride(implementation, out var selected));
        Assert.True(selected.Slot.Original.IsVirtual);
        Assert.Equal("Base", selected.Slot.DeclaringType.Symbol!.Name);
        Assert.Same(BoundType.I32, selected.Slot.DeclaringType.Components[0]);
        Assert.NotNull(selected.Path?.Parent);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Bind().IsComplete);
        Assert.True(c.Binding.TryGetVirtualOverride(implementation, out var rebound));
        Assert.Equal(selected.Slot, rebound.Slot);
        Assert.Same(selected.Path, rebound.Path);
    }

    [Theory]
    [InlineData("objref/Base", true)]
    [InlineData("objref/Self", false)]
    public void OnlyTheReceiverMapsSelfToTheDerivedType(string otherType, bool matches)
    {
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public virtual func read(self: objref/Self, other: objref/Self) -> i32 => 1\nstruct Derived : Base\n    override func read(self: objref/Self, other: " + otherType + ") -> i32 => 2\n()");
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsOverride);
        Assert.Equal(matches, c.Binding.TryGetVirtualOverride(implementation, out _));
        Assert.Equal(!matches, c.Binding.Issues.Any(x => x.Code == DiagnosticCode.MissingOverrideTarget_Kd));
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("i32", true)]
    [InlineData("i64", false)]
    public void MatchingReusesStorageWithoutRepeatedAllocation(string result, bool accepted)
    {
        const string Source = "open struct Base<T>\n    public virtual func read(self: objref/Self, value: ref/T) -> i32 => 1\nstruct Derived : Base<i32>\n    override func read(self: objref/Self, value: ref/i32) -> i32 => 2\n()";
        var c = MinimalEmissionTest.Analyze(Source.Replace("-> i32 => 2", "-> " + result + " => 2", StringComparison.Ordinal));
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete == accepted));
        Assert.True(complete);
        Assert.Equal(accepted ? 0 : 1, c.Binding.Issues.Count);
    }

    [Fact]
    public void AnEditRevokesCorrespondenceAndRechecksTheContract()
    {
        const string Source = "open struct Base\n    public virtual func read(self: objref/Self) -> i32 => 1\nstruct Derived : Base\n    override func read(self: objref/Self) -> i32 => 2\n()";
        var c = MinimalEmissionTest.Analyze(Source);
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsOverride);
        Assert.True(c.Binding.TryGetVirtualOverride(implementation, out _));
        foreach (var type in new[] { "i64", "i16", "i32" })
        {
            var donor = MinimalEmissionTest.Analyze(Source.Replace("-> i32 => 2", "-> " + type + " => 2", StringComparison.Ordinal));
            var changed = KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsOverride);
            var replacement = ParseTestHelper.Detach(changed.ReturnType!, new CodeBlockKoto(implementation.CodeContext));
            Assert.True(KotoHelper.Replace(implementation, implementation.ReturnType!, replacement));
            Assert.False(c.Binding.TryGetVirtualOverride(implementation, out _));
            Assert.Equal(type == "i32", c.Bind().IsComplete);
            c.Binding.ReportDiagnostics();
            var records = c.Diagnostics.Finalize().Diagnostics.Where(x => x.Code == "OverrideContractMismatch_Kd");
            if (type == "i32")
            {
                Assert.Empty(records);
            }
            else
            {
                var record = Assert.Single(records);
                Assert.Equal(new DiagnosticValue("actual", DiagnosticValueKind.Text, type), record.Reason![1]);
                Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, "ResultType"), record.Reason[2]);
            }

            Assert.True(c.Binding.TryGetVirtualOverride(implementation, out var selection));
            Assert.Same(BoundType.I32, selection.Slot.Original.SymbolOf()!.Type);
        }
    }

    [Theory]
    [InlineData("different: i32", "i32", "different", "value", "different")]
    [InlineData("value: i32", "i64", "i64", "i32", "i64")]
    public void ContractDiagnosticsRetainFactsAndLocationsInCliAndLsp(string input, string resultType, string location, string required, string actual)
    {
        var source = "open struct Base\n    public virtual func read(self: objref/Self, value: i32) -> i32 => value\nstruct Derived : Base\n    override func read(self: objref/Self, " + input + ") -> " + resultType + " => 2\nlet independent = missing";
        var path = Path.GetFullPath("virtual-override.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        c.Binding.ReportDiagnostics();
        var diagnostic = Assert.Single(TestDiagnostics.Of(c), x => x.Code == "OverrideContractMismatch_Kd");
        Assert.Equal(source.LastIndexOf(location, StringComparison.Ordinal), diagnostic.Span.Start);
        Assert.Contains(required, diagnostic.Label!, StringComparison.Ordinal);
        Assert.Contains(actual, diagnostic.Label!, StringComparison.Ordinal);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnresolvedBinding_Kd);
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var record = Assert.Single(result.Diagnostics, x => x.Code == diagnostic.Code);
        Assert.Equal(new DiagnosticValue("expected", DiagnosticValueKind.Text, required), record.Reason![0]);
        Assert.Equal(new DiagnosticValue("actual", DiagnosticValueKind.Text, actual), record.Reason[1]);
        Assert.Equal(new DiagnosticValue("cause", DiagnosticValueKind.Enumeration, input.StartsWith("different", StringComparison.Ordinal) ? "ExternalName" : "ResultType"), record.Reason[2]);
        if (input.StartsWith("different", StringComparison.Ordinal))
        {
            Assert.Equal(new DiagnosticValue("parameter", DiagnosticValueKind.Number, "1"), record.Reason[3]);
        }
        else
        {
            Assert.Equal(3, record.Reason.Length);
        }

        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains(required, console.Text, StringComparison.Ordinal);
        Assert.Contains(actual, console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity], x => x.Code == record.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
            Assert.Contains(required, sent.Message, StringComparison.Ordinal);
            Assert.Contains(actual, sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    [Fact]
    public void LongResultTypesKeepBothDifferencesInCliAndLsp()
    {
        var expected = "i32";
        var actual = "i64";
        for (var i = 0; i < 5; i++)
        {
            expected = "ContainerWithLongSharedName<" + expected + ">";
            actual = "ContainerWithLongSharedName<" + actual + ">";
        }

        var source = "struct ContainerWithLongSharedName<T>\nopen struct Base\n    public virtual func read(self: objref/Self) -> " + expected + " => $abort(\"unreachable\")\nstruct Derived : Base\n    override func read(self: objref/Self) -> " + actual + " => $abort(\"unreachable\")\n()";
        var path = Path.GetFullPath("long-override-types.kimi");
        var c = MinimalEmissionTest.Analyze(source, path);
        Assert.False(c.Binding.Result.IsComplete);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var record = Assert.Single(result.Diagnostics, x => x.Code == "OverrideContractMismatch_Kd");
        Assert.Equal(["expected", "actual", "cause"], record.Reason!.Select(x => x.Name));
        Assert.All(record.Reason!.Take(2), x => Assert.True(x.Elided));
        Assert.Contains("i32", record.Reason![0].Value, StringComparison.Ordinal);
        Assert.Contains("i64", record.Reason[1].Value, StringComparison.Ordinal);
        Assert.Equal(source.LastIndexOf(actual, StringComparison.Ordinal), record.Span!.Value.Start);
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains(record.Label!, console.Text, StringComparison.Ordinal);
        Assert.Contains("i32", console.Text, StringComparison.Ordinal);
        Assert.Contains("i64", console.Text, StringComparison.Ordinal);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity]);
            Assert.Equal(record.Display!.Range, sent.Range);
            Assert.Contains(record.Label!, sent.Message, StringComparison.Ordinal);
            Assert.Contains("i32", sent.Message, StringComparison.Ordinal);
            Assert.Contains("i64", sent.Message, StringComparison.Ordinal);
        }
    }
}
