// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using Kimi;
using Kimi.Checking;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Csp;
using Kimi.Lsp;
using Xunit;

namespace XunitTest;

public sealed class VirtualHoverTest
{
    private const string Source = "open struct A\n    /// Public contract.\n    public virtual func read(self: objref/Self) -> i32\n        effect confined\n        return 1\nopen struct B : A\n    /// B implementation.\n    override func read(self: objref/Self) -> i32 => 2\nstruct C : B\n    override func read(self: objref/Self) -> i32 => base.read() + self.read()\nfunc inspect(value: objref/A) -> i32\n    let operation = C.read\n    return operation(value)\n()\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CallsRetainThePublicContractAndSelectedDispatch(bool markdown)
    {
        var c = Create(Source);
        var snapshot = HoverBuilder.Create(c);
        var direct = At(snapshot, Source.IndexOf("base.read", StringComparison.Ordinal) + 5);
        var dynamic = At(snapshot, Source.IndexOf("self.read", StringComparison.Ordinal) + 5);
        Assert.Same(Assert.Single(direct.Declarations), Assert.Single(dynamic.Declarations));
        Assert.Contains("Dispatch: direct base", direct.Use);
        Assert.Contains("Base lookup: B", direct.Use);
        Assert.Contains("Implementation: B.read", direct.Use);
        Assert.Contains("Dispatch: dynamic", dynamic.Use);
        Assert.Contains("inherited override-entry evidence", dynamic.Use);
        Assert.DoesNotContain("Implementation:", dynamic.Use);
        foreach (var info in new[] { direct, dynamic, At(snapshot, Source.IndexOf("operation(value)", StringComparison.Ordinal)) })
        {
            var rendered = HoverRenderer.Render(info, markdown, HoverPlacement.Canonical).Body;
            Assert.Contains("Public slot: A.read", rendered);
            Assert.Contains("Available bound: confined", rendered);
            Assert.Contains("Declared by: A.read", rendered);
            Assert.Contains("Public guarantee: A.read effect confined", rendered);
            Assert.Contains(markdown ? "Public contract\\." : "Public contract.", rendered);
            Assert.DoesNotContain("B implementation.", rendered);
        }
    }

    // PLAN Q-1936: what the texts say stands beside them as facts, which a reader of the analysis takes: a call's, its bound with the place of each ground, an override's.
    [Fact]
    public void AVirtualCallsFactsStandBesideTheirText()
    {
        var snapshot = HoverBuilder.Create(Create(Source));
        var call = At(snapshot, Source.IndexOf("base.read", StringComparison.Ordinal) + 5);
        Assert.Equal("i32", call.Call!.Result);
        Assert.Empty(call.Call.StaticArguments);
        var dispatch = call.Call.Dispatch!;
        Assert.Equal(("A.read", true, "B", "B.read", new HoverReceiver("objref{self}/C", "objref{self}/A")), (dispatch.Slot, dispatch.IsDirect, dispatch.BaseLookup, dispatch.Implementation, dispatch.Receiver));
        var bound = call.Bound!;
        Assert.Equal(("base.read()", "Public slot", "A.read", true), (bound.Call, bound.Role, bound.Of, bound.IsConfined));
        var ground = Assert.Single(bound.Evidence);
        Assert.Equal(("A.read", null, "A.read", Source.IndexOf("effect confined", StringComparison.Ordinal)), (ground.DeclaredBy, ground.Premise, ground.Where, ground.Place?.Name.Start));
        var item = At(snapshot, Source.IndexOf("C.read", StringComparison.Ordinal) + 2);
        Assert.Equal((null, "A.read"), (item.Call!.Result, item.Call.Dispatch!.Slot));
        var declaration = At(snapshot, Source.IndexOf("override func read", StringComparison.Ordinal) + "override func ".Length).Declarations[0];
        Assert.Equal(new HoverSlot(true, "A.read", "completed", "pending"), declaration.Facts!.Slot);
    }

