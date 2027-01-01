// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text;
using System.Text.RegularExpressions;
using Kimi;
using Kimi.Compiler;
using Kimi.Compiler.Mir;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;
using Xunit;

namespace XunitTest;

/// <summary>The MIR analyses' driver and problem record (docs/dev/DECISIONS.md R4-M2a, R4-M3a, R5-M23): <see cref="MirAnalysis"/> runs once
/// per program version, and <see cref="MirReport"/> keeps one problem per code and subject with its requirement and the views that have it;
/// the analyses' costs (V16), A3's (<see cref="MirLints"/>, R4-M7a) first.</summary>
public sealed class MirAnalysisTest
{
    // One problem of each recording rule of A1-A4 and of A5's conflict, depth-limit and effect rules (Rules has the rest; MirEffectsTest's,
    // MirDropTest's and MirBorrowsTest's forms, A5's effect rule with A4's keys: R3, a static's destruction reading itself), and A4's
    // platform rule (SPEC 22.4.5, the Tatara plan's decision 45): the Kernel's Board whose `write` reads an immutable static, judged on this hosted row too, since the rule reads no
    // startup record. A property, not a constant: the Board is derived from KernelSources (ruling 121 N7).
    internal static string Requirements { get; } = """
        contract Sink
            func put(self: uniq/Self, value: i32) -> i32
                effect confined
        struct S
            Self is Sink
            public func put(self: uniq/Self, value: i32) -> i32
                H.discard(Loud.init())
                return value
        func apply<F>(f: ref/F) -> i32
            F is Callable<() -> i32>
                effect confined
            return f()
        func noisy() -> i32
            Console.writeLine("noisy")
            return 0
        func entry() -> i32 => apply(noisy)
        struct Loud
            public var n: i32 = 0
            drop => Console.writeLine("drop")
        group H
            public func discard<T>(item: T) => ()
        open struct Base
            public virtual func read(self: objref/Self) -> i32
                effect confined
                return 1
        struct Derived : Base
            override func read(self: objref/Self) -> i32
                H.discard(Loud.init())
                return 1
        struct Resource
            var name: string
            public init(name: string) => self.name = name@move
        func make() -> Resource => Resource.init("r")
        func consume(r: Resource) => ()
        struct Box
            public var value: Resource
            public init(value: Resource) => self.value = value@move
            drop => ()
        func layer()
            var box = Box.init(make())
            consume(box.value@move)
        func moved(r: Resource)
            consume(r@move)
            consume(r@move)
        func twice()
            let resource: Resource
            resource = make()
            consume(resource@move)
            resource = make()
        func take(s: string) => ()
        func runtime(values: Array<string>, i: isize)
            take(values[i]@move)
        struct Nest<T>
            public var value: T
            public var next: Option<rc/Nest<(T, T)>> = .None
            public init(value: T) => self.value = value@move
        contract Store
            func keep(self: uniq/Self, value: i32) -> i32
                effect confined
        struct Deep
            Self is Store
            public func keep(self: uniq/Self, value: i32) -> i32
                _ = Nest<i32>.init(value: 1)
                return value
        func deep(n: Nest<ref{origin a}/i32>)
            let r = n@ref
        func unset(flag: bool) -> i32
            var n: i32
            if flag => n = 1
            return n
        func falls(flag: bool)
            require flag else => ()
        func inspect(value: ref/i32) => ()
        func conflict()
            var x = 1
            let r = x@ref
            x = 2
            inspect(r)
        func widen<T>(e: ref{origin q}/i32, o: ref{q}/T) -> ref{q}/T => o
        specialize func widen<i32>(e: ref{q}/i32, o: ref{q}/i32) -> ref{q}/i32 => e
        struct Tally
            public var n: i32 = 0
            public init() => ()
            drop => _ = Statics.tally.n
        group Statics
            public var tally: Tally = Tally.init()
            public func effect() => tally = Tally.init()
        public func main() => ()

        """ + EffectBoundImplementationTest.ScreenBoard;

    // One problem of each recording rule Requirements lacks, the rest of DIAGNOSTICS' A6 code table's Language and Proof rows (Z21), each
    // its family test's form, invalid by SPEC: A1's Move of a default's prepared slot (7.2.3; MirInitTest); A5's Borrow of a target an
    // exclusive input reserves (15.6.7; CallReservationTest), a call's activation meeting a shared Loan (15.6.7; CallReservationTest), an
    // update's writeback activation meeting one (13.7.2, 15.6.7; MirBorrowsTest.Updates), a default's exclusive Borrow of a slot and its
    // result keeping a Reborrow of one (R26-access, R26-borrow, 7.2.3; MirBorrowsTest.Defaults); the Origin stratum's local Borrow
    // outliving a fixed Origin (15.6.5) and a relation between fixed Origins no premise derives (15.6.5; MirOriginsTest).
    internal const string Rules = """
        func moved(x: string, y: string = x@move) => ()
        func swapped()
            var p: i32 = 1
            p@swap(p@uniq)
        struct Cell
            public var value: i32 = 1
        func both(c: uniq/Cell, r: ref/Cell) => ()
        func activated()
            var c = Cell.init()
            both(c@uniq, c@ref)
        func inspect(value: ref/i32) => ()
        func updated()
            var x = 1
            let r = x@ref
            x += 1
            inspect(r)
        func increment(x: uniq/i32) -> i32
            x@follow += 1
            return x@follow
        func accessed(x: uniq/i32, y: i32 = increment(x)) => ()
        func borrowed(x: uniq{origin a}/i32, y: ref{a}/i32 = x) => ()
        func escaped(x: ref/i32) -> ref{x}/i32
            let local: i32 = 1
            return local@ref
        func unproven(x: ref/i32, y: ref/i32) -> ref{y}/i32
            let r = x
            return r
        public func main() => ()

        """;

    // A destructor's environment effect, which A4 composes from the planned cleanups, and group H's discard, open for more members.
    // N reference locals live across N branches (ArenaWorkload's parts): they fit A1's arena but not A5's Loans table.
    internal const string References = "    var r{0} = x@ref\n|    if flag => r{0} = y@ref\n|    inspect(r{0})\n";

    // The A6 code table's analyses (DIAGNOSTICS §12's lead; Z21 design §3.1), the closed set its Analysis column may name.
    internal static readonly string[] A6Analyses = ["A1", "A3", "A4", "A5", "U", "B"];

    // DIAGNOSTICS §12's A6 code table (2g-7; DECISIONS R4-M67, R5-M23, R5-M56; Z21), the consistency set and its one copy: per row the
    // requirement, the code, the analysis it counts in (the first word: A1, A3, A4, A5, U for a limit A4 and A5 share, B for a broken
    // contract) and the fact kinds its problems may carry. A row naming a requirement no MIR analysis records (outside RecordedKinds), a
    // code or kind that does not exist or a kind past Cause (Binding's), an analysis outside that closed set (an edited cell such as
    // "A5," would otherwise drop the census's assertion silently), or a (requirement, code) twice, fails the read.
    internal static readonly Lazy<(DiagnosticRequirement Requirement, DiagnosticCode Code, string Analysis, ProblemFactKind[] Facts)[]> A6Rows = new(static () =>
    {
        var kinds = RecordedKinds().ToDictionary(static x => x.Name);
        var rows = DiagnosticsRows(static x => x == "| Requirement | Code | Analysis | Facts |").Select(x => (
            Requirement: kinds[Names(x[0]).Single()], Code: Enum.Parse<DiagnosticCode>(Names(x[1]).Single()), Analysis: x[2].Split(' ')[0],
            Facts: Names(x[3]).Select(static y => Enum.Parse<ProblemFactKind>(y)).ToArray())).ToArray();
        Assert.All(rows, static x => Assert.All(x.Facts, y => Assert.True(y <= ProblemFactKind.Cause, $"{x.Code}: {y}")));
        Assert.All(rows, static x => Assert.Contains(x.Analysis, A6Analyses));
        Assert.Equal(rows.Length, rows.DistinctBy(static x => (x.Requirement, x.Code)).Count());
        return rows;
    });

    private const string Loud = "struct Loud\n    public var n: i32 = 0\n    drop => Console.writeLine(\"drop\")\ngroup H\n" +
        "    public func discard<T>(item: T) => ()\n";

    private static readonly DiagnosticRequirement Moved = DiagnosticRequirement.Ownership(OwnershipRequirement.PossiblyMovedUse);
    private static readonly DiagnosticRequirement Uninitialized = DiagnosticRequirement.Ownership(OwnershipRequirement.UninitializedUse);
    private static readonly MirProblem Conflict = new(
        DiagnosticCode.ComparisonLoanConflict_Kd, DiagnosticRequirement.Ownership(OwnershipRequirement.ComparisonLoanConflict), new(0, 1), 0, 0b01);

    // The problems of the recording rules' programs (Requirements, Rules), which Binding accepts, with their fact kinds: their own bodies'
    // problems (Module 0: a library body records none, R4-M12, which the contract test does not assert), no construction or collection
    // record.
    private static readonly Lazy<(DiagnosticRequirement Requirement, DiagnosticCode Code, ProblemFactKind[] Facts)[]> Recorded = new(static () =>
        [.. new[] { Requirements, Rules }.SelectMany(static source =>
        {
            var c = MirBuildTest.Compile(source);
            Assert.Empty(c.Binding.Issues);
            var problems = c.BuildMir().Problems;
            return problems.All.ToArray().Index().Where(static x => !x.Item.IsRecord && x.Item.Subject.Module == 0)
                .Select(x => (x.Item.Requirement, x.Item.Code, problems.Facts(x.Index).ToArray().Select(static f => f.Kind).ToArray()));
        })]);

    // The requirement kinds a MIR analysis records (RecordedKinds), by name.
    public static TheoryData<string> Kinds => [.. RecordedKinds().Select(static x => x.Name)];

