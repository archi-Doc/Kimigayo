// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public partial class VirtualOverrideContractTest(ITestOutputHelper output)
{
    private const string Original = "open struct Base<T>\n    public virtual func choose {origin source} (self: objref/Self, value: ref{source}/T, also: ref{source}/T) -> ref{source}/T => value\nstruct Derived : Base<i32>\n    ";

    // A virtual method and its override, each from its second parameter to its body; `T` is bound to a Function Type, `Holds.Item` is one too.
    private const string CallbackBase = "struct View {origin s}\n    let v: ref{s}/i32\n    public init(v: ref{s}/i32) => self.v = v\ncontract Holds\n    associate Item\nstruct P\n    Self is Holds\n    associate Holds.Item is (ref/i32) -> i32\nopen struct Base<T>\n    public virtual func run";
    private const string CallbackDerived = "\nstruct Derived : Base<(ref/i32) -> i32>\n    override func run(self: objref/Self, ";

    [Theory]
    [InlineData("")]
    [InlineData("{source}")]
    public void OmittedAndWrittenOriginsKeepTheOriginalResultDependency(string annotation)
    {
        var c = MinimalEmissionTest.Analyze(Original + "override func choose(self: objref/Self, value: ref" + annotation + "/i32, also: ref/i32) -> ref" + annotation + "/i32 => value\n()");
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsOverride);
        Assert.True(c.Binding.TryGetVirtualOverride(implementation, out _));
        Assert.Same(implementation.Parameters[1].Type.TypeOf()!.Origin, implementation.SymbolOf()!.Type!.Origin);
        Assert.NotSame(implementation.Parameters[0].Type.TypeOf()!.Origin, implementation.SymbolOf()!.Type!.Origin);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("{other}", "{other}", DiagnosticCode.MissingOriginBinding_Kd)] // SPEC 15.3.4, 8.13.2: a restating header names no binder of its own, so nothing binds `other`.
    [InlineData("{static}", "{static}", DiagnosticCode.UnprovenOriginContract_Kd)]
    [InlineData("{source}", "{static}", DiagnosticCode.UnprovenOriginContract_Kd)]
    public void RenamingOrNarrowingTheOriginalOriginsIsAContractError(string input, string result, DiagnosticCode expected)
    {
        var c = MinimalEmissionTest.Analyze(Original + "override func choose(self: objref/Self, value: ref" + input + "/i32, also: ref/i32) -> ref" + result + "/i32 => value\n()");
        Assert.Contains(c.Binding.Issues, x => x.Code == expected);
        if (expected == DiagnosticCode.MissingOriginBinding_Kd)
        {
            c.Binding.ReportDiagnostics();
            Assert.Equal(["MissingOriginBinding_Kd other", "MissingOriginBinding_Kd other"], TestDiagnostics.Of(c).Select(static x => $"{x.Code} {x.Text}"));
        }
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(Original + "override func choose(self: objref/Self, value: ref/i32, also: ref/i32) -> ref/i32 => value\n()")]
    [InlineData(Original + "override func choose(self: objref/Self, value: ref{source}/i32, also: ref/i32) -> ref/i32 => value\n()")]
    [InlineData(Original + "override func choose(self: objref/Self, value: ref/i32, also: ref/i32) -> ref/i32\n        source outlives source\n        return value\n()")]
    [InlineData("open struct Base\n    public virtual func run(self: objref/Self, g: ((ref/i32) -> i32, ((ref/i32) -> i32) -> i32)) -> i32 => 1\nstruct Derived : Base\n    override func run(self: objref/Self, g: ((ref/i32) -> i32, ((ref/i32) -> i32) -> i32)) -> i32 => 2\n()")]
    public void RepeatedOriginInheritanceReusesStorage(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("objref")]
    [InlineData("objuniq")]
    public void ReferenceResultsAndRepeatedInputBindersUseTheOriginalDependency(string receiver)
    {
        var source = "open struct Base\n    public virtual func choose {origin source} (self: " + receiver + "/Self, a: ref{source}/i32, b: ref{source}/i32) -> ref{source}/i32 => a\nstruct Derived : Base\n    override func choose(self: " + receiver + "/Self, a as x: ref/i32, b as y: ref/i32) -> ref/i32 => x\n()";
        var c = MinimalEmissionTest.Analyze(source);
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsOverride);
        var origin = implementation.Parameters[1].Type.TypeOf()!.Origin;
        Assert.Same(origin, implementation.Parameters[2].Type.TypeOf()!.Origin);
        Assert.Same(origin, implementation.SymbolOf()!.Type!.Origin);
        Assert.Equal(receiver == "objref", c.Binding.Result.IsComplete);
        Assert.Equal(receiver == "objref" ? 0 : 2, c.Binding.Issues.Count);
        Assert.All(c.Binding.Issues, x => Assert.Equal(DiagnosticCode.Unsupported_Kd, x.Code));
    }

    [Fact]
    public void InheritanceDoesNotHideUnrelatedBodyErrors()
    {
        var c = MinimalEmissionTest.Analyze(Original + "override func choose(self: objref/Self, value as renamed: ref/i32, also: ref/i32) -> ref/i32\n        let independent = missing\n        return renamed\n()");
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnresolvedBinding_Kd && x.Node is IdentifierNameKoto { IdentifierName: "missing" });
        Assert.DoesNotContain(c.Binding.Issues, x => x.Code == DiagnosticCode.UnresolvedBinding_Kd && x.Node is IdentifierNameKoto { IdentifierName: "renamed" });
    }

    [Fact]
    public void AnUnresolvedOriginalResultDoesNotInventAContractMismatch()
    {
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public virtual func read(self: objref/Self) -> Missing => 1\nstruct Derived : Base\n    override func read(self: objref/Self) -> i32 => 2\n()");
        c.Binding.ReportDiagnostics();
        Assert.Contains(TestDiagnostics.Of(c), x => x.Code == "UnresolvedBinding_Kd");
        Assert.DoesNotContain(TestDiagnostics.Of(c), x => x.Code == "OverrideContractMismatch_Kd");
    }

    [Theory]
    [InlineData("")]
    [InlineData("        a outlives b\n")]
    public void OriginalOriginRelationsAreBodyPremises(string repeated)
    {
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public virtual func choose(self: objref/Self, a: ref/i32, b: ref/i32) -> ref{b}/i32\n        a outlives b\n        return a\nstruct Derived : Base\n    override func choose(self: objref/Self, a: ref/i32, b: ref/i32) -> ref{b}/i32\n" + repeated + "        return a\n()");
        var implementation = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.IsOverride);
        Assert.True(c.Binding.IsVerifiedOriginObligation(new(BindingObligationKind.OriginOutlives, implementation, BindingDeadline.BodyOrigins, Longer: implementation.Parameters[1].Type.TypeOf()!.Origin, Shorter: implementation.Parameters[2].Type.TypeOf()!.Origin)));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("a outlives b")]
    [InlineData("a outlives b\n        b outlives a")]
    [InlineData("a outlives static")]
    public void AnImplementationCannotProveAnAddedRelationUsingItself(string clause)
    {
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public virtual func choose(self: objref/Self, a: ref/i32, b: ref/i32) -> i32 => 1\nstruct Derived : Base\n    override func choose(self: objref/Self, a: ref/i32, b: ref/i32) -> i32\n        " + clause + "\n        return 2\n()");
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.UnprovenOriginContract_Kd);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(TestDiagnostics.Of(c), x => x.Code == "UnprovenOriginContract_Kd");
        Assert.Contains(error.Text, clause.Split("\n        "));
        Assert.Contains("not proven", error.Label!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{first}", "{second}")]
    public void OriginalNamedEqualityIsInherited(string first, string? second = null)
    {
        second ??= first;
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public virtual func choose {origin first, origin second} (self: objref/Self, a: ref{first}/i32, b: ref{second}/i32, named: (ref{first}/i32, ref{second}/i32)) -> ref{first}/i32\n        first outlives second\n        second outlives first\n        return a\nstruct Derived : Base\n    override func choose(self: objref/Self, a: ref" + first + "/i32, b: ref" + second + "/i32, named: (ref" + first + "/i32, ref" + second + "/i32)) -> ref" + first + "/i32 => a\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 6.4.1, 8.13.2, 15.3.7 (Equality), 8.2.3 (PLAN G3420): a nested signature's own per-call Origins differ from the original's in their names
    // alone, so an override restates it: at each layer of an input, in the result, in another signature, beside a fixed Origin or a slot, for the
    // Type argument of the base clause, for a projection, and at a name that the original's lines make equal.
    [Theory]
    [InlineData("g: (ref/i32) -> i32) -> i32")]
    [InlineData("g: ref/((ref/i32) -> i32)) -> i32")]
    [InlineData("g: (uniq/i32) -> ()) -> i32")]
    [InlineData("g: (a: ref/i32, b: ref/i32) -> ref{a and b}/i32) -> i32")]
    [InlineData("g: Option<(ref/i32) -> i32>, h: [2 of (i32, (ref/i32) -> i32)]) -> i32")]
    [InlineData("g: ((ref/i32) -> i32) -> i32) -> i32")]
    [InlineData("g: ((ref/i32) -> i32, ref/i32) -> ref/i32) -> i32")]
    [InlineData("n: i32) -> (ref/i32) -> i32")]
    [InlineData("x: ref{a}/i32, g: (ref{a}/i32, ref/i32) -> i32) -> i32", "x: ref{a}/i32, g: (ref{a}/i32, ref/i32) -> i32) -> i32")]
    [InlineData("x: View, g: (View{x.s}, ref/i32) -> i32) -> i32")]
    [InlineData("g: (View) -> i32, h: (Option<ref/i32>, ref/i32) -> i32) -> i32")]
    [InlineData("g: ((View) -> i32) -> i32) -> i32")]
    [InlineData("g: T) -> i32", "g: (ref/i32) -> i32) -> i32")]
    [InlineData("g: P.(Holds).Item) -> i32", "g: (ref/i32) -> i32) -> i32")]
    [InlineData("x: ref{a}/i32, y: ref/i32, g: (ref/i32, ref{a}/i32) -> i32) -> i32\n        a outlives y\n        y outlives a\n        return 1", "x: ref{a}/i32, y: ref/i32, g: (ref/i32, ref{y}/i32) -> i32) -> i32")]
    public void ANestedSignatureIsRestatedAsWritten(string original, string? restated = null)
    {
        var c = MinimalEmissionTest.Analyze(BaseOf(original) + CallbackDerived + (restated ?? original) + " => $abort(\"derived\")\n()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Binding.TryGetVirtualOverride(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(static x => x.IsOverride), out _));
    }

    // The counterpart: every other difference is another contract, and the record names the Origins that differ, never two names of one per-call Origin.
    // The last two write another name for an Origin that no Semantics case has, or of which one line alone makes nothing equal (8.13.2).
    [Theory]
    [InlineData("g: (ref/i32) -> i32) -> i32", "g: (ref{static}/i32) -> i32) -> i32", "the omitted Origin of ref/i32 == static")]
    [InlineData("g: (ref/i32, ref/i32) -> i32) -> i32", "g: (ref/i32, ref{static}/i32) -> i32) -> i32", "the omitted Origin of ref/i32 == static")]
    [InlineData("g: (ref/i32) -> i32, h: (uniq/i32, ref/i32) -> i32) -> i32", "g: (ref/i32) -> i32, h: (uniq/i32, ref{static}/i32) -> i32) -> i32", "the omitted Origin of ref/i32 == static")]
    [InlineData("g: ((ref/i32) -> i32) -> i32) -> i32", "g: ((ref{static}/i32) -> i32) -> i32) -> i32", "the omitted Origin of ref/i32 == static")]
    [InlineData("g: (Option<ref/i32>) -> i32) -> i32", "g: (Option<ref{static}/i32>) -> i32) -> i32", "the omitted Origin of ref/i32 == static")]
    [InlineData("g: (ref/i32) -> ref/i32) -> i32", "g: (ref/i32) -> ref{static}/i32) -> i32", "the omitted Origin of ref/i32 == static")]
    [InlineData("g: (ref/i32) -> ref{static}/i32) -> i32", "g: (ref/i32) -> ref/i32) -> i32", "static == the omitted Origin of ref/i32")]
    [InlineData("n: i32) -> (ref/i32) -> i32", "n: i32) -> (ref{static}/i32) -> i32", "the omitted Origin of ref/i32 == static")]
    [InlineData("x: ref{a}/i32, y: ref/i32, g: (ref{a}/i32, ref/i32) -> i32) -> i32", "x: ref{a}/i32, y: ref/i32, g: (ref{y}/i32, ref/i32) -> i32) -> i32", "a == y")]
    [InlineData("g: T) -> i32", "g: (ref{static}/i32) -> i32) -> i32", "the omitted Origin of ref/i32 == static")]
    [InlineData("x: ref{a}/i32, y: ref/i32, g: (ref/i32, s{a}/U) -> i32) -> i32", "x: ref{a}/i32, y: ref/i32, g: (ref/i32, s{y}/U) -> i32) -> i32", "a == y", true)]
    [InlineData("x: ref{a}/i32, y: ref/i32, g: (ref/i32, ref{a}/i32) -> i32) -> i32\n        a outlives y\n        return 1", "x: ref{a}/i32, y: ref/i32, g: (ref/i32, ref{y}/i32) -> i32) -> i32", "a == y")]
    public void ANestedSignatureKeepsTheOriginalOrigins(string original, string restated, string expected, bool pair = false)
    {
        var source = BaseOf(original) + CallbackDerived + restated + " => $abort(\"derived\")\n()";
        if (pair)
        {
            source = source.Replace("Base<T>", "Base<s/U>\n    s is owner", StringComparison.Ordinal).Replace("Derived : Base<(ref/i32) -> i32>", "Derived<s/U> : Base<s/U>\n    s is owner", StringComparison.Ordinal);
        }

        var record = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.UnprovenOriginContract_Kd), record.Code);
        Assert.Contains(" requires " + expected + ", which is not proven", record.Label, StringComparison.Ordinal);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RepeatedRelationInheritanceReusesStorage()
    {
        const string Source = "open struct Base\n    public virtual func choose(self: objref/Self, a: ref{origin first}/i32, b: ref{origin second}/i32) -> ref{second}/i32\n        first outlives second\n        return a\nstruct Derived : Base\n    override func choose(self: objref/Self, a: ref{first}/i32, b: ref{second}/i32) -> ref{second}/i32\n        first outlives second\n        return a\n()";
        var c = MinimalEmissionTest.Analyze(Source);
        var complete = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => complete &= c.Bind().IsComplete));
        Assert.True(complete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void OriginProofDiagnosticsRetainTheOriginalContractInCliAndLsp()
    {
        const string Source = "open struct Base\n    public virtual func choose(self: objref/Self, a: ref/i32, b: ref/i32) -> i32 => 1\nstruct Derived : Base\n    override func choose(self: objref/Self, a: ref/i32, b: ref/i32) -> i32\n        a outlives b\n        return 2\n()";
        var path = Path.GetFullPath("virtual-origin-contract.kimi");
        var c = MinimalEmissionTest.Analyze(Source, path);
        c.Binding.ReportDiagnostics();
        c.Diagnostics.AddInput(c.Diagnostics.FindDocument(path)!, c.Kotonoha);
        var result = c.Diagnostics.Finalize();
        var record = Assert.Single(result.Diagnostics, x => x.Code == "UnprovenOriginContract_Kd");
        Assert.Equal(DiagnosticCategory.Proof, record.Category);
        Assert.Contains(record.Related!, x => x.Role == "requirement");
        var console = new DiagnosticContractTest.DiagnosticConsole();
        new Kimigayo(console).Render(result, string.Empty);
        Assert.Contains("outlives", console.Text, StringComparison.Ordinal);
        Assert.Contains("original", console.Text, StringComparison.Ordinal);
        output.WriteLine(console.Text);
        var identity = SourceIdentity.FromPath(path);
        foreach (var related in new[] { false, true })
        {
            var sent = Assert.Single(DiagnosticPlacement.Place(new(CheckOutcome.Completed, false, TestPresence.No, result), [identity], identity, related)[identity], x => x.Code == record.Code);
            Assert.Equal(record.Display!.Range, sent.Range);
            Assert.Contains("not proven", sent.Message, StringComparison.Ordinal);
            output.WriteLine(System.Text.Json.JsonSerializer.Serialize(sent));
        }
    }

    // The base with this header; its body too, which one with lines has already.
    private static string BaseOf(string original)
        => CallbackBase + (original.Contains("{a}", StringComparison.Ordinal) ? " {origin a} " : string.Empty) + "(self: objref/Self, " + original + (original.Contains("return", StringComparison.Ordinal) ? string.Empty : " => $abort(\"base\")");
}
