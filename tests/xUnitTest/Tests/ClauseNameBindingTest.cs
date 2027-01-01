// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// SPEC 8.3.2, 8.3.3, 8.4.3, 8.5.2 (PLAN G3899, G3016, G3254; DECISIONS Q173): a short name in a list (the Constraints of a declaration, the parents of a Contract) has one supplier
// among those that stand without it: every member that writes the name is left out, with what rests on it, and the declarations around it count as always. So neither the order
// of the list nor that of the declarations decides anything. Every row is checked in every order, with one answer.
public class ClauseNameBindingTest
{
    private const string Contracts = "contract Source\n    associate Item\ncontract Mid<K>\n    associate M\ncontract Own<K>\n    associate M\ncontract Other<K>\n    associate Item\ncontract Deep<K>: Source\n" +
        "contract Late<K>: Other<K>\ncontract Table<K, V>: Other<V>\ncontract Given<K is Other<i32>>\ncontract Feed<A is Other<B>, B>\ncontract Shelf\n    associate Index\ncontract Keeper<K>\ncontract Marked\ncontract Viewer\n    associate View{origin a}\n";

    // Each declaration that has clauses, with the parameters T and U; the clauses that are not about these slots stand at `#` (Declare).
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
    [InlineData("T is Mid<T.Item>|T is Other<T.M>", "UnresolvedBinding_Kd@T.Item | UnresolvedBinding_Kd@T.M")] // The same of one Type,
    [InlineData("T is Source|T is Mid<T.Item>|T is Other<T.M>", "clean")] // and beside what gives one of the names.
    [InlineData("T is Other<i32>|T is Table<T.Item, bool>|T is Keeper<T.Item>", "clean")] // A Constraint that writes the name counts for no other one that writes it,
    [InlineData("T is Other<i32>|T is Table<T.Item, bool>|T is Other<bool>|T is Keeper<T.Item>", "AmbiguousBinding_Kd@T.Item | AmbiguousBinding_Kd@T.Item")]
    [InlineData("T is Other<i32>|T is Table<T.(Other<i32>).Item, bool>|T is Keeper<T.Item>", "AmbiguousBinding_Kd@T.Item")] // and one with the long name does.
    [InlineData("T is Other<i32>|T is Table<(i32, (T.Item, i32)), bool>|T is Keeper<T.Item>", "clean")] // At any depth,
    [InlineData("T is Table<Option<T.Item>, bool>", "UnresolvedBinding_Kd@T.Item")]
    [InlineData("T is Table<T.Item, i32>|T is Table<(T.Item, i32), i32>", "UnresolvedBinding_Kd@T.Item | UnresolvedBinding_Kd@T.Item")] // for each that writes it,
    [InlineData("T is Table<T.Item, i32>|T is Table<(T.Item, i32), i32>|T is Other<i32>", "clean")] // though it gives what another one gives too,
    [InlineData("T is U|T is Other<i32>|T is Table<U.Item, bool>|T is Keeper<T.Item>", "clean")] // and by any name of the Type,
    [InlineData("U is Other<i32>|T is Other<i32>|T is Table<U.Item, bool>|T is Keeper<T.Item>", "AmbiguousBinding_Kd@T.Item")] // but not by another Type's.
    [InlineData("T is Other<i32>|T.Item is Table<T.Item, i32>|T is Table<T.Item, bool>", "clean")]
    [InlineData("T is Other<i32>|T is (Table<T.Item, bool> or Marked)|T is Keeper<T.Item>", "clean")]
    [InlineData("T is Table<T.(Other<i32>).Item, i32>|T is Keeper<T.Item>", "clean")] // A long name's supplier may be its own Constraint,
    [InlineData("T is U|T is Table<U.(Other<i32>).Item, i32>|T is Table<T.Item, bool>|T is Keeper<T.Item>", "clean")] // by any name of the Type,
    [InlineData("T is Table<T.(Other<i32>).Item, i32>|T is Table<T.Item, bool>", "clean")]
    [InlineData("T is Table<T.(Other<i32>).Item, i32>|T is Other<bool>|T is Keeper<T.Item>", "AmbiguousBinding_Kd@T.Item")] // which counts for a short one.
    [InlineData("T is Table<T.(Other<i32>).Item, bool>|T is Table<T.Item, i32>", "UnprovenConstraint_Kd@T.(Other<i32>).Item | UnresolvedBinding_Kd@T.Item")] // A supplier whose own long name only the holder gives is none,
    [InlineData("T is Mid<i32>|T is Table<T.(Other<i32>).Item, bool>|T is Table<T.Item, i32>|T is Other<T.M>", "clean")] // and the one that is left is the name's.
    [InlineData("T is Table<T.(Other<bool>).Item, i32>|T is Table<T.(Other<i32>).Item, bool>|T is Keeper<T.Item>", "UnresolvedBinding_Kd@T.Item")] // Two that only give each other's evidence.
    [InlineData("T is Mid<i32>|T is Own<T.M>|T is Own<T.(Mid<i32>).M>", "AmbiguousBinding_Kd@T.M")] // One requirement written twice counts by its long name,
    [InlineData("T is Table<T.(Other<i32>).Item, i32>|T is Keeper<T.Item>|T is Table<T.Item, i32>", "clean")] // for every name.
    [InlineData("T is Viewer|T.View{static} is Other<i32>|T.View{static} is Table<T.View{static}.Item, bool>|T is Keeper<T.View{static}.Item>", "clean")] // A family's application.
    [InlineData("T is Source|T.Item is U|U is Other<i32>|T.Item is Table<U.Item, bool>|T.Item is Keeper<T.Item.Item>", "clean")] // An identity says that Table writes the name.
    [InlineData("T is Source|T is Feed<T, T.Item>", "clean")] // What a member supplies by a clause of its Contract counts as the member does,
    [InlineData("T is Source|T is Feed<T, T.Item>|T is Keeper<T.Item>", "clean")]
    [InlineData("T is Source|T is Feed<T, i32>|T is Keeper<T.Item>", "AmbiguousBinding_Kd@T.Item")] // a parent's too.
    [InlineData("T is Source|T is Feed<T, T.Item>|T is Feed<T, i32>", "AmbiguousBinding_Kd@T.Item")]
    public void TheOrderOfTheClausesDecidesNothing(string clauses, string records)
    {
        // What `T is C` states of a Type parameter, a Contract's parent C states of Self.
        if (clauses.Split('|') is var stated && stated.All(static x => x.StartsWith("T is ", StringComparison.Ordinal) && !x.Contains('U') && !x.Contains(" and ") && !x.Contains(" or ")))
        {
            foreach (var order in Orders([.. stated.Select(static x => Regex.Replace(x["T is ".Length..], @"\bT\b", "Self"))]))
            {
                Check($"{Contracts}contract C: {string.Join(", ", order)}\n", records.Replace("@T.", "@Self.", StringComparison.Ordinal));
            }
        }

        // SPEC 8.8.1: a condition holds no `or`.
        foreach (var place in Places.Where(x => !clauses.Contains(" or ") || !x.Contains("when #")))
        {
            foreach (var declaration in Orders(clauses.Split('|')).Select(x => Declare(place, x)).Distinct())
            {
                Check(Contracts + declaration, records);
            }
        }
    }

