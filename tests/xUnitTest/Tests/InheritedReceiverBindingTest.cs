// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class InheritedReceiverBindingTest
{
    [Theory]
    [InlineData("private")]
    [InlineData("public")]
    public void DerivedAccessDoesNotPermitHidingAnAccessibleBaseName(string access)
    {
        var source = $"open struct Base\n    public func f(x: i32) -> i32 => x\nstruct D: Base\n    {access} func f(x: string) -> i32 => 1\nfunc use() -> i32 => D.f(1)";
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete);
        BindingReportTest.AssertAnInheritedNameIsRepeated(c, c.Kotonoha.RootKoto.NestedContainers.Single(static x => x.Name == "D"));
        c.Binding.ReportDiagnostics();
        Assert.Equal($"DuplicateBinding_Kd@4:{access.Length + 11} <- 2:17", TestDiagnostics.ErrorSites(c, source));
    }

    [Theory]
    [InlineData("value")]
    [InlineData("type")]
    public void ReceiverMismatchDoesNotReopenTheBaseLayer(string syntax)
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public func f(self: ref/Self) -> i32 => 1\nstruct D: Base\n    public func f(x: i32) -> i32 => x\nfunc use(x: ref/D) -> i32 => " + (syntax == "value" ? "x.f()" : "D.f(x)"));
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Call(c).CallOf());
        Assert.False(c.Binding.TryGetReceiverOperation(Call(c), out _));
    }

    // SPEC 9.6, 6.2.2 (R7-N1 c-b, O-431 (a)): an inherited Type function reached as the Type reading and through a value of the derived
    // Type counts once (rb71v); an inherited receiver function reached with a receiver and without one is two paths (rb72i).
    [Theory]
    [InlineData("open struct Base\n    public init() => ()\n    public func m() -> i32 => 1\nstruct T : Base\n    public init() : base() => ()\nfunc f(T: ref/T) -> i32 => T.m()\n", "")]
    [InlineData("open struct Base\n    public init() => ()\n    public func f(self) -> i32 => 1\nstruct T : Base\n    public init() : base() => ()\nfunc g(T: ref/T) -> i32 => T.f()\n", "AmbiguousBinding_Kd T.f")]
    public void AnInheritedMemberOfBothReadingsCountsItsPathsOnce(string source, string records)
    {
        var c = CompilationTestHelper.Parse(source);
        Assert.Equal(records.Length == 0, c.Bind().IsComplete);
        Assert.Equal(records, string.Join('|', c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}").Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void ATypeDeclarationDoesNotStopValueMemberLookup()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public func f() -> i32 => 1\nstruct D<f>: Base\nfunc use() -> i32 => D<i32>.f()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal("Base", Call(c).CallOf()!.DeclaringType!.Name);
    }

    [Fact]
    public void StorageProjectionSubstitutesOriginsAtEveryBaseLayer()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base<T>\n    public let view: T\nopen struct Middle<U>: Base<U>\nstruct D<V>: Middle<V>\nfunc use(x: ref/D<ref/i32 during a>) -> ref/i32 during a => x.view");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var access = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single();
        Assert.True(c.Binding.TryGetReceiverOperation(access, out var plan));
        Assert.NotNull(plan.BasePath!.Parent);
        Assert.Same(access.TypeOf()!.Origin, plan.BasePath.Type.Components[0].Origin);
        Assert.Same(access.TypeOf()!.Origin, plan.BasePath.Parent!.Type.Components[0].Origin);
        Assert.Equal("i32", access.TypeOf()!.Components[0].Name);
    }

    [Theory]
    [InlineData("x.f(1)", 1)]
    [InlineData("S.f(1, x)", 2)]
    public void ReceiverPositionIsIndependentOfSourceEvaluationOrder(string expression, int explicitCount)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct S\n    public func f(value: i32, self: ref/Self) -> i32 => value\nfunc use(x: ref/S) -> i32 => {expression}");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var plan = Call(c).CallOf()!;
        Assert.Equal(1, plan.Target.ReceiverIndex);
        Assert.Equal(explicitCount, plan.ArgumentOperations.Length);
        Assert.Equal(explicitCount == 1, plan.Receiver is not null);
        if (plan.Receiver is not null)
        {
            Assert.Same(plan.Receiver, plan.ReceiverOperation.Source);
            Assert.Equal(1, plan.ReceiverOperation.ParameterIndex);
            Assert.Equal(0, plan.ArgumentToParameter[0]);
        }
        else
        {
            Assert.Equal(1, plan.ArgumentToParameter[1]);
        }
    }

    [Fact]
    public void AGroupParameterNamedSelfIsAnOrdinaryArgument()
    {
        var c = CompilationTestHelper.ParseSuccess("group G\n    public func f(self: i32) -> i32 => self\nfunc use() -> i32 => G.f(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(-1, Call(c).CallOf()!.Target.ReceiverIndex);
    }

    [Fact]
    public void AnUnboundCallDoesNotGainMemberProjection()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public func f(self: ref/Self) -> i32 => 1\nstruct D: Base\nfunc use(x: ref/D) -> i32 => D.f(x)");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Call(c).CallOf());
        Assert.False(c.Binding.TryGetReceiverOperation(Call(c), out _));
    }

    [Theory]
    [InlineData("ref", "ref", ArgumentAdaptation.SameSemanticsReborrow)]
    [InlineData("uniq", "uniq", ArgumentAdaptation.SameSemanticsReborrow)]
    [InlineData("uniq", "ref", ArgumentAdaptation.CrossSemanticsBorrow)]
    public void ProjectedCallsProveSharedReceiversAndRetainExclusiveObligations(string input, string expected, ArgumentAdaptation quality)
    {
        var c = CompilationTestHelper.ParseSuccess($"open struct Base<T>\n    public func f(self: {expected}/Self) -> i32 => 1\nopen struct Middle<U>: Base<U>\nstruct D: Middle<i32>\nfunc use(x: {input}/D) -> i32 => x.f()");
        Assert.Equal(expected == "ref", c.Bind().IsComplete);
        var call = Call(c);
        Assert.Equal(expected == "ref", call.CallOf() is not null);
        Assert.True(c.Binding.TryGetReceiverOperation(call, out var plan));
        Assert.Equal(ArgumentOperationKind.BaseBorrow, plan.Kind);
        Assert.Equal(quality, plan.Adaptation);
        Assert.Equal(expected == "ref" ? ConstraintProof.Proven : ConstraintProof.Unknown, plan.ObjectCompatibility);
        Assert.NotNull(plan.BasePath!.Parent);
        Assert.Equal("Base", plan.BasePath.Type.Symbol!.Name);
        Assert.Equal("i32", plan.BasePath.Type.Components[0].Name);
        Assert.Same(((MemberAccessKoto)call.Method!).Left, plan.Source);
        Assert.Same(plan.SourceType!.Origin, plan.ParameterType!.Origin);
        Assert.Equal(expected != "ref", c.Binding.Issues.Any(x => ReferenceEquals(x.Node, call) && x.Code == DiagnosticCode.Unsupported_Kd));
        Assert.DoesNotContain(c.Binding.Issues, x => ReferenceEquals(x.Node, call) && x.Code == DiagnosticCode.UnprovenConstraint_Kd);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Fact]
    public void SharedReceiversCannotSupplyExclusiveBaseAccess()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public func f(self: uniq/Self) => ()\nstruct D: Base\nfunc use(x: ref/D) => x.f()");
        Assert.False(c.Bind().IsComplete);
        Assert.False(c.Binding.TryGetReceiverOperation(Call(c), out _));
    }

    // PLAN G1117 (R7-P9 U10b, M's f1; labels from SPEC 7.3.3, 9.6.1, 12.7): a member a base declares `uniq/Self`, reached through an object
    // input at n = 0 (an owned obj handle, an objuniq view) or below safe layers, projects the receiver to that base exclusively, as a
    // value input does (7.3.3's base row: the object-kind column is the same). The call selects its BaseBorrow, whose ObjectCallCompatible
    // proof is G1117's located Unsupported_Kd at the call, never NoApplicableOverload_Kd; a shared view is denied at its Place.
    [Theory]
    [InlineData("func use()\n    var x = L.init()@obj\n    x.bump()", null)]
    [InlineData("func use(x: objuniq/L during a) => x.bump()", null)]
    [InlineData("func use(x: uniq/(obj/L) during a) => x.bump()", null)]
    [InlineData("func use(x: uniq/(objuniq/L during a) during b) => x.bump()", null)]
    [InlineData("func use(x: uniq/(uniq/(obj/L) during a) during b) => x.bump()", null)]
    [InlineData("func use(x: objref/L during a) => x.bump()", DiagnosticCode.SharedPathAccess_Kd)]
    public void AnObjectInputProjectsAnExclusiveBaseReceiverToTheLimit(string use, DiagnosticCode? denied)
    {
        var c = CompilationTestHelper.ParseSuccess("open struct B\n    public var v: i32 = 0\n    public init() => ()\n    public func bump(self: uniq/Self) => self.v += 1\nstruct L : B\n    public init() : base() => ()\n" + use);
        Assert.False(c.Bind().IsComplete);
        var issue = Assert.Single(c.Binding.Issues);
        if (denied is { } code)
        {
            Assert.Equal(code, issue.Code);
            return;
        }

        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Last();
        Assert.True(c.Binding.TryGetReceiverOperation(call, out var plan));
        Assert.Equal(ArgumentOperationKind.BaseBorrow, plan.Kind);
        Assert.Equal(SemanticsKind.Uniq, plan.AdaptedType!.Semantics);
        Assert.Equal("B", plan.BasePath!.Type.Symbol!.Name);
        Assert.Equal(ConstraintProof.Unknown, plan.ObjectCompatibility);
        Assert.Equal(DiagnosticCode.Unsupported_Kd, issue.Code);
        Assert.Same(call, issue.Node);
    }

    [Fact]
    public void StandardInheritedStorageDoesNotBorrowTheWholeBase()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base<T>\n    public var item: T\nstruct D: Base<i32>\nfunc use(x: ref/D) -> i32 => x.item");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var access = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single();
        Assert.True(c.Binding.TryGetReceiverOperation(access, out var plan));
        Assert.Equal(ArgumentOperationKind.StorageProjection, plan.Kind);
        Assert.Equal(ConstraintProof.Proven, plan.ObjectCompatibility);
        Assert.Equal("i32", access.TypeOf()!.Name);
    }

    [Theory]
    [InlineData("ref/D", true)]
    [InlineData("ref/Base", false)]
    [InlineData("ref/Sibling", false)]
    public void ProtectedAccessUsesTheOriginalReceiver(string receiver, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"open struct Base\n    protected var item: i32\nstruct Sibling: Base\nstruct D: Base\n    func use(x: {receiver}) -> i32 => x.item");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Theory]
    [InlineData("struct Box\n    let secret: i32\n    public init(value: i32) => self.secret = value\nlet b = Box.init(1)\nlet n = b.secret")]
    [InlineData("open struct Base\n    protected var item: i32\nstruct Sibling: Base\nstruct D: Base\n    func use(x: ref/Sibling) -> i32 => x.item")]
    public void AnInaccessibleStoredPropertyIsAnAccessFault(string source)
    {
        // The Name resolves; only its access fails (PLAN G16: formerly UnresolvedBinding_Kd).
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InaccessibleBinding_Kd);
    }

    [Fact]
    public void AccessorFailureCannotFallBackToAnotherProperty()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public var item: i32\nstruct D: Base\n    public var item: i32\n        private get\nfunc use(x: ref/D) -> i32 => x.item");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InaccessibleBinding_Kd);
    }

    [Theory]
    [InlineData("ref", "ref", ArgumentAdaptation.Exact)]
    [InlineData("uniq", "uniq", ArgumentAdaptation.SameSemanticsReborrow)]
    [InlineData("uniq", "ref", ArgumentAdaptation.CrossSemanticsBorrow)]
    public void DirectReceiverCallsRetainRequiredBorrowOperations(string input, string expected, ArgumentAdaptation quality)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct S\n    public func f(self: {expected}/Self) -> i32 => 1\nfunc use(x: {input}/S) -> i32 => x.f()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(quality, Call(c).CallOf()!.ReceiverOperation.Adaptation);
    }

    [Fact]
    public void OwningPlacesMayBeBorrowedForADirectReceiver()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S\n    public func f(self: ref/Self) -> i32 => 1\nfunc use(x: S) -> i32 => x.f()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(ArgumentOperationKind.Borrow, Call(c).CallOf()!.ReceiverOperation.Kind);
    }

    [Fact]
    public void AdaptationAdvantagesAcrossSourceArgumentsAreIncomparable()
    {
        // SPEC 7.3: the receiver shape is common to the group, so only the explicit arguments are compared. SPEC 7.4: the
        // positions keep one mode each where the Types overlap, so the two-layer inputs decide the classes (Reborrow against one
        // shared reference through two layers) at the disjoint positions.
        var c = CompilationTestHelper.ParseSuccess("struct S\n    public func f(self: uniq/Self, x: ref/i32, y: uniq/(uniq/i64 during a)) -> i32 => 1\n    public func f(self: uniq/Self, x: uniq/(uniq/i32 during a), y: ref/i64) -> i32 => 2\nfunc use(s: uniq/S, x: uniq/(uniq/i32 during a), y: uniq/(uniq/i64 during a)) -> i32 => s.f(x, y)");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, Call(c)) && x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    [Theory]
    [InlineData("struct S\n    public func f<U>(self: uniq/Self, x: U) -> i32 => 1\n    public func f(self: ref/Self, x: i32) -> i32 => 2")]
    [InlineData("struct S\n    public func f(self: uniq/Self, x: ref/i32) -> i32 => 1\n    public func f(self: ref/Self, x: uniq/i64) -> i32 => 2")]
    [InlineData("struct S\n    public func f(self) -> i32 => 1\n    public func f(self: Self, x: i32) -> i32 => x")]
    public void FunctionsOfOneNameShareOneReceiverShape(string source)
    {
        // SPEC 7.3: differing receiver shapes within one member group are a declaration error.
        var c = CompilationTestHelper.ParseSuccess(source + "\nfunc use(s: uniq/S, x: i32) -> i32 => s.f(x)");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(2, c.Binding.Issues.Count(x => x.Code == DiagnosticCode.ReceiverShapeMismatch_Kd));
    }

    [Fact]
    public void GenericPreferenceAppliesAfterTheCommonReceiverAcquisition()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S\n    public func f<U>(self: uniq/Self, x: U) -> i32 => 1\n    public func f(self: uniq/Self, x: i32) -> i32 => 2\nfunc use(s: uniq/S, x: i32) -> i32 => s.f(x)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Empty(Call(c).CallOf()!.TypeArguments.ToArray());
    }

    [Fact]
    public void InheritedTypeFunctionWitnessPreservesBaseArguments()
    {
        var c = CompilationTestHelper.ParseSuccess("struct Box<T>\ncontract C\n    associate E\n    func f(x: E) -> E\nopen struct Base<T>\n    public func f(x: Box<T>) -> Box<T> => x@move\nstruct D<U>: Base<U>\n    Self is C\n    associate C.E is Box<U>");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var witness = Assert.Single(Path(c, "D", "C").Witnesses);
        Assert.Equal("Base", witness.Function!.DeclaringType.Symbol!.Name);
        Assert.NotNull(witness.Function.BasePath);
        Assert.Equal(ConstraintProof.Proven, witness.Function.ObjectCompatibility);
    }

    [Fact]
    public void InheritedSharedWitnessHasAProvenReceiverContract()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f(self: ref/Self) -> i32\nopen struct Base\n    public func f(self: ref/Self) -> i32 => 1\nstruct D: Base\n    Self is C");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var path = Path(c, "D", "C");
        var witness = Assert.Single(path.Witnesses);
        Assert.True(path.IsVerified);
        Assert.NotNull(path.GetImplementation(witness.Identity));
        Assert.Equal("D", witness.Function!.RequirementReceiver!.Components[0].Name);
        Assert.Equal("Base", witness.Function.ImplementationReceiver!.Components[0].Name);
        Assert.Equal(ConstraintProof.Proven, witness.Function.ObjectCompatibility);
    }

    [Theory]
    [InlineData("self: Self", "i32", "1")]
    [InlineData("self: ref/Self", "Self", "missing")]
    [InlineData("self: ref/Self, other: Self", "i32", "1")]
    public void ReceiverProjectionDoesNotRewriteOwnersResultsOrOtherArguments(string parameters, string result, string expression)
    {
        var c = CompilationTestHelper.ParseSuccess($"contract C\n    func f({parameters}) -> {result}\nopen struct Base\n    public func f({parameters}) -> {result} => {expression}\nstruct D: Base\n    Self is C");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code is DiagnosticCode.MissingContractImplementation_Kd or DiagnosticCode.IncompatibleContractImplementation_Kd);
    }

    [Theory]
    [InlineData("self: i32")]
    [InlineData("self: ref/ref/Self")]
    [InlineData("self: raw/Self")]
    public void InvalidReceiverDeclarationsCannotSupplyCalls(string parameter)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct S\n    func f({parameter}) => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.InvalidTypeFormation_Kd);
    }

    // R7-E2 E2-1 (SPEC 6.1, 7.3, 23.1.2): a constructor's parameter named `self` repeats its implicit receiver's Name; it is no receiver
    // (SPEC 9.3, 6.3.1), so its Type is judged by no receiver rule and the duplicate is its one record (G1141-in B1, k8t, DECISIONS Q13
    // class 4: InvalidTypeFormation_Kd -1); a named function's invalid receiver alone is its own record.
    [Theory]
    [InlineData("init(self: i32) => ()", "DuplicateBinding_Kd")]
    [InlineData("init(self: ref/Self) => ()", "DuplicateBinding_Kd")]
    [InlineData("func f(self: i32) => ()", "InvalidTypeFormation_Kd")]
    public void AConstructorsSelfParameterIsADuplicateAndItsOwnReceiver(string member, string records)
    {
        var c = CompilationTestHelper.ParseSuccess($"struct S\n    {member}");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(records.Split('|'), CompilationTestHelper.BindingErrors(c).Select(static x => x.Code).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void UnqualifiedInstanceCallsCannotPretendToBeUnboundCalls()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S\n    func f(self: ref/Self) => ()\n    func use(x: ref/Self) => f(x)");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Call(c).CallOf());
    }

    [Fact]
    public void APropertyStillCommitsTheValueRoleWhenACallWasWritten()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public func f() -> i32 => 1\nstruct D: Base\n    public var f: i32\nfunc use(x: ref/D) -> i32 => x.f()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.NotCallable_Kd);
    }

    // SPEC 9.6 makes this ambiguous: the arguments never select a path. Both namespaces' complete paths are evaluated before either
    // publishes (R7-N1 c-b; BU-117's Unsupported_Kd removed under its removal condition), and both succeed: AmbiguousBinding_Kd at the access.
    [Fact]
    public void CallArgumentsCannotDisambiguateTypeAndValuePaths()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S\n    public func f(x: i32) -> i32 => x\nstruct Other\n    public func f(self: ref/Self, x: string) -> i32 => 1\nfunc use(S: ref/Other) -> i32 => S.f(1)");
        Assert.False(c.Bind().IsComplete);
        var issue = Assert.Single(c.Binding.Issues);
        Assert.Equal((DiagnosticCode.AmbiguousBinding_Kd, "S.f"), (issue.Code, issue.Node.ToString()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CandidateOrderDoesNotChangeReceiverShapeDiagnostics(bool reversed)
    {
        // SPEC 7.3: overloads that differ only in receiver shape are a declaration error, whatever their order.
        const string Shared = "    public func f(self: ref/Self) -> i32 => 1\n";
        const string Exclusive = "    public func f(self: uniq/Self) -> i32 => 2\n";
        var c = CompilationTestHelper.ParseSuccess("struct S\n" + (reversed ? Exclusive + Shared : Shared + Exclusive) + "func use(x: uniq/S) -> i32 => x.f()");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(2, c.Binding.Issues.Count(x => x.Code == DiagnosticCode.ReceiverShapeMismatch_Kd));
    }

    [Fact]
    public void NamedArgumentsAreComparedBySourcePosition()
    {
        // SPEC 7.4: the positions and the names keep one mode each where the Types overlap, so the second declaration's Types are disjoint.
        var c = CompilationTestHelper.ParseSuccess("struct S\n    public func f(self: ref/Self, a: i32, b: uniq/i32) -> i32 => 1\n    public func f(self: ref/Self, b: ref/i64, a: i64) -> i32 => 2\nfunc use(s: ref/S, x: uniq/i32) -> i32 => s.f(b: x, a: 1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(2, Call(c).CallOf()!.ArgumentToParameter[0]);
        Assert.Equal(ArgumentAdaptation.SameSemanticsReborrow, Call(c).CallOf()!.ArgumentOperations[0].Adaptation);
    }

    [Fact]
    public void FewerUsedDefaultsWinsOnlyAfterEquivalentEarlierJudgments()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S\n    public func f(self: ref/Self, x: i32, y: i32 = 0) -> i32 => 1\n    public func f(x: i32, self: ref/Self) -> i32 => 2\nfunc use(s: ref/S) -> i32 => s.f(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(1, Call(c).CallOf()!.Target.ReceiverIndex);
    }

    [Fact]
    public void ExpectedResultsFilterCandidatesWithoutAdaptingTheirResults()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S\n    public func f(self: ref/Self, x: i32) -> i32 => 1\n    public func f(self: ref/Self, x: i64) -> bool => true\nfunc use(s: ref/S) -> bool => s.f(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal("bool", Call(c).CallOf()!.ReturnType.Name);
    }

    [Fact]
    public void ASelectedProjectedMethodDoesNotRetryAfterItsEffectProofFails()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public func f<U>(self: uniq/Self, x: U) -> i32 => 1\n    public func f(self: uniq/Self, x: i32) -> i32 => 2\nstruct D: Base\nfunc use(s: uniq/D, x: i32) -> i32 => s.f(x)");
        Assert.False(c.Bind().IsComplete);
        Assert.True(c.Binding.TryGetReceiverOperation(Call(c), out var plan));
        Assert.Equal(SemanticsKind.Uniq, plan.ParameterType!.Semantics);
        Assert.Equal(ConstraintProof.Unknown, plan.ObjectCompatibility);
    }

    [Fact]
    public void ReceiverExpressionsHaveOneSourceAnchorBeforeExplicitArguments()
    {
        var c = CompilationTestHelper.ParseSuccess("struct S\n    public func f(value: i32, self: ref/Self) -> i32 => value\nfunc receiver(x: ref/S) -> ref/S => x\nfunc argument() -> i32 => 1\nfunc use(x: ref/S) -> i32 => receiver(x).f(argument())");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single(x => x.Method is MemberAccessKoto);
        var plan = call.CallOf()!;
        Assert.Same(((MemberAccessKoto)call.Method!).Left, plan.ReceiverOperation.Source);
        Assert.IsType<InvocationKoto>(plan.ReceiverOperation.Source);
        Assert.Same(call.ArgumentNodes[0], plan.ArgumentOperations[0].Source);
        Assert.Equal(1, plan.ReceiverOperation.ParameterIndex);
    }

    [Fact]
    public void ProjectedSharedAccessorWitnessIsProvenByItsReceiverContract()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    property item: i32 has get\nopen struct Base\n    public computed item: i32\n        get(self: ref/Self) -> i32 => 1\nstruct D: Base\n    Self is C");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var path = Path(c, "D", "C");
        var witness = Assert.Single(path.PropertyWitnesses);
        Assert.Equal(PropertyWitnessKind.AccessorCall, witness.Kind);
        Assert.Equal(ConstraintProof.Proven, witness.ObjectCompatibility);
        Assert.NotNull(witness.BasePath);
        Assert.NotNull(path.GetPropertyWitness(witness.Identity, PropertyAccessorKind.Get));
    }

    [Fact]
    public void ProjectedAccessorAccessRetainsItsBaseBorrowPlan()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public computed item: i32\n        get(self: ref/Self) -> i32 => 1\nstruct D: Base\nfunc use(x: ref/D) -> i32 => x.item");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single();
        Assert.True(c.Binding.TryGetReceiverOperation(use, out var plan));
        Assert.Equal(ArgumentOperationKind.BaseBorrow, plan.Kind);
        Assert.Equal(ConstraintProof.Proven, plan.ObjectCompatibility);
        Assert.Same(plan.SourceType!.Origin, plan.ParameterType!.Origin);
    }

    [Theory]
    [InlineData("ref", false)]
    [InlineData("uniq", true)]
    public void StandardStorageProjectionPreservesWritePermissions(string semantics, bool valid)
    {
        var c = CompilationTestHelper.ParseSuccess($"open struct Base\n    public var item: i32\nstruct D: Base\nfunc use(x: {semantics}/D) => x.item = 1");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Theory]
    [InlineData("public", DiagnosticCode.DuplicateBinding_Kd)]
    [InlineData("private", DiagnosticCode.IncompatibleContractImplementation_Kd)]
    public void PublicConformanceCannotUseInvalidOrPrivateSelectedImplementation(string baseAccess, DiagnosticCode failure)
    {
        var c = CompilationTestHelper.ParseSuccess("public contract C\n    func f() -> i32\npublic open struct Base\n    " + baseAccess + " func f() -> i32 => 1\npublic struct D: Base\n    Self is C\n    private func f() -> i32 => 2");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == failure);
    }

    [Fact]
    public void ConditionalInheritedWitnessUsesBaseConditionsWithDerivedArguments()
    {
        var c = CompilationTestHelper.ParseSuccess("contract C\n    func f() -> i32\nopen struct Base<T>\n    Self is C when T is Copy\n        public func f() -> i32 => 1\nstruct D<U>: Base<U>\n    Self is C when U is Copy");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal("Base", Assert.Single(Path(c, "D", "C").Witnesses).Function!.DeclaringType.Symbol!.Name);
    }

    [Fact]
    public void AncestorPathsKeepTheFullInheritedFunctionCorrespondence()
    {
        var c = CompilationTestHelper.ParseSuccess("contract A\n    func f() -> i32\ncontract C: A\nopen struct Base<T>\n    public func f() -> i32 => 1\nstruct D<U>: Base<U>\n    Self is A when U is Copy\n    Self is C when U is Owned");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var d = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(x => x.Name == "D").TypeOf()!;
        var a = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ContractKoto>().Single(x => x.Name == "A").SymbolOf()!;
        var paths = c.Binding.GetConformanceDefinition(d, a)!.Paths;
        Assert.Equal(2, paths.Count);
        Assert.All(paths, x => Assert.NotNull(Assert.Single(x.Witnesses).Function!.BasePath));
    }

    [Theory]
    [InlineData("access")]
    [InlineData("receiver")]
    public void RebindInvalidatesAndRestoresCallOperations(string change)
    {
        const string Source = "struct S\n    public func f(self: ref/Self) -> i32 => 1\nfunc use(x: ref/S) -> i32 => x.f()";
        var c = CompilationTestHelper.ParseSuccess(Source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        var fragment = CompilationTestHelper.ParseSuccess(change == "access" ? Source.Replace("public func", "private func", StringComparison.Ordinal) : Source.Replace("self: ref", "self: uniq", StringComparison.Ordinal));
        var original = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "f");
        var replacement = KotoTree.Walk(fragment.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "f");
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        var parent = original.Parent!;
        var call = Call(c);
        var oldPlan = call.CallOf();
        Assert.True(KotoHelper.Replace(parent, original, replacement));
        Assert.False(c.Binding.Bind(BindingMode.Final).IsComplete);
        Assert.Null(call.CallOf());
        Assert.False(c.Binding.TryGetReceiverOperation(call, out _));
        Assert.True(KotoHelper.Replace(parent, replacement, original));
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        Assert.Same(oldPlan, call.CallOf());
        Assert.Equal(0, call.CallOf()!.Target.ReceiverIndex);
    }

    // A base's method, an inherited Field and an own one on one receiver, read and written: a later pass, warm or after an edit, forms the
    // receiver operations again, each at its own use, so every operation and every published adjustment is the first Bind's.
    [Fact]
    public void ARebindFormsEveryReceiverOperationAgainAtItsUse()
    {
        var c = CompilationTestHelper.ParseSuccess(
            "open struct Base\n    public var item: i32 = 3\n    public init() => ()\n    public func peek(self: ref/Self) -> i32 => self.item + 1\n" +
            "struct Derived: Base\n    public var own: i32 = 7\n    public init() : base() => ()\n" +
            "func all(d: ref/Derived) -> i32 => d.peek() * 100 + d.item * 10 + d.own\nfunc put(d: uniq/Derived) -> ()\n    d.item = 5\n    d.own = 9");
        var first = Bound();
        Assert.True(first.Count(static x => x.Source is not null) > 2);
        Assert.Contains(first, static x => x.Adjust.Adaptation == HirAdaptation.BaseBorrow);
        Assert.Contains(first, static x => x.Adjust.Adaptation == HirAdaptation.StorageProjection);
        Assert.Equal(first, Bound());
        c.NoteSyntaxEdit(c.Kotonoha.RootKoto);
        Assert.Equal(first, Bound());

        (HirAdjust Adjust, Koto? Source, ArgumentOperationKind Kind)[] Bound()
        {
            Assert.True(c.Bind().IsComplete, Describe(c));
            return [.. KotoTree.Walk(c.Kotonoha.RootKoto).Select(x => (HirTables.AdjustOf(x), c.Binding.TryGetReceiverOperation(x, out var operation) ? operation.Source : null, operation.Kind))];
        }
    }

    [Fact]
    public void RebindReplacesBaseTypeSubstitutions()
    {
        const string Source = "open struct Base<T>\n    public func f() -> i32 => 1\nstruct D: Base<i32>\nfunc use() -> i32 => D.f()";
        var c = CompilationTestHelper.ParseSuccess(Source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        var fragment = CompilationTestHelper.ParseSuccess(Source.Replace("Base<i32>", "Base<bool>", StringComparison.Ordinal));
        var d = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(x => x.Name == "D");
        var original = d.Bases[0];
        var replacement = KotoTree.Walk(fragment.Kotonoha.RootKoto).OfType<StructKoto>().Single(x => x.Name == "D").Bases[0];
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(d, original, replacement));
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        Assert.Equal("bool", Call(c).CallOf()!.DeclaringType!.Components[0].Name);
        Assert.Same(Call(c).CallOf()!.DeclaringType, Call(c).CallOf()!.BasePath!.Type);
        Assert.True(KotoHelper.Replace(d, replacement, original));
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        Assert.Equal("i32", Call(c).CallOf()!.DeclaringType!.Components[0].Name);
        Assert.Same(Call(c).CallOf()!.DeclaringType, Call(c).CallOf()!.BasePath!.Type);
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(512)]
    public void WarmBindReusesInheritedWitnessesPathsAndOperations(int count)
    {
        var source = new System.Text.StringBuilder("contract C\n    func f(x: i32) -> i32\n    property item: i32 has get\nopen struct Base<T>\n    public var item: i32\n    public func f(x: i32) -> i32 => x\n    public func f<U>(x: U) -> i32 => 1\n");
        for (var i = 0; i < count; i++)
        {
            source.Append("struct D").Append(i).Append("<T>: Base<T>\n    Self is C when T is Copy\n    public func read(self: ref/Self) -> i32 => self.item\nfunc use").Append(i).Append("(x: ref/D").Append(i).Append("<i32>) -> i32 => D").Append(i).Append("<i32>.f(x.read())\n");
        }

        var c = CompilationTestHelper.ParseSuccess(source.ToString());
        Assert.True(c.Bind().IsComplete, Describe(c));
        var allocated = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.Equal(0, allocated);
    }

    // SPEC 6.2.2, 9.6 (DECISIONS BU-220, R7-N5 B7c): an edit empties the member path interner, so a derived clause it replaces leaves no
    // path: the edit replaces D0's clause `Mid` by `Base` (D0's path through `Mid` heads a depth-3 chain and is the parent of the path
    // through Mid's clause), the rebind interns the current program's paths only and the removed clause is collected. Fails on an
    // interner kept across edits, and on a row at the clause named last (C-518: Mid's row kept D0's path).
    [Fact]
    public void AnEditRemovingADerivedClauseLeavesNoPathOfIt()
    {
        var c = CompilationTestHelper.ParseSuccess("open struct Base\n    public var item: i32\n    public func get(self: ref/Self) -> i32 => self.item\nopen struct Mid: Base\n    public var other: i32\n" +
            "struct D0: Mid\n    public func read(self: ref/Self) -> i32 => self.item + self.get()\nstruct D1: Mid\n    public func read(self: ref/Self) -> i32 => self.item + self.get()\n");
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(5, c.Binding.MemberPathCount);
        var removed = ReplaceD0Base(c);
        Assert.True(c.Bind().IsComplete, Describe(c));
        Assert.Equal(4, c.Binding.MemberPathCount);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(removed.IsAlive);
    }

    // Replaces D0's base clause `Mid` by `Base`, an edit, and returns the removed clause.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference ReplaceD0Base(Compilation c)
    {
        var d0 = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(static x => x.Name == "D0");
        var donor = KotoTree.Walk(CompilationTestHelper.ParseSuccess("open struct Base\nstruct D0: Base\n").Kotonoha.RootKoto).OfType<StructKoto>().Single(static x => x.Name == "D0");
        var removed = d0.Bases[0];
        Assert.True(KotoHelper.Replace(d0, removed, ParseTestHelper.Detach(donor.Bases[0], new CodeBlockKoto(d0.CodeContext))));
        return new(removed);
    }

    private static BoundConformancePath Path(Compilation c, string type, string contract)
    {
        var t = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<StructKoto>().Single(x => x.Name == type).TypeOf()!;
        var target = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ContractKoto>().Single(x => x.Name == contract).SymbolOf()!;
        return Assert.Single(c.Binding.GetConformanceDefinition(t, target)!.Paths, x => x.InheritedFrom is null);
    }

    private static InvocationKoto Call(Compilation c) => Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
