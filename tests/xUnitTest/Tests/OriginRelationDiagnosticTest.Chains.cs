// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

// SPEC 15.6.5, 23.1.2 (DECISIONS R4-M118, BU-62): a declaration's rows through an Origin its declaration's failure left unbound (a
// failed clause over an Origin that a function's header or a conformance clause of the Type declares; a slot of the Type's own header is declared whatever its
// clause's failure, SPEC 15.3.4: its relation is published and proven at the use) are judged by R4-M118's rule. Such a row is never judged itself; a
// chain through it is judged between its Fixed ends at its last edge, once per source and last edge; and one that starts or ends at it
// records nothing. A row the published premises at its use entail forms no edge.
// A Field's, a payload's and a base's relations are its declaration's published formation (O-757 (A), O-819 (B); o757 ruling 9.1, design
// §5): a valid twin records nothing at the declaration, and its use proves them (ADeclarationsPublishedConditionIsProvenAtItsUse).
public partial class OriginRelationDiagnosticTest
{
    private const string Cell = "struct C {origin s}\n    public let r: ref{s}/i32\n    public init(r: ref{s}/i32) => self.r = r\n";

    // A conformance clause of a Type declares the Origins that its Contract reference introduces (SPEC 15.3.4).
    private const string Conformed = "contract K<X>\n" + Cell;

    private const string OpenBase = "open struct B<T>\n    public init() => ()\n";

    // b >= x >= a.
    private const string Chain = "ref{a}/C{x}, ref{x}/ref{b}/i32";

    // c >= x >= y >= a.
    private const string Hops = "C{x}, C{y}, ref{x}/ref{c}/i32, ref{y}/ref{x}/i32, ref{a}/ref{y}/i32";

    // b >= x >= a and a >= y >= b: the pair (b, a) reached both ways.
    private const string Cycle = "C{x}, C{y}, ref{x}/ref{b}/i32, ref{a}/ref{x}/i32, " +
        "ref{y}/ref{a}/i32, ref{b}/ref{y}/i32";

    // b >= x >= a and b >= y >= a: one pair, two last edges.
    private const string Paths = "C{x}, C{y}, ref{x}/ref{b}/i32, ref{y}/ref{b}/i32, " +
        "ref{a}/ref{x}/i32, ref{a}/ref{y}/i32";

    // b >= x >= a and, only in s's borrow cases, b >= y >= a.
    private const string Nested = "C{x}, C{y}, ref{x}/ref{b}/i32, ref{y}/s{b}/T, " +
        "ref{a}/ref{x}/i32, ref{a}/ref{y}/i32";

    // c >= (x and k) >= a: one Dependent meet at two uses.
    private const string Shared = "C{x}, ref{x and k}/ref{c}/i32, ref{a}/ref{x and k}/i32";

    private const string Unproven = nameof(DiagnosticCode.UnprovenOriginRelation_Kd) + " ";

