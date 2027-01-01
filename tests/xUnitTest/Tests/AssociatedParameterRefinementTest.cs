// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

public class AssociatedParameterRefinementTest
{
    [Theory]
    [InlineData("ref{other}/E.Element", true)]
    [InlineData("E.Element", false)]
    public void ProjectedReferentNeedsLifetimeEvidence(string input, bool valid)
    {
        var source = "contract A\n    associate Element\ncontract C<E is A>\n    associate Item{origin a} is ref{a}/E.Element\nfunc f<U is C<E>, E is A>(value: " + input + ", other: ref/i32) -> U.(C<E>).Item{other}\n    $abort(\"unused\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void ProjectedReferentExecutesThroughGenericCaller()
    {
        const string source = "contract A\n    associate Element\ncontract C<E is A>\n    associate Item{origin a} is ref{a}/E.Element\nstruct ElementSource\n    Self is A\n    associate Element is i32\nstruct S\n    Self is C<ElementSource>\n    public init() => ()\nfunc f<U is C<E>, E is A>(source: ref/U, element: ref/E, value: ref/E.Element) -> U.(C<E>).Item{value}\n    return value\nfunc call(value: ref/i32) -> ref{value}/i32\n    let source = S.init()\n    let element = ElementSource.init()\n    return f(source@ref, element@ref, value)\nlet value = 42\nrequire call(value@ref) == 42 else => $abort(\"projection\")\nConsole.writeLine(\"projection\")";
        ScalarEmissionTest.EmitFixture("AssociatedProjectedParameter", source.Replace("    associate Element is i32\n", "    associate Element is i32\n    public init() => ()\n", StringComparison.Ordinal), "projection\n");
    }

    [Theory]
    [InlineData("let value: i32 = 42\naccept(value, marker@ref)", true)]
    [InlineData("let value = \"wrong\"\naccept(value@ref, marker@ref)", false)]
    [InlineData("let value: i32 = 42\nonly(value)", false)]
    public void ProjectedInputsAreCheckedAfterReceiverInference(string call, bool valid)
    {
        var source = "contract A\n    associate Element\nstruct S\n    Self is A\n    associate Element is i32\n    public init() => ()\nfunc accept<T is A>(value: ref/T.Element, marker: ref/T)\n    ()\nfunc only<T is A>(value: ref/T.Element)\n    ()\nlet marker = S.init()\n" + call;
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void UnrelatedProjectedInputsCannotBeUnified()
    {
        const string source = "contract A\n    associate Element\nfunc accept<T is A>(value: ref/T.Element, marker: ref/T)\n    ()\nfunc caller<T is A, U is A>(value: ref/T.Element, marker: ref/U)\n    accept(value, marker)";
        Assert.False(MinimalEmissionTest.Analyze(source).Binding.Result.IsComplete);
    }

    [Theory]
    [InlineData(" for ref{a}/E", true)]
    [InlineData("", false)]
    public void RefinedContractUsesSubstitutedFormationDomain(string domain, bool valid)
    {
        var source = "contract C<E>\n    associate Item{origin a}" + domain + "\ncontract D<F>: C<F>\n    associate C<F>.Item{origin b} is ref{b}/F";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(!valid, c.Binding.Issues.Any(static x => x.Code == DiagnosticCode.InvalidOriginBinding_Kd));
    }

    [Theory]
    [InlineData("T.(C<E>).Item{value}")]
    [InlineData("T.Item{value}")]
    public void BorrowedRequirementSubstitutesParameterAndOrigin(string result)
    {
        var source = "contract C<E>\n    associate Item{origin step} is ref{step}/E\n    func borrow(self: ref/Self, value: ref/E) -> Self.Item{value}\nstruct S\n    Self is C<i32>\n    public init() => ()\n    public func borrow(self: ref/Self, value: ref/i32) -> ref{value}/i32 => value\nfunc relay<T is C<E>, E>(source: ref/T, value: ref/E) -> " + result + "\n    return source.borrow(value)\nlet s = S.init()\nvar value = 7\nlet result = relay(s@ref, value@ref)\nrequire result == 7 else => $abort(\"witness\")\nConsole.writeLine(\"witness\")";
        ScalarEmissionTest.EmitFixture("AssociatedParameterWitness" + (result.Contains(".(") ? "Qualified" : "Short"), source, "witness\n");
    }

    // SPEC 8.6.1: a family of a generic Contract is identified by its bound reference, so a parameter conforming to C<i32>
    // and C<i64> keeps `T.(C<i32>).Item{a}` and `T.(C<i64>).Item{a}` apart, and the instance uses the matching witness.
    private const string TwoFamilies = "contract C<E>\n    associate Item{origin a}\n    func borrow(self: ref/Self, value: ref/E) -> Self.Item{value}\n" +
        "struct S\n    Self is C<i32>\n    Self is C<i64>\n    associate C<i32>.Item{origin a} is ref{a}/i32\n    associate C<i64>.Item{origin a} is ref{a}/i64\n    public init() => ()\n" +
        "    public func borrow(self: ref/Self, value: ref/i32) -> ref{value}/i32 => value\n    public func borrow(self: ref/Self, value: ref/i64) -> ref{value}/i64 => value\n";

    [Fact]
    public void FamiliesOfDistinctBoundReferencesStayDistinct()
    {
        const string Use = "func relay<T is C<i32> and C<i64>> {origin a} (source: ref/T, small: ref{a}/i32, large: ref{a}/i64) -> T.(C<i64>).Item{a}\n" +
            "    let first: T.(C<i32>).Item{a} = source.borrow(small)\n    return source.borrow(large)\n" +
            "let s = S.init()\nvar small: i32 = 7\nvar large: i64 = 9\nlet b = relay(s@ref, small@ref, large@ref)\nrequire b == 9 else => $abort(\"relay\")\nConsole.writeLine(\"families\")";
        ScalarEmissionTest.EmitFixture("AssociatedParameterTwoFamilies", TwoFamilies + Use, "families\n");
    }

    [Fact]
    public void AFamilyOfAnotherBoundReferenceIsRejected()
    {
        const string Mixed = "func mix<T is C<i32> and C<i64>>(source: ref/T, large: ref/i64) -> T.(C<i32>).Item{large}\n    return source.borrow(large)\n";
        var c = MinimalEmissionTest.Analyze(TwoFamilies + Mixed);
        Assert.False(c.Binding.Result.IsComplete);
    }

    [Theory]
    [InlineData("C<i32>", "i32", true)]
    [InlineData("C<i32>", "string", false)]
    public void RefiningContractKeepsBoundFamilyIdentity(string constraint, string result, bool valid)
    {
        var source = "contract C<E>\n    associate Item{origin a} is E\ncontract D<F>: C<F>\nfunc f<U is D<i32>> {origin a} (source: ref{a}/U, value: U.(" + constraint + ").Item{a}) -> " + result + "\n    return value";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }
}