    // SPEC 8.3.2, 15.4.3: the lookup of a nested Type in an open list supplies what the Contracts of the clauses before it say, here `s is ref` of Lends, and the callback's
    // result default behind it reads that. In the other orders of the clauses the default is a limit (PLAN G4382).
    [Fact]
    public void ANestedTypeInAnOpenListSuppliesThePairOfTheCallbackBehindIt()
        => Assert.Empty(DiagnosticCorpus.Check(
            "contract Step<C>\n    func next(self: ref/Self, c: uniq/C) -> i32\nstruct Rows<V>\n    public var first: V\n    public init(first: V) => self.first = first@move\n    public struct Cursor\n" +
            "        public var at: i32\n        public init(at: i32) => self.at = at\ncontract Lends<r/V>\n    r is ref\n    func top(self: ref/Self) -> r/V\n" +
            "func visit<B is Lends<s/N>, W is Step<Rows<i32>.Cursor>, F is Callable<(s/N, i32) -> ref/i32>, s/N>(deck: ref/B, pick: F, last: s/N) -> i32\n" +
            "    return pick(deck.top(), 1)@follow + pick(last, 2)@follow\n",
            "Library").Diagnostics);

    // SPEC 8.2.3, 8.5.2, 15.6.5 (PLAN G3441): a name asked in an open list reads whether the Origins of two Types that the list makes one agree, and so what the pairs of the
    // declaration give, as far as the clauses say it so far. It was an internal error.
    [Theory]
    [InlineData("s is ref|T.Item is s{static}/N|T.Item is ref{static}/U|U is Keeper<T.Item>", "")]
    [InlineData("s is ref|T.Item is s/N|T.Item is ref{static}/U|U is Keeper<T.Item>", "UnprovenConstraint_Kd")] // The pair's own Origin is not given equal to `static`.
    [InlineData("s is ref or owner|T.Item is s/N|T.Item is s{static}/U|U is Keeper<T.Item>", "UnprovenConstraint_Kd")]
    [InlineData("x outlives static|T.Item is ref{x}/V|T.Item is ref{static}/U|U is Keeper<T.Item>", "")]
    public void AListOfADeclarationWithAPairHasOneAnswer(string clauses, string code)
    {
        foreach (var place in Places.Where(x => (!clauses.Contains(" or ") || !x.Contains("when #")) && (!clauses.Contains("x outlives") || x.Contains("x: ref/T"))))
        {
            var (when, end) = (place.Contains("when #", StringComparison.Ordinal), place.IndexOf('#', StringComparison.Ordinal));
            var (asked, separator) = ("U is Keeper<T.Item>", when ? ", " : place[place.LastIndexOf('\n', end)..end]);
            var text = place.Replace("<T, U>", $"<T is Source, {(when ? "U" : asked)}, s/N, V is Keeper<s/N>>", StringComparison.Ordinal);
            foreach (var order in Orders([.. clauses.Split('|').Where(x => when || x != asked)]))
            {
                var source = Contracts + text.Replace("#", string.Join(separator, order), StringComparison.Ordinal);
                Assert.True(string.Join(" | ", DiagnosticCorpus.Check(source, "Library").Diagnostics.Select(static x => x.Code)) == code, source);
            }
        }
    }

