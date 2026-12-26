// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Linq;
using Kimi;
using Xunit;

namespace XunitTest;

#pragma warning disable SA1117, SA1118 // Multiline language fixtures.

/// <summary>SPEC 4.3: fixed-array fill acquires one Copy value, including at length zero.</summary>
public class FixedArrayFillTest
{
    [Fact]
    public void FillEvaluatesOnceAndSupportsInferenceAndCompositeElements()
        => ScalarEmissionTest.EmitFixture("Utf8FillValues", """
            func value() -> i32
                Console.writeLine("value")
                return 7
            let empty = [0 of value()]
            let values = [5 of value()]
            require empty.length == 0 and values[0] == 7 and values[4] == 7 else => $abort("evaluation")
            let bytes: [64 of u8] = [64 of 255]
            require bytes[0] == 255 and bytes[63] == 255 else => $abort("bytes")
            let pairs = [3 of (4, true)]
            require pairs[2].0 == 4 and pairs[2].1 else => $abort("pair")
            let nested: [2 of [3 of i32]] = [2 of [3 of 9]]
            require nested[1][2] == 9 else => $abort("nested")
            let inferred: [3 of _] = [3 of false]
            require not inferred[1] else => $abort("inference")
            let composite = [(2 + 3) of 8]
            require composite.length == 5 and composite[4] == 8 else => $abort("length")
            Console.writeLine("ok")
            """, "value\nvalue\nok\n");

    [Fact]
    public void FillWorksInGenericBodiesAndCandidateLocalArguments()
        => ScalarEmissionTest.EmitFixture("Utf8FillGeneric", """
            func filled<length N, T>(value: T) -> [N of T]
                T is Copy
                return [N of value]
            func count<length N>(values: [N of u8]) -> isize => values.length
            func identity<T>(value: T) -> T => value@move
            let values = filled<5, i32>(12)
            require values[4] == 12 else => $abort("generic")
            require count([4 of 255]) == 4 else => $abort("argument")
            let flags = identity([2 of true])
            require flags[1] else => $abort("independent")
            Console.writeLine("ok")
            """, "ok\n");

    [Theory]
    [InlineData("let x: Array<i32> = [3 of 1]")]
    [InlineData("let x: [4 of i32] = [3 of 1]")]
    [InlineData("let x = [0 of \"not Copy\"]")]
    [InlineData("let x = [3 of \"not Copy\"]")]
    [InlineData("let x = [(-1) of 0]")]
    [InlineData("var n: isize = 3\nlet x = [n of 0]")]
    [InlineData("let x = [2 + 3 of 0]")]
    [InlineData("let x: [2 of u8] = [2 of 256]")]
    [InlineData("func take(value: Array<i32>) => ()\ntake([3 of 1])")]
    public void InvalidFillsAreRejected(string source)
    {
        var compilation = MinimalEmissionTest.Analyze(source);
        using var output = new StringWriter();
        Assert.False(compilation.Generate(output));
    }

    // SPEC 4.3.1 Places, 4.3.3, 10.5.1, 14.9.2: a fill's value is typed as an array literal's element is: against the expected element
    // Type, else at its place with the parts of every literal there, so a fill of `ref/i32` and one of `i32` meet at `i32`, as `[u, u]` and
    // `[n, n]` do. The twin's second fill holds a value of another Type.
    [Fact]
    public void AFillsValueIsTypedAsAnElementIs()
    {
        const string Header = """
            func byValue(x: [2 of i32]) -> () => ()
            func byRef(x: ref/[2 of i32]) -> () => ()
            func inTuple(x: ([2 of i32], i32)) -> () => ()
            func inArray(x: Array<[2 of i32]>) -> () => ()
            func inTable(x: Dictionary<string, [2 of i32]>) -> () => ()
            func beside(x: [2 of i32]) -> () => ()
            func beside(x: [2 of bool]) -> () => ()
            func generic<T, length N>(x: [N of T]) -> T
                T is Copy
                return x[0]
            func same<T>(x: T) -> T => x@move
            func stop() -> Never => $abort("stop")
            func f(c: bool, u: ref/i32, n: i32, w: i64) -> ()

            """;
        string[] uses =
        [
            "byValue(if c => [2 of u] else => #)", "byRef(do => if c => [2 of u] else => #)", "inTuple((if c => [2 of u] else => #, 1))",
            "inArray([[2 of u], #])", "inArray([if c => [2 of u] else => #])", "inTable([\"a\": if c => [2 of u] else => #])", "beside(if c => [2 of u] else => #)",
            "let k: i32 = generic(if c => [2 of u] else => #)", "let k = if c => [2 of u] else => #\n    byValue(k)", "let k = [[2 of u], #]\n    inArray(k@move)",
            "let k = [\"a\": [2 of u], \"b\": #]\n    inTable(k@move)", "let k = same(if c => ([2 of u], 1) else => (#, 2))\n    inTuple(k)",
        ];
        foreach (var use in uses)
        {
            foreach (var other in new[] { "[2 of n]", "[2 of 1]", "[u, n]" })
            {
                Assert.Empty(Records(use.Replace("#", other)));
            }

            Assert.NotEmpty(Records(use.Replace("#", "[2 of w]")));
            Assert.NotEmpty(Records(use.Replace("#", "[3 of n]")));
        }

        static IReadOnlyList<string> Records(string body) => [.. CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze(Header + "    " + body + "\npublic func main() => ()\n")).Select(static x => $"{x.Code} {x.Text}")];
    }

    // SPEC 3.8, 4.3.3: a value of Type Never fits the expected element Type, which must be Copy whatever the value is.
    [Theory]
    [InlineData("let x: [2 of i32] = [2 of stop()]", true)]
    [InlineData("take([0 of stop()])", true)]
    [InlineData("take(if true => [0 of stop()] else => [0 of 1])", true)]
    [InlineData("let x: [2 of string] = [2 of stop()]", false)]
    [InlineData("let x = if true => [2 of text] else => [2 of text]", false)]
    public void AFillsElementTypeIsCopyAlsoWhereItsValueNeverCompletes(string statement, bool valid)
        => Assert.Equal(valid, CompilationTestHelper.PublishedErrors(MinimalEmissionTest.Analyze($"func take(x: [0 of i32]) -> () => ()\nfunc stop() -> Never => $abort(\"stop\")\nfunc f(text: string) -> ()\n    {statement}\npublic func main() => ()\n")).Length == 0);

    // SPEC 4.3.3, 15.6.4: a fill's value is checked against the expected element Type with its Origins, as an array literal's element is: a
    // borrow of a local that ends in the body does not reach the caller's Origin that the operator's right input names.
    [Theory]
    [InlineData("n", "")]
    [InlineData("a@ref", "UnsatisfiedOriginRelation_Kd: let x = v + [2 of a@ref]")]
    public void AFillsValueReachesTheExpectedElementTypesOrigins(string value, string records)
        => CompilationTestHelper.AssertRecordsAtLines(value, $"func f<V>(v: ref/V, n: ref/i32 during z) -> ()\n    V is Addable<[2 of ref/i32 during z]>\n    let a = 1\n    let x = v + [2 of {value}]\npublic func main() => ()\n", records);

    [Fact]
    public void FillCodeSizeDoesNotDependOnTheLength()
    {
        var compilation = MinimalEmissionTest.Analyze("let bytes: [4096 of u8] = [4096 of 0]\nrequire bytes[4095] == 0 else => $abort(\"fill\")");
        using var output = new StringWriter();
        Assert.True(compilation.Generate(output), MinimalEmissionTest.Describe(compilation));
        Assert.True(output.ToString().Length < 100_000);
    }
}
