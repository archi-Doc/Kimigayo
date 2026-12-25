// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Runtime.InteropServices;
using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// SPEC 15.5's one fact of a contract (TyCtxt.SharedLending, memoized beside TyCtxt.Retains by its owner; G2348 r4 R4.2, DECISIONS
// R7-M418), the rows the declaration check judges (Binding.Origins.SharedLending.cs).
// Responsibility: per exclusive position of the result or of a storage an input's write reaches that the output gives write access to
// (reads Exclusive, StorageAt.NoAccess false), each input that lends it only past a shared layer where no input lends it through no shared
// layer (the row test, PositionRows), and where a walk a judgment needs takes Binding's height limit, that limit's site.
// Inputs: the contract's declared and instantiated signature, Holdings, and the declaration's own premises (OwnPremises, its clauses, the
// enclosing declarations' from the catalog's walk), read only once an output has a lending position: one premise environment per fact
// computation (the retention computation's, as Retains rents it), never a second beside it; the census first.
// Output: SharedLendingFact: the rows (LendingRow), and the sites whose walk took the limit (Limits). An output walk's or a referent's
// limit rests its positions; an input walk's rests a position only through its Undecided lender on a path that lasts the position
// (SPEC 23.1.2, M's C2); every other position is judged.
// Invariants: the one storage walk (OutputWalk, the result as an Own root), the one position predicate (Lending), the one Lent; each walk
// runs under its input's site (OpenRetentionSite: during the run, at the input's written Type under the check's query site), so a refusal
// is the located TypeHeightLimit_Kd there, never site-less; it records nothing itself.
// Must not: read handed callables (HandedPremises), atoms, Value sources, Value rows or a contract; walk past a shared step or a raw layer
// for a position some input's own run lends through no shared layer, or past a shared step for one some input lends through no shared
// layer; count a lender of an input the position's output cannot retain (SPEC 15.6.4: retention is per argument, a Type-level test) but
// one met past a raw layer stating no Origin (O-874's 15.6.4 sentence: those rules do not limit 15.5's examination); count storage the
// body owns (a lender no layer bounds, met with write authority) as lasting an Origin of the contract (SPEC 15.6.5, O-881).
public sealed partial class Binding
{
    private readonly List<LendingRow> lendingRows = new(); // LendingRows' rows, per computation.
    private readonly List<Koto> lendingLimits = new(); // LendingRows' limit sites, per computation.
    private readonly List<Koto> lendingUnsupported = new(); // LendingRows' Unsupported crossing sites (O-889 (A'), PLAN G2415), per computation.
    private readonly List<(int Node, int Input)> lendingOccurrences = new(); // Each Origin an input's Type states (LendingPremisesOf), per computation.
    private readonly List<int> lendingNodes = new(); // One input's Occurrences (LendingPremisesOf), reused.
    private bool[] lendingRetained = []; // Per input, whether the output walked may retain it (LendingRows), reused.
    private bool[] lendingShared = []; // Per input, phase 0's past-a-shared-layer answer over its own run (PositionRows), reused.

    // SPEC 15.5's fact of a callee's own contract with no Subst (TyCtxt.SharedLending): Retains' entry, then the rows (LendingRows) under
    // the declaration's own premises (LendingPremises: its clauses at its Origin binder and its enclosing declarations').
    internal SharedLendingFact SharedLending(FunctionKoto callee, ReadOnlySpan<BoundType> inputs, BoundType result, RetentionView view)
        => this.SharedLending(callee, inputs, result, view, null, null);