    // PLAN Q-1936: the same of a Type's Semantics, a call's static arguments, an omitted result and an inferred associated Type.
    [Fact]
    public void ATypesAndADeclarationsFactsStandBesideTheirText()
    {
        const string Text = "contract Source\n    associate Item\n    func take(self: ref/Self) -> Self.Item\nstruct Numbers\n    Self is Source\n    public func take(self: ref/Self) -> i32 => 1\n" +
            "func same<T>(x: ref/T) -> ref/T => x\nfunc two() => _ = same<i32>(2@ref)\n";
        var snapshot = HoverBuilder.Create(Create(Text));
        var type = At(snapshot, Text.IndexOf("ref/T)", StringComparison.Ordinal));
        Assert.Equal("ref — Shared, non-owning access to a value.", type.Semantics);
        Assert.Equal("Type: " + type.CopyType + "\nSemantics: " + type.Semantics, type.Use);
        Assert.Equal(["i32"], At(snapshot, Text.IndexOf("same<i32>", StringComparison.Ordinal)).Call!.StaticArguments);
        Assert.Equal("()", At(snapshot, Text.IndexOf("two", StringComparison.Ordinal)).Declarations[0].Facts!.ImplicitResult);
        var inferred = new HoverInference("Source", "Item", "i32", "take");
        Assert.Equal(inferred, Assert.Single(At(snapshot, Text.IndexOf("Numbers", StringComparison.Ordinal)).Declarations[0].Facts!.Inferred!));
        Assert.Equal(inferred, Assert.Single(At(snapshot, Text.LastIndexOf("take", StringComparison.Ordinal)).Declarations[0].Facts!.Inferred!));
    }

    // PLAN G1120 (D-888, review N3): a virtual Item called through a reference keeps its public contract, read below the callee's
    // acquisition layers (CallableCore) as every value call's Callable is.
    [Fact]
    public void AVirtualItemCalledThroughAReferenceRetainsThePublicContract()
    {
        var source = Source.Replace("    return operation(value)\n", "    let held = operation@ref\n    return held(value)\n", StringComparison.Ordinal);
        var snapshot = HoverBuilder.Create(Create(source));
        var rendered = HoverRenderer.Render(At(snapshot, source.IndexOf("held(value)", StringComparison.Ordinal)), false, HoverPlacement.Canonical).Body;
        Assert.Contains("Public slot: A.read", rendered);
        Assert.Contains("Available bound: confined", rendered);
    }

    [Fact]
    public void OverrideDeclarationsRetainTheirOwnDocumentationAndInheritedContract()
    {
        var snapshot = HoverBuilder.Create(Create(Source));
        var info = At(snapshot, Source.IndexOf("override func read", StringComparison.Ordinal) + "override func ".Length);
        Assert.Equal(2, info.Declarations.Length);
        Assert.Contains("Inherited public contract: A.read", info.Declarations[0].Details);
        var rendered = HoverRenderer.Render(info, false, HoverPlacement.Canonical).Body;
        Assert.Contains("B implementation.", rendered);
        Assert.Contains("Public contract.", rendered);
        Assert.Contains("effect confined", rendered);
        Assert.Contains("Ownership checks: pending", rendered);
    }

    // R6-check H6 (DECISIONS R5-M185): the ownership line reads the MIR of the latest analysis, completed when the function's body has no
    // merged problem; before an analysis it is pending (above), and hover never runs one.
    [Fact]
    public void OwnershipChecksReadTheLatestAnalysisMir()
    {
        var c = Create(Source);
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        var info = At(HoverBuilder.Create(c), Source.IndexOf("override func read", StringComparison.Ordinal) + "override func ".Length);
        Assert.Contains("Ownership checks: completed", HoverRenderer.Render(info, false, HoverPlacement.Canonical).Body);
    }

