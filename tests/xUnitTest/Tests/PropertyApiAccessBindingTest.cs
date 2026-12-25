// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class PropertyApiAccessBindingTest
{
    [Theory]
    [InlineData("struct Hidden\npublic struct Api\n    public let item: Hidden\n        private get")]
    [InlineData("struct Hidden\npublic struct Api\n    public var item: Hidden\n        private get\n        private set")]
    [InlineData("struct Hidden\npublic struct Api\n    public computed item: Hidden\n        private get(self: ref/Self) -> Hidden => loop => ()")]
    [InlineData("enum Hidden\n    A\npublic group Api\n    public let item: Hidden = Hidden.A\n        private get")]
    [InlineData("struct Hidden\npublic struct Api\n    public let item: (i32, [1 of Hidden])\n        private get")]
    [InlineData("struct Hidden\npublic struct Box<T>\npublic struct Api\n    public let item: Box<Hidden>\n        private get")]
    [InlineData("struct Hidden\npublic struct Api\n    public let item: (Hidden) -> ()\n        private get")]
    [InlineData("internal struct Hidden\npublic open struct Api\n    protected let item: Hidden\n        private get")]
    [InlineData("public group Api\n    private struct Hidden\n    internal let item: Hidden = make()\n        private get\n    func make() -> Hidden => $abort(\"unused\")")]
    public void RestrictedAccessorsDoNotNarrowThePropertyTypeDomain(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var property = Assert.Single(c.Binding.Issues, x => x.Node is PropertyKoto && x.Node.FailureOf() == BindingRequirement.Access);
        Assert.False(((PropertyKoto)property.Node).SymbolOf()!.Property!.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
    }

    [Theory]
    [InlineData("struct Hidden\nstruct Api\n    public let item: Hidden\n        private get")]
    [InlineData("struct Hidden\npublic struct Api\n    private let item: Hidden")]
    [InlineData("internal struct Hidden\npublic open struct Api\n    private protected let item: Hidden\n        private get")]
    [InlineData("internal struct Hidden\ninternal open struct Api\n    protected let item: Hidden\n        private get")]
    [InlineData("public group Api\n    private struct Hidden\n    private group Inner\n        public let item: Hidden = make()\n            private get\n        func make() -> Hidden => $abort(\"unused\")")]
    [InlineData("public struct Api<T>\n    public let item: T\n        private get")]
    [InlineData("public struct Value\n    private let storage: i32\npublic struct Api\n    public let item: Value\n        private get")]
    [InlineData("enum Hidden\n    A\ngroup Api\n    public let item: Hidden = Hidden.A\n        private get")]
    public void EffectivePropertyDomainsPreserveValidHeaders(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 9.4.4, 11.6: a Property's domain must reach its written Type; what only its initializer spells (a projection of an internal
    // Contract, a private function) is no part of it. A warm Bind allocates nothing.
    [Theory]
    [InlineData("i32", "1@Source.(C).Element")]
    [InlineData("(i32, i32)", "(1, 1@Source.(C).Element)")]
    [InlineData("[2 of i32]", "makeArray()")]
    [InlineData("i32", "make()")]
    [InlineData("(i32, i32)", "(make(), 1)")]
    public void AnInitializersSpellingIsNoPartOfThePropertysDomain(string type, string expression)
        => Assert.True(Projecting(type, expression).Binding.Result.IsComplete);

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBindOfAProjectingInitializerAllocatesNothing()
    {
        var c = Projecting("(i32, i32)", "(1, 1@Source.(C).Element)");
        var valid = true;
        Assert.Equal(0, AllocationMeasurement.Measure(() => valid &= c.Bind().IsComplete));
        Assert.True(valid, MinimalEmissionTest.Describe(c));
    }

    // SPEC 9.4.4, 23.1.2, 23.3 (R7-E2 E2-4a, O-r2-2; probes pr454i, pr454it): each accessor's own components are checked in its domain, so
    // a setter whose written value Type is the private Copy H fails (set, H): one record, located at that component and relating H (one
    // problem per component, ValidateAccessor). The getter's components (`ref/Self`, i32) and the Property's Type are accessible. A
    // Property whose own Type is H publishes only the Property's record (probes pr454, pr454c): ValidateAccessor reads the accessor's
    // declaration context first, which that record failed, and returns before the components (unchanged by E2-4a). The twin is valid.
    [Theory]
    [InlineData("", "InaccessibleBinding_Kd 6:37 H, inaccessible declaration 'H'")] // pr454i
    [InlineData("public ", "")] // pr454it
    public void AnAccessorsExposingComponentIsItsOwnRecord(string access, string records)
    {
        var source = access + "struct H\n    Self is Copy\npublic struct S\n    public computed y: i32\n        get(self: ref/Self) -> i32 => 1\n        set(self: uniq/Self, value: H) -> () => ()\n";
        Assert.Equal(records, string.Join('|', DiagnosticCorpus.LocatedRecords(source + "public func main() => ()\n")));
    }

    [Theory]
    [InlineData("public", false)]
    [InlineData("internal", true)]
    public void RequirementHeadersUseTheContractDomain(string access, bool valid)
    {
        var c = MinimalEmissionTest.Analyze($"internal struct Hidden\n{access} contract Api\n    property item: Hidden has get");
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        var property = Assert.Single(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api").Members.OfType<PropertyKoto>());
        Assert.Equal(valid, property.SymbolOf()!.Property!.IsVerified);
        if (!valid)
        {
            Assert.Equal(BindingRequirement.Access, property.FailureOf());
        }
    }

    [Theory]
    [InlineData("struct Hidden\npublic enum Api\n    Item((i32, [1 of Hidden]))", false)]
    [InlineData("struct Hidden\nenum Api\n    Item((i32, [1 of Hidden]))", true)]
    [InlineData("struct Hidden\npublic struct Box<T>\npublic enum Api\n    Item(Box<Hidden>)", false)]
    [InlineData("public enum Api<T>\n    Item(T)", true)]
    public void EnumPayloadsContinueToUseTheEnumDomain(string source, bool valid)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        if (!valid)
        {
            Assert.Contains(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.Access);
        }
    }

    [Theory]
    [InlineData("public", false)]
    [InlineData("internal", true)]
    [InlineData("private", true)]
    public void RebindingAndReloadRecheckThePropertyDomain(string access, bool valid)
    {
        var restriction = access == "private" ? string.Empty : "\n        private get";
        var c = MinimalEmissionTest.Analyze($"internal struct Hidden\npublic struct Api\n    {access} let item: Hidden{restriction}");
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.Equal(valid, c.Bind().IsComplete);
        var restored = CompilationTestHelper.Reload(c);
        Assert.Equal(valid, restored.Bind().IsComplete);
        Assert.Equal(c.Binding.Issues.Select(x => x.Code), restored.Binding.Issues.Select(x => x.Code));
    }

    [Fact]
    public void ReplacementClearsAndRestoresPropertyAccessFailures()
    {
        var c = MinimalEmissionTest.Analyze("struct Hidden\npublic struct Api\n    public let item: Hidden\n        private get");
        Assert.False(c.Binding.Result.IsComplete);
        var container = c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api");
        var original = Assert.Single(container.Members.OfType<PropertyKoto>());
        var valid = MinimalEmissionTest.Analyze("struct Hidden\npublic struct Api\n    private let item: Hidden");
        var replacement = Assert.Single(valid.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api").Members.OfType<PropertyKoto>());
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(container, original, replacement));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(replacement.SymbolOf()!.Property!.IsVerified);
        Assert.True(KotoHelper.Replace(container, replacement, original));
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(BindingRequirement.Access, original.FailureOf());
        Assert.False(original.SymbolOf()!.Property!.IsVerified);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmPropertyHeaderAccessChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("public struct Api<T>\n    public let item: T\n        private get\npublic enum Choice<T>\n    Item(T)");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Property header API accessibility Binding failed.");
            }
        }));
    }

    private static Compilation Projecting(string type, string expression)
    {
        var c = MinimalEmissionTest.Analyze("contract C\n    associate Element\npublic struct Source\n    Self is C\n    associate C.Element is i32\npublic group Api\n    public let item: " +
            type + " = " + expression + "\n    private func make() -> Source.(C).Element => 1\n    private func makeArray() -> [2 of Source.(C).Element] => [1, 2]");
        Assert.Empty(TestDiagnostics.Of(c, "Hello.kimi"));
        return c;
    }
}