    // SPEC 15.5's fact of a Closure literal's own contract over its Value signature (TyCtxt.SharedLending): input 0 its call receiver, the
    // literal's Closure Type `env` by value where R is Owner, else `R/Env during ρ` (ClosureReceiver), then its parameters; its enclosing
    // declarations read under `held` (TyCtxt.HeldType). A receiver that is not by value is fixed data of the computation (LendingPremises.
    // Receiver; input 0 holds Env): the census walks it by RootWalk's receiver rule (ReceiverWalk), which reads no ρ, and it is formed where
    // the premises enter (LendingPremisesOf), so ρ is no row of the module's atom column before a judgment needs it (G622, R7-M19: a
    // Closure pays no store by the module).
    internal SharedLendingFact SharedLending(FunctionKoto literal, BoundType env, SemanticsKind receiver, ReadOnlySpan<BoundType> parameters, BoundType result, BoundType? held, RetentionView view)
        => this.SharedLending(literal, [env, .. parameters], result, view, held, receiver == SemanticsKind.Owner ? null : receiver);

    // SPEC 15.5's fact of an erased signature's own contract (an accessor requirement's, TyCtxt.SharedLending): RetainsErased's entry,
    // then the rows under its own premises (its clauses at its Binder under the Type or Contract reference that declares it). Its unknown
    // implementation adds no may-fit (ShownTypes.Own): a fit that hides a row reads the shown fit alone (C1's must side).
    internal SharedLendingFact SharedLendingErased(Koto use, ReadOnlySpan<BoundType> inputs, BoundType result, in ErasedCallee callee)
    {
        OriginPremiseEnvironment? environment = null;
        try
        {
            this.retentionDeclared.Clear();
            this.retentionPast.Clear();
            this.retentionViews = (new(null, [], ShownTypes.Own), new(null, [], ShownTypes.Own));
            this.ResetRetention(null, this.ConstraintScope(use));
            environment = this.RentRetention(use);
            return this.LendingRows(environment, inputs, result, new(null, callee.Binder, callee.Types, null, null, null));
        }
        finally
        {
            this.EndRetention(environment);
        }
    }

    // What SPEC 15.5's closures leave out: the relations of the callables a contract hands its body (as the Own closure does), and the domains
    // (OriginPremiseRule.Domain): a relation that an exclusive lender lasts by excuses a position even where the lender's storage holds no
    // Place of the layer's Type (PLAN G2490), so a domain reaches the fact only by a Type that applies it outside every nested signature, as
    // before it was a relation (PLAN G2498, G2485). Temporary: Domain leaves this set when G2431 lands (its lender fit reads the Origins, so a
    // written clause excuses no such lender, `ms-lk-x`), and a domain is then read here as a clause is (g2485 `lv-dom-v`, refused until then).
    private static OriginPremiseRules LendingLeavesOut => OriginPremiseRules.Of(OriginPremiseRule.Handed).With(OriginPremiseRule.Domain).With(OriginPremiseRule.Evidence);

    // SPEC 15.5's lending position (the census's one predicate): an exclusive layer (reads Exclusive) that the output gives write access to
    // (StorageAt.NoAccess false), naming an Origin.
    private static bool Lending(int node, PositionReads reads, bool noAccess) => reads == PositionReads.Exclusive && !noAccess && node >= 0;

    // An owning raw layer whose pointee states no Origin and has no abstract part shows Places of Owned Types alone (SPEC 15.5): it lends no
    // referent that a row could refuse, one not proven Owned (JudgeLending). One whose pointee holds a library Loan, at any depth, lends any
    // Type (Holds, asked for a Loan's argument); a raw layer in the pointee is a lender of its own.
    private bool LendsOwned(in Hold entry) => RawStorage(entry) && entry.Part is { CarriesAnyOrigin: false, HasAbstractPart: false } pointee &&
        !this.HoldsFrom(pointee, new(null, HoldStep.Loan, HoldContent.Owned, HoldFlags.None, null, null), this.retentionViews.Instantiated);

    // The fact's entry (the declaration's and the Closure literal's forms): Retains' entry, then the rows.
    private SharedLendingFact SharedLending(FunctionKoto callee, ReadOnlySpan<BoundType> inputs, BoundType result, RetentionView view, BoundType? held, SemanticsKind? receiver)
    {
        var use = OriginBinder(callee);
        OriginPremiseEnvironment? environment = null;
        try
        {
            this.retentionViews = (new(this.ConstraintScope(callee), KeptCases(callee, null, view.Cases), ShownTypes.Kept), new(view.Premises, view.Cases, ShownTypes.Own));
            this.DeclareSignature(callee, DeclaredTarget(callee, null), inputs);
            this.ResetRetention(callee, view.Premises);
            environment = this.RentRetention(use);
            this.CollectOriginResolvers(environment);
            return this.LendingRows(environment, inputs, result, new(callee, use, null, use.Parent, held, receiver));
        }
        finally
        {
            this.EndRetention(environment);
        }
    }

