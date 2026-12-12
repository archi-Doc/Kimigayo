// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class UnknownAttributeCertificateBindingTest
{
    [Theory]
    [InlineData("contract Marker\n#Unknown\nstruct S\n    Self is Marker")]
    [InlineData("#Unknown\ncontract Marker\nstruct S\n    Self is Marker")]
    [InlineData("contract Marker\n    func act(self: ref/Self)\nstruct S\n    Self is Marker\n    #Unknown\n    public func act(self: ref/Self) => ()")]
    [InlineData("contract Marker\n    property value: i32 has get\nstruct S\n    Self is Marker\n    #Unknown\n    public var value: i32 = 0")]
    [InlineData("contract Marker\n    func act(self: ref/Self, value: i32)\nstruct S\n    Self is Marker\n    public func act(self: ref/Self, #Unknown value: i32) => ()")]
    [InlineData("contract Marker\n#Unknown\n#Layout(\"C\")\nstruct S\n    Self is Marker")]
    [InlineData("contract Marker\n#Layout(\"C\")\n#Unknown\nstruct S\n    Self is Marker")]
    public void UnknownAttributeCannotCertifyConformance(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Marker");
        Assert.False(c.Binding.GetConformanceDefinition(type.TypeOf()!, contract.SymbolOf()!)?.IsVerified ?? false);
        Assert.False(c.Bind().IsComplete);
        Assert.False(Definition(c).IsVerified);
        var restored = Compilation.CreateForTest();
        Assert.True(restored.Prepare(TargetProfile.Windows.Target));
        var tree = restored.Kotonoha;
        Tinyhand.TinyhandSerializer.DeserializeObject(Tinyhand.TinyhandSerializer.Serialize(c.Kotonoha), ref tree);
        Assert.NotNull(tree);
        tree.OnDeserialized(restored);
        Assert.False(restored.Bind().IsComplete);
        Assert.False(Definition(restored).IsVerified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidAttributedBaseCannotCertifyDerivedType(bool reverseOrder)
    {
        const string invalidBase = "#Unknown\nopen struct Base\n";
        const string derived = "struct S: Base\n    Self is Marker\n";
        var c = MinimalEmissionTest.Analyze("contract Marker\n" + (reverseOrder ? derived + invalidBase : invalidBase + derived));
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        Assert.False(c.Binding.Result.IsComplete);
        Assert.False(Definition(c).IsVerified);
    }

    [Theory]
    [InlineData("#if false\n    #Unknown\n    struct Ignored")]
    [InlineData("#if false\n    #Unknown(Missing)\n    func ignored() => Missing")]
    public void ExcludedMarkersDoNotInvalidateSelectedDeclarations(string excluded)
    {
        var c = MinimalEmissionTest.Analyze(excluded + "\ncontract Marker\nstruct S\n    Self is Marker");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(Definition(c).IsVerified);
    }

    [Fact]
    public void ProvisionalSyntaxRemainsReadableAndRemovalRestoresCertification()
    {
        var c = MinimalEmissionTest.Analyze("contract Marker\n#Unknown(123)\nstruct S\n    Self is Marker");
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var attribute = Assert.IsType<AttributeKoto>(type.AttributeChain);
        Assert.False(c.Binding.Bind(BindingMode.Provisional).IsComplete);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal("Unknown", Assert.IsType<IdentifierNameKoto>(attribute.IdentifierKoto).IdentifierName);
        Assert.Equal("123", Assert.IsType<NumberLiteralKoto>(Assert.Single(attribute.Arguments)).SourceSpelling.ToString());
        Assert.False(Definition(c).IsVerified);
        Assert.True(type.RemoveAttribute(attribute));
        Assert.True(c.Bind().IsComplete);
        Assert.True(Definition(c).IsVerified);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmInvalidAttributeBindingAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze("contract Marker\n#Unknown\nstruct S\n    Self is Marker");
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Unknown Attribute unexpectedly completed Binding.");
            }
        }));
    }

    // R7-N6 (SPEC 6.7, 9, 23.1.2): a parameter's Attribute chain binds as a declaration's does, so its unknown Name reports at itself
    // (dev: the function's PrerequisiteUnavailable_Kd over the unbound chain); the controls attribute the declaration, or nothing.
    [Theory]
    [InlineData("func add(#Unknown x: i32) -> i32 => x", "1*UnresolvedBinding_Kd")]
    [InlineData("#Unknown\nfunc add(x: i32) -> i32 => x", "1*UnresolvedBinding_Kd")]
    [InlineData("func add(x: i32) -> i32 => x", "clean")]
    public void AParametersUnknownAttributeReportsAtItsName(string declaration, string records)
        => Assert.Equal(declaration + ": " + records, declaration + ": " + DiagnosticCorpus.RecordProfile(declaration + "\npublic func main() => ()", "Application"));

    // G892 (SPEC 6.7, F.3): an attribute no kind's row takes (an unknown one; a LibraryImport off a function) is an error at its Name, which is never
    // looked up, so a declaration of the same Name is not consulted (dev: InternalInvariant_Kd beside `func Foo`, NoApplicableOverload_Kd beside
    // `func Lang`, InternalInvariant_Kd beside `func LibraryImport` for an import off a function); each argument binds on its own.
    [Theory]
    [InlineData("func Foo() => ()\n#Foo\nfunc g() => ()\n", "UnresolvedBinding_Kd 2:2 Foo")] // a1
    [InlineData("func Lang() => ()\n#Lang(\"Option\")\nfunc h() => ()\n", "UnresolvedBinding_Kd 2:2 Lang")] // a2
    [InlineData("struct Foo\n#Foo\nfunc g() => ()\n", "UnresolvedBinding_Kd 2:2 Foo")] // a5
    [InlineData("#Foo(missing)\nfunc g() => ()\n", "UnresolvedBinding_Kd 1:2 Foo|UnresolvedBinding_Kd 1:6 missing")] // a4
    [InlineData("group Native\n    func LibraryImport(a: string, b: string) => ()\n    #LibraryImport(\"a\", \"b\")\n    struct S\n", "UnresolvedBinding_Kd 3:6 LibraryImport")] // b5
    public void AnAttributeNoRowTakesIsAMissAtItsNameWithoutLookup(string source, string records)
        => Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n")));

    private static BoundConformance Definition(Compilation c)
    {
        var type = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "S");
        var contract = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Marker");
        return Assert.IsType<BoundConformance>(c.Binding.GetConformanceDefinition(type.TypeOf()!, contract.SymbolOf()!));
    }
}
