// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>Core's publisher of MIR records (R6-check H3-2, design 3.1-3.4; DECISIONS R5-M184): one <c>MirReport.Merged</c> problem per
/// <c>Compilation.Publish</c> call, its key form, condition, causes and broken contracts, observed in the published diagnostics.</summary>
public sealed class MirPublicationTest
{
    // A valid program whose for expansion synthesizes sibling patterns with the loop's span (MirRecordsAtOneLocationAreOneProblem).
    private const string Valid =
        "func sum(values: ref/Array<i32>) -> i32\n    var total = 0\n    for value in values\n        total += value\n    return total\n" +
        "public func main() => ()\n";

    // PropertyBindingTest's x1: a stored Field whose inferred header failed (an unresolved initializer), so a use of it rests on the
    // header's record (DECISIONS BU-105).
    private const string ClosureView = "struct View {origin source}\n    public let data: ref{source}/i32\n" +
        "    public let cb: Missing = missingName\n    public init(data: ref{source}/i32) => self.data = data\n\n" +
        "func f(r: ref/i32) -> i32\n    let view = View.init(r)\n";

    private static readonly DiagnosticRequirement Moved = DiagnosticRequirement.Ownership(OwnershipRequirement.PossiblyMovedUse);
    private static readonly DiagnosticRequirement Limit = DiagnosticRequirement.Ownership(OwnershipRequirement.Unsupported);
    private static readonly DiagnosticRequirement Depth = DiagnosticRequirement.Ownership(OwnershipRequirement.DepthLimit);

    // DIAGNOSTICS §12's A6 fact tables (2g-7, Z21), the two whose header's first cell is Fact: per row its kinds (every backticked name of
    // its first cell) and, unless its third cell starts "None:", that cell split at its first ": ", the related location's role (the
    // backticked name before it) and wording (the text after it).
    private static readonly Lazy<(ProblemFactKind[] Kinds, string[]? Related)[]> FactRows = new(static () =>
        [.. MirAnalysisTest.DiagnosticsRows(static x => x.StartsWith("| Fact |", StringComparison.Ordinal)).Select(static x => (
            MirAnalysisTest.Names(x[0]).Select(static y => Enum.Parse<ProblemFactKind>(y)).ToArray(),
            x[2].StartsWith("None:", StringComparison.Ordinal) ? null : x[2].Split(": ", 2)))]);

    // The fact kinds whose row relates a location, with its role and wording (FactRows).
    public static TheoryData<byte, string, string> SiteFacts
        => [.. FactRows.Value.Where(static x => x.Related is not null).SelectMany(static x => x.Kinds.Select(k => ((byte)k, MirAnalysisTest.Names(x.Related![0]).Single(), x.Related![1])))];