    // The rows of a contract (`premises`: whose own premises, LendingPremises): each output's walk (OutputWalk, the result's first) under its
    // site; an output whose walk took Binding's limit rests (its positions are not judged), one with no lending position (reads Exclusive,
    // StorageAt.NoAccess false) is done: the census, so a contract with none reads no premise and no lender. At the first lending position
    // the premises enter (once); then which inputs the output may retain (SPEC 15.6.4, per argument: the closure from one of its storage's
    // targets reaches an Origin the input's Type states, Occurrences; a Type-level test, no atom) and each lending position's rows
    // (PositionRows).
    private SharedLendingFact LendingRows(OriginPremiseEnvironment environment, ReadOnlySpan<BoundType> inputs, BoundType result, in LendingPremises premises)
    {
        var callee = premises.Callee;
        var parametric = this.BeginRows(inputs);
        this.retentionClosures.Clear();
        this.retentionClosureNodes.Clear();
        this.BeginLent(inputs.Length);
        this.lendingRows.Clear();
        this.lendingLimits.Clear();
        this.lendingUnsupported.Clear();
        var (first, next) = ((int[]?)null, (int[]?)null); // The occurrences' index (LendingPremisesOf), once the premises entered.
        var retained = Reused(ref this.lendingRetained, inputs.Length);
        for (var output = CallRetention.ResultOutput; output < inputs.Length; output++)
        {
            var site = this.OpenRetentionSite(callee, output);
            var (at, refused) = this.RunningLimit();
            this.retentionLimit = false;
            var walked = output == 0 && premises.Receiver is { } receiver ? this.ReceiverOutputWalk(environment, callee!, receiver, inputs[0], parametric)
                : this.OutputWalk(environment, output, output < 0 ? result : inputs[output], callee, parametric);
            var limited = this.Limited(at, refused);
            this.Restore(site);
            if (!walked || limited || this.retentionLimit || !this.storagePositions.Exists(static x => Lending(x.Node, x.Reads, x.NoAccess)))
            {
                continue; // SPEC 23.1.2: its positions rest on the limit; or it has no lending position.
            }

            if (first is null || next is null)
            {
                if (!this.LendingPremisesOf(environment, result, premises))
                {
                    return SharedLendingFact.None;
                }

                (first, next) = (this.retentionFirst, this.retentionNext);
            }

            Array.Clear(retained, 0, inputs.Length);
            foreach (var (_, node, _, _, _) in this.storageTargets)
            {
                foreach (var reached in this.Closure(environment, node, LendingLeavesOut))
                {
                    for (var occurrence = reached < first.Length ? first[reached] : -1; occurrence >= 0; occurrence = next[occurrence])
                    {
                        retained[this.lendingOccurrences[occurrence].Input] = true;
                    }
                }
            }

            this.retentionHidden.Clear();
            for (var p = 0; p < this.storagePositions.Count; p++)
            {
                var (_, node, type, signature, _, reads, noAccess) = this.storagePositions[p];
                if (!Lending(node, reads, noAccess))
                {
                    continue;
                }

                var marks = Reused(ref this.retentionMarks, environment.Closure.NodeCount + 1);
                var stamp = this.Mark(environment, node, LendingLeavesOut, marks);
                this.PositionRows(environment, callee, output, type!, signature, marks, stamp, retained);
            }
        }

        var fact = this.lendingRows.Count == 0 && this.lendingLimits.Count == 0 && this.lendingUnsupported.Count == 0 ? SharedLendingFact.None
            : new([.. this.lendingRows], [.. this.lendingLimits], [.. this.lendingUnsupported]);
        this.lendingRows.Clear();
        this.lendingLimits.Clear();
        this.lendingUnsupported.Clear();
        return fact;
    }

