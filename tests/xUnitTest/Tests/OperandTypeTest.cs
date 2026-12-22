// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 12.3.1, 13.3.1, 13.3.4 (Binding.OperandTypes): the Type an operand without one of its own takes in an arithmetic, bitwise, shift
// or unary operation. A comparison's operands are ComparisonOperatorTest's.
public class OperandTypeTest
{
    private const string Declarations = """
        func parse<T>(text: string) -> T => $abort("later")
        func make<T>(value: T) -> T => value@move
        func wrap<T>(value: T) -> Wrapping<T>
            T is PrimitiveInteger
            return value@Wrapping<T>
        func pair<T>(value: T) -> (T, i64) => (value@move, 3)
        func flip<T>(value: T) -> (i64, T) => (3, value@move)
        func two<T, U>(first: T, second: U) -> (T, U) => (first@move, second@move)
        func stop() -> Never => $abort("stop")
        func take(value: i64) -> () => ()
        func takeRef(value: ref/i64) -> () => ()
        func takeText(value: string) -> () => ()
        func choose(value: i32) -> () => ()
        func choose(value: i64) -> () => ()
        func pointer<T>(value: T) -> raw/T => $abort("later")
        struct Vec<T>
            T is Copy
            Self is Addable<Vec<T>>
            Self is Multipliable<f64>
            Self is LeftMultipliable<f64>
            Self is Negatable
            associate Addable<Vec<T>>.Output is Vec<T>
            associate Multipliable<f64>.Output is Vec<T>
            associate LeftMultipliable<f64>.Output is Vec<T>
            associate Negatable.Output is Vec<T>
            public let x: T
            public init(x: T) => self.x = x
            public func added(self: ref/Self, right: ref/Vec<T>) -> Vec<T> => Vec<T>.init(self.x)
            public func multiplied(self: ref/Self, right: ref/f64) -> Vec<T> => Vec<T>.init(self.x)
            public func multipliedFrom(left: ref/f64, self: ref/Self) -> Vec<T> => Vec<T>.init(self.x)
            public func negated(self: ref/Self) -> Vec<T> => Vec<T>.init(self.x)
        func f(c: bool, n: i64, small: i32, text: string, v: ref/Vec<i32>)

        """;

    // One operand has no Type of its own, the other has one: it is checked at the other's, on either side.
    [Theory]
    [InlineData("1")]
    [InlineData("make(1)")]
    [InlineData("parse(\"5\")")]
    [InlineData("(if c => 1 else => 2)")]
    [InlineData("(if c => parse(\"5\") else => make(1))")]
    [InlineData("(do => 1)")]
    [InlineData("(1 + make(2))")]
    [InlineData("(1 + (2 * parse(\"5\")))")]
    [InlineData("(-make(1))")]
    [InlineData("(1 << small)")]
    public void AnOperandWithoutATypeOfItsOwnTakesTheOthersOnEitherSide(string operand)
    {
        foreach (var operation in new[] { "+", "%", "&" })
        {
            Assert.Empty(Records($"let k: i64 = {operand} {operation} n"));
            Assert.Empty(Records($"let k: i64 = n {operation} {operand}"));
        }
    }

    // No operand has a Type of its own: a built-in numeric expected Type reaches them, a declared one or a parameter's, else they take one
    // together, a literal's default first. A Never operand has none. A shift's count takes no part.
    [Theory]
    [InlineData("1 + make(2)")]
    [InlineData("make(1) * make(2)")]
    [InlineData("make(1) - (if c => 1 else => parse(\"5\"))")]
    [InlineData("1 | make(2)")]
    [InlineData("(1 + make(2)) * (3 - make(4))")]
    [InlineData("-make(1)")]
    [InlineData("+make(1)")]
    [InlineData("make(1) << small")]
    [InlineData("1 + stop()")]
    [InlineData("stop() & 1")]
    public void OperandsWithoutATypeTakeTheExpectedOneOrOneTogether(string operation)
    {
        Assert.Empty(Records($"let k: i64 = {operation}"));
        Assert.Empty(Records($"let k = {operation}\n    let t: i32 = k"));
        Assert.Empty(Records($"take({operation})"));
        Assert.Empty(Records($"takeRef({operation})"));
        Assert.Empty(Records($"let k = if c => {operation} else => n"));
        Assert.Equal(["NoApplicableOverload_Kd takeText(" + operation + ")"], Records($"takeText({operation})"));
        Assert.Equal(["AmbiguousBinding_Kd choose(" + operation + ")"], Records($"choose({operation})"));
    }

