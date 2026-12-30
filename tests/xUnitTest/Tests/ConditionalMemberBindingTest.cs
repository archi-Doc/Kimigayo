// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class ConditionalMemberBindingTest
{
    // A signature-preserving independent failure still permits the old call only when no rejected declaration part exists.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARejectedMarkerPreventsConditionalSelectionDespiteASignatureFailure(bool rejected)
    {
        var marker = rejected ? "        #Unknown\n" : string.Empty;
        var c = Parse("contract C\nstruct S<T>\n    Self is C when T is Copy\n" + marker +
            "        public func f<a/A, b/B>(p: a/A, q: b/B) -> ()\n            _ = p@move\n            _ = q@move\n" +
            "func use() => S<i32>.f(1, 2)");
        var function = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "f");
        var call = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>().Single();
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.False(c.Bind().IsComplete);
            Assert.Equal(BindingRequirement.CaseLimit, function.FailureOf());
            Assert.DoesNotContain(c.Binding.DerivedIssues, x => ReferenceEquals(x.Node, function));
            Assert.Equal(!rejected, call.CallOf() is not null);
            Assert.Equal(
                rejected ? ["UnresolvedBinding_Kd", "OwnershipCaseLimit_Kd"] : ["OwnershipCaseLimit_Kd"],
                CompilationTestHelper.BindingErrors(c).Select(x => x.Code));
        }
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void DirectCallRequiresSubstitutedBlockConditions(string argument, bool valid)
    {
        var c = Parse($"contract C\n    func f() -> i32\nstruct S<T>\n    Self is C when T is Copy\n        public func f() -> i32 => 1\nfunc use() -> i32 => S<{argument}>.f()");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        if (valid)
        {
            var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
            Assert.Equal("i32", call.CallOf()!.DeclaringType!.Components[0].Name);
        }
    }

    // SPEC 7.5, 15.3.1 (PLAN G3133): a constructor's clauses name a slot of its Type through `self`, as its inputs and its body do. Fail-before on b018c958d: `self.t` was InvalidOriginBinding_Kd.
    [Theory]
    [InlineData("t", "")]
    [InlineData("self.t", "")]
    [InlineData("self.u", "InvalidOriginBinding_Kd")]
    public void AConstructorsClauseNamesASlotOfItsTypeThroughSelf(string origin, string expected)
    {
        var c = Parse($"struct Chosen<F> {{origin t}}\n    public let item: ref{{t}}/i32\n    let pick: F\n    public init(list: ref{{t}}/Array<i32>, pick: F)\n" +
            $"        F is Callable<(ref{{{origin}}}/Array<i32>) -> i32>\n        _ = pick(list)\n        self.item = list[0]@ref\n        self.pick = pick@move");
        Assert.Equal(expected.Length == 0, c.Bind().IsComplete);
        Assert.Equal(expected, string.Join(' ', CompilationTestHelper.BindingErrors(c).Select(x => x.Code).Distinct()));
    }

    // SPEC 7.5, 8.8.2: a block member's own Constraint on the declaring Type's parameter joins the block's condition; the body
    // relies on both, and a call is applicable only as both hold (PLAN G484).
    [Theory]
    [InlineData("i32", true)]
    [InlineData("Plain", false)]
    public void ABlockMembersConstraintOnTheDeclaringParameterJoinsTheCondition(string argument, bool valid)
    {
        var c = Parse("contract C\nstruct Plain\n    Self is Copy\n    var x: i32\nstruct S<T>\n    var t: T\n    Self is C when T is Copy\n        public func same(self: ref/Self) -> bool\n" +
            $"            T is Equatable\n            let a = self.t\n            return a == self.t\nfunc use(s: ref/S<{argument}>) -> bool => s.same()");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        Assert.Equal(valid ? [] : ["NoApplicableOverload_Kd"], CompilationTestHelper.BindingErrors(c).Select(x => x.Code));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyBlockBodiesReceiveTheCondition(bool outside)
    {
        var c = Parse("contract C\nstruct S<T>\n    func copy<U>(x: U) -> U\n        U is Copy\n        return x\n    Self is C when T is Copy\n        public func inside(x: T) -> T => copy(x)\n" + (outside ? "    func outside(x: T) -> T => copy(x)" : string.Empty));
        Assert.True(c.Bind().IsComplete == !outside, Describe(c));
    }

    [Fact]
    public void FunctionAndOuterGenericSlotsAreSubstitutedIndependently()
    {
        var c = Parse("contract C\nstruct S<T>\n    Self is C when T is Copy\n        public func f<U>(x: T, y: U) -> U => y@move\nfunc use() -> bool => S<i32>.f(1, true)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Equal("bool", call.CallOf()!.TypeArguments[0]!.Name);
        Assert.Equal("bool", call.TypeOf()!.Name);
    }

    [Theory]
    [InlineData("Copy", true)]
    [InlineData("Owned", false)]
    public void SelectedImplementationMustProveAnotherBlocksConditions(string condition, bool valid)
    {
        var c = Parse($"contract A\n    func f()\ncontract B\nstruct S<T>\n    Self is A when T is {condition}\n    Self is B when T is Copy\n        public func f() => ()");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void AssociatedSpecificationsInBlocksAreValidated(string argument, bool valid)
    {
        var c = Parse($"contract C\n    associate E\n    E is Copy\n    func f(x: E) -> E\nstruct S<T>\n    Self is C when T is Copy\n        associate C.E is {argument}\n        public func f(x: {argument}) -> {argument} => x");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BlockMembersShareOuterDuplicateRules(bool outside)
    {
        var second = outside ? "    public func f() => ()" : "    Self is B when T is Owned\n        public func f() => ()";
        var c = Parse("contract A\ncontract B\nstruct S<T>\n    Self is A when T is Copy\n        public func f() => ()\n" + second);
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code == DiagnosticCode.DuplicateBinding_Kd);
    }

    [Fact]
    public void ComputedAccessorAndWitnessUseTheBlockEnvironment()
    {
        var c = Parse("contract C\n    property item: i32 has get\nstruct S<T>\n    func check<U>() -> i32\n        U is Copy\n        return 1\n    Self is C when T is Copy\n        public computed item: i32\n            get(self: ref/Self) => check<T>()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Fact]
    public void EnumAllowsConditionalFunctions()
    {
        var c = Parse("contract C\n    func f()\nenum S<T>\n    None\n    Self is C when T is Copy\n        public func f() => ()\nfunc use() => S<i32>.f()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("var field: i32")]
    [InlineData("struct Nested")]
    [InlineData("Self is Copy")]
    [InlineData("Self is C when T is Copy")]
    [InlineData("init() => ()")]
    [InlineData("drop => ()")]
    public void BlocksRejectLayoutOrNestedConformanceDeclarations(string member)
    {
        var c = Parse($"contract C\nstruct S<T>\n    Self is C when T is Copy\n        {member}", allowDiagnostics: true);
        Assert.True(TestDiagnostics.Of(c).Length != 0 || !c.Bind().IsComplete);
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void InstanceCallKeepsReceiverTypeAndOriginSubstitution(string argument, bool valid)
    {
        var c = Parse($"contract C\n    func f(self: ref/Self) -> i32\nstruct S<T>\n    Self is C when T is Copy\n        public func f(self: ref/Self) -> i32 => 1\nfunc use(x: ref/S<{argument}>) -> i32 => x.f()");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        if (valid)
        {
            var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
            Assert.NotNull(call.CallOf()!.Receiver);
            Assert.NotNull(call.CallOf()!.InputOrigins[0]);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConditionalSignaturesUseOnlyTheirDeclarationEnvironment(bool outside)
    {
        var members = "    Self is C when T is A\n        public func f(x: Box<T>) => ()\n";
        var c = Parse("contract A\ncontract C\nstruct Box<T>\n    T is A\nstruct S<T>\n" + members + (outside ? "    func outside(x: Box<T>) => ()" : string.Empty));
        Assert.True(c.Bind().IsComplete == !outside, Describe(c));
    }

    [Theory]
    [InlineData("T is A, T.(A).E is Copy")]
    [InlineData("T.(A).E is Copy, T is A")]
    public void AssociatedPremisesPrecedeDependentBlockSignatures(string conditions)
    {
        var c = Parse($"contract A\n    associate E\ncontract C\nstruct Box<T>\n    T is Copy\nstruct S<T>\n    Self is C when {conditions}\n        public func f(x: Box<T.(A).E>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("Copy", true)]
    [InlineData("Owned", false)]
    public void BlockConditionsApplyToPropertyWitnessesFromOtherBlocks(string condition, bool valid)
    {
        var c = Parse($"contract A\n    property item: i32 has get\ncontract B\nstruct S<T>\n    Self is A when T is {condition}\n    Self is B when T is Copy\n        public computed item: i32\n            get(self: ref/Self) => 1");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Theory]
    [InlineData("i32", "i32", true)]
    [InlineData("i32", "string", false)]
    public void BlockAssociatedBindingsRemainSeparateAcrossOverlappingPaths(string first, string second, bool valid)
    {
        var c = Parse($"contract A\n    associate E\ncontract B: A\ncontract C: A\nstruct S<T>\n    Self is B when T is Copy\n        associate A.E is {first}\n    Self is C when T is Owned\n        associate A.E is {second}");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Fact]
    public void BlockAssociatedBindingsRemainSeparateAcrossDisjointPaths()
    {
        var c = Parse("contract A\n    associate E\ncontract B: A\ncontract C: A\nstruct S<T>\n    Self is B when T is i32\n        associate A.E is i32\n    Self is C when T is string\n        associate A.E is string\nfunc use(x: S<i32>, y: S<string>) => ()");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var use = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "use");
        var contract = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ContractKoto>().Single(x => x.Name == "A").SymbolOf()!;
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(ConstraintProof.Proven, c.Binding.ResolveConformance(use.Parameters[i].Type.TypeOf()!, contract, use, out var path));
            Assert.Equal(i == 0 ? "i32" : "string", Assert.Single(path!.AssociatedTypes).Value.Name);
        }
    }

    [Fact]
    public void AssociatedSpecificationCannotTargetAnUnrelatedContract()
    {
        var c = Parse("contract A\n    associate E\ncontract B\nstruct S<T>\n    Self is B when T is Copy\n        associate A.E is i32");
        Assert.False(c.Bind().IsComplete);
    }

    [Fact]
    public void AssociatedSpecificationCannotPublishItsBindingOutsideTheBlock()
    {
        var c = Parse("contract C\n    associate E\nstruct S<T>\n    Self is C when T is Copy\n        associate C.E is i32\n        public func inside(x: Self.(C).E) => ()\n    func outside(x: Self.(C).E) => ()");
        Assert.False(c.Bind().IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Node.ToString().Contains("Self.(C).E", StringComparison.Ordinal));
    }

    [Fact]
    public void ConstraintErrorsCannotBeHiddenByAnotherApplicableCandidate()
    {
        var c = Parse("contract C\nstruct Bad\n    Self is C\nstruct S<T>\n    Self is C when T is Copy\n        public func f<U>(x: U) -> i32\n            U is Missing\n            return 1\n    public func f(x: i32) -> i32 => 2\nfunc use() -> i32 => S<i32>.f(1)");
        Assert.False(c.Bind().IsComplete);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Null(call.CallOf());
        Assert.NotEqual(BindingState.Resolved, call.StateOf());

        // SPEC 23.1.2: the failed candidate's clause publishes its missing name, and the declaration and the call rest on it.
        Assert.Equal(DiagnosticCode.UnresolvedBinding_Kd, Assert.Single(c.Binding.Issues).Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnknownConditionCannotCommitAnAlternative(bool proven)
    {
        var c = Parse("contract C\nstruct S<T>\n    Self is C when T is Copy\n        public func f(x: i32) -> i32 => 1\n    public func f<U>(x: U) -> i32 => 2\nfunc use<T>(x: S<T>) -> i32\n" + (proven ? "    T is Copy\n" : string.Empty) + "    return S<T>.f(1@i32)");
        Assert.True(c.Bind().IsComplete == proven, Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        if (proven)
        {
            Assert.Empty(((FunctionKoto)call.CallOf()!.Target.Declaration).GenericArguments);
        }
        else
        {
            Assert.Null(call.CallOf());
            Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, call) && x.Code == DiagnosticCode.UnprovenConstraint_Kd);
        }
    }

    // SPEC 10.1 (DECISIONS: G572 U2a): an unproven candidate is compared as though applicable. The plain f(self, a, b), strictly best by
    // its fewer defaults (SPEC 10.4 step 4; the order of a and b keeps the two apart, SPEC 9.1), is selected; a strictly best Unknown candidate is selected and its obligation fails (UnprovenConstraint_Kd); with no strictly best
    // candidate the call is ambiguous (the u8 row; Q13: it was UnprovenConstraint_Kd by the deferral).
    [Theory]
    [InlineData("public func f(self: ref/Self, a: i32, b: bool) -> i32 => 1\n    public func f(self: ref/Self, b: bool, a: i32, x: i32 = 0) -> i32\n        T is Equatable\n        return 2", true)]
    [InlineData("public func f(self: ref/Self, a: i32, b: bool) -> i32\n        T is Equatable\n        return 2\n    public func f(self: ref/Self, b: bool, a: i32, x: i32 = 0) -> i32 => 1", false)]
    [InlineData("public func f(self: ref/Self, a: i32, b: bool, x: i32 = 0) -> i32 => 1\n    public func f(self: ref/Self, b: bool, a: i32, x: u8 = 0) -> i32\n        T is Equatable\n        return 2", false, DiagnosticCode.AmbiguousBinding_Kd)]
    public void AnUnknownPremiseDefersOnlyASelectionItCanAffect(string members, bool selected, DiagnosticCode code = DiagnosticCode.UnprovenConstraint_Kd)
    {
        var c = Parse("struct S<T>\n    public var v: i32 = 0\n    " + members + "\nfunc g<U>(s: ref/S<U>) -> i32 => s.f(a: 1, b: true)");
        Assert.True(c.Bind().IsComplete == selected, Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        if (selected)
        {
            Assert.Equal(3, ((FunctionKoto)call.CallOf()!.Target.Declaration).Parameters.Count);
        }
        else
        {
            Assert.Null(call.CallOf());
            Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, call) && x.Code == code);
        }
    }

    [Fact]
    public void RefutedCandidateAllowsAnApplicableMemberOfTheCommittedGroup()
    {
        var c = Parse("contract C\nstruct S<T>\n    Self is C when T is Copy\n        public func f(x: i32) -> i32 => 1\n    public func f<U>(x: U) -> i32 => 2\nfunc use() -> i32 => S<string>.f(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Single(((FunctionKoto)call.CallOf()!.Target.Declaration).GenericArguments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConditionStrengthDoesNotBreakAnOrdinaryOverloadTie(bool reversed)
    {
        const string Copy = "    Self is A when T is Copy\n        public func f(x: i32) -> i32 => 1\n";
        const string Owned = "    Self is B when T is Owned\n        public func f(x: u32) -> i32 => 2\n";
        var c = Parse("contract A\ncontract B\nstruct S<T>\n" + (reversed ? Owned + Copy : Copy + Owned) + "func use() -> i32 => S<i32>.f(1)");
        Assert.False(c.Bind().IsComplete);
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        Assert.Null(call.CallOf());
        Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, call) && x.Code == DiagnosticCode.AmbiguousBinding_Kd);
    }

    [Fact]
    public void InapplicableGroupDoesNotReopenOuterLookup()
    {
        var c = Parse("contract C\ngroup G\n    func f(x: i32) -> i32 => 1\n    struct S<T>\n        Self is C when T is Copy\n            func f(x: i32) -> i32 => 2\n        func use() -> i32 => f(1)");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>()).CallOf());
    }

    // SPEC 8.8.1: a non-call use judges the member's condition after lookup, over a path that selects it: a Type path for the Type
    // function `f` (a value path fails before it, SPEC 9.6 ¶2: QualificationRequiredTest's ValuePath Theory), a value path for `item`.
    [Theory]
    [InlineData("struct S<T>", "S<string>", "f", "public func f() -> i32 => 1")]
    [InlineData("struct S<T>", "x", "item", "public computed item: i32\n            get(self: ref/Self) => 1")]
    [InlineData("enum S<T>\n    A(T)", "x", "item", "public computed item: i32\n            get(self: ref/Self) => 1")]
    public void NonCallUsesCheckTheSameConditionAndKeepUnsupportedOperationsPending(string type, string left, string name, string member)
    {
        var c = Parse($"contract C\n{type}\n    Self is C when T is Copy\n        {member}\nfunc use(x: ref/S<string>) => {left}.{name}");
        Assert.False(c.Bind().IsComplete);
        var access = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<MemberAccessKoto>().Single(x => x.Right.ToString() == name);
        Assert.Contains(c.Binding.Issues, x => ReferenceEquals(x.Node, access) && x.Code == DiagnosticCode.UnsatisfiedConstraint_Kd);
    }

    [Fact]
    public void ANonCallUseOfAProvenConditionalFunctionIsAccepted()
    {
        var c = Parse("contract C\nstruct S<T>\n    Self is C when T is Copy\n        public func f() -> i32 => 1\nfunc use() => S<i32>.f");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("None")]
    [InlineData("var item: i32 = 1")]
    public void EnumBlocksRejectCasesAndStoredProperties(string member)
    {
        var c = Parse($"contract C\nenum S<T>\n    None\n    Self is C when T is Copy\n        {member}", allowDiagnostics: true);
        Assert.True(TestDiagnostics.Of(c).Length != 0 || !c.Bind().IsComplete);
    }

    [Fact]
    public void InapplicableMemberDoesNotReopenBaseLookup()
    {
        var c = Parse("contract C\nopen struct Base\n    public func f() -> i32 => 1\nstruct S<T>: Base\n    Self is C when T is Copy\n        public func f() -> i32 => 2\nfunc use() -> i32 => S<string>.f()");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>()).CallOf());
    }

    [Fact]
    public void AssociatedBlockSignatureCanUseItsOwnBinding()
    {
        var c = Parse("contract C\n    associate E\n    func f(x: E) -> E\nstruct S<T>\n    Self is C when T is Copy\n        associate C.E is i32\n        public func f(x: Self.(C).E) -> Self.(C).E => x\nfunc use() -> i32 => S<i32>.f(1)");
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void AdditionalBlockAssociatedRequirementsAreProved(string binding, bool valid)
    {
        var c = Parse($"contract C\n    associate E\nstruct S<T>\n    Self is C when T is Copy\n        associate C.E is {binding} and Copy");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OuterAssociatedPremisesAreCollectedBeforeBlockConditions(bool reversed)
    {
        const string Contracts = "contract A\n    associate E\n    E is Copy\ncontract C\nstruct Box<T>\n    T is Copy\n";
        const string Type = "struct S<T>\n    T is A\n    Self is C when T.(A).E is Copy\n        public func f(x: Box<T.(A).E>) => ()\n";
        var c = Parse(reversed ? Type + Contracts : Contracts + Type);
        Assert.True(c.Bind().IsComplete, Describe(c));
    }

    [Theory]
    [InlineData("i32", true)]
    [InlineData("string", false)]
    public void InheritedConditionalMemberUsesItsDeclaringBaseArguments(string argument, bool valid)
    {
        var c = Parse($"contract C\nopen struct Base<T>\n    Self is C when T is Copy\n        public func f(x: T) -> T => x\nstruct S<U>: Base<{argument}>\nfunc use(x: {argument}) -> {argument} => S<bool>.f(x)");
        Assert.True(c.Bind().IsComplete == valid, Describe(c));
        if (valid)
        {
            var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
            Assert.Equal("Base", call.CallOf()!.DeclaringType!.Symbol!.Name);
            Assert.Equal(argument, call.CallOf()!.DeclaringType!.Components[0].Name);
        }
    }

    // SPEC 8.8.2, 10.1, 11.3 (PLAN G2989): a conditional Property is judged by its accessor's call, as a function of the block is by its own. late: `b`'s region, which the condition
    // reads, is solved behind the Closure's body: by `static` alone, or by the parameter's Origin too. refuted, unknown: the receiver's own Type argument decides; a refuted
    // function is no candidate of its name (10.1), so its record is the selection's. Dev f51722958 refused the first; the others are guards.
    [Theory]
    [InlineData("late", "func f(p: ref{static}/i32, n: ref/i32)\n    var b = p\n    let g = func [b] () -> i32\n        let s = S.init(some(.Some(b)))\n        return CALL\n    let r = g()\n    b = p\n", "Owned", "")]
    [InlineData("late, not static", "func f(p: ref{static}/i32, n: ref/i32)\n    var b = p\n    let g = func [b] () -> i32\n        let s = S.init(some(.Some(b)))\n        return CALL\n    let r = g()\n    b = n\n", "Owned", "UnprovenConstraint_Kd: return CALL")]
    [InlineData("proven", "func f(s: ref/S<i32>) -> i32\n    return CALL\n", "Copy", "")]
    [InlineData("refuted", "func f(s: ref/S<Array<i32>>) -> i32\n    return CALL\n", "Copy", "UnsatisfiedConstraint_Kd: return CALL")]
    [InlineData("unknown", "func f<T>(s: ref/S<T>) -> i32\n    return CALL\n", "Copy", "UnprovenConstraint_Kd: return CALL")]
    public void AConditionalPropertyIsJudgedByItsAccessorsCall(string form, string body, string condition, string records)
    {
        var types = $"contract Mark\nstruct S<T>\n    public let v: T\n    public init(v: T) => self.v = v@move\n    Self is Mark when T is {condition}\n        public computed prop: i32\n            get() => 3\n        public func take(self: ref/Self) -> i32 => 3\n" +
            "func some(x: Option<ref{origin q}/i32>) -> ref{q}/i32\n    return match x\n        .Some(let v) => v\n        .None => $abort(\"none\")\n";
        CompilationTestHelper.AssertRecordsAtLines(form, types + body.Replace("CALL", "s.prop", StringComparison.Ordinal) + "public func main() => ()\n", records.Replace("CALL", "s.prop", StringComparison.Ordinal));
        records = records.Replace("UnsatisfiedConstraint_Kd", "NoApplicableOverload_Kd", StringComparison.Ordinal);
        CompilationTestHelper.AssertRecordsAtLines($"{form}: function", types + body.Replace("CALL", "s.take()", StringComparison.Ordinal) + "public func main() => ()\n", records.Replace("CALL", "s.take()", StringComparison.Ordinal));
    }

    [Fact]
    public void RegisteringTheBlockDoesNotAssumeItsConformance()
    {
        var c = Parse("contract A\n    func f()\nstruct S<T>\n    func demand<U>()\n        U is A\n        ()\n    Self is A when T is Copy\n        public func unrelated() => demand<Self>()");
        Assert.False(c.Bind().IsComplete);
        Assert.Null(Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>()).CallOf());
    }

    [Theory]
    [InlineData("condition")]
    [InlineData("member")]
    [InlineData("associated")]
    public void RebindingInvalidatesBlockMetadataAndCallPlans(string change)
    {
        const string Source = "contract C\n    associate E\n    func f() -> i32\nstruct S<T>\n    Self is C when T is Copy\n        associate C.E is i32\n        public func f() -> i32 => 1\nfunc use() -> i32 => S<i32>.f()";
        var c = Parse(Source);
        Assert.True(c.Bind().IsComplete, Describe(c));
        var fragment = Parse(Source.Replace("T is Copy", "T is string", StringComparison.Ordinal).Replace("associate C.E is i32", "associate C.E is Missing", StringComparison.Ordinal).Replace("public func f", "private func f", StringComparison.Ordinal));
        Koto Select(Compilation compilation) => change switch
        {
            "condition" => KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<IsKoto>().Single(x => x.Left.ToString() == "T").Right,
            "associated" => KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<IsKoto>().Single(x => x.IsAssociatedConstraint).Right,
            _ => KotoTree.Walk(compilation.Kotonoha.RootKoto).OfType<FunctionKoto>().Single(x => x.Name == "f" && !x.IsRequirement),
        };
        var original = Select(c);
        var replacement = Select(fragment);
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        var parent = original.Parent!;
        var call = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<InvocationKoto>());
        var retained = call.CallOf()!;
        Assert.True(KotoHelper.Replace(parent, original, replacement));
        Assert.False(c.Binding.Bind(BindingMode.Final).IsComplete);
        if (change != "associated")
        {
            Assert.Null(call.CallOf());
        }

        Assert.True(KotoHelper.Replace(parent, replacement, original));
        Assert.True(c.Binding.Bind(BindingMode.Final).IsComplete, Describe(c));
        Assert.Same(retained, call.CallOf());
    }

    [Fact]
    public void ConditionalBlockWritingAndSerializationPreserveTreeAndBinding()
    {
        const string Source = "contract C\n    associate E\n    func f() -> E\nstruct S<T>\n    Self is C when T is Copy\n        associate C.E is i32\n        public func f() -> i32 => 1\n    public func outside() => ()\nfunc use() -> i32 => S<i32>.f()";
        var c = Parse(Source);
        var written = ParseTestHelper.Unparse(c.Kotonoha);
        var reparsed = Parse(written);
        Assert.Equal(written, ParseTestHelper.Unparse(reparsed.Kotonoha));
        Assert.True(reparsed.Bind().IsComplete, Describe(reparsed));
        var restored = Tinyhand.TinyhandSerializer.Deserialize<Kotonoha>(Tinyhand.TinyhandSerializer.Serialize(c.Kotonoha))!;
        restored.OnDeserialized(c);
        Assert.Equal(written, ParseTestHelper.Unparse(restored));
        foreach (var node in KotoTree.Walk(restored.RootKoto))
        {
            foreach (var child in node.Children())
            {
                Assert.Same(node, child.Parent);
            }
        }
    }

    [Trait("Purpose", "Allocation")]
    [Theory]
    [InlineData(1)]
    [InlineData(32)]
    [InlineData(512)]
    public void WarmBindingReusesBlocksAndCandidateResultsWithoutAllocations(int count)
    {
        var source = new System.Text.StringBuilder("contract A\n    associate E\n    func f(x: i32) -> i32\ncontract B: A\n");
        for (var i = 0; i < count; i++)
        {
            source.Append("struct S").Append(i).Append("<T>\n    Self is B when T is Copy\n        associate A.E is i32\n        public func f(x: i32) -> i32 => x\n        public func f<U>(x: U) -> i32 => 2\nfunc use").Append(i).Append("() -> i32\n    let inner = S").Append(i).Append("<i32>.f(1@i32)\n    return S").Append(i).Append("<i32>.f(inner)\n");
        }

        var c = Parse(source.ToString());
        Assert.True(c.Bind().IsComplete, Describe(c));
        var allocated = AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final));
        Assert.True(c.Binding.Result.IsComplete, Describe(c));
        Assert.Equal(0, allocated);
    }

    private static Compilation Parse(string source, bool allowDiagnostics = false)
        => allowDiagnostics ? CompilationTestHelper.Parse(source) : CompilationTestHelper.ParseSuccess(source);

    private static string Describe(Compilation c) => string.Join("\n", c.Binding.Issues.Select(x => $"{x.Code}: {x.Node}"));
}