    // The declaration's own premises (SPEC 15.6.3 "lies within", proven from 15.6.1 and its clauses), entered once at a contract's first
    // lending position (LendingRows): each input's well-formedness and the result's (OwnPremises), its clauses (AddClausePremises), each
    // Origin an input's Type states (Occurrences, interned before the catalog's walk as Retains' atoms are, indexed into retentionFirst and
    // retentionNext for LendingRows' retention test), the enclosing declarations' (ExtractHeldPremises), the projections' edges
    // (AddOwnedParts) and each local region a node names at its value (AddRegionMeet); false where a premise read took a Limit (the
    // contract's Limit: no row).
    private bool LendingPremisesOf(OriginPremiseEnvironment environment, BoundType result, in LendingPremises premises)
    {
        if (premises.Receiver is { } receiver)
        {
            // The Closure's call receiver is formed here, once (`R/Env during ρ`), as input 0 and as its declared Type: the literal is read
            // in its own frame, where the environment is its definition's (DeclareSignature).
            var formed = this.ClosureReceiver(premises.Callee!, receiver, this.retentionArguments[0]);
            (this.retentionArguments[0], this.retentionDeclared[0]) = (formed, formed);
        }

        var inputs = CollectionsMarshal.AsSpan(this.retentionArguments);
        this.OwnPremises(environment, premises.Callee, inputs, result, null);
        this.AddClausePremises(environment, premises.Binder, premises.Types);
        if (this.retentionLimit)
        {
            return false;
        }

        this.lendingOccurrences.Clear();
        for (var input = 0; input < inputs.Length; input++)
        {
            this.lendingNodes.Clear();
            this.retentionOccurred.Clear();
            this.Occurrences(environment, inputs[input], this.lendingNodes, callable: false);
            foreach (var node in this.lendingNodes)
            {
                this.lendingOccurrences.Add((node, input));
            }
        }

        this.ExtractHeldPremises(environment, premises.Enclosing, premises.Held);
        this.AddOwnedParts(environment);
        for (var node = 0; node < environment.Closure.NodeCount; node++)
        {
            this.AddRegionMeet(environment, environment.Closure.Origin(node));
        }

        var (first, next) = (Reused(ref this.retentionFirst, environment.Closure.NodeCount + 1), Reused(ref this.retentionNext, this.lendingOccurrences.Count));
        Array.Fill(first, -1);
        for (var i = 0; i < this.lendingOccurrences.Count; i++)
        {
            var node = this.lendingOccurrences[i].Node;
            (next[i], first[node]) = (first[node], i);
        }

        return true;
    }

