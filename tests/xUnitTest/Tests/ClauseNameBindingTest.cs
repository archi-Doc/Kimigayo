// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.3.2, 8.3.3, 8.5.2 (PLAN G3899): a short name in a Constraint is asked of the Constraints of its declaration and of those around it, in any order, without what stands
// only once the name is known. So neither the order of the clauses nor that of the declarations decides anything. Every row is checked in every order, with one answer.
public class ClauseNameBindingTest
{
    private const string Contracts = "contract Source\n    associate Item\ncontract Mid<K>\n    associate M\ncontract Own<K>\n    associate M\ncontract Other<K>\n    associate Item\ncontract Deep<K>: Source\n" +
        "contract Late<K>: Other<K>\ncontract Given<K>\n    K is Other<i32>\ncontract Shelf\n    associate Index\ncontract Keeper<K>\ncontract Marked\n";

    // Each declaration that has clauses, with the parameters T and U; its clauses stand at `#`.
    private static readonly string[] Places =
    [
        "func f<T, U>(x: ref/T, y: ref/U) -> i32\n    #\n    return 1\n",
        "struct S<T, U>\n    #\n    public init() => ()\n",
        "enum E<T, U>\n    #\n    None\n",
        "contract C<T, U>\n    #\n",
        "contract C\n    func g<T, U>(self: ref/Self, x: ref/T, y: ref/U) -> i32\n        #\n",
        "struct S<T, U>\n    public init() => ()\n    Self is Marked when #\n",
        "func outer() -> i32\n    func g<T, U>(x: ref/T, y: ref/U) -> i32\n        #\n        return 1\n    return 2\n",
    ];

    [Theory]
    [InlineData("T is Source|T is Mid<T.Item>|T is Keeper<T.M>", "clean")]
    [InlineData("T is Own<U.M>|T is Source|U is Mid<T.Item>|U is Keeper<T.M>", "clean")] // A name's supplier is another parameter's clause.
    [InlineData("T is Source|T.Item is U|U is Shelf|T.Item.Index is Marked", "clean")] // The supplier is found through an identity.
    [InlineData("T is Source|T.Item is i32|T is Mid<T.Item>|T is Mid<i32>|T.M is Marked", "clean")] // SPEC 8.6.1: two references, one by an identity.
    [InlineData("T is Source|T is Deep<T.Item>", "clean")] // Two suppliers of one associated Type.
    [InlineData("T is Source|U is Other<i32>|T is Keeper<T.Item>", "clean")]
    [InlineData("T is Source|T is Other<T.(Source).Item>|T is Keeper<T.(Source).Item>", "clean")]
    [InlineData("T is Source|T is Other<i32>|T is Keeper<T.Item>", "AmbiguousBinding_Kd@T.Item")]
    [InlineData("T is Source|U is Source|T is Late<U.Item>|T is Keeper<T.Item>", "AmbiguousBinding_Kd@T.Item")] // The second supplier has a short name itself, and is a parent.
    [InlineData("T is Mid<i32>|T is Own<T.M>", "clean")] // The Constraint that holds the name gives an M too, which does not count,
    [InlineData("T is Mid<i32>|T is Own<T.M>|T is Own<i32>", "AmbiguousBinding_Kd@T.M")] // and another one's does.
    [InlineData("T is Source|T is Late<T.Item>", "clean")] // So for what it gives by a parent,
    [InlineData("T is Source|T is Late<T.Item>|T is Other<i32>", "AmbiguousBinding_Kd@T.Item")]
    [InlineData("T is Source|T.Item is Given<T>", "clean")] // or by its argument, the name in the subject.
    [InlineData("T is Source|T.Item is Given<T>|T is Other<i32>", "AmbiguousBinding_Kd@T.Item")]
    [InlineData("T is Other<i32>|T is Source and Late<T.Item>", "AmbiguousBinding_Kd@T.Item")] // Each part of an `and` is a Constraint of its own.
    [InlineData("T is Deep<T.Item>", "UnresolvedBinding_Kd@T.Item")]
    [InlineData("T is Source|T is Mid<T.Item>|T is Late<T.M>", "clean")] // Nor does what stands only through the name, at any distance,
    [InlineData("T is Source|U is Mid<T.Item>|U is Own<U.M>|T is Late<U.(Mid<T.Item>).M>", "clean")] // with a long name too,
    [InlineData("T is Source|T is Mid<T.Item>|T is Late<T.(Mid<T.(Source).Item>).M>", "clean")]
    [InlineData("T is Source|T is Mid<T.Item>|T is Late<T.(Source).Item>", "AmbiguousBinding_Kd@T.Item")] // and what stands without it does,
    [InlineData("T is U|U is Source|T is Deep<T.Item>|T is Late<T.(Source).Item>", "AmbiguousBinding_Kd@T.Item")] // stated of another name of the Type or not.
    [InlineData("T is Source|T is Mid<T.Item>|T is Mid<i32>|T.M is Marked", "AmbiguousBinding_Kd@T.M")]
    [InlineData("T is Source|T is Keeper<T.M>", "UnresolvedBinding_Kd@T.M")]
    [InlineData("T is Source|T is Keeper<T.M>|T is Mid<T.Index>", "UnresolvedBinding_Kd@T.Index | UnresolvedBinding_Kd@T.M")]
    [InlineData("T is Source|T is Mid<U.M>|U is Own<T.M>", "UnresolvedBinding_Kd@T.M | UnresolvedBinding_Kd@U.M")] // Each supplies the other's name: no finite Type.
    public void TheOrderOfTheClausesDecidesNothing(string clauses, string records)
    {
        foreach (var place in Places)
        {
            var end = place.IndexOf('#', StringComparison.Ordinal);
            var separator = place.Contains("when #", StringComparison.Ordinal) ? ", " : place[place.LastIndexOf('\n', end)..end];
            foreach (var order in Orders(clauses.Split('|')))
            {
                Check(Contracts + place.Replace("#", string.Join(separator, order), StringComparison.Ordinal), records);
            }
        }
    }

