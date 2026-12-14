// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.6.5, 23.1.2 (DECISIONS R4-M118, BU-62): a declaration's rows through an Origin its declaration's failure left unbound (a failed
// clause, or its Type, alias target or Case payload that failed first) are judged by R4-M118's rule. Such a row is never judged itself; a
// chain through it is judged between its Fixed ends at its last edge, once per source and last edge; and one that starts or ends at it
// records nothing. A row the published premises at its use entail forms no edge.
// A Field's and a payload's relations are its declaration's published formation (O-757 (A); o757 ruling 9.1, design §5): a valid twin
// records nothing at the declaration, and its use proves them (ADeclarationsPublishedConditionIsProvenAtItsUse).
public partial class OriginRelationDiagnosticTest
{
    private const string Cell = "struct C {s}\n    public let r: ref/i32 during s\n    public init(r: ref/i32 during s) => self.r = r\n";

    private const string OpenBase = "open struct B<T>\n    public init() => ()\n";

    // b >= x.s >= a.
    private const string Chain = "ref/C{x} during a, ref/(ref/i32 during b) during x.s";

    // c >= x.s >= y.s >= a.
    private const string Hops = "C{x}, C{y}, ref/(ref/i32 during c) during x.s, ref/(ref/i32 during x.s) during y.s, ref/(ref/i32 during y.s) during a";

    // b >= x.s >= a and a >= y.s >= b: the pair (b, a) reached both ways.
    private const string Cycle = "C{x}, C{y}, ref/(ref/i32 during b) during x.s, ref/(ref/i32 during x.s) during a, " +
        "ref/(ref/i32 during a) during y.s, ref/(ref/i32 during y.s) during b";

    // b >= x.s >= a and b >= y.s >= a: one pair, two last edges.
    private const string Paths = "C{x}, C{y}, ref/(ref/i32 during b) during x.s, ref/(ref/i32 during b) during y.s, " +
        "ref/(ref/i32 during x.s) during a, ref/(ref/i32 during y.s) during a";

    // b >= x.s >= a and, only in s's borrow cases, b >= y.s >= a.
    private const string Nested = "C{x}, C{y}, ref/(ref/i32 during b) during x.s, ref/(s/T during b) during y.s, " +
        "ref/(ref/i32 during x.s) during a, ref/(ref/i32 during y.s) during a";

    // c >= (x.s and k) >= a: one Dependent meet at two uses.
    private const string Shared = "C{x}, ref/(ref/i32 during c) during (x.s and k), ref/(ref/i32 during (x.s and k)) during a";

    private const string Unproven = nameof(DiagnosticCode.UnprovenOriginRelation_Kd) + " ";