    // SPEC 15.5 as the owner's O-853 (I) reads it (DECISIONS R7-M418): an input lends an exclusive position (`layer`, of output `output`'s
    // storage or the result's) on one path of its Lent walk that gives access, Type and lifetime together. Lifetime: the path's bounding
    // layer (Lender.Life) lasts the position's own Origin, every node of it in the position's closure (marked `stamp`), and storage the body
    // owns lasts none (Lasts); never an Origin the input only shares. Access and Type: an own-authority lender met with write authority, or an exclusive layer met with it (the input's
    // own one included) whose referent can hold the position's by the shown fit alone (LayerHolds: a must fact, which hides a row, reads no
    // Punnable May), lends it through no shared layer, as does an undecided part (it rests on its failure, or Binding's Limit); an
    // own-authority lender met only without write authority lends it past a shared layer. Nothing met past a Type argument counts (C-b).
    // The output whose storage holds the position never lends it past a shared layer: what it holds there it holds already. Through no
    // shared layer it lends as any input does, each path bounded by its own layer's Life (Lasts): SPEC 15.5's letter (the owner's O-861
    // (B): a written output's own pointee is a permitted lending path, limited only by lifetime).
    // The gate (M's rule, O-863; G2348 r4 R4.2 with M's C1; G2404 with M's R1-C1): every input's own run through no shared layer first
    // (LentRun), then every input's crossings (Crossings: past raw layers, O-874 (I), O-876 (A)), each read only where no earlier read
    // lends the position through no shared layer: then the position has no row and nothing past a shared step is walked, one condition per
    // position in any order. Otherwise every input is resumed past its shared steps and their crossings (Resume, PastCrossings), and a row
    // (output, layer, referent, input, Punned) forms for each that lends the position past a shared layer: any lender where the position's
    // output may retain it (`retained`, SPEC 15.6.4: per argument), else one met past a raw layer stating no Origin alone (Lender.Raw;
    // O-874's 15.6.4 sentence: the raw-layer retention rules do not limit 15.5's examination; G2348 R4.1's walker 3 the cost). A crossing
    // no bound is read for (LenderKind.Unsupported, O-889 (A'), until PLAN G2415) rests the position, with its input's located
    // Unsupported_Kd, only where its phases (0 and 1 together, or 2) find no input that lends the position through, in any order. Punned
    // where the referent is punnable for every binding (TyCtxt.Punnable Every) and an exclusive layer some input met with write authority,
    // outside a Type argument, on a path that lasts the position, could hold it as a punned Place (SPEC 5.2), which only G562's sized fit
    // decides: the position keeps its first row alone, which the declaration check records as the located Unsupported_Kd. Each walk runs
    // under its input's site, the referent's under the output's. A refused referent rests the position (no row, SPEC 23.1.2). An input
    // walk's limit is recorded at its site (Limited) and rests nothing by itself: the walk's incompleteness is its Undecided lender (Lent
    // publishes it for a fresh refusal, a memo hit and a silently read refused instance alike), which rests the position exactly where it
    // lies on a path that lasts the position (Lenders, Lasts), so whether a judgment reads the refused part decides, never the order of the
    // walks (M's C2).
    private void PositionRows(OriginPremiseEnvironment environment, FunctionKoto? callee, int output, BoundType layer, BoundType? signature, int[] marks, int stamp, bool[] retained)
    {
        var site = this.OpenRetentionSite(callee, output);
        var (at, refused) = this.RunningLimit();
        var target = this.BorrowLayer(layer, this.retentionViews.Instantiated, out _);
        var limited = this.Limited(at, refused);
        this.Restore(site);
        if (limited || target is not { Part: { } referent } position)
        {
            return; // A referent Binding did not bind rests on its failure, a refused one on the limit.
        }

        var (rows, punned, runShared) = (this.lendingRows.Count, false, Reused(ref this.lendingShared, this.retentionArguments.Count));
        var (sites, resting) = (this.lendingUnsupported.Count, false); // O-889 (A')'s Unsupported crossings met for this position.
        for (var phase = 0; phase < 3; phase++)
        {
            var lent = false; // Phase 1 decides once every input's crossings are walked (M's R1-C1: their limits are the position's in any order).
            for (var input = 0; input < this.retentionArguments.Count; input++)
            {
                if (!this.Admits(signature, input))
                {
                    continue;
                }

                site = this.OpenRetentionSite(callee, input);
                (at, refused) = this.RunningLimit();
                var met = this.Lenders(environment, phase switch { 0 => this.LentRun(input), 1 => this.Crossings(input), _ => this.Resume(input) }, position, marks, stamp);
                var crossed = phase == 2 ? this.Lenders(environment, this.PastCrossings(input), position, marks, stamp) : default;
                _ = this.Limited(at, refused);
                this.Restore(site);
                punned |= met.Layered;
                var unsupported = met.Unsupported || crossed.Unsupported; // A crossing no bound is read for (O-889 (A')).
                if (unsupported && !this.lendingUnsupported.Contains(at ?? throw new InvalidOperationException("A retention walk ran with no site (InternalInvariant).")))
                {
                    this.lendingUnsupported.Add(at);
                }

                resting |= unsupported;

                runShared[input] = phase == 0 ? met.Shared : runShared[input]; // Phase 2 reads phase 0's answer over the same run (the same position, marks and lenders).
                var (through, shared) = phase < 2 ? (met.Through, false)
                    : retained[input] ? (met.Through || crossed.Through, runShared[input] || met.Shared || crossed.Shared)
                    : (met.RawThrough || crossed.RawThrough, met.RawShared || crossed.RawShared);
                lent |= through;
                if (lent && phase != 1)
                {
                    this.lendingRows.RemoveRange(rows, this.lendingRows.Count - rows);
                    this.lendingUnsupported.RemoveRange(sites, this.lendingUnsupported.Count - sites);
                    return;
                }

                if (shared && input != output)
                {
                    this.lendingRows.Add(new(output, layer, referent, input, false));
                }
            }

            if (lent)
            {
                this.lendingUnsupported.RemoveRange(sites, this.lendingUnsupported.Count - sites);
                return; // Phase 1 forms no row.
            }

            if (resting && phase > 0)
            {
                this.lendingRows.RemoveRange(rows, this.lendingRows.Count - rows);
                return; // An Unsupported crossing rests the position only where no input lends it through (the code review's RA1).
            }
        }

        if (punned && this.lendingRows.Count > rows && this.types.Punnable(referent) == Punning.Every)
        {
            this.lendingRows[rows] = this.lendingRows[rows] with { Punned = true };
            this.lendingRows.RemoveRange(rows + 1, this.lendingRows.Count - rows - 1);
        }
    }

