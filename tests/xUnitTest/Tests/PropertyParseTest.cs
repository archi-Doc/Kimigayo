// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Lexing;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Tinyhand;
using Xunit;

namespace XunitTest;

public class PropertyParseTest
{
    // A struct of two borrows, whose Property gives the first as the second's Origin.
    private const string Two = "struct Two {origin a, origin b}\n    let x: ref{a}/i32\n    let y: ref{b}/i32\n    public init(x: ref{a}/i32, y: ref{b}/i32)\n        self.x = x\n        self.y = y\n    public computed first: ref{b}/i32\n";
    private const string Moved = "        get() -> ref{b}/i32\n            a outlives b\n            return self.x\n";

    [Theory]
    [InlineData("i32")]
    [InlineData("#Type i32")]
    public void DiagnosesAndRecoversAttributesInsidePropertySyntax(string type)
    {
        var source = "public open struct TestStruct<s/C, D> {origin a, origin b}\n"
            + $"    public static #Test1 var #Test2 x: {type} = #One 1\n"
            + "    var next: i32 = 2";
        var (_, structure, diagnostics) = ParseStruct(source);

        Assert.NotEmpty(diagnostics);
        var property = Assert.IsType<PropertyKoto>(structure.Members.First());
        Assert.Equal(ModifierKind.Public | ModifierKind.Static, property.Modifier);
        Assert.Equal("x", property.NameKoto.IdentifierName);

        // Misplaced attributes attach to nothing (owner decision O-85 (a), DIAGNOSTICS.md §4.4): their landings are no longer asserted.
        Assert.Null(property.AttributeChain);
        Assert.Null(property.NameKoto.AttributeChain);
        Assert.Null(property.TypeKoto!.AttributeChain);
        Assert.Null(Assert.IsType<NumberLiteralKoto>(property.InitializerKoto).AttributeChain);
        var next = Assert.IsType<PropertyKoto>(structure.Members.Last());
        Assert.Equal("next", next.NameKoto.IdentifierName);
        Assert.Null(next.AttributeChain);
        Assert.Null(next.NameKoto.AttributeChain);
    }

    [Fact]
    public void RecognizesAccessorWordsAsContextualKeywords()
    {
        AssertContextualKeyword(TokenKind.Get, "get");
        AssertContextualKeyword(TokenKind.Set, "set");
        AssertContextualKeyword(TokenKind.Has, "has");
        AssertContextualKeyword(TokenKind.Computed, "computed");
        AssertContextualKeyword(TokenKind.Property, "property");

        static void AssertContextualKeyword(TokenKind kind, string text)
        {
            Assert.False(kind.IsKeyword());
            Assert.True(kind.IsIdentifierOrContextualKeyword());
            Assert.Equal(text, kind.ToText());
        }
    }

    [Fact]
    public void ParsesStructMembersAsPropertiesAndAllowsContextualNames()
    {
        var source = """
            struct Keywords
                let get: i32 = 1
                var set: i32
                var has: i32
                    get
            """;

        var (_, structure, diagnostics) = ParseStruct(source);

        Assert.Empty(diagnostics);
        var properties = structure.Members.Select(Assert.IsType<PropertyKoto>).ToArray();
        Assert.Equal(["get", "set", "has"], properties.Select(x => x.NameKoto.IdentifierName));
        Assert.Equal(VariableKind.Let, properties[0].VariableKind);
        Assert.Equal(VariableKind.Var, properties[1].VariableKind);
        Assert.IsType<NumberLiteralKoto>(properties[0].InitializerKoto);
        Assert.Empty(properties[0].Accessors);
        Assert.Empty(properties[1].Accessors);
        Assert.False(properties[2].HasInlineAccessors);
        Assert.Equal(PropertyAccessorKind.Get, Assert.Single(properties[2].Accessors).AccessorKind);
    }

