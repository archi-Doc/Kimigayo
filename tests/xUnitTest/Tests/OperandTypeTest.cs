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
        func first<T>(values: ref/Array<T>) -> ref/T => values[0]
        func lent<T>(value: T) -> ref{static}/T => $abort("later")
        func ranked<T>(key: ref/i64, value: T) -> (ref/i64, T, i64) => (key, value@move, 3)
        func some<T>(value: T) -> Option<T> => .Some(value@move)
        func none<T>() -> Option<T> => .None
        func double<T>(value: T) -> T
            T is PrimitiveInteger
            return value * 2
        func stop() -> Never => $abort("stop")
        func take(value: i64) -> () => ()
        func takeRef(value: ref/i64) -> () => ()
        func takeText(value: string) -> () => ()
        func choose(value: i32) -> () => ()
        func choose(value: i64) -> () => ()
        func over(value: Wrapping<i32>) -> () => ()
        func over(value: Wrapping<i64>) -> () => ()
        func byValue(value: i64) -> i64 => value
        func byValue(value: ref/i32) -> string => "ref"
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
        func f(c: bool, n: i64, small: i32, text: string, v: ref/Vec<i32>, r: ref/i64)

        """;

    private const string Borrows = """
        func back<T>(a: ref/T) -> ref{a}/T => a
        func one<T>(a: ref/T) -> T
            T is Copy
            return a@follow
        func lone<T>(a: ref/T) -> T => $abort("later")
        func both<T>(a: ref/T, b: ref/T) -> i32 => 1
        func same<s/T>(a: s/T, b: s/T) -> i32 => 1
        func beside<T>(a: ref/T, b: T) -> i32 => 1
        func tupled(a: (ref/i64, i32)) -> i32 => 1
        func held(a: Option<ref/i64>) -> i32 => 1
        func byte(a: ref/u8) -> i32 => 1
        func up(a: uniq/i64) -> () => ()
        func deep(a: ref/(ref/i64)) -> i32 => 1
        func chosen(a: ref/i32) -> i32 => 1
        func chosen(a: ref/i64) -> i32 => 2
        func h(c: bool, n: i64, small: i32, text: string, r: ref/i64, g: (ref/i64) -> i64, table: ref/Dictionary<i64, string>)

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
    [InlineData("make(2) + 1")]
    [InlineData("1 << small")]
    [InlineData("1 + double(2)")]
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
    [InlineData("ranked(r, 5)", "(r, 5, 3)", "(ref/i64, i32, i64)")]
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
    [InlineData("ranked(r, 5)", "(r, 5, 3, 1)", "NoApplicableOverload_Kd ranked(r, 5)")]
    [InlineData("first([5])", "2.0", "NoApplicableOverload_Kd first([5])")]
    [InlineData("lent(lent(wrap(5)))", "2.0", "NoApplicableOverload_Kd lent(lent(wrap(5)))")]
    public void ATypeThatASourceDoesNotFitIsNotTaken(string call, string other, string record)
    {
        foreach (var (first, second) in new[] { (call, other), (other, call) })
        {
            Assert.Contains(record, Records($"let k: bool = {first} == {second}"));
            Assert.Contains(record, Records($"let k = if c => {first} else => {second}"));
        }
    }

    // SPEC 10.3, 10.2.2 item 2: a call whose literals give its result a reference over their Type is read as a value where one is expected;
    // the expected Type gives its literals none.
    [Theory]
    [InlineData("first([5])", "1", "i32", "NoApplicableOverload_Kd")]
    [InlineData("first([5])", "small", "i32", "TypeMismatch_Kd")]
    [InlineData("first([5])", "make(4)", "i32", "NoApplicableOverload_Kd")]
    [InlineData("first([5])", "first([6])", "i32", "NoApplicableOverload_Kd")]
    [InlineData("(-first([5]))", "make(4)", "i32", "NoApplicableOverload_Kd")]
    [InlineData("(if c => first([5]) else => 4)", "1", "i32", "NoApplicableOverload_Kd")]
    [InlineData("first([wrap(5)])", "1", "Wrapping<i32>", "NoApplicableOverload_Kd")]
    [InlineData("lent(wrap(5))", "wrap(5)", "Wrapping<i32>", "NoApplicableOverload_Kd")]
    [InlineData("lent(lent(wrap(5)))", "wrap(5)", "Wrapping<i32>", "NoApplicableOverload_Kd")]
    [InlineData("lent(lent(wrap(5)))", "lent(wrap(5))", "Wrapping<i32>", "NoApplicableOverload_Kd")]
    [InlineData("lent(lent(wrap(5)))", "1", "Wrapping<i32>", "NoApplicableOverload_Kd")]
    public void AReferenceItsLiteralsTypeIsReadAsAValue(string call, string other, string type, string misfit)
    {
        foreach (var (first, second) in new[] { (call, other), (other, call) })
        {
            Assert.Empty(Records($"let k: {type} = {first} + {second}"));
            Assert.Empty(Records($"let k = ({first} + {second}) * 2 + 1\n    let t: {type} = k"));
            Assert.Empty(Records($"let k: bool = {first} == {second}"));
            Assert.Equal([misfit], Codes($"let k: i64 = {first} + {second}"));
        }
    }

    // SPEC 14.9.2 steps 2-3: own Types that are reference layers over one read Type meet in it, in either order; a layer inside a Type
    // argument is a difference.
    [Fact]
    public void OwnTypesThatAreReferenceLayersMeetInTheirReadType()
    {
        foreach (var (first, second) in new[] { ("first([5, 3])", "make(4)"), ("make(4)", "first([5, 3])") })
        {
            Assert.Empty(Records($"let k = if c => {first} else => {second}\n    let t: i32 = k"));
        }

        foreach (var (first, second) in new[] { ("some(first([5]))", "some(5)"), ("some(5)", "some(first([5]))") })
        {
            var selection = $"if c => {first} else => {second}";
            Assert.Equal(["TypeMismatch_Kd " + selection], Records("let k = " + selection));
        }
    }

    // SPEC 14.9.2, 13.3.1: an operand of a nested operation is checked at a Type by the sources that deliver it.
    [Theory]
    [InlineData("(if c => wrap(5) else => wrap(6))")]
    [InlineData("(if c => 5 else => wrap(6))")]
    [InlineData("(do => wrap(5))")]
    [InlineData("(loop => exit wrap(5))")]
    [InlineData("(-(if c => wrap(5) else => 6))")]
    public void ANestedOperandIsCheckedThroughItsSources(string operand)
    {
        Assert.Empty(Records($"let k = 1 + {operand} + 1\n    let t: Wrapping<i32> = k"));
        Assert.Empty(Records($"let k = 2 * ({operand} + 1)\n    let t: Wrapping<i32> = k"));
        Assert.Empty(Records($"let k: bool = 1 + {operand} == 3"));
        Assert.Equal(["NoApplicableOverload_Kd", "TypeMismatch_Kd"], Codes($"let k = 2.0 + ({operand} + 1)"));
        Assert.Equal(["NoApplicableOverload_Kd"], Codes($"let k = n + (1 + {operand})"));
    }

    // An operation that waited and is then bound over a failed operand rests on it: no record of its own, nor one of the binding it gives.
    [Theory]
    [InlineData("1 + (2.0 * wrap(5))", "TypeMismatch_Kd 2.0", "NoApplicableOverload_Kd wrap(5)")]
    [InlineData("2.0 + -wrap(5)", "NoApplicableOverload_Kd wrap(5)")]
    [InlineData("1 + (if c => nope(5) else => 6) + 1", "UnresolvedBinding_Kd nope")]
    [InlineData("1 + (if c => wrap(\"a\") else => 6) + 1", "NoApplicableOverload_Kd wrap(\"a\")")]
    [InlineData("1 + (if c => 6 else => nope(5)) + 1", "UnresolvedBinding_Kd nope")]
    [InlineData("1 + (if c => (do => nope(5)) else => 6) + 1", "UnresolvedBinding_Kd nope")]
    [InlineData("1 + (loop => exit if c => nope(5) else => 6) + 1", "UnresolvedBinding_Kd nope")]
    [InlineData("1 + -(if c => nope(5) else => 6)", "UnresolvedBinding_Kd nope")]
    [InlineData("n + (1 + (if c => nope(5) else => 6))", "UnresolvedBinding_Kd nope")]
    [InlineData("2.0 * (nope(5) + make(6)) + 1", "UnresolvedBinding_Kd nope")]
    [InlineData("[1 + (if c => nope(5) else => 6), 7]", "UnresolvedBinding_Kd nope")]
    [InlineData("make(1 + (if c => nope(5) else => 6))", "UnresolvedBinding_Kd nope")]
    [InlineData("take(1 + (if c => nope(5) else => 6) + 1)", "UnresolvedBinding_Kd nope")]
    [InlineData("(if c => 1 + (if c => nope(5) else => 6) else => 7) + 1", "UnresolvedBinding_Kd nope")]
    [InlineData("1 + (if c => nope(5) else => 6) == 7", "UnresolvedBinding_Kd nope")]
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
    [InlineData("1 + (if c => wrap(5) else => 2.0) + 1", "NoApplicableOverload_Kd wrap(5)", "TypeMismatch_Kd 2.0")]
    [InlineData("pair(5) == flip(5)", "TypeMismatch_Kd flip(5)")]
    [InlineData("(wrap(5) + lent(lent(make(\"a\")))) * 2", "NonNumericOperand_Kd wrap(5) + lent(lent(make(\"a\")))")]
    [InlineData("(lent(lent(make(\"a\"))) + wrap(5)) * 2", "NonNumericOperand_Kd lent(lent(make(\"a\"))) + wrap(5)")]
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

    // SPEC 13.3.4: one counterpart of the left operand's conformances guides a right operand without a Type; where more fit it, it counts
    // with the Type it takes alone, as a left operand does.
    [Theory]
    [InlineData("Addable<i64>", "x + make(2)")]
    [InlineData("Addable<Option<i32>>", "x + none()")]
    [InlineData("Addable<i32> and Addable<i64>", "x + make(2)")]
    [InlineData("Addable<i32> and Addable<i64>", "x + (1 + make(2))")]
    [InlineData("Addable<i32> and Addable<i64>", "x + (if c => 1 else => make(2))")]
    [InlineData("Addable<i32> and Addable<i64>", "x + first([2])")]
    [InlineData("Multipliable<f64> and Multipliable<T>", "x * make(2.0)")]
    [InlineData("LeftMultipliable<f64> and LeftMultipliable<i32>", "make(2.0) * x")]
    [InlineData("Addable<i32> and Addable<i64>", "x + parse(\"5\")", "ArithmeticSelection_Kd x + parse(\"5\")")]
    [InlineData("Addable<Option<i32>> and Addable<Option<i64>>", "x + none()", "ArithmeticSelection_Kd x + none()")]
    [InlineData("Addable<i64> and Addable<u8>", "x + make(2)", "UnprovenConstraint_Kd x + make(2)")]
    [InlineData("Addable<Option<i32>>", "x + make(2)", "NoApplicableOverload_Kd x + make(2)")]
    public void OneCounterpartGuidesARightOperandWithoutAType(string premises, string operation, params string[] records)
        => Assert.Equal(records, Records($"let k = {operation}", $"func g<T>(c: bool, x: ref/T)\n    T is {premises}\n"));

    // SPEC 10.5.1, 10.4: an operation that waits is checked at each overload's Type as a nested call is: more than one it fits is ambiguous,
    // and a parameter by value is better than a borrow of its temporary.
    [Fact]
    public void AWaitingOperationIsCheckedAtEachOverload()
    {
        Assert.Equal(["AmbiguousBinding_Kd over(wrap(5) + 1)"], Records("over(wrap(5) + 1)"));
        Assert.Empty(Records("let k: i64 = byValue(1 + make(2))"));
        Assert.Empty(Records("let k: string = byValue(1 + make(2) + small)"));
    }

    // SPEC 4.6.2, 10.5.1, 12.3.1, 14.9.2: a range with a written boundary that has no Type of its own waits for its position's Type as an
    // operation does, and each boundary is checked against its S or E there: as an argument by value and at `ref/U`, as a source of every
    // join, in every literal, beside an overload, and beside a source, an element or a compared operand that has the Type. The invalid
    // twin holds a boundary of another Type.
    [Theory]
    [InlineData("make(1)..3", "make(small)..3", "Range<i64, i64>")]
    [InlineData("2..make(4)", "2..make(small)", "Range<i64, i64>")]
    [InlineData("make(1)..=3", "make(small)..=3", "ClosedRange<i64, i64>")]
    [InlineData("make(1)..", "make(small)..", "Range<i64, End>")]
    [InlineData("..=make(4)", "..=make(small)", "ClosedRange<Start, i64>")]
    [InlineData("make(1)..make(4)", "make(1)..make(small)", "Range<i64, i64>")]
    [InlineData("make(1)..n", "make(small)..n", "Range<i64, i64>")]
    [InlineData("r..parse(\"5\")", "r..make(small)", "Range<i64, i64>")]
    [InlineData("make(1)..^1", "make(small)..^1", "Range<i64, FromEnd<i64>>")]
    [InlineData("2..^make(1)", "2..^make(small)", "Range<i64, FromEnd<i64>>")]
    [InlineData("^make(1)..n", "^make(small)..n", "Range<FromEnd<i64>, i64>")]
    [InlineData("(1 + make(2))..3", "(1 + make(small))..3", "Range<i64, i64>")]
    [InlineData("(if c => 1 else => make(2))..3", "(if c => 1 else => make(small))..3", "Range<i64, i64>")]
    public void ARangeWaitsForItsPositionsTypeWhereABoundaryDoes(string range, string misfit, string type)
    {
        var header = $"""
            func at(x: {type}) -> () => ()
            func atRef(x: ref/{type}) -> () => ()
            func atPair(x: ref/({type}, i32)) -> () => ()
            func atArray(x: Array<{type}>) -> () => ()
            func atFill(x: [2 of {type}]) -> () => ()
            func atTable(x: Dictionary<string, {type}>) -> () => ()
            func atOption(x: Option<{type}>) -> () => ()
            func beside(x: {type}) -> () => ()
            func beside(x: bool) -> () => ()
            func g(c: bool, n: i64, small: i32, r: ref/i64, typed: {type})

            """;
        string[] uses =
        [
            "at(#)", "atRef(#)", "atPair((#, 1))", "atArray([#, typed])", "atFill([2 of #])", "atTable([\"a\": #])", "atOption(.Some(#))", "beside(#)",
            "let k = [#, typed]", "let k = # == typed", "let k = typed == #", "let k = if c => typed else => #",
        ];
        var program = new System.Text.StringBuilder();
        foreach (var value in new[] { "@", "(if c => @ else => @)", "(if c => (if c => @ else => typed) else => @)", "(do => @)", "(loop => exit @)", "(match c\n        true => @\n        false => @\n    )" })
        {
            foreach (var use in uses)
            {
                program.Append(use.Replace("let k", $"let k{program.Length}").Replace("#", value == "@" && use.Contains("==") ? "(@)" : value).Replace("@", range)).Append("\n    ");
            }
        }

        Assert.Empty(Records(program + "()", header));
        foreach (var use in uses)
        {
            Assert.NotEmpty(Records(use.Replace("#", $"(if c => {range} else => {misfit})"), header));
        }
    }

    // SPEC 12.3.1, 4.6.1 (the owner's O-1254 (A); DECISIONS R7-M720): the operand of `^` takes the T that its position's `FromEnd<T>` gives,
    // as the operand of `-` its Type, wherever a Type reaches it. The invalid twin has an operand of another Type.
    [Theory]
    [InlineData("make(1)", "small")]
    [InlineData("make(make(1))", "make(small)")]
    [InlineData("(-make(1))", "make<i32>(1)")]
    [InlineData("(make(1) + 2)", "(small + 2)")]
    [InlineData("(if c => 1 else => 2)", "(if c => 1 else => small)")]
    [InlineData("(match c\n        true => 1\n        false => make(2)\n    )", "(match c\n        true => 1\n        false => small\n    )")]
    [InlineData("(do => make(1))", "(do => small)")]
    [InlineData("(loop => exit 1)", "(loop => exit small)")]
    [InlineData("parse(\"5\")", "make(\"5\")")]
    public void TheOperandOfAFromEndPositionTakesItsPositionsType(string operand, string misfit)
    {
        const string Header = """
            struct Holder
                public var place: FromEnd<i64>
                public init(place: FromEnd<i64>) => self.place = place
            func at(x: FromEnd<i64>) -> () => ()
            func atRef(x: ref/FromEnd<i64>) -> () => ()
            func atPair(x: (FromEnd<i64>, i32)) -> () => ()
            func atOption(x: Option<FromEnd<i64>>) -> () => ()
            func atEnd<E>(x: Range<i64, E>, y: E) -> ()
                E is Position
                ()
            func atOffset<T>(x: FromEnd<T>, y: T) -> ()
                T is PrimitiveInteger
                ()
            func beside(x: FromEnd<i64>) -> () => ()
            func beside(x: Range<i64, i64>) -> () => ()
            func g(c: bool, small: i32, n: i64, typed: FromEnd<i64>) -> FromEnd<i64>
                var place = typed

            """;
        string[] uses =
        [
            "let k: FromEnd<i64> = #", "let k: ref/FromEnd<i64> = #", "place = #", "at(#)", "atRef(#)", "atPair((#, 1))", "atOption(.Some(#))", "atEnd(1..#, typed)",
            "atOffset(#, n)", "beside(#)", "Holder.init(#)", "let k: [2 of FromEnd<i64>] = [#, typed]", "let k: [2 of FromEnd<i64>] = [2 of #]",
            "let k = [typed, #]", "let k = typed == (#)", "let k: Range<i64, FromEnd<i64>> = 2..#", "at(if c => # else => typed)", "let k = if c => typed else => #",
        ];
        foreach (var use in uses)
        {
            Assert.Empty(Records(use.Replace("#", "^" + operand) + "\n    return typed", Header));
            Assert.NotEmpty(Records(use.Replace("#", "^" + misfit) + "\n    return typed", Header));
        }

        Assert.Empty(Records("return ^" + operand, Header));
        Assert.NotEmpty(Records("return ^" + misfit, Header));
    }

    // SPEC 12.3.1, 4.6.1: a Type that is no `FromEnd<T>` gives the operand nothing, a value has to fit the T, and where no Type reaches it the
    // operand has its own by its literals' defaults. As a nested call at `T`, a position that waits ranks no overload (SPEC 10.4 step 2).
    [Theory]
    [InlineData("let k: FromEnd<u8> = ^make(200)")]
    [InlineData("let k: FromEnd<u8> = ^make(300)", "NoApplicableOverload_Kd make(300)")]
    [InlineData("let k: i64 = ^make(1)", "TypeMismatch_Kd ^make(1)")]
    [InlineData("let k: Range<i64, i64> = ^make(1)", "TypeMismatch_Kd ^make(1)")]
    [InlineData("let k: FromEnd<i64> = ^small", "TypeMismatch_Kd small")]
    [InlineData("let k: FromEnd<i64> = ^(nope, 2)", "UnresolvedBinding_Kd nope")]
    [InlineData("let k = ^make(1)\n    let t: FromEnd<i32> = k")]
    [InlineData("let k = ^(if c => 1 else => 2)\n    let t: FromEnd<i32> = k")]
    [InlineData("let k = n..^make(1)\n    let t: Range<i64, FromEnd<i32>> = k")]
    [InlineData("let k: FromEnd<i32> = spread(^make(1))")]
    [InlineData("let k = ^parse(\"5\")", "UnboundTypeArgument_Kd parse(\"5\")")]
    [InlineData("let k = values[^make(1)]")]
    [InlineData("let k = values[^make(2)..^make(1)]")]
    [InlineData("choice(^make(1))", "AmbiguousBinding_Kd choice(^make(1))")]
    [InlineData("choice(^make(300))")]
    [InlineData("either(^make(1))", "AmbiguousBinding_Kd either(^make(1))")]
    [InlineData("either(if c => ^make(1) else => ^2)", "AmbiguousBinding_Kd either(if c => ^make(1) else => ^2)")]
    public void AFromEndPositionWithoutATypeOrWithAnotherOne(string statement, params string[] records)
    {
        const string Header = """
            func spread<T>(x: FromEnd<T>) -> FromEnd<T>
                T is PrimitiveInteger
                return x
            func choice(x: FromEnd<i64>) -> () => ()
            func choice(x: FromEnd<u8>) -> () => ()
            func either(x: FromEnd<i64>) -> () => ()
            func either<T>(x: T) -> () => ()
            func g(c: bool, n: i64, small: i32, values: ref/Array<i32>)

            """;
        Assert.Equal(records, Records(statement, Header));
    }

    // SPEC 4.6.2, 10.5.1, 12.3.1, 14.9.2 step 1: a range of a typed boundary and a literal-only one that is a source of its call's argument
    // is checked there as the direct argument is, each boundary at its S or E of the parameter Type: the literal takes `u8` beside an `i64`.
    // Where no call reads it, the range has its own Type, its literal's from the other boundary, and keeps it.
    [Theory]
    [InlineData("at(#)")]
    [InlineData("atRef(#)")]
    [InlineData("atPair((#, 1))")]
    [InlineData("atArray([#, typed])")]
    [InlineData("atOption(.Some(#))")]
    [InlineData("atEnd(#, b)")]
    [InlineData("beside(#)")]
    public void AMixedRangeInAJoinIsCheckedAsTheDirectArgument(string use)
    {
        const string Header = """
            func at(x: Range<i64, u8>) -> () => ()
            func atRef(x: ref/Range<i64, u8>) -> () => ()
            func atPair(x: (Range<i64, u8>, i32)) -> () => ()
            func atArray(x: Array<Range<i64, u8>>) -> () => ()
            func atOption(x: Option<Range<i64, u8>>) -> () => ()
            func atEnd<E>(x: Range<i64, E>, y: E) -> ()
                E is Position
                ()
            func beside(x: Range<i64, u8>) -> () => ()
            func beside(x: Range<i64, u16>, y: i32) -> () => ()
            func g(c: bool, n: i64, b: u8, typed: Range<i64, u8>)

            """;
        foreach (var value in new[] { "@", "if c => @ else => @", "if c => @ else => typed", "if c => (if c => typed else => @) else => 0..3", "do => @", "loop => exit @" })
        {
            var argument = use.Replace("#", value);
            Assert.Empty(Records(argument.Replace("@", "n..10"), Header));
            Assert.NotEmpty(Records(argument.Replace("@", "b..10"), Header)); // The typed boundary does not fit S,
            Assert.NotEmpty(Records(argument.Replace("@", "n..300"), Header)); // nor the literal E.
        }

        Assert.Equal(["NoApplicableOverload_Kd at(k)"], Records("let k = if c => n..3 else => n..4\n    at(k)", Header));
    }

    // SPEC 10.5.1, 10.4: such a join is evidence and is ranked as the direct argument is: its literals fit both of two closed Types, so
    // neither is better; at a slot its Type is the range's own one where nothing else gives the slot a Type.
    [Theory]
    [InlineData("over(#)", "AmbiguousBinding_Kd over(#)")]
    [InlineData("overs((#, 1))", "AmbiguousBinding_Kd overs((#, 1))")]
    [InlineData("slot(#)")]
    [InlineData("slots((#, 1))")]
    [InlineData("let k: i64 = same(#, #)")]
    [InlineData("let k: Range<i64, i64> = type(#)")]
    [InlineData("let k: Range<i64, u8> = type(#)")]
    [InlineData("let k: Range<u8, u8> = type(#)", "NoApplicableOverload_Kd type(#)")]
    public void AMixedRangeInAJoinIsRankedAsTheDirectArgument(string use, params string[] records)
    {
        const string Header = """
            func over(x: Range<i64, u8>) -> () => ()
            func over(x: Range<i64, i64>) -> () => ()
            func overs(x: (Range<i64, u8>, i32)) -> () => ()
            func overs(x: (Range<i64, i64>, i32)) -> () => ()
            func slot(x: Range<i64, i64>) -> () => ()
            func slot<T>(x: T) -> () => ()
            func slots(x: (Range<i64, i64>, i32)) -> () => ()
            func slots<T>(x: (T, i32)) -> () => ()
            func same<T>(x: T, y: T) -> i64 => 0
            func type<T>(x: T) -> T => x@move
            func g(c: bool, n: i64, b: u8)

            """;
        foreach (var value in new[] { "n..10", "if c => n..10 else => n..20", "if c => 0..3 else => n..10", "do => n..10", "loop => exit n..10" })
        {
            Assert.Equal([.. records.Select(x => x.Replace("#", value))], Records(use.Replace("#", value), Header));
        }

        Assert.Equal(["NoApplicableOverload_Kd type(if c => n..10 else => b..10)"], Records("let k = type(if c => n..10 else => b..10)", Header));
    }

    // SPEC 4.6.2 rules 1 and 2, 10.1 step 4, 10.8 (the owner's O-1256 (A); DECISIONS R7-M727): a slot that takes a mixed range whole is given
    // its Type by the expected result first, as at `id((n, 10))`; where nothing gives it one, the literal-only boundary takes the other's.
    [Theory]
    [InlineData("let k: Range<i64, u8> = id(#)")]
    [InlineData("let k: (Range<i64, u8>, i64) = id((#, n))")]
    [InlineData("let k: Array<Range<i64, u8>> = id([#])")]
    [InlineData("let k: [2 of Range<i64, u8>] = id([2 of #])")]
    [InlineData("let k: Option<Range<i64, u8>> = Option.Some(#)")]
    [InlineData("var k = typed\n    k = id(#)")]
    [InlineData("let k: Range<i64, u8> = same(#, n..30)")]
    [InlineData("let k: Range<i64, u8> = same(n..30, #)")]
    public void AMixedRangeAtASlotTakesTheExpectedResultFirst(string use)
    {
        const string Header = """
            func id<T>(x: T) -> T => x@move
            func same<T>(x: T, y: T) -> T => x@move
            func g(c: bool, n: i64, b: u8, typed: Range<i64, u8>)

            """;
        foreach (var value in new[] { "@", "(@)", "if c => @ else => n..20", "do => @", "loop => exit @" })
        {
            var argument = use.Replace("#", value);
            Assert.Empty(Records(argument.Replace("@", "n..10"), Header));
            Assert.NotEmpty(Records(argument.Replace("@", "b..10"), Header)); // The typed boundary does not fit S,
            Assert.NotEmpty(Records(argument.Replace("@", "n..300"), Header)); // nor the literal E.
            Assert.Empty(Records($"let k = id({value.Replace("@", "n..10")})\n    let t: Range<i64, i64> = k", Header));
        }
    }

    // SPEC 10.5.1, 14.9.2 step 3: at an open position, or where nothing gives it a Type, such a range takes its own by its literals'
    // defaults; it is no whole of places (SPEC 4.3.1), so two sources give no Type that neither has.
    [Theory]
    [InlineData("spread(make(1)..3)")]
    [InlineData("spread(make(1)..)")]
    [InlineData("spread(make(1)..make(3))")]
    [InlineData("spread(if c => make(1)..3 else => 2..make(4))")]
    [InlineData("spread(if c => parse(\"5\")..3 else => 1..2)")]
    [InlineData("spread(if c => make(1)..3 else => n..n)")]
    [InlineData("let k: Range<i32, i32> = make(make(1)..3)")]
    [InlineData("let k = if c => make(1)..3 else => 2..make(4)\n    let t: Range<i32, i32> = k")]
    [InlineData("let k = if c => make(1)..n else => make(2)..4\n    let t: Range<i32, i64> = k")]
    [InlineData("spread(parse(\"5\")..3)", "UnboundTypeArgument_Kd parse(\"5\")")]
    [InlineData("let k = parse(\"5\")..3", "UnboundTypeArgument_Kd parse(\"5\")")]
    [InlineData("let k = if c => make(1)..n else => n..make(2)", "TypeMismatch_Kd if c => make(1)..n else => n..make(2)")]
    [InlineData("choice(make(1)..3)", "AmbiguousBinding_Kd choice(make(1)..3)")]
    [InlineData("choice(if c => make(1)..3 else => make(2)..make(4))", "AmbiguousBinding_Kd choice(if c => make(1)..3 else => make(2)..make(4))")]
    [InlineData("choice(if c => make(1)..3 else => make(2)..4)", "AmbiguousBinding_Kd choice(if c => make(1)..3 else => make(2)..4)")] // Each source fits both: a join answers as each direct argument does.
    [InlineData("choice(if c => make(1)..n else => make(2)..make(4))")]
    [InlineData("either(make(1)..3)", "AmbiguousBinding_Kd either(make(1)..3)")] // SPEC 10.4 step 2: a waiting argument ranks no candidate.
    [InlineData("either(if c => make(1)..3 else => 0..3)", "AmbiguousBinding_Kd either(if c => make(1)..3 else => 0..3)")]
    [InlineData("choice(make(1)..=3)", "NoApplicableOverload_Kd choice(make(1)..=3)")]
    [InlineData("choice(make(1)..)", "NoApplicableOverload_Kd choice(make(1)..)")]
    [InlineData("choice(if c => nope(5)..make(1) else => make(2)..n)", "UnresolvedBinding_Kd nope")]
    public void ARangeThatWaitsTakesItsOwnTypeWhereNothingGivesOne(string statement, params string[] records)
    {
        const string Overloads = """
            func spread<S, E>(x: Range<S, E>) -> ()
                S is Position
                E is Position
                ()
            func choice(x: Range<i32, i32>) -> () => ()
            func choice(x: Range<i64, i64>) -> () => ()
            func either(x: Range<i64, i64>) -> () => ()
            func either<T>(x: T) -> () => ()
            func g(c: bool, n: i64)

            """;
        Assert.Equal(records, Records(statement, Overloads));
    }

    // Nested operations over operands without a Type take linear work in their number, on either side.
    [Theory]
    [InlineData("make(1)")]
    [InlineData("first([5])")]
    [InlineData("wrap(5)")]
    [InlineData("(if c => make(1) else => 2)")]
    [InlineData("(-first([5]))")]
    public void NestedOperationsBindInLinearWork(string operand)
    {
        foreach (var left in new[] { false, true })
        {
            var work = new[] { 10, 20, 40 }.Select(count =>
            {
                var nested = Enumerable.Range(0, count).Aggregate("1", (inner, _) => left ? $"({inner} + {operand})" : $"({operand} + {inner})");
                var compilation = CompilationTestHelper.Parse(Declarations + "    let k = " + nested + "\npublic func main() => ()\n");
                compilation.Binding.MeasureCallInference = true;
                compilation.Bind();
                Assert.Empty(CompilationTestHelper.BindingErrors(compilation));
                var metrics = compilation.Binding.InferenceMetrics;
                return metrics.Mappings + metrics.CandidateChecks + metrics.Queries;
            }).ToArray();
            Assert.True(work[0] > 0 && work[2] - work[1] <= 2.2 * (work[1] - work[0]), $"{operand} left {left}: {string.Join(' ', work)}");
        }
    }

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

    // SPEC 10.8 Semantics, 10.5.1, 10.2.1 (PLAN G3910): `n@ref` of a literal, or of a selection, `do` or `loop` of literals, has no Type of its
    // own: it is checked at each position's `ref/T` as the literal is at T, whatever gives T, and takes its default after selection.
    [Theory]
    [InlineData("5@ref")]
    [InlineData("(1 + 2)@ref")]
    [InlineData("(-1)@ref")]
    [InlineData("(1 << 3)@ref")]
    [InlineData("(if c => 1 else => 2)@ref")]
    [InlineData("(if c => 1 else => stop())@ref")]
    [InlineData("(do => (do => 1))@ref")]
    public void AWrittenBorrowOfALiteralTakesItsPositionsType(string borrow)
    {
        foreach (var statement in new[]
        {
            $"let k: ref/i64 = {borrow}", $"takeRef({borrow})", $"takeRef(back({borrow}))", $"let k = beside({borrow}, n)", $"let k = both({borrow}, r)", $"let k = both(r, {borrow})",
            $"let k: i64 = one({borrow})", $"let k = one<i64>({borrow})", $"let k = tupled(({borrow}, 1))", $"let k = held(.Some({borrow}))", $"let k = held(Option.Some({borrow}))",
            $"let k = g({borrow})", $"let k = table.tryGet({borrow})", $"let k = [r, {borrow}]", $"let k: i64 = lone({borrow})", $"let k = one({borrow})\n    let t: i32 = k",
            $"let k = same({borrow}, small@ref)", $"let k = same(small@ref, {borrow})", $"let k = same({borrow}, {borrow})",
        })
        {
            Assert.Empty(Records(statement, Borrows));
        }

        Assert.Equal(["AmbiguousBinding_Kd chosen(" + borrow + ")"], Records($"let k = chosen({borrow})", Borrows));
        Assert.Equal(["NoApplicableOverload_Kd takeText(" + borrow + ")"], Records($"takeText({borrow})", Borrows));
    }

    // Its twins that are refused: a literal that does not fit, a borrow of other Semantics, an operand with a Type of its own, a Type that the
    // borrow's own value is not, and the borrow of a temporary that has ended.
    [Theory]
    [InlineData("let k = byte(300@ref)", "NoApplicableOverload_Kd byte(300@ref)")]
    [InlineData("let k = byte((if c => 1 else => 300)@ref)", "NoApplicableOverload_Kd byte((if c => 1 else => 300)@ref)")]
    [InlineData("let k = beside(5@ref, text)", "NoApplicableOverload_Kd beside(5@ref, text)")]
    [InlineData("takeRef(5@uniq)", "NoApplicableOverload_Kd takeRef(5@uniq)")]
    [InlineData("up(5@ref)", "NoApplicableOverload_Kd up(5@ref)")]
    [InlineData("takeRef((if c => small else => 1)@ref)", "NoApplicableOverload_Kd takeRef((if c => small else => 1)@ref)")]
    [InlineData("take(5@ref + 1)", "NoApplicableOverload_Kd take(5@ref + 1)")]
    [InlineData("let k = both(5@ref, 1.5@ref)", "NoApplicableOverload_Kd both(5@ref, 1.5@ref)")]
    [InlineData("let k = one(5000000000@ref)", "InvalidNumericLiteral_Kd 5000000000")]
    [InlineData("let k: ref/i64 = back(5@ref)\n    takeRef(k)", "ComparisonLoanConflict_Kd 5")]
    [InlineData("takeRef(if c => 5@ref else => r)", "ComparisonLoanConflict_Kd 5")]
    [InlineData("let k = deep(5@ref)", "NoApplicableOverload_Kd deep(5@ref)")]
    [InlineData("let k = beside(5@ref, r)", "NoApplicableOverload_Kd beside(5@ref, r)")]
    [InlineData("let k: ref/(ref/i64) = 5@ref", "TypeMismatch_Kd 5@ref")]
    [InlineData("let k: ref/(ref/i64) = (if c => 1 else => 2)@ref", "TypeMismatch_Kd (if c => 1 else => 2)@ref")]
    public void AWrittenBorrowOfALiteralIsRefused(string statement, string record)
        => Assert.Equal([record], Records(statement, Borrows));

    // The literal is stored at the Type that its position gives: each value needs more than 32 bits.
    [Fact]
    public void AWrittenBorrowOfALiteralIsReadAtItsPositionsWidth()
    {
        const string Source = """
            contract Taker
                func take(self: ref/Self, a: ref/i64) -> i64
            struct S
                Self is Taker
                public init() => ()
                public func take(self: ref/Self, a: ref/i64) -> i64 => a@follow
            func f(a: ref/i64) -> i64 => a@follow
            func up(a: uniq/i64) -> i64
                a@follow += 1
                return a@follow
            func one<T>(a: ref/T) -> T
                T is Copy
                return a@follow
            func beside<T>(b: T, a: ref/T) -> T
                T is Copy
                return a@follow
            func back<T>(a: ref/T) -> ref{a}/T => a
            func pair(q: (ref/i64, i32)) -> i64 => q.0@follow
            func some(o: Option<ref/i64>) -> i64
                match o
                    .Some(let v) => return v@follow
                    .None => return 0
            func through<T>(t: ref/T) -> i64
                T is Taker
                return t.take(5000000007@ref)
            func yes(text: string) -> bool
                Console.writeLine(text)
                return true
            func sum(a: ref/i64, b: ref/i64) -> i64 => a@follow + b@follow
            let k: i64 = 1
            let r: i64 = one(5000000001@ref)
            let g: (ref/i64) -> i64 = f
            let table: Dictionary<i64, string> = [5000000008: "found"]
            Console.writeLine("\(f(5000000000@ref)) \(r) \(up(5000000001@uniq)) \(beside(k, 5000000003@ref)) \(f(back(5000000004@ref)))")
            Console.writeLine("\(pair((5000000005@ref, 1))) \(some(.Some(5000000006@ref))) \(through(S.init())) \(g((4000000000 + 1000000008)@ref))")
            Console.writeLine("\(sum((if yes("1") => 9000000000 else => 0)@ref, (if yes("2") => 1 else => 5000000000)@ref)) \(one(5@ref))")
            match table.tryGet(5000000008@ref)
                .Some(let text) => Console.writeLine("\(text)")
                .None => Console.writeLine("none")
            """;
        ScalarEmissionTest.EmitFixture(
            "BorrowedLiteralWidth",
            Source,
            "5000000000 5000000001 5000000002 5000000003 5000000004\n5000000005 5000000006 5000000007 5000000008\n1\n2\n9000000001 5\nfound\n");
    }

    // The codes of a statement's Errors, each once.
    private static IEnumerable<string> Codes(string statement) => Records(statement).Select(static x => x.Split(' ')[0]).Distinct();

    // The Errors that a check publishes for one statement of `f`, each by its code and source text.
    private static string[] Records(string statement, string header = "")
    {
        var compilation = MinimalEmissionTest.Analyze(Declarations + (header.Length == 0 ? header : "    ()\n" + header) + "    " + statement + "\npublic func main() => ()\n");
        return [.. CompilationTestHelper.PublishedErrors(compilation).Select(static x => $"{x.Code} {x.Text}").Order(StringComparer.Ordinal)];
    }
}