    /// <summary>Gets each failed form with its Origin records, and the repair that makes its valid twin with the twin's records.</summary>
    public static TheoryData<string, string[], string, string, string[]> DependentChains => new()
    {
        // A failed Field clause (path a) and a failed Field Type (path c): b >= a holds whatever x.s is, so it is reported at its last edge.
        {
            Cell + "struct D {a, b}\n    public let c: (" + Chain + ")\n        origin x.s == zz\n", [Unproven + "ref/C{x} during a"],
            "x.s == zz", "x.s == a", []
        },
        {
            Cell + "struct D {a, b}\n    public let c: (" + Chain + ", Missing)\n        origin x.s == a\n", [Unproven + "ref/C{x} during a"],
            "Missing", "i32", []
        },

        // A row that only ends at the unbound Origin records nothing: a Field Type, a Case payload and an alias Type argument that failed.
        { Cell + "struct D {a}\n    public let c: (ref/C{x} during a, Missing)\n        origin x.s == a\n", [], "Missing", "i32", [] },
        { Cell + "enum E {a}\n    One(ref/C{x} during a, Missing)\n        origin x.s == a\n    Two\n", [], "Missing", "i32", [] },
        {
            "alias H => (Outer<(ref/C{y} during static, Missing)>.Helpers{h})\n    origin h.source == static\n    origin y.s == static\n" + Cell +
            "struct Outer<T> {source}\n    public group Helpers\n        public func identity(value: T) -> T => value@move\n", [], "Missing", "i32", []
        },

        // Any number of hops, and a meet by MeetNode's rule: its fixed operand's edge is judged at once. The bound `y.s == a` of a failed
        // clause's declaration substitutes (H11b-0 B1), so a chain's last edge is the one into `y.s`.
        {
            Cell + "struct D {a, c}\n    public let f: (" + Hops + ")\n        origin x.s == zz\n        origin y.s == a\n",
            [Unproven + "ref/(ref/i32 during x.s) during y.s"], "x.s == zz", "x.s == a", []
        },
        {
            Cell + "struct D {a, c}\n    public let f: (" + Hops + ", Missing)\n        origin x.s == a\n        origin y.s == a\n",
            [Unproven + "ref/(ref/i32 during y.s) during a"], "Missing", "i32", []
        },
        {
            Cell + "struct D {a, b, c}\n    origin b outlives a\n" +
            "    public let f: (C{x}, ref/(ref/i32 during c) during x.s, ref/(ref/i32 during (x.s and b)) during a)\n" +
            "        origin x.s == zz\n", [Unproven + "ref/(ref/i32 during (x.s and b)) during a"], "x.s == zz", "x.s == a",
            []
        },
        {
            Cell + "struct D {a, b}\n    public let f: (C{x}, ref/(ref/i32 during (x.s and b)) during a, Missing)\n        origin x.s == static\n",
            [Unproven + "ref/(ref/i32 during (x.s and b)) during a"], "Missing", "i32", []
        },
        {
            Cell + "struct D {a, c, k}\n    origin k outlives a\n    public let f: (" + Shared + ")\n        origin x.s == zz\n",
            [Unproven + "ref/(ref/i32 during (x.s and k)) during a"], "x.s == zz", "x.s == a", []
        },
        {
            Cell + "struct D {a, c, k}\n    origin k outlives a\n    public let f: (" + Shared + ", Missing)\n        origin x.s == a\n",
            [Unproven + "ref/(ref/i32 during (x.s and k)) during a"], "Missing", "i32", []
        },
        {
            Cell + "struct D {a, k}\n    public let c: (ref/(ref/C{x} during (a and k)) during a, Missing)\n        origin x.s == a\n",
            [], "Missing", "i32", []
        },

        // One record per source and last edge, never a pair merged: two sources at one edge, a pair reached both ways, two paths, and two
        // paths under nested Semantics conditions (a chain's condition is the OR of its rows').
        // A row of D's published formation (O-757 (A)) is judged at D's use, so a failed declaration keeps only the chains its rule judges.
        {
            Cell + "struct D {a, b, k}\n    public let c: (" + Chain + ", ref/(ref/i32 during k) during x.s, Missing)\n        origin x.s == a\n",
            [Unproven + "ref/C{x} during a", Unproven + "ref/C{x} during a"], "Missing", "i32",
            []
        },
        {
            Cell + "struct D {a, b}\n    origin b outlives a\n    public let f: (" + Cycle + ")\n        origin x.s == zz\n        origin y.s == a\n",
            [], "x.s == zz", "x.s == a", []
        },
        {
            Cell + "struct D {a, b}\n    public let f: (" + Cycle + ")\n        origin x.s == zz\n        origin y.s == a\n",
            [Unproven + "ref/(ref/i32 during x.s) during a"], "x.s == zz", "x.s == a",
            []
        },
        {
            Cell + "struct D {a, b}\n    public let f: (" + Paths + ")\n        origin x.s == zz\n        origin y.s == a\n",
            [], "x.s == zz", "x.s == a",
            []
        },
        {
            Cell + "struct D<s/T> {a, b}\n    s is owner or ref\n    T is Copy\n    public let f: (" + Nested + ")\n" +
            "        origin x.s == zz\n        origin y.s == a\n",
            [Unproven + "ref/(ref/i32 during x.s) during a"], "x.s == zz", "x.s == a",
            []
        },
        // dup-ap (o757 ruling 29 F2: a counted Q13 move with an open issue, R4-M118's chain judge): the chain through the Unbound x.s, whose
        // cause failed, is judged from b and, since the owned atom is stored (G2134), from OwnedOrigins(T) too: two records at its last edge.
        {
            Cell + "struct D<s/T> {a, b}\n    s is owner or ref\n    T is Copy\n" +
            "    public let c: (ref/C{x} during a, ref/(s/T during b) during x.s, Missing)\n" +
            "        origin x.s == a\n", [Unproven + "ref/C{x} during a", Unproven + "ref/C{x} during a"], "Missing", "i32", []
        },

        // A failed clause's declaration keeps its bound clauses (H11b-0 B1): `b outlives a` proves the first; in the second the bound
        // `x.s == a` substitutes, so it reports its twin's record.
        {
            Cell + OpenBase + "struct D {a, b} : B<(" + Chain + ")>\n    origin b outlives a\n    origin x.s == zz\n    public init() : base() => ()\n", [],
            "x.s == zz", "x.s == a", []
        },
        {
            Cell + OpenBase + "struct D {a, b, c} : B<(" + Chain + ")>\n    origin x.s == a\n    origin c outlives zz\n    public init() : base() => ()\n",
            [Unproven + "ref/(ref/i32 during b) during x.s"], "c outlives zz", "c outlives a", [Unproven + "ref/(ref/i32 during b) during x.s"]
        },

        // A chain through two failed declarations' Origins, and a signature's well-formed input, a premise at its use, which forms no edge.
        {
            Cell + OpenBase + "struct D {a, b} : B<(C{x}, ref/(ref/i32 during b) during x.s, Missing)>\n    origin x.s == a\n" +
            "    public init() : base() => ()\n" +
            "    public let d: (C{y}, ref/(ref/i32 during x.s) during y.s, ref/(ref/i32 during y.s) during a, Missing)\n        origin y.s == a\n",
            [Unproven + "ref/(ref/i32 during y.s) during a"], ", Missing", string.Empty, [Unproven + "ref/(ref/i32 during b) during x.s"]
        },
        {
            Cell + OpenBase + "struct D {a, b} : B<(ref/C{x} during a, Missing)>\n    origin x.s == a\n    public init() : base() => ()\n" +
            "    public func m(self: ref/Self, p: ref/(ref/i32 during b) during x.s) => ()\n", [], "Missing", "i32", []
        },

        // An independent declaration row beside the failed one is D's published formation, proven at D's use (O-757 (A)).
        {
            Cell + "struct D {a, b}\n    public let c: (ref/C{x} during a, Missing)\n        origin x.s == a\n" +
            "    public let d: ref/(ref/i32 during b) during a\n",
            [], "Missing", "i32", []
        },
    };

