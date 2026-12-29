// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

public class AccessorReceiverBindingTest
{
    [Theory]
    [InlineData("struct Hidden\npublic struct Api\n    public computed item: i32\n        get(self: ref/Hidden) -> i32 => 1")]
    [InlineData("struct Api\n    computed item: i32\n        get(self: ref/ref{static}/Self) -> i32 => 1")]
    [InlineData("struct Api\n    computed item: i32\n        get(self: raw/Self) -> i32 => 1")]
    [InlineData("struct Hidden\npublic contract Api\n    property item: i32\n        get(self: ref/Hidden) -> i32")]
    [InlineData("group Api\n    computed item: i32\n        get(self: i32) -> i32 => 1")]
    [InlineData("public struct Other\npublic struct Api\n    public computed item: i32\n        get() -> i32 => 1\n        private set(self: uniq/Other, value: i32) -> () => ()")]
    [InlineData("struct Api<T>\n    computed item: i32\n        get(self: T) -> i32 => 1")]
    [InlineData("struct Api\n    computed item: i32\n        get(self: i32) -> i32 => 1")]
    [InlineData("contract Api\n    property item: i32\n        get() -> i32\n        set(self: raw/Self, value: i32) -> ()")]
    [InlineData("group Api\n    var item: i32 = 0\n        set(self: i32, value: i32) -> () => storage = value")]
    public void InvalidReceiversFailAtTheUnusedDeclaration(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var issue = Assert.Single(c.Binding.Issues, x => x.Node is PropertyAccessorKoto && x.Node.FailureOf() == BindingRequirement.InvalidTypeFormation);
        var accessor = (PropertyAccessorKoto)issue.Node;
        Assert.NotNull(accessor.ReceiverType!.TypeOf());
        Assert.False(((PropertyKoto)accessor.Parent!).SymbolOf()!.Property!.IsVerified);
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 11.3, 15.4.3, 15.6.5 (R7-O3 O3-A): an accessor's expression-body result is fitted at its value, inside the accessor's body, as
    // a function's is: a borrow through `self` fits the elided result (acc_ok); a result `{static}` does not (acc_bad, the relation's
    // record at the value). Both as on dev: the fit's use moved from the accessor syntax to its value, where no enclosing body reads.
    [Theory]
    [InlineData("struct Box\n    let item: i32 = 1\n    public computed first: ref/i32\n        get() -> ref/i32 => self.item@ref\n", null)]
    [InlineData("struct Box\n    let item: i32 = 1\n    public computed first: ref{static}/i32\n        get() -> ref{static}/i32 => self.item@ref\n", "self.item@ref")]
    public void AnAccessorsExpressionResultIsFittedAtItsValue(string source, string? at)
    {
        source += "public func main() => ()\n";
        var errors = ContextualCaptureTest.PublishedRecords(source).Where(static x => x.Severity == DiagnosticSeverity.Error).ToArray();
        if (at is null)
        {
            Assert.Empty(errors);
            return;
        }

        var error = Assert.Single(errors);
        Assert.Equal(nameof(DiagnosticCode.UnprovenOriginRelation_Kd), error.Code);
        Assert.StartsWith(at, source[error.Span.Start..], StringComparison.Ordinal);
    }

    // SPEC 11.3: a function keeps every receiver form, while a computed getter reads through ref/Self only; the Core of a
    // wrongly shaped receiver is still Self, so the formation check passes and the shape check reports it.
    [Theory]
    [InlineData("Self")]
    [InlineData("uniq/Self")]
    [InlineData("obj/Self")]
    [InlineData("rc/Self")]
    [InlineData("arc/Self")]
    [InlineData("objref/Self")]
    [InlineData("objuniq/Self")]
    public void ComputedGetterTakesOnlyTheSharedReceiver(string receiver)
    {
        var c = MinimalEmissionTest.Analyze($"public struct Api<T>\n    public computed item: i32\n        get(self: {receiver}) -> i32 => 1\n        set(self: uniq/Self, value: i32) -> () => ()\n    public func read(self: {receiver}) -> i32 => 1");
        Assert.False(c.Binding.Result.IsComplete);
        var issue = Assert.Single(c.Binding.Issues, x => x.Node is PropertyAccessorKoto && x.Node.FailureOf() == BindingRequirement.AccessorReceiverShape);
        Assert.Equal(PropertyAccessorKind.Get, ((PropertyAccessorKoto)issue.Node).AccessorKind);
        Assert.DoesNotContain(c.Binding.Issues, x => x.Node.FailureOf() == BindingRequirement.InvalidTypeFormation);
        Assert.False(Property(c).SymbolOf()!.Property!.IsVerified);
    }

    [Theory]
    [InlineData("struct Api\n    var item: i32\n        get() -> i32 => storage\n        set(value: i32) -> () => storage = value")]
    [InlineData("public contract Api\n    property item: i32\n        get(self: ref/Self) -> i32\n        set(self: uniq/Self, value: i32) -> ()")]
    [InlineData("public group Api\n    public computed item: i32\n        get() -> i32 => 1\n        set(value: i32) -> () => ()")]
    [InlineData("public group Api\n    public var item: i32 = 0\n        get() -> i32 => storage\n        set(value: i32) -> () => storage = value")]
    [InlineData("struct Api<T> {origin source}\n    public computed item: i32\n        get(self: ref{static}/Self) -> i32 => 1")]
    public void ValidShorthandStaticAndRequirementReceiversRemainSupported(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(Property(c).SymbolOf()!.Property!.IsVerified);
    }

    [Theory]
    [InlineData("public", false)]
    [InlineData("private", true)]
    public void AccessorInputExposureStillUsesItsOwnDomain(string access, bool valid)
    {
        var restriction = access == "public" ? string.Empty : access + " ";
        var c = MinimalEmissionTest.Analyze($"struct Hidden\npublic struct Api\n    public computed item: i32\n        get() -> i32 => 1\n        {restriction}set(self: uniq/Self, value: Hidden) -> () => ()");
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        if (!valid)
        {
            Assert.Equal(BindingRequirement.Access, Property(c).SymbolOf()!.Property!.Setter.Declaration!.FailureOf());
        }
    }

    [Theory]
    [InlineData("ref/Self", true)]
    [InlineData("ref/Other", false)]
    [InlineData("raw/Self", false)]
    public void RebindingAndReloadPreserveReceiverValidation(string receiver, bool valid)
    {
        var c = MinimalEmissionTest.Analyze($"struct Other\nstruct Api\n    computed item: i32\n        get(self: {receiver}) -> i32 => 1");
        Assert.Equal(valid, c.Binding.Result.IsComplete);
        Assert.Equal(valid, c.Bind().IsComplete);
        var restored = CompilationTestHelper.Reload(c);
        Assert.Equal(valid, restored.Bind().IsComplete);
        Assert.Equal(c.Binding.Issues.Select(x => x.Code), restored.Binding.Issues.Select(x => x.Code));
    }

    // A receiver on a static accessor is a syntax error (SPEC 11.3), so the replaced accessor is an instance one.
    [Fact]
    public void ReplacingAnAccessorClearsAndRestoresItsReceiverFailure()
    {
        var c = MinimalEmissionTest.Analyze("struct Api\n    computed item: i32\n        get(self: i32) -> i32 => 1");
        Assert.False(c.Binding.Result.IsComplete);
        var property = Property(c);
        var original = property.GetAccessor(PropertyAccessorKind.Get)!;
        var valid = MinimalEmissionTest.Analyze("struct Api\n    computed item: i32\n        get() -> i32 => 1");
        var replacement = Property(valid).GetAccessor(PropertyAccessorKind.Get)!;
        var reader = new TokenReader(replacement.CodeContext, string.Empty, []);
        ParseTestHelper.Detach(replacement, new PropertyAccessorKoto(ref reader, default, default, PropertyAccessorKind.Get, null));
        Assert.True(KotoHelper.Replace(property, original, replacement));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(SemanticsKind.Ref, property.SymbolOf()!.Property!.Getter.Receiver!.Semantics);
        Assert.True(property.SymbolOf()!.Property!.IsVerified);
        Assert.True(KotoHelper.Replace(property, replacement, original));
        Assert.False(c.Bind().IsComplete);
        Assert.Equal(BindingRequirement.InvalidTypeFormation, original.FailureOf());
        Assert.False(property.SymbolOf()!.Property!.IsVerified);
    }

    // SPEC 11.3 (PLAN G3700): a receiver Type edited to one that Binding refuses gets, in the same Binding, the records of a fresh one.
    [Theory]
    [InlineData("var item: i32", "storage")]
    [InlineData("computed item: i32", "1")]
    public void AReceiverTypeEditedToARefusedOneIsRefusedAsWhenFirstWritten(string property, string value)
    {
        Compilation Of(string receiver) => MinimalEmissionTest.Analyze($"struct Api\n    public {property}\n        get(self: {receiver}) -> i32 => {value}");
        Koto Receiver(Compilation c) => Property(c).GetAccessor(PropertyAccessorKind.Get)!.ReceiverType!;
        var (edited, fresh) = (Of("ref/Self"), Of("ref/(Nosuch)"));
        var (original, replacement) = (Receiver(edited), Receiver(Of("ref/(Nosuch)")));
        ParseTestHelper.Detach(replacement, new CodeBlockKoto(replacement.CodeContext));
        Assert.True(KotoHelper.Replace(original.Parent!, original, replacement));
        Assert.False(edited.Bind().IsComplete);
        Assert.Equal(fresh.Binding.Issues.Select(x => x.Code), edited.Binding.Issues.Select(x => x.Code));
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmAccessorReceiverChecksAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze("public struct Api<T>\n    public computed item: i32\n        get() -> i32 => 1\n        set(self: uniq/Self, value: i32) -> () => ()\n    public func read(self) -> i32 => 1");
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            if (!c.Bind().IsComplete)
            {
                throw new InvalidOperationException("Accessor receiver Binding failed.");
            }
        }));
    }

    private static PropertyKoto Property(Compilation c)
        => Assert.Single(c.Kotonoha.RootKoto.NestedContainers.Single(x => x.Name == "Api").Members.OfType<PropertyKoto>());
}