    // A Contract's clause may stand below the declaration that reads what it supplies, and a conformance below or above the clause that its reference reads.
    [Theory]
    [InlineData("struct S<T is Plan>\n    T.Made.Index is Marked\n    public init() => ()\n|contract Plan\n    associate Made is Shelf\n")]
    [InlineData("contract C<T is Plan>\n    T.Made.Index is Marked\n|contract Plan: Base\n|contract Base\n    associate Made is Shelf\n")]
    [InlineData("contract Plan\n    #associate A is Keeper<B.M>\n    #associate B is Mid<D.Item>\n    #associate D is Source\n")]
    [InlineData("contract Plan: Source\n    #Self.Item is Mid<i32>\n    #Self.Item.M is Shelf\n    #Self.Item.M.Index is Marked\n")]
    [InlineData("struct S<T is Source>\n    #T.Item is Other<i32>\n    #Self is Given<T.Item>\n    public init() => ()\n")]
    [InlineData("contract Plan\n    associate Made\ncontract C: Plan\n    #associate Plan.Made is Shelf\n    #Self.Made.Index is Marked\n")] // A Contract's specification is one of its list.
    [InlineData("contract Plan\n    associate Made\ncontract C: Plan, Source\n    #associate Plan.Made is Shelf\n    #associate Source.Item is Mid<Self.Made.Index>\n    #Self.Item.M is Marked\n")]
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
    [InlineData("T is Source", "T is Deep<T.Item>|T is Late<T.(Source).Item>", "AmbiguousBinding_Kd@T.Item")]
    [InlineData("T is Source", "T is Deep<T.Item>|T is Mid<T.(Source).Item>", "clean")]
    [InlineData("T is Source", "T is Table<T.Item, bool>|T is Keeper<T.Item>", "clean")]
    [InlineData("T is Source and Table<T.Item, bool>", "T is Keeper<T.Item>", "AmbiguousBinding_Kd@T.Item")] // Around it, the one that writes the name counts too.
    public void AnEnclosingDeclarationSuppliesTheName(string outer, string clauses, string records)
    {
        foreach (var order in Orders(clauses.Split('|')))
        {
            Check(Contracts + $"struct S<{outer}>\n    public init() => ()\n    public func f(self: ref/Self, x: ref/T) -> i32\n        " + string.Join("\n        ", order) + "\n        return 1\n", records);
        }
    }

