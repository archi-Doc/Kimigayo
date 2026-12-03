// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class RuntimeTypeTest
{
    // PLAN G464 (SPEC 15.6.1, 15.3.4; 13.6.4, 13.6.5 row 1): a runtime test's operand Type holding a Function Type is formed without
    // the nested signature, whose input is its premise (dev: UnprovenConstraint_Kd at the test); its control with `i32`.
    [Theory]
    [InlineData("open struct Animal\nstruct Dog<U>: Animal\nstruct T {a}\n    origin a outlives static\n    public let x: ref/i32 during a\n    public init(x: ref/i32 during a) => self.x = x\nfunc host(s: ref/i32, x: objref/Dog<(Option<T during s>) -> i32>) -> bool => x is Animal\n", "clean")] // c1is
    [InlineData("open struct Animal\nstruct Dog<U>: Animal\nfunc host(s: ref/i32, x: objref/Dog<i32>) -> bool => x is Animal\n", "clean")] // c1isd
    public void ANestedSignatureInATestedTypeIsNotFormedThere(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    // PLAN G464, E3e ruling 14 (SPEC 23.1.2, 8.3; Appendix F's NamedCoreType): a runtime test whose written target holds a failed
    // occurrence inside a Function Type rests on it and records only the written `Box<string>`'s UnsatisfiedConstraint_Kd (t11; DECISIONS
    // Q13, rule W: dev's restating UnsatisfiedConstraint_Kd at the test goes); its control is accepted (t11v).
    [Theory]
    [InlineData("D<() -> Box<string>>", "1*UnsatisfiedConstraint_Kd")] // t11
    [InlineData("D<() -> Box<i32>>", "clean")] // t11v
    public void AFailedOccurrenceInATestedTargetRestsTheTest(string target, string records)
    {
        var source = "struct Box<T>\n    T is i32\nopen struct Animal\nstruct D<U>: Animal\nfunc host(x: objref/Animal) -> bool => x is " + target + "\n";
        Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));
        var test = KotoTree.Walk(MinimalEmissionTest.Analyze(source).Kotonoha.RootKoto).OfType<IsKoto>().Last(); // Box's clause comes first.
        Assert.Equal(records == "clean", test.StateOf() == BindingState.Resolved);
    }

    [Theory]
    [InlineData("obj")]
    [InlineData("rc")]
    [InlineData("arc")]
    [InlineData("objref")]
    [InlineData("objuniq")]
    public void ObjectSemanticsUseSharedAccess(string semantics)
    {
        var c = CompilationTestHelper.ParseSuccess($"open struct Animal\nstruct Dog: Animal\nfunc f(x: {semantics}/Animal) -> bool => x is not Dog");
        AssertBound(c);
        var test = Test(c);
        Assert.True(test.IsNegated);
        var plan = test.RuntimeTestOf()!.Value;
        Assert.True(plan.RequiresSharedAccess);
        Assert.Same(test.Left.TypeOf(), plan.OperandType);
        Assert.Same(test.Right.TypeOf(), plan.TargetType);
        Assert.Null(test.ConstraintOf());
        Assert.Same(BoundType.Boolean, test.TypeOf());
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Equal(HirCompletion.Unset, HirTables.CompletionOf(test.Right));
    }

    [Theory]
    [InlineData("x is Dog", false)]
    [InlineData("x is not Dog", true)]
    public void RoundTripRetainsTypeSyntaxAndNegation(string expression, bool negated)
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> bool => " + expression);
        var test = Test(c);
        Assert.True(test.IsRuntimeTest);
        Assert.Equal(negated, test.IsNegated);
        Assert.IsType<IdentifierNameKoto>(test.Right);
        Assert.Equal(expression, test.ToString());
        var roundTrip = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> bool => " + test);
        Assert.Equal(negated, Test(roundTrip).IsNegated);
        AssertBound(roundTrip);
    }

    [Fact]
    public void PrefixNotKeepsItsOrdinaryPrecedence()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> bool => not x is Dog");
        var test = Test(c);
        ParseTestHelper.Unary(KotoKind.Not, test.Left);
        Assert.False(test.IsNegated);
        Assert.False(c.Bind().IsComplete);
        var grouped = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> bool => not (x is Dog)");
        AssertBound(grouped);
        Assert.True(grouped.Analyze().IsVerified, MinimalEmissionTest.Describe(grouped));
    }

    [Theory]
    [InlineData("let b = x is Dog\n    return b")]
    [InlineData("let b = if flag => x is Dog else => x is not Dog\n    return b")]
    public void TestsSupplyBooleanInference(string body)
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog, flag: bool) -> bool\n    " + body);
        AssertBound(c);
        Assert.Same(BoundType.Boolean, KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FieldKoto>().Single(x => x.NameKoto.IdentifierName == "b").TypeOf());
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
    }

    [Theory]
    [InlineData("i32", "0")]
    [InlineData("Dog", "x")]
    [InlineData("ref/Dog", "x")]
    [InlineData("ref/obj/Dog", "x")]
    [InlineData("raw/Dog", "x")]
    [InlineData("(i32, i32)", "x")]
    [InlineData("Choice", "x")]
    public void NonObjectOperandsAreRejected(string type, string operand)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Dog\nenum Choice\n    A\nfunc f(x: {type}) -> bool => {operand} is Dog");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Test(c).RuntimeTestOf());
        Assert.Contains(c.Binding.Issues, x => x.Node == Test(c) && x.Code == DiagnosticCode.TypeMismatch_Kd);
    }

    [Theory]
    [InlineData("contract C\nfunc f(x: objref/C) -> bool => x is Dog")]
    [InlineData("func f<T>(x: obj/T) -> bool => x is Dog")]
    public void UnsupportedObjectCoresCannotBeCertified(string source)
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\n" + source);
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Test(c).RuntimeTestOf());
    }

    [Theory]
    [InlineData("Self")]
    [InlineData("Dog")]
    public void ConcreteSelfResolvesToItsStruct(string target)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Dog\n    func f(x: objref/Self) -> bool => x is {target}");
        AssertBound(c);
        Assert.Equal("Dog", Test(c).RuntimeTestOf()!.Value.TargetType.Name);
    }

    [Theory]
    [InlineData("Dog<i32>", true)]
    [InlineData("Dog<T>", false)]
    [InlineData("Dog", false)]
    [InlineData("T", false)]
    public void TargetsRequireExplicitClosedTypeArguments(string target, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Animal\nstruct Dog<T>\nfunc f<T>(x: objref/Animal) -> bool => x is {target}");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        Assert.Equal(valid, Test(c).RuntimeTestOf().HasValue);
        // SPEC 13.6.4: a bare Type parameter target is invalid; Type arguments that depend on one are valid but not implemented.
        if (target is "Dog<T>" or "T")
        {
            Assert.Contains(c.Binding.Issues, x => x.Node == Test(c) && x.Code == (target == "T" ? DiagnosticCode.InvalidTypeFormation_Kd : DiagnosticCode.Unsupported_Kd));
        }
    }

    [Theory]
    [InlineData("enum E\n    A", "E")]
    [InlineData("contract C", "C")]
    [InlineData("", "Missing")]
    public void NonStructOrMissingTargetsAreRejected(string declarations, string target)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Dog\n{declarations}\nfunc f(x: objref/Dog) -> bool => x is {target}");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Test(c).RuntimeTestOf());
    }

    [Theory]
    [InlineData("public", "public", true)]
    [InlineData("private", "public", false)]
    [InlineData("public", "private", false)]
    public void TargetAndTypeArgumentAccessAreChecked(string targetAccess, string argumentAccess, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Animal\ngroup G\n    {targetAccess} struct Dog<T>\n    {argumentAccess} struct Item\nfunc f(x: objref/Animal) -> bool => x is G.Dog<G.Item>");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        Assert.Equal(valid, Test(c).RuntimeTestOf().HasValue);
    }

    [Fact]
    public void AssociatedProjectionIsNotAQualifiedStructName()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\ncontract C\n    associate Item\nfunc f<T>(x: objref/Dog) -> bool\n    T is C\n    return x is T.Item");
        Assert.False(c.Bind().IsComplete);
        var test = Test(c);
        Assert.Null(test.RuntimeTestOf());
        Assert.Equal(BoundTypeKind.AssociatedProjection, test.Right.TypeOf()!.Kind);
        Assert.Contains(c.Binding.Issues, x => x.Node == test && x.Code == DiagnosticCode.InvalidTypeFormation_Kd);
    }

    [Fact]
    public void RebindingUsesTheCurrentAliasAndClearsAnInvalidatedTest()
    {
        const string Source = "alias A\nstruct Animal\ngroup A\n    public struct Dog\ngroup B\n    public struct Dog\nfunc f(x: objref/Animal) -> bool => x is not Dog";
        var c = CompilationTestHelper.ParseSuccess(Source);
        AssertBound(c);
        var test = Test(c);
        var original = test.RuntimeTestOf()!.Value.TargetType;
        var alias = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<AliasKoto>().Single();
        var targetA = alias.TargetSyntax;
        var donor = CompilationTestHelper.ParseSuccess(Source.Replace("alias A", "alias B", StringComparison.Ordinal));
        var targetB = KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<AliasKoto>().Single().TargetSyntax;
        ParseTestHelper.Detach(targetB, new CodeBlockKoto(targetB.CodeContext));
        Assert.True(KotoHelper.Replace(alias, targetA, targetB));
        AssertBound(c);
        Assert.NotSame(original, test.RuntimeTestOf()!.Value.TargetType);
        Assert.True(KotoHelper.Replace(alias, targetB, targetA));
        AssertBound(c);
        Assert.Same(original, test.RuntimeTestOf()!.Value.TargetType);

        var oldTarget = test.Right;
        var fragment = CompilationTestHelper.ParseSuccess(Source.Replace("is not Dog", "is not Missing", StringComparison.Ordinal));
        var newTarget = Test(fragment).Right;
        ParseTestHelper.Detach(newTarget, new CodeBlockKoto(newTarget.CodeContext));
        Assert.True(KotoHelper.Replace(test, oldTarget, newTarget));
        Assert.False(c.Bind().IsComplete);
        Assert.Null(test.RuntimeTestOf());
        Assert.True(KotoHelper.Replace(test, newTarget, oldTarget));
        AssertBound(c);
        Assert.Same(original, test.RuntimeTestOf()!.Value.TargetType);
    }

    [Fact]
    public void AGenericSelfRetainsItsUnresolvedArguments()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog<T>\n    func f(x: objref/Self) -> bool => x is Self");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Test(c).RuntimeTestOf());
        Assert.Contains(c.Binding.Issues, x => x.Node == Test(c) && x.Code == DiagnosticCode.Unsupported_Kd);
    }

    [Fact]
    public void SourceOriginsAndUnreachableResultsAreRetained()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog during a) -> bool\n    return true\n    return (x) is not Dog");
        AssertBound(c);
        var test = Test(c);
        Assert.NotNull(test.RuntimeTestOf()!.Value.OperandType.Origin);
        Assert.Same(BoundType.Boolean, test.TypeOf());
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Equal(HirCompletion.Unset, HirTables.CompletionOf(test.Right));
        var invalid = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> i32\n    return 0\n    return x is Dog");
        Assert.False(invalid.Bind().IsComplete);
    }

    [Theory]
    [InlineData("(return true)")]
    [InlineData("stop()")]
    public void NeverOperandChecksTheTargetWithoutBooleanExits(string operand)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Dog\nfunc stop() -> Never => stop()\nfunc f() -> bool\n    return {operand} is not Dog");
        AssertBound(c);
        var test = Test(c);
        Assert.Same(BoundType.Never, test.RuntimeTestOf()!.Value.OperandType);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Equal(HirCompletion.Diverges, HirTables.CompletionOf(test));
        Assert.Equal(HirCompletion.Unset, HirTables.CompletionOf(test.Right));
    }

    [Theory]
    [InlineData("Missing", "true")]
    [InlineData("Dog", "1")]
    public void NeverDoesNotBypassTargetOrTransferValidation(string target, string operand)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Dog\nfunc f() -> bool => (return {operand}) is {target}");
        Assert.False(c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("obj/Dog")]
    [InlineData("i32")]
    [InlineData("(Dog, Dog)")]
    [InlineData("Dog{a}")]
    public void ForbiddenTargetSyntaxIsRejectedWithoutExpandingTheGrammar(string target)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare("x86_64-pc-windows-msvc"));
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, $"struct Dog\nfunc f(x: objref/Dog) -> bool => x is {target}");
        Assert.True(TestDiagnostics.Of(c).Length != 0 || !c.Bind().IsComplete);
    }

    [Fact]
    public void SemanticsSlashRemainsAnOuterOperator()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> bool => x is obj/Dog");
        var test = Test(c);
        Assert.Equal("obj", test.Right.ToString());
        ParseTestHelper.Binary(KotoKind.Slash, test.Parent);
        Assert.False(c.Bind().IsComplete);
    }

    [Fact]
    public void RootQualifiedTargetUsesTypeLookup()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Animal\ngroup G\n    public struct Dog\nfunc f(x: objref/Animal) -> bool => x is ::G.Dog");
        AssertBound(c);
        Assert.Equal("Dog", Test(c).RuntimeTestOf()!.Value.TargetType.Name);
    }

    [Theory]
    [InlineData("and")]
    [InlineData("or")]
    public void ShortCircuitConditionsVisitOnlyValueOperands(string operation)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Dog\nfunc f(x: objref/Dog, flag: bool) -> bool\n    require x is not Dog {operation} flag else => return false\n    return true");
        AssertBound(c);
        var test = Test(c);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.Equal(HirCompletion.Unset, HirTables.CompletionOf(test.Right));
    }

    // The operand's exit runs its diverging defer, so the test is never reached: the HIR Completion column holds completion without
    // cleanup, and the MIR golden blockedTest (tests/mir/objects) holds that fact, its TypeTest reached only through `unreachable check`.
    [Fact]
    public void RequiredCleanupCanStopAValidObjectTypedOperand()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> bool => (label work: do\n    defer => loop => ()\n    exit to work x\n) is Dog");
        AssertBound(c);
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
    }

    // SPEC 7.5: the leading `is` items of every body are Constraints, selected before lookup whatever the function's
    // generic parameters; `x` is not a permitted subject, which Binding judges, not the parser (G507). Parentheses make the test
    // executable.
    [Theory]
    [InlineData("f<T>")]
    [InlineData("f")]
    public void LeadingIsItemsAreConstraintsInEveryBody(string name)
    {
        var source = "struct Dog\nfunc " + name + "(x: objref/Dog)\n    x is Dog\n    ()";
        var c = Compilation.CreateForTest();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        Assert.Empty(TestDiagnostics.Of(c));
        var clause = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IsKoto>().Single();
        Assert.False(clause.IsRuntimeTest);
        var bound = CompilationTestHelper.Parse(source);
        Assert.False(bound.Bind().IsComplete);
        Assert.Equal(["UnresolvedBinding_Kd"], bound.Binding.Issues.Select(static x => x.Code.ToString()));
        var parenthesized = CompilationTestHelper.ParseSuccess(source.Replace("    x is Dog", "    (x is Dog)", StringComparison.Ordinal));
        Assert.True(Test(parenthesized).IsRuntimeTest);
        AssertBound(parenthesized);
    }

    [Fact]
    public void ConstraintNegationRetainsItsRequirementTree()
    {
        var c = CompilationTestHelper.ParseSuccess("func f<T>(x: T)\n    T is not Copy\n    ()");
        c.Bind();
        var clause = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IsKoto>().Single();
        Assert.False(clause.IsRuntimeTest);
        Assert.False(clause.IsNegated);
        ParseTestHelper.Unary(KotoKind.Not, clause.Right);
        Assert.NotNull(clause.ConstraintOf());
        Assert.Null(clause.RuntimeTestOf());
    }

    // The test borrows its operand and takes the Type as a constant (its MIR: tests/mir/matches.kimi `isLeaf`).
    [Fact]
    public void OwnershipBorrowsTheOperandAndNeverReadsItsType()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> bool => x is not Dog");
        AssertBound(c);
        Assert.True(c.Analyze().IsVerified);
        var test = Test(c);
        Assert.Empty(c.Problems);
        Assert.DoesNotContain(c.Problems, issue => c.SyntaxOf(issue.Subject) == test.Right);
    }

    // The tested operand is evaluated once: one call, one Move (its MIR: tests/mir/objects.kimi `obtainedIsCell`).
    [Fact]
    public void EvaluationRetainsCallEffectsExactlyOnce()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc obtain(s: string) -> obj/Dog => obtain(s@move)\nfunc f(s: string) -> bool => obtain(s@move) is Dog");
        AssertBound(c);
        Assert.Empty(CompilationTestHelper.BindingWarnings(c));
    }

    [Fact]
    public void TrivialTestsRetainBothPathsAndDoNotRefineNames()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Dog\nfunc f(x: objref/Dog) -> i32\n    if x is Dog => return 1");
        c.Bind();
        Assert.Contains(CompilationTestHelper.BindingErrors(c), static x => x is { Code: nameof(DiagnosticCode.FunctionFallthrough_Kd), Text: "if x is Dog => return 1" });
        var refinement = CompilationTestHelper.ParseSuccess("open struct Animal\nstruct Dog: Animal\n    public func bark(self: objref/Self) -> bool => true\nfunc f(x: objref/Animal) -> bool\n    require x is Dog else => return false\n    return x.bark()");
        Assert.False(refinement.Bind().IsComplete);
        Assert.NotNull(Test(refinement).RuntimeTestOf());
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(128)]
    public void WarmBindingReusesRetainedTypesWithoutAllocation(int count)
    {
        var source = new StringBuilder("struct Dog<T>\nfunc f(x: objref/Dog<i32>)\n");
        for (var i = 0; i < count; i++)
        {
            source.Append("    let b").Append(i).Append(" = x is not Dog<i32>\n");
        }

        var c = CompilationTestHelper.ParseSuccess(source.ToString());
        AssertBound(c);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
        var valid = c.Analyze().IsVerified;
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            c.Bind();
            valid &= c.Analyze().IsVerified;
        }));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
        AssertBound(c);
    }

    // A written Origin selected through an alias is the test's InvalidTypeFormation_Kd. Raw C C1b-2b (SPEC 5.7, S1-h44; record
    // selection): a raw layer stating an Origin other than the owning mark is one InvalidOriginBinding_Kd at the layer, on which the
    // test's record rests (SPEC 23.1.2).
    [Theory]
    [InlineData("ref/i32 during static", DiagnosticCode.InvalidTypeFormation_Kd)]
    [InlineData("raw/i32 during static", DiagnosticCode.InvalidOriginBinding_Kd)]
    [InlineData("raw/i32", null)]
    [InlineData("(ref/i32) -> ref/i32", null)]
    public void SelectedAliasEnvironmentPreservesWrittenOriginProvenance(string argument, DiagnosticCode? record)
    {
        var c = CompilationTestHelper.ParseSuccess($"alias Box<{argument}>\nstruct Box<T>\n    public struct Inner\nstruct Animal\nfunc f(x: objref/Animal) -> bool => x is Inner");
        Assert.Equal(record is null, c.Bind().IsComplete);
        Assert.Equal(record is null, Test(c).RuntimeTestOf().HasValue);
        if (record is { } code)
        {
            var issue = Assert.Single(c.Binding.Issues);
            Assert.Equal(code, issue.Code);
            if (code == DiagnosticCode.InvalidTypeFormation_Kd)
            {
                Assert.Same(Test(c), issue.Node);
            }
            else
            {
                Assert.Equal(argument, issue.Node.ToString());
            }
        }
    }

    // Raw C C1b-2b (SPEC 5.7, S1-h44; record selection): each alias's `raw/i32 during static` is its layer's InvalidOriginBinding_Kd,
    // and the test's InvalidTypeFormation_Kd rests on it; a named alias whose target failed leaves `H` unresolved (a record resting on
    // the failed alias, reported and counted: DECISIONS Q13).
    [Theory]
    [InlineData("alias H => Box<raw/i32 during static>.Helpers", "H.Inner", "InvalidOriginBinding_Kd: raw/i32 during static | UnresolvedBinding_Kd: H")]
    [InlineData("alias Box<raw/i32 during static>.Helpers", "Slot<Inner>", "InvalidOriginBinding_Kd: raw/i32 during static")]
    [InlineData("alias Box<raw/i32 during static>.Helpers\nalias Box<raw/i32 during static>.Helpers", "Inner", "InvalidOriginBinding_Kd: raw/i32 during static | InvalidOriginBinding_Kd: raw/i32 during static")]
    [InlineData("alias H => Box<raw/i32 during static>.Helpers\nalias H => Box<raw/i32 during static>.Helpers", "H.Inner", "InvalidOriginBinding_Kd: raw/i32 during static | InvalidOriginBinding_Kd: raw/i32 during static | UnresolvedBinding_Kd: H")]
    public void NamedNestedAndMergedAliasTargetsKeepTheSelectedWitness(string aliases, string target, string records)
    {
        var c = CompilationTestHelper.ParseSuccess($"{aliases}\nstruct Box<T>\n    public group Helpers\n        public struct Inner\nstruct Slot<T>\nstruct Animal\nfunc f(x: objref/Animal) -> bool => x is not {target}");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Test(c).RuntimeTestOf());
        Assert.Equal(records, string.Join(" | ", c.Binding.Issues.Select(static x => $"{x.Code}: {x.Node}")));
    }

    // Raw C C1b-2b (SPEC 5.7, S1-h44; record selection): the alias's own InvalidOriginBinding_Kd, where it was the test's
    // InvalidTypeFormation_Kd.
    [Theory]
    [InlineData("raw/i32 during static", DiagnosticCode.InvalidOriginBinding_Kd)]
    [InlineData("raw/i32", DiagnosticCode.Unsupported_Kd)]
    public void AliasOriginViolationPrecedesTheDependentTargetBoundary(string argument, DiagnosticCode expected)
    {
        var c = CompilationTestHelper.ParseSuccess($"alias Box<{argument}>\nstruct Box<A>\n    public struct Inner<B>\nstruct Animal\nfunc f<T>(x: objref/Animal) -> bool => x is Inner<T>");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Test(c).RuntimeTestOf());
        Assert.Equal(expected, Assert.Single(c.Binding.Issues).Code);
    }

    [Fact]
    public void RuntimeOriginRecoveryKeepsIndependentBindingErrorsAndNoPlan()
    {
        const string Source = "struct Animal\nstruct Slot<T>\nfunc f(x: objref/Animal) -> bool => x is Slot<raw/i32 during static>\nlet n: i32 = true";
        var c = CompilationTestHelper.Parse(Source);
        c.Bind();
        c.Binding.ReportDiagnostics();
        var result = c.Diagnostics.Finalize(rejected: true);
        Assert.Equal(["MisplacedSyntax_Kd", "TypeMismatch_Kd"], result.Diagnostics.Select(static x => x.Code));
        Assert.Null(Test(c).RuntimeTestOf());
        c.Bind();
        c.Binding.ReportDiagnostics();
        Assert.Equal(result, c.Diagnostics.Finalize(rejected: true));
        Assert.Null(Test(c).RuntimeTestOf());
    }

    // Raw C C1b-2b (SPEC 5.7, S1-h44; V -> I under plan I11): the unselected alias's layer is its own InvalidOriginBinding_Kd, and the
    // local target still has its plan.
    [Theory]
    [InlineData("Animal")]
    [InlineData("Inner")]
    public void UnselectedAliasOriginsDoNotContaminateLocalTargets(string target)
    {
        var c = CompilationTestHelper.ParseSuccess($"alias Box<raw/i32 during static>\nstruct Box<T>\n    public struct Inner\nstruct Animal\nstruct Inner\nfunc f(x: objref/Animal) -> bool => x is {target}");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal("InvalidOriginBinding_Kd: raw/i32 during static", Describe(c));
        Assert.NotNull(Test(c).RuntimeTestOf());
    }

    [Theory]
    [InlineData("raw/i32")]
    [InlineData("(ref/i32) -> ref/i32")]
    public void UnannotatedNestedTypesAndOrdinaryAnnotatedDeclarationsRemainValid(string argument)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct Animal\nstruct Slot<T>\nfunc ordinary(x: Slot<ref/i32 during static>) => ()\nfunc f(x: objref/Animal) -> bool => x is Slot<{argument}>");
        AssertBound(c);
        Assert.NotNull(Test(c).RuntimeTestOf());
        Assert.True(c.Analyze().IsVerified);
    }

    [Fact]
    public void EditingAliasTypeArgumentsRefreshesTheWitnessAndPlan()
    {
        const string Source = "alias Box<raw/i32>\nstruct Box<T>\n    public struct Inner\nstruct Animal\nfunc f(x: objref/Animal) -> bool => x is Inner";
        var c = CompilationTestHelper.ParseSuccess(Source);
        AssertBound(c);
        var test = Test(c);
        var target = test.RuntimeTestOf()!.Value.TargetType;
        var alias = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<AliasKoto>());
        var arguments = Assert.Single(KotoTree.Walk(alias).OfType<GenericsKoto>());
        var original = arguments.TypeArguments[0];
        var donor = CompilationTestHelper.ParseSuccess(Source.Replace("Box<raw/i32>", "Box<raw/i32 during static>", StringComparison.Ordinal));
        var replacement = Assert.Single(KotoTree.Walk(donor.Kotonoha.RootKoto).OfType<AliasKoto>());
        var written = Assert.Single(KotoTree.Walk(replacement).OfType<GenericsKoto>()).TypeArguments[0];
        ParseTestHelper.Detach(written, new CodeBlockKoto(written.CodeContext));
        Assert.True(KotoHelper.Replace(arguments, original, written));
        Assert.False(c.Semantics.IsCurrent(test));
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(DiagnosticCode.InvalidOriginBinding_Kd, Assert.Single(c.Binding.Issues).Code); // The written layer's (raw C C1b-2b, S1-h44; record selection), where it was the test's InvalidTypeFormation_Kd.
        Assert.Null(test.RuntimeTestOf());
        Assert.True(KotoHelper.Replace(arguments, written, original));
        AssertBound(c);
        Assert.Same(target, test.RuntimeTestOf()!.Value.TargetType);
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(1)]
    [InlineData(128)]
    public void WarmAliasTargetChecksReuseTheirWitnessStorage(int count)
    {
        var source = new StringBuilder("alias Box<(ref/i32) -> ref/i32>\nstruct Box<T>\n    public struct Inner\nstruct Animal\nfunc f(x: objref/Animal)\n");
        for (var i = 0; i < count; i++)
        {
            source.Append("    let b").Append(i).Append(" = x is Inner\n");
        }

        var c = CompilationTestHelper.ParseSuccess(source.ToString());
        AssertBound(c);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
    }

    // Raw C C1b-2b (SPEC 5.7, S1-h44; V -> I under plan I11): Bad's layer is its own InvalidOriginBinding_Kd, and the eliminated
    // candidate still supplies no witness: the test selects Good.
    [Theory]
    [InlineData(false, "public", "<U>")]
    [InlineData(true, "public", "<U>")]
    [InlineData(false, "private", "")]
    [InlineData(true, "private", "")]
    public void EliminatedImportCandidatesDoNotSupplyOriginWitnesses(bool reverse, string access, string parameters)
    {
        const string Bad = "alias Bad<raw/i32 during static>\n";
        const string Good = "alias Good<i32>\n";
        var source = (reverse ? Good + Bad : Bad + Good) +
            $"struct Bad<T>\n    {access} struct Inner{parameters}\nstruct Good<T>\n    public struct Inner\nstruct Animal\nfunc f(x: objref/Animal) -> bool => x is Inner";
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete);
        Assert.Equal("InvalidOriginBinding_Kd: raw/i32 during static", Describe(c));
        Assert.Equal("Good", Test(c).RuntimeTestOf()!.Value.TargetType.Symbol!.Scope.Owner.SymbolOf()!.Name);
    }

    private static IsKoto Test(Compilation c)
        => Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<IsKoto>(), x => x.IsRuntimeTest);

    private static void AssertBound(Compilation c) => Assert.True(c.Bind().IsComplete, Describe(c));

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