    /// <summary>Gets each failed form with its Origin records, and the repair that makes its twin with the twin's records.</summary>
    public static TheoryData<string, string[], string, string, string[]> DependentChains => new()
    {
        // A failed clause of a function's header leaves the result's x unbound, and mk's relations are the declaration's own (SPEC 15.3.4, 15.6.1): b >= a is
        // owed whatever x is, so it is reported at its last edge, once for each of two sources, through two Origins alike, and not where a clause proves
        // it. With x == a the twin owes the same relation, at the row that asks it.
        {
            Cell + "func f(pa: ref{origin a}/i32, pb: ref{origin b}/i32, mk: () -> Option<(" + Chain + ")>) -> Option<C{origin x}>\n    origin x outlives zz\n    return .None\n",
            [Unproven + "ref{a}/C{x}"], "x outlives zz", "x outlives a\n    origin a outlives x", [Unproven + "ref{x}/ref{b}/i32"]
        },
        {
            Cell + "func f(pa: ref{origin a}/i32, pb: ref{origin b}/i32, pc: ref{origin c}/i32, mk: () -> Option<(" + Chain + ", ref{x}/ref{c}/i32)>) -> Option<C{origin x}>\n" +
            "    origin x outlives zz\n    return .None\n",
            [Unproven + "ref{a}/C{x}", Unproven + "ref{a}/C{x}"], "x outlives zz", "x outlives a\n    origin a outlives x", [Unproven + "ref{x}/ref{b}/i32", Unproven + "ref{x}/ref{c}/i32"]
        },
        {
            Cell + "func f(pa: ref{origin a}/i32, pc: ref{origin c}/i32, mk: () -> Option<(" + Hops + ")>) -> Option<(C{origin x}, C{origin y})>\n" +
            "    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    return .None\n",
            [Unproven + "ref{y}/ref{x}/i32"], "x outlives zz", "x outlives a\n    origin a outlives x", [Unproven + "ref{x}/ref{c}/i32"]
        },
        {
            Cell + "func f(pa: ref{origin a}/i32, pb: ref{origin b}/i32, mk: () -> Option<(" + Chain + ")>) -> Option<C{origin x}>\n" +
            "    origin b outlives a\n    origin x outlives zz\n    return .None\n", [], "x outlives zz", "x outlives a\n    origin a outlives x", []
        },

        // A failed clause over an Origin that a conformance clause of D declares: b >= a holds whatever x is, so it is reported at its last edge. A failed Field Type
        // leaves none unbound: x is D's slot there.
        {
            Conformed + "struct D {origin a, origin b}\n    Self is K<C{origin x}>\n    origin x outlives zz\n    public let c: (" + Chain + ")\n", [Unproven + "ref{a}/C{x}"],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Cell + "struct D {origin a, origin b, origin x}\n    origin x outlives a\n    origin a outlives x\n    public let c: (" + Chain + ", Missing)\n", [],
            "Missing", "i32", []
        },

        // A row that only ends at the unbound Origin records nothing: a Field Type, a Case payload and an alias Type argument that failed.
        { Conformed + "struct D {origin a}\n    Self is K<C{origin x}>\n    origin x outlives zz\n    public let c: ref{a}/C{x}\n", [], "x outlives zz", "x outlives a\n    origin a outlives x", [] },
        { Conformed + "enum E {origin a}\n    Self is K<C{origin x}>\n    origin x outlives zz\n    One(ref{a}/C{x})\n    Two\n", [], "x outlives zz", "x outlives a\n    origin a outlives x", [] },
        {
            "alias H => (Outer<(ref{static}/C{static}, Missing)>{static}.Helpers)\n" + Cell +
            "struct Outer<T> {origin source}\n    public group Helpers\n        public func identity(value: T) -> T => value@move\n", [], "Missing", "i32", []
        },

        // Any number of hops, and a meet by MeetNode's rule: its fixed operand's edge is judged at once. The bound equality of y and a in a failed
        // clause's declaration substitutes (H11b-0 B1), so a chain's last edge is the one into `y`.
        {
            Conformed + "struct D {origin a, origin c}\n    Self is K<(C{origin x}, C{origin y})>\n    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Hops + ")\n", [Unproven + "ref{y}/ref{x}/i32"],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Conformed + "struct D {origin a, origin c}\n    Self is K<(C{origin x}, C{origin y})>\n    origin x outlives zz\n    origin y outlives zz\n    public let f: (" + Hops + ")\n", [Unproven + "ref{a}/ref{y}/i32"],
            "x outlives zz\n    origin y outlives zz", "x outlives a\n    origin a outlives x\n    origin y outlives a\n    origin a outlives y", []
        },
        {
            Conformed + "struct D {origin a, origin b, origin c}\n    Self is K<C{origin x}>\n    origin b outlives a\n    origin x outlives zz\n    public let f: (C{x}, ref{x}/ref{c}/i32, ref{a}/ref{x and b}/i32)\n", [Unproven + "ref{a}/ref{x and b}/i32"],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Conformed + "struct D {origin a, origin b}\n    Self is K<C{origin x}>\n    origin x outlives zz\n    public let f: (C{x}, ref{a}/ref{x and b}/i32)\n", [Unproven + "ref{a}/ref{x and b}/i32"],
            "x outlives zz", "x outlives static\n    origin static outlives x", []
        },
        {
            Conformed + "struct D {origin a, origin c, origin k}\n    Self is K<C{origin x}>\n    origin k outlives a\n    origin x outlives zz\n    public let f: (" + Shared + ")\n", [Unproven + "ref{a}/ref{x and k}/i32"],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Conformed + "struct D {origin a, origin k}\n    Self is K<C{origin x}>\n    origin x outlives zz\n    public let c: ref{a}/ref{a and k}/C{x}\n", [],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },

