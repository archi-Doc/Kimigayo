// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The end of a Binding pass (Check; DECISIONS BU-81, refining R2b-D2).
// - Responsibility: the pass's failure producers (the definition obligations, the Closures' carried walks at Final, the needed
//   conformance paths and capability sites, the call and runtime-test Constraint checks, the part prerequisites, Unvisited to
//   Unresolved); in a Final pass, then, the HIR of the
//   pass's modules (PublishPass: the library pass's the library module, the program pass's the source modules) and H1's TransferRequired judgment over it
//   (CheckTransfers, DECISIONS BU-84), with one republication when it failed a node; then the counting of the node states and the
//   collection of the issues, which ends the pass's failure production (producing: a refusal after it fails no node, Binding.RefuseProof).
// - Inputs: the bound nodes, the obligations, the needed sites and paths, the facts the pass recorded.
// - Outputs: every failure the pass decides; the published HIR columns of a Final pass; the pass summary, issues and derived issues: in a
//   Final pass every problem of a node (CollectIssues); a node without a failure of which one rejects a part (a located limit, a Defect) is
//   counted limited (BindingResult.LimitedCount), so the Bind is not complete.
// - Invariants: every step that decides a failure runs before the publication, so the published columns describe the pass's final
//   facts; PublishHir() after a Final pass returns its version without work. CheckBound runs the same three steps again.
// - Prohibitions: the counting decides no failure and writes no fact the publisher reads.
public sealed partial class Binding
{
    // Each call Binding synthesized in this pass, with its consumer (BindSynthesizedCall); read by Check (VerdictUse, SettleSynthesizedCalls)
    // and by the borrows' formation (CompleteArguments: a synthesized call's plan is its consumer's to commit).
    private readonly SynthesizedCallRows synthesizedCalls;

    // The pass's synthesized calls in the order their row was first written (AddSynthesizedCall), which SettleSynthesizedCalls walks, so
    // each call is settled once and a consumer with several failed calls rests on the last walked, as dev's Dictionary enumerated them:
    // a call's id is the history of the passes that first wrote it, and a call joins `nodes` again when its consumer is bound again.
    // Precedent: duplicateOrder (DuplicateDeclarations' working order).
    // - Owner: Check.
    // - Reset: ResetSyntheticCalls' Clear, its capacity kept, so a warm rebind allocates nothing. The rows read absent over the cleared
    //   list because every ResetPass, the one clear, follows BeginRun's advance or FreezeLibrary's release of the columns its pass wrote;
    //   the refused library's StartPass calls (Binding.Passes.cs) are excepted, after which no pass binds and no reader asks.
    // - Invariant: a call is listed iff its row is present; one site writes both (SynthesizedCallRows.Add).
    // - Removal: it goes with the column if SettleSynthesizedCalls stops walking the calls; otherwise it is the pass's working order.
    private readonly List<InvocationKoto> synthesizedOrder = [];

    // Whether a node failed now is this pass's failure: from a pass's start (RunPass: the library pass's and the program pass's) or a
    // re-check's (CheckBound) until Check has counted the node states. After it the pass is published: its lints, MIR, emission and the
    // editor's queries fail no node.
    private bool producing;

    // Whether every body is bound and each region's candidate is what it stays (ProduceFailures).
    private bool regionsClosed;

    private void Check(BindingMode mode)
    {
        this.producing = true; // A re-check's start (CheckBound); a pass raised it at its own (RunPass).
        try
        {
            this.ProduceFailures(mode);
            if (mode == BindingMode.Final)
            {
                this.PublishPass();
                if (this.CheckTransfers())
                {
                    // H1 (DECISIONS BU-84): its failed nodes are published Error, which the assertion checks creates no new subject.
                    this.PublishPass();
                    this.AssertTransfers();
                }
            }

            this.CountStates(mode);
        }
        finally
        {
            this.producing = false; // Also when a re-check throws: a later query fails no node.
            this.regionsClosed = false;
        }
    }