    [Fact]
    public void ParsesStandardAccessorsAfterAnInitializer()
    {
        var source = """
            struct Counter
                public var Count: i32 = 0
                    get
                    private set
            """;

        var (_, structure, diagnostics) = ParseStruct(source);

        Assert.Empty(diagnostics);
        var property = Assert.IsType<PropertyKoto>(Assert.Single(structure.Members));
        Assert.Equal(ModifierKind.Public, property.Modifier);
        Assert.False(property.HasInlineAccessors);
        Assert.IsType<NumberLiteralKoto>(property.InitializerKoto);
        Assert.Collection(
            property.Accessors,
            accessor =>
            {
                Assert.Equal(PropertyAccessorKind.Get, accessor.AccessorKind);
                Assert.Equal(ModifierKind.NoModifier, accessor.Modifier);
                Assert.True(accessor.IsBodyless);
            },
            accessor =>
            {
                Assert.Equal(PropertyAccessorKind.Set, accessor.AccessorKind);
                Assert.Equal(ModifierKind.Private, accessor.Modifier);
                Assert.True(accessor.IsBodyless);
            });
        Assert.All(property.Accessors, accessor => Assert.Same(property, accessor.Parent));
    }

    [Fact]
    public void ParsesExpressionBlockAndBodylessAccessors()
    {
        var source = """
            struct Dimensions
                computed Area: i32
                    get(self: ref/Self) -> i32 => width * height

                var Percentage: i32 = 0
                    get(self: ref/Self) -> i32 => storage

                    private set(self: uniq/Self, value: i32) -> ()
                        storage = clamp(value, 0, 100)

                var Count: i32
                    get
                    private set
            """;

        var (_, structure, diagnostics) = ParseStruct(source);

        Assert.Empty(diagnostics);
        var properties = structure.Members.Select(Assert.IsType<PropertyKoto>).ToArray();
        Assert.Equal(3, properties.Length);

        var areaGetter = Assert.Single(properties[0].Accessors);
        Assert.Equal(PropertyAccessorKind.Get, areaGetter.AccessorKind);
        ParseTestHelper.Binary(KotoKind.Asterisk, areaGetter.Body);

        Assert.Collection(
            properties[1].Accessors,
            getter => Assert.IsType<IdentifierNameKoto>(getter.Body),
            setter =>
            {
                Assert.Equal(ModifierKind.Private, setter.Modifier);
                var body = Assert.IsType<CodeBlockKoto>(setter.Body);
                ParseTestHelper.Binary(KotoKind.Equals, Assert.Single(body.Items));
            });

        Assert.False(properties[2].HasInlineAccessors);
        Assert.Collection(
            properties[2].Accessors,
            getter =>
            {
                Assert.Equal(PropertyAccessorKind.Get, getter.AccessorKind);
                Assert.True(getter.IsBodyless);
            },
            setter =>
            {
                Assert.Equal(PropertyAccessorKind.Set, setter.AccessorKind);
                Assert.Equal(ModifierKind.Private, setter.Modifier);
                Assert.True(setter.IsBodyless);
            });
    }

    [Fact]
    public void DiagnosesInvalidAccessorListsAndRecovers()
    {
        var source = """
            struct Invalid
                let Frozen: i32
                    get
                    set
                var Duplicate: i32
                    get
                    get
                var Mixed: i32 has get
                    set
                var Continued: i32
            """;

        var (_, structure, diagnostics) = ParseStruct(source);

        Assert.Equal(4, diagnostics.Length);
        Assert.Contains(diagnostics, x => x.Code == nameof(DiagnosticCode.LetPropertyCannotHaveSetter_Kd));
        Assert.Contains(diagnostics, x => x.Code == nameof(DiagnosticCode.DuplicatePropertyAccessor_Kd));
        Assert.Contains(diagnostics, x => x.Code == nameof(DiagnosticCode.MisplacedSyntax_Kd));
        Assert.Equal(
            ["Frozen", "Duplicate", "Mixed", "Continued"],
            structure.Members.Cast<PropertyKoto>().Select(x => x.NameKoto.IdentifierName));
    }

