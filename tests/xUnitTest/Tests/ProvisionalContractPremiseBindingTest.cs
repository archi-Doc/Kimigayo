// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class ProvisionalContractPremiseBindingTest
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PendingRefinementDoesNotSupplyEvidence(bool indirect, bool independent)
    {
        var c = Parse("public contract Origin\npublic struct Source\npublic contract Marker: Copy\n    Source is Origin\n" + (indirect ? "public contract Child: Marker\n" : string.Empty) + "group G\n    func inspect<T>(value: T)\n        T is " + (indirect ? "Child" : "Marker") + (independent ? "\n        T is Copy" : string.Empty) + "\n        ()");
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        var function = Function(c);
        Assert.Equal(independent ? ConstraintProof.Proven : ConstraintProof.Unknown, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
        c.Kotonoha.AddSource(new SourceDocument("Generated.kimi", "public struct Source\n    Self is Origin"));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    // SPEC 8.2.3: a Contract in a declaration whose own clause is pending is no evidence. Box's check reads S.K before S is left pending, so
    // an answer kept in the pass (SourceStates' standingContracts) ends there.
    [Fact]
    public void AContractInAPendingDeclarationDoesNotSupplyEvidence()
    {
        var c = Parse("public contract Origin\npublic struct Source\npublic struct S\n    Source is Origin\n    public contract K: Copy\npublic struct Box<U>\n    U is S.K\n    Self is Copy\n    var x: U\ngroup G\n    func inspect<T>(value: T)\n        T is S.K\n        ()");
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        var function = Function(c);
        Assert.Equal(ConstraintProof.Unknown, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
        c.Kotonoha.AddSource(new SourceDocument("Generated.kimi", "public struct Source\n    Self is Origin"));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASecondValidRefinementKeepsItsEvidence(bool reverse)
    {
        var constraints = reverse ? "T is Ready\n        T is Pending" : "T is Pending\n        T is Ready";
        var c = Parse("public contract Origin\npublic struct Source\npublic contract Pending: Copy\n    Source is Origin\npublic contract Ready: Copy\ngroup G\n    func inspect<T>(value: T)\n        " + constraints + "\n        ()");
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(Function(c).Parameters[0].Type.TypeOf()!, Function(c)));
    }

    [Fact]
    public void PendingPositiveEvidenceDoesNotContradictANegativeInput()
    {
        var c = Parse("public contract Origin\npublic struct Source\npublic contract Marker: Copy\n    Source is Origin\ngroup G\n    func inspect<T>(value: T)\n        T is Marker\n        T is not Copy\n        ()");
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        Assert.Equal(ConstraintProof.Refuted, c.Binding.ProveCopy(Function(c).Parameters[0].Type.TypeOf()!, Function(c)));
        c.Kotonoha.AddSource(new SourceDocument("Generated.kimi", "public struct Source\n    Self is Origin"));
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(ConstraintProof.Error, c.Binding.ProveCopy(Function(c).Parameters[0].Type.TypeOf()!, Function(c)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CallsRequireCurrentlyAvailableDerivedEvidence(bool independent)
    {
        var c = Parse("public contract Origin\npublic struct Source\npublic contract Marker: Copy\n    Source is Origin\ngroup G\n    func take<T>()\n        T is Copy\n        ()\n    func inspect<T>(value: T)\n        T is Marker" + (independent ? "\n        T is Copy" : string.Empty) + "\n        take<T>()");
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        var function = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G").Members.OfType<FunctionKoto>().Single(x => x.Name == "inspect");
        var invocation = Assert.IsType<InvocationKoto>(function.Body!.Items.Single());
        Assert.Equal(independent, invocation.CallOf() is not null);
        c.Kotonoha.AddSource(new SourceDocument("Generated.kimi", "public struct Source\n    Self is Origin"));
        Assert.True(c.Bind().IsComplete);
        Assert.NotNull(invocation.CallOf());
    }

    [Theory]
    [InlineData("Copy")]
    [InlineData("not Copy")]
    [InlineData("Copy and Owned")]
    public void AssociatedRequirementsRetainTheirDefiningContract(string requirement)
    {
        var c = Parse("public contract Origin\npublic struct Source\npublic contract Marker\n    Source is Origin\n    associate Element is " + requirement + "\ngroup G\n    func inspect<T>(value: T.Element)\n        T is Marker\n        ()");
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        var function = Function(c);
        Assert.Equal(ConstraintProof.Unknown, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
        c.Kotonoha.AddSource(new SourceDocument("Generated.kimi", "public struct Source\n    Self is Origin"));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(requirement == "not Copy" ? ConstraintProof.Refuted : ConstraintProof.Proven, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmProvenanceRevalidationAllocatesNothing()
    {
        var c = Parse("public contract Origin\npublic struct Source\npublic contract Marker: Copy\n    Source is Origin\ngroup G\n    func inspect<T>(value: T)\n        T is Marker\n        ()");
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (c.Binding.Bind(BindingMode.Provisional).InvalidCount != 0)
            {
                throw new InvalidOperationException("Pending premise became invalid.");
            }
        }));
    }

    private static Compilation Parse(string source)
    {
        var c = CompilationTestHelper.Parse(source, "Hello.kimi");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        return c;
    }

    private static FunctionKoto Function(Compilation c)
        => c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G").Members.OfType<FunctionKoto>().Single();
}