    // The programs of ARejectedPartHasNoBrokenContract: what each has wrong with its SPEC rule, its text and its records.
    public static TheoryData<string, string, string> RejectedParts => new()
    {
        {
            "three counters are set at once (13.7.1)",
            """
            func reset() -> i32
                var a = 0
                var b = 0
                var c = 0
                a = b = c = 1
                return a + b + c
            public func main() => ()
            """,
            "TypeMismatch_Kd: a = b = c = 1"
        },
        {
            "a label stands before a declaration (14.4)",
            """
            func f() -> i32
                label start: let n = 1
                return n
            public func main() => ()
            """,
            "LabelTargetExpected_Kd: label start: let n = 1"
        },
        {
            "an item's associated Type is mistyped (9.7)",
            """
            contract Source
                associate Item
            struct Count
                Self is Source
                associate Item is i23
            func use(x: Option<Count.(Source).Item>) -> Option<i32>
                let y = try x@move
                return .Some(1)
            public func main() => ()
            """,
            "UnresolvedBinding_Kd: associate Item is i23"
        },
        {
            "a digit too many follows the target (F.9.1)",
            """
            struct Counter
                public var stored: i32
                public var count: i32
                    get() => self.stored
                    set(value: i32) => self.stored = value
            func f(counter: uniq/Counter)
                ((counter.count) 2) += 1
            public func main() => ()
            """,
            "ExpectedSyntax_Kd: ((counter.count) 2) += 1"
        },
        {
            "a struct says twice what its end does (6.1.2)",
            """
            struct File
                var n: i32
                public init() => self.n = 1
                drop => Console.writeLine("closed")
                drop => Console.writeLine("closed again")
            public func main() => ()
            """,
            "DuplicateBinding_Kd: drop => Console.writeLine(\"closed again\")"
        },
        {
            "a drop stands in a conformance's block (8.8.1)",
            """
            contract Closable
            struct Handle<T>
                var value: T
                public init(value: T) => self.value = value@move
                Self is Closable when T is Copy
                    drop => Console.writeLine("closed")
            public func main() => ()
            """,
            "InvalidConstraint_Kd: drop => Console.writeLine(\"closed\")"
        },
        {
            "the base is not open (6.2.2)",
            """
            struct Animal
                public init() => ()
                public func age(self) -> i32 => 1
            struct Dog : Animal
                public init() : base() => ()
                public func next(self) -> i32 => self.age() + 1
            public func main() => ()
            """,
            "InvalidTypeFormation_Kd: struct Dog : Animal"
        },
        {
            "a tag's two conformances to one Contract (8.9.1)",
            """
            contract Keyed
                associate Key
            struct Tag<N, V>
                public init() => ()
                Self is Keyed when N is i32
                    associate Keyed.Key is V
                Self is Keyed when N is string
                    associate Keyed.Key is i32
            struct Cell<Q>
                Q is Keyed
                public var key: Q.Key
                public init(key: Q.Key) => self.key = key@move
            func store<S, N>(cell: uniq/S, key: i32)
                N is i32
                S is Cell<Tag<N, i32>>
                cell@follow.key = key
            public func main() => ()
            """,
            "DuplicateBinding_Kd: Self is Keyed when N is string"
        },
        {
            "a directive among a match's arms (19.1, 9.5)",
            """
            func sign(number: i32) -> i32
                match numbr
                    #if os == "windows"
                        _ => 1
            public func main() => ()
            """,
            "UnresolvedBinding_Kd: match numbr | MisplacedSyntax_Kd: #if os == \"windows\""
        },
        {
            "an endless loop has an exit (14.9.2)",
            """
            func serve(stopped: bool)
                let done: Never = loop
                    if stopped => exit 1
            public func main() => ()
            """,
            "TypeMismatch_Kd: if stopped => exit 1"
        },
        {
            "a match's last arm is written else (14.8, F.10.2)",
            """
            func small(size: i32) -> bool => size < 10
            func any(size: i32) -> bool => true
            func rule(level: i32) -> (i32) -> bool
                return match level
                    0 => small
                    else => any
            public func main() => ()
            """,
            "ExpectedSyntax_Kd: else => any"
        },
        {
            "an else has no arrow (14.7, F.10.2)",
            """
            func small(size: i32) -> bool => size < 10
            func any(size: i32) -> bool => true
            func rule(strict: bool) -> (i32) -> bool
                return if strict => small else any
            public func main() => ()
            """,
            "ExpectedSyntax_Kd: return if strict => small else any"
        },
    };

    // Design 3.2: a located problem (a record class, or a code of category Unsupported, Resource or Internal without Arguments) is keyed by
    // its location, so one at each sibling of a for expansion is one record at the loop.
    [Fact]
    public void ALocatedProblemIsKeyedByItsLocation()
    {
        var (c, program) = Program(Valid);
        var loop = KotoTree.Walk(c.Kotonoha.RootKoto).OfType<ForKoto>().Single();
        foreach (var arm in HirTables.Iteration(loop)!.Match.Arms)
        {
            var site = SourceRef.Of(arm.Pattern);
            program.Report(site, DiagnosticCode.Unsupported_Kd);
            program.Report(site, DiagnosticCode.OversizedLayout_Kd, MirRecordClass.Collection);
            program.Problems.Add(MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, Limit, site));
            program.Problems.Add(Found(DiagnosticCode.OwnershipDepthLimit_Kd, Depth, site));
            program.Problems.Add(new(DiagnosticCode.InternalInvariant_Kd, DiagnosticRequirement.Ownership(OwnershipRequirement.Internal), site, 0, 0b01));
        }

