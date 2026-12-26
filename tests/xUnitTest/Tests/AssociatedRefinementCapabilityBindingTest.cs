// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Verification;
using Xunit;

namespace XunitTest;

public class AssociatedRefinementCapabilityBindingTest
{
    [Theory]
    [InlineData("Copy", false)]
    [InlineData("Copy", true)]
    [InlineData("Owned", false)]
    [InlineData("Owned", true)]
    public void AssociatedContractPremisesEntailIntrinsicAncestors(string capability, bool indirect)
    {
        var c = MinimalEmissionTest.Analyze("public contract Base: " + capability + "\n" + (indirect ? "public contract Trait: Base\n" : string.Empty) + "public contract Elements\n    associate Item is " + (indirect ? "Trait" : "Base") + "\ngroup G\n    func inspect<T>(value: T.Item)\n        T is Elements\n        ()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.True(c.Binding.Result.IsComplete);
        var function = Function(c);
        var type = function.Parameters[0].Type.TypeOf()!;
        Assert.Equal(ConstraintProof.Proven, capability == "Copy" ? c.Binding.ProveCopy(type, function) : c.Binding.ProveOwned(type, function));
        Assert.True(c.Bind().IsComplete);
        Assert.True(CompilationTestHelper.Reload(c).Bind().IsComplete);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothOuterAndRefinedContractPrerequisitesRemainRequired(bool outer)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(TargetProfile.Windows.Target));
        var condition = "\n    Source is Origin";
        c.Kotonoha.AddSource(new SourceDocument("Hello.kimi", "public contract Origin\npublic struct Source\npublic contract Trait: Copy" + (outer ? string.Empty : condition) + "\npublic contract Elements" + (outer ? condition : string.Empty) + "\n    associate Item is Trait\ngroup G\n    func inspect<T>(value: T.Item)\n        T is Elements\n        ()"));
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        var function = Function(c);
        Assert.Equal(ConstraintProof.Unknown, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(0, c.Binding.Bind(BindingMode.Provisional).InvalidCount);
        c.Kotonoha.AddSource(new SourceDocument("Generated.kimi", "public struct Source\n    Self is Origin"));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
    }

    [Theory]
    [InlineData("and", ConstraintProof.Proven)]
    [InlineData("or", ConstraintProof.Unknown)]
    public void RefinementDoesNotEliminateDisjunctions(string operation, ConstraintProof expected)
    {
        var c = MinimalEmissionTest.Analyze("public contract Trait: Copy\npublic contract Other\npublic contract Elements\n    associate Item is Trait " + operation + " Other\ngroup G\n    func inspect<T>(value: T.Item)\n        T is Elements\n        ()");
        Assert.True(c.Binding.Result.IsComplete);
        var function = Function(c);
        Assert.Equal(expected, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
    }

    [Theory]
    [InlineData("Copy")]
    [InlineData("Owned")]
    public void GenericCallsConsumeAssociatedRefinementEvidence(string capability)
    {
        var c = MinimalEmissionTest.Analyze("public contract Trait: " + capability + "\npublic contract Elements\n    associate Item is Trait\ngroup G\n    func take<U>()\n        U is " + capability + "\n        ()\n    func inspect<T>(value: T.Item)\n        T is Elements\n        take<T.Item>()");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.True(c.Binding.Result.IsComplete);
        var function = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G").Members.OfType<FunctionKoto>().Single(x => x.Name == "inspect");
        Assert.NotNull(Assert.IsType<InvocationKoto>(function.Body!.Items.Single()).CallOf());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void AssociatedRequirementsAreExpandedOnlyAsReferenced(int depth)
    {
        var type = "T.Item" + string.Concat(Enumerable.Repeat(".Next", depth));
        var c = MinimalEmissionTest.Analyze(ContractChain.Expand("public contract Trait[9]: Copy\n    associate Next is Trait\npublic contract Elements\n    associate Item is Trait\ngroup G\n    func inspect<T>(value: " + type + ")\n        T is Elements\n        ()"));
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.True(c.Binding.Result.IsComplete);
        var function = Function(c);
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmAssociatedRefinementProofsAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("public contract Trait: Copy\npublic contract Elements\n    associate Item is Trait\ngroup G\n    func inspect<T>(value: T.Item)\n        T is Elements\n        ()");
        var function = Function(c);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(ConstraintProof.Proven, c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete || c.Binding.ProveCopy(function.Parameters[0].Type.TypeOf()!, function) != ConstraintProof.Proven)
            {
                throw new InvalidOperationException("Associated refinement proof failed.");
            }
        }));
    }

    // PLAN G170: the inputs that Benchmark --premises measures (PremiseWorkloads): each has its SPEC outcome at every Bind and binds warm without
    // allocation; an edit program keeps its outcome through the edit of one premise and back, each seen by its Bind, whose index work differs.
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("depth")]
    [InlineData("width")]
    [InlineData("shared")]
    [InlineData("identity")]
    [InlineData("uses")]
    [InlineData("edit")]
    [InlineData("exhausted")]
    public void PremiseWorkloadsKeepTheirOutcomeAndRebindWithoutAllocation(string axis)
    {
        const int Size = 8;
        var code = PremiseWorkloads.Axes.Single(x => x.Axis == axis).Code;
        var c = CompilationTestHelper.ParseSuccess(PremiseWorkloads.Create(axis, Size));
        Assert.True(PremiseWorkloads.Holds(c, code), MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!PremiseWorkloads.Holds(c, code))
            {
                throw new InvalidOperationException("The workload lost its outcome.");
            }
        }));
        if (axis == "edit")
        {
            var edit = PremiseWorkloads.Edit(c, CompilationTestHelper.ParseSuccess(string.Empty), Size);
            var work = Work();
            for (var i = 0; i < 2; i++)
            {
                edit();
                var edited = Work();
                Assert.NotEqual(work, edited);
                work = edited;
            }
        }

        int Work()
        {
            var before = c.Binding.ClosureIndexWork;
            Assert.True(PremiseWorkloads.Holds(c, code), MinimalEmissionTest.Describe(c));
            return c.Binding.ClosureIndexWork - before;
        }
    }

    private static FunctionKoto Function(Compilation c)
        => c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "G").Members.OfType<FunctionKoto>().Single();
}