        // One record per source and last edge, never a pair merged: two sources at one edge, a pair reached both ways, two paths, and two
        // paths under nested Semantics conditions (a chain's condition is the OR of its rows').
        // A row of D's published formation (O-757 (A)) is judged at D's use, so a failed declaration keeps only the chains its rule judges.
        {
            Conformed + "struct D {origin a, origin b, origin k}\n    Self is K<C{origin x}>\n    origin x outlives zz\n    public let c: (" + Chain + ", ref{x}/ref{k}/i32)\n", [Unproven + "ref{a}/C{x}", Unproven + "ref{a}/C{x}"],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Conformed + "struct D {origin a, origin b}\n    Self is K<(C{origin x}, C{origin y})>\n    origin b outlives a\n    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Cycle + ")\n", [],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Conformed + "struct D {origin a, origin b}\n    Self is K<(C{origin x}, C{origin y})>\n    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Cycle + ")\n", [Unproven + "ref{a}/ref{x}/i32"],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Conformed + "struct D {origin a, origin b}\n    Self is K<(C{origin x}, C{origin y})>\n    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Paths + ")\n", [],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Conformed + "struct D<s/T> {origin a, origin b}\n    Self is K<(C{origin x}, C{origin y})>\n    s is owner or ref\n    T is Copy\n    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Nested + ")\n", [Unproven + "ref{a}/ref{x}/i32"],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        // dup-ap (o757 ruling 29 F2: a counted Q13 move with an open issue, R4-M118's chain judge): the chain through the Unbound x, whose
        // cause failed, is judged from b and, since the owned atom is stored (G2134), from OwnedOrigins(T) too: two records at its last edge.
        {
            Conformed + "struct D<s/T> {origin a, origin b}\n    Self is K<C{origin x}>\n    s is owner or ref\n    T is Copy\n    origin x outlives zz\n    public let c: (ref{a}/C{x}, ref{x}/s{b}/T)\n", [Unproven + "ref{a}/C{x}", Unproven + "ref{a}/C{x}"],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },

        // A failed clause's declaration keeps its bound clauses (H11b-0 B1): `b outlives a` proves the first; in the second the bound equality of
        // x and a substitutes, so it publishes its twin's relation, as a base's chain does (O-819 (B)).
        {
            Conformed + OpenBase + "struct D {origin a, origin b} : B<(" + Chain + ")>\n    Self is K<C{origin x}>\n    origin b outlives a\n    origin x outlives zz\n    public init() : base() => ()\n", [],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },
        {
            Conformed + OpenBase + "struct D {origin a, origin b, origin c} : B<(" + Chain + ")>\n    Self is K<C{origin x}>\n    origin x outlives a\n    origin a outlives x\n    origin c outlives zz\n    public init() : base() => ()\n", [],
            "c outlives zz", "c outlives a", []
        },

        // A chain through two Origins whose clauses failed, by a base's row and a Field's, and a signature's well-formed input, a premise at its use, which forms no edge.
        {
            Conformed + OpenBase + "struct D {origin a, origin b} : B<(C{x}, ref{x}/ref{b}/i32)>\n    Self is K<(C{origin x}, C{origin y})>\n    origin x outlives zz\n    origin y outlives zz\n    public init() : base() => ()\n    public let d: (C{y}, ref{y}/ref{x}/i32, ref{a}/ref{y}/i32)\n", [Unproven + "ref{a}/ref{y}/i32"],
            "x outlives zz\n    origin y outlives zz", "x outlives a\n    origin a outlives x\n    origin y outlives a\n    origin a outlives y", []
        },
        {
            Conformed + OpenBase + "struct D {origin a, origin b} : B<ref{a}/C{x}>\n    Self is K<C{origin x}>\n    origin x outlives zz\n    public init() : base() => ()\n    public func m(self: ref/Self, p: ref{x}/ref{b}/i32) => ()\n", [],
            "x outlives zz", "x outlives a\n    origin a outlives x", []
        },

        // An independent declaration row beside the failed one is D's published formation, proven at D's use (O-757 (A)).
        {
            Conformed + "struct D {origin a, origin b}\n    Self is K<C{origin x}>\n    origin x outlives zz\n    public let c: ref{a}/C{x}\n    public let d: ref{a}/ref{b}/i32\n",
            [], "x outlives zz", "x outlives a\n    origin a outlives x", []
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
        var declaration = Cell + "struct D {origin a, origin b, origin x, origin y}\n    origin b outlives a\n    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Cycle + ")\n";
        Assert.DoesNotContain(DiagnosticCorpus.Check(declaration + Main).Diagnostics, static x => x.Code == nameof(DiagnosticCode.UnprovenOriginRelation_Kd));
        var source = declaration.Replace("x outlives zz", "x outlives a\n    origin a outlives x", StringComparison.Ordinal) + UseOf("D", "ab", "    origin b0 outlives a0\n") + Main;
        var error = Assert.Single(DiagnosticCorpus.Check(source).Diagnostics);
        Assert.Equal(
            (nameof(DiagnosticCode.UnprovenOriginRelation_Kd), "Option<D{a: a0, b: b0}>", "requires a0 outlives b0, which is not proven", "ref{b}/ref{y}/i32"),
            (error.Code, Text(source, error.Span), error.Label, Text(source, Assert.Single(error.Related!).Span)));
    }

    // SPEC 23.1.2 (rule W, DECISIONS R7-M61; R7-E5 c2-con-3): a row with an Unbound end whose atom rests on a failed part reads only that
    // part, so its use rests on the part with no failure of its own: the use has no derived record, and the part's record is its cause.
    [Fact]
    public void ARowAtAnUnboundOriginRestsOnTheFailedPartWithoutARecord()
    {
        var c = MinimalEmissionTest.Analyze(Cell + "func f(pa: ref{origin a}/i32, pb: ref{origin b}/i32, mk: () -> Option<(" + Chain + ")>) -> Option<C{origin x}>\n    origin x outlives zz\n    return .None\n" + Main);
        var use = Assert.Single(KotoTree.Walk(c.Kotonoha.RootKoto).OfType<TypeKoto>(), static x => x.ToString() == "ref{x}/ref{b}/i32");
        Assert.Equal((BindingState.Invalid, BindingRequirement.None), (use.StateOf(), use.FailureOf()));
        Assert.DoesNotContain(c.Binding.DerivedIssues, x => ReferenceEquals(x.Node, use));
        Assert.Equal("zz", c.SyntaxOf(Assert.Single(c.Binding.FailureCauses(use)!).Subject).ToString());
    }

    // A warm rebind judges a failed declaration's chains from reused storage: a pair reached both ways, two paths under nested
    // conditions, and a node with several records (two sources at one last edge; a meet's two failing operands at one Type occurrence).
    [Theory]
    [Trait("Purpose", "Allocation")]
    [InlineData(Conformed + "struct D {origin a, origin b}\n    Self is K<(C{origin x}, C{origin y})>\n    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Cycle + ")\n")]
    [InlineData(Conformed + "struct D<s/T> {origin a, origin b}\n    Self is K<(C{origin x}, C{origin y})>\n    s is owner or ref\n    T is Copy\n" +
        "    origin x outlives zz\n    origin y outlives a\n    origin a outlives y\n    public let f: (" + Nested + ")\n")]
    [InlineData(Conformed + "struct D {origin a, origin b, origin k}\n    Self is K<C{origin x}>\n    origin x outlives zz\n    public let c: (" + Chain + ", ref{x}/ref{k}/i32)\n")]
    // Pair's meet is its published formation (O-757 (A); o757 ruling 9.1), so the row gains Pair's use: a signature's nested result,
    // which no premise covers and Binding judges (R4-M162), its two failing operands at one occurrence (a local's use, wr-use-i, is A5's).
    [InlineData("struct Pair {origin a, origin b, origin c}\n    public let x: ref{a}/ref{b and c}/i32\n" +
        "func take(pa: ref{origin a0}/i32, pb: ref{origin b0}/i32, pc: ref{origin c0}/i32, make: () -> Option<Pair{a: a0, b: b0, c: c0}>) -> ()\n" +
        "    return\n")]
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
        const string Two = "ref{a}/ref{b and c}/i32";
        const string Three = "ref{a}/ref{b and c and d}/i32";
        const string Valid = "ref{a}/i32";
        static string Use(string name, string premises) => $"func {name}(pa: ref{{origin a0}}/i32, pb: ref{{origin b0}}/i32, pc: ref{{origin c0}}/i32, " +
            $"pd: ref{{origin d0}}/i32, make: () -> Option<P{{a: a0, b: b0, c: c0, d: d0}}>) -> ()\n{premises}    return\n";
        static string Source(string[] types) => $"struct P {{origin a, origin b, origin c, origin d}}\n    public let x: {types[0]}\n    public let y: {types[1]}\n" +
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
