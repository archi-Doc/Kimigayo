// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Xunit;

namespace XunitTest;

// HoldsLoans over TyCtxt.Holdings (G416 U2): the table's cells in the walk's three modes, and the bound's accounting.
public sealed partial class MirTypesTest
{
    private const string EntryForms = "struct W<E>\n    var value: E\nstruct E0<T>\nenum En<T>\n    A(T)\n    B\nstruct Two<A, B>\n    var a: A\n    var b: B\n" +
        "struct Leaf : Base\n    var m: i32\nopen struct BaseL {origin a}\n    let r: ref{a}/i32\n" +
        "struct Owned<E>\n    let storage: raw{own}/E\nstruct OwnedO {origin a}\n    let storage: raw{own}/i32\n    let r: ref{a}/i32\n" +
        "struct Cursor<E>\n    let p: raw/E\nstruct TF\n    var t: (raw/u8, i32)\n" +
        "struct AL\n    var t: Array<raw/u8>\nstruct FT<T>\n    var t: (T, i32)\nenum EP\n    A((W<raw/u8>, i32))\n    C(raw/u8, i32)\n    B\n";

    private const string Exclusive = "uniq{a}/ref{a}/i32";

    // SPEC 3.3.4, 15.6, 15.6.4 (PLAN G416 U2): each form's answer in the value's own storage, past an exclusive reference (`uniq/`), as
    // a Field-less Type's argument (`E0<>`) and past a shared reference (`ref/`): every entry past a step gives its mode's fact, and only the
    // value's own storage goes past it; a Type argument has no address, so it gives Loan facts in the value's own storage, and stays
    // Exclusive past an exclusive reference, where a call may replace the whole value. Past an exclusive reference every part that may hold
    // a Loan is the write fact, and past a shared reference only the Loan remains. A raw layer carries no Loan, and an owning one passes
    // its pointee on as stored content (SPEC 15.6, S2-h13, S2-h14; raw C A3b). Answers: "-" no Loan, else the guard.
    [Fact]
    public void TheGuardReadsEachEntryInItsMode()
    {
        (string Type, string Own, string Uniq, string Argument)[] forms =
        [
            ("i32", "-", "None", "-"), ("string", "-", "None", "-"), ("(i32, ref{a}/i32)", "None", "Through", "None"),
            ("[2 of ref{a}/i32]", "None", "Through", "None"), ("Leaf", "-", "None", "-"), ("BaseL{a}", "None", "Through", "None"),
            ("obj/Leaf", "-", "None", "-"), ("obj/BaseL{a}", "None", "Through", "None"), ("rc/Leaf", "-", "None", "-"),
            ($"rc/W<{Exclusive}>", "Through", "Through", "None"), ($"arc/W<{Exclusive}>", "Through", "Through", "None"),
            ("objref{a}/Leaf", "None", "Through", "None"), ($"objuniq{{a}}/W<{Exclusive}>", "Through", "Through", "None"),
            ("ref{a}/i32", "None", "Through", "None"), ("uniq{a}/i32", "None", "Through", "None"), (Exclusive, "Through", "Through", "None"),
            ("Slice<ref{a}/i32>", "None", "Through", "None"), ("UniqSlice<i32>", "None", "Through", "None"),
            ("UniqSlice<ref{a}/i32>", "Through", "Through", "None"), ("Array<ref{a}/i32>", "None", "Through", "None"),
            ($"Array<{Exclusive}>", "Through", "Through", "None"), ("Dictionary<i32, ref{a}/i32>", "None", "Through", "None"),
            ($"Dictionary<i32, {Exclusive}>", "Through", "Through", "None"), ("() -> ()", "Through", "Through", "None"),
            ("raw/u8", "-", "None", "-"), ("raw/ref{a}/i32", "-", "None", "-"), ($"raw/{Exclusive}", "-", "None", "-"),
            ("E0<i32>", "-", "None", "-"), ("E0<ref{a}/i32>", "None", "Through", "None"), ($"E0<{Exclusive}>", "None", "Through", "None"),
            ("E0<raw/u8>", "-", "None", "-"), ("W<ref{a}/i32>", "None", "Through", "None"), ($"W<{Exclusive}>", "Through", "Through", "None"),
            ("En<ref{a}/i32>", "None", "Through", "None"), ($"En<{Exclusive}>", "Through", "Through", "None"),
            ("Loan<ref{a}/i32>", "None", "Through", "None"), ($"Loan<{Exclusive}>", "None", "Through", "None"),
            ("Owned<i32>", "-", "None", "-"), ("Owned<ref{a}/i32>", "None", "Through", "None"), ($"Owned<{Exclusive}>", "Through", "Through", "None"),
            ("OwnedO{a}", "Through", "Through", "None"),
            ("Cursor<i32>", "-", "None", "-"), ("Cursor<ref{a}/i32>", "None", "Through", "None"), ("TF", "-", "None", "-"),
            ("AL", "-", "None", "-"), ("FT<raw/u8>", "-", "None", "-"),
            ("W<(i32, raw/u8)>", "-", "None", "-"), ("EP", "-", "None", "-"),
            ("Text.HeapBuffer", "-", "None", "-"),
        ];
        var parameters = forms.SelectMany(static (x, i) => new[] { $"own{i}: {x.Type}", $"uni{i}: uniq{{{(i == 0 ? "origin a" : "a")}}}/({x.Type})", $"arg{i}: E0<{x.Type}>", $"sha{i}: ref{{a}}/({x.Type})" });
        var (body, c) = Probe(EntryForms + $"func probe({string.Join(", ", parameters)})\n    return\n");
        var (seen, entries) = (new Dictionary<MirHoldingKey, MirModeDepths>(), new List<Hold>());
        var expected = forms.SelectMany(static x => new[] { (x.Type, x.Own), (x.Type, x.Uniq), (x.Type, x.Argument), (x.Type, "None") });
        Assert.Equal(expected, Parameters(body).Select((x, i) => (forms[i / 4].Type, Guard(x.Type))));
        Assert.Empty(entries);

        string Guard(BoundType type) => MirTypes.HoldsLoans(type, [], c.Types, seen, entries) is { Loan.IsNone: false, Writes: var writes } ? writes.ToString() : "-";
    }

