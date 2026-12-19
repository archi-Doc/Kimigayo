// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Xunit;

namespace XunitTest;

/// <summary>PLAN G307, DECISIONS R4-M157 and BU-58 (V16): the holding walk (<see cref="MirTypes.HoldsLoans"/>) keys a stored part's inline
/// Tuples and fixed arrays by what their facts read (<see cref="MirHoldingKey"/>): the Type the declaration writes there
/// (<see cref="Hold.Written"/>) with the holding instance, or where it writes nothing their Type in a stored part. So a Type shared in a
/// DAG is walked once per query, inside the written structure and below it. Each row builds its Types with TyCtxt over one checked
/// program, so a Tuple of 2^k positions costs k Types: a walk that visits positions meets 2^30 of them (a hang the runner's timeout
/// reports), the keyed walk tens. Every row is in Own mode, where the stored part is walked; its answers are pinned at a size the
/// per-position walk also reaches.</summary>
public partial class TypeDagScalingTest
{
    // The forms: a generic holder of a Type argument, a holder of a raw-free written Tuple, one writing a raw layer beside a Type argument,
    // BU's written twin with Loan-holding pointees, R4's reviewer's twins (Q3: two written Tuples kept as one; SP: one written part kept
    // alike by two instances, its `during self` layer reading each instance's Type argument) and enum E3 (one interned payload for Cases
    // written differently), and holders of many parts that store one Type argument.
    private const string HoldingForms = """
        struct D<T>
            public var x: T
        struct Wrap<E>
            public var value: E
        struct S
            public var t: (i32, i32)
        struct P<T>
            public var x: ((raw/i32, i32), T)
        struct Q2<T> {s}
            public var r: ref/i32 during s
            public var x: ((raw/(ref/i32 during s), raw/(ref/i32 during s)), T)
        struct Q3 {s}
            public var r: ref/i32 during s
            public var x: ((raw/(ref/i32 during s), i32), (raw/(ref/i32 during static), i32))
        struct SP<T>
            internal var x: (raw/i32 during self, i32)
            public init()
                self.x = (null, 0)
        enum E3 {s}
            A(raw/(ref/i32 during s), i32)
            B(raw/(ref/i32 during static), i32)
            C(ref/i32 during s)

        """;

    // R1: a raw leaf below the written region (D's `x: T` writes nothing) is read at each meeting of its keyed parent, in reach of the
    // bound (the leaves of T_30 lie at depth 31): from raw C A3b no raw leaf holds a Loan (SPEC 15.6, S2-h13), a named move of the answer
    // from "Decided None"; the bound is unchanged. T_12's answers are the per-position walk's.
    [Theory]
    [InlineData("a", 12, "None None")]
    [InlineData("a", 30, "None None")]
    public void ARawLeafBelowTheWrittenRegionIsReadOncePerType(string leaf, int size, string answer)
    {
        var (c, p) = HoldingProbe();
        Assert.Equal(answer, Holding(c, With(c, p["d"], Doubled(c, p[leaf], size)), out _));
    }

