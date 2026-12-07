// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class BitwiseEmissionTest
{
    private const string Reason = "KIMI_E_INT_SHIFT_COUNT: Shift count out of range";
    private const string Snapshot = "func result() -> i32\n    var x = 3\n    defer => x <<= 2\n    return x << 1\nif result() == 6 => Console.writeLine(\"ok\")";

    public static TheoryData<string, string> Fixtures => new()
    {
        { "BitwiseMasks", "if (10 & 6) == 2 and (10 | 6) == 14 and (10 ^ 6) == 12 => Console.writeLine(\"ok\")" },
        { "BitwiseSigned", "if (-1 & -2147483648) == -2147483648 and (-2147483648 | 2147483647) == -1 and (-1 ^ 2147483647) == -2147483648 => Console.writeLine(\"ok\")" },
        { "BitwiseShiftLimits", "var x = -2147483648\nif (1 << 31) == x and (x << 1) == 0 and (-1 << 1) == -2 and (2147483647 << 1) == -2 and (x << 0) == x and (x >> 31) == -1 and (2147483647 >> 31) == 0 and (-3 >> 1) == -2 and (x >> 0) == x => Console.writeLine(\"ok\")" },
        { "BitwiseCompound", "var x = 10\nlet unit = (x &= 6)\nx |= 8\nx ^= 6\nx <<= 2\nx >>= 3\nif x == 6 => Console.writeLine(\"ok\")" },
        { "BitwiseOrder", "func take(n: uniq/i32) -> i32\n    let old = n@follow\n    n@follow += 1\n    return old\nvar x = 1\nlet y = take(x@uniq) << take(x@uniq)\nlet z = take(x@uniq) | take(x@uniq)\nlet a = take(x@uniq) ^ take(x@uniq)\nlet b = take(x@uniq) & take(x@uniq)\nif y == 4 and z == 7 and a == 3 and b == 0 and x == 9 => Console.writeLine(\"ok\")" },
        { "BitwiseCompoundOrder", "func take(n: uniq/i32) -> i32\n    let old = n@follow\n    n@follow += 1\n    return old\nvar x = 2\nx <<= take(x@uniq)\nvar y = 7\ny &= take(y@uniq)\nvar z = 1\nz |= take(z@uniq)\nvar a = 5\na ^= take(a@uniq)\nvar b = 8\nb >>= take(b@uniq) - 6\nif x == 12 and y == 0 and z == 3 and a == 3 and b == 2 => Console.writeLine(\"ok\")" }, // SPEC 13.7.2: the increment in the right-hand side runs first.
        { "BitwiseShortCircuit", "var n = 32\nif n < 32 and (1 << n) == 0 => Console.writeLine(\"bad\")\nif true or (1 >> -1) == 0 => ()\nif false => 1 << 32\nloop\n    exit\n    1 >> -2147483648\nConsole.writeLine(\"ok\")" },
        { "BitwisePhi", "var c = true\nvar x = 3\nlet y = if c => x << 2 else => x >> 1\nlet z = if c\n    yield y | 1\nelse\n    yield 0\nif y == 12 and z == 13 => Console.writeLine(\"ok\")" },
        { "BitwiseSnapshot", Snapshot },
        { "BitwiseDeferredLoop", "var x = 1\nloop\n    defer => x <<= 1\n    if x == 8 => exit\n    continue\nif x == 16 => Console.writeLine(\"ok\")" },
        { "BitwiseOperandTransfer", "var x = 3\nlet y = label outer: do\n    x <<= (if true => exit to outer 9 else => 32)\n    exit to outer 0\nif x == 3 and y == 9 => Console.writeLine(\"ok\")" },
        { "BitwiseFunctions", "func left() -> i32\n    Console.writeLine(\"ok\")\n    return 3\nfunc count() -> i32\n    Console.writeLine(\"bad\")\n    return 1\npublic func main() -> ()\n    let n = left()\n    if n == 3 or count() == 1 => ()\n    if (n & 1) == 0 and count() == 1 => ()" },
        { "BitwiseCallOrder", "func left() -> i32\n    Console.writeLine(\"left\")\n    return 3\nfunc count() -> i32\n    Console.writeLine(\"count\")\n    return 1\nif (left() << count()) == 6 => Console.writeLine(\"ok\")" },
    };

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EmitsBitwiseFixtures(string name, string source)
        => ScalarEmissionTest.EmitFixture(name, source, name == "BitwiseCallOrder" ? "left\ncount\nok\n" : "ok\n");

    public static TheoryData<string, int, bool> InvalidCounts
    {
        get
        {
            var data = new TheoryData<string, int, bool>();
            foreach (var op in new[] { "<<", ">>", "<<=", ">>=" })
            {
                foreach (var count in new[] { -1, 32, int.MinValue, int.MaxValue })
                {
                    data.Add(op, count, false);
                    data.Add(op, count, true);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(InvalidCounts))]
    public void InvalidCountsAbortWithoutMasking(string op, int count, bool variable)
    {
        var compound = op.Length == 3;
        var number = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var prefix = variable ? $"var x = 1\nvar n = {number}\n" : compound ? "var x = 1\n" : string.Empty;
        var source = prefix + $"{(variable || compound ? "x" : "1")} {op} {(variable ? "n" : number)}\nConsole.writeLine(\"bad\")";
        var name = $"BitwiseInvalid{(op[0] == '<' ? "Left" : "Right")}{(compound ? "Assign" : "Binary")}{number}{(variable ? "Variable" : "Literal")}";
        ScalarEmissionTest.EmitFixture(name, source, string.Empty, 1, $"Hello.kimi:{(variable ? 3 : compound ? 2 : 1)}:1: abort {Reason}\n");
    }

    [Theory]
    [InlineData("BitwiseOperandOverflow", "var n = 2147483647\ndefer => Console.writeLine(\"bad\")\n1 << (n + 1)", "", 3, 7, true)]
    [InlineData("BitwiseInnerFailure", "var x = 3\nx <<= 1 << 32", "", 2, 7, false)]
    [InlineData("BitwiseOuterFailure", "var x = 3\nx <<= 1 << 5", "", 2, 1, false)]
    [InlineData("BitwiseBeforeCleanup", "func f() -> i32\n    defer => Console.writeLine(\"bad\")\n    return 1 << -1\nf()", "", 3, 12, false)]
    [InlineData("BitwiseDuringCleanup", "defer => Console.writeLine(\"bad\")\ndefer\n    Console.writeLine(\"begin\")\n    1 >> 32\n    Console.writeLine(\"bad\")", "begin\n", 4, 5, false)]
    public void FailureStopsEvaluationAndCleanup(string name, string source, string stdout, int line, int column, bool overflow)
        => ScalarEmissionTest.EmitFixture(name, source, stdout, 1, $"Hello.kimi:{line}:{column}: abort {(overflow ? "KIMI_E_INT_OVERFLOW: Integer overflow" : Reason)}\n");

    // IMPL 21.3.3: a literal count inside 0 <= count < width needs no check even at O0; every other literal count keeps it.
    [Fact]
    public void LiteralInRangeCountsOmitTheCheck()
    {
        var ir = ScalarEmissionTest.EmitFixture("BitwiseLiteralCounts", "var x = 3\nvar y: u8 = 129\nvar z: u64 = 1\nlet a = x << 2\nlet b = x >> 31\nlet c = y >> 7\nlet d = y << 0\nlet e = z << 63\nx <<= 1\nif a == 12 and b == 0 and c == 1 and d == 129 and e == 9223372036854775808 and x == 6 => Console.writeLine(\"ok\")", "ok\n");
        var body = GeneratedIr.Parse(ir).Startup.Instructions;
        Assert.DoesNotContain(body, static x => x.Shape.StartsWith("icmp uge ", StringComparison.Ordinal));
        Assert.Contains(body, static x => x.Shape.StartsWith("shl i32 ", StringComparison.Ordinal));
        Assert.Contains(body, static x => x.Shape.StartsWith("ashr i32 ", StringComparison.Ordinal));
        Assert.Contains(body, static x => x.Shape.StartsWith("lshr i8 ", StringComparison.Ordinal));
        Assert.Contains(body, static x => x.Shape.StartsWith("shl i64 ", StringComparison.Ordinal));
        var kept = GeneratedIr.Parse(CompilationTestHelper.WriteIr(
            MinimalEmissionTest.Analyze("var x = 3\nvar y: u8 = 1\nlet a = x << 32\nlet b = y >> 8\nlet c = x << -1")));
        var abort = kept.Function("__kimi_abort");
        Assert.Equal(3, kept.Startup.Blocks.Count(x => x.Successors.Any(s => s.Instructions.Any(i => i.Callee == abort))));
    }

    [Theory]
    [InlineData(MinimalEmissionTest.FloatExpression, true, true)]
    [InlineData("if false => " + MinimalEmissionTest.FloatExpression, true, true)]
    [InlineData("if false => true & false", false)]
    [InlineData("true | false", false)]
    [InlineData("true ^ false", false)]
    [InlineData("1 << true", false)]
    [InlineData("1.0 >> 1", false)]
    public void FloatingArithmeticAndInvalidBitwiseUsesStayDistinct(string source, bool bound, bool emitted = false)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.Equal(bound, c.Binding.Result.IsComplete);
        FloatEmissionTest.AssertEmissionSupport(c, emitted);
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void WarmBitwiseAnalysisAndWritingAllocateNothing()
    {
        var c = MinimalEmissionTest.Analyze(Snapshot);
        var valid = true;
        var allocated = AllocationMeasurement.Measure(() =>
        {
            valid &= c.Analyze().IsVerified;
            valid &= c.Generate(TextWriter.Null);
        });
        Assert.True(valid);
        Assert.Equal(0, allocated);
    }
}