    [Theory]
    [MemberData(nameof(DependentChains))]
    public void AChainThroughAnUnboundOriginIsJudgedBetweenItsFixedEnds(string source, string[] records, string written, string repair, string[] twinRecords)
    {
        Assert.Equal(records, OriginRecords(source + Main));
        Assert.Equal(twinRecords, OriginRecords(source.Replace(written, repair, StringComparison.Ordinal) + Main));
    }

    // A pair reached both ways with a premise one way is one record of the failing way, never an equality. The pair is D's published
    // formation (O-757 (A); o757 ruling 9.1, design §5), so the failed declaration records none, and its valid twin's use, whose own
    // premise is the declaration's clause, records the failing way, relating its relation.
    [Fact]
    public void AChainRecordNamesTheRelationThatFails()
    {
        var declaration = Cell + "struct D {a, b}\n    origin b outlives a\n    public let f: (" + Cycle + ")\n        origin x.s == zz\n        origin y.s == a\n";
        Assert.DoesNotContain(DiagnosticCorpus.Check(declaration + Main).Diagnostics, static x => x.Code == nameof(DiagnosticCode.UnprovenOriginRelation_Kd));
        var source = declaration.Replace("x.s == zz", "x.s == a", StringComparison.Ordinal) + UseOf("D", "ab", "    origin b0 outlives a0\n") + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(
            (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<D{z}>", "requires a0 outlives b0, which is not proven", "ref/(ref/i32 during y.s) during b"),
            (error.Code, Text(source, error.Span), error.Label, Text(source, Assert.Single(error.Related!).Span)));
    }

    // SPEC 23.1.2 (rule W, DECISIONS R7-M61; R7-E5 c2-con-3): a row with an Unbound end whose atom rests on a failed part reads only that
    // part, so its use rests on the part with no failure of its own: the use has no derived record, and the part's record is its cause.
    [Fact]
    public void ARowAtAnUnboundOriginRestsOnTheFailedPartWithoutARecord()
    {
        var c = MinimalEmissionTest.Analyze(Cell + "struct D {a, b}\n    public let c: (" + Chain + ", Missing)\n        origin x.s == a\n" + Main);
        var use = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<TypeKoto>(), static x => x.ToString() == "ref/(ref/i32 during b) during x.s");
        Assert.Equal((BindingState.Invalid, BindingFailure.None), (use.StateOf(), use.FailureOf()));
        Assert.DoesNotContain(c.Binding.DerivedIssues, x => ReferenceEquals(x.Node, use));
        Assert.Equal("Missing", c.SyntaxOf(Assert.Single(c.Binding.FailureCauses(use)!).Subject).ToString());
    }