    // GR-1a (H0b §2.1; DECISIONS R5-M183): a body in which a construction record lies is not judged without a problem. The virtual
    // function's body holds the builder's body-budget refusal, ExpansionLimit_Kd at its second `F.f12()` (MirBuildTest.RefusalChain as
    // group F's members, since lookup from a Container never finds document-local functions, SPEC 6.1.1), the analysis's one row and no
    // Language record, so its line is pending (fail-before: completed, since a record's body is its class, never an ordinal). Before R7-C3e the carrier was G168's located Unsupported_Kd at a Field of a Place whose Type an identity premise
    // makes a struct, which R7-C3e builds at its premised Type (SPEC 8.2.3).
    [Fact]
    public void OwnershipChecksArePendingForABodyHoldingAConstructionRecord()
    {
        var text = "group F\n" + MirBuildTest.RefusalChain.Replace("func ", "    public func ", StringComparison.Ordinal) + "open struct A\n" +
            "    public virtual func read(self: objref/Self) -> i32\n        _ = F.f12()\n        return F.f12()\n()\n";
        var c = Create(text);
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        c.Analyze();
        var problem = Assert.Single(c.Problems);
        var at = text.LastIndexOf("F.f12()", StringComparison.Ordinal); // read's second call.
        Assert.Equal((DiagnosticCode.ExpansionLimit_Kd, at), (problem.Code, c.SyntaxOf(problem.Subject).Span.Start));
        Assert.DoesNotContain(c.Binding.Issues.Select(static x => x.Code).Append(problem.Code), MirBorrowsTest.IsLanguage);
        var info = At(HoverBuilder.Create(c), text.IndexOf("func read", StringComparison.Ordinal) + "func ".Length);
        Assert.Contains("Ownership checks: pending", HoverRenderer.Render(info, false, HoverPlacement.Canonical).Body);
    }

    // GR-1a (DECISIONS R5-M183): the analyses skip a body with a validator finding, so it is not judged and its line is pending
    // (fail-before: completed, no problem having its ordinal). No source program makes a finding, a builder defect, so the test injects
    // the fact as R5-M183's tests do.
    [Fact]
    public void OwnershipChecksArePendingForABodyWithAValidatorFinding()
    {
        var c = Create(Source);
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        foreach (var body in c.BuildMir().Bodies)
        {
            body.HasFinding |= body.Key.Decl?.Name == "read";
        }

        var info = At(HoverBuilder.Create(c), Source.IndexOf("override func read", StringComparison.Ordinal) + "override func ".Length);
        Assert.Contains("Ownership checks: pending", HoverRenderer.Render(info, false, HoverPlacement.Canonical).Body);
    }

    [Fact]
    public void AgreementIncludesTheDirectImplementationEvenWhenPresentationIsEqual()
    {
        var c = Create(Source);
        var offset = Source.IndexOf("base.read", StringComparison.Ordinal) + 5;
        var before = At(HoverBuilder.Create(c), offset);
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(x => x.CallOf() is { Kind: CalleeKind.Virtual, VirtualIsDirect: true }).CallOf()!;
        call.VirtualImplementation = call.VirtualSlot.Original;
        call.VirtualImplementingType = call.VirtualSlot.DeclaringType;
        var after = At(HoverBuilder.Create(c), offset) with { Call = before.Call };
        Assert.False(new HoverAgreement().Equal(new(default, before), new(default, after)));
    }

    [Fact]
    public void VirtualReferencesKeepTheBoundDeclaringTypeInAgreement()
    {
        const string Text = "open struct A<T>\n    public virtual func read(self: objref/Self) -> i32 => 1\nlet first = A<i32>.read\nlet second = A<string>.read\n()";
        var snapshot = HoverBuilder.Create(Create(Text));
        var first = At(snapshot, Text.IndexOf(".read", StringComparison.Ordinal) + 1);
        var second = At(snapshot, Text.LastIndexOf(".read", StringComparison.Ordinal) + 1);
        Assert.Contains("A<i32>.read", first.Use);
        Assert.Contains("A<string>.read", second.Use);
        Assert.False(new HoverAgreement().Equal(new(default, first), new(default, second with { Call = first.Call })));
    }

