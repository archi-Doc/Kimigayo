// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class AssociatedOriginRefinementTest
{
    private const string Declarations = "contract Parent\n    associate Item{origin a}\ncontract Child: Parent\n    associate Value\n    associate Parent.Item{_} is Value\nstruct S\n    Self is Child\n    associate Child.Value is i32\n";

    [Fact]
    public void RefinementFixesEveryAppliedOrigin()
    {
        var c = MinimalEmissionTest.Analyze(Declarations + "func f(x: ref{origin a}/i32) -> S.(Parent).Item{a} => 42");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var f = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "f");
        Assert.Same(BoundType.I32, f.ReturnType!.TypeOf());
    }

    [Fact]
    public void GenericRefinementNormalizesToStepIndependentItem()
    {
        var c = MinimalEmissionTest.Analyze(Declarations + "func f<T>(value: T.(Parent).Item{a}, source: ref{origin a}/T) -> T.(Child).Value\n    T is Child\n    return value@move");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void BorrowedRefinementMapsParameterNamesByPosition()
    {
        const string source = "contract Parent\n    associate Item{origin a}\ncontract Child: Parent\n    associate Parent.Item{origin b} is ref{b}/i32\nstruct S\n    Self is Child\nfunc f(value: ref{origin c}/i32) -> S.(Parent).Item{c} => value\nlet value = 7\nlet result = f(value@ref)\nrequire result == 7 else => $abort(\"refinement\")\nConsole.writeLine(\"refinement\")";
        ScalarEmissionTest.EmitFixture("AssociatedOriginRefinementBorrow", source, "refinement\n");
    }

    [Fact]
    public void EmitsInheritedConstantFamily()
        => ScalarEmissionTest.EmitFixture("AssociatedOriginRefinementConstant", Declarations + "func f(value: ref{origin a}/i32) -> S.(Parent).Item{a} => 42\nlet value = 7\nrequire f(value@ref) == 42 else => $abort(\"constant refinement\")\nConsole.writeLine(\"constant refinement\")", "constant refinement\n");

    [Theory]
    [InlineData("contract Parent\n    associate Item{origin a}\ncontract Child\n    associate Parent.Item{_} is i32")]
    [InlineData("contract Parent\n    associate Item{origin a}\ncontract Child: Parent\n    associate Parent.Item{_, _} is i32")]
    [InlineData("contract Parent\n    associate Item{origin a} is i32\ncontract Child: Parent\n    associate Parent.Item{_} is bool\nstruct S\n    Self is Child")]
    public void InvalidRefinementsAreRejected(string source)
    {
        ParseTestHelper.ParseSuccess(source);
        Assert.False(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);
    }
}