    // A warm rebind judges a failed declaration's chains from reused storage: a pair reached both ways, two paths under nested
    // conditions, and a node with several records (two sources at one last edge; a meet's two failing operands at one Type occurrence).
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData(Cell + "struct D {a, b}\n    public let f: (" + Cycle + ")\n        origin x.s == zz\n        origin y.s == a\n")]
    [InlineData(Cell + "struct D<s/T> {a, b}\n    s is owner or ref\n    T is Copy\n    public let f: (" + Nested + ")\n        origin x.s == zz\n" +
        "        origin y.s == a\n")]
    [InlineData(Cell + "struct D {a, b, k}\n    public let c: (" + Chain + ", ref/(ref/i32 during k) during x.s, Missing)\n        origin x.s == a\n")]
    // Pair's meet is its published formation (O-757 (A); o757 ruling 9.1), so the row gains Pair's use: a signature's nested result,
    // which no premise covers and Binding judges (R4-M162), its two failing operands at one occurrence (a local's use, wr-use-i, is A5's).
    [InlineData("struct Pair {a, b, c}\n    public let x: ref/(ref/i32 during (b and c)) during a\n" +
        "func take(pa: ref/i32 during a0, pb: ref/i32 during b0, pc: ref/i32 during c0, make: () -> Option<Pair{z}>) -> ()\n" +
        "    origin z.a == a0\n    origin z.b == b0\n    origin z.c == c0\n    return\n")]
    public void AWarmRebindJudgesDependentChainsWithoutAllocating(string source)
    {
        var c = MirBuildTest.Compile(source + Main);
        Assert.Contains(c.Binding.Issues, static x => x.Code == DiagnosticCode.UnprovenOriginRelation_Kd);
        Assert.Equal(0, AllocationMeasurement.Measure(() => c.Binding.Bind(BindingMode.Final)));
    }

    // A rebind after edits of one compilation publishes a cold compile's Origin records, as the further records' kept lists are emptied
    // at each pass: a node with records removed, one with fewer, a new one with more, then the original program. A donor Type keeps its
    // own source's spans, so the records are compared without them, in order of their text. The Fields' relations are P's published
    // formation (O-757 (A); o757 ruling 9.1), so the records are its uses': each a signature's nested result (R4-M162, Binding's), one
    // record per failing operand of each Field's meet (SPEC 15.3.6), at `take`, which no premise covers, and at `keep`, whose premises
    // cover b0 and c0, so only d0 fails there; each edit's count states that a cold compile records them.
    [Fact]
    public void ARebindAfterEditsPublishesTheRecordsOfAColdCompile()
    {
        const string Two = "ref/(ref/i32 during (b and c)) during a";
        const string Three = "ref/(ref/i32 during (b and c and d)) during a";
        const string Valid = "ref/i32 during a";
        static string Use(string name, string premises) => $"func {name}(pa: ref/i32 during a0, pb: ref/i32 during b0, pc: ref/i32 during c0, " +
            $"pd: ref/i32 during d0, make: () -> Option<P{{z}}>) -> ()\n{premises}    origin z.a == a0\n    origin z.b == b0\n    origin z.c == c0\n" +
            "    origin z.d == d0\n    return\n";
        static string Source(string[] types) => $"struct P {{a, b, c, d}}\n    public let x: {types[0]}\n    public let y: {types[1]}\n" +
            Use("take", string.Empty) + Use("keep", "    origin b0 outlives a0\n    origin c0 outlives a0\n") + Main;
        static VariableKoto[] Fields(Compilation c) => [.. c.Kotonoha.RootKoto.NestedContainers.Single(static x => x.Name == "P").Members.OfType<VariableKoto>()];
        static string[] Records(Compilation c)
        {
            c.Binding.ReportDiagnostics();
            return [.. TestDiagnostics.Of(c)
                .Where(static x => x.Code is nameof(DiagnosticCode.UnprovenOriginRelation_Kd) or nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd))
                .Select(static x => $"{x.Code} {x.Message} {x.Label} {x.Note}").Order(StringComparer.Ordinal)];
        }

        var c = MirBuildTest.Compile(Source([Two, Three]));
        // Each edit's Field Types and its records: take's (3, 2, 5, 5) and keep's d0 (1, 0, 1, 1).
        (string[] Types, int Count)[] edits = [([Valid, Three], 4), ([Valid, Two], 2), ([Three, Two], 6), ([Two, Three], 6)];
        foreach (var (types, count) in edits)
        {
            var cold = MinimalEmissionTest.Analyze(Source(types), "Edit.kimi");
            var expected = Records(cold);
            Assert.Equal(count, expected.Length);
            Assert.All(expected, static x => Assert.StartsWith(Unproven, x, StringComparison.Ordinal));
            for (var i = 0; i < 2; i++)
            {
                var donor = ParseTestHelper.Detach(Fields(cold)[i].TypeKoto!, new CodeBlockKoto(cold.Kotonoha.RootKoto.CodeContext));
                Assert.True(KotoHelper.Replace(Fields(c)[i], Fields(c)[i].TypeKoto!, donor));
            }

            c.Bind();
            Assert.Equal(expected, Records(c));
        }
    }

    // The Origin relation records and located limits of a source, as "code span".
    private static string[] OriginRecords(string source)
        => [.. DiagnosticCorpus.Check(source).Diagnostics
                .Where(static x => x.Code is nameof(DiagnosticCode.UnprovenOriginRelation_Kd) or nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd) or
                nameof(DiagnosticCode.Unsupported_Kd))
            .Select(x => $"{x.Code} {Text(source, x.Span)}")];
}