    // What a run of retentionLentLayers lends a position (`target`, its referent entry) on paths that last it (Lasts), past no Type
    // argument: through no shared layer (an own-authority lender with write authority, an undecided part, or an exclusive layer that can
    // hold the referent, LayerHolds), past one (an own-authority lender without write authority, unless LendsOwned), each also as met past a raw layer stating
    // no Origin (RawThrough, RawShared: Lender.Raw), whether it met an exclusive layer with write authority (Punned's condition), and
    // whether it met a crossing no bound is read for (Unsupported, O-889 (A'), with no Lasts). A step (Past, Cross) is no lender.
    private (bool Through, bool Shared, bool Layered, bool RawThrough, bool RawShared, bool Unsupported) Lenders(OriginPremiseEnvironment environment, (int Start, int End) run, in Hold target, int[] marks, int stamp)
    {
        var (through, shared, layered, rawThrough, rawShared, unsupported) = (false, false, false, false, false, false);
        for (var i = run.Start; i < run.End; i++)
        {
            var lender = this.retentionLentLayers[i];
            unsupported |= lender is { Kind: LenderKind.Unsupported, Loan: false };
            if (rawThrough || lender.Loan || lender.Kind is LenderKind.Past or LenderKind.Cross or LenderKind.Unsupported || (through && !lender.Raw) || !this.Lasts(environment, lender, marks, stamp))
            {
                continue;
            }

            var own = lender.Kind is LenderKind.Exclusive or LenderKind.Own;
            var lends = lender.Kind is LenderKind.Authority or LenderKind.Undecided || (own && this.LayerHolds(target, lender.Layer));
            (through, rawThrough) = (through || lends, rawThrough || (lends && lender.Raw));
            var counts = lender.Kind == LenderKind.Shared && !this.LendsOwned(lender.Layer);
            (shared, rawShared) = (shared || counts, rawShared || (counts && lender.Raw));
            layered |= own;
        }

        return (through, shared, layered, rawThrough, rawShared, unsupported);
    }

    // Whether a lender's path lasts a position's Origin: its bounding layer (Lender.Life) where every node naming the layer's own value
    // (OwnNodes) outlives the position's Origin by the position's closure (marked `stamp`; OriginPremiseClosure.Outlives, which also
    // answers for a node the walk interned after that closure: `static`, which lasts every Origin, M's C1, and a meet, which lasts it where
    // each part does, SPEC 15.3.6; PLAN G2519). A path no layer bounds (Life null) met with write authority (Authority) is
    // storage the body owns, a by-value input's own Places, its parts by value and what it owns through an owning raw layer: the body bounds
    // it, so it lasts no Origin of the contract (SPEC 15.5, 15.6.5 with O-881; DECISIONS R7-M427, superseding R7-M418's null Life that
    // lasts every Origin). Met without write authority (Shared: a handle's payload, which other handles keep past the call, 15.5 ¶1) or not
    // walked (Undecided, which rests the position, SPEC 23.1.2) it lasts every Origin.
    private bool Lasts(OriginPremiseEnvironment environment, in Lender lender, int[] marks, int stamp)
        => lender.Life is { } life ? this.Lasts(environment, life, marks, stamp) : lender.Kind != LenderKind.Authority;

