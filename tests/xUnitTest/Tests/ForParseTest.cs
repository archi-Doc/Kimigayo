// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Tinyhand;
using Xunit;
using static XunitTest.ParseTestHelper;

namespace XunitTest;

public class ForParseTest
{
    [Fact]
    public void ParsesSingleAndTupleBindings()
    {
        var function = ParseSingleFunction(
            """
            func ProcessAll(values: Values, dictionary: Dictionary)
                for x in values
                    process(x)
                for (key, value) in dictionary
                    process(key, value)
            """);

        var body = Assert.IsType<CodeBlockKoto>(function.Body);
        Assert.Equal(2, body.Items.Count);

        var single = Assert.IsType<ForKoto>(body.Items[0]);
        Assert.False(single.IsTupleBinding);
        Assert.Equal("x", Assert.Single(single.Bindings).IdentifierName);
        Assert.Equal("values", Assert.IsType<IdentifierNameKoto>(single.Iterable).IdentifierName);
        Assert.IsType<InvocationKoto>(Assert.Single(single.Body.Items));

        var tuple = Assert.IsType<ForKoto>(body.Items[1]);
        Assert.True(tuple.IsTupleBinding);
        Assert.Equal(["key", "value"], tuple.Bindings.Select(x => x.IdentifierName));
        Assert.Equal("dictionary", Assert.IsType<IdentifierNameKoto>(tuple.Iterable).IdentifierName);
        Assert.IsType<InvocationKoto>(Assert.Single(tuple.Body.Items));

        Assert.Same(body, single.Parent);
        Assert.Same(single, single.Iterable.Parent);
        Assert.Same(single, single.Body.Parent);
        Assert.All(single.Bindings, binding => Assert.Same(single, binding.Parent));
        Assert.All(tuple.Bindings, binding => Assert.Same(tuple, binding.Parent));
    }

    [Fact]
    public void RecognizesForKeywordAndContextualIn()
    {
        Assert.True(TokenKind.For.IsKeyword());
        Assert.Equal("for", TokenKind.For.ToText());
        Assert.False(TokenKind.In.IsKeyword());
        Assert.True(TokenKind.In.IsIdentifierOrContextualKeyword());
        Assert.Equal("in", TokenKind.In.ToText());

        var function = ParseSingleFunction(
            """
            func Identity(in: Values)
                in
            """);
        Assert.Equal("in", Assert.Single(function.Parameters).InternalName);
        Assert.Equal(
            "in",
            Assert.IsType<IdentifierNameKoto>(Assert.Single(function.Body!.Items)).IdentifierName);
    }

    [Fact]
    public void RecoversFromMissingInAndTupleClose()
    {
        var compilation = Compilation.CreateForTest();
        var kotonoha = compilation.Kotonoha;
        var source = """
            func Recover(values: Values)
                for item values
                    process(item)
                for (key, value in values
                    process(key)
                var done = true
            """;
        kotonoha.CreateCodeContext().Parse(kotonoha.RootKoto, source);

        Assert.True(TestDiagnostics.Of(kotonoha).Length >= 2);
        var function = Assert.IsType<FunctionKoto>(Assert.Single(GetChildren(kotonoha.RootKoto)));
        var body = Assert.IsType<CodeBlockKoto>(function.Body);
        Assert.Equal(3, body.Items.Count);
        Assert.IsType<ForKoto>(body.Items[0]);
        Assert.IsType<ForKoto>(body.Items[1]);
        Assert.IsType<FieldKoto>(body.Items[2]);
    }

