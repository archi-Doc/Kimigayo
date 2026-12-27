// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class AssociatedInferenceBoundaryTest
{
    [Theory]
    [InlineData("func read<length N>(value: [N of i32]) -> Self.Item", "public func read<length M>(value: [M of i32]) -> [M of i32] => value", false)]
    [InlineData("func read() -> [2 of Self.Item]", "public func read() -> [3 of i32] => [1, 2, 3]", false)]
    [InlineData("func read() -> Self.Item", "public func read() -> Box<string> => $abort(\"unused\")", true)]
    public void EscapingLengthsBodyResultsShapeAndFormationCannotSupplyValidEvidence(string requirement, string implementation, bool verified)
    {
        var c = CompilationTestHelper.ParseSuccess("struct Box<T>\n    T is i32\ncontract C\n    associate Item\n    " + requirement + "\nstruct S\n    Self is C\n    " + implementation);
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(verified, Definition(c).IsVerified);
    }

    [Fact]
    public void FamiliesRequireSpecifications()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Item{origin step} for ref{step}/Self\n    func read(self: ref{origin step}/Self) -> Self.Item{step}\nstruct S\n    Self is C\n    public func read(self: ref/Self) -> i32 => 1");
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c).IsVerified);
    }

    [Fact]
    public void SymbolicPublicProjectionsRemainComplete()
    {
        Bound("contract Source\n    associate Element\ncontract C\n    associate Item\n    func read() -> Self.Item\nstruct S<T>\n    T is Source\n    Self is C\n    public func read() -> [2 of T.(Source).Element] => $abort(\"unused\")");
    }

    [Fact]
    public void BadUnitBodyDoesNotChangeItsDeclaredResult()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Item\n    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() => return 1");
        Assert.False(c.Bind().IsComplete);
        Assert.Same(BoundType.Unit, Assert.Single(Definition(c).AssociatedTypes).Value);
    }

    [Fact]
    public void IndependentWholeFunctionResultsAgree()
    {
        Bound("contract C\n    associate Item\n    func read() -> Self.Item\n    func other() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> (ref/i32) -> ref/i32 => $abort(\"unused\")\n    public func other() -> (ref/i32) -> ref/i32 => $abort(\"unused\")");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitAndInferredNestedFunctionTypesUseTheSameIdentity(bool explicitBinding)
    {
        Bound("contract C\n    associate Item\n    func read() -> Self.Item\n    func other() -> Self.Item\nstruct S\n    Self is C\n" +
            (explicitBinding ? "    associate C.Item is Option<(ref/i32) -> ref/i32>\n" : string.Empty) +
            "    public func read() -> Option<(ref/i32) -> ref/i32> => .None\n    public func other() -> Option<(ref/i32) -> ref/i32> => .None");
    }

    [Fact]
    public void SourceModulesPublishCompletedBindings()
    {
        var c = ModuleBindingTest.Create("func read() -> Lib.S.(Lib.C).Item => Lib.S.read()\npublic func main() => ()", "public contract C\n    associate Item\n    func read() -> Self.Item\npublic struct S\n    Self is C\n    public func read() -> i32 => 42");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void DisplayLimitsKeepTheCauseAndExplicitSpecificationLocation()
    {
        var name = "Contract" + new string('x', 256);
        const string path = "bounded-inference.kimi";
        var source = "contract " + name + "\n    associate Item\n    func read<T>(value: T) -> Self.Item\nstruct S\n    Self is " + name + "\n    public func read<U>(value: U) -> U => value";
        var c = CompilationTestHelper.ParseSuccess(source, path);
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var error = Assert.Single(c.Diagnostics.Finalize(rejected: true).Diagnostics, static x => x.Code == "AssociatedTypeInferenceFailed_Kd");
        var identity = Assert.Single(error.Reason!, static x => x.Name == "associated");
        Assert.True(identity.Value.Length <= DiagnosticLimits.ValueLength);
        Assert.EndsWith(".Item", identity.Value, StringComparison.Ordinal);
        Assert.Contains(error.Reason!, static x => x.Name == "reason" && x.Value.Contains("outside the conformance scope", StringComparison.Ordinal));
        Assert.Contains(error.Related!, static x => x.Role == "associated");
        Assert.Contains(error.Related!, static x => x.Role == "binder");
        Assert.Equal(source.IndexOf("Self is", StringComparison.Ordinal), error.Span!.Value.Start);
    }

    [Fact]
    public void DistinctBoundContractsDoNotShareTheirResults()
    {
        var c = Bound("contract C<T>\n    associate Item\n    func read(value: T) -> Self.Item\nstruct S\n    Self is C<i32> and C<bool>\n    public func read(value: i32) -> i32 => value\n    public func read(value: bool) -> bool => value");
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var clause = Assert.Single(type.ConstraintNodes).ConstraintOf()!;
        var left = c.Binding.GetConformanceDefinition(type.TypeOf()!, clause.Left!.Contract!)!;
        var right = c.Binding.GetConformanceDefinition(type.TypeOf()!, clause.Right!.Contract!)!;
        Assert.Equal("i32", Assert.Single(left.AssociatedTypes).Value.Name);
        Assert.Equal("bool", Assert.Single(right.AssociatedTypes).Value.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MergedFragmentsFreezeAllConformancesTogether(bool reverse)
    {
        const string contracts = "contract C\n    associate Item\n    func read() -> Self.Item\ncontract D\n    associate Output\n    func make() -> Self.Output\n";
        const string first = "struct S\n    Self is C\n    Self is D\n    public func read() -> i32 => 1\n";
        const string second = "struct S\n    public func make() -> Self.(C).Item => 1\n";
        var c = CompilationTestHelper.ParseSuccess(contracts);
        c.Kotonoha.AddSource(new(reverse ? "z.kimi" : "a.kimi", reverse ? second : first));
        c.Kotonoha.AddSource(new(reverse ? "a.kimi" : "z.kimi", reverse ? first : second));
        Assert.Empty(TestDiagnostics.Of(c));
        Assert.False(c.Bind().IsComplete);
        Assert.True(Definition(c).IsVerified);
        Assert.False(Definition(c, "D").IsVerified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InheritedMappingKeepsTheBaseTypeAndWitness(bool newConformance)
    {
        var c = Bound("contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\nopen struct Base<T>\n" +
            (newConformance ? string.Empty : "    Self is C\n") +
            "    public func read(self: ref/Self) -> T => $abort(\"unused\")\nstruct S: Base<i32>\n" +
            (newConformance ? "    Self is C\n" : string.Empty));
        Assert.Equal("i32", Assert.Single(Definition(c).AssociatedTypes).Value.Name);
        Assert.NotEmpty(Definition(c).Paths.SelectMany(static x => x.InferenceEvidence));
    }

    // R6-check H5 (DECISIONS R5-M185): a base's witness over its effect bound is A4's record, at the base's conformance and at the inheriting
    // S, so check rejects the program (a layer move of the record from Binding, DECISIONS Q13; H3b round 0).
    [Fact]
    public void AFailedBaseWitnessCannotLeaveAnInheritedCertificate()
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Item\n    func read(self: ref/Self) -> Self.Item\n        effect confined\nopen struct Base\n    Self is C\n    public func read(self: ref/Self) -> i32\n        Console.writeLine(\"effect\")\n        return 1\nstruct S: Base");
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.False(c.Accepts);
        Assert.Equal(
            ["IncompatibleContractImplementation_Kd Self is C", "IncompatibleContractImplementation_Kd Base"],
            c.Problems.Select(x => $"{x.Code} {c.SyntaxOf(x.Subject)}"));
    }

    // R6-check H5 (DECISIONS R5-M185): Binding checks no effect bound, so an implementation over its bound leaves its path,
    // and the associated evidence inferred through it, verified across rebinds (Binding.Contracts invalidates the evidence of the paths it
    // rejects; the repeated invalidation after the old check went with it), and the MIR's A4 rejects the program at the obligation. It
    // re-points LateEffectFailureInvalidatesSharedAndExternalEvidence (a layer move of the record, DECISIONS Q13; H3b round 0).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEffectBoundOverrunLeavesTheEvidenceToTheMir(bool external)
    {
        const string contracts = "contract P\n    associate Item\ncontract C: P\n    func read() -> Self.Item\n        effect confined\n";
        var c = MinimalEmissionTest.Analyze(contracts + (external
            ? "struct Origin\n    Self is C\n    public func read() -> i32\n        Console.writeLine(\"effect\")\n        return 1\ncontract D\n    associate Value\n    func make() -> Self.Value\nstruct S\n    Self is D\n    public func make() -> Origin.(P).Item => 1"
            : "struct S\n    Self is C and P\n    public func read() -> i32\n        Console.writeLine(\"effect\")\n        return 1"));
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.True(Definition(c, external ? "D" : "P").IsVerified);
        Assert.False(c.Accepts);
        Assert.Equal(DiagnosticCode.IncompatibleContractImplementation_Kd, Assert.Single(c.Problems).Code);
        Assert.True(c.Bind().IsComplete);
        Assert.True(Definition(c, external ? "D" : "P").IsVerified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RemovingExplicitEvidenceCannotReuseTheOldFrozenBasis(bool restore)
    {
        var c = Bound("contract C\n    associate Item\n    func read() -> Self.Item\ncontract D\n    associate Output\n    func make() -> Self.Output\nstruct S\n    Self is C and D\n    associate C.Item is i32\n    public func read() -> i32 => 1\n    public func make() -> Self.(C).Item => 1");
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var explicitClause = type.Members.OfType<IsKoto>().Single(x => x.IsAssociatedConstraint);
        var replacement = CompilationTestHelper.ParseSuccess("struct R\n    let unrelated: i32 = 1").Kotonoha.RootKoto.NestedContainers.Single().Members.OfType<VariableKoto>().Single();
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(type, explicitClause, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c, "D").IsVerified);
        if (restore)
        {
            Assert.True(KotoHelper.Replace(type, replacement, explicitClause));
            Assert.True(c.Bind().IsComplete, Describe(c));
            Assert.True(Definition(c, "D").IsVerified);
        }
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData("    func read<T>(value: T) -> Self.Item\nstruct S\n    Self is C\n    public func read<U>(value: U) -> U => value")]
    [InlineData("    func read() -> Self.Item\nstruct S\n    Self is C\n    public func read() -> R.(C).Item => $abort(\"x\")\nstruct R\n    Self is C\n    public func read() -> S.(C).Item => $abort(\"x\")")]
    public void RejectedWarmInferenceReusesStorage(string definitions)
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    associate Item\n" + definitions);
        Assert.False(c.Bind().IsComplete);
        var storage = c.Binding.AssociatedMetrics;
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (c.Bind().IsComplete || c.Binding.AssociatedMetrics != storage)
            {
                throw new InvalidOperationException("Rejected inference changed its outcome or storage.");
            }
        }));
    }

    // SPEC 8.5.5, 23.1, 23.3: a value whose sources are excluded has one record at its conformance: the value that its result reaches (its
    // definition's own, or the hole itself on a cycle) and every value on the way, each at the declaration result that reads the next one.
    // Each value goes by the reads of its own sources, whatever else a result supplies, and by the source that leads back, else by the
    // first declared one, never by the order of the Contract's requirements (Two, Back); where none leads back, the last value has no Type
    // there. A record's limit drops locations, counted, never the value reached. An excluded source beside one that determines the value
    // has none. In every order of the definitions. The accepted rows are the twins; a definition that reads a refused one may have a record
    // of its own, which this row does not read.
    [Theory]
    [InlineData("two definitions", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => $abort(\"x\")|struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(HA).Item => $abort(\"x\")", "HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, B.Value = value")]
    [InlineData("two definitions, written", "struct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => $abort(\"x\")|struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(HA).Item => $abort(\"x\")", "")]
    [InlineData("chain of three", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => $abort(\"x\")|struct B\n    Self is HB\n    public func value(self: ref/Self) -> D.(HB).Value => $abort(\"x\")|struct D\n    Self is HB\n    public func value(self: ref/Self) -> A.(HA).Item => $abort(\"x\")", "HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, B.Value = value, D.Value = value")]
    [InlineData("chain of three, written", "struct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> B.(HB).Value => $abort(\"x\")|struct B\n    Self is HB\n    public func value(self: ref/Self) -> D.(HB).Value => $abort(\"x\")|struct D\n    Self is HB\n    public func value(self: ref/Self) -> A.(HA).Item => $abort(\"x\")", "")]
    [InlineData("nested", "struct S\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> S.In.(HB).Value => $abort(\"x\")\n    public struct In\n        Self is HB\n        public func value(self: ref/Self) -> S.(HA).Item => $abort(\"x\")", "HA.Other: the declared result depends on S.Item, a value inferred for the same definition <- In.Value = value, S.Item = item")]
    [InlineData("nested, written", "struct S\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> S.In.(HB).Value => $abort(\"x\")\n    public struct In\n        Self is HB\n        public func value(self: ref/Self) -> S.(HA).Item => $abort(\"x\")", "")]
    [InlineData("heir", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> K.(HB).Value => $abort(\"x\")|open struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(HA).Item => $abort(\"x\")|struct K: B", "HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, K.Value = value")]
    [InlineData("heir, written", "struct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => 0\n    public func other(self: ref/Self) -> K.(HB).Value => $abort(\"x\")|open struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(HA).Item => $abort(\"x\")|struct K: B", "")]
    [InlineData("cycle", "struct A\n    Self is C\n    public func a(self: ref/Self) -> B.(C).X => $abort(\"x\")|struct B\n    Self is C\n    public func a(self: ref/Self) -> A.(C).X => $abort(\"x\")", "C.X: the declared result depends on the value it would determine <- A.X = a, B.X = a | C.X: the declared result depends on the value it would determine <- A.X = a, B.X = a")]
    [InlineData("cycle, ended", "struct A\n    Self is C\n    public func a(self: ref/Self) -> B.(C).X => $abort(\"x\")|struct B\n    Self is C\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")", "")]
    [InlineData("cycle, two clauses of one value", "contract C2: C|struct A\n    Self is C2\n    Self is C\n    public func a(self: ref/Self) -> B.(C).X => $abort(\"x\")|struct B\n    Self is C\n    public func a(self: ref/Self) -> A.(C).X => $abort(\"x\")", "C.X: the declared result depends on the value it would determine <- A.X = a, B.X = a | C.X: the declared result depends on the value it would determine <- A.X = a, B.X = a | C.X: the declared result depends on the value it would determine <- A.X = a, B.X = a")]
    [InlineData("beside a cycle", "struct A\n    Self is C\n    public func a(self: ref/Self) -> B.(C).X => $abort(\"x\")|struct B\n    Self is C\n    public func a(self: ref/Self) -> D.(C).X => $abort(\"x\")|struct D\n    Self is C\n    public func a(self: ref/Self) -> B.(C).X => $abort(\"x\")", "C.X: the declared result depends on B.X, which has no Type here <- B.X = a | C.X: the declared result depends on the value it would determine <- B.X = a, D.X = a | C.X: the declared result depends on the value it would determine <- B.X = a, D.X = a")]
    [InlineData("one of two sources", "struct A\n    Self is Two\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")\n    public func b(self: ref/Self) -> B.(HB).Value => $abort(\"x\")|struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(Two).Z => $abort(\"x\")", "")]
    [InlineData("both sources", "struct A\n    Self is Two\n    public func a(self: ref/Self) -> B.(HB).Value => $abort(\"x\")\n    public func b(self: ref/Self) -> B.(HB).Value => $abort(\"x\")|struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(Two).Z => $abort(\"x\")", "HB.Value: the declared result depends on the value it would determine <- A.Z = a, B.Value = value | Two.Z: the declared result depends on the value it would determine <- A.Z = a, B.Value = value")]
    [InlineData("a pair, each value its own", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(P).R => $abort(\"x\")|struct B\n    Self is P\n    public func p(self: ref/Self) -> (E.(C).X, A.(HA).Item) => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")", "C.X: the declared result depends on the value it would determine <- E.X = a | HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, B.R = p | P.L: the declared result depends on E.X, which has no Type here <- E.X = a")]
    [InlineData("a pair, each value its own, written", "struct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(P).R => $abort(\"x\")|struct B\n    Self is P\n    public func p(self: ref/Self) -> (E.(C).X, A.(HA).Item) => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")", "")]
    [InlineData("a pair, one value of the reader", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(P).R => $abort(\"x\")|struct B\n    Self is P\n    public func p(self: ref/Self) -> (A.(HA).Other, A.(HA).Item) => $abort(\"x\")", "HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, B.R = p | P.L: the declared result depends on B.R, a value inferred for the same definition <- A.Other = other, B.R = p")]
    [InlineData("two sources, the first requirement a cycle's", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(Two).Z => $abort(\"x\")|struct B\n    Self is Two\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")\n    public func b(self: ref/Self) -> A.(HA).Item => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")", "C.X: the declared result depends on the value it would determine <- E.X = a | HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, B.Z = b")]
    [InlineData("two sources, the last requirement a cycle's", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(Back).Z => $abort(\"x\")|struct B\n    Self is Back\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")\n    public func b(self: ref/Self) -> A.(HA).Item => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")", "C.X: the declared result depends on the value it would determine <- E.X = a | HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, B.Z = b")]
    [InlineData("two sources, the first back to its reader", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(Two).Z => $abort(\"x\")|struct B\n    Self is Two\n    public func a(self: ref/Self) -> D.(C).X => $abort(\"x\")\n    public func b(self: ref/Self) -> A.(HA).Item => $abort(\"x\")|struct D\n    Self is C\n    public func a(self: ref/Self) -> B.(Two).Z => $abort(\"x\")", "HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, B.Z = b")]
    [InlineData("two sources, one with a Type", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(Two).Z => $abort(\"x\")|struct B\n    Self is Two\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")\n    public func b(self: ref/Self) -> A.(HA).Item => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")", "")]
    [InlineData("two sources of its own, Two", "struct A\n    Self is Two\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")\n    public func b(self: ref/Self) -> B.(HB).Value => $abort(\"x\")|struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(Two).Z => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")", "C.X: the declared result depends on the value it would determine <- E.X = a | HB.Value: the declared result depends on the value it would determine <- A.Z = b, B.Value = value | Two.Z: the declared result depends on the value it would determine <- A.Z = b, B.Value = value")]
    [InlineData("two sources of its own, Back", "struct A\n    Self is Back\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")\n    public func b(self: ref/Self) -> B.(HB).Value => $abort(\"x\")|struct B\n    Self is HB\n    public func value(self: ref/Self) -> A.(Back).Z => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")", "Back.Z: the declared result depends on the value it would determine <- A.Z = b, B.Value = value | C.X: the declared result depends on the value it would determine <- E.X = a | HB.Value: the declared result depends on the value it would determine <- A.Z = b, B.Value = value")]
    [InlineData("two sources that end elsewhere, Two", "struct A\n    Self is Two\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")\n    public func b(self: ref/Self) -> F.(C).X => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")|struct F\n    Self is C\n    public func a(self: ref/Self) -> F.(C).X => $abort(\"x\")", "C.X: the declared result depends on the value it would determine <- E.X = a | C.X: the declared result depends on the value it would determine <- F.X = a | Two.Z: the declared result depends on E.X, which has no Type here <- E.X = a")]
    [InlineData("two sources that end elsewhere, Back", "struct A\n    Self is Back\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")\n    public func b(self: ref/Self) -> F.(C).X => $abort(\"x\")|struct E\n    Self is C\n    public func a(self: ref/Self) -> E.(C).X => $abort(\"x\")|struct F\n    Self is C\n    public func a(self: ref/Self) -> F.(C).X => $abort(\"x\")", "Back.Z: the declared result depends on E.X, which has no Type here <- E.X = a | C.X: the declared result depends on the value it would determine <- E.X = a | C.X: the declared result depends on the value it would determine <- F.X = a")]
    [InlineData("a head that rests", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> W.(G<i32>).Val => $abort(\"x\")|struct W\n    Self is G<A.(HA).Item>\n    public func v(self: ref/Self) -> i64 => $abort(\"x\")", "HA.Other: the declared result depends on W.Val, which has no Type here <- W.Val = Val")]
    [InlineData("a head that rests, written", "struct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> W.(G<i32>).Val => $abort(\"x\")|struct W\n    Self is G<A.(HA).Item>\n    public func v(self: ref/Self) -> i64 => $abort(\"x\")", "")]
    [InlineData("a source that a value of the same definition ends", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(P).L => $abort(\"x\")|struct B\n    Self is P\n    public func p(self: ref/Self) -> (D.(Back).Z, i32) => $abort(\"x\")|struct D\n    Self is Back\n    public func a(self: ref/Self) -> B.(P).R => $abort(\"x\")\n    public func b(self: ref/Self) -> A.(HA).Item => $abort(\"x\")", "HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, B.L = p, D.Z = b")]
    [InlineData("a source that a value of the same definition ends, written", "struct A\n    Self is HA\n    associate HA.Item is i32\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> B.(P).L => $abort(\"x\")|struct B\n    Self is P\n    public func p(self: ref/Self) -> (D.(Back).Z, i32) => $abort(\"x\")|struct D\n    Self is Back\n    public func a(self: ref/Self) -> B.(P).R => $abort(\"x\")\n    public func b(self: ref/Self) -> A.(HA).Item => $abort(\"x\")", "")]
    [InlineData("nine values, in one order", "struct A\n    Self is HA\n    public func item(self: ref/Self) -> i32 => $abort(\"x\")\n    public func other(self: ref/Self) -> C0.(C).X => $abort(\"x\")\nstruct C0\n    Self is C\n    public func a(self: ref/Self) -> C1.(C).X => $abort(\"x\")\nstruct C1\n    Self is C\n    public func a(self: ref/Self) -> C2.(C).X => $abort(\"x\")\nstruct C2\n    Self is C\n    public func a(self: ref/Self) -> C3.(C).X => $abort(\"x\")\nstruct C3\n    Self is C\n    public func a(self: ref/Self) -> C4.(C).X => $abort(\"x\")\nstruct C4\n    Self is C\n    public func a(self: ref/Self) -> C5.(C).X => $abort(\"x\")\nstruct C5\n    Self is C\n    public func a(self: ref/Self) -> C6.(C).X => $abort(\"x\")\nstruct C6\n    Self is C\n    public func a(self: ref/Self) -> C7.(C).X => $abort(\"x\")\nstruct C7\n    Self is C\n    public func a(self: ref/Self) -> A.(HA).Item => $abort(\"x\")", "HA.Other: the declared result depends on A.Item, a value inferred for the same definition <- A.Item = item, C0.X = a, C1.X = a, C2.X = a, C3.X = a, C4.X = a + 3 related locations")]
    public void AnExcludedValueNamesTheValuesItReads(string form, string definitions, string records)
    {
        const string head = "contract HA\n    associate Item\n    associate Other\n    func item(self: ref/Self) -> Self.Item\n    func other(self: ref/Self) -> Self.Other\ncontract HB\n    associate Value\n    func value(self: ref/Self) -> Self.Value\ncontract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract Two\n    associate Z\n    func a(self: ref/Self) -> Self.Z\n    func b(self: ref/Self) -> Self.Z\ncontract Back\n    associate Z\n    func b(self: ref/Self) -> Self.Z\n    func a(self: ref/Self) -> Self.Z\ncontract P\n    associate L\n    associate R\n    func p(self: ref/Self) -> (Self.L, Self.R)\ncontract G<T>\n    associate Val\n    func v(self: ref/Self) -> Self.Val\n";
        var parts = definitions.Split('|');
        foreach (var order in CompilationTestHelper.Orders(parts.Length))
        {
            var program = head + string.Join('\n', order.Select(i => parts[i])) + "\npublic func main() => ()\n";
            var errors = CompilationTestHelper.BindingErrors(MinimalEmissionTest.Analyze(program));
            var found = errors.Where(static x => x.Code == nameof(DiagnosticCode.AssociatedTypeInferenceFailed_Kd)).Select(x => Record(program, x)).Order(StringComparer.Ordinal);
            Assert.Equal((form, records, records.Length == 0), (form, string.Join(" | ", found), errors.Length == 0));
        }

        static string Record(string program, TestDiagnostic record)
            => $"{record.Label} <- {string.Join(", ", record.Related!.Where(static x => x.Role == "value").Select(x => $"{x.Label} = {NameAt(program, x.Span!.Value.Start)}").Order(StringComparer.Ordinal))}" +
                string.Concat((record.Omissions ?? []).Select(static x => $" + {x.Count} {x.Part}"));

        // The name that the declaration on the offset's line declares.
        static string NameAt(string program, int offset)
            => program[(program.LastIndexOf('\n', offset) + 1)..program.IndexOf('\n', offset)].Split('(')[0].Split(' ')[^1];
    }

    // SPEC 8.5.2, 8.2.3, 8.6.3, 23.1.2 (PLAN G3496, G1930): a projection is the Type that its path binds, whatever else of that path's
    // conformance fails, so D, which reads A.(IO).I, has the records that it has with A whole (`own`) in every order, beside A's. A is whole,
    // lacks `o` (I is i32), or lacks `i`: I has no Type, and the part that reads it rests on A's record. `rests` is what a value without a Type
    // leaves beside them: an inference that has no other evidence fails (8.5.5), and `...` where a dependent record stays (PLAN G1913).
    [Theory]
    [InlineData("a result", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n", "")]
    [InlineData("a written value", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct D\n    Self is C\n    associate C.X is A.(IO).I\n    public func a(self: ref/Self) -> i32 => $abort(\"x\")\n", "")]
    [InlineData("a value of a value", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct B\n    Self is C\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> B.(C).X => $abort(\"x\")\n", "", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("an input", "contract C\n    associate X\n    func r(self: ref/Self) -> Self.X\n    func t(self: ref/Self, x: Self.X) -> i32\nstruct D\n    Self is C\n    public func r(self: ref/Self) -> i32 => $abort(\"x\")\n    public func t(self: ref/Self, x: A.(IO).I) -> i32 => $abort(\"x\")\n", "")]
    [InlineData("a base argument", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nopen struct B<T>\n    Self is C\n    public func a(self: ref/Self) -> T => $abort(\"x\")\nstruct H: B<A.(IO).I>\nstruct D\n    Self is C\n    public func a(self: ref/Self) -> H.(C).X => $abort(\"x\")\n", "", "AssociatedTypeInferenceFailed_Kd: Self is C | ...")]
    [InlineData("a Property", "contract C\n    associate X\n    property p: Self.X has get\nstruct D\n    Self is C\n    associate C.X is i32\n    public let p: A.(IO).I\n", "", "...")]
    [InlineData("an override", "open struct B\n    public virtual func f(self: objref/Self) -> i32 => 0\nstruct D: B\n    override func f(self: objref/Self) -> A.(IO).I => 0\n", "", "...")]
    [InlineData("a body", "func u(x: A.(IO).I) -> i32 => x\n", "", "...")]
    [InlineData("a value that a Property does not give", "contract C\n    associate X\n    property p: Self.X has get\nstruct D\n    Self is C\n    public let p: A.(IO).I\n", "AssociatedTypeInferenceFailed_Kd: Self is C")]
    [InlineData("another part of the result", "contract C\n    associate X\n    func a(self: ref/Self) -> (Self.X, i32)\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> (A.(IO).I, bool) => $abort(\"x\")\n", "IncompatibleContractImplementation_Kd: Self is C")]
    [InlineData("another requirement", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> i32\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n    public func b(self: ref/Self) -> bool => $abort(\"x\")\n", "IncompatibleContractImplementation_Kd: Self is C")]
    [InlineData("a missing requirement", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> i32\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n", "MissingContractImplementation_Kd: Self is C")]
    [InlineData("a private implementation", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\nstruct D\n    Self is C\n    associate C.X is i32\n    private func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n", "IncompatibleContractImplementation_Kd: Self is C")]
    [InlineData("a Constraint of the function", "contract C\n    associate X\n    func g<U>(self: ref/Self, u: ref/U) -> Self.X\nstruct D\n    Self is C\n    associate C.X is i32\n    public func g<U>(self: ref/Self, u: ref/U) -> A.(IO).I\n        U is Copy\n        $abort(\"x\")\n", "UnprovenConstraint_Kd: Self is C")]
    [InlineData("a Constraint of another function", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\n    func b<U>(self: ref/Self, u: ref/U) -> i32\nstruct D\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n    public func b<U>(self: ref/Self, u: ref/U) -> i32\n        U is Copy\n        $abort(\"x\")\n", "UnprovenConstraint_Kd: Self is C")]
    [InlineData("a Constraint of the Contract", "contract C\n    associate X\n    associate Y\n    Self.Y is Copy\n    func a(self: ref/Self) -> Self.X\n    func b(self: ref/Self) -> Self.Y\nstruct D<T>\n    Self is C\n    associate C.X is i32\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n    public func b(self: ref/Self) -> T => $abort(\"x\")\n", "UnprovenConstraint_Kd: Self is C")]
    [InlineData("a Constraint of a specification", "contract C\n    associate X\n    associate Y\n    func a(self: ref/Self) -> Self.X\nstruct D<T>\n    Self is C\n    associate C.X is i32\n    associate C.Y is T and Copy\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n", "UnprovenConstraint_Kd: Self is C")]
    [InlineData("a Constraint between two refinements", "contract C\n    associate X\n    func a(self: ref/Self) -> Self.X\ncontract C1: C\n    func b<U>(self: ref/Self, u: ref/U) -> i32\ncontract C2: C1\n    func e(self: ref/Self) -> i32\nstruct D\n    Self is C2\n    associate C.X is i32\n    public func a(self: ref/Self) -> A.(IO).I => $abort(\"x\")\n    public func b<U>(self: ref/Self, u: ref/U) -> i32\n        U is Copy\n        $abort(\"x\")\n    public func e(self: ref/Self) -> i32 => $abort(\"x\")\n", "UnprovenConstraint_Kd: Self is C2")]
    [InlineData("an Origin clause", "contract C\n    associate X\n    func g(self: ref/Self, a: ref{origin k}/i32) -> (Self.X, i32)\nstruct D\n    Self is C\n    associate C.X is A.(IO).I\n    public func g(self: ref/Self, a: ref{origin p}/i32) -> (i32, i32)\n        origin p outlives static\n        $abort(\"x\")\n", "IncompatibleContractImplementation_Kd: Self is C")]
    public void AValueIsItsPathsWhateverElseThatPathFails(string form, string reader, string own, string rests = "")
    {
        const string source = "contract IO\n    associate I\n    associate O\n    func i(self: ref/Self) -> Self.I\n    func o(self: ref/Self) -> Self.O\nstruct A\n    Self is IO\n";
        const string i = "    public func i(self: ref/Self) -> i32 => $abort(\"x\")\n";
        const string o = "    public func o(self: ref/Self) -> i32 => $abort(\"x\")\n";
        const string refused = "MissingContractImplementation_Kd: Self is IO";
        Holds(i + o, own);
        Holds(i, refused, own);
        Holds(o, refused, own, rests);

        void Holds(string members, params string[] records)
            => CompilationTestHelper.AssertRecordsInEveryOrder(form, source + members + reader + "public func main() => ()\n", string.Join(" | ", records.Where(static x => x.Length != 0)));
    }

    private static Compilation Bound(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        return c;
    }

    private static BoundConformance Definition(Compilation c, string contractName = "C")
    {
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == contractName);
        return c.Binding.GetConformanceDefinition(type.TypeOf()!, contract.SymbolOf()!)!;
    }

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