        Assert.Equal(10, Publish(c, program));
        var errors = Errors(c);
        Assert.All(errors, x => Assert.Equal(loop.Span, x.Span));
        Assert.Equal(
            ["InternalInvariant_Kd", "OversizedLayout_Kd", "OwnershipDepthLimit_Kd", "Unsupported_Kd", "Unsupported_Kd"],
            errors.Select(static x => x.Code).Order(StringComparer.Ordinal));
    }

    // Design 3.2 (Q-R4-4): any other problem is keyed by its subject with its Ordinal as the condition, so two relations at one subject are
    // two records (conditions 0 and 1); a located code's two Reasons at one subject are one record.
    [Fact]
    public void TwoRelationsAtOneSubjectAreTwoConditions()
    {
        var (c, program) = Program(Valid);
        var site = Site(c, Valid, "return total");
        var relation = DiagnosticRequirement.Ownership(OwnershipRequirement.UnprovenOrigin);
        var equality = new MirReason(null, null, true);
        program.Problems.Add(Found(DiagnosticCode.UnsatisfiedOriginRelation_Kd, relation, site));
        program.Problems.Add(MirProblem.WithoutBody(DiagnosticCode.UnsatisfiedOriginRelation_Kd, relation, site) with { Reason = equality });
        program.Problems.Add(Found(DiagnosticCode.Unsupported_Kd, Limit, site));
        program.Problems.Add(MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, Limit, site) with { Reason = equality });
        Assert.Equal([0, 1, 0, 1], program.Problems.Merged.ToArray().Select(static x => x.Ordinal));
        Publish(c, program);
        Assert.Equal(
            [("UnsatisfiedOriginRelation_Kd", "return total"), ("UnsatisfiedOriginRelation_Kd", "return total"), ("Unsupported_Kd", "return total")],
            Errors(c).Select(static x => (x.Code, x.Text)).Order());
    }

    // Design 3.4: a MIR cause names its problem by the key KeyOf gives, the subject's or the location's, so a derived problem is suppressed
    // when its cause publishes; published alone, it is PrerequisiteUnavailable_Kd.
    [Fact]
    public void ADerivedProblemNamesItsMirCausesKey()
    {
        foreach (var causes in new[] { true, false })
        {
            var (c, program) = Program(Valid);
            var (subject, located) = (Site(c, Valid, "return total"), Site(c, Valid, "var total = 0"));
            var (step, zero) = (Site(c, Valid, "total += value"), Site(c, Valid, "0"));
            program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, subject));
            program.Problems.Add(Found(DiagnosticCode.Unsupported_Kd, Limit, located));
            program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, step), [new(ProblemFactKind.Cause, subject, 0)]);
            program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, zero), [new(ProblemFactKind.Cause, located, 1)]);
            for (var i = causes ? 0 : 2; i < program.Problems.Merged.Length; i++)
            {
                c.Publish(program, i);
            }

            (string, string?)[] expected = causes ? [("MovedPlace_Kd", "return total"), ("Unsupported_Kd", "var total = 0")]
                : [("PrerequisiteUnavailable_Kd", "0"), ("PrerequisiteUnavailable_Kd", "total += value")];
            Assert.Equal(expected, Errors(c).Select(static x => (x.Code, x.Text)).Order());
        }
    }

    // Design 3.4, 5 (synthetic, before 2g-1): a Binding cause (-1) names Binding's causes at its site, so its problem is suppressed by
    // Binding's Error; at a node Binding resolved it has none, a broken contract: InternalInvariant_Kd at the subject.
    [Fact]
    public void ABindingCauseIsBindingsFailureCauses()
    {
        const string Source = "func f() -> i32\n    let a = 1\n    return missing\n";
        var c = CompilationTestHelper.Parse(Source, "Hello.kimi");
        Assert.False(c.Bind().IsComplete);
        c.Binding.ReportDiagnostics();
        var program = new MirProgram();
        var (failed, resolved) = (Site(c, Source, "missing"), Site(c, Source, "1"));
        program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, Site(c, Source, "let a = 1")), [new(ProblemFactKind.Cause, failed, -1)]);
        program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, Site(c, Source, "return missing")), [new(ProblemFactKind.Cause, resolved, -1)]);
        Publish(c, program);
        Assert.Equal(
            [("InternalInvariant_Kd", "return missing"), ("UnresolvedBinding_Kd", "missing")],
            Errors(c).Select(static x => (x.Code, x.Text)).Order());
    }

    // Design 3.2 (N3), 3.3 (N1): a located problem carries no fact, and the fact table has a row for every kind it meets; a located problem
    // with a fact, a Cause too, and a fact of a kind without a row are broken contracts: InternalInvariant_Kd at the subject under
    // Ownership.Internal, as MirReport's defects, so it is one record with an analysis InternalInvariant_Kd there, and the problem itself
    // is not published.
    [Fact]
    public void AFactThePublisherCannotPublishIsABrokenContract()
    {
        var (c, program) = Program(Valid);
        var anchor = Site(c, Valid, "var total = 0");
        var defect = DiagnosticRequirement.Ownership(OwnershipRequirement.Internal);
        program.Problems.Add(Found(DiagnosticCode.InternalInvariant_Kd, defect, Site(c, Valid, "return total")));
        program.Problems.Add(Found(DiagnosticCode.Unsupported_Kd, Limit, Site(c, Valid, "return total")), [new(ProblemFactKind.Anchor, anchor)]);
        program.Problems.Add(Found(DiagnosticCode.OwnershipDepthLimit_Kd, Depth, Site(c, Valid, "total += value")), [new(ProblemFactKind.Cause, anchor, 0)]);
        var zero = Site(c, Valid, "0");
        program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, zero), [new((ProblemFactKind)byte.MaxValue, anchor)]);
        Publish(c, program);
        Assert.Equal(
            [("InternalInvariant_Kd", "0"), ("InternalInvariant_Kd", "return total"), ("InternalInvariant_Kd", "total += value")],
            Errors(c).Select(static x => (x.Code, x.Text)).Order());
    }

    // R7-E1 (C-103): Binding's fact kinds have no row in the MIR publisher, so a MIR record carrying one is a broken contract.
    [Theory]
    [InlineData((byte)ProblemFactKind.Actual)]
    [InlineData((byte)ProblemFactKind.Expected)]
    [InlineData((byte)ProblemFactKind.Span)]
    [InlineData((byte)ProblemFactKind.ActualForm)]
    [InlineData((byte)ProblemFactKind.ExpectedForm)]
    [InlineData((byte)ProblemFactKind.Operand)]
    [InlineData((byte)ProblemFactKind.Terminal)]
    [InlineData((byte)ProblemFactKind.Constraint)]
    [InlineData((byte)ProblemFactKind.OriginRecord)]
    [InlineData((byte)ProblemFactKind.Related)]
    [InlineData((byte)ProblemFactKind.Count)]
    [InlineData((byte)ProblemFactKind.Reason)]
    [InlineData((byte)ProblemFactKind.Key)]
    [InlineData((byte)ProblemFactKind.Instance)]
    [InlineData((byte)ProblemFactKind.Checked)]
    public void AMirRecordCarryingABindingKindIsABrokenContract(byte kind)
    {
        var (c, program) = Program(Valid);
        var (subject, site) = (Site(c, Valid, "return total"), Site(c, Valid, "var total = 0"));
        program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, subject), [new((ProblemFactKind)kind, site)]);
        Publish(c, program);
        var error = Assert.Single(Errors(c));
        Assert.Equal(("InternalInvariant_Kd", "return total"), (error.Code, error.Text));
    }

    // SPEC 23.1.2 (DECISIONS R5-M151; PLAN G1475, G1793, G3273, G3760): in a program that Binding rejects, a broken contract that MIR meets
    // rests on the rejected part, so only Binding's record is published. One everyday program a kind of construction record, validator
    // finding and A1's broken invariant (RejectedParts), each with a published InternalInvariant_Kd beside its record before
    // MirReport.BindingIncomplete.
    [Theory]
    [MemberData(nameof(RejectedParts))]
    public void ARejectedPartHasNoBrokenContract(string form, string program, string records)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, records);

    // Design 3.3 (DIAGNOSTICS' A6 fact tables, SiteFacts; Z21): a fact naming a site is a related location with its role and wording.
    [Theory]
    [MemberData(nameof(SiteFacts))]
    public void ASiteFactIsARelatedLocation(byte kind, string role, string label)
    {
        var (c, program) = Program(Valid);
        var (subject, site) = (Site(c, Valid, "return total"), Site(c, Valid, "var total = 0"));
        program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, subject), [new((ProblemFactKind)kind, site)]);
        Publish(c, program);
        var record = Assert.Single(Records(c));
        Assert.Equal(nameof(DiagnosticCode.MovedPlace_Kd), record.Code);
        var related = Assert.Single(record.Related!);
        Assert.Equal((role, "var total = 0", label), (related.Role, Text(Valid, related.Span), related.Label));
    }

    // DIAGNOSTICS §12's A6 fact tables (Z21): every fact kind a MIR recording rule writes (Anchor to Cause, ProblemFact's contract) has
    // exactly one row, and no Binding kind has one.
    [Fact]
    public void EachMirFactKindHasOneA6FactRow()
        => Assert.Equal(
            Enum.GetValues<ProblemFactKind>().Where(static x => x <= ProblemFactKind.Cause), FactRows.Value.SelectMany(static x => x.Kinds).Order());

    // Design 3.3: a storage limit's Required, Limit and Table facts are OwnershipStorageLimit_Kd's requiredBytes, limitBytes and table.
    [Fact]
    public void AStorageLimitsFactsAreItsArgumentsAndTable()
    {
        var (c, program) = Program(Valid);
        var body = Site(c, Valid, "return total");
        var problem = Found(DiagnosticCode.OwnershipStorageLimit_Kd, DiagnosticRequirement.Ownership(OwnershipRequirement.StorageLimit), body);
        var table = (long)MirStorageTable.Loans;
        program.Problems.Add(
            problem, [new(ProblemFactKind.Required, body, 4096), new(ProblemFactKind.Limit, body, 1024), new(ProblemFactKind.Table, body, table)]);
        Publish(c, program);
        var record = Assert.Single(Records(c));
        Assert.Equal(nameof(DiagnosticCode.OwnershipStorageLimit_Kd), record.Code);
        Assert.Equal([("requiredBytes", "4096"), ("limitBytes", "1024"), ("table", "Loans")], record.Reason!.Select(static x => (x.Name, x.Value)));
    }

    // Design 3.3 (R7-T1; the Middle's P1): a problem's facts publish whatever its class, a Limit fact as its code's last argument and a
    // Required fact the one before it, so a collection record's TypeHeightLimit_Kd carries its limit at its subject, as an analysis
    // problem's does; a fact its code's catalog row has no argument slot for (a Required beside TypeHeightLimit_Kd's one argument, a Limit
    // for MovedPlace_Kd, which takes none) is a broken contract: InternalInvariant_Kd at the subject.
    [Theory]
    [InlineData((int)MirRecordClass.Collection, "TypeHeightLimit_Kd", false, "TypeHeightLimit_Kd limit=8192")]
    [InlineData(MirProblem.NoBody, "TypeHeightLimit_Kd", false, "TypeHeightLimit_Kd limit=8192")]
    [InlineData((int)MirRecordClass.Collection, "TypeHeightLimit_Kd", true, "InternalInvariant_Kd")]
    [InlineData(MirProblem.NoBody, "MovedPlace_Kd", false, "InternalInvariant_Kd")]
    public void ALimitFactIsItsCodesLastArgument(int body, string code, bool required, string record)
    {
        var (c, program) = Program(Valid);
        var subject = Site(c, Valid, "return total");
        var limit = new ProblemFact(ProblemFactKind.Limit, subject, 8192);
        program.Problems.Add(
            new(Enum.Parse<DiagnosticCode>(code), DiagnosticRequirement.ControlFlow, subject, body, MirProblem.NoBodyViews),
            required ? [new(ProblemFactKind.Required, subject, 1), limit] : [limit]);
        Publish(c, program);
        var published = Assert.Single(Records(c));
        var reason = published.Reason?.Select(static x => $" {x.Name}={x.Value}") ?? [];
        Assert.Equal((record, "return total"), (published.Code + string.Concat(reason), Text(Valid, published.Span)));
    }

    // Design 3.3 (Q-BU-1): an Origin problem's Relation fact is Binding.OriginRelationFacts' evidence, from its C1-F4 row (a fit, with its
    // destination); a containment edge (-1) has no row: wellFormed, without a destination.
    [Fact]
    public void ARelationFactIsTheOriginRelationsEvidence()
    {
        const string Source = "func bad(x: ref/i32) -> ref{x}/i32\n    let local: i32 = 1\n    return local@ref\npublic func main() => ()\n";
        var c = MirBuildTest.Compile(Source);
        var program = c.BuildMir();
        var refuted = Index(program, DiagnosticCode.UnsatisfiedOriginRelation_Kd);
        var problem = program.Problems.All[program.Problems.Members(refuted)[0]];
        var edge = Site(c, Source, "let local: i32 = 1");
        program.Problems.Add(problem with { Subject = edge }, [new(ProblemFactKind.Relation, edge, -1)]);
        c.Publish(program, refuted);
        c.Publish(program, program.Problems.Merged.Length - 1);
        Assert.Equal(
            [
                ("let local: i32 = 1", "relation longer shorter source", "wellFormed"),
                ("local@ref", "relation longer shorter source destination", "fit"), // At the value (R7-O1 H).
            ],
            Records(c).Select(x => (Text(Source, x.Span), string.Join(' ', x.Reason!.Select(static r => r.Name)), x.Reason!.Single(IsSource).Value)).Order());

        static bool IsSource(DiagnosticValue value) => value.Name == "source";
    }

    // Design 3.3 (BU-82): the case text is Binding.CaseFact's over each member's views, bits of its body's views (MirProblem), so every view
    // (MirCases.Every) is every case, which names none; it is given only when every member gives the same text, and a NoBody member gives
    // none.
    [Fact]
    public void TheCaseTextIsTheMembersViews()
    {
        const string Source = "func f<s/T>(value: s/T, x: T) -> ()\n    s is owner or uniq\n    T is Copy\n    var v = value@move\n    let local = v\n" +
            "    v@follow = x\n    _ = local@follow\npublic func main() -> ()\n    var n: i32 = 1\n    f(n, 9)\n";
        var c = MirBuildTest.Compile(Source);
        var program = c.BuildMir();
        var bodies = program.Bodies.ToArray().Where(static x => x.Source.Module == 0).ToArray();
        var (f, main) = (bodies.Single(static x => x.Binders.Count > 0).Ordinal, bodies.First(static x => x.Binders.Count == 0).Ordinal);
        var start = program.Problems.Merged.Length;
        Add("var v = value@move", (f, MirCases.Every(program.Body(f))));
        Add("let local = v", (f, 0b10));
        Add("_ = local@follow", (f, 0b10), (main, 0b01));
        Add("f(n, 9)", (f, 0b10), (MirProblem.NoBody, MirProblem.NoBodyViews));
        for (var i = start; i < program.Problems.Merged.Length; i++)
        {
            c.Publish(program, i);
        }

        Assert.Equal(
            [
                ("_ = local@follow", null, null), ("f(n, 9)", null, null), ("let local = v", "s = uniq", "the Semantics binding s"),
                ("var v = value@move", null, null),
            ],
            Records(c).Select(x => (Text(Source, x.Span), x.Reason?.Single().Value, x.Related?.SingleOrDefault(IsDeclaration)?.Label)).Order());

        void Add(string subject, params (int Body, ulong Views)[] members)
        {
            foreach (var (body, views) in members)
            {
                program.Problems.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, Site(c, Source, subject), body, views));
            }
        }

        static bool IsDeclaration(DiagnosticRelated related) => related.Role == "declaration";
    }

    // Design 5 (BU-2's four shapes, synthetic before 2g-1): where Binding leaves the node it reports at resolved and nothing rejected it (a
    // rejected assignment target, a resolved recovery node), the node has no RestingCauses, so a Binding cause there is a broken contract:
    // InternalInvariant_Kd at the subject. An unreadable char literal rests on its own lexical record (DECISIONS Z16's gap row; fail-before:
    // InternalInvariant_Kd), which suppresses the problem, as a Field selection whose header failed rests on its record (DECISIONS
    // BU-105), so its cause names that record and the problem is suppressed by it.
    [Theory]
    [InlineData("public func main()\n    let x = 1\n    x = 2\n", "x = 2", "x", false)]
    [InlineData(ClosureView + "    let c = view.cb\n    return 1\npublic func main() => ()\n", "return 1", "view.cb", true)]
    [InlineData("public func main()\n    let t = (1, 2\n", "let t = (1, 2", "(1, 2", false)]
    [InlineData("public func main()\n    let c = 'ab'\n", "let c = 'ab'", "'ab'", true)]
    public void ABindingCauseNamesBindingsCausesAtItsSite(string source, string subject, string site, bool sited)
    {
        var c = CompilationTestHelper.Parse(source, "Hello.kimi");
        c.Bind();
        c.Binding.ReportDiagnostics();
        var before = Errors(c).Length;
        var program = new MirProgram();
        var at = Node(c, source, site);
        Assert.Equal(sited, c.Binding.RestingCauses(at) is not null);
        program.Problems.Add(Found(DiagnosticCode.MovedPlace_Kd, Moved, Site(c, source, subject)), [new(ProblemFactKind.Cause, SourceRef.Of(at), -1)]);
        Publish(c, program);
        var added = Errors(c).Where(static x => x.Code is nameof(DiagnosticCode.InternalInvariant_Kd) or nameof(DiagnosticCode.PrerequisiteUnavailable_Kd));
        (string, string?)[] expected = sited ? [] : [(nameof(DiagnosticCode.InternalInvariant_Kd), subject)];
        Assert.Equal(expected, added.Select(static x => (x.Code, x.Text)));
        Assert.Equal(before + (sited ? 0 : 1), Errors(c).Length);
    }

    // DIAGNOSTICS 4.3, DECISIONS R5-M186: a Binding cause (-1) at a node of Binding's guess rule names Binding.RestingCauses there, so A3's
    // problem at a guessed failure body is PrerequisiteUnavailable_Kd in its partition: at a body the parser supplied, its syntax Error's
    // key, which explains it alone; at an unresolved call, the call's Binding causes; at a local's declared Name, whose initializer
    // failed, that initializer's (SPEC 23.1.2, rule W; R7-E5 c4-node: the Name names it), here the hole's syntax Error.
    [Theory]
    [InlineData("let a = 1\nrequire a == 1 else\nlet b = 2\n", "MissingSyntax_Kd ")]
    [InlineData("let a = 1\nrequire a == 1 else => missing()\n", "UnresolvedBinding_Kd missing")]
    [InlineData(
        "let a = 1\nrequire a == 1 else\n    let y = f(1,, 2)\nfunc f(a: i32, b: i32) -> i32 => a\n",
        "ExpectedSyntax_Kd ,")]
    public void ABindingCauseAtAGuessIsTheGuessRulesCause(string source, string errors)
    {
        var c = MinimalEmissionTest.Analyze(source);
        c.Binding.ReportDiagnostics();
        var program = c.BuildMir();
        var merged = Index(program, DiagnosticCode.RequireFallthrough_Kd);
        Assert.All(program.Problems.MergedFacts(merged).ToArray(), static x => Assert.Equal((ProblemFactKind.Cause, -1L), (x.Kind, x.Value)));
        c.Publish(program, merged);
        var derived = Assert.Single(c.Diagnostics.Finalize(DiagnosticPartition.ControlFlow, DiagnosticPartition.ControlFlow).Diagnostics);
        Assert.Equal(nameof(DiagnosticCode.PrerequisiteUnavailable_Kd), derived.Code);
        Assert.Equal(errors, string.Join("; ", Errors(c).Select(static x => $"{x.Code} {x.Text}").Order(StringComparer.Ordinal)));
    }

    // H0a 5.2 (A; PLAN G128; R7-T1): where one call meets G128's bound, A5's OwnershipDepthLimit_Kd alone publishes at Chain<i32>'s
    // need(c@move), the collector reading no storage verdict (before R7-T1: its Unsupported_Kd beside it, two located records of one
    // implementation bound); the collector's record is the value's growing drop glue at need's parameter (ComponentSummaryTest's program;
    // built without Analyze).
    [Fact]
    public void ChainsBoundIsA5sRecordAtTheCall()
    {
        var c = MirBuildTest.Compile(
            "struct Chain<T>\n    public let next: Option<obj/Chain<(T, T)>>\n    public init()\n        self.next = .None\n" +
            "func need<T>(x: T)\n    T is Owned\n    ()\n" + "let c = Chain<i32>.init()\nneed(c@move)\nConsole.writeLine(\"chain\")");
        Publish(c, c.BuildMir());
        Assert.Equal(["OwnershipDepthLimit_Kd"], Errors(c).Where(static x => x.Text == "need(c@move)").Select(static x => x.Code).Order());
    }

    // DECISIONS R4-M132 (rule W; the A5 step 2 plan's 2g-1 wording; R6-check H10a D12, design §10 Q7): a MIR problem with Cause facts is
    // derived; it is a row of the MIR side under its own code, the row the verdict counts, beside its cause, the Origin problem, and
    // finalization suppresses its PrerequisiteUnavailable_Kd while the cause publishes (DiagnosticOwner).
    [Fact]
    public void ADerivedProblemIsAMirRowAndPublishesOnlyItsCause()
    {
        var c = MirBuildTest.Compile("func bad(x: ref/i32) -> ref{x}/i32\n    let local: i32 = 1\n    var r = local@ref\n    return r\n");
        var mir = MirTargetSide.MirSide(c).Where(static x => x.Requirement is null).Select(static x => x.Code).ToArray();
        Assert.Contains(DiagnosticCode.UnsatisfiedOriginRelation_Kd, mir);
        Assert.Contains(DiagnosticCode.ComparisonLoanConflict_Kd, mir);
        c.ReportAnalysis();
        var published = Records(c).Select(static x => x.Code).ToArray();
        Assert.Contains(nameof(DiagnosticCode.UnsatisfiedOriginRelation_Kd), published);
        Assert.DoesNotContain(nameof(DiagnosticCode.ComparisonLoanConflict_Kd), published);
        Assert.DoesNotContain(nameof(DiagnosticCode.PrerequisiteUnavailable_Kd), published);
    }

    // A bound compilation of a valid source and an empty program whose report a test fills.
    private static (Compilation Compilation, MirProgram Program) Program(string source)
    {
        var c = CompilationTestHelper.Parse(source, "Hello.kimi");
        Assert.True(c.Bind().IsComplete);
        return (c, new MirProgram());
    }

    // Publishes every merged problem of the program and returns their number.
    private static int Publish(Compilation c, MirProgram program)
    {
        for (var i = 0; i < program.Problems.Merged.Length; i++)
        {
            c.Publish(program, i);
        }

        return program.Problems.Merged.Length;
    }

    // The published records with their Reason and related locations.
    private static CheckDiagnostic[] Records(Compilation c) => c.Diagnostics.Finalize(DiagnosticPartition.Input, DiagnosticPartition.Emission).Diagnostics;

    private static string Text(string source, SourceSpan? span) => source.Substring(span!.Value.Start, span.Value.Length);

    // The index in Merged of the program's one merged problem of a code.
    private static int Index(MirProgram program, DiagnosticCode code)
    {
        var merged = program.Problems.Merged.ToArray();
        return Array.IndexOf(merged, Assert.Single(merged, x => x.Code == code));
    }

    private static TestDiagnostic[] Errors(Compilation c) => [.. TestDiagnostics.Of(c).Where(static x => x.Severity == DiagnosticSeverity.Error)];

    // The outermost node whose source is the text.
    private static Koto Node(Compilation c, string source, string text)
        => KotoTree.Walk(c.Kotonoha.RootKoto).First(x => x.Span.Length == text.Length && source.AsSpan(x.Span.Start, x.Span.Length).SequenceEqual(text));

    private static SourceRef Site(Compilation c, string source, string text) => SourceRef.Of(Node(c, source, text));

    // An analysis problem no body describes, so it has no case text.
    private static MirProblem Found(DiagnosticCode code, DiagnosticRequirement requirement, SourceRef subject)
        => MirProblem.WithoutBody(code, requirement, subject);
}
