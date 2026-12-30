// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

// Owns the MIR analyses (P7–P9) of one program version (DECISIONS R4-M1, R4-M2a).
// Input: a built and validated MirProgram and its root modules, the range of Source.Module Compilation gives the collector too.
// Output: its Problems for that version, which the analyses add through MirReport after the construction records (MirProgram.Clear and
// ClearProgram reset them, R6-check H3-1), and the version's count of judgments (Judgments), which the library check reads in each version.
// Runs them once per version, after build and validation: the version alone keys the run because an instance analyzes the programs of
// one builder (Compilation pairs its analysis with its builder; a test or measurement makes both), which builds a version with one root
// range and every version with the library on one side of it (MirBuilder.Build), so the program and its library segment alone key the
// library step: a kept library segment has its builder's shape; that build range is the builder's, not Run's rootModules. The steps run in a fixed order, one line per step
// (a judged body's steps 1 and 2 together, another body's step 2 only); a step's details are in the comment of the method that runs it
// or in its analysis's contract:
// 0. the library step (PLAN G950, G951 U2-K): step 2 of the library list's bodies (LibraryBodies) the library stores do not hold yet,
//    from the library state's position (all of them in a new library segment), whose facts (A2's library store, A4's library locals)
//    and problems are a function of the body alone (R5-M168); a new segment's problems are kept as data and replayed here in every
//    other version of that library segment, so the report equals a rebuild's row for row; the state is set only after the step, so a
//    step that throws leaves none (G950 N4); then the judged library bodies' A3 (the library check's root range only), which is judged
//    work and runs every version;
// 1. per judged program body, A3;
// 2. per program body, per view A1, then A2, then A4's local facts;
// 3. A4 over the program, in rounds;
// 4. A5: the Origin stratum's judgment of each judged nested body, whose relations count in the bodies that name it (SPEC 15.6.4), all of them
//    first, since a Closure in a parameter's default is copied into callers of any declaration; then per judged body, a layer body's included
//    (DECISIONS R7-M115), any other body's judgment, the problems of either (a Debug build then checks its view, MirOrigins.Covered) and the
//    Loan stratum per view;
// 5. A6 inside MirReport.
// Steps 1 and 2 have one path (Step): the version's bodies built since the last step, in build order, a body a lookup builds
// meanwhile included (MirProgram's demand point, PLAN G951); the library step has stepped the library list's, whose facts are kept or
// new, so a version's stepping starts at the library list's length, a position of the build-order list (MirProgram.Bodies). A consumer of
// step-2 facts meets a body built since then (MirDropTable.Holds): A4's round here misses and commits nothing, and its driver steps and
// runs it again until a round is clean; a collector run stops before it, and its driver (Compilation.Collect) steps and runs it again,
// resuming there, until a run reaches its end (PLAN G337 U2).
// Input rule (DECISIONS R5-M168, PLAN G951): steps 1 and 4 judge the bodies of the root modules (Judged), step 3 the obligations whose
// subject is in them, whose problems are the program's; a body or declaration outside them is
// built from its library definition alone, so its verdicts are the same in every program. Steps 2 and 3 visit every body without a
// validator finding (step 2 of a library body at the library step): A4 composes library callees' local facts and code generation reads
// A2's tables. The library's own verdicts are MirAnalysisTest.TheLibraryHasNoAnalysisProblem's, the check every unit changing the
// library, MIR construction, the validator or A1-A5 runs.
// Owns one instance of each analysis, one of the Origin stratum more per judged nested body, and their shared scratch for the compilation's
// lifetime, arrays reset by counts; each analysis unit
// adds its field and its pass row at its step: step 1 in Steps, step 2 in Body, steps 0, 3 and 4 in Run (A5 with its own loop over the
// bodies after A4's, Borrows per body). A2's table (MirProgram.Drops) is per version, like the problems (MirProgram clears its program
// store where a version starts, F18): its library store per library segment, which only the library step writes (MirDropTable.LibraryHolds;
// a new segment's step clears both stores first, a kept segment's continues the library store). The library state is keyed on the program whose library
// segment it holds and on that segment (MirProgram.LibrarySegment), so any other program or a segment built again takes the library step.
// Invariants: while step 4 judges, the program's demand table is Judging: no lookup may build a body.
// Must not read syntax, HIR or plans, publish, decide acceptance, or read a body with a validator finding (MirBody.HasFinding, DECISIONS
// R5-M183): steps 1, 2 and 4 skip it (MirDrops.Exclude closes its empty table entry); A4 composes a body with one as Derived
// (MirEffects.Views), also as a static's initializer a site's row composes (MirEffects.Spread, Without), so its keys decide no effect conflict.