    // SPEC 11.6, 15.3.3, F.7: a Property takes no Origin clause, a computed one and a requirement as little as a stored one: each below it is misplaced, whether the
    // Type proves the relation or not, and what needs it is judged without it; in an excluded arm too, where no relation is judged.
    // The accessor takes the clause: its body and result have the relation, and each read proves it.
    [Theory]
    [InlineData(Two + "        a outlives b\n        get() -> ref{b}/i32 => self.x", "MisplacedSyntax_Kd 8:9 a outlives b | UnprovenOriginRelation_Kd 9:32 self.x")]
    [InlineData("struct Two {origin a, origin b}\n    a outlives b\n    let x: ref{a}/i32\n    public init(x: ref{a}/i32) => self.x = x\n    public computed first: ref{b}/i32\n        a outlives b\n        get() -> ref{b}/i32 => self.x", "MisplacedSyntax_Kd 6:9 a outlives b")]
    [InlineData("contract Source\n    property item: ref{self}/i32\n        static outlives self\n        get() -> ref{self}/i32", "MisplacedSyntax_Kd 3:9 static outlives self")]
    [InlineData("struct Two {origin a, origin b}\n    let x: ref{a}/i32\n    let y: ref{b}/i32\n    #if false\n        public computed first: ref{b}/i32\n            a outlives b\n            get() -> ref{b}/i32 => self.x", "MisplacedSyntax_Kd 6:13 a outlives b, excluded in this Compilation")]
    [InlineData("contract Source\n    property item: ref{self}/i32\n        get() -> ref{self}/i32\n            static outlives self", "")]
    [InlineData(Two + Moved + "func pick(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    p outlives q\n    let t: Two{a: p, b: q} = Two.init(p, q)\n    return t.first", "")]
    [InlineData(Two + Moved + "func pick(p: ref/i32, q: ref/i32) -> ref{q}/i32\n    let t: Two{a: p, b: q} = Two.init(p, q)\n    return t.first", "UnprovenOriginRelation_Kd 13:12 t, ")]
    public void APropertyTakesNoOriginClauseButItsAccessorDoes(string program, string records)
        => Assert.Equal(records, string.Join(" | ", DiagnosticCorpus.LocatedRecords(program + "\npublic func main() => ()\n")));

    [Fact]
    public void RoundTripsAndSerializesPropertyAccessors()
    {
        var source = """
            struct Counter
                public var Count: i32 = 0
                    get
                    private set
                var Clamped: i32
                    get(self: ref/Self) -> i32 => storage
                    private set(self: uniq/Self, value: i32) -> ()
                        storage = value
            """;
        var (kotonoha, _, diagnostics) = ParseStruct(source);
        Assert.Empty(diagnostics);

        var expected = Unparse(kotonoha.RootKoto);
        var bytes = TinyhandSerializer.Serialize(kotonoha);
        Kotonoha? restored = new Kotonoha(kotonoha.Compilation);
        TinyhandSerializer.DeserializeObject(bytes, ref restored);
        var restoredKotonoha = restored ?? throw new InvalidOperationException();
        restoredKotonoha.OnDeserialized(kotonoha.Compilation);
        var actual = Unparse(restoredKotonoha.RootKoto);

        Assert.Equal(expected, actual);
        Assert.Contains("public var Count: i32 = 0", actual);
        Assert.Contains("set(self: uniq/Self, value: i32) -> ()", actual);
        var structure = Assert.IsType<StructKoto>(Assert.Single(restoredKotonoha.RootKoto.NestedDeclarationContainers));
        var properties = structure.Members.Select(Assert.IsType<PropertyKoto>).ToArray();
        Assert.Equal(2, properties.Length);
        Assert.All(properties, property => Assert.Same(structure, property.Parent));
        Assert.All(properties.SelectMany(x => x.Accessors), accessor => Assert.Same(accessor.Parent, properties.Single(x => x.Accessors.Contains(accessor))));

        var reparsed = ParseStruct(actual);
        Assert.True(
            reparsed.Diagnostics.Length == 0,
            $"{actual}{Environment.NewLine}{string.Join(Environment.NewLine, reparsed.Diagnostics.Select(x => x.ToString()))}");
    }

    private static (Kotonoha Kotonoha, StructKoto Structure, TestDiagnostic[] Diagnostics) ParseStruct(string source)
    {
        var compilation = Compilation.CreateForTest();
        var kotonoha = compilation.Kotonoha;
        kotonoha.CreateCodeContext().Parse(kotonoha.RootKoto, source);
        var structure = Assert.IsType<StructKoto>(Assert.Single(kotonoha.RootKoto.NestedDeclarationContainers));
        return (kotonoha, structure, TestDiagnostics.Of(kotonoha));
    }

    private static string Unparse(GroupKoto root)
    {
        var builder = new IndentedStringBuilder();
        try
        {
            root.UnparseAll(ref builder);
            return builder.ToString();
        }
        finally
        {
            builder.Dispose();
        }
    }
}