    // Every failure the pass decides at its end, in the order the nodes were bound. At Final the captures that a Closure's creation Copied
    // are judged again (JudgeCopiedCaptures), then the Owned obligations, in the prologue (JudgeObligations' Owned kind, JudgeErasedOwned):
    // both read every region's candidate as complete, so a region bound recorded after them is a broken contract (R7-O2 A1+A2, the
    // Front's D4).
    private void ProduceFailures(BindingMode mode)
    {
        var judged = -1;
        this.CheckPendingCloses();
        if (mode == BindingMode.Final)
        {
            this.formationCauses.Empty();
            this.FixRawRegions(); // Every body is bound, and no candidate is read yet.
            for (var i = 0; i < this.nodes.Count; i++)
            {
                if (ClosurePlan(this.nodes[i]) is { Published: true } plan)
                {
                    this.JudgeCopiedCaptures((FunctionKoto)this.nodes[i], plan); // Before the erasures, which rest on a failed creation.
                    this.OweCaptures((FunctionKoto)this.nodes[i], plan);
                }
            }

            this.OweCopies(); // Before the Owned obligations, whose reads take every region bound of the pass.
            this.JudgeObligations();
            judged = this.regionVersion;
            this.regionsClosed = true;

            this.PublishNeededLimits();
            this.FailNeededSites();
            this.SettleDerivedUses();
        }

        var late = false; // Whether a written Type failed that its regions had kept open: what is formed of it rests on it.
        foreach (var written in mode == BindingMode.Final ? this.awaitingOccurrences : [])
        {
            this.JudgeOccurrence(written, mode);
            late |= this.RecordedState(written) == BindingState.Invalid;
        }

        for (var i = 0; i < this.nodes.Count; i++)
        {
            var node = this.nodes[i];
            if (late && this.RecordedFailure(node) == BindingRequirement.None && this.FailedWrittenType(node) is { } part)
            {
                this.CompleteDependent(node, part);
            }

            // API and constraint validation can invalidate a target or Type after call selection; a node whose own selection calls a
            // declaration that failed (CallPlan.Called: a call's target, a Property use's accessors) rests on that failure (SPEC 23.1.2).
            if (this.InvalidCalledDeclaration(node) is { } invalidTarget && this.RecordedFailure(node) == BindingRequirement.None)
            {
                this.CompleteDependent(node, invalidTarget);
            }
            else if (node is InvocationKoto invocation && this.SelectionOf(invocation) is { } call)
            {
                // A call's verdict at its use (VerdictUse); a synthesized call rests on its failed consumer, failed before or by this verdict.
                var consumer = this.synthesizedCalls.GetValueOrDefault(invocation);
                if (consumer is null || this.RecordedFailure(consumer) == BindingRequirement.None)
                {
                    this.RequireCallVerdicts(node, call, mode);
                }

                if (consumer is not null && this.RecordedFailure(consumer) != BindingRequirement.None)
                {
                    this.CompleteDependent(node, consumer);
                }
            }
            else if (node is InvocationKoto value && this.ValueCallOf(value) is { } valueCall)
            {
                this.RequireValueCall(node, valueCall, mode);
            }
            else if (mode == BindingMode.Final && this.enumConstructions.TryGetValue(node, out var plan) && plan is { IsValid: true, FormsType: true } && !this.Refused(node))
            {
                var frame = this.BeginSite(node);
                this.RequireClauses(node, this.CheckTypeConstraints(plan.Type, this.ConstraintScope(node), node), mode);
                this.EndSite(frame);
            }
            else if (node is IsKoto test && HirTables.RuntimeTest(test) is { } runtimeTest)
            {
                var proof = this.CheckRuntimeTestTypeConstraints(runtimeTest, this.ConstraintScope(test), test);
                this.RequireConstraint(test, proof, mode);
                if (proof != ConstraintProof.Proven)
                {
                    HirTables.WriteRuntimeTest(test, null);
                }
            }

            if (mode == BindingMode.Final && this.UnformedInput(node) is { } unformed)
            {
                // It failed after the check that read it: one more cause of that check's problem, which each failure UnformedInput reads recorded.
                this.report.AddCause(this.SlotProblem(node), this.FactSite(unformed));
            }

            if (HirTables.State(node) == BindingState.Unvisited)
            {
                // Skipped dependent syntax has no Type evidence, not a proof of an unsupported feature.
                // Actual subset gates diagnose themselves; the final fallback still rejects unresolved work.
                HirTables.WriteState(node, BindingState.Unresolved);
            }
        }

        if (mode == BindingMode.Final)
        {
            this.JudgeInferredTypes(); // As the loop judged each call's own Types.
            this.JudgeOpenUses(); // It reads which uses the loop refused.
        }

        this.SettleSynthesizedCalls();
        if (mode == BindingMode.Final)
        {
            this.LimitSplits(); // It reads what the pass publishes and fails no node (PLAN G2158).
            this.MarkGiven();
            this.MarkTaken();
        }

        this.FailNeededSites(); // The sites the loop's checks needed (BU-76).
        this.CheckPendingCloses(); // Nor did a row that the pass owes at its end begin to wait.
        if (judged >= 0 && this.regionVersion != judged)
        {
            throw new InvalidOperationException("A region bound was recorded at Final after the erasures' Owned obligations were judged (InternalInvariant; R7-O2 A1+A2).");
        }
    }

