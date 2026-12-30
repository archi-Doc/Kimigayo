// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>SPEC 8.7.4: a Type parameter proven PrimitiveInteger uses the built-in integer operators, comparisons,
/// conversions, Scalar read, formatting and literals 0 through 127; each instance executes its concrete Type's operations.</summary>
public class PrimitiveIntegerTest
{
    private const string Operations =
        "func sum<T>(values: Slice<T>) -> T\n    T is PrimitiveInteger\n    var total: T = 0\n    for value in values\n        total += value\n    return total\n" +
        "func clamp<T>(value: T, low: T, high: T) -> T\n    T is PrimitiveInteger\n    if value < low => return low\n    if value > high => return high\n    return value\n" +
        "func widen<T>(value: T) -> i64\n    T is PrimitiveInteger\n    return value@i64\n" +
        "func narrow<T>(value: i64) -> T\n    T is PrimitiveInteger\n    return value@T\n" +
        "func mix<T>(value: T) -> T\n    T is PrimitiveInteger\n    var x = value\n    x += 1\n    x = (x << 1) | 1\n    x = x & 127\n    x += 1\n    return +x % 100\n" +
        "func describe<T>(value: T) -> string\n    T is PrimitiveInteger\n    return \"value \\(value)\"\n" +
        "func same<T>(a: T, b: T) -> bool\n    T is PrimitiveInteger\n    return a == b and not (a != b) and a <= b and a >= b\n" +
        "func largest<T>(a: T, b: T) -> T\n    T is Comparable and Copy\n    return if a < b => b else => a\n" +
        "func forward<T>(a: T, b: T) -> T\n    T is PrimitiveInteger\n    return largest(a, b)\n" +
        "func pick<T>(value: T) -> i32\n    T is PrimitiveInteger\n    return match value\n        5 => 1\n        127 => 2\n        -0 => 3\n        _ => 4\n" +
        "let bytes: [3 of u8] = [1, 2, 3]\nlet wide: [3 of i64] = [100, 200, 300]\nlet big: [2 of i128] = [1, 2]\n" +
        "require sum(bytes[..]) == 6 and sum(wide[..]) == 600 and sum(big[..]) == 3 else => $abort(\"sum\")\n" +
        "require clamp(-5, 0, 10) == 0 and clamp(15@u16, 0, 10) == 10 and clamp(7@isize, 0, 10) == 7 else => $abort(\"clamp\")\n" +
        "require widen(200@u8) == 200 and widen(-3) == -3 and narrow<u8>(255) == 255@u8 else => $abort(\"convert\")\n" +
        "require mix(3@u8) == 10 and mix(3) == 10 and mix(3@u64) == 10 else => $abort(\"mix\")\n" +
        "require describe(7@u8) == \"value 7\" and describe(-2@i16) == \"value -2\" else => $abort(\"describe\")\n" +
        "require same(4@i128, 4) and not same(1@usize, 2) and forward(3@u32, 9) == 9 else => $abort(\"compare\")\n" +
        "require pick(5@u8) == 1 and pick(127@i8) == 2 and pick(0@u128) == 3 and pick(-1@isize) == 4 and pick(133@u8) == 4 else => $abort(\"pick\")\n" +
        "Console.writeLine(\"ok\")";

    [Fact]
    public void GenericBodiesUseEachInstanceOperations()
        => ScalarEmissionTest.EmitFixture("PrimitiveIntegerOperations", Operations, "ok\n");

    [Fact]
    public void NarrowingAnInstanceChecksItsRange()
        => ScalarEmissionTest.EmitFixture(
            "PrimitiveIntegerNarrowAbort",
            "func narrow<T>(value: i64) -> T\n    T is PrimitiveInteger\n    return value@T\nConsole.writeLine(\"before\")\nlet x = narrow<u8>(256)\nConsole.writeLine(\"after\")",
            "before\n",
            1,
            "Hello.kimi:3:12: abort KIMI_E_INT_CONVERSION: Integer conversion out of range\n");