    [Fact]
    public void ContractEditsRevokeBoundsWithoutMutatingThePreviousSnapshot()
    {
        var c = Create(Source);
        var old = HoverBuilder.Create(c);
        var original = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsVirtual);
        var donor = Create(Source.Replace("        effect confined\n", string.Empty, StringComparison.Ordinal));
        var replacement = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsVirtual);
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(original.Parent!, original, replacement));
        c.Bind();
        var current = HoverBuilder.Create(c);
        var offset = Source.IndexOf("self.read", StringComparison.Ordinal) + 5;
        Assert.Contains("Available bound: confined", At(old, offset).Effects);
        Assert.Contains("Available bound: none", At(current, offset).Effects);
    }

    // SPEC 6.4.2 step 3, 8.11.4 (Z3-B1, the Front's C-475 C1): a call through an inherited Callable premise names the slot's clause, the
    // Statement's declaration and written premise, as the original's own call does; a premise in a virtual function is no public guarantee.
    // Derived<G> : Base<G, G> makes H's unbounded premise and F's bounded one one proposition, whichever is written first.
    [Theory]
    [InlineData("        H is Callable<() -> i32>\n        F is Callable<() -> i32>\n            effect confined\n")]
    [InlineData("        F is Callable<() -> i32>\n            effect confined\n        H is Callable<() -> i32>\n")]
    public void AnInheritedCallablePremisesEvidenceNamesTheSlotsClause(string premises)
    {
        var source = "open struct Base<F, H>\n    public init() => ()\n    public virtual func run(self: objref/Self, f: ref/F, h: ref/H) -> i32\n" + premises +
            "        effect confined\n        return f()\nstruct Derived<G> : Base<G, G>\n    override func run(self: objref/Self, f: ref/G, h: ref/G) -> i32\n" +
            "        return f()\n";
        var snapshot = HoverBuilder.Create(Create(source));
        string[] expected = ["Available bound: confined", "Declared by: Base.run", "Premise: F is Callable<() -> i32> effect confined (in Base.run)"];
        foreach (var call in new[] { source.IndexOf("f()", StringComparison.Ordinal), source.LastIndexOf("f()", StringComparison.Ordinal) })
        {
            Assert.Equal(expected, At(snapshot, call).Effects!.Split('\n').Select(static x => x.Trim()).Where(static x => x.StartsWith("Available bound:", StringComparison.Ordinal) ||
                x.StartsWith("Declared by:", StringComparison.Ordinal) || x.StartsWith("Premise:", StringComparison.Ordinal) || x.StartsWith("Public guarantee:", StringComparison.Ordinal)));
        }
    }

    // SPEC 8.11.4 (Z3-B1, the Front's C-475 C6): the same rule for a Contract premise of a virtual function: the call's evidence is the
    // premise in that function, never its public guarantee (dev 47a26bf9e printed "Public guarantee: Base.run").
    [Fact]
    public void AVirtualFunctionsContractPremiseIsNoPublicGuarantee()
    {
        const string source = "contract Reader\n    func read(self: ref/Self) -> i32\n        effect confined\nopen struct Base<T>\n    public init() => ()\n" +
            "    public virtual func run(self: objref/Self, x: ref/T) -> i32\n        T is Reader\n        effect confined\n        return x.read()\n";
        var effects = At(HoverBuilder.Create(Create(source)), source.LastIndexOf("read()", StringComparison.Ordinal)).Effects;
        Assert.Contains("Available bound: confined", effects);
        Assert.Contains("Premise: T is Reader effect confined (in Base.run)", effects);
        Assert.DoesNotContain("Public guarantee:", effects);
    }

    [Fact]
    [Trait("Purpose", "Allocation")]
    public void CachedVirtualFactsReleaseTheCompilerAndAllocateNothingOnRepeatedLookup()
    {
        var (snapshot, compilation) = Detached();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(compilation.TryGetTarget(out _));
        var document = snapshot.Documents[SourceIdentity.FromPath("main.kimi")];
        var state = new HoverState([new(new(SourceIdentity.FromPath("main.kimi"), UnitKind.Product, "test"), 1, document)], false, HoverPlacement.Canonical);
        using var text = new TextDocument(Source);
        var position = document.Source.GetSourceRange(new(Source.IndexOf("base.read", StringComparison.Ordinal) + 5, 4)).Start;
        Assert.Contains("Implementation: B.read", state.Find(text, position).Body);
        Assert.Equal(0, AllocationMeasurement.Measure(() => state.Find(text, position)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (HoverSnapshot Snapshot, WeakReference<Compilation> Compilation) Detached()
    {
        var c = Create(Source);
        return (HoverBuilder.Create(c), new(c));
    }

    private static Compilation Create(string text)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        c.CollectHover = true;
        c.CollectDocumentation = true;
        c.Kotonoha.AddSource(new("main.kimi", text));
        Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
        return c;
    }

    private static HoverInfo At(HoverSnapshot snapshot, int offset)
    {
        var document = snapshot.Documents[SourceIdentity.FromPath("main.kimi")];
        var index = document.Find(offset);
        Assert.True(index >= 0, $"Missing Hover at {offset}");
        return document.Entries[index].Info;
    }
}