    // SPEC 8.5.1, 8.5.2: a Contract's own associated Type supplies the names in its parents, as one more of the list.
    [Theory]
    [InlineData("Keeper<Self.Item>|Mid<Item>", "", "clean")]
    [InlineData("Table<Self.Item, bool>|Table<Item, i32>", "", "clean")]
    [InlineData("Source|Keeper<Self.Item>", "", "AmbiguousBinding_Kd@Self.Item")]
    [InlineData("Source|Keeper<Item>", "", "AmbiguousBinding_Kd@Item")]
    [InlineData("Source|Keeper<i32>", "    Self.Item is Marked\n", "AmbiguousBinding_Kd@Self.Item")]
    public void AContractsOwnAssociatedTypeSuppliesTheName(string parents, string body, string records)
    {
        foreach (var order in Orders(parents.Split('|')))
        {
            Check($"{Contracts}contract C: {string.Join(", ", order)}\n    associate Item\n{body}", records);
        }
    }

    // SPEC 8.5.2: which supplier a parent's name has shows where the Contract is used, and a parent writes a name by its text, also where its reference no longer names it.
    [Theory]
    [InlineData("Mid<i32>|Table<Self.(Other<i32>).Item, bool>|Rack<Self.Item, i32>|Other<Self.M>", "contract Rack<K, V>: Other<V>\n    func put(self: ref/Self, key: ref/K) -> i32\nfunc f<S is C>(s: ref/S, key: ref/S.(Other<S.(Mid<i32>).M>).Item) -> i32\n    return s.put(key)\n", "clean")]
    [InlineData("Mid<i32>|Table<Self.(Other<i32>).Item, bool>|Rack<Self.Item, i32>|Other<Self.M>", "contract Rack<K, V>: Other<V>\n    func put(self: ref/Self, key: ref/K) -> i32\nfunc f<S is C>(s: ref/S, key: ref/S.(Other<bool>).Item) -> i32\n    return s.put(key)\n", "NoApplicableOverload_Kd@s.put(key)")]
    [InlineData("Other<i64>|Near<Self.Item, i32>.Table", "open struct Shop<P>\n    public contract Table: Other<P>\nstruct Near<A, B>: Shop<B>\n", "clean")]
    public void AParentsNameHasOneSupplierInEveryOrder(string parents, string rest, string records)
    {
        foreach (var order in Orders(parents.Split('|')))
        {
            Check($"{Contracts}contract C: {string.Join(", ", order)}\n{rest}", records);
        }
    }

    // SPEC 8.5.2: a Contract's own Constraints and its parents are one list; a signature is in none, so there every supplier counts.
    [Theory]
    [InlineData("contract C: Other<i32>, Table<Self.Item, bool>\n    Self.Item is Marked\n", "clean")]
    [InlineData("contract C: Other<i32>, Table<Self.Item, bool>\n    func f(self: ref/Self, x: ref/Self.(Other<i32>).Item) -> i32\n", "clean")]
    [InlineData("contract C: Other<i32>, Table<Self.Item, bool>\n    func f(self: ref/Self, x: ref/Self.Item) -> i32\n", "AmbiguousBinding_Kd@Self.Item")]
    [InlineData("func f<T is Other<i32> and Table<T.Item, bool>>(x: ref/T, y: ref/T.Item) -> i32\n    return 1\n", "AmbiguousBinding_Kd@T.Item")]
    [InlineData("struct S<T is Other<i32> and Table<T.Item, bool>>\n    Self is Shelf\n    associate Shelf.Index is T.Item\n    public init() => ()\n", "AmbiguousBinding_Kd@T.Item")]
    public void OutsideAListEverySupplierCounts(string declaration, string records) => Check(Contracts + declaration, records);