    // SPEC 14.9.2 step 3: of the Types that sources without one of their own have by their literals' defaults, the place takes the one at
    // which every other checks, on either side and in every form that has such places.
    [Theory]
    [InlineData("wrap(5)", "5", "Wrapping<i32>")]
    [InlineData("wrap(5)", "(1 + 2)", "Wrapping<i32>")]
    [InlineData("wrap(5)", "make(5)", "Wrapping<i32>")]
    [InlineData("wrap(5)", "(if c => 5 else => make(6))", "Wrapping<i32>")]
    [InlineData("(1 + wrap(5))", "5", "Wrapping<i32>")]
    [InlineData("(-wrap(5))", "5", "Wrapping<i32>")]
    [InlineData("pair(5)", "(5, 3)", "(i32, i64)")]
    [InlineData("pair(5)", "two(5, 3)", "(i32, i64)")]
    [InlineData("pair(5)", "(small, 3)", "(i32, i64)")]
    [InlineData("(wrap(5), 1)", "(5, make(2))", "(Wrapping<i32>, i32)")]
    public void TheOneTypeEverySourceFitsIsTaken(string call, string other, string type)
    {
        foreach (var (first, second) in new[] { (call, other), (other, call) })
        {
            Assert.Empty(Records($"let k: bool = {first} == {second}"));
            Assert.Empty(Records($"let k = if c => {first} else => {second}\n    let t: {type} = k@move"));
            Assert.Empty(Records($"let k = [{first}, {second}]\n    let t: Array<{type}> = k@move"));
        }
    }

    // The invalid twins: no source has a Type every other fits, so the literals' own stands and the call that does not fit it has the record.
    [Theory]
    [InlineData("wrap(5)", "2.0", "NoApplicableOverload_Kd wrap(5)")]
    [InlineData("make(5)", "2.0", "NoApplicableOverload_Kd make(5)")]
    [InlineData("pair(5)", "(5, 3, 1)", "NoApplicableOverload_Kd pair(5)")]
    [InlineData("pair(5)", "(n, 3)", "NoApplicableOverload_Kd pair(5)")]
    public void ATypeThatASourceDoesNotFitIsNotTaken(string call, string other, string record)
    {
        foreach (var (first, second) in new[] { (call, other), (other, call) })
        {
            Assert.Contains(record, Records($"let k: bool = {first} == {second}"));
            Assert.Contains(record, Records($"let k = if c => {first} else => {second}"));
        }
    }

    // An operation that waited and is then bound over a failed operand rests on it: no record of its own, nor one of the binding it gives.
    [Theory]
    [InlineData("1 + (2.0 * wrap(5))", "TypeMismatch_Kd 2.0", "NoApplicableOverload_Kd wrap(5)")]
    [InlineData("2.0 + -wrap(5)", "NoApplicableOverload_Kd wrap(5)")]
    public void AWaitingOperationOverAFailedOperandHasNoRecord(string operation, params string[] records)
        => Assert.Equal(records.Order(StringComparer.Ordinal), Records($"let k = {operation}"));