    // IMPL 21.3.2 (the limit is implementation-defined; fact.md §1, row 9; PLAN G416 U2): a level is one entry. A Case's payload component
    // is one level below its enum, so the exclusive reference at depth n is the write fact through 31 and past the bound from 32, where its
    // referent lies, and an i32 is exact through 32. A Dictionary's K and V are two levels below it, through its `(K, V)` entry (the owner's
    // O-47, O-49, PLAN G408: the bound is a storage nest past 32 entries, a Dictionary level counting two; where Loans go does not rest on
    // it, MirBorrowsTest's ADictionaryNestIsDecidedAtEveryDepth), so the
    // reference is past the bound from 16, and a nest of integers, whose innermost entry's key is never entered, from 17.
    [Theory]
    [InlineData(16, "Through", "-", "Deep", "-")]
    [InlineData(17, "Through", "-", "Deep", "Deep")]
    [InlineData(31, "Through", "-", "Deep", "Deep")]
    [InlineData(32, "Deep", "-", "Deep", "Deep")]
    [InlineData(33, "Deep", "Deep", "Deep", "Deep")]
    public void TheBoundCountsEntries(int depth, string enumBorrow, string enumInteger, string dictionaryBorrow, string dictionaryInteger)
    {
        var (body, c) = Probe(EntryForms +
            $"func probe(x: uniq{{origin a}}/ref{{a}}/i32, eb: {Nested("En<", ">", Exclusive, depth)}, ei: {Nested("En<", ">", "i32", depth)}, " +
            $"db: {Nested("Dictionary<i32, ", ">", Exclusive, depth)}, di: {Nested("Dictionary<i32, ", ">", "i32", depth)})\n    return\n");
        var (seen, entries) = (new Dictionary<MirHoldingKey, MirModeDepths>(), new List<Hold>());
        Assert.Equal(
            [("x", "Through"), ("eb", enumBorrow), ("ei", enumInteger), ("db", dictionaryBorrow), ("di", dictionaryInteger)],
            Parameters(body).Select(x => (x.Name, MirTypes.HoldsLoans(x.Type, [], c.Types, seen, entries) is { Loan.IsNone: false, Writes: var writes } ? writes.ToString() : "-")));

        static string Nested(string open, string close, string inner, int levels)
            => string.Concat(Enumerable.Repeat(open, levels)) + inner + string.Concat(Enumerable.Repeat(close, levels));
    }
}