namespace Kimi.Compiler.Mir;

/// <summary>The driver of the MIR analyses (plan P7–P9), whose problems decide acceptance (DECISIONS R5-M185): <see cref="Run"/>
/// analyzes a program version once; a repeated run of the same version keeps its problems.</summary>
internal sealed class MirAnalysis
{
    private readonly MirCases cases;
    private readonly MirMoveData moves;
    private readonly MirLints lints;
    private readonly MirDataflow flow;
    private readonly MirInit init;
    private readonly MirDrops drops;
    private readonly MirEffects effects;
    private readonly MirBorrows borrows;
    private readonly MirOrigins origins; // A5's Origin stratum (2a0-D D13), of a body that is not nested.
    private readonly List<MirOrigins> nested = []; // Of the judged nested bodies, one each in the bodies' order: judged first, read at the body's turn.
    private readonly TyCtxt types; // The after-run body sites' owner (PLAN G651 U2b R5).
    private readonly MirReport.Kept libraryProblems = new(); // The library step's problems, replayed in a version that keeps its facts.
    private ulong version; // The program version whose problems the program holds (0: none).
    private int stepped; // The bodies steps 1 and 2 have run on, the library step's included: a position of the build-order list.
    private (MirProgram? Program, int Segment, int Stepped) library; // The program, library segment and library list's bodies the library stores hold.

    /// <summary>Initializes a new instance of the <see cref="MirAnalysis"/> class.</summary>
    /// <param name="types">The Type context of the programs, which the case views, the move paths and drop elaboration read.</param>
    internal MirAnalysis(TyCtxt types)
    {
        this.types = types;
        // The scratch the analyses share: MirCases, the one MirReach, the dataflow arena and the move paths.
        var reach = new MirReach(); // The one reachability walk: A3's runtime walks, the dataflow's block order and phases.
        this.cases = new(types);
        this.moves = new(types);
        this.lints = new(reach);
        this.flow = new(reach, this.cases);
        this.drops = new(types, this.moves, this.cases);
        this.init = new(this.flow, this.moves, this.cases, this.drops);
        this.effects = new(types, this.cases, this.flow);
        this.origins = new(types, this.cases);
        this.borrows = new(types, this.flow, this.moves, this.cases, this.effects, this.init); // A4's keys (R4-M92), A1's states (PLAN G4138).
    }

    /// <summary>Gets the judgments of the latest version: one per body step 1 (A3) judged and one per body step 4 (A5) judged; the library
    /// check reads it in each version (MirAnalysisTest.TheLibraryHasNoAnalysisProblem, PLAN G950's row M3).</summary>
    internal int Judgments { get; private set; }

