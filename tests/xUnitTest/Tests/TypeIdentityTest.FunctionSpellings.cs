// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Xunit;

namespace XunitTest;

// SPEC 8.2.3 (Common Function Type), 15.3.4: a Function Type quantifies the Origins of its inputs' borrows, so each writing of one Type names Origins of
// its own, and all of them are one Type to a scope's premises: what is said of a Type over the one spelling is said of it over every other.
public partial class TypeIdentityTest
{
    private const string FunctionSpellings = "contract W<A>\n    associate I\ncontract W2<A>\n    associate J is W<A>\ncontract K<A>\n    associate L\ncontract Flag\nfunc need<Y>(y: ref/Y) -> i32\n    Y is Flag\n    return 0\n";

    // Each valid program (-v) names the Type by a second spelling of `one`, its invalid twin (-i) by another Type or with the premise gone that makes the
    // two one: another component, a free Origin where the first quantifies one, a result's Origin, a nested Function Type, a closed one, a Type equal by a
    // premise on either side, Origins proven equal, and the target of a pair layer that admits `owner` alone.
    public static TheoryData<string, string, string> FunctionSpellingRows()
    {
        const string Unproven = "UnprovenConstraint_Kd: return need(u)";
        var rows = new TheoryData<string, string, string>();
        foreach (var (row, types, one, valid, invalid, more, twin) in new[]
        {
            ("component", "A, B", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "(ref/i32, B) -> i32", string.Empty, string.Empty),
            ("free", "A, B", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "(ref{a}/i32, A) -> i32", string.Empty, string.Empty),
            ("result", "A, B", "(ref/i32, ref/i32) -> ref/i32", "(ref/i32, ref/i32) -> ref/i32", "(ref/i32, ref/i32) -> ref{static}/i32", string.Empty, string.Empty),
            ("nested", "A, B", "((ref/A) -> i32) -> i32", "((ref/A) -> i32) -> i32", "((ref/B) -> i32) -> i32", string.Empty, string.Empty),
            ("closed", "A, B", "(ref/i32) -> i32", "(ref/i32) -> i32", "(uniq/i32) -> i32", string.Empty, string.Empty),
            ("replaced", "A, B", "(ref/i32, A) -> i32", "(ref/i32, B) -> i32", "(ref/i32, B) -> i32", "\n    A is B", string.Empty),
            ("turned", "A, B", "(ref/i32, B) -> i32", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "\n    A is B", string.Empty),
            ("equal", "A, B", "(ref/i32, ref{a}/A) -> i32", "(ref/i32, ref{b}/A) -> i32", "(ref/i32, ref{b}/A) -> i32", "\n    a outlives b\n    b outlives a", "\n    a outlives b"),
            ("target", "A, B, s/X", "(ref/i32, s/X) -> i32", "(ref/i32, X) -> i32", "(ref/i32, ref/X) -> i32", "\n    s is owner", "\n    s is owner"),
        })
        {
            rows.Add(row + "-v", FunctionSpellingUse(types, one, valid, more), string.Empty);
            rows.Add(row + "-i", FunctionSpellingUse(types, one, invalid, twin), Unproven);
        }

        // The premise is a Contract's clause, whose Type no premise writes: the key of the asked one finds it.
        foreach (var (row, one, valid, invalid, more) in new[]
        {
            ("supplied", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "(ref/i32, B) -> i32", string.Empty),
            ("supplied-closed", "(ref/i32) -> i32", "(ref/i32) -> i32", "(uniq/i32) -> i32", string.Empty),
            ("supplied-turned", "(ref/i32, B) -> i32", "(ref/i32, A) -> i32", "(ref/i32, A) -> i32", "\n    A is B"),
        })
        {
            rows.Add(row + "-v", Supplied(one, valid, more), string.Empty);
            rows.Add(row + "-i", Supplied(one, invalid, string.Empty), Unproven);
        }

        // Two Function Types of one erased form say nothing of each other, whichever stands first, and one Type is not both.
        const string Beside = "func f<T, A, U>(i: i32) -> i32\n    ";
        const string Free = "(ref/i32, ref{static}/i32) -> i32";
        const string Quantified = "(ref/i32, ref/i32) -> i32";
        rows.Add("beside-v", $"{FunctionSpellings}{Beside}T is {Quantified}\n    U is {Free}\n    return 0\npublic func main() => ()\n", string.Empty);
        rows.Add("beside-i", $"{FunctionSpellings}{Beside}T is {Quantified}\n    T is {Free}\n    return 0\npublic func main() => ()\n", $"InvalidConstraint_Kd: T is {Free}");

        // `associate J is W<A>` holds of a Type that a premise over another spelling gives J.
        const string Closed = "(ref/i32) -> i32";
        const string Conforming = $"struct S\n    Self is W<{Closed}>\n    associate W<{Closed}>.I is i32\n    public init() => ()\n";
        const string Bound = $"func f<T>(i: i32) -> i32\n    T is W2<{Closed}>\n    T.(W2<{Closed}>).J is S\n    return 0\npublic func main() => ()\n";
        rows.Add("bound-v", $"{FunctionSpellings}{Conforming}{Bound}", string.Empty);
        rows.Add("bound-i", $"{FunctionSpellings}struct S\n    public init() => ()\n{Bound}", "InvalidConstraint_Kd: func f<T>(i: i32) -> i32");
        return rows;

        static string Supplied(string one, string asked, string more)
            => $"{FunctionSpellings}contract Q<A>: W<A>\n    Self.(W<A>).I is Flag\nfunc f<T, A, B>(u: ref/T.(W<{asked}>).I) -> i32\n    T is Q<{one}>\n    T is W<{asked}>{more}\n    return need(u)\npublic func main() => ()\n";
    }

    [Theory]
    [MemberData(nameof(FunctionSpellingRows))]
    public void TheSpellingsOfAFunctionTypeAreOneType(string row, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, program, records);

    // The table that joins the spellings is rebuilt by each Bind, warm ones included: it allocates nothing.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmRebindOverTheSpellingsOfAFunctionTypeAllocatesNothing()
    {
        var c = CompilationTestHelper.BindSuccess(FunctionSpellingUse("A, B", "((ref/A) -> i32, ref/i32) -> i32", "((ref/B) -> i32, ref/i32) -> i32", "\n    A is B"));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // `f` reads U, to which the premise over `one` makes the projection over `asked` equal, as the Type of its value.
    private static string FunctionSpellingUse(string types, string one, string asked, string more)
        => $"{FunctionSpellings}func f<T, {types}, U>(p: ref{{origin a}}/i32, q: ref{{origin b}}/i32, u: ref/T.(W2<{asked}>).J) -> i32\n    T is W2<{asked}>\n    T is W2<{one}>\n    T.(W2<{one}>).J is U\n    U is Flag{more}\n    return need(u)\npublic func main() => ()\n";
}