    // SPEC 8.9.2, 15.2.3, 15.3.6, 15.6.1 (PLAN G2658, G2794): what each use of undecidedUses that the Final check accepted owes beyond what it owed at once: the ways that
    // are available are read as that check read them, every region closed and no body entered. What they leave are ordinary relations of the use's body, which its judge
    // follows with every other; they only check its regions, whose candidates are what they closed with (completedBody; LocalRegion.OnlyChecked).
    // One that rests on another way than the Callable's that its regions were bounded for ends in the limit (RestsOnAnother), unless a part of what it owes, its Type's formation or a Constraint, fails otherwise.
    private void JudgeOpenUses()
    {
        foreach (var unread in this.unreadSupplies)
        {
            if (this.VerdictUse(unread) is var use && !this.Refused(use))
            {
                this.RecordPending(use, BindingRequirement.Unsupported, []); // What it supplies is not worked out (unreadSupplies).
            }
        }

        List<(Koto Use, bool Rests)>? failed = null;
        foreach (var (formed, constraint, at, owed) in this.undecidedUses)
        {
            if (this.Refused(this.VerdictUse(at.Use)))
            {
                continue;
            }

            var rows = this.OwingRows(formed, constraint, at).FindAll(row => !owed.Exists(x => x == row with { Syntax = x.Syntax, OnOpenPath = x.OnOpenPath }));
            var (saved, completed) = (this.EnterBody(at.Closed), this.completedBody);
            this.completedBody = at.Closed;
            if (this.RestsOnAnother(formed, constraint, at, [.. owed, .. rows]) is { } rests)
            {
                (failed ??= []).Add((this.VerdictUse(at.Use), rests));
            }

            this.FormEvidence(rows, at.Use, stated: true); // What they supply the use supplied (OwingRows).
            (this.formingBody, this.completedBody) = (saved, completed);
        }

        failed?.GroupBy(static x => SourceRef.Written(x.Use)).Where(static x => x.All(static part => part.Rests)).ToList()
            .ForEach(parts => this.Record(parts.First().Use, BindingRequirement.Unsupported, [])); // The marked rows ask nothing of a use that is refused (PrepareOriginRows).
    }

    // SPEC 10.1, 23.1.2 (DECISIONS: G572 U2a): a call Binding synthesizes for a consumer (an iteration's entry and step, an
    // index, a view, a range, an operator's or a comparison's requirement, a formatting write, an object creation, a Property use's
    // accessor call) is bound into `nodes`, so the Final loop judges its obligation, recorded at its consumer as an invocation's verdict
    // at the invocation, and a consumer rests on a call failed before that loop, by its selection (SettleSynthesizedCalls): no Resolved
    // node stands over a failed call.
    private BoundType? BindSynthesizedCall(Koto consumer, InvocationKoto call, BindingScope scope)
    {
        this.AddSynthesizedCall(consumer, call);
        return this.BindCall(call, scope, null);
    }

