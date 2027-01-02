// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler.Parsing;
using Xunit;
using static XunitTest.ParseTestHelper;

namespace XunitTest;

// SPEC 8.11.1: effect clauses and effect specifications use contextual words in these positions only.
public class EffectBoundSyntaxTest
{
    [Fact]
    public void ParsesEffectClausesInTheConstraintRegion()
    {
        var tree = ParseSuccess("contract Source\n    associate Item\n    func take(self: uniq/Self) -> Option<Self.Item>\n        effect confined\n    func put(self: uniq/Self, value: i32) -> ()\n        Self is Copy\n        effect confined");
        var contract = Assert.IsType<ContractKoto>(Assert.Single(tree.RootKoto.NestedContainers));
        var functions = contract.Members.OfType<FunctionKoto>().ToArray();
        Assert.Single(functions[0].EffectBounds);
        Assert.False(Assert.Single(functions[1].EffectBounds).IsSpecification);
        Assert.Single(functions[1].TypeConstraints);
        AssertRoundTrip(tree);
    }

    [Theory]
    [InlineData("contract StableSource: Source\n    effect Source.take confined", "Source", "take")]
    [InlineData("contract Strict: Indexable<i32>\n    effect (Indexable<i32>).index confined", "(Indexable<i32>)", "index")]
    [InlineData("contract Stable: Kimi.Iterator\n    effect Kimi.LendingIterator.next confined", "Kimi.LendingIterator", "next")]
    [InlineData("contract Strict: confined\n    effect confined.f confined", "confined", "f")]
    public void ParsesEffectSpecificationsAsContractItems(string source, string selector, string name)
    {
        var tree = ParseSuccess(source);
        var contract = Assert.IsType<ContractKoto>(Assert.Single(tree.RootKoto.NestedContainers));
        var effect = Assert.IsType<EffectBoundKoto>(Assert.Single(contract.Members));
        Assert.True(effect.IsSpecification);
        Assert.Equal(selector, effect.Selector!.ToString());
        Assert.Equal(selector[0] == '(', effect.Selector is ParenthesizedTypeKoto); // Every grouped Contract reference's form (PLAN G740).
        Assert.Equal(name, effect.Name!.ToString());
        AssertRoundTrip(tree);
    }

    // SPEC F.6.2 (PB3, F's ruling 16): a ContractSelector's group holds a ContractReference, a ContainerPath, so a group inside it is
    // invalid syntax: one record at the inner group (Binding rejected the form on base too, so no acceptance changes).
    [Fact]
    public void AGroupInAnEffectSelectorGroupIsOneSyntaxRecord()
    {
        const string source = "contract Strict: Indexable<i32>\n    effect ((::Indexable<i32>)).index confined";
        var diagnostic = Assert.Single(TestDiagnostics.Of(Parse(source)));
        Assert.Equal("ExpectedSyntax_Kd", diagnostic.Code);
        Assert.Contains("Expected contract reference", diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(source.IndexOf("(::Indexable", StringComparison.Ordinal), diagnostic.Span.Start);
        Assert.Equal("(::Indexable<i32>)".Length, diagnostic.Span.Length);
    }

    [Fact]
    public void EffectIsAnOrdinaryNameElsewhere()
    {
        var generic = ParseSingleFunction("func f<s/effect>(value: s/effect) -> ()\n    effect is Copy\n    let x = value");
        Assert.Single(generic.TypeConstraints);
        Assert.Empty(generic.EffectBounds);

        var call = ParseSingleFunction("func g() -> ()\n    effect(1)\n    effect.run()");
        Assert.Empty(call.EffectBounds);
        Assert.Equal(2, call.Body!.Items.Count);

        var local = ParseSuccess("let effect = 1\nlet confined = effect + 1\nlet preserves = confined");
        Assert.Equal(3, GetChildren(local.RootKoto).Count);
    }

    [Fact]
    public void KeepsMisplacedEffectItemsWithTheirPlaceRecord()
    {
        // Ordinary functions and other containers accept no effect item (SPEC 8.11.1): the syntax is kept, and the item's one row
        // (Parser.ParseEffectItem) records its place at the item, its key the item's Misplacement (PLAN G1511).
        var source = Parse("func f() -> ()\n    effect confined\n    let x = 1");
        var function = Assert.IsType<FunctionKoto>(Assert.Single(GetChildren(source.RootKoto)));
        var item = Assert.Single(function.EffectBounds);
        Assert.Single(function.Body!.Items);
        Assert.NotNull(item.Misplacement);
        Assert.Equal(nameof(DiagnosticCode.InvalidEffectBound_Kd), Assert.Single(TestDiagnostics.Of(source)).Code);

        var tree = Parse("struct S\n    effect confined");
        var member = Assert.IsType<EffectBoundKoto>(Assert.Single(Assert.IsType<StructKoto>(Assert.Single(tree.RootKoto.NestedContainers)).Members));
        Assert.NotNull(member.Misplacement);
        Assert.Equal(nameof(DiagnosticCode.InvalidEffectBound_Kd), Assert.Single(TestDiagnostics.Of(tree)).Code);
    }

    private static void AssertRoundTrip(Kimi.Compiler.Kotonoha tree)
    {
        var original = Unparse(tree);
        Assert.Contains("effect ", original);
        Assert.Equal(original, Unparse(ParseSuccess(original)));
    }
}