    // R1's key set: below the region each inline Tuple of D's part is one key in a stored part, whatever the positions: T_40 through T_8,
    // T_8 met past the bound only (in Own mode T_40 lies at depth 1); through a uniq reference one level deeper, T_40 through T_9.
    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 9)]
    public void AStoredPartsInlineTypesAreItsKeys(bool reference, int past)
    {
        var (c, p) = HoldingProbe();
        var doubled = new BoundType[41];
        doubled[0] = BoundType.I32;
        for (var k = 1; k <= 40; k++)
        {
            doubled[k] = Tuple(c, doubled[k - 1], doubled[k - 1]);
        }

        var d = With(c, p["d"], doubled[40]);
        var seen = new Dictionary<MirHoldingKey, MirModeDepths>();
        _ = MirTypes.HoldsLoans(reference ? Uniq(c, d) : d, [], c.Types, seen, []).Loan;
        var stored = seen.Where(static x => x.Key.Stored).ToArray();
        Assert.Equal(
            [.. Enumerable.Range(past, 41 - past).Select(k => new MirHoldingKey(doubled[k], true, null, null))],
            stored.Select(static x => x.Key).OrderBy(x => Array.IndexOf(doubled, x.Type)).ToArray());
        Assert.Equal([doubled[past]], stored.Where(static x => IsPast(x.Value)).Select(static x => x.Key.Type));
    }

    // R3: the written Type decides. Q2's part keeps one interned Tuple at [0], which the declaration writes (raw layers over borrows of
    // the ref-required slot), and at [1], which T supplies. From raw C A3b no raw layer gives the write fact (SPEC 15.6, S2-h13): a named
    // move of the answer from "Decided Through"; the keys are unchanged.
    [Fact]
    public void OneKeptTupleWrittenAndSuppliedIsKeyedByItsWrittenType()
    {
        var (c, p) = HoldingProbe();
        var shared = c.Types.StoredParts(p["q2"], out _)[1]!.Components[0];
        var twin = With(c, p["q2"], shared);
        var kept = c.Types.StoredParts(twin, out _)[1]!;
        Assert.Same(kept.Components[0], kept.Components[1]);
        Assert.Equal("Decided None", Holding(c, twin, out _));
    }

    // R3, both written: Q3's part keeps one interned Tuple at [0] and [1], written differently (raw layers over a borrow of the
    // ref-required slot and of `static`), so each written Type is its own key. From raw C A3b no raw layer gives the write fact (SPEC
    // 15.6, S2-h13): a named move of the answer from "Decided Through".
    [Fact]
    public void OneKeptTupleWrittenTwiceIsKeyedByEachWrittenType()
    {
        var (c, p) = HoldingProbe();
        var kept = c.Types.StoredParts(p["q3"], out _)[1]!;
        Assert.Same(kept.Components[0], kept.Components[1]);
        Assert.NotSame(TyCtxtTest.HeldWritten(c.Types, p["q3"], 1, [0]), TyCtxtTest.HeldWritten(c.Types, p["q3"], 1, [1]));
        Assert.Equal("Decided None", Holding(c, p["q3"], out _));
    }

    // The holder decides inside the written region (implementation review 1's N1): SP<i32> and SP<B> keep one interned part with one
    // written Type, whose `during self` layer steps Own and admits the holding instance's Type argument, B an exclusive reference to a
    // borrow, so the pair's guard is the write fact in either order of its parts.
    [Fact]
    public void AnInlinePartInsideTheWrittenRegionIsKeyedByItsHolder()
    {
        var (c, p) = HoldingProbe();
        var (plain, lent) = (p["sp"], With(c, p["sp"], p["u"]));
        Assert.Same(c.Types.StoredParts(plain, out _)[0], c.Types.StoredParts(lent, out _)[0]);
        Assert.Equal("Decided Through", Holding(c, Tuple(c, plain, lent), out _));
        Assert.Equal("Decided Through", Holding(c, Tuple(c, lent, plain), out _));
    }

    // R3b: E3's Cases A and B keep one interned payload at `E3 during static`, written differently (raw layers over a borrow of the slot
    // and of `static`): the payload components are the Case's first positions, keyed by their own written Types. From raw C A3b B's raw
    // layer gives no write fact (SPEC 15.6, S2-h13): a named move of the answer from "Decided Through".
    [Fact]
    public void AnEnumCasesPayloadComponentsAreItsFirstPositions()
    {
        var (c, p) = HoldingProbe();
        var payloads = c.Types.StoredParts(p["e3"], out _);
        Assert.Same(payloads[0], payloads[1]);
        Assert.Equal("Decided None", Holding(c, p["e3"], out _));
    }

    // R5 (DECISIONS R4-M157, R4-M153's per-Type rule on the key): an inline part of a stored part past the bound gives the bound's facts
    // only where its key is never entered within it, so the answer is the same in every order of the parts. W = ((i32, i32), (i32, i32))
    // is D's part at depth 2 and again at depth 32 below 30 levels of N (each (N, i32)); S's written (i32, i32) and P's written region are
    // a stored part's root at depth 33 below N30 and at depth 3 beside it; i32 beside N30 enters no shallower key. From raw C A3b P's
    // raw layer holds no Loan (SPEC 15.6, S2-h13): N30(P),P and P,N30(P) move from "Decided None" (named moves of the answer).
    [Theory]
    [InlineData("W,N30", false, "None None")]
    [InlineData("W,N30", true, "Decided None")]
    [InlineData("i32,N30", false, "Deep Deep")]
    [InlineData("N30(S),S", false, "None None")]
    [InlineData("S,N30(S)", false, "None None")]
    [InlineData("N30(P),i32", false, "Deep Deep")]
    [InlineData("N30(P),P", false, "None None")]
    [InlineData("P,N30(P)", false, "None None")]
    public void APartPastTheBoundGivesTheBoundsFactsOnlyWhereItsKeyIsNeverEntered(string shape, bool reference, string answer)
    {
        var (c, p) = HoldingProbe();
        var w = Doubled(c, BoundType.I32, 2);
        var part = shape switch
        {
            "W,N30" => Tuple(c, w, Nested(c, w, 30)),
            "i32,N30" => Tuple(c, BoundType.I32, Nested(c, w, 30)),
            "N30(S),S" => Tuple(c, Nested(c, p["s"], 30), p["s"]),
            "S,N30(S)" => Tuple(c, p["s"], Nested(c, p["s"], 30)),
            "N30(P),i32" => Tuple(c, Nested(c, p["p"], 30), BoundType.I32),
            "N30(P),P" => Tuple(c, Nested(c, p["p"], 30), p["p"]),
            "P,N30(P)" => Tuple(c, p["p"], Nested(c, p["p"], 30)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };
        var d = With(c, p["d"], part);
        Assert.Equal(answer, Holding(c, reference ? Uniq(c, d) : d, out _));
    }

    // R6 (V16): a Type that several instances store below their written region is one key, walked once: All_m holds m structs whose
    // `x: T` stores T_30, and the walk has T_30's 30 inline Tuples as keys at every m.
    [Theory]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(64)]
    public void ATypeStoredByManyInstancesIsWalkedOnce(int count)
    {
        var (c, p) = HoldingProbe();
        var all = With(c, p[$"all{count}"], Doubled(c, BoundType.I32, 30));
        Assert.Equal("None None", Holding(c, all, out var seen));
        Assert.Equal(30, seen.Keys.Count(static x => x.Stored));
    }

    // R4 (BU's B1 form): a closed associated projection's resolution writes H's part as a Tuple DAG of 2^n positions from O(n) text, so
    // the written Type is shared too: each level is one key with its written Type in H, in Own mode (a uniq reference to H decides at its
    // `loan` Field first). The raw leaves reach Binding's raw-Origin walks of that chain, linear since PLAN G309, and every leaf the
    // declaration judge's clause walk at x's root (AddTypeClauseObligations), each distinct part once per root (DECISIONS BU-19).
    [Theory]
    [InlineData("i32", 12, "Decided None", 12)]
    [InlineData("i32", 40, "Decided Deep", 33)]
    [InlineData("raw/i32", 12, "Decided None", 12)]
    [InlineData("raw/i32", 30, "Decided None", 30)]
    public void AWrittenTypeDagIsWalkedOncePerWrittenType(string leaf, int size, string answer, int keys)
    {
        var type = leaf;
        for (var i = 0; i < size; i++)
        {
            type = $"Dup<{type}>.Item";
        }

        var c = MirBuildTest.Compile("contract HasItem\n    associate Item\nstruct Dup<T>\n    Self is HasItem\n    associate HasItem.Item is (T, T)\n" +
            $"struct H {{s}}\n    internal let loan: Loan<ref/i32 during s>\n    internal var x: {type}\nfunc probe(q: ref/i32, h: ref/H during q) => ()\n" +
            "public func main() => ()\n");
        Assert.True(c.Binding.Issues.Count == 0, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var h = c.BuildMir().Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "probe").Locals[2].Type!.Components[0];
        Assert.Equal(answer, Holding(c, h, out var seen));
        Assert.Equal(keys, seen.Keys.Count(static x => x.Stored && x.Written is not null));
    }

    // PLAN G272 N5 (DECISIONS R4-M153's revision 3): the holding walk enters a key at most once per depth within the bound in each mode,
    // so its meetings (one lookup of a part's key each, counted by the slots' comparer) are at most 33 depths x 3 modes x 3 parts per
    // entered Type per key. MirTypesTest's Fibonacci structs with a borrow last in each F_n, as (D<F_n>, uniq/F_n): F_n is D's Type
    // argument (LoanOnly), its Field (Own, which never decides and walks every part) and a uniq referent (Exclusive), so a walk of
    // F(60) paths as a tree would meet millions; the keyed walk's meetings keep the bound at n = 20, 40 and 60, and each 20 more F_n add
    // at most their keys' share: linear in n.
    [Fact]
    public void TheHoldingWalksMeetingsAreLinearInItsKeys()
    {
        var text = new StringBuilder("struct D<T>\n    public var x: T\nstruct F0 {s}\n    var a: i32\n    var r: ref/i32 during s\n")
            .Append("struct F1 {s}\n    var a: F0 during s\n    var b: i32\n    var r: ref/i32 during s\n");
        for (var i = 2; i <= 60; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct F{i} {{s}}\n    var a: F{i - 1} during s\n    var b: F{i - 2} during s\n")
                .Append("    var r: ref/i32 during s\n");
        }

        var c = MirBuildTest.Compile(text.Append("func probe(f20: F20 during static, f40: F40 during static, f60: F60 during static, d: D<i32>)\n")
            .Append("    return\npublic func main() => ()\n").ToString());
        Assert.True(c.Binding.Issues.Count == 0, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var body = c.BuildMir().Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "probe");
        var p = body.Locals.ToArray().Skip(1).TakeWhile(static x => x.Kind == MirLocalKind.Arg).ToDictionary(static x => x.Name!, static x => x.Type!);
        var (meetings, keys) = (new int[3], new int[3]);
        for (var i = 0; i < meetings.Length; i++)
        {
            var f = p[$"f{20 * (i + 1)}"];
            var counter = new Meetings();
            var seen = new Dictionary<MirHoldingKey, MirModeDepths>(counter);
            var holding = MirTypes.HoldsLoans(Tuple(c, With(c, p["d"], f), Uniq(c, f)), [], c.Types, seen, []);
            Assert.True(holding.Loan.IsDecided);
            Assert.Equal(MirWrites.Through, holding.Writes);
            (meetings[i], keys[i]) = (counter.Count, seen.Count); // 402, 1229 and 1569 over 26, 46 and 66 keys on dev 5f5a3c67a.
            var modes = seen[new(f, false, null, null)];
            Assert.True(modes[0] != 0 && modes[1] != 0 && modes[2] != 0); // F_n entered in Own, Exclusive and LoanOnly mode.
            Assert.InRange(meetings[i], 1, 33 * 3 * 3 * keys[i]);
            Assert.InRange(meetings[i] - (i == 0 ? 0 : meetings[i - 1]), 0, 33 * 3 * 3 * (keys[i] - (i == 0 ? 0 : keys[i - 1])));
        }
    }

    // PLAN G2295: at an erased callee Fits asks MayUnify of a position whose Type varies by instance; a chain of 32 `[N of ..]` around U
    // against 32 `[1 of ..]` around i32, below the storage bound, unifies once along the chain (the attack's scale.tsv: depth 2 to 60, no
    // growth), and the result keeps y for each kind of callee. The function's nested signature has no formation of its result's `{0}`
    // (SPEC 15.3.4: no premise of the containing body), so its result is also refused there (`records`).
    [Theory]
    [InlineData("function", "func g<length N, U>(f: (ref/{1}) -> ref/{0}, y: uniq/{1}, z: {1})\n    let r = f(y@follow@ref)\n", "UnprovenOriginRelation_Kd ref/{0}; ")]
    [InlineData("requirement", "contract K<E>\n    func pick(self: ref/Self, e: ref/{1} during q) -> ref/E during q\nfunc g<length N, U, V>(h: ref/V, y: uniq/{1}, z: {1})\n    V is K<{0}>\n    let r = h.pick(y@follow@ref)\n", "")]
    [InlineData("virtual", "open struct Base<T>\n    public let t: T\n    public init(t: T) => self.t = t@move\n    public virtual func pick(self: objref/Self, e: ref/{1} during q) -> ref/T during q => $abort(\"no\")\nfunc g<length N, U>(h: objref/Base<{0}>, y: uniq/{1}, z: {1})\n    let r = h.pick(y@follow@ref)\n", "")]
    public void AnErasedFitOfALengthChainUnifiesOnce(string name, string declarations, string records)
    {
        _ = name;
        static string Chain(string length, string leaf) => string.Concat(Enumerable.Repeat($"[{length} of ", 32)) + leaf + new string(']', 32);
        var source = "func see<T>(t: ref/T) => ()\n" + declarations.Replace("{0}", Chain("N", "U"), StringComparison.Ordinal).Replace("{1}", Chain("1", "i32"), StringComparison.Ordinal) +
            "    y@follow = z@move\n    see(r@ref)\npublic func main() => ()\n";
        Assert.Equal(records.Replace("{0}", Chain("N", "U"), StringComparison.Ordinal) + "ComparisonLoanConflict_Kd y@follow = z@move", MirBorrowsTest.Records(source));
    }

    // The checked program of the forms and of holders of 4, 16 and 64 parts, and its probe's parameter Types by name.
    private static (Compilation Compilation, Dictionary<string, BoundType> Parameters) HoldingProbe()
    {
        var text = new StringBuilder(HoldingForms);
        for (var i = 0; i < 64; i++)
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct S{i}<T>\n    public var x: T\n");
        }

        foreach (var count in new[] { 4, 16, 64 })
        {
            text.Append(System.Globalization.CultureInfo.InvariantCulture, $"struct All{count}<T>\n");
            for (var i = 0; i < count; i++)
            {
                text.Append(System.Globalization.CultureInfo.InvariantCulture, $"    public var a{i}: S{i}<T>\n");
            }
        }

        text.Append("func probe(a: raw/i32, d: D<i32>, w: Wrap<i32>, s: S, p: P<i32>, ")
            .Append("q2: Q2<i32> during static, q3: Q3 during static, sp: SP<i32>, u: uniq/(ref/i32 during k) during k, e3: E3 during static, ")
            .Append("all4: All4<i32>, all16: All16<i32>, all64: All64<i32>)\n    return\n")
            .Append("public func main() => ()\n");
        var c = MirBuildTest.Compile(text.ToString());
        Assert.True(c.Binding.Issues.Count == 0, string.Join(", ", c.Binding.Issues.Select(static x => $"{x.Code} {x.Node}")));
        var body = c.BuildMir().Bodies.ToArray().Single(static x => x.Key.Decl?.Name == "probe");
        return (c, body.Locals.ToArray().Skip(1).TakeWhile(static x => x.Kind == MirLocalKind.Arg).ToDictionary(static x => x.Name!, static x => x.Type!));
    }

    // The holding walk's answer in Own mode, the Loan answer (decided within the bound, Deep past it, or none) and the guard, with its keys.
    private static string Holding(Compilation c, BoundType type, out Dictionary<MirHoldingKey, MirModeDepths> seen)
    {
        seen = new();
        var (holds, writes, _, _) = MirTypes.HoldsLoans(type, [], c.Types, seen, []);
        return $"{holds} {writes}"; // HoldsLoans gives None where the value holds no Loan.
    }

    private static bool IsPast(MirModeDepths modes) => modes[0] == MirDepths.Past || modes[1] == MirDepths.Past || modes[2] == MirDepths.Past;

    private static BoundType Tuple(Compilation c, params BoundType[] parts) => c.Types.Intern(BoundTypeKind.Tuple, null, SemanticsKind.Owner, parts);

    private static BoundType Uniq(Compilation c, BoundType type) => c.Types.Intern(BoundTypeKind.Semantics, null, SemanticsKind.Uniq, [type]);

    // A generic Type of the probe with another Type argument, its Origin arguments kept.
    private static BoundType With(Compilation c, BoundType generic, BoundType argument)
        => c.Types.Intern(BoundTypeKind.Constructed, generic.Symbol, SemanticsKind.Owner, [argument], originArguments: [.. generic.OriginArguments]);

    // T_k: T_0 the leaf, T_{k+1} = (T_k, T_k), a Tuple of 2^k positions in k + 1 Types.
    private static BoundType Doubled(Compilation c, BoundType leaf, int size)
    {
        for (var k = 0; k < size; k++)
        {
            leaf = Tuple(c, leaf, leaf);
        }

        return leaf;
    }

    // N_j: N_0 the part, N_{j+1} = (N_j, i32), the part j levels down.
    private static BoundType Nested(Compilation c, BoundType part, int levels)
    {
        for (var j = 0; j < levels; j++)
        {
            part = Tuple(c, part, BoundType.I32);
        }

        return part;
    }

    // The holding walk's slots' comparer, counting its meetings: each meeting looks its part's key up once (MirTypes.Holding's Holds), and
    // HoldsLoans otherwise only clears and scans the slots.
    private sealed class Meetings : IEqualityComparer<MirHoldingKey>
    {
        internal int Count { get; private set; }

        public bool Equals(MirHoldingKey x, MirHoldingKey y) => x.Equals(y);

        public int GetHashCode(MirHoldingKey obj)
        {
            this.Count++;
            return obj.GetHashCode();
        }
    }
}
