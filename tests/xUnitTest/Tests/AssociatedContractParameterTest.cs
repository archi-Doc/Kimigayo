// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Xunit;

namespace XunitTest;

public class AssociatedContractParameterTest
{
    [Theory]
    [InlineData("ref", "U.(C<E>).Item{a}")]
    [InlineData("uniq", "U.(C<E>).Item{a}")]
    [InlineData("ref", "U.Item{a}")]
    public void BorrowedParameterFormation(string semantics, string result)
    {
        var transfer = semantics == "uniq" ? "@move" : string.Empty;
        var source = "contract C<E>\n    associate Item{origin a} is " + semantics + "{a}/E\nstruct S\n    Self is C<i32>\n    public init() => ()\nfunc f<U, E>(source: ref/U, value: " + semantics + "{origin a}/E) -> " + result + "\n    U is C<E>\n    return value" + transfer + "\nlet s = S.init()\nvar value = 42\nlet result = f(s@ref, value@" + semantics + ")\nrequire result == 42 else => $abort(\"borrow\")\nConsole.writeLine(\"borrow\")";
        ScalarEmissionTest.EmitFixture("AssociatedContractParameterBorrow" + semantics + (result.Contains(".(") ? "Qualified" : "Short"), source, "borrow\n");
    }

    [Theory]
    [InlineData(" for ref{a}/E", true)]
    [InlineData("", false)]
    public void ImplementationUsesOnlyTheSubstitutedPublicDomain(string domain, bool valid)
    {
        var c = MinimalEmissionTest.Analyze("contract C<E>\n    associate Item{origin a}" + domain + "\nstruct S<T>\n    Self is C<T>\n    associate C<T>.Item{origin b} is ref{b}/T");
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(!valid, c.Binding.Issues.Any(static x => x.Code == DiagnosticCode.InvalidOriginBinding_Kd));
    }

