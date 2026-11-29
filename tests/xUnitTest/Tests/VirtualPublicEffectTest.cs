// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class VirtualPublicEffectTest
{
    [Theory]
    [InlineData("", false)]
    [InlineData("        effect confined\n", true)]
    public void OnlyTheOriginalDeclarationsPublishVirtualBounds(string clauses, bool confined)
    {
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public virtual func read(self: objref/Self) -> i32\n" + clauses + "        return 1\nstruct Derived : Base\n    override func read(self: objref/Self) -> i32 => 2\n()");
        var original = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsVirtual);
        Assert.Equal(confined, c.Binding.AvailableEffectBounds(original, null, c.Binding.ConstraintScope(original)));
        var implementation = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsOverride);
        Assert.False(c.Binding.AvailableEffectBounds(implementation, null, c.Binding.ConstraintScope(implementation)));
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void AReboundContractRevokesPreviouslyPublishedBounds()
    {
        const string Source = "open struct Base\n    public virtual func read(self: objref/Self) -> i32\n        effect confined\n        return 1\n()";
        var c = MinimalEmissionTest.Analyze(Source);
        var original = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsVirtual);
        Assert.True(c.Binding.AvailableEffectBounds(original, null, c.Binding.ConstraintScope(original)));
        var donor = MinimalEmissionTest.Analyze(Source);
        var replacement = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsVirtual);
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(original.Parent!, original, replacement));
        Assert.False(c.Binding.AvailableEffectBounds(original, null, c.Binding.ConstraintScope(original)));
        c.Bind();
        Assert.False(c.Binding.AvailableEffectBounds(original, null, c.Binding.ConstraintScope(original)));
        Assert.True(c.Binding.AvailableEffectBounds(replacement, null, c.Binding.ConstraintScope(replacement)));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RepeatedPublicBoundQueriesAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("open struct Base\n    public virtual func read(self: objref/Self) -> i32\n        effect confined\n        return 1\n()");
        var original = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), x => x.IsVirtual);
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Binding.AvailableEffectBounds(original, null, c.Binding.ConstraintScope(original))));
        Assert.True(valid);
    }

    // SPEC 8.11.1, 8.4.3 (R7-M164): A4's per-use read of an ancestor's bound through a bound reference (TypeIdentityTest's ef1c: Q<i32>'s
    // `(P<T>).value confined`) reads the declaration's table under the reference, with nothing kept per reference, and allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void RepeatedSubstitutedBoundQueriesAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("contract P<T>\n    func value(self: ref/Self, x: T) -> T\ncontract Safe\n    func run(self: ref/Self) -> i32\n        effect confined\ncontract Q<T>: P<T>\n    effect (P<T>).value confined\nstruct Wrapper<T>\n    T is Q<i32>\n    Self is Safe\n    let inner: T\n    public func run(self: ref/Self) -> i32\n        let x: i32 = 7\n        return self.inner.value(x)\n()");
        var definition = c.Binding.Semantics.SymbolOf(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>(), static x => x.Name == "run" && !x.IsRequirement))!;
        var call = c.Binding.CallOf(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>()))!;
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Binding.DispatchBounds(definition, call.Target, call.ConformingType, call.RequirementContract) == true));
        Assert.True(valid);
    }
}
