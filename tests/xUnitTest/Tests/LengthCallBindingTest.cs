// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class LengthCallBindingTest
{
    private const string Keep = "func keep<length N, T>(value: [N of T]) -> [N of T] => value@move\n";

    [Theory]
    [InlineData("keep<2, i32>(a)", 2)]
    [InlineData("keep(a)", 2)]
    [InlineData("keep<(1 + 1), i32>(a)", 2)]
    [InlineData("keep<0, i32>([])", 0)]
    [InlineData("keep([1, 2])", 2)]
    public void SubstitutesLengthsIndependentlyOfTypes(string expression, long length)
    {
        var c = MinimalEmissionTest.Analyze(Keep + "let a: [2 of i32] = [1, 2]\nlet result = " + expression);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Equal(BoundTypeKind.FixedArray, call.TypeOf()!.Kind);
        Assert.Equal(length, call.TypeOf()!.Length);
        Assert.Same(BoundType.I32, call.TypeOf()!.Components[0]);
        Assert.NotNull(call.CallOf());
        Assert.Null(call.CallOf()!.TypeArguments[0]);
        Assert.Same(BoundType.I32, call.CallOf()!.TypeArguments[1]);
        Assert.Equal(length, call.CallOf()!.LengthArguments[0]!.Value);
        Assert.Null(call.CallOf()!.LengthArguments[1]);
    }

    [Theory]
    [InlineData("let N: isize = 2\nlet a: [2 of i32] = [1, 2]\nlet result = keep<N, i32>(a)")]
    [InlineData("group Sizes\n    public let N: isize = 2\nlet a: [2 of i32] = [1, 2]\nlet result = keep<Sizes.N, i32>(a)")]
    [InlineData("func forward<length M, U>(a: [M of U]) -> [M of U] => keep<M, U>(a@move)")]
    [InlineData("func forward<length M, U>(a: [M of U]) -> [M of U] => keep(a@move)")]
    [InlineData("let result: [0 of i32] = keep([])")]
    public void UsesConstantsCallerSlotsAndExpectedTypes(string source)
    {
        var c = MinimalEmissionTest.Analyze(Keep + source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("func f<length N>(a: [(N + 1) of i32]) -> [(1 + N) of i32] => a\nlet x = f<1>([1, 2])")]
    [InlineData("func f<length N>(a: [(N * 2) of i32], b: [N of i32]) => ()\nlet a: [4 of i32] = [1, 2, 3, 4]\nlet b: [2 of i32] = [1, 2]\nf(a, b)")]
    [InlineData("func f<length N>(a: [(N - 1) of i32]) => ()\nf<1>([])")]
    [InlineData("func f<length N>(a: [(N - 1) of i32])\n    let local: [(N - 1) of i32]\nf<1>([])")]
    public void ChecksFormationAfterAllInputEvidence(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("func f<length N>(a: [(N - 1) of i32]) => ()\nf<0>([])")]
    [InlineData("func f<length N>(a: [(N / 0) of i32]) => ()\nf<2>([])")]
    [InlineData("func f<length N>() -> [(N + 1) of i32] => $abort(\"unused\")\nf<9223372036854775807>()")]
    [InlineData("func f<length N>()\n    let local: [(N - 1) of i32]\nf<2>()")]
    [InlineData("func f<length N>(a: [(N - 1) of i32]) => ()\nfunc bad<length M>(a: [M of i32]) => f<M>(a)")]
    [InlineData("func f<length N>(a: [N of i32], b: [N of i32]) => ()\nf([1], [1, 2])")]
    [InlineData("func f<length N>(a: [(N * 2) of i32]) => ()\nf([1, 2])")]
    [InlineData("func f<length N>(a: [N of i32]) => ()\nlet a = [1, 2]\nf(a)")]
    public void RejectsInvalidOrUnprovedFormation(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }

    [Theory]
    [InlineData("keep<1, i32>(a)")]
    [InlineData("keep<i32, 2>(a)")]
    [InlineData("keep<(-1), i32>(a)")]
    [InlineData("keep<(1 / 0), i32>(a)")]
    [InlineData("keep<9223372036854775808, i32>(a)")]
    [InlineData("keep<2>(a)")]
    public void RejectsInvalidLengthArguments(string expression)
    {
        var c = MinimalEmissionTest.Analyze(Keep + "let a: [2 of i32] = [1, 2]\nlet result = " + expression);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Null(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>()).CallOf());
        using var writer = new StringWriter();
        Assert.False(c.Generate(writer));
        Assert.Empty(writer.ToString());
    }

    [Theory]
    [InlineData("func f<length N>(a: [N of i32]) => ()\nfunc f<T>(a: T) => ()\nf<2>([1, 2])")]
    [InlineData("func f<length N>(a: [N of i32]) => ()\nfunc f<T>(a: T) => ()\nf<i32>(1)")]
    [InlineData("func f<length N>(a: [(N - 1) of i32]) => ()\nfunc f<length N>(a: [N of i32]) => ()\nf<0>([])")]
    [InlineData("func f<length N>(a: [N of i32]) => ()\nfunc f<length N>(a: [N of string]) => ()\nf([1, 2])")]
    public void KeepsLengthEvidenceLocalToEachCandidate(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.NotNull(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>()).CallOf());
    }

    [Theory]
    [InlineData("func f<length N>(a: [(N - 1) of i32]) => ()\nfunc f<length N>(a: [N of i32]) => ()\nf<1>([])", true)]
    [InlineData("func f<length N, T>(a: [N of T])\n    T is Copy\nf<1, string>([\"x\"])", false)]
    [InlineData("func f<length N, T>(a: [N of T])\n    T is Copy\nf<1, i32>([1])", true)]
    [InlineData("func f<length N>(a: [N of i32]) => ()\nfunc f<length M>(a: [M of i32]) => ()\nf<1>([1])", false)]
    [InlineData("func f<length N>() => ()\nlet N = 2\nf<N>()", true)]
    [InlineData("func f<length N>() => ()\nvar N = 2\nf<N>()", false)]
    [InlineData("func f<length N>() => ()\ngroup Sizes\n    private let N: isize = 2\nf<Sizes.N>()", false)]
    [InlineData("struct Size\nlet Size: isize = 2\nfunc f<T>() => ()\nf<Size>()", true)]
    [InlineData("struct Size\nlet Size: isize = 2\nfunc f<length N>() => ()\nf<Size>()", true)]
    [InlineData("struct Size\nlet Size: isize = 2\nfunc f<T>() => ()\nf<((Size))>()", true)]
    [InlineData("struct Size\nlet Size: isize = 2\nfunc f<length N>() => ()\nf<((Size))>()", true)]
    public void PreservesConstraintsAndLookup(string source, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(valid, c.Binding.Result.IsComplete);
    }

    [Fact]
    public void DoesNotSilentlySelectOneNamespaceAcrossDifferentSlotKinds()
    {
        var c = MinimalEmissionTest.Analyze("struct Size\nlet Size: isize = 2\nfunc f<T>() => ()\nfunc f<length N>() => ()\nf<Size>()");
        Assert.False(c.Binding.Result.IsComplete);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Null(call.CallOf());
        Assert.Equal(BindingRequirement.Unsupported, call.FailureOf());
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void RebindingRevokesChangedLengthAndReusesCallStorage()
    {
        var c = MinimalEmissionTest.Analyze(Keep + "let a: [2 of i32] = [1, 2]\nkeep<2, i32>(a)");
        Assert.True(c.Binding.Result.IsComplete);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        var plan = call.CallOf();
        var generic = Assert.IsType<GenericsKoto>(call.Method);
        var original = generic.TypeArguments[0];
        var donor = MinimalEmissionTest.Analyze("3");
        var replacement = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<NumberLiteralKoto>());
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(generic, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.Null(call.CallOf());
        Assert.True(KotoHelper.Replace(generic, replacement, original));
        Assert.True(c.Bind().IsComplete);
        Assert.Same(plan, call.CallOf());
        Assert.Equal(2, call.CallOf()!.LengthArguments[0]!.Value);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void ReloadAndWarmRebindingRetainSeparateSubstitutions()
    {
        var c = MinimalEmissionTest.Analyze(Keep + "let a: [2 of i32] = [1, 2]\nkeep<2, i32>(a)\nkeep(a)");
        Assert.True(c.Binding.Result.IsComplete);
        var restored = Compilation.CreateForTest();
        Assert.True(restored.Prepare(TargetProfile.Windows.Target));
        var tree = restored.Kotonoha;
        Tinyhand.TinyhandSerializer.DeserializeObject(Tinyhand.TinyhandSerializer.Serialize(c.Kotonoha), ref tree);
        Assert.NotNull(tree);
        tree.OnDeserialized(restored);
        Assert.True(restored.Bind().IsComplete);
        Assert.All(KotoTree.Walk(restored.Kotonoha.RootKoto).OfType<InvocationKoto>(), call => Assert.Equal(2, call.CallOf()!.LengthArguments[0]!.Value));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Length call Binding failed.");
            }
        }));
    }

    // SPEC 4.4.2's normalization: a commutative length's operands in CompareLength's order (a constant before a slot, in either spelling),
    // interned without allocating on a warm rebind (PLAN G712: comparing the operations boxed both, 48 B a comparison).
    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("func reordered<length N>(value: [(N + 4) of u8]) -> [(4 + N) of u8] => value\n\nfunc f<length N>(a: [(N + 1) of u8])\n    let k: isize = N + 1\n    let b: [k of u8] = a")]
    [InlineData("func f<length N>(a: [(N + 1) of u8]) => ()")]
    public void WarmRebindingInternsCommutativeLengthsWithoutAllocation(string source)
    {
        var c = MinimalEmissionTest.Analyze(source, output: OutputKind.Library);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.All(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FixedArrayTypeKoto>(), x => Assert.True(x.TypeOf()!.LengthExpression is { Operation: LengthOperation.Add, Left.IsConstant: true, Right.Operation: LengthOperation.Parameter }));
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Length normalization Binding failed.");
            }
        }));
    }
}
