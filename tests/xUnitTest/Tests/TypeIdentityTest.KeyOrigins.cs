// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Xunit;

namespace XunitTest;

// SPEC 8.2.3, 15.2.3: identical Types are one Type, so what a premise says of the Origins of an unresolved projection it says of each Type that is
// identical with it, however many identities stand between the two. Each valid program (-v) stands beside its invalid twin (-i).
public partial class TypeIdentityTest
{
    // via-*, two-*, cycle-*, family-*, equal-*: `V.(Tree).N` is Owned, or its Origins outlive b, by a premise of a Type one or two identities, a cycle, a
    // family's application or a pair of equal Origins away; via-*'s three spellings read the pair from either end. bound-*, stored-*: an Origin that such
    // a Type bounds or stores.
    // own-*: the join proves no identity itself, whose Origins the declaration's own relations compare: `T.(P).X.(Q).Z` and `U.(Q).Z` are one Type for
    // what both are said to be, which `a outlives c` with `c outlives a` alone allows.
    // built-*: the identity table asks for an Origin while it is built, and that request's graph has no join; one built later has it. read-*: it asks while
    // it is read (a table that is not final, by the false closed clause of a parent Contract), the same: the records are the clause's and the name's, no other.
    // error-*: a class in error joins nothing, and what misses it rests on its record (Option, an OTree by U, is none either); another class of the
    // declaration joins as ever.
    public static TheoryData<string, string, string> KeyOriginRows()
    {
        const string Contracts = "contract Tree\n    associate N\ncontract OTree: Tree\n    Self.(Tree).N is Owned\ncontract P\n    associate X\ncontract Q\n    associate Z\n" +
            "contract R<V>\n    associate Y\ncontract L\n    associate Item{origin o}\ncontract L1: L\n    associate L.Item{_} is Tree\n";
        const string Origins = "a: ref/i32, c: ref/i32";
        const string Outlives = "UnprovenOriginRelation_Kd: ";
        const string Equal = "|a outlives c|c outlives a";
        var rows = new TheoryData<string, string, string>();
        foreach (var (row, types, premises, valid, invalid, held) in new[]
        {
            ("via", "T, U, V", "T is P|T.(P).X is U|T.(P).X is V", "|U is OTree", "|U is Tree", "V"),
            ("via-turned", "T, U, V", "T is P|T.(P).X is V|T.(P).X is U", "|U is OTree", "|U is Tree", "V"),
            ("via-other", "T, U, V", "T is P|T.(P).X is U|T.(P).X is V", "|V is OTree", "|V is Tree", "U"),
            ("two", "T, U, V", "T is P|U is Q|T.(P).X is U|U.(Q).Z is V", "|V is OTree", "|V is Tree", "T.(P).X.(Q).Z"),
            ("cycle", "T", "T is P|T.(P).X is T", "|T is OTree", "|T is Tree", "T.(P).X.(P).X"),
            ("family", "T, U, V", "T is L1|U is T.(L).Item{c}|U is OTree", "|V is T.(L).Item{c}", "|V is T.(L).Item{a}", "V"),
            ("family-equal", "T, U, V", "T is L1|U is T.(L).Item{c}|U is OTree|V is T.(L).Item{a}", Equal, "|a outlives c", "V"),
            ("equal", "T, U", "T is R<ref{a}/i32>|T is R<ref{c}/i32>|T.(R<ref{c}/i32>).Y is Tree|U is OTree|T.(R<ref{a}/i32>).Y is U", Equal, "|a outlives c", "T.(R<ref{c}/i32>).Y"),
            ("built", "T, U, V", "T is P|T is Q|T.(P).X is U|T.(P).X is V|T.(Q).Z is ref{a}/i32|T.(Q).Z is ref{c}/i32" + Equal, "|U is OTree", "|U is Tree", "V"),
        })
        {
            Held(row + "-v", types, premises + valid, held, string.Empty);
            Held(row + "-i", types, premises + invalid, held, Outlives);
        }

        foreach (var (row, projection, records) in new[]
        {
            ("error-same-i", "T.(P).X", $"InvalidConstraint_Kd: func f<T is P and Q, U is OTree, V>({Origins}, b: ref/i32) -> i32 | "),
            ("error-other-i", "T.(Q).Z", string.Empty),
        })
        {
            Held(
                row,
                "T, U, V",
                $"T is P|T is Q|U is OTree|T.(P).X is U|T.(P).X is V|{projection} is Option<string>|{projection} is Option<i32>",
                "V",
                $"{records}InvalidConstraint_Kd: {projection} is Option<i32>");
        }

        foreach (var (row, types, premises, last, at) in new[]
        {
            ("own-congruent", "T, U", "T is P|U is Q|T.(P).X is U|T.(P).X.(Q).Z is ref{a}/i32", "|U.(Q).Z is ref{c}/i32", "U.(Q).Z is ref{c}/i32"),
            ("own-self", "T, U", "T is P|T.(P).X is U|T.(P).X is ref{a}/i32", "|U is ref{c}/i32", "T.(P).X is ref{a}/i32"),
            ("own-pair", "T, U", "T is P|U is Q|T.(P).X is U.(Q).Z|T.(P).X is ref{a}/i32", "|U.(Q).Z is ref{c}/i32", "U.(Q).Z is ref{c}/i32"),
        })
        {
            Add(row + "-v", types, Origins, premises + last + Equal, "return 0", string.Empty);
            Add(row + "-i", types, Origins, premises + last, "return 0", "UnprovenConstraint_Kd: " + at);
        }

        foreach (var (row, types, inputs, premises, use, valid, invalid) in new[]
        {
            ("stored", "T, S, V", Origins, "T is P|S is Q|T.(P).X is S|V is T.(P).X.(Q).Z|S.(Q).Z is ref{a}/i32", "let w: Option<ref{c}/V> = .None", "|a outlives c", string.Empty),
            ("bound", "T, U", "a: ref/i32, c: ref/T.(P).X.(Q).Z", "T is P|U is Q|T.(P).X is U", "let w: Option<ref{c}/ref{a}/i32> = .None", "|U.(Q).Z is R<ref{a}/i32>", "|U.(Q).Z is R<i32>"),
        })
        {
            Add(row + "-v", types, inputs, premises + valid, use + "|return 0", string.Empty);
            Add(row + "-i", types, inputs, premises + invalid, use + "|return 0", Outlives + use);
        }

        const string Fam = "contract Mark\nstruct Foo\n    public init() => ()\ncontract Bad\n    Foo is Mark\ncontract Fam\n    associate X\n    associate Y\ncontract K<A>: Fam\n    associate Z\n" +
            "contract K1<A>: K<A>, Bad\n    Self.(Fam).X is Self.(Fam).Y\n";
        const string Header = "func f<T is K1<ref{a}/i32> and K1<ref{c}/i32>>(a: ref/i32, c: ref/i32, z: ref{a}/T.Z) -> i32";
        const string Premises = "\n    a outlives c\n    c outlives a\n    return 0\npublic func main() => ()\n";
        rows.Add("read-i", Fam + Header + Premises, $"UnsatisfiedConstraint_Kd: Foo is Mark | AmbiguousBinding_Kd: {Header}");
        rows.Add("read-v", (Fam + Header.Replace("T.Z", "T.(K<ref{a}/i32>).Z", StringComparison.Ordinal) + Premises).Replace("    Foo is Mark\n", string.Empty, StringComparison.Ordinal), string.Empty);
        return rows;

        // One use, whose Type holds `held`'s N behind a borrow: it is well formed where N's Origins outlive the borrow's.
        void Held(string row, string types, string premises, string held, string records)
        {
            var use = $"let w: Option<ref{{b}}/{held}.(Tree).N> = .None";
            Add(row, types, $"{Origins}, b: ref/i32", premises, use + "|return 0", records == Outlives ? Outlives + use : records);
        }

        void Add(string row, string types, string inputs, string premises, string body, string records)
            => rows.Add(row, $"{Contracts}func f<{Slots(types, premises)}>({inputs}) -> i32\n    {$"{Parts(types, premises)}{body}".Replace("|", "\n    ", StringComparison.Ordinal)}\npublic func main() => ()\n", records);

        // What the premises ask of each slot stands in the list, what they say of a projection or of two Origins in the body.
        static string Slots(string types, string premises)
            => string.Join(", ", types.Split(", ").Select(x => string.Join(" and ", premises.Split('|').Where(y => y.StartsWith($"{x} is ", StringComparison.Ordinal)).Select(y => y[(x.Length + 4)..])) is { Length: > 0 } asked ? $"{x} is {asked}" : x));

        static string Parts(string types, string premises)
            => string.Concat(premises.Split('|').Where(x => !types.Split(", ").Contains(x.Split(" is ")[0])).Select(static x => x + "|"));
    }

    [Theory]
    [MemberData(nameof(KeyOriginRows))]
    public void AProjectionsOriginsAreThoseOfItsClass(string row, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(row, program, records);
}
