// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class ComparisonOperatorTest
{
    [Fact]
    public void AUserContractNamedEquatableCannotReplaceTheKimiIdentity()
    {
        var c = MinimalEmissionTest.Analyze("""
            contract Equatable
                func equals(self: ref/Self, other: ref/Self) -> bool
            struct Key
                Self is Equatable
                public func equals(self: ref/Self, other: ref/Self) -> bool => true
            let first = Key.init()
            let second = Key.init()
            let invalid = first == second
            """);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == "UnsatisfiedConstraint_Kd");
    }

    [Fact]
    public void ForwardingAndExplicitSpecializationPreserveNaNContractEquality()
    {
        const string Source = """
            func equal<T>(left: ref/T, right: ref/T) -> bool
                T is Equatable
                return left == right
            func contractEqual<T>(left: ref/T, right: ref/T) -> bool
                T is Equatable
                return left == right
            specialize func equal<f64>(left: ref/f64, right: ref/f64) -> bool
                Console.writeLine("specialized")
                return contractEqual(left, right)
            func forward<T>(left: ref/T, right: ref/T) -> bool
                T is Equatable
                return equal<T>(left, right)
            let nan: f64 = 0.0 / 0.0
            let zero: f64 = 0.0
            require forward(nan@ref, nan@ref) else => $abort("NaN")
            require not forward(nan@ref, zero@ref) else => $abort("different")
            require not (nan == nan) else => $abort("IEEE")
            """;
        ScalarEmissionTest.EmitFixture("ComparisonOperatorSpecialization", Source, "specialized\nspecialized\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReturningDuringEitherOperandAbandonsTheComparison(bool left)
    {
        var source = $$"""
            struct Key
                Self is Equatable
                public func equals(self: ref/Self, other: ref/Self) -> bool
                    Console.writeLine("unexpected witness")
                    return true
                drop => Console.writeLine("destroyed")
            func run() -> i32
                let first = Key.init()
                defer => Console.writeLine("deferred")
                let ignored = {{(left ? "(do => return 7) == Key.init()" : "first == (do => return 7)")}}
                return 0
            require run() == 7 else => $abort("return")
            """;
        ScalarEmissionTest.EmitFixture("ComparisonOperatorReturn" + (left ? "Left" : "Right"), source, "deferred\ndestroyed\n");
    }

    [Fact]
    public void AnAbruptOperandDoesNotWaiveTheOtherOperandsContract()
    {
        var c = MinimalEmissionTest.Analyze("""
            struct Key
                public let value: i32 = 1
            func run() -> i32
                let value = Key.init()
                let invalid = (do => return 7) == value
                return 0
            """);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == "UnsatisfiedConstraint_Kd");
    }

    [Fact]
    public void OperandsEvaluateOnceAndTemporariesAreDestroyedAfterTheWitness()
    {
        const string Source = """
            struct Key
                Self is Equatable
                let first: bool
                public init(first: bool) => self.first = first
                public func equals(self: ref/Self, other: ref/Self) -> bool
                    Console.writeLine("equals")
                    return false
                drop
                    if self.first => Console.writeLine("left")
                    else => Console.writeLine("right")
            func create(label: string, first: bool) -> Key
                Console.writeLine(label)
                return Key.init(first)
            require create("left", true) != create("right", false) else => $abort("equality")
            Console.writeLine("finished")
            """;
        ScalarEmissionTest.EmitFixture("ComparisonOperatorOrder", Source, "left\nright\nequals\nright\nleft\nfinished\n");
    }

    [Fact]
    public void GenericComparisonRequiresItsContractPremise()
    {
        var c = MinimalEmissionTest.Analyze("func equal<T>(left: ref/T, right: ref/T) -> bool => left == right");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == "UnprovenConstraint_Kd");
    }

    [Fact]
    public void LeftOperandLoanRejectsMovingItDuringRightEvaluation()
    {
        var c = MinimalEmissionTest.Analyze("""
            struct Key
                Self is Equatable
                public let value: i32 = 1
                public func equals(self: ref/Self, other: ref/Self) -> bool => self.value == other.value
            func take(value: Key) -> Key => value@move
            let value = Key.init()
            let invalid = value == take(value@move)
            """);
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        Assert.False(c.Analysis.IsVerified);
        Assert.Contains(c.Problems, x => x.Code.IsLoanConflict());
    }

    [Fact]
    public void UserAndGenericOperatorsUseTheDeclaredWitness()
    {
        const string Source = """
            struct Key
                Self is Comparable
                public let value: i32
                public init(value: i32) => self.value = value
                public func equals(self: ref/Self, other: ref/Self) -> bool => self.value == other.value
                public func compare(self: ref/Self, other: ref/Self) -> i32
                    if self.value < other.value => return -7
                    if self.value > other.value => return 9
                    return 0
            func equal<T>(left: ref/T, right: ref/T) -> bool
                T is Equatable
                return left == right
            func before<T>(left: ref/T, right: ref/T) -> bool
                T is Comparable
                return left < right
            let first = Key.init(2)
            let same = Key.init(2)
            let last = Key.init(5)
            require first == same and first != last else => $abort("equality")
            require first < last and first <= same and last > first and last >= same else => $abort("ordering")
            require not (first > same) and not (first < same) else => $abort("zero")
            require equal(first@ref, same@ref) and before(first@ref, last@ref) else => $abort("generic")
            require first@ref == same@ref and first == same@ref and first@ref == same else => $abort("borrow operands")
            let nan: f64 = 0.0 / 0.0
            require equal(nan@ref, nan@ref) and not (nan == nan) else => $abort("generic NaN")
            require first.value == 2 and last.value == 5 else => $abort("moved")
            Console.writeLine("Contract operators preserved.")
            """;
        ScalarEmissionTest.EmitFixture("ComparisonUserOperators", Source, "Contract operators preserved.\n");
    }

    [Fact]
    public void SameNamedMembersDoNotSupplyAnUndeclaredConformance()
    {
        var c = MinimalEmissionTest.Analyze("""
            struct Key
                public func equals(self: ref/Self, other: ref/Self) -> bool => true
            let left = Key.init()
            let right = Key.init()
            let result = left == right
            """);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == "UnsatisfiedConstraint_Kd");
    }

    // SPEC 13.4.1, 8.6.4 (DECISIONS R7-M210): a selected requirement's call is pinned with its group, the requirement's chain at the
    // bound Contract, which no member access's row holds, and with no explicit Type argument.
    [Fact]
    public void ASelectedRequirementsGroupIsItsPins()
    {
        var c = CompilationTestHelper.BindSuccess("func less<T>(a: ref/T, b: ref/T) -> bool\n    T is Comparable\n    return a < b\n");
        var call = c.Binding.Semantics.BoundNodes.OfType<InvocationKoto>().Single(static x => HirTables.CallStorage(x)?.Pin?.Requirements is not null);
        Assert.Null(call.Method); // A pinned call has no callee, so no RequirementGroups row can hold its group (DECISIONS R7-M210).
        var group = CompilationTestHelper.PinnedRequirements(call);
        Assert.NotNull(group);
        Assert.Same(HirTables.CallStorage(call)!.Pin!.Value.Symbol, group.Members[0]);
        Assert.Equal(group.Members.Count, group.Contracts.Count);
        Assert.Equal(string.Empty, CompilationTestHelper.PinnedTypes(call));
    }

    // SPEC 13.4: an operand with no Type of its own is checked against the other operand's terminal Type, Origins aside, on whichever side
    // it stands.
    [Theory]
    [InlineData(".Ready", "status")]
    [InlineData(".Ready", "statusRef")]
    [InlineData(".Level(1)", "status")]
    [InlineData("null", "pointer")]
    [InlineData("parse(\"5\")", "n")]
    [InlineData("make(1)", "n")]
    [InlineData("make(.Ready)", "status")]
    [InlineData("(if c => 1 else => 2)", "n")]
    [InlineData("(if c => .Ready else => .Level(2))", "status")]
    [InlineData("(if c => parse(\"5\") else => parse(\"6\"))", "n")]
    [InlineData("(if c => (return true) else => 1)", "n")]
    [InlineData("(do => 1)", "n")]
    [InlineData("(loop => exit 1)", "n")]
    [InlineData("(1, 2)", "pair")]
    [InlineData("(parse(\"5\"), n)", "pair")]
    [InlineData("(r, r)", "pair")]
    [InlineData("(if c => (1, 2) else => pair)", "pair")]
    public void AnOperandWithoutATypeOfItsOwnTakesTheOthersOnEitherSide(string operand, string typed)
    {
        Assert.Empty(ComparisonRecords($"{operand} == {typed}"));
        Assert.Empty(ComparisonRecords($"{typed} != {operand}"));
    }

    // SPEC 13.4, 14.9.2: a left operand that is a selection one of whose sources has a Type (`rs`) has that Type itself (`ref/string`),
    // which the comparison reads as any other reference: it is not checked against the right one's.
    [Fact]
    public void ASelectionWithATypedSourceHasATypeOfItsOwn()
        => Assert.Empty(ComparisonRecords("(if c => later() else => rs) == s"));

    // SPEC 13.4, 14.9.2 step 3: two operands without a Type of their own take the one two sources of a selection would: a default, a
    // literal's or that of a literal inside a call, reaches the operand without one.
    [Theory]
    [InlineData("parse(\"5\")", "1")]
    [InlineData("make(1)", "parse(\"5\")")]
    [InlineData("make(1)", "1")]
    [InlineData("make(1)", "make(2)")]
    [InlineData("(1, parse(\"5\"))", "(parse(\"6\"), 2)")]
    [InlineData("(if c => make(1) else => parse(\"5\"))", "parse(\"6\")")]
    public void TwoOperandsWithoutATypeOfTheirOwnTakeOneTogether(string left, string right)
    {
        Assert.Empty(ComparisonRecords($"{left} == {right}"));
        Assert.Empty(ComparisonRecords($"{right} == {left}"));
    }

    // Neither operand gives a Type, or the one given does not fit; each operand records once, and the same from either side.
    [Theory]
    [InlineData(".Ready", ".Ready", "UnresolvedBinding_Kd .Ready", "UnresolvedBinding_Kd .Ready")]
    [InlineData("null", "null", "UnresolvedBinding_Kd null", "UnresolvedBinding_Kd null")]
    [InlineData("parse(\"5\")", "parse(\"5\")", "UnboundTypeArgument_Kd parse(\"5\")", "UnboundTypeArgument_Kd parse(\"5\")")]
    [InlineData(".Missing", "status", "UnresolvedBinding_Kd .Missing")]
    [InlineData("(1, true)", "pair", "TypeMismatch_Kd (1, true)")]
    [InlineData("(1, 2, 3)", "pair", "TypeMismatch_Kd (1, 2, 3)")]
    [InlineData("(1, 2)", "n", "TypeMismatch_Kd (1, 2)")]
    [InlineData("(if c => 1 else => .Ready)", "n", "UnresolvedBinding_Kd .Ready")]
    [InlineData(".Ready", "plain", "UnresolvedBinding_Kd .Ready", "UnsatisfiedConstraint_Kd comparison")]
    public void AnOperandThatTheOtherDoesNotTypeIsAnError(string operand, string other, params string[] records)
    {
        Assert.Equal(records, ComparisonRecords($"{operand} == {other}"));
        Assert.Equal(records, ComparisonRecords($"{other} == {operand}"));
    }

    // SPEC 13.4: the left operand is evaluated before the right one also where the right one gives it its Type.
    [Fact]
    public void AnOperandTypedFromTheRightIsEvaluatedFirst()
    {
        const string Source = """
            enum Status
                Self is Equatable
                Ready
                Level(i64)
                public func equals(self: ref/Self, other: ref/Self) -> bool
                    Console.writeLine("equals")
                    return true
            func say<T>(text: string, value: T) -> T
                Console.writeLine(text)
                return value@move
            func number(text: string) -> i64
                Console.writeLine(text)
                return 5
            let first = .Level(say("1", 1)) == say("2", Status.Ready)
            let second = say("3", 5) == number("4")
            let pair: (i64, i64) = (5, 6)
            let third = (say("5", 5), say("6", 6)) == pair
            let fourth = (if first => say("7", 5) else => 0) == number("8")
            if first and second and third and fourth => Console.writeLine("ok")
            """;
        ScalarEmissionTest.EmitFixture("ComparisonOperatorTypedFromTheRight", Source, "1\n2\nequals\n3\n4\n5\n6\n7\n8\nok\n");
    }

    // The Errors of one comparison in a function whose parameters give the operands' Types, each by its code and source text.
    private static string[] ComparisonRecords(string comparison)
    {
        var compilation = CompilationTestHelper.Parse($$"""
            enum Status
                Self is Equatable
                Ready
                Level(i64)
                public func equals(self: ref/Self, other: ref/Self) -> bool => true
            struct Plain
                public init() => ()
            func parse<T>(text: string) -> T => $abort("later")
            func make<T>(value: T) -> T => value@move
            func later<T>() -> ref/T during static => $abort("later")
            func f(n: i64, r: ref/i64, status: Status, statusRef: ref/Status, plain: Plain, pointer: raw/u8, pair: (i64, i64), c: bool, s: string, rs: ref/string) -> bool
                return {{comparison}}
            """);
        compilation.Bind();
        return [.. CompilationTestHelper.BindingErrors(compilation).Select(x => $"{x.Code} {(x.Text == comparison ? "comparison" : x.Text)}").Order(StringComparer.Ordinal)];
    }
}