    // SPEC 10.1, 23.1.2 (PLAN G651 a2, B4): the selected call's two verdicts at its use: the obligation's record first, outside any frame
    // (an independent refutation is its own record); then the call's own Types in the use's frame, so what their formation read, a failed
    // declaration a Type names, is that record's prerequisite and a read resting on a limit or a recovery derives; a use the obligation
    // failed keeps that record (the recorder's range rule). A call that forms no result (OweClauses) has the first alone.
    private void RequireCallVerdicts(Koto node, CallPlan call, BindingMode mode)
    {
        var use = this.VerdictUse(node);
        var target = this.Library.PresentedTarget(call.Target);
        this.RequireClauses(use, this.CheckCallObligation(node, call, this.ConstraintScope(node), use), mode, target);
        if (!call.FormsNoResult)
        {
            this.RequireCallTypes(node, call, mode, call.Target);
        }
    }

    // A value call's own verdict: a Function Item's result Type, as a named call's (SPEC 7.7.4, 15.6.4 step 3; PLAN G2226); of a callee that a
    // premise alone makes callable (TryCallable's rows), that premise as a proposition (SPEC 8.10, 8.3.2).
    private void RequireValueCall(Koto node, CallPlan call, BindingMode mode)
    {
        var scope = this.ConstraintScope(node);
        var callee = this.CalledThrough(call.CalleeType, scope);
        if (callee is { Kind: BoundTypeKind.FunctionItem, Symbol: { } item })
        {
            this.RequireCallOriginClauses(node, call, mode, item);
            this.RequireCallTypes(node, call, mode, item);
        }
        else if (callee.IsAbstractType)
        {
            var premise = this.InternConstraint(new(ConstraintKind.Callable, callee, call.DeclaredSignature, mask: CallableReceiverMask(call.ReceiverKind)));
            this.RequireConstraint(node, this.ProveConstraint(premise, scope, node), mode);
        }
    }

    // SPEC 15.3.7, 15.6.4 step 3: a Function Item's value call: the Constraints that name a call Origin, which its reference left open, for this call's solution.
    private void RequireCallOriginClauses(Koto node, CallPlan call, BindingMode mode, BindingSymbol target)
    {
        if (target.Declaration is not FunctionKoto function)
        {
            return;
        }

        var item = this.ItemSubstitution(call.CalleeType);
        if (this.ProveCallOriginClauses(function, SubstitutionOf(function, item.Declaring, item.Types, item.Lengths, call.Origins, call.InputOrigins) with { Self = function.IsRequirement ? CallableCore(call.CalleeType)!.Components[0] : null }, this.ConstraintScope(node), node) is { } unproven &&
            (unproven.Proof == ConstraintProof.Refuted || mode == BindingMode.Final))
        {
            this.FailClauseRecord(node, unproven with { Declaration = target }, BindingState.Invalid);
        }
    }

    // The second verdict, a call's own Types at its use, which a value call of a Function Item has too: its callee's result clauses between
    // two fixed Origins are no rows of the call (RequireClause) and are judged here. A Closure's or a Function Type's result is judged where
    // it is written (DECISIONS R4-M162). `target`, the function called, is named in the record as the library presents it.
    private void RequireCallTypes(Koto node, CallPlan call, BindingMode mode, BindingSymbol target)
    {
        var use = this.VerdictUse(node);
        var frame = this.BeginSite(use);
        this.RequireClauses(use, this.CheckCallTypes(call, this.ConstraintScope(node), use), mode, this.Library.PresentedTarget(target));
        this.EndSite(frame);
    }