    // SPEC 8.4.3: a parent that waits for a later one asks of a conformance all that it asks in the other order, though a reference to the later one is formed before it.
    [Theory]
    [InlineData("Finds<Self.(Holds<i64>).Key>, Holds<i64>")]
    [InlineData("Holds<i64>, Finds<Self.(Holds<i64>).Key>")]
    public void AParentThatWaitsKeepsItsRequirements(string parents)
    {
        var source = $"contract Store: {parents}\ncontract Finds<K>\n    func find(self: ref/Self, key: ref/K) -> i32\ncontract Holds<V>\n    associate Key\n    func held(self: ref/Self) -> V\n" +
            "struct Names\n    Self is Store\n    associate Holds<i64>.Key is i32\n    public init() => ()\n    public func find(self: ref/Self, key: ref/i32) -> i32 => key + 1\n";
        Check(source + "    public func held(self: ref/Self) -> i64 => 8\n", "clean");
        Check(source, "MissingContractImplementation_Kd@Self is Store");
    }

    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmBindOfAWaitingListAllocatesNothing()
    {
        var c = MinimalEmissionTest.Analyze(Contracts + Declare(Places[1], "T is Late<T.M>|T is Keeper<T.M>|T is Mid<T.Item>|T is Source|U is Keeper<U.View{static}.Item>|U.View{static} is Other<i32>|U is Viewer|T.Item is i32".Split('|')) +
            "contract Parents: Late<Self.M>, Keeper<Self.M>, Table<Self.Item, bool>, Mid<Self.Item>, Feed<Self, Self.Item>, Source\n");
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Bind()));
    }

    private static void Check(string source, string records)
    {
        var output = DiagnosticCorpus.Check(source, "Library");
        var actual = output.Diagnostics.Select(x => $"{x.Code}@{source.Substring(x.Span!.Value.Start, x.Span.Value.Length)}").Order(StringComparer.Ordinal);
        Assert.True((output.Diagnostics.Length == 0 ? "clean" : string.Join(" | ", actual)) == records, $"{string.Join(" | ", actual)}, not {records}:\n{source}");
    }

    // SPEC 8.2.1: the declaration at `place` with `clauses`. One about T or U stands on its slot, the slots in the order of their first clauses, and each other one at `#`, as every one of a condition does.
    private static string Declare(string place, string[] clauses)
    {
        if (place.Contains("when #", StringComparison.Ordinal))
        {
            return place.Replace("#", string.Join(", ", clauses), StringComparison.Ordinal);
        }

        var end = place.IndexOf('#', StringComparison.Ordinal);
        var line = place[(place.LastIndexOf('\n', end) + 1)..(end + 2)];
        var requirements = clauses.ToLookup(static x => x.Split(" is ")[0], static x => x[(x.IndexOf(" is ", StringComparison.Ordinal) + 4)..]);
        string[] slots = ["T", "U"];
        var stated = requirements.Where(x => slots.Contains(x.Key)).Select(static x => $"{x.Key} is {string.Join(" and ", x)}").Concat(slots.Where(x => !requirements.Contains(x)));
        return place.Replace("<T, U>", $"<{string.Join(", ", stated)}>", StringComparison.Ordinal)
            .Replace(line, string.Concat(clauses.Where(x => !slots.Contains(x.Split(" is ")[0])).Select(x => line.Replace("#", x, StringComparison.Ordinal))), StringComparison.Ordinal);
    }

    private static IEnumerable<string[]> Orders(string[] items)
        => items.Length < 2 ? [items] : items.SelectMany((x, i) => Orders([.. items[..i], .. items[(i + 1)..]]).Select(rest => (string[])[x, .. rest]));
}