    [Theory]
    [InlineData("func negate<T>(value: T) -> T\n    T is PrimitiveInteger\n    return -value")]
    [InlineData("func big<T>() -> T\n    T is PrimitiveInteger\n    return 128")]
    [InlineData("func negative<T>() -> T\n    T is PrimitiveInteger\n    return -1")]
    [InlineData("func fraction<T>() -> T\n    T is PrimitiveInteger\n    return 1.5")]
    [InlineData("func twice<T>(value: T) -> T\n    return value + value")]
    [InlineData("func twice<T>(value: T) -> T\n    T is i8 or u8\n    return value + value")]
    [InlineData("func keep<T>(value: T) -> T\n    T is PrimitiveInteger\n    return value\nlet x = keep(1.5)")]
    [InlineData("func keep<T>(value: T) -> T\n    T is PrimitiveInteger\n    return value\nlet x = keep(true)")]
    [InlineData("struct Number\n    Self is PrimitiveInteger\n    public let value: i32 = 0")]
    public void RejectsWhatTheRequirementDoesNotProve(string source)
    {
        var c = MinimalEmissionTest.Analyze(source);
        Assert.False(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
    }

    // SPEC 14.8.1, 12.4.3, 8.7.4 (PLAN G661): an integer Literal Pattern or literal Dictionary key at a proven-PrimitiveInteger T, also
    // below Wrapping<T> or ref/T, fits exactly the generic literals 0 through 127 (-0 is 0); equal fitted keys are duplicates.
    [Theory]
    [InlineData("func f<T>(x: T) -> i32\n    T is PrimitiveInteger\n    return match x\n        5 => 1\n        127 => 2\n        -0 => 3\n        _ => 0", "")]
    [InlineData("func f<T>(x: Wrapping<T>) -> i32\n    T is PrimitiveInteger\n    return match x\n        5 => 1\n        _ => 0", "")]
    [InlineData("func f<T>(x: ref/T) -> i32\n    T is PrimitiveInteger\n    return match x\n        5 => 1\n        _ => 0", "")]
    [InlineData("func f<T>(x: T) -> Dictionary<T, i32>\n    T is PrimitiveInteger\n    return [5: 1, 6: 2]", "")]
    [InlineData("func f<T>(x: T) -> i32\n    T is PrimitiveInteger\n    return match x\n        128 => 1\n        _ => 0", "InvalidPattern_Kd 128")]
    [InlineData("func f<T>(x: T) -> i32\n    T is PrimitiveInteger\n    return match x\n        -1 => 1\n        _ => 0", "InvalidPattern_Kd -1")]
    [InlineData("func f<T>(x: Wrapping<T>) -> i32\n    T is PrimitiveInteger\n    return match x\n        128 => 1\n        _ => 0", "InvalidPattern_Kd 128")]
    [InlineData("func f<T>(x: ref/T) -> i32\n    T is PrimitiveInteger\n    return match x\n        -1 => 1\n        _ => 0", "InvalidPattern_Kd -1")]
    [InlineData("func f<T>(x: T) -> Dictionary<T, i32>\n    T is PrimitiveInteger\n    return [5: 1, 5: 2]", "DuplicateDictionaryKey_Kd 5")]
    [InlineData("func f<T>(x: T) -> Dictionary<T, i32>\n    T is PrimitiveInteger\n    return [5: 1, (5): 2]", "DuplicateDictionaryKey_Kd (5)")]
    [InlineData("func f<T>(x: T) -> i32\n    T is PrimitiveInteger\n    return match x\n        5 => 1\n        127 => 2", "NonExhaustiveMatch_Kd match x\n        5 => 1\n        127 => 2")]
    public void LiteralPatternsAndKeysFitTheGenericLiterals(string source, string errors)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        Assert.Equal(errors, string.Join(" | ", TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error).Select(static x => $"{x.Code} {x.Text}")));
    }

    // SPEC 3.5.3, 10.2.2: at a read Type, T or Wrapping<T> under the Constraint, the evidence is what the argument's reference layers end in
    // (PLAN G3952), and the argument is read; a layer below another Type is none, and the widths of two arguments still agree.
    [Theory]
    [InlineData("T", "ref/i32", "keep(n)", "clean")]
    [InlineData("Wrapping<T>", "ref/Wrapping<u32>", "keep(n)", "clean")]
    [InlineData("Wrapping<T>", "uniq/Wrapping<u32>", "keep(n)", "clean")]
    [InlineData("Wrapping<T>", "ref/Wrapping<u32>", "keep(n@ref)", "clean")]
    [InlineData("Wrapping<T>", "ref/u32", "keep(n)", "1*NoApplicableOverload_Kd")]
    [InlineData("Option<Wrapping<T>>", "Option<ref/Wrapping<u32>>", "keep(n)", "1*NoApplicableOverload_Kd")]
    [InlineData("Wrapping<T>", "ref/Wrapping<u32>", "both(n, m)", "clean")]
    [InlineData("Wrapping<T>", "ref/Wrapping<u64>", "both(n, m)", "1*NoApplicableOverload_Kd")]
    public void AReferenceArgumentInfersTheIntegerType(string parameter, string argument, string call, string records)
        => Assert.Equal(records, DiagnosticCorpus.RecordProfile(
            $"func keep<T>(value: {parameter})\n    T is PrimitiveInteger\n    return\nfunc both<T>(a: {parameter}, b: {parameter})\n    T is PrimitiveInteger\n    return\nfunc go(n: {argument}, m: Wrapping<u32>) => {call}"));

    // SPEC 10.4 (PLAN G3952): with the hash borrowed or owned the general function reads it as the fixed one does and takes the borrowed number
    // as it is, so it is the better one; a literal that is `i64` in one and `u32` in the other leaves neither better.
    [Fact]
    public void ABorrowedHashSelectsAsAnOwnedOne()
    {
        const string Fixed = "func mix(v: Wrapping<u32>, n: i64) -> i32 => 1\n";
        const string Every = Fixed + "func mix<T, U>(v: Wrapping<T>, n: U) -> string\n    T is PrimitiveInteger\n    return \"every\"\n";
        const string Same = Fixed + "func mix<T>(v: Wrapping<T>, n: T) -> i32\n    T is PrimitiveInteger\n    return 2\n";
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(Every + "func go(h: ref/Wrapping<u32>, n: ref/i64) -> string => mix(h, n)"));
        Assert.Equal("clean", DiagnosticCorpus.RecordProfile(Every + "func go(h: Wrapping<u32>, n: ref/i64) -> string => mix(h, n)"));
        Assert.Equal("1*NoApplicableOverload_Kd", DiagnosticCorpus.RecordProfile(Same + "func go(h: ref/Wrapping<u32>) -> i32 => mix(h, 1)"));
        Assert.Equal("1*NoApplicableOverload_Kd", DiagnosticCorpus.RecordProfile(Same + "func go(h: Wrapping<u32>) -> i32 => mix(h, 1)"));
    }

    [Fact]
    public void WideDivisionIsDiagnosedForTheInstance()
    {
        // SPEC 8.7.4: the generic body is valid; the initial profile refuses its 128-bit instance before optimization, at check,
        // at the body's operation (DECISIONS R5-M54, R5-M156).
        const string Source = "func half<T>(value: T) -> T\n    T is PrimitiveInteger\n    return value / 2\nlet a = half(10)\nlet b = half(10@i128)";
        var c = MinimalEmissionTest.Analyze(Source);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal("Unsupported_Kd value / 2", MinimalEmissionTest.Problems(c));
        c.ReportAnalysis();
        Assert.False(c.Generate(TextWriter.Null));
    }

    // SPEC 8.7.4: a proven PrimitiveInteger supplies the built-in Equatable, Comparable and Utf8Format conformances and Position, each
    // proven for the Type parameter on its own; it supplies no other Contract, so PositionRange stays unproven.
    [Theory]
    [InlineData("Equatable", true)]
    [InlineData("Comparable", true)]
    [InlineData("Utf8Format", true)]
    [InlineData("Position", true)]
    [InlineData("PositionRange", false)]
    public void AProvenPrimitiveIntegerSuppliesItsContracts(string contract, bool supplied)
    {
        var c = MinimalEmissionTest.Analyze(
            $"func need<U>(value: ref/U) -> i32\n    U is {contract}\n    return 1\nfunc pass<T>(value: T) -> i32\n    T is PrimitiveInteger\n    return need(value@ref)");
        Assert.Equal(supplied, c.Binding.Result.IsComplete);
    }

    [Fact]
    public void RecognizesTheIntrinsicIdentity()
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Bind().IsComplete);
        Assert.Equal(IntrinsicKind.PrimitiveInteger, c.Library.PrimitiveInteger.Intrinsic);
    }
}