    // SPEC 8.2.1, 15.6.1, 15.3.6: each Type that a body forms over regions of its own (FormInferredType), judged where a call's own Types are (RequireCallTypes), once those regions have closed.
    private void JudgeInferredTypes()
    {
        for (var i = 0; i < this.obligations.Count; i++)
        {
            if (this.obligations[i] is { Kind: BindingObligationKind.TypeFormation, Deadline: BindingDeadline.BodyOrigins, Type: { } type, Use: var use } && !this.Refused(use))
            {
                var frame = this.BeginSite(use);
                this.RequireClauses(use, this.CheckTypeConstraints(type, this.ConstraintScope(use), use), BindingMode.Final);
                this.EndSite(frame);
            }
        }
    }

    // Whether `proof`, Unknown, of `type`, which names regions of a body, is no verdict before these have closed: it is asked again where a call's own Types are (ProduceFailures).
    private bool AwaitsRegions(ConstraintProof proof, BoundType type)
        => proof == ConstraintProof.Unknown && !this.regionsClosed && (this.NamesRegion(type) || type.OriginArguments.Contains(null!));

    // What a clause says in `scope` as it is formed, or else, once every region has closed, with each region of the body read as its candidate, in each Semantics case (SPEC 8.2.1, 15.2.3, 15.3.6).
    private ConstraintProof ProveClause(BoundConstraint clause, BindingScope scope)
    {
        var facts = this.JudgingFacts;
        var formed = this.ProveConstraint(clause, scope, QuerySite.Nested);
        if (formed != ConstraintProof.Unknown || !this.regionsClosed || scope.ReadsNoOrigin)
        {
            return formed;
        }

        var (left, varying, borrows, proof) = (this.JudgingFacts, this.VaryingBinders(JudgedAt(scope)) ?? BorrowPattern.None, BorrowPattern.None, formed);
        do
        {
            this.JudgingFacts = facts; // What the clause left as it is formed is no answer.
            proof = this.AtCandidates(clause, scope, borrows) is var closed && ReferenceEquals(closed, clause) ? formed : this.ProveConstraint(closed, scope, QuerySite.Nested);
        }
        while (proof == ConstraintProof.Proven && !(borrows = borrows.Next(varying)).IsNone);
        this.JudgingFacts = proof == ConstraintProof.Proven ? this.JudgingFacts : left;
        return proof == ConstraintProof.Proven ? proof : formed;
    }

    private BoundConstraint AtCandidates(BoundConstraint clause, BindingScope scope, BorrowPattern borrows)
    {
        var query = this.rewrittenParts.Begin(this.storageVersion);
        try
        {
            var rewrite = new ClosedOrigins(this, scope.Function, scope.Owner, borrows, query);
            return Closed(clause);

            BoundConstraint Closed(BoundConstraint of) => of.Kind switch
            {
                ConstraintKind.Not => this.NegateConstraint(Closed(of.Left!)),
                ConstraintKind.And or ConstraintKind.Or => this.InternConstraint(new(of.Kind, left: Closed(of.Left!), right: Closed(of.Right!))),
                ConstraintKind.Error => of,
                _ => this.InternConstraint(new(
                    of.Kind,
                    Part(of.Subject),
                    Part(of.RequiredType),
                    of.Contract?.Type is { CarriesOrigin: true } reference ? this.BoundContractReference(Part(reference)!) : of.Contract,
                    of.Mask)),
            };

            BoundType? Part(BoundType? type) => type is null ? null : rewrite.Part(type, OriginVariance.Covariant);
        }
        finally
        {
            this.rewrittenParts.End(query);
        }
    }

    // The region that `origin` is in the body of `function` (OmittedOrigin; in the region's own body where none is named) and the candidate that it has there in the case whose borrows are `borrows`,
    // itself where it has none.
    private (BoundOrigin Region, BoundOrigin Value) ClosedValue(BoundOrigin origin, Koto? function, BorrowPattern borrows)
    {
        origin = this.OmittedOrigin(origin);
        return (origin, this.ValueIn(origin, function ?? (RegionOperand(origin)?.Binder is { } home ? BodyOwner(home) : null), borrows).Read);
    }