    // Neither operand gives a Type, or the one that reaches an operand does not fit it: one record each, the same from either side.
    [Theory]
    [InlineData("parse(\"5\") + parse(\"5\")", "UnboundTypeArgument_Kd parse(\"5\")", "UnboundTypeArgument_Kd parse(\"5\")")]
    [InlineData("1 << parse(\"5\")", "UnboundTypeArgument_Kd parse(\"5\")")]
    [InlineData("make(true) + n", "NonNumericOperand_Kd make(true) + n")]
    [InlineData("make(true) & n", "NonNumericOperand_Kd make(true) & n")]
    [InlineData("small + n", "TypeMismatch_Kd n")]
    [InlineData("n + small", "TypeMismatch_Kd small")]
    [InlineData("(1, 2) + n", "TypeMismatch_Kd (1, 2)")]
    [InlineData("n + (1, 2)", "TypeMismatch_Kd (1, 2)")]
    [InlineData("null + n", "UnresolvedBinding_Kd null")]
    public void AnOperandThatNothingTypesIsAnError(string operation, params string[] records)
        => Assert.Equal(records, Records($"let k = {operation}"));

    // SPEC 12.3.1: only a built-in numeric expected Type reaches the operands, and the operator is judged at it.
    [Theory]
    [InlineData("let k: string = make(1) + 2", "TypeMismatch_Kd make(1) + 2")]
    [InlineData("let k: u32 = -make(1)", "OperatorNotDefined_Kd -make(1)")]
    [InlineData("let k: f64 = make(1) & make(2)", "NoApplicableOverload_Kd make(1)", "NoApplicableOverload_Kd make(2)")]
    [InlineData("let k: i64 = n + small", "TypeMismatch_Kd small")]
    public void AnExpectedTypeReachesOperandsOfABuiltInOperationOnly(string statement, params string[] records)
        => Assert.Equal(records, Records(statement));

    // SPEC 13.3.4: an operand without a Type counts with the one it takes alone where that is a user provider or a raw pointer, or where the
    // other operand is a user provider.
    [Theory]
    [InlineData("Vec.init(1) + v")]
    [InlineData("v + Vec.init(1)")]
    [InlineData("Vec.init(1) + Vec.init(2)")]
    [InlineData("make(Vec.init(1)) + v")]
    [InlineData("(if c => Vec.init(1) else => Vec.init(2)) + v")]
    [InlineData("make(2.0) * v")]
    [InlineData("v * make(2.0)")]
    [InlineData("2.0 * Vec.init(1)")]
    [InlineData("-Vec.init(1)")]
    [InlineData("pointer(1) + 1")]
    public void AProviderTypedAloneSelectsTheRoute(string operation)
        => Assert.Empty(Records($"unsafe\n        let k = {operation}"));

    // SPEC 13.3: the left operand is evaluated before the right one also where the right one, or the expected Type, gives it its Type.
    [Fact]
    public void AnOperandTypedFromTheRightIsEvaluatedFirst()
    {
        const string Source = """
            func say<T>(text: string, value: T) -> T
                Console.writeLine(text)
                return value@move
            func number(text: string) -> i64
                Console.writeLine(text)
                return 5000000000
            let first = say("1", 1) + number("2")
            let second = (say("3", 1) + say("4", 2)) * number("5")
            let third: i64 = -say("6", 1) + say("7", 6000000000)
            let fourth = say("8", 1) << say("9", 3)
            Console.writeLine("\(first) \(second) \(third) \(fourth)")
            """;
        ScalarEmissionTest.EmitFixture("OperandTypedFromTheRight", Source, "1\n2\n3\n4\n5\n6\n7\n8\n9\n5000000001 15000000000 5999999999 8\n");
    }

    // The Errors of one statement of `f`, each by its code and source text.
    private static string[] Records(string statement)
    {
        var compilation = CompilationTestHelper.Parse(Declarations + "    " + statement + "\npublic func main() => ()\n");
        compilation.Bind();
        return [.. CompilationTestHelper.BindingErrors(compilation).Select(static x => $"{x.Code} {x.Text}").Order(StringComparer.Ordinal)];
    }
}
