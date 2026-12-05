// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class BaseTypeFormationBindingTest
{
    // SPEC 9.2, 9.4.2 (R7-N2b): before a base clause is bound, every read of it as a declaration takes its binder's role, so a nearer group
    // leaves the struct: a protected member of the base is seen from the derived struct at a Constraint, which binds first.
    [Theory]
    [InlineData("alias Outer\ngroup Outer\n    public open struct G\n        protected struct P\n            public init() => ()\n        public init() => ()\ncontract K<T>\ngroup Box\n    group G\n    struct D: G\n        public init() => ()\n        struct E\n            Self is K<Outer.G.P>\n")]
    [InlineData("alias Outer\ngroup Outer\n    public open struct G\n        protected struct P\n            public init() => ()\n        public init() => ()\ncontract K<T>\ngroup Box\n    group G\n    struct D: G\n        Self is K<Outer.G.P>\n        public init() => ()\n")]
    [InlineData("alias Outer\ngroup Outer\n    public open struct G\n        protected struct P\n            public init() => ()\n        public init() => ()\ncontract K<T>\ngroup Box\n    struct D: G\n        public init() => ()\n        struct E\n            Self is K<Outer.G.P>\n")]
    [InlineData("alias G1\ngroup G1\n    public open struct Kimi\n        protected func p(self) -> i32 => 1\n        public init() => ()\nstruct D: Kimi\n    public init() => ()\n    func g(self) -> i32 => self.p()\n")]
    [InlineData("contract HasItem\n    associate Item\nopen struct G\n    Self is HasItem\n    associate HasItem.Item is i32\n    public init() => ()\ncontract K<T>\ngroup Box\n    group G\n    struct D: G\n        Self is K<D.(HasItem).Item>\n        public init() => ()\n")]
    public void AnUnboundClauseReadsItsBindersRole(string source)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 6.2.2, 23.1.2: a sealed base is the clause's record; the heir's record names its failed clause and is derived (G1141-in B1,
    // y3's form, DECISIONS Q13 class 4: InvalidTypeFormation_Kd at `struct S` -1).
    [Theory]
    [InlineData("open struct B\n#Test\nstruct S: B", "InvalidTestDefinition_Kd")]
    [InlineData("struct B\n#Test\nstruct S: B", "InvalidTestDefinition_Kd,InvalidTypeFormation_Kd")]
    [InlineData("open struct B\nopen struct C\n#Test\nstruct S: B\nstruct S: C", "InvalidTestDefinition_Kd,DuplicateBinding_Kd")]
    public void AttributeRejectionDoesNotInventOrHideABaseViolation(string source, string codes)
    {
        var c = CompilationTestHelper.ParseSuccess(source);
        for (var pass = 0; pass < 2; pass++)
        {
            Assert.False(c.Bind().IsComplete);
            Assert.Equal(BindingState.Invalid, Type(c).StateOf());
            Assert.Equal(codes.Split(','), CompilationTestHelper.BindingErrors(c).Select(x => x.Code));
            Assert.False(c.Binding.CheckBound().IsComplete);
        }

        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Equal(codes.Split(','), CompilationTestHelper.BindingErrors(restored).Select(x => x.Code));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidBaseInputCannotCertifyDerivedConformance(bool reverseOrder)
    {
        const string middle = "open struct Middle: Base<string>\n";
        const string derived = "struct S: Middle\n    Self is C\n";
        var c = MinimalEmissionTest.Analyze("open struct Base<T>\n    T is i32\ncontract C\n" + (reverseOrder ? derived + middle : middle + derived));
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(BindingState.Invalid, Type(c).StateOf());
        Assert.False(Definition(c).IsVerified);
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c).IsVerified);
        var restored = CompilationTestHelper.Reload(c);
        Assert.False(restored.Bind().IsComplete);
        Assert.Equal(BindingState.Invalid, Type(restored).StateOf());
        Assert.False(Definition(restored).IsVerified);
    }

    [Theory]
    [InlineData("Box<string>")]
    [InlineData("(Box<string>, i32)")]
    [InlineData("[2 of Box<string>]")]
    public void NestedBaseArgumentsMustBeValid(string argument)
    {
        var c = MinimalEmissionTest.Analyze("struct Box<T>\n    T is i32\nopen struct Base<T>\ncontract C\nstruct S: Base<" + argument + ">\n    Self is C");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(BindingState.Invalid, Type(c).StateOf());
        Assert.False(Definition(c).IsVerified);
    }

    [Theory]
    [InlineData("struct S: Base<i32>\n    Self is C")]
    [InlineData("struct S<T>: Base<T>\n    T is i32\n    Self is C")]
    [InlineData("open struct Middle<T>: Base<T>\n    T is i32\nstruct S<U>: Middle<U>\n    U is i32\n    Self is C")]
    public void ValidBasesUseDeclarationEvidence(string declaration)
    {
        var c = MinimalEmissionTest.Analyze("open struct Base<T>\n    T is i32\ncontract C\n" + declaration);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(Definition(c).IsVerified);
        var restored = CompilationTestHelper.Reload(c);
        Assert.True(restored.Bind().IsComplete);
        Assert.True(Definition(restored).IsVerified);
    }

    [Fact]
    public void InvalidSiblingDoesNotPoisonValidBase()
    {
        var c = MinimalEmissionTest.Analyze("open struct Base<T>\n    T is i32\ncontract C\nstruct Invalid: Base<string>\nstruct S: Base<i32>\n    Self is C");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Equal(BindingState.Resolved, Type(c).StateOf());
        Assert.True(Definition(c).IsVerified);
    }

    [Fact]
    public void ProvisionalBindingRejectsKnownInvalidBase()
    {
        var c = MinimalEmissionTest.Analyze("open struct Base<T>\n    T is i32\ncontract C\nstruct S: Base<string>\n    Self is C");
        Assert.False(c.Binding.Bind(BindingMode.Provisional).IsComplete);
        Assert.Equal(BindingState.Invalid, Type(c).StateOf());
        Assert.False(Definition(c).IsVerified);
    }

    [Fact]
    public void ReplacingBaseRestoresSameCertificate()
    {
        const string source = "open struct Base<T>\n    T is i32\ncontract C\nstruct S: Base<i32>\n    Self is C";
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete);
        var definition = Definition(c);
        var structure = Type(c);
        var original = structure.Bases[0];
        var donor = MinimalEmissionTest.Analyze(source.Replace("Base<i32>", "Base<string>", StringComparison.Ordinal));
        var replacement = Type(donor).Bases[0];
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(structure, original, replacement));
        Assert.False(c.Bind().IsComplete);
        Assert.False(definition.IsVerified);
        Assert.True(KotoHelper.Replace(structure, replacement, original));
        Assert.True(c.Bind().IsComplete);
        Assert.Same(definition, Definition(c));
        Assert.True(definition.IsVerified);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBaseChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("open struct Base<T>\n    T is i32\ncontract C\nopen struct Middle<T>: Base<T>\n    T is i32\nstruct S<U>: Middle<U>\n    U is i32\n    Self is C");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Base Type formation failed.");
            }
        }));
    }

    private static StructKoto Type(Compilation c)
        => Assert.IsType<StructKoto>(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S"));

    private static BoundConformance Definition(Compilation c)
    {
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "C");
        return Assert.IsType<BoundConformance>(c.Binding.GetConformanceDefinition(Type(c).TypeOf()!, contract.SymbolOf()!));
    }
}