    // A Type with each region of the body of `function` read as its candidate in the case whose borrows are `borrows`, each distinct part once (`query`, a rewrittenParts query); each region so read
    // outlives it (SPEC 15.6.5; Take).
    private struct ClosedOrigins(Binding binding, Koto? function, Koto owner, BorrowPattern borrows, uint query) : IPartRewrite
    {
        public BoundOrigin Origin(BoundOrigin origin, OriginVariance variance, int place = -1)
        {
            if (origin.IsPerCall)
            {
                return origin;
            }

            var (region, value) = binding.ClosedValue(origin, function, borrows);
            if (ReferenceEquals(value, region) && region.Kind != OriginKind.Intersection)
            {
                return region;
            }

            binding.Take(region, borrows);
            return binding.LeastMeet(value, owner);
        }

        public BoundType Part(BoundType part, OriginVariance variance, in PartSite at = default)
        {
            if (!binding.rewrittenParts.TryGet(part, query, out var closed))
            {
                closed = part.CarriesOrigin ? binding.RebuildEachPart(part, variance, ref this) : part;
                binding.rewrittenParts.Set(part, query, closed);
            }

            return closed!;
        }
    }

    // SPEC 15.2.2, 15.6.1: the meet without each operand that the premises of `owner` prove to outlive `static` or another one, of two that are equal the later, so that a premise that names what is left
    // answers.
    private BoundOrigin LeastMeet(BoundOrigin meet, Koto owner)
    {
        var least = BoundOrigin.Static;
        for (var i = 0; i < AtomCount(meet); i++)
        {
            var (atom, stands) = (AtomAt(meet, i), !Outlives(AtomAt(meet, i), BoundOrigin.Static));
            for (var j = 0; stands && j < AtomCount(meet); j++)
            {
                stands = i == j || !Outlives(atom, AtomAt(meet, j)) || (i < j && Outlives(AtomAt(meet, j), atom));
            }

            least = stands ? this.Meet(least, atom) : least;
        }

        return least;

        bool Outlives(BoundOrigin longer, BoundOrigin shorter)
        {
            var rests = false;
            return this.OriginOutlivesRead(longer, shorter, owner, ref rests);
        }
    }

    // SPEC 23.1.2, 11.3 (PLAN G214): the node a call's verdict (its Type's formation, its step five) is recorded at, failed with its
    // Type: an invocation's (or a call its own selection failed) is itself, a synthesized call's its consumer, whose witness call it is
    // (an iteration's entry or step, an index, a view, a range, a requirement, a write, a Property use's accessor call), at its span.
    private Koto VerdictUse(Koto node)
        => this.RecordedFailure(node) == BindingRequirement.None && node is InvocationKoto call && this.synthesizedCalls.GetValueOrDefault(call) is { } consumer
            ? consumer : node;

    // Whether the Final check refused `use`, or a part of the written Type that it is.
    private bool Refused(Koto use)
        => this.RecordedState(use) is BindingState.Unresolved or BindingState.Invalid || (IsWrittenType(use) && this.FailedPart(use) is not null);

    // A synthesized call joins `nodes` with its consumer; an accessor call is bound by BindPropertyCall to the accessor's execution view
    // (SPEC 11.3: a read or write is a call of that function), the others by BindCall.
    private void AddSynthesizedCall(Koto consumer, InvocationKoto call)
    {
        this.nodes.Add(call);
        this.synthesizedCalls.Add(call, consumer);
    }

    // The pass's synthesized calls in the order their row was first written (synthesizedOrder), each with its consumer's latest row.
    private void SettleSynthesizedCalls()
    {
        foreach (var call in this.synthesizedOrder)
        {
            var consumer = this.synthesizedCalls.GetValueOrDefault(call)!;
            if (this.RecordedFailure(call) != BindingRequirement.None && this.RecordedFailure(consumer) == BindingRequirement.None)
            {
                this.CompleteUntyped(consumer, call);
            }
        }
    }

