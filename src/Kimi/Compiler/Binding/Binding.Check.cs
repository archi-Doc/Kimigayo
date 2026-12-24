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
//   Final pass a node without a failure publishes its problems that set no slot but Origin records and owning-layer borrows (a located
//   limit, a Defect), and is counted limited (BindingResult.LimitedCount), so the Bind is not complete.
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
            this.JudgeSharedLending(); // SPEC 15.5: an Owned obligation of each contract, once every rejection of the pass is recorded.
            judged = this.regionVersion;

            this.SettleSpecificationLinks();
            this.PublishNeededLimits();
            this.FailNeededSites();
            this.SettleDerivedUses();
        }

        for (var i = 0; i < this.nodes.Count; i++)
        {
            var node = this.nodes[i];
            // API and constraint validation can invalidate a target or Type after call selection; a node whose own selection calls a
            // declaration that failed (CallPlan.Called: a call's target, a Property use's accessors) rests on that failure (SPEC 23.1.2).
            if (this.InvalidCalledDeclaration(node) is { } invalidTarget && node.BindingFailure == BindingFailure.None)
            {
                this.CompleteDependent(node, invalidTarget);
            }
            else if (node is InvocationKoto invocation && this.CallOf(invocation) is { } call)
            {
                // A call's verdict at its use (VerdictUse); a synthesized call rests on its failed consumer, failed before or by this verdict.
                // DECISIONS BU-240 (G812 ruling 159): an obligation whose premise was Unknown at a split's mark rests (CallPlan.PremiseReadsMark).
                var consumer = this.synthesizedCalls.GetValueOrDefault(invocation);
                if (consumer is not { BindingFailure: not BindingFailure.None } && !call.PremiseReadsMark)
                {
                    this.RequireCallVerdicts(node, call, mode);
                }

                if (consumer is { BindingFailure: not BindingFailure.None })
                {
                    this.CompleteDependent(node, consumer);
                }
            }
            else if (node is InvocationKoto value && this.ValueCallOf(value) is { } itemCall && CallableCore(itemCall.CalleeType) is { Kind: BoundTypeKind.FunctionItem, Symbol: { } item })
            {
                this.RequireCallTypes(node, itemCall, mode, item); // SPEC 7.7.4, 15.6.4 step 3 (PLAN G2226): its result Type, as a named call's.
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
                // It failed after the check that read it: one more cause of that check's problem, or the cause of the one recorded here for a
                // failure that recorded none (a bare Fail, as a Case construction's misfit, until R7-E5 leaves none).
                if (this.SlotProblem(node) is >= 0 and var problem)
                {
                    this.report.AddCause(problem, this.FactSite(unformed));
                }
                else
                {
                    this.Record(node, this.RecordedFailure(node), [this.Cause(unformed)]);
                }
            }

            if (HirTables.State(node) == BindingState.Unvisited)
            {
                // Skipped dependent syntax has no Type evidence, not a proof of an unsupported feature.
                // Actual subset gates diagnose themselves; the final fallback still rejects unresolved work.
                HirTables.WriteState(node, BindingState.Unresolved);
            }
        }

        foreach (var undecided in this.undecidedUses)
        {
            // Whose conditions a use owes that has several paths by now is not worked out: a limit, unless the loop refused the use (PLAN G2794).
            if (this.VerdictUse(undecided) is var use && !this.Refused(use))
            {
                this.RecordPending(use, BindingFailure.Unsupported, []);
            }
        }

        this.SettleSynthesizedCalls();
        if (mode == BindingMode.Final)
        {
            this.LimitSplits(); // It reads what the pass publishes and fails no node (PLAN G2158).
            this.MarkTaken();
        }

        this.FailNeededSites(); // The sites the loop's checks needed (BU-76).
        if (judged >= 0 && this.regionVersion != judged)
        {
            throw new InvalidOperationException("A region bound was recorded at Final after the erasures' Owned obligations were judged (InternalInvariant; R7-O2 A1+A2).");
        }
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
    // failed keeps that record (the recorder's range rule).
    private void RequireCallVerdicts(Koto node, CallPlan call, BindingMode mode)
    {
        var use = this.VerdictUse(node);
        var target = this.Library.PresentedTarget(call.Target);
        this.RequireClauses(use, this.CheckCallObligation(node, call, this.ConstraintScope(node), use), mode, target);
        this.RequireCallTypes(node, call, mode, call.Target);
    }

    // The second verdict, a call's own Types at its use, which a value call of a Function Item has too: its callee's result clauses between
    // two fixed Origins are no rows of the call (RequireClause) and are judged here. A Closure's or a Function Type's result is judged where
    // it is written (DECISIONS R4-M162). `target`, the function called, is named in the record as the library presents it.
    private void RequireCallTypes(Koto node, CallPlan call, BindingMode mode, BindingSymbol target)
    {
        var use = this.VerdictUse(node);
        var frame = this.BeginJudgment(use);
        this.RequireClauses(use, this.CheckCallTypes(call, this.ConstraintScope(node), use), mode, this.Library.PresentedTarget(target));
        this.EndConsultation(use, frame);
    }

    // SPEC 23.1.2, 11.3 (PLAN G214): the node a call's verdict (its Type's formation, its step five) is recorded at, failed with its
    // Type: an invocation's (or a call its own selection failed) is itself, a synthesized call's its consumer, whose witness call it is
    // (an iteration's entry or step, an index, a view, a range, a requirement, a write, a Property use's accessor call), at its span.
    private Koto VerdictUse(Koto node)
        => node.BindingFailure == BindingFailure.None && node is InvocationKoto call && this.synthesizedCalls.GetValueOrDefault(call) is { } consumer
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
            if (call.BindingFailure != BindingFailure.None && consumer.BindingFailure == BindingFailure.None)
            {
                this.CompleteUntyped(consumer, call);
            }
        }
    }

    // The pass's part of the summary (PassPart.Counts): each node's state, counted once the failures are decided, and each failed node's
    // issue, or its derived issue: the pass's own nodes, then the nodes of other modules it failed (PassPart.ForeignFailures), in the
    // order it failed them. Such a node was counted by its own pass in its earlier state, so the pass adds the state it recorded and
    // takes the earlier one off: the Bind's Result counts every node once, by its final state. A CheckBound rerun keeps the list (its
    // Fail calls return at the recorded failures), so the record is published once again, not twice.
    private void CountStates(BindingMode mode)
    {
        Span<int> counts = stackalloc int[4]; // Resolved, Unresolved, Invalid; and Resolved with a published problem (limited).
        for (var i = 0; i < this.nodes.Count; i++)
        {
            counts[Tally(HirTables.State(this.nodes[i]))]++;
            counts[3] += this.CollectIssue(this.nodes[i], mode) ? 1 : 0;
        }

        for (var i = 0; i < this.foreignFailures.Count; i++)
        {
            var (node, before, state, _) = this.foreignFailures[i];
            counts[Tally(state)]++;
            counts[Tally(before)]--;
            counts[3] += this.CollectIssue(node, mode) ? 1 : 0;
        }

        this.pass.Part.Counts = new(mode, counts[0], counts[1], counts[2], counts[3]);

        static int Tally(BindingState state) => state switch
        {
            BindingState.Resolved => 0,
            BindingState.Invalid => 2,
            _ => 1,
        };
    }

    // A failed node's issue of a Final pass, or its derived issue, with its problems; a node without a failure publishes its problems that
    // set no slot (a located limit, RecordBeside, or a report's Defect; its Origin records and owning-layer borrows are
    // ReportOutsideIssues'). True when such a node published one: a rejected part, so the Bind is not complete (BindingResult.LimitedCount).
    private bool CollectIssue(Koto node, BindingMode mode)
    {
        var failure = mode == BindingMode.Final && this.RecordedState(node) != BindingState.Resolved ? this.RecordedFailure(node) : BindingFailure.None;
        if (failure == BindingFailure.None)
        {
            if (mode != BindingMode.Final || this.RecordedFailure(node) != BindingFailure.None)
            {
                return false;
            }

            var published = this.issues.Count + this.derivedIssues.Count;
            this.CollectProblems(node);
            return this.issues.Count + this.derivedIssues.Count != published;
        }

        var slot = this.SlotProblem(node);
        this.CollectProblem(node, failure, this.SlotCode(failure, slot), slot);
        this.CollectProblems(node);
        return false;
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