    [Theory]
    [InlineData("origin b outlives a", true)]
    [InlineData("", false)]
    [InlineData("origin a outlives b", false)]
    public void BorrowedTypeArgumentKeepsItsFormationConditions(string relation, bool valid)
    {
        var c = MinimalEmissionTest.Analyze("contract C<E>\n    associate Item{origin step} for ref{step}/E\nfunc f<U>(x: ref{origin a}/i32, y: ref{origin b}/i32) -> U.(C<ref{b}/i32>).Item{a}\n    U is C<ref{b}/i32>\n    " + relation + "\n    $abort(\"unused\")");
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void ParameterFamilyResultRetainsTheSourceLoan()
    {
        const string source = "contract C<E>\n    associate Item{origin a} is ref{a}/E\nstruct S\n    Self is C<i32>\nfunc f(value: ref{origin a}/i32) -> S.Item{a} => value\nvar value = 7\nlet result = f(value@ref)\nvalue = 9\nrequire result == 7 else => $abort(\"loan\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
    }

    [Theory]
    [InlineData("ref{a}/E", true)]
    [InlineData("E", false)]
    public void UnfixedFamilyChecksSubstitutedFormation(string input, bool valid)
    {
        var source = "contract C<E>\n    associate Item{origin a} for ref{a}/E\nfunc f<U, E>(value: " + input + ", other: ref{origin a}/i32) -> U.(C<E>).Item{a}\n    U is C<E>\n    $abort(\"unused\")";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(valid == c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("U.Item{a}")]
    [InlineData("U.(C<i32>).Item{a}")]
    public void FixedFamilySubstitutesBoundContractParameter(string result)
    {
        var source = "contract C<E>\n    associate Item{origin a} is E\nstruct S\n    Self is C<i32>\n    public init() => ()\nfunc f<U>(value: ref{origin a}/U) -> " + result + "\n    U is C<i32>\n    return 42\nlet s = S.init()\nrequire f(s@ref) == 42 else => $abort(\"family\")\nConsole.writeLine(\"family\")";
        ScalarEmissionTest.EmitFixture("AssociatedContractParameter" + (result.Contains(".(") ? "Qualified" : "Short"), source, "family\n");
    }

    [Fact]
    public void RefinedFamilySubstitutesAncestorParameter()
    {
        const string source = "contract C<E>\n    associate Item{origin a} is E\ncontract D<F>: C<F>\nstruct S\n    Self is D<i32>\n    public init() => ()\nfunc f<U>(value: ref{origin a}/U) -> U.(C<i32>).Item{a}\n    U is D<i32>\n    return 42\nlet s = S.init()\nrequire f(s@ref) == 42 else => $abort(\"ancestor\")\nConsole.writeLine(\"ancestor\")";
        ScalarEmissionTest.EmitFixture("AssociatedContractParameterAncestor", source, "ancestor\n");
    }

    [Theory]
    [InlineData("U.(C<string>).Item{a}", "C<i32>")]
    [InlineData("U.(C<i32, string>).Item{a}", "C<i32>")]
    [InlineData("U.(C<Missing>).Item{a}", "C<i32>")]
    [InlineData("U.(C<string>).Item{a}", "C<string>")]
    public void BoundReferenceChecksArgumentsAndEvidence(string result, string premise)
    {
        var source = "contract C<E>\n    associate Item{origin a} is E\nfunc f<U>(value: ref{origin a}/U) -> " + result + "\n    U is " + premise + "\n    return 42";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    [Fact]
    public void BoundReferenceStillChecksParameterConstraints()
    {
        const string source = "contract C<E>\n    E is Copy\n    associate Item{origin a} is E\nstruct S\n    Self is C<string>";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code is DiagnosticCode.UnprovenConstraint_Kd or DiagnosticCode.UnsatisfiedConstraint_Kd);
    }

    // SPEC 8.5.4, 8.6.3 (PLAN G3683): a family over another family gives that one its arguments in the order that it writes, on the requirement's and
    // on the implementation's side; a group, `owner/`, a root name or an outer Type changes nothing of it.
    [Theory]
    [InlineData("#", "#", "@")]
    [InlineData("(#)", "#", "@")]
    [InlineData("owner/#", "#", "@")]
    [InlineData("Option<#>", "Option<#>", ".Some(@)")]
    [InlineData("((#), i32)", "(#, i32)", "(@, 1)")]
    [InlineData("::Lent<#>", "Lent<#>", "Lent.init()")]
    public void AFamilyOverAFamilyKeepsTheOrderOfItsArguments(string required, string given, string value)
    {
        const string Head = "struct Lent<T>\n    public init() => ()\ncontract P\n    associate Two{origin a, origin b}\ncontract Q\n    associate View{origin a, origin b}\nstruct W<I>\n    I is P\n    Self is Q\n    associate Q.View{origin a, origin b} is I.(P).Two{b, a}\n    public init() => ()\n";
        const string Inputs = "self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32";
        foreach (var swapped in (bool[])[true, false])
        {
            var pair = swapped ? "(ref{b}/i32, ref{a}/i32)" : "(ref{a}/i32, ref{b}/i32)";
            var requirement = $"contract R: P\n    func get({Inputs}) -> {required.Replace("#", "W<Self>.(Q).View{a, b}")}\nstruct S\n    Self is R\n    associate P.Two{{origin p, origin q}} is (ref{{p}}/i32, ref{{q}}/i32)\n    public init() => ()\n    public func get({Inputs}) -> {given.Replace("#", pair)} => {value.Replace("@", swapped ? "(y, x)" : "(x, y)")}\n";
            OriginRelationDiagnosticTest.AssertRecords($"{required} {swapped}", Head + requirement, swapped ? string.Empty : "IncompatibleContractImplementation_Kd Self is R", null);
            var implementation = $"contract R<X>\n    X is P\n    func get({Inputs}, t: ref/X) -> {given.Replace("#", swapped ? "X.(P).Two{b, a}" : "X.(P).Two{a, b}")}\nstruct U<X>\n    X is P\n    Self is R<X>\n    public init() => ()\n    public func get({Inputs}, t: ref/X) -> {required.Replace("#", "W<X>.(Q).View{a, b}")} => $abort(\"\")\n";
            OriginRelationDiagnosticTest.AssertRecords($"implementation {required} {swapped}", Head + implementation, swapped ? string.Empty : "IncompatibleContractImplementation_Kd Self is R<X>", null);
        }
    }

    // The same place where the wrapper itself supplies an Origin and a projection stands below it: the Origin stays.
    [Theory]
    [InlineData("#", "#", "@")]
    [InlineData("(#)", "#", "@")]
    [InlineData("owner/(#)", "#", "@")]
    [InlineData("Option<(#)>", "Option<#>", ".Some(@)")]
    public void AWrapperOverAProjectionKeepsItsOrigin(string required, string given, string value)
    {
        const string Head = "struct G<T> {origin at}\n    public let v: T\n    public let r: ref{at}/i32\n    public init(v: T, r: ref{at}/i32)\n        self.v = v@move\n        self.r = r\ncontract Q\n    associate Out\ncontract P\n    associate Item\nstruct W<I>\n    I is P\n    Self is Q\n    associate Q.Out is I.(P).Item\n    public init() => ()\n";
        const string Inputs = "self: ref/Self, x: ref{origin a}/i32, y: ref{origin b}/i32";
        foreach (var valid in (bool[])[true, false])
        {
            var program = $"contract R: P\n    func get({Inputs}) -> {required.Replace("#", "G<W<Self>.(Q).Out>{a}")}\nstruct S\n    Self is R\n    associate P.Item is i32\n    public init() => ()\n    public func get({Inputs}) -> {given.Replace("#", valid ? "G<i32>{a}" : "G<i32>{b}")} => {value.Replace("@", valid ? "G<i32>.init(1, x)" : "G<i32>.init(1, y)")}\n";
            OriginRelationDiagnosticTest.AssertRecords($"{required} {valid}", Head + program, valid ? string.Empty : "IncompatibleContractImplementation_Kd Self is R", null);
        }
    }
}