    /// <summary>Analyzes a program unless this version already was: a new version starts with its construction records only (MirProgram.Clear
    /// or ClearProgram), and a body with a validator finding is not analyzed (DECISIONS R5-M183).</summary>
    /// <param name="program">The built and validated program.</param>
    /// <param name="rootModules">The root range: steps 1 and 4 judge the bodies whose module is below it, step 3 the obligations and
    /// MirOrigins.Findings the layer rows located there (DECISIONS R5-M168, PLAN G951). Any bound is a range: Compilation passes the source
    /// modules' count, and <see cref="Parsing.SyntaxTable.LibraryModule"/> + 1 includes the library's.</param>
    /// <returns>The program.</returns>
    internal MirProgram Run(MirProgram program, int rootModules)
    {
        if (program.Version == this.version)
        {
            return program;
        }

        (this.version, this.Judgments) = (program.Version, 0);
        var kept = (this.library.Program, this.library.Segment) == (program, program.LibrarySegment);
        var stepped = kept ? this.library.Stepped : 0;
        this.library = default; // N4: no kept state over a library store a throwing step left partial.
        if (kept)
        {
            program.Problems.Replay(this.libraryProblems);
            program.Drops.ContinueLibrary();
            this.effects.ContinueLibrary();
        }
        else
        {
            program.Drops.Clear();
            this.effects.BeginLibrary();
        }

        var first = program.Problems.All.Length;
        var list = program.LibraryBodies;
        for (; stepped < list.Length; stepped++)
        {
            var site = this.Open(list[stepped]);
            try
            {
                this.Body(program, list[stepped]); // 0. step 2 per library body the library stores do not hold.
            }
            finally
            {
                this.Close(program, list[stepped], site);
            }
        }

        if (!kept)
        {
            program.Problems.Keep(first, this.libraryProblems);
        }
        else if (program.Problems.All.Length != first)
        {
            throw new InvalidOperationException($"A kept library body's step added a problem in version {program.Version} (InternalInvariant).");
        }

        program.Drops.EndLibrary();
        this.library = (program, program.LibrarySegment, stepped);
        this.effects.BeginProgram();
        foreach (var body in program.LibraryBodies)
        {
            if (!body.HasFinding && Judged(body, rootModules))
            {
                var site = this.Open(body);
                try
                {
                    this.lints.Run(body, program.Problems); // 0. A3 per judged library body.
                }
                finally
                {
                    this.Close(program, body, site);
                }

                this.Judgments++;
            }
        }

        this.stepped = program.LibraryBodies.Length; // The library step's bodies are stepped.
        this.Steps(program, rootModules); // 1 and 2.

        // 3. A4's rounds over the program, until one is clean.
        while (!this.effects.Run(program, program.Problems, rootModules))
        {
            this.Step(program, rootModules);
        }

        program.Enter(MirProgram.Phase.Judging);
        var strata = 0;
        foreach (var body in program.Bodies)
        {
            if (Judged(body, rootModules) && !body.HasFinding && this.IsNested(body))
            {
                if (strata == this.nested.Count)
                {
                    this.nested.Add(new(this.types, this.cases));
                }

                var site = this.Open(body);
                try
                {
                    Judge(this.nested[strata++], program, body).Publish(program); // 4. the Origin stratum per judged nested body.
                }
                finally
                {
                    this.Close(program, body, site);
                }
            }
        }

        strata = 0;
        foreach (var body in program.Bodies)
        {
            if (Judged(body, rootModules) && !body.HasFinding)
            {
                var site = this.Open(body);
                try
                {
                    this.Borrows(program, body, this.IsNested(body) ? this.nested[strata++] : Judge(this.origins, program, body)); // 4. per judged body.
                }
                finally
                {
                    this.Close(program, body, site);
                }

                this.Judgments++;
            }
        }

        program.Enter(MirProgram.Phase.Open);
        return program;
    }

    /// <summary>Runs steps 1 and 2 over the bodies built since the last step, in build order, before a consumer's next round or run: after
    /// A4's round missed (in <see cref="Run"/>) or a collector run stopped (Compilation.Collect): the one stepping path (PLAN G951, G337
    /// U2). A round misses and a run stops only at a body built since the last step, so a step with none is a broken contract (R3-N2),
    /// never a rerun.</summary>
    /// <param name="program">The program of the version <see cref="Run"/> analyzes.</param>
    /// <param name="rootModules">The root range of that run.</param>
    internal void Step(MirProgram program, int rootModules)
    {
        if (this.stepped == program.Bodies.Length)
        {
            throw new InvalidOperationException($"A round of version {program.Version} missed, or a collector run stopped, with every body stepped (InternalInvariant).");
        }

        this.Steps(program, rootModules);
    }

