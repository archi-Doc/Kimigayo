// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

public class ComparisonContractTest
{
    private const string PairTarget = "func f<s/T>(a: s/T, b: ref/T) -> bool\n    s is ref or uniq\n    T is ";
    private const string Chain = "contract Holder\n    associate Item\nfunc f<H is Holder, T is H.Item>(a: ref/T, b: ref/T) -> ";

    [Fact]
    public void LibraryDeclarationsHaveRecognizedIdentitiesAndRefinement()
    {
        var c = MinimalEmissionTest.Analyze("()");
        Assert.True(c.Binding.Result.IsComplete, MinimalEmissionTest.Describe(c));
        var equality = c.Library.GetSymbol(KimiDeclarationId.Equatable)!;
        var ordering = c.Library.GetSymbol(KimiDeclarationId.Comparable)!;
        Assert.Equal("equals", Assert.Single(equality.Contract!.Requirements).Symbol.Name);
        Assert.Contains(equality, ordering.Contract!.Ancestors);
        Assert.Equal(2, ordering.Contract.Requirements.Count);
    }

    [Fact]
    public void GenericCallsKeepUserComparisonWitnesses()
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
            func equal<T is Equatable>(left: ref/T, right: ref/T) -> bool
                return left.equals(right)
            func order<T is Comparable>(left: ref/T, right: ref/T) -> i32
                return left.compare(right)
            let first = Key.init(2)
            let same = Key.init(2)
            let last = Key.init(5)
            require equal(first@ref, same@ref) and not equal(first@ref, last@ref) else => $abort("equality")
            require order(first@ref, last@ref) == -7 and order(last@ref, first@ref) == 9 else => $abort("order")
            require order(first@ref, same@ref) == 0 else => $abort("equal order")
            require first.value == 2 and last.value == 5 else => $abort("consumed operands")
            Console.writeLine("User comparison witnesses preserved.")
            """;
        ScalarEmissionTest.EmitFixture("ComparisonContractUserCalls", Source, "User comparison witnesses preserved.\n");
    }

    [Theory]
    [InlineData("public func equals(self: ref/Self, other: ref/Self) -> i32 => 0", "IncompatibleContractImplementation_Kd")]
    [InlineData("public func equals(self: uniq/Self, other: ref/Self) -> bool => true", "MissingContractImplementation_Kd")]
    [InlineData("private func equals(self: ref/Self, other: ref/Self) -> bool => true", "IncompatibleContractImplementation_Kd")]
    [InlineData("public func equals(self: ref/Self, other: Self) -> bool => true", "MissingContractImplementation_Kd")]
    public void IncompatibleEqualityWitnessIsRejected(string member, string diagnostic)
    {
        var c = MinimalEmissionTest.Analyze("struct Key\n    Self is Equatable\n    " + member);
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == diagnostic);
    }

    // SPEC 8.2.3, 13.4, 4.7.1 (OT2; PLAN G157 (29)): an operand is compared and indexed at the Type its own scope's premises make it
    // (Binding.OperandTerminal premises by CallableContractType, as MIR reads it), so the pair target T under `T is string` or `T is i32`
    // compares as string or i32 (t2, t3), as T does under the chain `T is H.Item`, `H.Item is f64` (nf1), and their mismatches are the
    // Language records at the premised Types (x6, x7; nb1, bool has no ordering). An index through a ref layer on a chain-premised
    // [2 of i32] is indexed as [2 of i32] (nc3; R7-C3e, before Unsupported_Kd), and on i32 is NotIndexable_Kd. Before, t2, t3, x6 and x7 were UnprovenConstraint_Kd,
    // nf1 and nb1 UnsatisfiedConstraint_Kd and nc3 NotIndexable_Kd.
    [Theory]
    [InlineData("t2", PairTarget + "string\n    return b == \"x\"\n", "")]
    [InlineData("t3", PairTarget + "i32\n    return b < 1\n", "")]
    [InlineData("x6", PairTarget + "string\n    return b == 3\n", "TypeMismatch_Kd: return b == 3")]
    [InlineData("x7", PairTarget + "i32\n    return b < \"x\"\n", "TypeMismatch_Kd: return b < \"x\"")]
    [InlineData("nf1", Chain + "bool\n    H.Item is f64\n    return a < b\n", "")]
    [InlineData("nb1", Chain + "bool\n    H.Item is bool\n    return a < b\n", "OperatorNotDefined_Kd: return a < b")]
    [InlineData("nc3", Chain + "i32\n    H.Item is [2 of i32]\n    return a[1]\n", "")]
    [InlineData("nc4", Chain + "i32\n    H.Item is i32\n    return a[1]\n", "NotIndexable_Kd: return a[1]")]
    public void AnOperandIsReadAtItsPremisedTerminal(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program + "()", records);

    // SPEC 8.2.3, 13.4 (OT2): under the chain `T is H.Item`, `H.Item is f64`, T is f64, so `==` and `!=` on NaN are the source operators'
    // (false, true), as under `T is f64`; before, the chain compared by the Contract's NaN-reflexive mapping (true, false).
    [Fact]
    public void AChainPremisedFloatComparesByItsOperators()
    {
        const string Source = """
            contract Holder
                associate Item
            struct Src
                Self is Holder
                associate Item is f64
            func rel<H is Holder, T is H.Item>(a: ref/T, b: ref/T) -> string
                H.Item is f64
                return "\(a == b) \(a != b)"
            let nan: f64 = 0.0 / 0.0
            Console.writeLine(rel<Src, f64>(nan@ref, nan@ref))
            """;
        ScalarEmissionTest.EmitFixture("ComparisonContractChainPremise", Source, "false true\n");
    }

    [Fact]
    public void ComparableRequiresItsInheritedEqualityWitness()
    {
        var c = MinimalEmissionTest.Analyze("struct Key\n    Self is Comparable\n    public func compare(self: ref/Self, other: ref/Self) -> i32 => 0");
        Assert.False(c.Binding.Result.IsComplete);
        Assert.Contains(c.Binding.Issues, x => x.Code.ToString() == "MissingContractImplementation_Kd");
    }

    // SPEC 13.4.1: Comparison.compare gives the order of two values of any Comparable Type, built-in Types and Tuples included, as their
    // operators do, in a struct's own `compare` too.
    [Fact]
    public void TheGroupsFunctionOrdersEveryComparableType()
    {
        const string Source = """
            struct Book
                Self is Comparable
                public let title: string
                public let year: i32
                public init(title: string, year: i32)
                    self.title = title@move
                    self.year = year
                public func equals(self, other: ref/Self) -> bool => self.year == other.year and self.title == other.title
                public func compare(self, other: ref/Self) -> i32
                    let byYear = Comparison.compare(self.year, other.year)
                    return if byYear == 0 => Comparison.compare(self.title, other.title) else => byYear
            require Comparison.compare(1, 2) < 0 and Comparison.compare(-1@i64, -2) > 0 and Comparison.compare(7@u8, 7) == 0 else => $abort("integers")
            require Comparison.compare("a", "b") < 0 and Comparison.compare('界', 'a') > 0 else => $abort("texts")
            require Comparison.compare((1, "b"), (1, "a")) > 0 and Comparison.compare((1, "b"), (1, "b")) == 0 else => $abort("tuples")
            var books = [Book.init("b", 2), Book.init("a", 2), Book.init("c", 1)]
            require Comparison.compare(books[0], books[1]) > 0 and Comparison.compare(books[2], books[1]) < 0 else => $abort("books")
            books.sort()
            for book in books => Console.writeLine("\(book.title) \(book.year)")
            books.sort(by: func (a, b) => Comparison.compare((a.year, b.title@ref), (b.year, a.title@ref)))
            for book in books => Console.writeLine("\(book.title) \(book.year)")
            """;
        ScalarEmissionTest.EmitFixture("ComparisonContractGroupFunction", Source, "c 1\na 2\nb 2\nc 1\nb 2\na 2\n");
    }

    // SPEC 9.5, 22.1: the function stands in its group, so a program's own `compare` is never hidden or doubled by it, whether the group is
    // opened or not; in a struct that declares `compare` the bare name is the struct's own. SPEC 13.4.1: a float is not Comparable.
    [Theory]
    [InlineData("sameOk", "alias Kimi.Comparison\nfunc compare<T is Comparable>(left: ref/T, right: ref/T) -> i32 => 10 * left.compare(right)\nrequire compare(2, 1) == 10 and Comparison.compare(2, 1) == 1 else => $abort(\"same\")\n", "")]
    [InlineData("otherOk", "alias Kimi.Comparison\nfunc compare(text: ref/string) -> bool => text == \"a\"\nrequire compare(\"a\") and Comparison.compare(1, 2) < 0 else => $abort(\"other\")\n", "")]
    [InlineData("openedOk", "alias Kimi.Comparison\nrequire compare(1, 2) < 0 else => $abort(\"opened\")\n", "")]
    [InlineData("insideBad", "alias Kimi.Comparison\nstruct Book\n    Self is Comparable\n    public let year: i32 = 1\n    public func equals(self, other: ref/Self) -> bool => self.year == other.year\n    public func compare(self, other: ref/Self) -> i32 => compare(self.year, other.year)\n_ = Book.init().year\n", "QualificationRequired_Kd: public func compare(self, other: ref/Self) -> i32 => compare(self.year, other.year)")]
    [InlineData("floatBad", "_ = Comparison.compare(1.5, 2.5)\n", "UnsatisfiedConstraint_Kd: _ = Comparison.compare(1.5, 2.5)")]
    public void TheGroupsFunctionStandsBesideAProgramsOwn(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // SPEC 13.4.1, 4.9.6, 15.6.4: the function runs the `compare` of its Type alone, so a static stays lent across a comparison of numbers
    // and not across one whose `compare` writes it.
    [Theory]
    [InlineData("numbersOk", "_ = Comparison.compare(3, 1)", "")]
    [InlineData("writerBad", "_ = Comparison.compare(Loud.init(1), Loud.init(2))", "ComparisonLoanConflict_Kd: _ = Comparison.compare(Loud.init(1), Loud.init(2))")]
    public void TheGroupsFunctionRunsTheCompareOfItsType(string form, string comparison, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, Lent + comparison + "\n_ = word.length\n", records);

    private const string Lent = "group State\n    public var word: Array<i32> = [1]\nstruct Loud\n    Self is Comparable\n    public let size: i32\n    public init(size: i32) => self.size = size\n" +
        "    public func equals(self, other: ref/Self) -> bool => self.size == other.size\n    public func compare(self, other: ref/Self) -> i32\n        State.word.clear()\n        return self.size - other.size\n" +
        "let word = State.word@ref\n";
}
