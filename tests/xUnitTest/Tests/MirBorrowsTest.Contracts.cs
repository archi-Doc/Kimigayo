// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

/// <summary>What the graph of a `drop` that nobody sees says of the destroyed Place's positions (SPEC 15.6.4; PLAN G3008).</summary>
public sealed partial class MirBorrowsTest
{
    private const string ProjectionShapes = """
        contract Src
            associate Item
        struct Box<I>
            I is Src
            public let item: I.Item
            public init(item: I.Item) => self.item = item@move
        struct Two<A, B>
            public let a: A
            public let b: B
            public init(a: A, b: B)
                self.a = a@move
                self.b = b@move

        """;

    // Per hidden part of `v`, the positions of `v` that it stands at: a projection, which the whole need not show, at those of its root.
    [Theory]
    [InlineData("T", "T: 0")]
    [InlineData("Two<T, Option<T>>", "T: 0 1")]
    [InlineData("Two<T, Box<I>>", "T: 0; I.Item: 1")]
    [InlineData("Two<I.Item, Box<I>>", "I.Item: 0 1")]
    [InlineData("Box<I.Item>", "I.Item.Item: 0")]
    public void AHiddenPartIsDestroyedWhereItsRootStands(string type, string expected)
        => Assert.Equal(expected, Standing(type, static (c, whole, other) =>
        {
            var parts = new List<BoundType>();
            var visitor = new ErasedParts(parts);
            _ = MirTypes.Destruction(c.Types, whole, [], ref visitor);
            return parts;
        }));

    // A part whose root the whole does not have either may stand anywhere in it.
    [Fact]
    public void APartThatNothingPlacesStandsEverywhere()
        => Assert.Equal("I.Item: 0 1", Standing("Two<T, ref/i32 during a>", static (_, _, other) => [other]));

    private static string Standing(string type, Func<Compilation, BoundType, BoundType, List<BoundType>> parts)
    {
        var c = MirBuildTest.Compile($"{ProjectionShapes}func f<T, I>(v: {type}, w: I.Item)\n    I is Src\n    I.Item is Src\n    ()\npublic func main() => ()\n");
        var program = c.BuildMir();
        Assert.Empty(program.Findings);
        Assert.Empty(c.Binding.Issues);
        var (body, stratum, standing) = (Body(program, "f"), new Stratum(c.Types), new List<string>());
        stratum.Run(program, body, () =>
        {
            var whole = c.Types.Numbered(stratum.TypeOf(body, 1)!);
            foreach (var part in parts(c, whole, stratum.TypeOf(body, 2)!))
            {
                var flow = stratum.Borrows.Flow(stratum.Borrows.FormFlow(null, part, whole, default));
                standing.Add($"{part}: {string.Join(' ', flow.Stands(0, 0).ToArray())}");
            }
        });
        return string.Join("; ", standing);
    }

    private readonly struct ErasedParts(List<BoundType> parts) : IMirDestruction
    {
        public bool First(BoundType type, int depth) => !parts.Contains(type);

        public bool Visit(BoundType type, int depth)
        {
            parts.Add(type);
            return false;
        }

        public bool Deep(BoundType type) => throw new InvalidOperationException($"`{type}` is past the depth bound.");
    }
}