    // Whether steps 1 and 4 judge a body: a root module's (DECISIONS R5-M168).
    private static bool Judged(MirBody body, int rootModules) => body.Source.Module < rootModules;

    // The Origin stratum's judgment of a body, over the views A1 and A2 completed, which A2's table publishes (MirDropTable.ViewsOf).
    private static MirOrigins Judge(MirOrigins origins, MirProgram program, MirBody body)
    {
        origins.Judge(body, program.Drops.ViewsOf(body.Ordinal));
        return origins;
    }

    // Whether a body is a nested function's or a Closure's, whose relations count in the bodies that name it (SPEC 15.6.4).
    private bool IsNested(MirBody body) => body.Key is { Kind: MirBodyKind.Fn or MirBodyKind.Closure, Decl: { } definition } && MirFormed.IsNested(this.types, definition);

    // Steps 1 and 2 of each body built since the last step, in build order (the version's: the library step steps the library list's);
    // a lookup in step 2 appends a body the loop reaches, so A2's table holds each body the loop has passed (MirDropTable.Holds).
    private void Steps(MirProgram program, int rootModules)
    {
        for (; this.stepped < program.Bodies.Length; this.stepped++)
        {
            var body = program.Bodies[this.stepped];
            var site = this.Open(body);
            try
            {
                if (!body.HasFinding && Judged(body, rootModules))
                {
                    this.lints.Run(body, program.Problems); // 1. A3 per judged body.
                    this.Judgments++;
                }

                this.Body(program, body); // 2. per body.
            }
            finally
            {
                this.Close(program, body, site);
            }
        }
    }

    // PLAN G651 U2b R5: each step's body is a body site, closed in a finally, whose marks are uses of the body's declaration
    // (MirReport.Uses); a library body's mark is a broken contract there.
    private OwnerState Open(MirBody body) => this.types.OpenBodySite(body.Source);

    private void Close(MirProgram program, MirBody body, OwnerState site) => program.Problems.Uses(this.types, this.types.CloseBodySite(site), body.Key);

    // Step 2 of one body: its block order and move paths, then per view A1, then A2, a body whose A1 arena exceeds the analyses' limit
    // stopping those views (R4-M15a), then per view A4's local facts; a body with a validator finding, which no consumer reads (R5-M183), an
    // empty table entry.
    private void Body(MirProgram program, MirBody body)
    {
        if (body.HasFinding)
        {
            this.drops.Exclude(program, body);
            return;
        }

        this.flow.Begin(body); // 2.
        this.moves.Build(body, this.flow);
        this.drops.Begin(body, program);
        for (var view = 0L; view < MirCases.Count(body); view++)
        {
            this.cases.Select(body, view);
            if (!this.init.Run(body, view, program.Problems))
            {
                break;
            }

            this.drops.Judge(view);
        }

        this.drops.End();
        for (var view = 0L; view < MirCases.Count(body); view++)
        {
            this.cases.Select(body, view);
            this.effects.Local(program, body, view); // Every view, over the body's closed A2 table.
        }
    }

    // 4. A5 over the views of a body A1 and A2 completed, after its block order and move paths are built again (design A3 6.1, DECISIONS
    // R4-M57), reading A4's keys (R4-M92): the Origin stratum that judged the body adds its problems, then the Loan stratum runs per view
    // (2a0-D D13, DECISIONS R4-M132).
    private void Borrows(MirProgram program, MirBody body, MirOrigins origins)
    {
        this.flow.Begin(body);
        this.moves.Build(body, this.flow);
        origins.Record(program.Problems);
        origins.Covered();
        var views = program.Drops.ViewsOf(body.Ordinal);
        for (var view = 0L; view < views; view++)
        {
            this.cases.Select(body, view);
            this.borrows.Run(program, body, view, origins);
        }
    }
}