    // The pass's part of the summary (PassPart.Counts): each node's state, counted once the failures are decided, and each node's
    // issues and derived issues (CollectIssues): the pass's own nodes, then the nodes of other modules it failed (PassPart.ForeignFailures), in the
    // order it failed them. Such a node was counted by its own pass in its earlier state, so the pass adds the state it recorded and
    // takes the earlier one off: the Bind's Result counts every node once, by its final state. A CheckBound rerun keeps the list (its
    // failing verdicts keep the recorded failures), so the record is published once again, not twice.
    private void CountStates(BindingMode mode)
    {
        Span<int> counts = stackalloc int[4]; // Resolved, Unresolved, Invalid; and Resolved with a published problem (limited).
        for (var i = 0; i < this.nodes.Count; i++)
        {
            counts[Tally(HirTables.State(this.nodes[i]))]++;
            counts[3] += this.CollectIssues(this.nodes[i], mode) ? 1 : 0;
        }

        for (var i = 0; i < this.foreignFailures.Count; i++)
        {
            var (node, before, state) = this.foreignFailures[i];
            counts[Tally(state)]++;
            counts[Tally(before)]--;
            counts[3] += this.CollectIssues(node, mode) ? 1 : 0;
        }

        this.pass.Part.Counts = new(mode, counts[0], counts[1], counts[2], counts[3]);

        static int Tally(BindingState state) => state switch
        {
            BindingState.Resolved => 0,
            BindingState.Invalid => 2,
            _ => 1,
        };
    }

    // DIAGNOSTICS 4.3 (SPEC 23.1.2): a node's issues of a Final pass, one for each problem linked to it, in recording order, each derived by
    // what its own check named (IsDerived) or direct. A Resolved node that a problem failed was resolved after it (a pending cycle's
    // binding): that problem alone is overtaken and stays out; a record beside it (an Origin record, an owning-layer borrow, a located
    // limit) is not, and may be the program's only one. True when a Resolved node published one that rejects a part of it (a located limit,
    // RecordBeside, or a report's Defect), so the Bind is not complete (BindingResult.LimitedCount); an Origin record beside its node
    // rejects none (DECISIONS BU-126).
    private bool CollectIssues(Koto node, BindingMode mode)
    {
        var first = mode == BindingMode.Final ? this.FirstProblem(node) : -1;
        var resolved = first >= 0 && this.RecordedState(node) == BindingState.Resolved;
        var overtaken = resolved ? this.SlotProblem(node) : -1;
        var limited = false;
        for (var i = first; i >= 0; i = this.report.Next(i))
        {
            if (i == overtaken)
            {
                continue;
            }

            var problem = this.report.Problem(i);
            BindingIssue issue = new(node, problem.Code) { Failure = (BindingRequirement)problem.Requirement.Kind, Problem = i };
            (this.IsDerived(node, issue) ? this.derivedIssues : this.issues).Add(issue);
            limited |= resolved && issue.Failure is not (BindingRequirement.OriginRelation or BindingRequirement.OriginContract);
        }

        return limited;
    }

    /// <summary>The `synthesizedCalls` family's one accessor (DECISIONS BU-220): a pass family, each call Binding synthesized in the pass with
    /// its consumer (AddSynthesizedCall), a row in the call's module's NodeColumns at its SyntaxId. Its rows are the running pass's working
    /// state, read only by that pass's checks (ProduceFailures, VerdictUse, SettleSynthesizedCalls, CompleteArguments), so the freeze
    /// releases them (NodeColumns.Freeze). Its members keep the names its readers use.</summary>
    private readonly struct SynthesizedCallRows(Binding binding)
    {
        // A call's row and its listing (synthesizedOrder's invariant): a call is listed at its row's first write; a later write
        // replaces its consumer.
        internal void Add(InvocationKoto call, Koto consumer)
        {
            ref var row = ref HirTables.Of(call).Families.SynthesizedCalls.Ref(call.SyntaxId, binding);
            if (row is null)
            {
                binding.synthesizedOrder.Add(call);
            }

            row = consumer;
        }

        internal Koto? GetValueOrDefault(InvocationKoto call) => call.SyntaxOwner is { } table ? HirTables.In(table).Families.SynthesizedCalls.Get(call.SyntaxId, binding) : null;

        internal bool ContainsKey(InvocationKoto call) => this.GetValueOrDefault(call) is not null;
    }
}