    // R4-M3a, R4-M71: a problem of a code, subject and body added again ORs its views into the first; another code, subject or body is its
    // own problem, so the views of one body's cases are never ORed into another's. Add returns the problem's index, the first's on a merge
    // (R4-M132).
    [Fact]
    public void ARepeatedProblemMergesItsViews()
    {
        var report = new MirReport();
        int[] indices =
        [
            report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b01)),
            report.Add(new(DiagnosticCode.UninitializedPlace_Kd, Uninitialized, new(0, 5), 0, 0b01)),
            report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 6), 0, 0b01)),
            report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 1, 0b100)),
            report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b10)),
        ];
        Assert.Equal([0, 1, 2, 3, 0], indices);
        Assert.Equal(
            [
                new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b11), new(DiagnosticCode.UninitializedPlace_Kd, Uninitialized, new(0, 5), 0, 0b01),
                new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 6), 0, 0b01), new MirProblem(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 1, 0b100),
            ],
            report.All.ToArray());
        report.Clear();
        Assert.Equal(0, report.All.Length);
    }

    // R6-check H3-1 (R4 review B1): a construction or collection record is a ControlFlow problem of every view whose body is its class, once
    // per class, code and subject, so a construction and a collection record at one subject stay two, as today's two lists keep them, and
    // neither merges with a NoBody problem there (an A4 limit); a class's rows are MirProgram.Records', and Clear resets them with the bodies.
    [Fact]
    public void ARecordIsAProblemOfItsClass()
    {
        var program = new MirProgram();
        var site = new SourceRef(0, 5);
        program.Report(site, DiagnosticCode.Unsupported_Kd);
        program.Report(site, DiagnosticCode.Unsupported_Kd, MirRecordClass.Collection);
        program.Problems.Add(MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, Moved, site));
        program.Report(site, DiagnosticCode.Unsupported_Kd);
        program.Report(site, DiagnosticCode.Unsupported_Kd, MirRecordClass.Collection);
        Assert.Equal(
            [
                new(DiagnosticCode.Unsupported_Kd, DiagnosticRequirement.ControlFlow, site, (int)MirRecordClass.Construction, MirProblem.NoBodyViews),
                new(DiagnosticCode.Unsupported_Kd, DiagnosticRequirement.ControlFlow, site, (int)MirRecordClass.Collection, MirProblem.NoBodyViews),
                MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, Moved, site),
            ],
            program.Problems.All.ToArray());
        Assert.Equal([true, true, false], program.Problems.All.ToArray().Select(static x => x.IsRecord));
        Assert.Equal(new[] { new Problem(DiagnosticCode.Unsupported_Kd, site) }, program.Records(MirRecordClass.Construction));
        Assert.Equal(new[] { new Problem(DiagnosticCode.Unsupported_Kd, site) }, program.Records(MirRecordClass.Collection));
        program.Clear();
        Assert.Equal(0, program.Problems.All.Length);
    }

    // Z20 (MirProblem's invariant; R4-M71, R4-M118, R6-check H3-1): a problem no body describes is formed only by MirProblem.WithoutBody and a
    // record only by MirProgram.Report, both with NoBodyViews, which names no body's cases: A4's obligation rows of a one-view owner (P) and
    // of a two-view owner (Q, whose two owning views Owe composes, so the views were 0b11 before Z20) and the default expansion limit's
    // construction records (f16).
    [Fact]
    public void EveryNoBodyProblemAndRecordCarriesNoBodyViews()
    {
        const string Run = "    public func run(self: ref/Self) -> i32\n        Console.writeLine(\"n\")\n        return 0\n";
        var expansion = new StringBuilder("func f0(x: i32 = 1, s: string = \"a\", t: string = \"b\") -> i32 => x\n");
        for (var i = 1; i <= 16; i++)
        {
            expansion.Append(System.Globalization.CultureInfo.InvariantCulture, $"func f{i}(x: i32 = f{i - 1}() + f{i - 1}()) -> i32 => x\n");
        }

        var c = MirBuildTest.Compile("contract Work\n    func run(self: ref/Self) -> i32\n        effect confined\nstruct P\n    Self is Work\n" + Run +
            "struct Q<s/T>\n    s is owner or uniq\n    Self is Work\n    public var n: i32 = 0\n" + Run + expansion +
            "let value = f16()\npublic func main() => ()\n");
        var found = c.BuildMir().Problems.All.ToArray().Where(static x => x.Subject.Module == 0 && (x.Body == MirProblem.NoBody || x.IsRecord)).ToArray();
        Assert.Equal(
            [
                "ExpansionLimit_Kd Construction", "ExpansionLimit_Kd Construction", "ExpansionLimit_Kd Construction",
                "IncompatibleContractImplementation_Kd NoBody", "IncompatibleContractImplementation_Kd NoBody",
            ],
            found.Select(static x => $"{x.Code} {x.RecordClass?.ToString() ?? "NoBody"}").Order(StringComparer.Ordinal));
        Assert.All(found, static x => Assert.Equal(MirProblem.NoBodyViews, x.Views));
    }

    // PLAN G951's round rule (MirReport's Rounds; the Back's review C3 and N1): while a round is open, a problem of another body value (a
    // construction record of a body a lookup builds during the round) is added at once and stays when the round is dropped; the round's own
    // problems are held, so a dropped round adds none and a committed one adds each once, merged, after the problems added during it; a
    // held problem keeps its facts (R7-T1: the collector's height record carries its limit); a round opened in an open round, or ended
    // with none open, is a broken contract. Fail-before (a report reverted to the round's start): the construction record is lost.
    [Fact]
    public void ARoundHoldsOnlyItsOwnProblems()
    {
        var (program, site) = (new MirProgram(), new SourceRef(0, 5));
        var report = program.Problems;
        var construction = new MirProblem(DiagnosticCode.Unsupported_Kd, DiagnosticRequirement.ControlFlow, site, (int)MirRecordClass.Construction, MirProblem.NoBodyViews);
        var collection = construction with { Body = (int)MirRecordClass.Collection };
        report.Begin((int)MirRecordClass.Collection);
        program.Report(site, DiagnosticCode.Unsupported_Kd);
        program.Report(site, DiagnosticCode.Unsupported_Kd, MirRecordClass.Collection);
        report.Drop();
        Assert.Equal([construction], report.All.ToArray());
        report.Begin((int)MirRecordClass.Collection);
        program.Report(site, DiagnosticCode.Unsupported_Kd, MirRecordClass.Collection);
        program.Report(site, DiagnosticCode.Unsupported_Kd, MirRecordClass.Collection);
        Assert.Throws<InvalidOperationException>(() => report.Begin(MirProblem.NoBody));
        Assert.Equal([construction], report.All.ToArray());
        report.Commit();
        Assert.Equal([construction, collection], report.All.ToArray());
        Assert.Throws<InvalidOperationException>(report.Commit);
        Assert.Throws<InvalidOperationException>(report.Drop);
        var found = MirProblem.WithoutBody(Conflict.Code, Conflict.Requirement, Conflict.Subject);
        report.Begin(MirProblem.NoBody);
        Assert.Equal(-1, report.Add(found, [new(ProblemFactKind.Anchor, site)]));
        report.Commit();
        Assert.Equal(found, report.All[2]);
        Assert.Equal([new ProblemFact(ProblemFactKind.Anchor, site)], report.Facts(2).ToArray());
    }

    // PLAN G950: rows kept from an index (MirReport.Keep) and replayed after other problems (Replay) equal their first adding at that step,
    // merged views and facts included: a Cause naming a kept row moves by the offset, -1 stays, and a later Add of a kept key merges into
    // the replayed row.
    [Fact]
    public void KeptRowsReplayAtTheirStep()
    {
        var (first, second) = (new MirProblem(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b01), new MirProblem(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 6), 0, 0b01));
        var report = new MirReport();
        report.Add(MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, Moved, new(0, 4)));
        report.Add(first);
        report.Add(second, [new(ProblemFactKind.Cause, new(0, 1), 1), new(ProblemFactKind.Cause, new(0, 7), -1)]);
        report.Add(first with { Views = 0b10 });
        var kept = new MirReport.Kept();
        report.Keep(1, kept);
        var replayed = new MirReport();
        replayed.Add(MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, Moved, new(0, 3)));
        replayed.Add(MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, Moved, new(0, 4)));
        replayed.Replay(kept);
        Assert.Equal(report.All[1..].ToArray(), replayed.All[2..].ToArray());
        Assert.Equal([new(ProblemFactKind.Cause, new(0, 1), 2), new(ProblemFactKind.Cause, new(0, 7), -1)], replayed.Facts(3).ToArray());
        Assert.Equal(2, replayed.Add(first with { Views = 0b100 }));
        Assert.Equal(0b111UL, replayed.All[2].Views);
    }

    // PLAN G651 U2b R6 (the Middle's D-B1): a read of the report's All or Records never flushes its limit table, which flushes only at
    // the clean collector run's end or, with no collector run, on the first Merged read, so MirAnalysis (All.Length) and A5's rule W
    // (All) read it while producers still run: f-open, a generic body never instantiated whose MIR reads D<W^8000<U>> past IMPL A.4's
    // height, read through All and Records after construction and after the analyses, has the records of the same program unread.
    [Fact]
    public void AReadOfAllOrRecordsNeverFlushesTheLimitTable()
    {
        Assert.Equal(CompilerThread.Run(false, Rows), CompilerThread.Run(true, Rows)); // The deep Types need the compiler thread's stack.

        static string[] Rows(bool read)
        {
            var nest = string.Concat(Enumerable.Repeat("W<", 250)) + "T" + new string('>', 250);
            var lifts = string.Concat(Enumerable.Range(1, 40).Select(static i => $"    let p{i} = lift(p{i - 1})\n"));
            var c = MirBuildTest.Compile(
                $"struct W<T>\n    public var v: T\nstruct D<T>\n    public var v: {nest}\n" +
                $"func lift<T>(p: raw/T) -> raw/{string.Concat(Enumerable.Repeat("W<", 200))}T{new string('>', 200)} => null\n" +
                "func count<U>(u: U) -> i32 => 0\nfunc noneD<T>(p: raw/T) -> Option<D<T>> => .None\n" +
                $"func g<U>(p0: raw/U) -> ()\n{lifts}    _ = count(noneD(p40))\n    return\npublic func main() -> ()\n    return\n");
            var program = new MirBuilder(c).Build(c.SourceModules.Length);
            Read();
            var analysis = new MirAnalysis(c.Types);
            analysis.Run(program, c.SourceModules.Length);
            Read();
            Compilation.Collect(analysis, new Kimi.Compiler.Backend.InstanceCollector(c.Types, c.Layout), program, c.SourceModules.Length);
            return [.. program.Problems.Merged.ToArray().Select(static x => $"{x.Code} {x.Subject} {x.Class}"),
                .. TestDiagnostics.Of(c).Select(static x => $"{x.Code}@{x.Text ?? "-"}")];

            void Read()
            {
                if (read)
                {
                    _ = (program.Problems.All.Length, program.Records(MirRecordClass.Construction).Count(), program.Records(MirRecordClass.Collection).Count());
                }
            }
        }
    }

    // R5-M23: the problems a key merges name one requirement, the first's; a problem that names another is a recording rule's defect, one
    // InternalInvariant_Kd problem at the subject with the views that disagreed, however often it disagrees, and Add returns -1 for it.
    [Fact]
    public void AMergeNamesOneRequirement()
    {
        var report = new MirReport();
        int[] indices =
        [
            report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b01)),
            report.Add(new(DiagnosticCode.MovedPlace_Kd, Uninitialized, new(0, 5), 0, 0b10)),
            report.Add(new(DiagnosticCode.MovedPlace_Kd, Uninitialized, new(0, 5), 0, 0b100)),
        ];
        Assert.Equal([0, -1, -1], indices);
        Assert.Equal(
            [
                new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b01),
                new MirProblem(DiagnosticCode.InternalInvariant_Kd, DiagnosticRequirement.Ownership(OwnershipRequirement.Internal), new(0, 5), 0, 0b110),
            ],
            report.All.ToArray());
    }

    // DECISIONS R5-M151: over an incomplete Binding the report drops a broken contract and keeps every other problem, at its index; the next
    // version's report (Clear) keeps both until the builder says so again.
    [Fact]
    public void AnIncompleteBindingsReportDropsABrokenContract()
    {
        var report = new MirReport { BindingIncomplete = true };
        var broken = new MirProblem(DiagnosticCode.InternalInvariant_Kd, DiagnosticRequirement.Ownership(OwnershipRequirement.Internal), new(0, 5), 0, 0b01);
        Assert.Equal([-1, 0], new[] { report.Add(broken), report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b01)) });
        report.Clear();
        Assert.Equal(0, report.Add(broken));
    }

    // DECISIONS R4-M132 (rule W; R4-M96 per report, DIAGNOSTICS §4.3): a merged problem is derived exactly when every report of it is, its
    // Cause facts (their tail) the union of the reports' causes: a derived problem meeting a direct report becomes direct and stays so, two
    // derived reports keep their causes once each, the first's span moved after another problem's facts, so the other problem keeps its own.
    // The causes name problems in All (H3-2 N2).
    [Fact]
    public void AMergeIsDerivedOnlyWhenEveryReportIs()
    {
        var (loan, other) = (Conflict with { Subject = new(0, 5) }, Conflict with { Subject = new(0, 6) });
        var (anchor, first, second) = (new ProblemFact(ProblemFactKind.Anchor, new(0, 4)), new ProblemFact(ProblemFactKind.Cause, new(0, 1), 0),
            new ProblemFact(ProblemFactKind.Cause, new(0, 2), 1));
        var report = new MirReport();
        Assert.Equal([0, 1, 2, 3, 2, 2, 2], new[]
        {
            report.Add(Conflict), report.Add(Conflict with { Subject = new(0, 2) }), report.Add(loan, [anchor, first]), report.Add(other, [anchor]),
            report.Add(loan with { Views = 0b10 }, [anchor, second]), report.Add(loan, [anchor, first, second]), report.Add(loan, [anchor, second]),
        });
        Assert.Equal([anchor, first, second], report.Facts(2).ToArray());
        Assert.Equal([anchor], report.Facts(3).ToArray());
        Assert.Equal(0b11UL, report.All[2].Views);
        Assert.Equal(2, report.Add(loan, [anchor]));
        Assert.Equal([anchor], report.Facts(2).ToArray());
        Assert.Equal(2, report.Add(loan, [anchor, first]));
        Assert.Equal([anchor], report.Facts(2).ToArray());
    }

    // R6-check H3-2 (R4-M11; R4-M71's r05): Merged has one merged problem per code, subject, Reason and class, in the order of its first
    // member, so one subject's problems in two bodies (two constructors) are one, whose members, indices in All, name their bodies and
    // views; another code or subject is its own; an Add or a Clear after a read recomputes it.
    [Fact]
    public void AMergedProblemMergesItsBodies()
    {
        var report = new MirReport();
        report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b01));
        report.Add(new(DiagnosticCode.UninitializedPlace_Kd, Uninitialized, new(0, 5), 0, 0b01));
        report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 1, 0b100));
        report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 6), 1, 0b01));
        Assert.Equal(
            [
                new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), default, null, 0),
                new(DiagnosticCode.UninitializedPlace_Kd, Uninitialized, new(0, 5), default, null, 0),
                new MirReport.MergedProblem(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 6), default, null, 0),
            ],
            report.Merged.ToArray());
        Assert.Equal([0, 2], report.Members(0).ToArray());
        Assert.Equal([1], report.Members(1).ToArray());
        Assert.Equal([(0, 0b01UL), (1, 0b100UL)], report.Members(0).ToArray().Select(i => (report.All[i].Body, report.All[i].Views)));
        report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 6), 2, 0b10));
        Assert.Equal([3, 4], report.Members(2).ToArray());
        report.Clear();
        Assert.Equal(0, report.Merged.Length);
    }

    // R6-check H3-2 (H3-1's F2, R4 review B1): the class keeps a record class's rows apart from the other class's and from the analyses'
    // problems, so a construction record, an A5 limit and a collection record at one code and subject are three merged problems.
    [Fact]
    public void AMergedRecordKeepsItsClass()
    {
        var (program, site, limit) = (new MirProgram(), new SourceRef(0, 5), DiagnosticRequirement.Ownership(OwnershipRequirement.Unsupported));
        program.Report(site, DiagnosticCode.Unsupported_Kd);
        program.Problems.Add(new(DiagnosticCode.Unsupported_Kd, limit, site, 0, 0b01));
        program.Report(site, DiagnosticCode.Unsupported_Kd, MirRecordClass.Collection);
        Assert.Equal(
            [
                new(DiagnosticCode.Unsupported_Kd, DiagnosticRequirement.ControlFlow, site, default, MirRecordClass.Construction, 0),
                new(DiagnosticCode.Unsupported_Kd, limit, site, default, null, 0),
                new MirReport.MergedProblem(DiagnosticCode.Unsupported_Kd, DiagnosticRequirement.ControlFlow, site, default, MirRecordClass.Collection, 0),
            ],
            program.Problems.Merged.ToArray());
    }

    // R6-check H3-2 (R4's correction, Q-R4-1): A4 (NoBody) and A5 (a body) both record Unsupported_Kd and OwnershipDepthLimit_Kd under one
    // requirement each, so at one subject each code is one merged problem of the analyses with both members.
    [Fact]
    public void ANoBodyProblemMergesWithABodysProblem()
    {
        var (report, limit) = (new MirReport(), DiagnosticRequirement.Ownership(OwnershipRequirement.Unsupported));
        var depth = DiagnosticRequirement.Ownership(OwnershipRequirement.DepthLimit);
        report.Add(MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, limit, new(0, 5)));
        report.Add(new(DiagnosticCode.OwnershipDepthLimit_Kd, depth, new(0, 5), 0, 0b10));
        report.Add(new(DiagnosticCode.Unsupported_Kd, limit, new(0, 5), 0, 0b10));
        report.Add(MirProblem.WithoutBody(DiagnosticCode.OwnershipDepthLimit_Kd, depth, new(0, 5)));
        Assert.Equal(
            [
                new(DiagnosticCode.Unsupported_Kd, limit, new(0, 5), default, null, 0),
                new MirReport.MergedProblem(DiagnosticCode.OwnershipDepthLimit_Kd, depth, new(0, 5), default, null, 0),
            ],
            report.Merged.ToArray());
        Assert.Equal([0, 2], report.Members(0).ToArray());
        Assert.Equal([1, 3], report.Members(1).ToArray());
    }

    // R6-check H3-2 (Q-R4-4): a merged problem's Ordinal is its Reason's position among the merged problems of its code, subject and class,
    // in the order of their first members: two relations at one subject are 0 and 1, whichever body records them, and another subject is 0;
    // a construction record and an A5 limit at one code and subject are 0 each, of their classes.
    [Fact]
    public void AMergedProblemsOrdinalCountsItsReasons()
    {
        var (program, equality) = (new MirProgram(), new MirReason(null, null, true));
        var relation = DiagnosticRequirement.Ownership(OwnershipRequirement.UnprovenOrigin);
        var limit = DiagnosticRequirement.Ownership(OwnershipRequirement.Unsupported);
        program.Problems.Add(new(DiagnosticCode.UnsatisfiedOriginRelation_Kd, relation, new(0, 5), 0, 0b01, equality));
        program.Problems.Add(new(DiagnosticCode.UnsatisfiedOriginRelation_Kd, relation, new(0, 5), 1, 0b01));
        program.Problems.Add(new(DiagnosticCode.UnsatisfiedOriginRelation_Kd, relation, new(0, 6), 0, 0b01));
        program.Problems.Add(new(DiagnosticCode.UnsatisfiedOriginRelation_Kd, relation, new(0, 5), 1, 0b10, equality));
        program.Report(new(0, 5), DiagnosticCode.Unsupported_Kd);
        program.Problems.Add(new(DiagnosticCode.Unsupported_Kd, limit, new(0, 5), 0, 0b01));
        Assert.Equal(
            [(equality, 0), (default, 1), (default, 0), (default, 0), (default, 0)],
            program.Problems.Merged.ToArray().Select(static x => (x.Reason, x.Ordinal)));
        Assert.Equal([0, 3], program.Problems.Members(0).ToArray());
    }

    // R6-check H3-2 (R4-M132's rule over the members): a merged problem's facts are its first member's but their Cause tail, then its
    // members' causes when every member is derived (unioned across bodies); one direct member makes it direct.
    [Fact]
    public void AMergedProblemIsDerivedOnlyWhenEveryMemberIs()
    {
        var (anchor, other) = (new ProblemFact(ProblemFactKind.Anchor, new(0, 4)), new ProblemFact(ProblemFactKind.Anchor, new(0, 3)));
        var report = new MirReport();
        report.Add(Conflict);
        report.Add(Conflict with { Subject = new(0, 2) });
        report.Add(Conflict with { Subject = new(0, 5) }, [anchor, new(ProblemFactKind.Cause, new(0, 1), 0)]);
        report.Add(Conflict with { Subject = new(0, 5), Body = 1 }, [other, new(ProblemFactKind.Cause, new(0, 2), 1)]);
        report.Add(Conflict with { Subject = new(0, 6) }, [anchor, new(ProblemFactKind.Cause, new(0, 1), 0)]);
        report.Add(Conflict with { Subject = new(0, 6), Body = 1 }, [other]);
        Assert.Equal(4, report.Merged.Length);
        Assert.Equal([anchor, new(ProblemFactKind.Cause, new(0, 1), 0), new(ProblemFactKind.Cause, new(0, 2), 1)], report.MergedFacts(2).ToArray());
        Assert.Equal([anchor], report.MergedFacts(3).ToArray());
    }

    // R6-check H3-2 (N2): in Merged's facts a Cause's Value is the index in Merged of its problem's merged problem, a total remap of All's
    // indices: a cause in body 1 merged with one in body 0 is named by their one merged problem; 2g-1's Binding cause (-1) stays.
    [Fact]
    public void AMergedCauseNamesItsMergedProblem()
    {
        var report = new MirReport();
        report.Add(Conflict);
        report.Add(Conflict with { Subject = new(0, 9) });
        report.Add(Conflict with { Body = 1 });
        report.Add(Conflict with { Subject = new(0, 5) }, [new(ProblemFactKind.Cause, new(0, 1), 2), new(ProblemFactKind.Cause, new(0, 7), -1)]);
        report.Add(Conflict with { Subject = new(0, 5), Body = 1 }, [new(ProblemFactKind.Cause, new(0, 9), 1)]);
        Assert.Equal(
            [new(ProblemFactKind.Cause, new(0, 1), 0), new(ProblemFactKind.Cause, new(0, 7), -1), new ProblemFact(ProblemFactKind.Cause, new(0, 9), 1)],
            report.MergedFacts(2).ToArray());
    }

    // R6-check H3-2 (N2): the remap comes before the union, so two members naming problems of one merged problem give one cause.
    [Fact]
    public void AMergedProblemNamesEachCauseOnce()
    {
        var report = new MirReport();
        report.Add(Conflict);
        report.Add(Conflict with { Body = 1 });
        report.Add(Conflict with { Subject = new(0, 5) }, [new(ProblemFactKind.Cause, new(0, 1), 0)]);
        report.Add(Conflict with { Subject = new(0, 5), Body = 1 }, [new(ProblemFactKind.Cause, new(0, 1), 1)]);
        Assert.Equal([1, 1], new[] { report.Facts(2).Length, report.Facts(3).Length });
        Assert.Equal([new ProblemFact(ProblemFactKind.Cause, new(0, 1), 0)], report.MergedFacts(1).ToArray());
    }

    // R6-check H3-2 (R4's U1b note n2): members of one merged problem that cause one another, A4's (NoBody) and A5's Unsupported_Kd at one
    // subject, name no other problem: the remapped self-cause is dropped, their other causes kept.
    [Fact]
    public void AMergedProblemNeverCausesItself()
    {
        var (report, limit) = (new MirReport(), DiagnosticRequirement.Ownership(OwnershipRequirement.Unsupported));
        report.Add(Conflict);
        report.Add(MirProblem.WithoutBody(DiagnosticCode.Unsupported_Kd, limit, new(0, 5)), [new(ProblemFactKind.Cause, new(0, 1), 0)]);
        report.Add(new(DiagnosticCode.Unsupported_Kd, limit, new(0, 5), 0, 0b01), [new(ProblemFactKind.Cause, new(0, 5), 1)]);
        Assert.Equal([new ProblemFact(ProblemFactKind.Cause, new(0, 1), 0)], report.MergedFacts(1).ToArray());
    }

    // R6-check H3-2 (N2, as R5-M23's disagreement): a Cause fact whose Value is neither -1 nor an index in All names no problem, a recording
    // rule's defect: the problem is not added, one InternalInvariant_Kd under Ownership.Internal is at its subject instead, and Add returns
    // -1; a Binding cause (-1) and an index in All are kept.
    [Fact]
    public void AddRejectsACauseNamingNoProblem()
    {
        var moved = new MirProblem(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b01);
        var report = new MirReport();
        Assert.Equal([0, -1, -1, 2, 2], new[]
        {
            report.Add(moved), report.Add(moved with { Subject = new(0, 6) }, [new(ProblemFactKind.Cause, new(0, 5), 1)]),
            report.Add(moved with { Subject = new(0, 6) }, [new(ProblemFactKind.Cause, new(0, 5), -2)]),
            report.Add(moved with { Subject = new(0, 6) }, [new(ProblemFactKind.Cause, new(0, 5), -1)]),
            report.Add(moved with { Subject = new(0, 6) }, [new(ProblemFactKind.Cause, new(0, 5), 0)]),
        });
        Assert.Equal(
            [
                moved, new(DiagnosticCode.InternalInvariant_Kd, DiagnosticRequirement.Ownership(OwnershipRequirement.Internal), new(0, 6), 0, 0b01),
                moved with { Subject = new(0, 6) },
            ],
            report.All.ToArray());
    }

    // R6-check H3-2 (§2): members of one merged problem naming two requirements (two bodies' recording rules) add one more merged problem,
    // InternalInvariant_Kd under Ownership.Internal at the subject, without members (a read cannot call Add); where an analysis
    // InternalInvariant_Kd lies at the subject, it is that problem, which names Ownership.Internal too.
    [Fact]
    public void AMergedDisagreementIsItsOwnProblem()
    {
        var (report, defect) = (new MirReport(), DiagnosticRequirement.Ownership(OwnershipRequirement.Internal));
        report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), 0, 0b01));
        report.Add(new(DiagnosticCode.MovedPlace_Kd, Uninitialized, new(0, 5), 1, 0b01));
        report.Add(new(DiagnosticCode.InternalInvariant_Kd, defect, new(0, 6), 0, 0b01));
        report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 6), 0, 0b01));
        report.Add(new(DiagnosticCode.MovedPlace_Kd, Uninitialized, new(0, 6), 1, 0b01));
        Assert.Equal(
            [
                new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 5), default, null, 0),
                new(DiagnosticCode.InternalInvariant_Kd, defect, new(0, 5), default, null, 0),
                new(DiagnosticCode.InternalInvariant_Kd, defect, new(0, 6), default, null, 0),
                new MirReport.MergedProblem(DiagnosticCode.MovedPlace_Kd, Moved, new(0, 6), default, null, 0),
            ],
            report.Merged.ToArray());
        Assert.Equal([[0, 1], [], [2], [3, 4]], Enumerable.Range(0, 4).Select(x => report.Members(x).ToArray()));
    }

    // R6-check H3-2 (Q-R4-2): every analysis InternalInvariant_Kd names Ownership.Internal (MirReport's defects and Merged's disagreement
    // record, A5's broken contracts, A1's broken invariants at a runtime location (DRV-N8, S2-N1); the C1-F4 view throws at its own,
    // DECISIONS BU-102), so the disagreement record never disagrees again: each site of the code in the analyses states that requirement
    // before it in its block, and a new site joins this list after review. MirReport.cs names the code once more: Add reads it
    // (MirReport.BindingIncomplete).
    [Fact]
    public void EveryAnalysisInternalInvariantNamesOwnershipInternal()
    {
        var code = new Regex(@"DiagnosticCode\.InternalInvariant_Kd");
        var pinned = new Regex(@"OwnershipRequirement\.Internal\)[^}]*?DiagnosticCode\.InternalInvariant_Kd");
        Assert.Equal(
            ["MirBorrows.Reports.cs 1 1", "MirEffects.cs 1 1", "MirInit.cs 1 1", "MirReport.Merged.cs 1 1", "MirReport.cs 2 1"],
            Directory.EnumerateFiles(Path.Combine(Repository.Root, "src/Kimi/Compiler/Mir/Analysis"), "*.cs")
                .Select(x => (Name: Path.GetFileName(x), Text: File.ReadAllText(x))).Where(x => code.IsMatch(x.Text))
                .Select(x => $"{x.Name} {code.Count(x.Text)} {pinned.Count(x.Text)}").Order(StringComparer.Ordinal));
    }

    // R4-M69 (G125): the Language problems of a default's inline copies are its template's: A5's conflict in the default of the 1c design's
    // p11 and A1's and A2's in another keep the template's one view, though a caller of two views and another caller call both; a limit
    // record a copy finds stays (SPEC 23.1.1): A5's at a call whose contract Binding does not instantiate (the depth limit, R4-M153), one
    // problem in the template and one with the two-view copy's views (R4-M71).
    [Fact]
    public void ADefaultsProblemsAreItsTemplates()
    {
        var c = MirBuildTest.Compile("""
            struct Resource
                var name: string
                public init(name: string) => self.name = name@move
            func make() -> Resource => Resource.init("r")
            func consume(r: Resource) => ()
            struct Box
                public var value: Resource
                public init(value: Resource) => self.value = value@move
                drop => ()
            func f(n: i32, y: i32 = label w: do
                var a = 1
                let r = a@ref
                a = 2
                exit to w r@follow
            ) => ()
            func g(n: i32, y: i32 = label w: do
                var box = Box.init(make())
                consume(box.value@move)
                let s = make()
                consume(s@move)
                consume(s@move)
                exit to w 1
            ) => ()
            struct Nest<T>
                public var value: T
                public var next: Option<rc/Nest<(T, T)>> = .None
                public init(value: T) => self.value = value@move
            func h(n: i32, y: i32 = label w: do
                var z = 1
                let nest = Nest<ref/i32>.init(value: z@ref)
                exit to w 1
            ) => ()
            func pair<s/T>(v: s/T)
                s is ref or uniq
                f(1)
                g(1)
                h(1)
            func c1()
                f(1)
                f(2)
                g(2)
            func c2() => f(3)

            """);
        Assert.Empty(c.Binding.Issues);
        Assert.Equal(
            [
                "ComparisonLoanConflict_Kd a = 2 1", "MovedPlace_Kd s 1", "MovedPlace_Kd var box = Box.init(make()) 1",
                "OwnershipDepthLimit_Kd Nest<ref/i32>.init(value: z@ref) 1", "OwnershipDepthLimit_Kd Nest<ref/i32>.init(value: z@ref) 3",
            ],
            c.BuildMir().Problems.All.ToArray().Where(static x => !x.IsRecord && x.Subject.Module == 0)
                .Select(x => $"{x.Code} {c.SyntaxOf(x.Subject).ToString().Split('\n')[0].Trim()} {x.Views}").Order(StringComparer.Ordinal));
    }

    // R4-M71 (G125, the 1c design review's r05): a Field initializer is built into each constructor, so its conflict is one problem per
    // constructor body with that body's views: S's two constructors have one view each, G's two enumerate two and nine cases. One problem
    // with the bodies' views ORed (0x1FF for G) loses which constructor's case a bit names. Every problem's views are bits of its body's
    // views (MirProblem): A3's falling failure body in g, which depends on no case, has g's two (MirCases.Every).
    [Fact]
    public void AFieldInitializersProblemIsEachConstructors()
    {
        var c = MirBuildTest.Compile("""
            struct S
                public var v: i32 = label w: do
                    var a = 1
                    let r = a@ref
                    a = 2
                    exit to w r@follow
                public var k: i32
                public init(k: i32) => self.k = k
                public init(k: i32, extra: i32) => self.k = k + extra
            struct G<s/T>
                public var v: i32 = label w: do
                    var a = 1
                    let r = a@ref
                    a = 2
                    exit to w r@follow
                public var t: s/T
                public init(t: s/T)
                    s is ref or uniq
                    self.t = t
                public init(t: s/T, n: i32)
                    self.t = t@move
            func g<s/T>(v: s/T, flag: bool)
                s is ref or uniq
                require flag else => ()

            """);
        Assert.Empty(c.Binding.Issues);
        var program = c.BuildMir();
        var problems = program.Problems.All.ToArray().Where(static x => x.Subject.Module == 0).ToArray();
        Assert.Equal(
            [
                "RequireFallthrough_Kd () in func g<s/T>(v: s/T, flag: bool): 3",
                "ComparisonLoanConflict_Kd a = 2 in public init(k: i32) => self.k = k: 1",
                "ComparisonLoanConflict_Kd a = 2 in public init(k: i32, extra: i32) => self.k = k + extra: 1",
                "ComparisonLoanConflict_Kd a = 2 in public init(t: s/T): 3", "ComparisonLoanConflict_Kd a = 2 in public init(t: s/T, n: i32): 511",
            ],
            problems.Select(x => $"{x.Code} {Line(c, x.Subject)} in {Line(c, program.Body(x.Body).Source)}: {x.Views}"));
        Assert.All(problems, x => Assert.Equal(0UL, x.Views >> (int)MirCases.Count(program.Body(x.Body))));
    }

    // DIAGNOSTICS §12, A6's code table (2g-7; DECISIONS R4-M67, R5-M23, R5-M56; Z21): every requirement kind a MIR analysis records has its
    // rows (A6Rows reads no row of another); each problem of the recording rules (Recorded) lies in a row of its requirement and carries
    // only that row's facts, so only A3's and rule W's problems carry a Cause (R7-M65); and each row of a Language or Proof code is
    // recorded there. An Unsupported, Resource or Internal code is located (the publisher's rule, DIAGNOSTICS 4.1): its row needs no
    // program (the storage limit's large body is A5ChecksTheViewsA1Completed's; a broken contract has none).
    [Theory]
    [MemberData(nameof(Kinds))]
    public void EachRequirementHasItsA6Rows(string requirement)
    {
        var rows = A6Rows.Value.Where(x => x.Requirement.Name == requirement).ToArray();
        Assert.NotEmpty(rows);
        var found = Recorded.Value.Where(x => x.Requirement.Name == requirement).ToArray();
        Assert.All(found, x => Assert.True(Array.Exists(rows, r => r.Code == x.Code && x.Facts.All(f => r.Facts.Contains(f))), $"{x.Code} {string.Join(", ", x.Facts)}"));
        Assert.All(
            rows.Where(static x => DiagnosticEntries.TryGet(x.Code, out var entry) && entry.Category is DiagnosticCategory.Language or DiagnosticCategory.Proof),
            x => Assert.True(Array.Exists(found, y => y.Code == x.Code), $"{x.Code} is not recorded"));
    }

    // R5-M23, R4-M71, DIAGNOSTICS rule 1: each recording rule names the requirement it judged, beside its code, and the body whose views
    // number its problem's views: A1's uses, Moves without a Move Path and second initializations of a let, A2's incomplete layer at a
    // Drop, A3's falling failure body and its static with a `drop`, and A5's Loan conflicts, its depth limit (a destruction past the walk's
    // bound; R4-M153) and its effect rule, which the driver gives A4's keys (R4-M92), the body they analyze; A4's obligations as Binding's row carries them (a
    // conformance, a virtual function, a Callable binding, a platform member) and its depth limit none, since they lie at Binding's
    // rows. One exact list pins each site's requirement, code, subject and body, so two sites of one code cannot swap requirements, which
    // EachRequirementHasItsA6Rows, reading pairs, would pass (Z21). The storage limits need large bodies: A5ChecksTheViewsA1Completed has
    // A1's. A parameter's record is at its Type occurrence (DECISIONS BU-48's locations, settled (a): R4-M90 D6's rule extended).
    [Fact]
    public void EachRecordingRuleNamesItsBody()
    {
        var c = MirBuildTest.Compile(Requirements);
        var program = c.BuildMir();
        Assert.Equal(
            [
                "ControlFlow RequireFallthrough_Kd () falls", "ControlFlow StaticNotDestroyed_Kd public var tally: Tally = Tally.init() tally",
                "Ownership.CallableEffectBound UnsatisfiedEffectBound_Kd noisy -",
                "Ownership.ComparisonLoanConflict ComparisonLoanConflict_Kd tally = Tally.init() effect",
                "Ownership.ComparisonLoanConflict ComparisonLoanConflict_Kd x = 2 conflict",
                "Ownership.DepthLimit OwnershipDepthLimit_Kd Nest<ref{origin a}/i32> deep", "Ownership.DepthLimit OwnershipDepthLimit_Kd Self is Store -",
                "Ownership.EffectBound IncompatibleContractImplementation_Kd Self is Sink -",
                "Ownership.PlatformStatic UnsatisfiedEffectBound_Kd public func write(self: uniq/Self, stream: i32, text: Text.Utf8Slice) -> i64 -",
                "Ownership.PossiblyMovedUse MovedPlace_Kd r moved",
                "Ownership.PossiblyMovedUse MovedPlace_Kd var box = Box.init(make()) layer",
                "Ownership.ReassignedLet ReassignedLet_Kd resource = make() twice",
                "Ownership.SpecializationBound IncompatibleContractImplementation_Kd e widen",
                "Ownership.StaticMovePathRequired StaticMovePathRequired_Kd values[i] runtime", "Ownership.UninitializedUse UninitializedPlace_Kd n unset",
                "Ownership.VirtualEffectBound UnsatisfiedEffectBound_Kd override func read(self: objref/Self) -> i32 -",
            ],
            program.Problems.All.ToArray().Where(static x => !x.IsRecord && x.Subject.Module == 0)
                .Select(x => $"{x.Requirement} {x.Code} {Line(c, x.Subject)} {(x.Body == MirProblem.NoBody ? "-" : program.Body(x.Body).Key.Decl!.Name)}")
                .Order(StringComparer.Ordinal));
    }

    // R4-M1: the analyses run once per program version: building an unchanged version again keeps its problems, and a new Binding pass
    // starts without any.
    [Fact]
    public void ProblemsBelongToTheirVersion()
    {
        var (c, _) = SemanticSnapshotTest.Bind("milestone/Milestone1");
        var program = c.BuildMir();
        program.Problems.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, program.Bodies[0].Source, 0, 1));
        Assert.Equal(1, c.BuildMir().Problems.All.Length);
        c.Binding.Bind(BindingMode.Final);
        Assert.Equal(0, c.BuildMir().Problems.All.Length);
    }

    // SPEC 23.1.2, DECISIONS R5-M183 (the owner's (a), replacing "a program with validator findings is not analyzed"): a body with a
    // validator finding (broken) is skipped by steps 1, 2 and 4 and every other body is analyzed: the other bodies' A1, A3 and A5
    // problems stay and broken's own are not made; a caller of broken under a confined obligation (Quiet's override) composes it as
    // Derived (MirEffects.Views), so only Other's own failure is reported; broken owing confined itself (put) makes no record, keep's does.
    // The rows that need a live static Loan (a Derived site, the initialization proof) are MirBorrowsTest.AFindingsEffectsAreDerivedInTheProof's.
    // Fail-before: the findings emptied the problems.
    [Theory]
    [InlineData(
        "struct Resource\n    var name: string\n    public init(name: string) => self.name = name@move\nfunc consume(r: Resource) => ()\n" +
        "func inspect(value: ref/i32) => ()\nfunc moved(r: Resource)\n    consume(r@move)\n    consume(r@move)\nfunc falls(flag: bool)\n" +
        "    require flag else => ()\nfunc conflict()\n    var x = 1\n    let r = x@ref\n    x = 2\n    inspect(r)\nfunc broken(r: Resource, flag: bool)\n" +
        "    consume(r@move)\n    consume(r@move)\n    require flag else => ()\n    var y = 1\n    let s = y@ref\n    y = 2\n    inspect(s)\n",
        "broken",
        "ComparisonLoanConflict_Kd x = 2 conflict|MovedPlace_Kd r moved|RequireFallthrough_Kd () falls")]
    [InlineData(
        Loud + "    public func broken() -> i32\n        H.discard(Loud.init())\n        return 0\nopen struct Base\n" +
        "    public virtual func read(self: objref/Self) -> i32\n        effect confined\n        return 1\nstruct Quiet : Base\n" +
        "    override func read(self: objref/Self) -> i32 => H.broken()\nstruct Other : Base\n    override func read(self: objref/Self) -> i32\n" +
        "        H.discard(Loud.init())\n        return 1\n",
        "broken",
        "UnsatisfiedEffectBound_Kd override func read(self: objref/Self) -> i32 -")]
    [InlineData(
        Loud + "contract Sink\n    func put(self: uniq/Self, value: i32) -> i32\n        effect confined\nstruct S\n    Self is Sink\n" +
        "    public func put(self: uniq/Self, value: i32) -> i32\n        H.discard(Loud.init())\n        return value\ncontract Store\n" +
        "    func keep(self: uniq/Self, value: i32) -> i32\n        effect confined\nstruct T\n    Self is Store\n" +
        "    public func keep(self: uniq/Self, value: i32) -> i32\n        H.discard(Loud.init())\n        return value\n",
        "put",
        "IncompatibleContractImplementation_Kd Self is Store -")]
    public void ABodyWithAFindingLeavesOtherBodiesProblems(string source, string name, string expected)
    {
        var c = MirBuildTest.Compile(source);
        Assert.Empty(c.Binding.Issues);
        var analyzed = MirBuildTest.LibraryRange(c); // Every body's views, the library's included (PLAN G951 U2-T).
        Assert.Empty(analyzed.Findings);
        var views = analyzed.Bodies.ToArray().Select(x => analyzed.Drops.ViewsOf(x.Ordinal)).ToArray();
        var program = new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1); // Unanalyzed: a version's problems are reset only with its bodies (MirProgram.Clear).
        var broken = program.Bodies.ToArray().Single(x => x.Key.Kind == MirBodyKind.Fn && x.Key.Decl?.Name == name);
        program.Findings.Add(new(MirViolation.Callee, broken.Source)); // As MirValidator gives a finding and the body's verdict.
        broken.HasFinding = true;
        new MirAnalysis(c.Types).Run(program, 1);
        Assert.Equal(
            expected.Split('|'),
            program.Problems.All.ToArray().Where(static x => x.Subject.Module == 0)
                .Select(x => $"{x.Code} {Line(c, x.Subject)} {(x.Body == MirProblem.NoBody ? "-" : program.Body(x.Body).Key.Decl!.Name)}")
                .Order(StringComparer.Ordinal));
        views[broken.Ordinal] = 0; // MirDrops.Exclude: an empty entry, every other body's unshifted.
        Assert.Equal(views, program.Bodies.ToArray().Select(x => program.Drops.ViewsOf(x.Ordinal)));
    }

    // R4-M15a, design A3 6.1: A5 runs as the driver's step 4 over the views A1 and A2 completed, which A2's table publishes (ask A-2):
    // every view of a body, two for a pair-generic one, so a Loan conflict is a problem of the version, and none of a body whose A1 arena
    // exceeds the limit (N locals live across N branches, MirInitTest), which records only OwnershipStorageLimit_Kd, though A5's own arena
    // would fit; N reference locals live across N branches fit A1's arena but not A5's, whose own OwnershipStorageLimit_Kd stops it; each
    // limit names its arena (G213, R4-M132).
    [Fact]
    public void A5ChecksTheViewsA1Completed()
    {
        const string Scalars = "    var v{0} = {0}\n|    if flag => v{0} = 1\n|";
        const string Limit = "Ownership.StorageLimit OwnershipStorageLimit_Kd func f(flag: bool) -> i32";
        foreach (var (size, views, line, expected) in new[]
        {
            (64, 1, Scalars, "Ownership.ComparisonLoanConflict ComparisonLoanConflict_Kd x = 2"),
            (13_500, 0, Scalars, Limit + " Initialization over"),
            (2_000, 1, References, Limit + " Loans over"),
        })
        {
            var c = MirBuildTest.Compile(ArenaWorkload(size, line));
            var program = c.BuildMir();
            Assert.Equal([expected], program.Problems.All.ToArray().Select(static (x, i) => (Problem: x, Index: i))
                .Where(static x => x.Problem.Subject.Module == 0)
                .Select(x => $"{x.Problem.Requirement} {x.Problem.Code} {c.SyntaxOf(x.Problem.Subject).ToString().Split('\n')[0].Trim()}" +
                    (x.Problem.Code == DiagnosticCode.OwnershipStorageLimit_Kd ? $" {MirDataflowTest.Limit(program.Problems, x.Index)}" : string.Empty)));
            Assert.Equal(
                [("f", (long)views), ("inspect", 1L), ("pair", 2L)],
                program.Bodies.ToArray().Where(static x => x.Key.Decl?.Name is "f" or "inspect" or "pair")
                    .Select(x => (x.Key.Decl!.Name, program.Drops.ViewsOf(x.Ordinal))).Order());
        }
    }

    // R6-check IC (MirDrops' invariant, H0b §2.1): a body A2's table marks (R4-M102) has an Error problem in MirReport, so generation's
    // check (H5) can read a marked body reaching it as InternalInvariant_Kd: the problem of its code at its subject in the body (one per key,
    // MirReport.Add), or for an inline default copy's, which MirDrops.Problem does not add, its template's of that code and subject in a
    // default template (R4-M69): MirDropTest.Owner's "own" and "copy". The forms: A1's state rules and A2's incomplete layer
    // (Requirements) and A1's and A2's default copies (MirDropTest.Indices, MirDropTest.CopiedLayer); none merges a disagreement. A1's arena
    // limit marks its own body (MirDropTest.OnlyA1sArenaLimitMarksItsBody). Every code A1 and A2 mark a body with is an Error in the catalog,
    // DefaultArgumentMove_Kd (MirInitTest.ADefaultCannotMoveItsPreparedSlot) and a broken contract's InternalInvariant_Kd included.
    [Fact]
    public void AMarkedBodyHasAnError()
    {
        Assert.All(
            new[]
            {
                DiagnosticCode.UninitializedPlace_Kd, DiagnosticCode.MovedPlace_Kd, DiagnosticCode.ReassignedLet_Kd, DiagnosticCode.StaticMovePathRequired_Kd,
                DiagnosticCode.DefaultArgumentMove_Kd, DiagnosticCode.OwnershipStorageLimit_Kd, DiagnosticCode.InternalInvariant_Kd,
            },
            static x => Assert.True(DiagnosticEntries.TryGet(x, out var entry) && entry.Severity == DiagnosticSeverity.Error, x.ToString()));
        var marks = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var source in new[] { Requirements, MirDropTest.Indices, MirDropTest.CopiedLayer })
        {
            var program = MirBuildTest.Compile(source).BuildMir();
            foreach (var body in program.Bodies.ToArray())
            {
                if (program.Drops.Incomplete(body.Ordinal) is (var code, _))
                {
                    marks.Add($"{body.Key.Kind} {code} {MirDropTest.Owner(program, body.Ordinal)}");
                }
            }
        }

        Assert.Equal(
            [
                "DefaultTemplate MovedPlace_Kd own", "Fn MovedPlace_Kd copy", "Fn MovedPlace_Kd own", "Fn ReassignedLet_Kd own",
                "Fn StaticMovePathRequired_Kd own", "Fn UninitializedPlace_Kd own",
            ],
            marks);
    }

    // G308 S3 (V16): the analyses (A1-A6) of the program of P_n's equality (MirBuildTest.Dag) at n = 16 and 20 have no problem. Fails before
    // G308: the comparison's body builds its 2^n leaves, whose arena exceeds A1's, OwnershipStorageLimit_Kd at n = 16.
    [Fact]
    public void ADagComparisonHasNoAnalysisProblem()
    {
        foreach (var n in new[] { 16, 20 })
        {
            var c = MirBuildTest.Compile(MirBuildTest.Dag(n, MirBuildTest.DagOperator));
            var program = c.BuildMir();
            Assert.Empty(program.Findings);
            Assert.Equal([], program.Problems.All.ToArray().Select(static (x, i) => (Problem: x, Index: i)).Where(static x => x.Problem.Subject.Module == 0)
                .Select(x => $"n = {n}: {x.Problem.Requirement} {x.Problem.Code} {Line(c, x.Problem.Subject)}" +
                    (x.Problem.Code == DiagnosticCode.OwnershipStorageLimit_Kd ? $" {MirDataflowTest.Limit(program.Problems, x.Index)}" : string.Empty)));
        }
    }

    // DECISIONS R5-M168, PLAN G951 (E1, E3): at check, steps 1 and 4 (A3, A5) judge only the root modules' bodies, step 3 only their
    // obligations and MirOrigins.Findings only their layers' rows, so this is the library's check of them, on each target, at full strength
    // through the driver check uses with the library as a root module: a library construction record, validator finding or analysis problem
    // fails it (the library ships with the compiler), A1's arena limit included, and a broken C1-F4 view contract throws (DECISIONS BU-102).
    // It reuses the compilation's TyCtxt, whose view throws again at every later read. Every unit changing the library, MIR construction,
    // the validator or A1-A5 runs it. PLAN G950's row M3 (design §R1.4, re-review RN4): the check, the checked set's records included
    // (A3b), runs in two versions of one compilation through one builder, analysis and collector and finds none in either, and each version
    // judges every body with A3 and A5 and collects the same checked set again: a library segment kept across versions (G950-K) is still
    // judged in each. MirCensusTest.TheLibraryHasNoProblems reads the library check's build as a census set, which adds the census's
    // classification by the A6 pairs and its TSV.
    [Theory]
    [InlineData("x86_64-pc-windows-msvc")]
    [InlineData("i686-unknown-linux-gnu")]
    public void TheLibraryHasNoAnalysisProblem(string target)
    {
        var c = Compilation.CreateForTest();
        Assert.True(c.Prepare(target));
        c.Kotonoha.AddSource(new SourceDocument("Program.kimi", "public func main() => ()\n"));
        var (builder, analysis, collector) = (new MirBuilder(c), new MirAnalysis(c.Types), new Kimi.Compiler.Backend.InstanceCollector(c.Types, c.Layout));
        var collected = (0, 0);
        for (var version = 1; version <= 2; version++)
        {
            Assert.True(c.Bind().IsComplete);
            var program = builder.Build(SyntaxTable.LibraryModule + 1); // Unanalyzed: a version's problems are reset only with its bodies (MirProgram.Clear).
            Assert.Contains(program.Bodies.ToArray(), static x => x.Source.IsLibrary);
            analysis.Run(program, SyntaxTable.LibraryModule + 1);
            var set = collector.Run(program, SyntaxTable.LibraryModule + 1);
            Assert.Equal([], program.Records(MirRecordClass.Construction).Concat(program.Records(MirRecordClass.Collection))
                .Select(x => $"version {version}: record {x.Code} {Line(c, x.Subject)}")
                .Concat(program.Findings.Select(x => $"version {version}: finding {x.Rule} {Line(c, x.Subject)}"))
                .Concat(program.Problems.All.ToArray().Where(static x => !x.IsRecord).Select(x =>
                    $"version {version}: {x.Requirement} {x.Code} in {(x.Body >= 0 ? program.Body(x.Body).Key.Decl?.Name : "-")}: {Line(c, x.Subject)}")));
            var now = (set.RootCount, set.Items.Length);
            Assert.Equal((version, 2 * program.Bodies.Length, program.Version, version == 1 ? now : collected), (version, analysis.Judgments, set.Version, now));
            collected = now;
        }
    }

    // PLAN G951 U1 (R2.4): a build whose root range is the program's, analyzed by the driver (A4's rounds over the one stepping path), judges
    // as the eager build of another compilation of the same source: the same merged problems with their requirement, record class,
    // ordinal, reason, members (body and views) and facts, the same validator findings and construction records, and each body it built
    // with the eager body's A2 table; it builds fewer library bodies; and the version is Open after the run, for the collector's lookups.
    // Labels (SPEC): X1 valid (8.11.4; Stopwatch.reset has no environment effect, 8.11.2); X2 invalid (start reads the counter, an
    // environment effect, so the confined bound fails at the argument: UnsatisfiedEffectBound_Kd, 8.11.4); Yp invalid, the same record at
    // each of its two arguments (start's, and noisy's Console output, an environment effect, 8.11.2; 23.1.2); X3 valid (10.5.3, 7.7.4); H1
    // valid (22.9.2, 16.2.1); the examples and milestones valid; Requirements invalid (problems of the recording rules, above). X2 needs
    // A4's second round (start, first named by its obligation); Yp too, while noisy's obligation is decided in the first, so only the
    // commit rule keeps the report's order; H1, Utf8Formatting and Milestone31 one for a destructor, a witness and storage bodies first
    // named by the solve.
    [Theory]
    [InlineData("X1")]
    [InlineData("X2")]
    [InlineData("Yp")]
    [InlineData("X3")]
    [InlineData("H1")]
    [InlineData("docs/examples/Hello/Hello.kimi")]
    [InlineData("tests/milestones/Milestone26.kimi")]
    [InlineData("docs/examples/Utf8Formatting/Utf8Formatting.kimi")]
    [InlineData("docs/examples/Ranges/Ranges.kimi")]
    [InlineData("tests/milestones/Milestone31.kimi")]
    [InlineData("tests/milestones/Milestone35.kimi")]
    [InlineData("Requirements")]
    public void ALazyBuildIsAnalyzedAsTheEagerOne(string name)
    {
        var source = LazySource(name);
        var eager = Analyzed(source, static _ => SyntaxTable.LibraryModule + 1);
        var lazy = Analyzed(source, static c => c.SourceModules.Length);
        Assert.Equal(Facts(eager), Facts(lazy));
        var tables = eager.Bodies.ToArray().ToDictionary(Key, x => Table(eager, x));
        Assert.All(lazy.Bodies.ToArray(), x => Assert.Equal(tables[Key(x)], Table(lazy, x)));
        Assert.True(Library(lazy) < Library(eager), $"{Library(lazy)} of {Library(eager)} library bodies");
        Assert.Equal(MirProgram.Phase.Open, lazy.Demands);
    }

    // PLAN G951 U1 (moved from U0): Hello built with its own root range and analyzed builds the 5 library bodies its analyses read.
    [Fact]
    public void ALazyHelloBuildsTheLibraryBodiesItReads()
        => Assert.Equal(5, Library(Analyzed(LazySource("docs/examples/Hello/Hello.kimi"), static c => c.SourceModules.Length)));

    // PLAN G951 U1 (R3-N2): a consumer steps after its round missed, and a round misses only at a body built since the last step, so a step
    // with every body stepped is a broken contract, never a rerun (its loop would not end). X2 as above.
    [Fact]
    public void AStepWithEveryBodySteppedIsABrokenContract()
    {
        var c = MirBuildTest.Compile(LazySource("X2"));
        var analysis = new MirAnalysis(c.Types);
        var program = analysis.Run(new MirBuilder(c).Build(c.SourceModules.Length), c.SourceModules.Length);
        Assert.Throws<InvalidOperationException>(() => analysis.Step(program, c.SourceModules.Length));
    }

    // PLAN G951 U2-H (U1 review N7; the Back's C-378 A2), row H3-C through Compilation (U2's N8; the design review of U2-K-b's N5):
    // Compilation.JudgedWithoutProblem, hover's ownership line, requires A2's entry of the body (MirDropTable.Holds): a body its version
    // built and no step stepped has no A1 or A2 facts, so it is not judged without a problem; once a version steps it, it is. A chain of
    // 19 distinct functions whose last makes an Array<Box^91<T>> at T = Box^8100<i32> is valid (SPEC 8.13.3) and rejected where the
    // library's Array.initCapacity forms its local uniq/Array<...> past IMPL A.4's height (TypeHeightLimit_Kd at the requesting call,
    // where the collector refuses the instance after its lookup built the body; the local's glue past the type-driven cap,
    // GenerationResourceLimit_Kd), so nothing steps initCapacity: the premise (built at its library ordinal, not held) is asserted before
    // the judgment is read; the edit into an Array<u8> with a capacity (valid) steps it. G950KeptPathTest's row K1-K reads the same
    // program (before R7-T1 both read swap at 70 nested arrays, the storage-nesting gap; B's ruling 14). Replaces the seam that injected
    // an explicit program by reflection. Fail-before: the judgment read the body's existence, findings, records and problems only, so the
    // unstepped body read as judged.
    [Fact]
    public void ABodyBuiltButNotSteppedIsNotJudged()
    {
        var c = MirBuildTest.Compile(InstanceCollectorTest.DeepSource("capacity91"));
        _ = c.Analyze();
        Assert.Equal([DiagnosticCode.GenerationResourceLimit_Kd, DiagnosticCode.TypeHeightLimit_Kd], c.Problems.Select(static x => x.Code).Order());
        var (program, eager) = (c.BuildMir(), new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1));
        var body = Assert.Single(program.Bodies.ToArray(), static x => x.Source.IsLibrary && x.Key.Decl?.Name == "initCapacity");
        Assert.Equal((eager[body.Key]!.Ordinal, false), (body.Ordinal, program.Drops.Holds(body.Ordinal)));
        var declaration = body.Key.Decl!;
        Assert.False(c.JudgedWithoutProblem(declaration));
        Edit(c, "let a = Array<u8>.init(capacity: 1)\n");
        _ = c.Analyze();
        Assert.Empty(c.Problems);
        Assert.True(c.JudgedWithoutProblem(declaration));
    }

    // PLAN G951 U2 (the review's N1: hover's rows H1 and H2 restated at Compilation.JudgedWithoutProblem, since hover writes the ownership
    // line only for a virtual or override declaration and the library declares none): after Hello's analysis Console.writeLine, which
    // Hello reaches, is judged without a problem, and Stopwatch.start, which it never reaches, is not: the compilation built no body for
    // it (DECISIONS R9-M9; a sealed lookup reads only). Hello is valid (SPEC 22.7). Fail-before: Compilation built and analyzed every
    // library body, so start read as judged.
    [Fact]
    public void ALibraryFunctionTheProgramNeverReachesIsNotJudged()
    {
        var c = MirBuildTest.Compile(LazySource("docs/examples/Hello/Hello.kimi"));
        var start = MirBuildTest.Library(new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1), MirBodyKind.Fn, "start");
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.JudgedWithoutProblem(c.Library.GetSymbol(KimiDeclarationId.WriteLine)!));
        Assert.Null(c.BuildMir()[start]);
        Assert.False(c.JudgedWithoutProblem(start.Decl!));
    }

    // Row H2-K (PLAN G951 U2-K-b; M-K1's Q1, HOVER's ownership line): a library function an earlier version of the compilation reached and
    // the latest does not stays judged without a problem, since the kept library list keeps its body, stepped by the library step of
    // every later version of the segment (a fresh pipeline would have no body: pending). X3 (valid, SPEC 10.5.3, 7.7.4) reaches
    // Stopwatch.start; the edit into Hello (valid, SPEC 22.7) does not.
    [Fact]
    public void ALibraryFunctionAnEarlierVersionReachedStaysJudged()
    {
        var c = MirBuildTest.Compile(LazySource("X3"));
        var start = MirBuildTest.Library(new MirBuilder(c).Build(SyntaxTable.LibraryModule + 1), MirBodyKind.Fn, "start");
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.JudgedWithoutProblem(start.Decl!));
        Edit(c, LazySource("docs/examples/Hello/Hello.kimi"));
        Assert.True(c.Analyze().IsVerified, MinimalEmissionTest.Describe(c));
        Assert.True(c.JudgedWithoutProblem(start.Decl!));
    }

    // PLAN G951 U2, rows S1 and its guard (the design's §4; the review's N3): the record rule (SPEC 23.1.2, 23.2.2; DECISIONS R5-M168; the
    // owner's O-378 (a)) as a MIR-layer model, in which the root range 1 makes Lib stand for the library, whose bodies a program builds
    // and steps only where it reaches them. Labels: as SPEC programs both are invalid (Lib is a source module of the unit, and 23.1.2
    // reports broken's UninitializedPlace_Kd, SPEC 15.1.1, called or not); in the model, root calling ok is accepted and its twin
    // calling broken is rejected at Lib's `return n`. The library check's range (every body built) rejects both; through Compilation,
    // whose root range is its source modules, Lib's included, both stay rejected (the guard: the range is the source modules', not
    // module 0's). The model passes before U2 too (explicit builders): it pins the rule; the declared move itself is the CLI probe's.
    [Theory]
    [InlineData("ok()", false)]
    [InlineData("broken(true)", true)]
    public void ALibraryBodysRecordIsWhereAProgramReachesIt(string call, bool reaches)
    {
        const string Lib = "public group Api\n    public func ok() -> i32 => 1\n    public func broken(c: bool) -> i32\n        var n: i32\n" +
            "        if c\n            n = 1\n        return n\n";
        var source = $"public func main() -> ()\n    _ = Lib.Api.{call}\n    return\n";
        string[] record = ["UninitializedPlace_Kd n"];
        foreach (var (range, expected) in new[] { (SyntaxTable.LibraryModule + 1, record), (1, reaches ? record : []) })
        {
            var c = Bound(source, Lib);
            Assert.Equal(expected, Errors(c, new MirAnalysis(c.Types).Run(new MirBuilder(c).Build(range), 1)));
        }

        var compiled = Bound(source, Lib);
        Assert.Equal(record, Errors(compiled, compiled.BuildMir()));

        static Compilation Bound(string root, string lib)
        {
            var c = ModuleBindingTest.Create(root, lib);
            Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
            Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
            return c;
        }

        static string[] Errors(Compilation c, MirProgram program)
            => [.. program.Problems.All.ToArray().Where(static x => !x.IsRecord).Select(x => $"{x.Code} {Line(c, x.Subject)}")];
    }

    // PLAN G951 U2, rows P1 and P2 with the review's P4 and P5 (the record move the owner's O-378 (a) and O-381 (b) declare): a library
    // body's records show only in a program that reaches it, directly, through another library body or through a generic instance.
    // The probe adds defective bodies to the library (SPEC 15.1.1: `first` and `second` are not initialized on every path; a defective
    // library body is a compiler defect, SPEC 23.1.1, judged by its own inputs, DECISIONS R5-M168): broken, caller (a library body
    // calling broken) and the generic brokenOf. Labels: each program is valid as a program (SPEC 22.7, 7.2.3); its expected records are
    // those of the defective bodies it reaches. Fail-before: Compilation built and stepped every library body, so each program showed
    // both records (as `kimi check` did in the design's and the review's CLI probes, cli-p1p2.log and cli-p1p5.log).
    [Theory]
    [InlineData("Console.writeLine(\"Hello, world!\")", "")]
    [InlineData("_ = Kimi.G951Probe.broken(true)", "first")]
    [InlineData("_ = Kimi.G951Probe.caller()", "first")]
    [InlineData("_ = Kimi.G951Probe.brokenOf(1, true)", "second")]
    public void AProgramShowsALibraryBodysRecordsOnlyWhereItReachesIt(string program, string reached)
    {
        const string Probe = "public group G951Probe\n    public func broken(condition: bool) -> i32\n        var first: i32\n        if condition\n" +
            "            first = 1\n        return first\n    public func caller() -> i32 => G951Probe.broken(true)\n" +
            "    public func brokenOf<T>(value: T, condition: bool) -> i32\n        var second: i32\n        if condition\n" +
            "            second = 2\n        return second\n";
        var c = CompilationTestHelper.Parse(program + "\n");
        var library = CompilationTestHelper.UseEditedLibrary(c, static x => x.Kotonoha.AddSource(new("G951Probe.kimi", Probe)));
        Assert.True(c.Bind().IsComplete, MinimalEmissionTest.Describe(c));
        Assert.True(c.Binding.CheckStartup(OutputKind.Application).IsComplete);
        string[] expected = reached.Length == 0 ? [] : [$"UninitializedPlace_Kd {reached}"];
        Assert.Equal(expected.Length == 0, c.Analyze().IsVerified);
        Assert.Equal(expected, c.Problems.Select(x => $"{x.Code} {Line(c, x.Subject)}"));

        // h7 and g1 (PLAN G949 Stage 2 U3): the library is frozen through the seam and read, so a second compilation over it shows the
        // reached body's record again, once, and the first compilation's records are its own.
        var other = CompilationTestHelper.Parse(program + "\n");
        other.UseLibrary(library);
        Assert.True(other.Bind().IsComplete, MinimalEmissionTest.Describe(other));
        Assert.True(other.Binding.CheckStartup(OutputKind.Application).IsComplete);
        Assert.Equal(expected.Length == 0, other.Analyze().IsVerified);
        Assert.Equal(expected, other.Problems.Select(x => $"{x.Code} {Line(other, x.Subject)}"));
        Assert.Equal(expected, c.Problems.Select(x => $"{x.Code} {Line(c, x.Subject)}"));
    }

    // PLAN G950 (design §R1.1 (b), the implementation review's M1): the library step's problems (step 2's A1 and A2) are kept as data and
    // replayed at the library step in a version that keeps the library segment: one analysis over two versions of one compilation reports
    // an A1 problem seeded into a library body after each build (a copy of a new Var no path initializes, in a new block the entry block
    // enters first) in each version, at its location, once. With G950-K the second version keeps the segment, so the row pins the replay
    // on the kept path (as InstanceCollectorTest.TheLibraryRangeChecksALibraryBodyInEveryVersion pins A3b there).
    [Fact]
    public void ALibraryStepProblemIsInEveryVersion()
    {
        var c = Compilation.CreateForTest();
        var (builder, analysis) = (new MirBuilder(c), new MirAnalysis(c.Types));
        for (var version = 1; version <= 2; version++)
        {
            Assert.True(c.Bind().IsComplete, string.Join('\n', c.Binding.Issues));
            var program = builder.Build(SyntaxTable.LibraryModule + 1);
            var body = program.LibraryBodies[0];
            var source = body.Blocks[0].Terminator.Source;
            var unset = new MirPlace(body.AddLocal(c.Types, new(BoundType.I32, MirLocalKind.Var, source)));
            var into = new MirPlace(body.AddLocal(c.Types, new(BoundType.I32, MirLocalKind.Var, source)));
            var block = body.AddBlock();
            body.Push(block, MirStatement.Assign(into, MirRvalue.Use(body.AddOperand(MirOperand.Copy(unset))), source));
            body.Terminate(block, body.Blocks[0].Terminator);
            body.Terminate(0, MirTerminator.Goto(block, source));
            analysis.Run(program, 0);
            Assert.Equal(
                [(version, DiagnosticCode.UninitializedPlace_Kd, body.Subject(source), body.Ordinal)],
                program.Problems.All.ToArray().Where(static x => !x.IsRecord).Select(x => (version, x.Code, x.Subject, x.Body)));
        }
    }

    // V16: a warm report allocates nothing: clearing keeps the storage the problems of a version need.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmReportAllocatesNothing()
    {
        var report = new MirReport();
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            report.Clear();
            for (var i = 0; i < 64; i++)
            {
                report.Add(i % 2 == 0 ? new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, (i % 48) + 1), 0, 1UL << (i % 3))
                    : new(DiagnosticCode.UninitializedPlace_Kd, Uninitialized, new(0, (i % 48) + 1), 0, 1UL << (i % 3)));
            }
        }));
        Assert.Equal(64 - 16, report.All.Length);
    }

    // R6-check H3-2: a warm version's Merged allocates nothing: computed once, on its first read, in the storage an earlier version left,
    // its derived problems' causes remapped and merged.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmMergedViewAllocatesNothing()
    {
        var report = new MirReport();
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            report.Clear();
            for (var i = 0; i < 64; i++)
            {
                ReadOnlySpan<ProblemFact> cause = [new(ProblemFactKind.Cause, new(0, i % 24), i - 1)];
                _ = i % 2 == 0 ? report.Add(new(DiagnosticCode.MovedPlace_Kd, Moved, new(0, (i % 24) + 1), i / 24, 0b01))
                    : report.Add(new(DiagnosticCode.UninitializedPlace_Kd, Uninitialized, new(0, (i % 24) + 1), i / 24, 0b01), cause);
            }

            _ = report.Merged;
            _ = report.MergedFacts(1);
        }));
        Assert.Equal((64, 24), (report.All.Length, report.Merged.Length));
        Assert.Equal([0, 24, 48], report.Members(0).ToArray());
        Assert.Equal([new ProblemFact(ProblemFactKind.Cause, new(0, 1), 0)], report.MergedFacts(1).ToArray());
    }

    // DIAGNOSTICS 4.3, DECISIONS R5-M186: A3's problem at a falling failure body has one Cause fact of Value -1 (a Binding cause) per site
    // its row names, so MirReport's rule derives it; a failure body written in source keeps a direct problem. Fail-before: no fact.
    [Theory]
    [MemberData(nameof(MirBuildTest.GuessedFailureBodies), MemberType = typeof(MirBuildTest))]
    public void AFallthroughRestsOnItsGuessedSites(string source, string sites)
    {
        var c = MinimalEmissionTest.Analyze(source);
        var problems = c.BuildMir().Problems;
        var index = Assert.Single(
            Enumerable.Range(0, problems.All.Length), i => problems.All[i] is { Code: DiagnosticCode.RequireFallthrough_Kd, Subject.Module: 0 });
        var facts = problems.Facts(index).ToArray();
        Assert.All(facts, static x => Assert.Equal((ProblemFactKind.Cause, -1L), (x.Kind, x.Value)));
        Assert.Equal(sites, MirBuildTest.Sites(c, problems.All[index].Subject, facts.Select(static x => x.Site)));
    }

    // V16: A3 on a body it judged before allocates nothing, a static's too: its walks and the report keep their storage.
    [Trait("Purpose", "Allocation")]
    [Fact]
    public void AWarmLintRunAllocatesNothing()
    {
        var c = MirBuildTest.Compile(RequireEnds(8) + "struct Held\n    public init() => ()\n    drop => ()\ngroup Kept\n    public let held: Array<(i32, Held)> = []\n");
        var bodies = c.BuildMir().Bodies.ToArray().Where(static x => x.Key.Decl?.Name is "nest" or "held").ToArray();
        var (lints, report) = (new MirLints(c.Types, new MirReach()), new MirReport());
        Assert.Equal(0, AllocationMeasurement.Measure(() =>
        {
            report.Clear();
            foreach (var body in bodies)
            {
                lints.Run(body, report);
            }
        }));
        Assert.Equal(9, report.All.Length);
    }

    // The arena workload (A5ChecksTheViewsA1Completed, OwnershipStorageLimitTest.TheMirsArenaLimitPublishesBesideIndependentErrors):
    // `f`, with each '|'-separated part of `line` repeated `size` times with its index, then a Loan conflict at `x = 2`.
    internal static string ArenaWorkload(int size, string line)
    {
        var text = new StringBuilder("func inspect(value: ref/i32) => ()\nfunc pair<s/T>(p: s/T) -> ()\n    s is owner or uniq\n    let v = p@move\n")
            .Append("func f(flag: bool) -> i32\n    var x = 1\n    var y = 2\n    let r = x@ref\n");
        foreach (var part in line.Split('|'))
        {
            for (var n = 0; n < size; n++)
            {
                text.AppendFormat(System.Globalization.CultureInfo.InvariantCulture, part, n);
            }
        }

        return text.Append("    x = 2\n    inspect(r)\n    return x\n").ToString();
    }

    // A body's A2 table: its rows, points, flags, views and first problem (InstanceCollectorTest's lazy rows read it too).
    internal static string Table(MirProgram program, MirBody body)
    {
        var drops = program.Drops;
        return $"{string.Join(", ", drops.RowsOf(body.Ordinal).ToArray())} | {string.Join(", ", drops.PointsOf(body.Ordinal).ToArray())} | " +
            $"{drops.FlagsOf(body.Ordinal)} {drops.ViewsOf(body.Ordinal)} {drops.Incomplete(body.Ordinal)?.Code}";
    }

    // A source of the lazy rows: PLAN G951's X1, X2 (a library function at a Callable binding declaring confined), the review's Yp (X2's use,
    // then a root function's), X3, H1 (a library heap buffer dropped), Requirements, or a repository file; G950KeptPathTest's row KV-2
    // reads X1 and X2.
    internal static string LazySource(string name)
    {
        const string apply = "func apply<F>(action: ref/F) -> ()\n    F is Callable<(uniq/::Kimi.Time.Stopwatch) -> ()>\n        effect confined\n" +
            "    var watch = ::Kimi.Time.Stopwatch.init()\n    action(watch@uniq)\n\n";
        return name switch
        {
            "X1" => apply + "apply(::Kimi.Time.Stopwatch.reset)\n",
            "X2" => apply + "apply(::Kimi.Time.Stopwatch.start)\n",
            "Yp" => apply + "func noisy(watch: uniq/::Kimi.Time.Stopwatch) -> ()\n    Console.writeLine(\"noisy\")\n\n" +
                "apply(::Kimi.Time.Stopwatch.start)\napply(noisy)\n",
            "X3" => MirBuildTest.StopwatchAction,
            "H1" => "let buffer = ::Kimi.Text.heap(16)\n",
            "Requirements" => Requirements,
            _ => Repository.ReadText(name.Split('/')),
        };
    }

    // The rows of each DIAGNOSTICS table whose header line `header` selects, each row its trimmed cells (A6Rows; MirPublicationTest's A6
    // fact tables).
    internal static IEnumerable<string[]> DiagnosticsRows(Func<string, bool> header)
    {
        var lines = Repository.ReadText("docs", "dev", "DIAGNOSTICS.md").Split('\n');
        return lines.Index().Where(x => header(x.Item)).SelectMany(x => lines.Skip(x.Index + 2).TakeWhile(static y => y.StartsWith('|')))
            .Select(static x => x.Split('|')[1..^1].Select(static y => y.Trim()).ToArray());
    }

    // The names a table cell writes in backticks.
    internal static IEnumerable<string> Names(string cell) => Regex.Matches(cell, "`([^`]+)`").Select(static x => x.Groups[1].Value);

    // The requirement kinds a MIR analysis records: the Ownership partition's members and A3's ControlFlow.
    private static DiagnosticRequirement[] RecordedKinds()
        => [.. Enum.GetValues<OwnershipRequirement>().Select(DiagnosticRequirement.Ownership), DiagnosticRequirement.ControlFlow];

    // N requires whose failure bodies complete: in sequence in sequence(), nested in nest().
    private static string RequireEnds(int n)
    {
        var text = new StringBuilder("func sequence(flag: bool)\n");
        for (var i = 0; i < n; i++)
        {
            text.Append("    require flag else => ()\n");
        }

        text.Append("func nest(flag: bool)\n");
        for (var i = 1; i <= n; i++)
        {
            text.Append(' ', 4 * i).Append("require flag else\n");
        }

        return text.Append(' ', 4 * (n + 1)).Append("()\n").ToString();
    }

    // The first line of a syntax's text.
    private static string Line(Compilation c, SourceRef syntax) => c.SyntaxOf(syntax).ToString().Split('\n')[0].Trim();

    // A compilation's next Binding pass: its program edited into a source, then a final pass and the startup check.
    private static void Edit(Compilation c, string source)
    {
        c.Kotonoha.RootKoto.Clear();
        c.Kotonoha.CreateCodeContext().Parse(c.Kotonoha.RootKoto, source);
        c.Binding.Bind(BindingMode.Final);
        _ = c.Binding.CheckStartup(OutputKind.Application);
    }

    // A compilation of a source, built with a root range and analyzed with its source modules as roots, as Compilation's driver does.
    private static MirProgram Analyzed(string source, Func<Compilation, int> range)
    {
        var c = MirBuildTest.Compile(source);
        return new MirAnalysis(c.Types).Run(new MirBuilder(c).Build(range(c)), c.SourceModules.Length);
    }

    // Every merged problem in report order with its requirement, record class, ordinal, reason, members (body and views) and facts, then
    // the validator findings and the construction records.
    private static string[] Facts(MirProgram program)
    {
        var report = program.Problems;
        var rows = new List<string>();
        for (var i = 0; i < report.Merged.Length; i++)
        {
            var merged = report.Merged[i];
            var members = report.Members(i).ToArray().Select(x => report.All[x].Body is >= 0 and var body ? $"{Key(program.Body(body))}/{report.All[x].Views:x}" : $"{report.All[x].Body}");
            var facts = report.MergedFacts(i).ToArray().Select(static x => $"{x.Kind}@{x.Site}={x.Value}");
            rows.Add($"{merged.Code} {merged.Subject} {merged.Requirement} {merged.Class} {merged.Ordinal} {merged.Reason} [{string.Join(", ", members)}] [{string.Join(", ", facts)}]");
        }

        return [.. rows, .. program.Findings.Select(static x => $"finding {x.Rule} {x.Subject}"),
            .. program.Records(MirRecordClass.Construction).Select(static x => $"record {x.Code} {x.Subject}")];
    }

    // A body's definition across compilations: its kind, index and syntax.
    private static string Key(MirBody body) => $"{body.Key.Kind} {body.Key.Index} {body.Source}";

    private static int Library(MirProgram program) => program.Bodies.ToArray().Count(static x => x.Source.IsLibrary);

    [Collection<AllocationIsolationCollection>]
    [Trait("Purpose", "Allocation")]
    public class AllocationTests
    {
        // V16, DECISIONS R4-M7a: N falling requires in sequence and N nested are N problems each, every one in every view (1: its body's one,
        // MirCases.Every), and the MIR and the cold build's allocation, A3's included, grow linearly with N.
        [Fact]
        public void RequireEndsScaleLinearly()
        {
            var (sizes, work, compilations, programs) = (new[] { 16, 32, 64 }, new long[3], new Compilation[3], new MirProgram[3]);
            var allocated = AllocationMeasurement.MeasureSeries(sizes.Length, i =>
            {
                var c = compilations[i] = MirBuildTest.Compile(RequireEnds(sizes[i]));
                return () => programs[i] = c.BuildMir();
            });
            for (var i = 0; i < sizes.Length; i++)
            {
                var (c, program) = (compilations[i], programs[i]);
                work[i] = program.Bodies.ToArray().Sum(static x => x.Blocks.Length + x.Statements.Length);
                var problems = program.Problems.All.ToArray();
                Assert.All(problems, static x => Assert.Equal((DiagnosticCode.RequireFallthrough_Kd, 1UL), (x.Code, x.Views)));
                Assert.Equal([sizes[i], sizes[i]], new[] { "sequence", "nest" }.Select(name => problems.Count(x => Function(c.SyntaxOf(x.Subject)) == name)));
            }

            Assert.True(work[2] - work[1] <= (2 * (work[1] - work[0])) + 8, $"MIR size {string.Join(", ", work)}");
            Assert.True(allocated[2] - allocated[1] <= 3 * (allocated[1] - allocated[0]), $"cold build allocation {string.Join(", ", allocated)}");

            static string? Function(Koto node) => node is FunctionKoto function ? function.Name : node.Parent is { } parent ? Function(parent) : null;
        }
    }
}