    // A Contract's clause may stand below the declaration that reads what it supplies, and a conformance below or above the clause that its reference reads.
    [Theory]
    [InlineData("struct S<T>\n    T is Plan\n    T.Made.Index is Marked\n    public init() => ()\n|contract Plan\n    associate Made is Shelf\n")]
    [InlineData("contract C<T>\n    T is Plan\n    T.Made.Index is Marked\n|contract Plan: Base\n|contract Base\n    associate Made is Shelf\n")]
    [InlineData("contract Plan\n    #associate A is Keeper<B.M>\n    #associate B is Mid<D.Item>\n    #associate D is Source\n")]
    [InlineData("contract Plan: Source\n    #Self.Item is Mid<i32>\n    #Self.Item.M is Shelf\n    #Self.Item.M.Index is Marked\n")]
    [InlineData("struct S<T>\n    #T is Source\n    #Self is Keeper<T.Item>\n    public init() => ()\n")]
    public void TheOrderOfTheDeclarationsDecidesNothing(string declarations)
    {
        var lines = declarations.Split('\n');
        var clauses = lines.Where(static x => x.TrimStart().StartsWith('#')).ToArray();
        foreach (var order in Orders(clauses.Length == 0 ? declarations.Split('|') : clauses))
        {
            var next = 0;
            Check(Contracts + (clauses.Length == 0 ? string.Concat(order) : string.Join('\n', lines.Select(x => clauses.Contains(x) ? order[next++].Replace("#", string.Empty, StringComparison.Ordinal) : x))), "clean");
        }
    }

    // What an enclosing declaration states counts, though the Constraint that holds the name gives it too.
    [Theory]
    [InlineData("T is Deep<T.Item>|T is Late<T.(Source).Item>", "AmbiguousBinding_Kd@T.Item")]
    [InlineData("T is Deep<T.Item>|T is Mid<T.(Source).Item>", "clean")]
    public void AnEnclosingDeclarationSuppliesTheName(string clauses, string records)
    {
        foreach (var order in Orders(clauses.Split('|')))
        {
            Check(Contracts + "struct S<T>\n    T is Source\n    public init() => ()\n    public func f(self: ref/Self, x: ref/T) -> i32\n        " + string.Join("\n        ", order) + "\n        return 1\n", records);
        }
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmBindOfWaitingClausesAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Contracts + Places[1].Replace("#", "T is Late<T.M>\n    T is Keeper<T.M>\n    T is Mid<T.Item>\n    T is Source", StringComparison.Ordinal));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
    }

    private static void Check(string source, string records)
    {
        var output = DiagnosticCorpus.Check(source, "Library");
        var actual = output.Diagnostics.Select(x => $"{x.Code}@{source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}").Order(StringComparer.Ordinal);
        Assert.True((output.Diagnostics.Length == 0 ? "clean" : string.Join(" | ", actual)) == records, $"{string.Join(" | ", actual)}, not {records}:\n{source}");
    }

    private static IEnumerable<string[]> Orders(string[] items)
        => items.Length < 2 ? [items] : items.SelectMany((x, i) => Orders([.. items[..i], .. items[(i + 1)..]]).Select(rest => (string[])[x, .. rest]));
}
