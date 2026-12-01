// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class InferredPropertyAccessBindingTest
{
    private const string EarlyUnknown = """
        public contract C
            func m(self: ref/Self) -> i32
        public struct S
            public init() => ()
        public struct Box<T>
            T is C
            public init() => ()
        public group Api
            public func make() -> Box<S>
                return Box<S>.init()
            public let a = make()
            public func other() -> i32
                let b = make()
                return 1
        """;

    private const string EarlyInline = """
        public struct S
            public var next: S
        public group Api
            public func mk(x: i32) -> S => $abort("no")
            public let a = mk(1)
            public func other() -> i32
                let b = mk(2)
                let c: string = b
                return 1
        """;

    private const string NoEarlyInline = """
        public struct S
            public var next: S
        public group Api
            public func mk(x: i32) -> S => $abort("no")
            public func other() -> i32
                let b = mk(2)
                let c: string = b
                return 1
        """;

    private const string EarlyReference = """
        public struct S
            public var next: S
        public group Api
            public func mk(x: i32) -> S => $abort("no")
            public let a = mk(1)
            public func other() -> i32
                let g: (i32) -> S = mk
                return 1
        """;

    private const string NoEarlyReference = """
        public struct S
            public var next: S
        public group Api
            public func mk(x: i32) -> S => $abort("no")
            public func other() -> i32
                let g: (i32) -> S = mk
                return 1
        """;

    // PLAN G375: an inferred Property's initializer demands a signature in the header loop. An Unknown there is not kept, and no Proven is kept before
    // the first ValidateConformances: a failure before the bodies (S's inline layout) turns it, so a body's read computes. PLAN G1278
    // (G1278-A, Q13): the declarations and names that carry the written `Box<S>` restate nothing (6 -> 4 UnsatisfiedConstraint_Kd).
    // R7-P8b (DECISIONS R7-M<n>, Q13): `let a` reports its own InvalidConstraint_Kd, no longer a PrerequisiteUnavailable_Kd resting on
    // itself (rule W, Rest).
    [Theory]
    [InlineData(EarlyUnknown, "1*DeclarationOrderWarning_Kd 2*NoApplicableOverload_Kd 4*UnsatisfiedConstraint_Kd")] // DECISIONS: G572 U2a (Q13): Refuted at Final
    [InlineData(EarlyInline, "1*DeclarationOrderWarning_Kd 3*InvalidConstraint_Kd 1*InvalidInlineLayout_Kd")]
    [InlineData(NoEarlyInline, "1*InvalidConstraint_Kd 1*InvalidInlineLayout_Kd")]
    [InlineData(EarlyReference, "1*DeclarationOrderWarning_Kd 3*InvalidConstraint_Kd 1*InvalidInlineLayout_Kd")]
    [InlineData(NoEarlyReference, "1*InvalidConstraint_Kd 1*InvalidInlineLayout_Kd")]
    public void NoSignatureAnswerIsKeptBeforeTheFirstConformanceValidation(string source, string records) => Assert.Equal(records, DiagnosticCorpus.RecordProfile(source));

    [Theory]
    [InlineData("1@Source.(C).Element")]
    [InlineData("(1, 1@Source.(C).Element)")]
    [InlineData("makeArray()")]
    [InlineData("make()")]
    [InlineData("(make(), 1)")]
    public void InitializerOnlyProjectionDoesNotExposeItsSpelling(string expression)
    {
        Check("contract C\n    associate Element\npublic struct Source\n    Self is C\n    associate C.Element is i32\npublic group Api\n    public let item = " + expression + "\n    private func make() -> Source.(C).Element => 1\n    private func makeArray() -> [2 of Source.(C).Element] => [1, 2]", true);
    }

    [Theory]
    [InlineData("Hidden.A", "public", false)]
    [InlineData("(1, Hidden.A)", "public", false)]
    [InlineData("makeArray()", "public", false)]
    [InlineData("make()", "public", false)]
    [InlineData("Hidden.A", "internal", true)]
    [InlineData("make()", "private", true)]
    public void InferredConcreteTypesStillUseThePropertyDomain(string expression, string access, bool valid)
    {
        var c = Check("enum Hidden\n    A\ncontract C\n    associate Element\nstruct Source\n    Self is C\n    associate C.Element is Hidden\npublic group Api\n    " + access + " let item = " + expression + "\n    private func make() -> Source.(C).Element => Hidden.A\n    private func makeArray() -> [2 of Hidden] => [Hidden.A, Hidden.A]", valid);
        Assert.Equal(valid, c.Bind().IsComplete);
        var restored = Compilation.CreateForTest();
        Assert.True(restored.Prepare(TargetProfile.Windows.Target));
        var tree = restored.Kotonoha;
        Tinyhand.TinyhandSerializer.DeserializeObject(Tinyhand.TinyhandSerializer.Serialize(c.Kotonoha), ref tree);
        Assert.NotNull(tree);
        tree.OnDeserialized(restored);
        Assert.Equal(valid, restored.Bind().IsComplete);
    }

    [Fact]
    public void ReplacingInitializerRechecksTheInferredType()
    {
        var c = Check("enum Hidden\n    A\npublic group Api\n    public let item = Hidden.A", false);
        var property = Property(c);
        var original = property.InitializerKoto!;
        var replacement = Property(Check("public group Api\n    public let item = true", true)).InitializerKoto!;
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(property, original, replacement));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c) + string.Join(", ", c.Binding.Issues.Select(x => $"{x.Node.Akind}:{x.Node.FailureOf()}:{x.Node}")));
        Assert.True(property.SymbolOf()!.Property!.IsVerified);
        Assert.True(KotoHelper.Replace(property, replacement, original));
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(BindingFailure.Access, property.FailureOf());
        Assert.False(property.SymbolOf()!.Property!.IsVerified);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmInferredPropertyAccessAllocatesNothing()
    {
        var c = Check("contract C\n    associate Element\npublic struct Source\n    Self is C\n    associate C.Element is i32\npublic group Api\n    public let item = (1, 1@Source.(C).Element)", true);
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Inferred Property access Binding failed.");
            }
        }));
    }

    private static PropertyKoto Property(Compilation c)
        => c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api").Members.OfType<PropertyKoto>().Single();

    private static Compilation Check(string source, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.True(c.Binding.Result.IsComplete == valid, MinimalEmissionTest.Describe(c));
        var property = Property(c);
        Assert.Equal(valid, property.SymbolOf()!.Property!.IsVerified);
        if (!valid)
        {
            Assert.Equal(BindingFailure.Access, property.FailureOf());
            Assert.False(c.Generate(TextWriter.Null));
        }

        return c;
    }
}