    // SPEC 14.6.1, F.10.2: ForBinding := ForSlot | "(" ForSlot "," TrailingList<ForSlot>? ")".
    [Theory]
    [InlineData("(only,)", "(only,)")]
    [InlineData("(var only,)", "(var only,)")]
    [InlineData("(_,)", "(_,)")]
    [InlineData("(a, b,)", "(a, b)")]
    [InlineData("(\n    a,\n)", "(a,)")]
    public void ATupleBindingEndsWithAnOptionalCommaAfterItsFirst(string binding, string unparsed)
    {
        var tree = ParseSuccess("for " + binding + " in values => ()");
        var loop = Assert.Single(KotoTree.Walk(tree.RootKoto).OfType<ForKoto>());
        Assert.True(loop.IsTupleBinding);
        var builder = new IndentedStringBuilder();
        try
        {
            loop.WriteTo(ref builder);
            Assert.StartsWith("for " + unparsed + " in values", builder.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            builder.Dispose();
        }
    }

    [Theory]
    [InlineData("(x)", ",")]
    [InlineData("(var x)", ",")]
    [InlineData("()", "Name")]
    [InlineData("(,)", "Name")]
    [InlineData("(a,,)", "Name")]
    public void ATupleBindingNeedsASlotAndItsComma(string binding, string expected)
    {
        var error = Assert.Single(TestDiagnostics.Of(Parse("for " + binding + " in values => ()")));
        Assert.Equal(nameof(DiagnosticCode.ExpectedSyntax_Kd), error.Code);
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    // SPEC 14.6.1: each slot keeps its own mutability, so a header has no binding limit.
    [Fact]
    public void KeepsTheMutabilityOfEverySlot()
    {
        var compilation = Compilation.CreateForTest();
        var kotonoha = compilation.Kotonoha;
        var slots = string.Join(", ", Enumerable.Range(0, 65).Select(static i => (i % 2 == 0 ? "var s" : "s") + i));
        kotonoha.CreateCodeContext().Parse(kotonoha.RootKoto, "func f(values: Values)\n    for (" + slots + ") in values\n        ()\n");

        Assert.Empty(TestDiagnostics.Of(kotonoha));
        var loop = Assert.Single(KotoTree.Walk(kotonoha.RootKoto).OfType<ForKoto>());
        Assert.All(Enumerable.Range(0, 65), i => Assert.Equal(i % 2 == 0, loop.IsMutableSlot(loop.Bindings[i])));
    }

    [Fact]
    public void SlotsBeyondTheSixtyFourthRunNatively()
    {
        var slots = string.Join(", ", Enumerable.Range(0, 65).Select(static i => "var s" + i));
        var values = string.Join(", ", Enumerable.Range(0, 65));
        ScalarEmissionTest.EmitFixture("ForBindingSlots", $"let rows = [({values})]\nfor ({slots}) in rows@move\n    s64 += 1\n    s0 += s64\n    require s0 == 65 and s63 == 63 else => $abort(\"slots\")\nConsole.writeLine(\"ok\")", "ok\n");
    }

    [Fact]
    public void PreservesForExpressionsThroughSerializationAndUnparse()
    {
        const string Source = """
            func Iterate(values: Values, dictionary: Dictionary)
                for value in values
                    consume(value)
                for (key, value) in dictionary
                    consume(key, value)
            """;
        var compilation = Compilation.CreateForTest();
        var kotonoha = compilation.Kotonoha;
        kotonoha.CreateCodeContext().Parse(kotonoha.RootKoto, Source);
        Assert.Empty(TestDiagnostics.Of(kotonoha));

        var bytes = TinyhandSerializer.Serialize(kotonoha);
        var deserialized = new Kotonoha(compilation);
        TinyhandSerializer.DeserializeObject(bytes, ref deserialized);
        var restored = deserialized ?? throw new InvalidOperationException();
        restored.OnDeserialized(compilation);

        var function = Assert.IsType<FunctionKoto>(Assert.Single(GetChildren(restored.RootKoto)));
        var body = Assert.IsType<CodeBlockKoto>(function.Body);
        Assert.Equal(2, body.Items.Count);
        Assert.All(body.Items, item => Assert.IsType<ForKoto>(item));
        Assert.True(Assert.IsType<ForKoto>(body.Items[1]).IsTupleBinding);

        var builder = new IndentedStringBuilder();
        try
        {
            restored.RootKoto.UnparseAll(ref builder);
            var unparsed = builder.ToString();
            Assert.Contains("for value in values", unparsed, StringComparison.Ordinal);
            Assert.Contains("for (key, value) in dictionary", unparsed, StringComparison.Ordinal);

            var reparsedCompilation = Compilation.CreateForTest();
            var reparsed = reparsedCompilation.Kotonoha;
            reparsed.CreateCodeContext().Parse(reparsed.RootKoto, unparsed);
            Assert.Empty(TestDiagnostics.Of(reparsed));
        }
        finally
        {
            builder.Dispose();
        }
    }
}