    // Whether every node naming a Type's own value (OwnNodes) outlives a position's Origin by its closure (Lasts of a lender's layer; what stands at a
    // place, StandingBound).
    private bool Lasts(OriginPremiseEnvironment environment, BoundType own, int[] marks, int stamp)
    {
        foreach (var (node, _) in this.OwnNodes(environment, own))
        {
            if (!environment.Closure.Outlives(node, marks, stamp))
            {
                return false;
            }
        }

        return true;
    }

    // The running site a retention step opened (OpenRetentionSite: the input's written Type during the check, else the check's query site),
    // and whether it had taken Binding's height limit before the step.
    private (Koto? At, bool Refused) RunningLimit()
        => this.runningSite.Node is { } at ? (at, this.RecordedFailure(at) == BindingRequirement.TypeHeightLimit) : (null, false);

    // Whether the step at site `at` took Binding's height limit (its TypeHeightLimit_Kd, the record's one carrier; `refused`: taken before
    // the step), kept once as the fact's Limit there.
    private bool Limited(Koto? at, bool refused)
    {
        if (at is null || refused || this.RecordedFailure(at) != BindingRequirement.TypeHeightLimit)
        {
            return false;
        }

        if (!this.lendingLimits.Contains(at))
        {
            this.lendingLimits.Add(at);
        }

        return true;
    }

    /// <summary>A row of SPEC 15.5's fact: an exclusive position of the result (Output -1) or of a storage input Output may write, its
    /// layer and referent, an input that lends it only past a shared layer, and whether only a punned Place could hide the row.</summary>
    internal readonly record struct LendingRow(int Output, BoundType Layer, BoundType Referent, int Input, bool Punned);

    /// <summary>SPEC 15.5's fact of one contract (TyCtxt.SharedLending): its rows, the sites where a walk a judgment needed took
    /// Binding's height limit (each judgment that read it rests, SPEC 23.1.2), which the declaration check fails again on a memo hit, so a
    /// warm pass keeps the record (an equal problem is the one kept), and the inputs whose crossing no bound is read for (O-889 (A'), until PLAN
    /// G2415), each the check's located Unsupported_Kd. Immutable.</summary>
    internal sealed class SharedLendingFact(LendingRow[] rows, Koto[] limits, Koto[] unsupported)
    {
        /// <summary>No row, no limit and no Unsupported site.</summary>
        internal static readonly SharedLendingFact None = new([], [], []);

        /// <summary>Gets the rows.</summary>
        internal LendingRow[] Rows { get; } = rows;

        /// <summary>Gets the sites whose walk took the height limit.</summary>
        internal Koto[] Limits { get; } = limits;

        /// <summary>Gets the input sites whose crossing no bound is read for.</summary>
        internal Koto[] Unsupported { get; } = unsupported;
    }

    // Whose own premises a fact reads (LendingPremisesOf): the callee whose input sites the reads open (null for an erased signature), the
    // Binder its clauses are stated at and the Subst that instantiates them (null: as written; AddClausePremises), the declaration its
    // enclosing declarations' walk starts from and the instance it is read under (ExtractHeldPremises; null: none), and a Closure
    // literal's call receiver R where input 0 holds its Env unformed (null: every input formed; SharedLending's Closure form).
    private readonly record struct LendingPremises(FunctionKoto? Callee, Koto? Binder, Subst? Types, Koto? Enclosing, BoundType? Held, SemanticsKind? Receiver);
}
