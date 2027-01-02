// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;
using Kimi.Diagnostics;

namespace Kimi.Compiler;

// The proof frame's failure channel (DECISIONS BU-22, N3-1; SPEC 8.3.3, 23.1.1, 23.1.2), a part of constraint validation.
// - Responsibility: the proof scopes (BeginProof, EndProof) and the causes they carry: the first limit (L) and Error cause a scope read,
//   kept by the scope whose answer rests on them (ProofCause, ReadVerdict), a refused analysis among the limits (RefuseProof), held
//   while a selection evaluates its candidates and settled by the selected candidate's obligation (trialRefusal, SettleSelected); the
//   one failed cause a settled proof leaves for the check
//   that failed on it (failedCause, TakeFailedCause) or for a later record (HoldCause); a judgment's failure on a limit outside that
//   one slot, an ancestor conformance's own inside its refinement's scope where that scope is a judgment's own verdict scope
//   (FailOnLimit, OwnVerdictScope, R7-M258); the reset of each pass (ClearProofScopes);
//   the judgment that left a candidate trial Pending before its proof, carried by the trial frame to its selection (trialPending, BU-86);
//   the clause fact a scope holds at its answer (ProofClause), which a clause list and a Type's per-use formation hand on (LeaveClause,
//   G354 (2)) and a candidate trial keeps for its evaluation (trialClause, TakeTrialClause).
// - Inputs: a proof's answers and the causes its producers met (ICheckCause: a conformance on its specification, a
//   located limit's site, a component summary's stored Type); the capability engine's consumer, under which a scope stays combined.
// - Outputs: each scope's answer combined as P < E < L < U < R in a conjunction that JoinPart folds, P < E < U < L < R in any other (CombineProof, DECISIONS R7-M286; PLAN G1930); where an answer
//   is no longer combined, an L as Error resting on its site and an Error resting on its cause, left in the channel; the Use a failing
//   check takes; an ancestor conformance's own limit, its refusal settled and its site rested at once (FailOnLimit); a Pending trial's
//   pre-proof judgment, which its selection takes (TakeTrialPending).
// - Invariants: scopes nest (proofNesting), each reading into its own slot of the channel's stack (ProofReads), so a closing scope
//   leaves its enclosing scope's reads as they were and joins only what its answer rests on; a check clears the channel before
//   its proof and takes the cause after it; each pass starts with the channel clear. A fact the frame carries is stamped with the
//   outermost clause it was proven for, a consumer takes only a fact with its own frame's stamp, and an untaken fact is dropped when
//   the next judgment begins (design-r2 Amendment 4; the U fact joins in G216 (a) U2.1 f1-1; r2-6). Frames (design-r2 Amendment 5): a
//   proof step nested in a frame (BeginProof at depth > 0) opens no frame and pushes no epoch, and its facts carry the frame's epoch
//   outward to the frame's consumer; a frame is either the outermost BeginProof of a judgment or a candidate trial (TryCandidate's
//   OpenTrial, even inside an open frame), takes a fresh epoch from one monotonic counter, and its end pops its epoch and drops its
//   untaken facts; a trial's own facts pass to the enclosing frame, whose selection reads them before the next trial opens, and drop
//   with none (CloseTrial). A fact carries the epoch of the innermost open frame; a consumer compares it with the innermost open frame
//   at its read: an absent fact is normal, a present foreign fact InternalInvariant_Kd (OwnFrame).
// - Prohibitions: no proof decision reads a carried fact: no verdict, memo key or fixpoint equality depends on it; record selection
//   reads it, and the selection settles the held refusal of the candidate it selected (SettleSelected), never ranks by one. The
//   channel decides no proof and publishes no record but a foreign fact's InternalInvariant_Kd at its consumer's use.
public sealed partial class Binding
{
    // The first cause a check's Error rests on (ICheckCause): a conformance resting on its specification, or what a settled proof
    // rested on (EndProof). A consumer clears it before its proof
    // and takes it after (TakeFailedCause); each pass starts with it clear.
    private ICheckCause? failedCause;

    // The proofs in progress (DECISIONS BU-22, N3-1): the channel's stack of scopes, one slot per depth (proofNesting; slot 0 is outside
    // every scope), each holding what its scope read (ProofReads), pushed by BeginProof and popped by EndProof in place.
    private ProofReads[] proofScopes = new ProofReads[16];
    private int proofNesting;

    // The U fact a settled Unknown leaves for its check (failedUnknown, design-r2 Amendment 4), diagnostic payload only.
    private CallableUnknown? failedUnknown;

    // The candidate trial's own U fact (SlotSolution.Prove), for the selection's explanation of a Pending candidate (CallableOriginFailure).
    private CallableUnknown? trialUnknown;

    // The clause fact (design-r2 G351a, R4-M155): left by a settled clause list for its check (failedClause) and kept by a candidate trial
    // (trialClause), each diagnostic payload only; a failed candidate's explanation reads its trial's (ClauseFailure, G352).
    private ClauseFact? failedClause;
    private ClauseFact? trialClause;

    // The judgment that left a candidate trial Pending before its proof (DECISIONS BU-86), diagnostic payload only; its selection reads
    // it (EvaluateCallCandidate).
    private PendingJudgment? trialPending;

    // SPEC 10.5.1 (PLAN G924 AF-3b): the part checked against its expected Type that made a candidate trial inapplicable (FitChecked),
    // the first of its frame, diagnostic payload only; its selection reads it (EvaluateCallCandidate), a value call per Callable row
    // (SelectValueCall), a construction's completion for its record (CompletePayloads); a late fit's is dropped (TryPropagate).
    private CheckedPartFailure? trialChecked;

    // SPEC 10.1, 8.3.3 (the owner's O-335 (a)): the first refusal a candidate trial read while a selection evaluates its candidates
    // (candidateTrials), held unsettled (Refusal.Settle), so the trial's judgment is the Unknown 10.1 ranks; the trial frame carries it
    // to its selection as its other facts (CloseTrial), which takes it per candidate (TakeTrialRefusal) and settles only the selected
    // candidate's, whose Unknown judgments are its obligations (SettleSelected). A cause, not payload: it decides the call's failure. A cut
    // list's is its declaration's own (ExpandScopeContractPremises).
    private (Refusal Held, long Epoch)? trialRefusal;

    // The innermost open frame's epoch (0: none) and the monotonic counter that issues them, never reused (design-r2 Amendment 5), and
    // the frame that encloses the outermost scope's own (BeginProof, EndProof).
    private long frameEpoch;
    private long epochCounter;
    private long judgmentEnclosing;

    // The site frame the outermost proof scope opened at its judgment's node (BeginProof, OpenQuerySite), closed with that scope (EndProof);
    // null: none opened.
    private QuerySite? proofSite;

    // What the running judgment owes (QuerySite.Owed of its outermost scope); null for one that is asked once.
    private Koto? proofOwed;

    // What the proof scope in progress read: the slot of the channel's stack at its depth.
    private ref ProofReads ScopeReads => ref this.proofScopes[this.proofNesting];

    // What the judgment in progress, and the last one, read so far: a premise's question judges nothing and leaves it as it is (Unavailable, StandsAtItsType, AlternativeRows, StandsAt).
    private (ProofReads Reads, CallableUnknown? Unknown, ClauseFact? Clause, ICheckCause? Cause) JudgingFacts
    {
        get => (this.ScopeReads, this.failedUnknown, this.failedClause, this.failedCause);
        set => (this.ScopeReads, this.failedUnknown, this.failedClause, this.failedCause) = value;
    }

    // Whether an answer is still combined: read inside another proof scope or the capability engine. Otherwise it is a judgment's own
    // answer: BeginProof drops the facts the last judgment left untaken, JoinOrSettle settles what the answer rests on and RefuseProof
    // settles its refusal at once.
    private bool Combined => this.proofNesting != 0 || this.capabilityConsumer is not null;

    // Whether the proof scope in progress is a judgment's outermost scope whose answer is its verdict once it closes: no enclosing scope or
    // capability work combines it (Combined after its EndProof) and no candidate selection holds it (candidateTrials, Refusal.Settle).
    // A part read inside it records only here (FailAncestorLimit, R7-M258), never inside a source-state publication's rounds (one scope).
    private bool OwnVerdictScope => this.proofNesting == 1 && this.capabilityConsumer is null && this.candidateTrials == 0;

    // The first clause at the highest rank of a clause list, or of the lists a scope holds (G351a).
    private static ClauseFact? FirstAtVerdict(ClauseFact? best, ClauseFact clause) => clause.Rank > (best?.Rank ?? 0) ? clause : best;

    // The run's refusal of `limit` for `scope`'s declaration (its row), recorded or not; null while none was reached.
    private static Refusal? RefusalOf(BindingScope scope, BindingRequirement limit)
        => HirTables.Of(scope.Declaration).Families.Refusals.Get(scope.Declaration.SyntaxId)?.Of(limit);

    // SPEC 8.3.3 Limits, 23.1.2 (PLAN G1930): the one question of those that settle or record an Unknown: the limit on which it rests alone, none where an operand
    // of its conjunction is Unknown by itself (UnknownBesideLimit), whose record it then is. Whoever does not ask reads a limit there too.
    private static ICheckCause? LimitAlone(ICheckCause? cause) => cause is UnknownBesideLimit ? null : cause;

    // Opens a proof scope: a connective's operand, a clause list, a disjunction of conformance paths, a conformance's own parts, a
    // capability request; a judgment combining parts is one scope, and each part's scope nests in it. It pushes a clear slot; the
    // enclosing scopes' reads stay in theirs. A judgment (a scope whose answer EndProof no longer combines) opens a frame
    // and first drops the facts the last one left untaken (r2-6). `site` is the judgment's (QuerySite; PLAN G651 a1): its opener names
    // it, a nested scope Nested. The outermost scope of a judgment's query asked during the pass with no site open runs in
    // a site frame at its node (OpenQuerySite, BU-161's third form; R7-C6 a), the one opener of that frame: what its proof forms past the
    // height limit, or a limit it reaches, is refused there (RefuseHeight, RefuseProof); its reads explain nothing.
    private void BeginProof(QuerySite site)
    {
        if (this.proofNesting == 0)
        {
            if (!this.Combined)
            {
                this.failedUnknown = null;
                this.failedClause = null;
            }

            this.judgmentEnclosing = this.OpenFrame();
            this.proofSite = this.OpenQuerySite(site);
            this.proofOwed = site.Owed;
        }

        if (++this.proofNesting == this.proofScopes.Length)
        {
            Array.Resize(ref this.proofScopes, this.proofNesting * 2);
        }
    }

    // Closes a proof scope with its answer and pops its slot; while the answer is combined its Origin and R facts join the enclosing
    // scope, and the answer is read through JoinOrSettle.
    private ConstraintProof EndProof(ConstraintProof proof)
    {
        var cause = this.ProofCause(proof);
        var fact = this.ProofFact(proof);
        var origin = proof == ConstraintProof.Proven ? null : this.ScopeReads.Origin;
        var conformance = proof == ConstraintProof.Refuted ? this.ScopeReads.Conformance : null;
        this.ScopeReads = default; // The pop: the slot is left clear, so no read outlives its scope (BeginProof pushes it as it is).
        if (--this.proofNesting == 0)
        {
            this.CloseFrame(this.judgmentEnclosing);
            this.CloseQuerySite(this.proofSite);
            this.proofSite = null;
            this.proofOwed = null;
        }

        if (this.Combined)
        {
            this.ScopeReads.Origin ??= origin;
            this.ScopeReads.Conformance ??= conformance;
        }

        return this.JoinOrSettle(proof, cause, fact);
    }

    // SPEC 8.3.3, 23.1.1, 23.1.2 (DECISIONS BU-22): the channel's one join-or-settle of an answer and what it rests on (EndProof's, an Error
    // resting on a failed node's record, a clause's kept limit at CheckConformance's gate). While combined, the cause joins the enclosing
    // proof (ReadVerdict, JoinPart); where the answer is no longer combined, an L is Error resting on its
    // site and an Error rests on its cause, in the channel; a check that fails on it takes it (TakeFailedCause), which publishes a site.
    private ConstraintProof JoinOrSettle(ConstraintProof proof, ICheckCause? cause, CallableUnknown? fact)
    {
        if (this.Combined)
        {
            return this.ReadVerdict(proof, cause, fact);
        }

        // Where the answer is no longer combined, a refusal it rests on is settled (RefuseProof): its node is failed, so the record
        // exists whoever reads the Error; an answer read after the pass, or held for a selection, rests on none and is its Unknown.
        cause = LimitAlone(cause);
        if (cause is Refusal refusal && !refusal.Settle())
        {
            cause = null;
        }

        // An untaken U fact is dropped and an Unknown without a limit leaves its own for the frame's consumer, under the epoch of the
        // frame it is read in; an untaken clause fact is dropped (a clause list leaves its own after its end, LeaveClause).
        this.failedClause = null;
        this.failedUnknown = cause is null ? fact : null;
        if (this.failedUnknown is { } left)
        {
            left.Epoch = this.frameEpoch;
        }

        if (cause is null)
        {
            return proof;
        }

        this.failedCause ??= cause;
        return ConstraintProof.Error;
    }

    // An Error answer that rests on the failed node `failed`: the node's one cause (BindingScope.FailedCause) joins the open proof, or is
    // left in the channel where no proof is open (SPEC 23.1.2). A failed declaration that an open proof reads joins it at the read
    // (ReadFailedDeclaration).
    private ConstraintProof ErrorFrom(Koto failed) => this.JoinOrSettle(ConstraintProof.Error, this.ConstraintScope(failed).FailedCause(failed), null);

    // The cause the answer of the proof scope in progress rests on: an Unknown's limit, an Error's cause (EndProof).
    private ICheckCause? ProofCause(ConstraintProof proof)
        => proof switch { ConstraintProof.Unknown => this.ScopeReads.Limit, ConstraintProof.Error => this.ScopeReads.Error, _ => null };

    // The U fact a settled Unknown left (no fact is a normal state), taken alone: an Unknown's consumer rests on no Error cause
    // (FailUnprovenConstraint, r2-6). A part of a composite proof whose parts settle as separate judgments (ReferenceArgumentProof) keeps
    // its own as its own frame does (design-r2 Amendment 5), so the later parts' judgments cannot drop it; LeaveUnknown hands it to the
    // composite's consumer under the innermost open frame when the composite is Unknown, and drops it otherwise.
    private CallableUnknown? TakeUnknownFact()
    {
        var fact = this.failedUnknown;
        this.failedUnknown = null;
        return fact;
    }

    // The Error cause a settled proof left, held without resting on it (an erasure's Owned proof, r2-1a): an erasure publishes no limit
    // (it may be judged where nothing records); its record rests on it (FailOwnedConversion). A wrap holds its source operand's while it
    // judges its target, and its record takes it only where the source alone failed (BindWrapConversion).
    private ICheckCause? HoldCause()
    {
        var cause = this.failedCause;
        this.failedCause = null;
        return cause;
    }

    private void LeaveUnknown(CallableUnknown? fact, ConstraintProof proof)
    {
        if (proof == ConstraintProof.Unknown && fact is not null)
        {
            fact.Epoch = this.frameEpoch;
            this.failedUnknown = fact;
        }
    }

    // A clause list's clause fact (G351a): the first clause at the list's combined verdict, R > U > L > E (`Rank`), handed after the
    // list's end to its enclosing scope, or where no scope encloses it to the channel under the innermost open frame, and only when
    // the list's combined verdict is that clause's outcome (as LeaveUnknown requires Unknown). The enclosing scope keeps the first at
    // the highest rank of the lists it holds; it hands it on no further (EndProof restores the outer scope's) unless it is a Type's
    // per-use formation, one judgment that hands on its lists' fact in the same way (CheckTypeConstraints, FormedPart; G354 (2)), so a
    // cached verdict and a computed one leave the same facts.
    private void LeaveClause(ClauseFact? fact, ConstraintProof combined)
    {
        if (fact is not { } clause || clause.Outcome != combined)
        {
            return;
        }

        if (this.proofNesting != 0)
        {
            ref var reads = ref this.ScopeReads;
            reads.Clause = FirstAtVerdict(reads.Clause, clause);
            return;
        }

        this.failedClause = clause with { Epoch = this.frameEpoch };
    }

    // A composite proof whose parts settle as separate judgments (ReferenceArgumentProof) holds each part's clause fact, as it holds its
    // U fact (TakeUnknownFact), and leaves the first at the composite's verdict (LeaveClause).
    private ClauseFact? HoldClause(ClauseFact? held)
    {
        var fact = this.failedClause;
        this.failedClause = null;
        return fact is { } clause ? FirstAtVerdict(held, clause) : held;
    }

    // Opens a frame with a fresh epoch (design-r2 Amendment 5) and returns the enclosing frame's.
    private long OpenFrame()
    {
        var enclosing = this.frameEpoch;
        this.frameEpoch = ++this.epochCounter;
        return enclosing;
    }

    // Closes the innermost frame: its untaken facts are dropped and the enclosing frame is innermost again; a frame that holds no fact
    // writes nothing else.
    private void CloseFrame(long enclosing)
    {
        var epoch = this.frameEpoch;
        if (this.failedUnknown is { } failed && failed.Epoch == epoch)
        {
            this.failedUnknown = null;
        }

        if (this.trialUnknown is { } trial && trial.Epoch == epoch)
        {
            this.trialUnknown = null;
        }

        if (this.failedClause.HasValue && this.failedClause.GetValueOrDefault().Epoch == epoch)
        {
            this.failedClause = null;
        }

        if (this.trialClause.HasValue && this.trialClause.GetValueOrDefault().Epoch == epoch)
        {
            this.trialClause = null;
        }

        if (this.trialPending.HasValue && this.trialPending.GetValueOrDefault().Epoch == epoch)
        {
            this.trialPending = null;
        }

        if (this.trialRefusal.HasValue && this.trialRefusal.GetValueOrDefault().Epoch == epoch)
        {
            this.trialRefusal = null;
        }

        if (this.trialChecked.HasValue && this.trialChecked.GetValueOrDefault().Epoch == epoch)
        {
            this.trialChecked = null;
        }

        this.frameEpoch = enclosing;
    }

    // Opens a candidate trial's frame (TryCandidate, r2-6): a new trial owns no earlier trial's fact.
    private long OpenTrial()
    {
        this.trialUnknown = null;
        this.trialClause = null;
        this.trialPending = null;
        this.trialRefusal = null;
        this.trialChecked = null;
        return this.OpenFrame();
    }

    // Closes a candidate trial's frame: its own facts pass to the enclosing frame, whose selection reads them before the next trial
    // opens (CallableOriginFailure); with no enclosing frame they drop, never handed to epoch 0 (r2-6, BU's P2).
    private void CloseTrial(long enclosing)
    {
        var unknown = enclosing != 0 ? this.trialUnknown : null;
        var clause = enclosing != 0 ? this.trialClause : null;
        var pending = enclosing != 0 ? this.trialPending : null;
        var refusal = enclosing != 0 ? this.trialRefusal : null;
        var checkedPart = enclosing != 0 ? this.trialChecked : null;
        this.CloseFrame(enclosing);
        if (unknown is not null)
        {
            unknown.Epoch = enclosing;
        }

        this.trialUnknown = unknown;
        this.trialClause = clause is { } kept ? kept with { Epoch = enclosing } : null;
        this.trialPending = pending is { } judged ? judged with { Epoch = enclosing } : null;
        this.trialRefusal = refusal is { } held ? held with { Epoch = enclosing } : null;
        this.trialChecked = checkedPart is { } failed ? failed with { Epoch = enclosing } : null;
    }

    // SPEC 10.5.1: the failed check of a part against its expected Type, left under the innermost open frame unless that frame already
    // holds one (the first decides the candidate).
    private void LeaveChecked(CheckedPartFailure failure)
    {
        if (this.trialChecked is not { } held || held.Epoch != this.frameEpoch)
        {
            this.trialChecked = failure with { Epoch = this.frameEpoch };
        }
    }

    // The take of a trial's failed check (EvaluateCallCandidate, SelectValueCall, CompletePayloads), under the consumer rule; null
    // drops it.
    private CheckedPartFailure? TakeTrialChecked(Koto use)
    {
        var fact = this.trialChecked;
        this.trialChecked = null;
        return this.OwnFrame(use, fact?.Epoch) ? fact : null;
    }

    // The selection's take of its candidate trial's pending judgment (EvaluateCallCandidate, DECISIONS BU-86), under the consumer rule.
    private PendingJudgment? TakeTrialPending(Koto use)
    {
        var fact = this.trialPending;
        this.trialPending = null;
        return this.OwnFrame(use, fact?.Epoch) ? fact : null;
    }

    // The selection's take of the refusal its candidate trial held (EvaluateCallCandidate; the owner's O-335 (a)), under the consumer rule.
    private Refusal? TakeTrialRefusal(Koto use)
    {
        var fact = this.trialRefusal;
        this.trialRefusal = null;
        return this.OwnFrame(use, fact?.Epoch) ? fact?.Held : null;
    }

    // SPEC 10.1, 8.3.3: the selected candidate's Unknown judgments are its obligations, so a refusal its trial held is settled now: the
    // node the call rests on (its record's), or null when nothing was held or the selection is itself inside another selection's
    // evaluation, which holds it again for its own (Refusal.Settle).
    private Koto? SettleSelected(Refusal? held) => held is not null && held.Settle() ? held.Use : null;

    // The candidate evaluation's take of its trial's clause fact (ClauseFailure, G352; G354 (2)), under the consumer rule.
    private ClauseFact? TakeTrialClause(Koto use)
    {
        var fact = this.trialClause;
        this.trialClause = null;
        return this.OwnFrame(use, fact?.Epoch) ? fact : null;
    }

    // The consumer rule of a carried fact (design-r2 Amendment 5, r2-6): true when no fact is present (a normal state) or its stamp is the
    // innermost open frame's; a present foreign fact is a broken contract, failing its use (InternalInvariant_Kd).
    private bool OwnFrame(Koto use, long? epoch)
    {
        if (epoch is null || epoch == this.frameEpoch)
        {
            return true;
        }

        this.Record(use, BindingRequirement.Internal, []);
        return false;
    }

    // The U fact the answer of the proof scope in progress rests on (EndProof, a cache entry).
    private CallableUnknown? ProofFact(ConstraintProof proof) => proof == ConstraintProof.Unknown ? this.ScopeReads.Unknown : null;

    // The clause fact the proof scope in progress holds at its answer (G351a), read before its end by the judgment that keeps it: a
    // candidate trial (SlotSolution.Prove), a Type's formation and its memo (FormedPart; G354 (2)).
    private ClauseFact? ProofClause(ConstraintProof proof) => this.ScopeReads.Clause is { } kept && kept.Outcome == proof ? kept : null;

    // A read of an answer joins the proof in progress with what it rests on: an Unknown's limit and U fact, an Error's cause.
    private ConstraintProof ReadVerdict(ConstraintProof proof, ICheckCause? cause, CallableUnknown? fact)
    {
        if (proof == ConstraintProof.Unknown)
        {
            ref var reads = ref this.ScopeReads;
            reads.Limit = LimitAlone(reads.Limit) ?? cause ?? reads.Limit; // A disjunction's: what a limit could still prove rests on it.
            reads.Unknown ??= fact;
        }
        else if (proof == ConstraintProof.Error)
        {
            this.ScopeReads.Error ??= cause;
        }

        return proof;
    }

    // A part's own first proof limit inside the proof in progress: a kept formation's (W6; ContractSolver's Not replayed: the kept
    // rows' look-up, FirstRows, and an identity table's build, ClassesOf); a conjunction's independent part takes its own by JoinPart.
    // The proof's earlier limit is set aside for the part (SetAsideLimit, which returns it) and joined after it (TakeOwnLimit, which
    // returns the part's own), so the proof ends with the limit the part's own writes would leave; the table keeps the formation's, and
    // each read of it joins it (ScopeReads.Limit ??= it).
    private ICheckCause? SetAsideLimit()
    {
        var outer = this.ScopeReads.Limit;
        this.ScopeReads.Limit = null;
        return outer;
    }

    private ICheckCause? TakeOwnLimit(ICheckCause? outer)
    {
        var own = this.ScopeReads.Limit;
        this.ScopeReads.Limit = outer ?? own;
        return own;
    }

    // SPEC 8.6.3, 8.3.3 Limits, 23.1.2: a part of a conjunction whose parts are independent requirements (the clauses of a list, the operands of `and`, a
    // call's step five, a path's definition and condition, a comparison's parts, a conformance's, an ancestor's verification included, and those of one implementation: its conditions, contract and Constraints), folded into `verdict`. The slot is
    // clear before each part, so the limit after it is its own, and `rests` keeps what the whole's Unknown rests on: the first Unknown part's
    // of the highest rank (RestRank), whatever the order of the parts, with a limit beside a part that is Unknown by itself. The conjunction's end makes it its proof's limit again.
    private ConstraintProof JoinPart(ConstraintProof verdict, ConstraintProof part, ref (int Rank, ICheckCause? Limit) rests)
    {
        var limit = this.SetAsideLimit();
        if (part == ConstraintProof.Unknown)
        {
            var own = (Rank: this.RestRank(limit), Limit: limit);
            (rests, var beside) = own.Rank > rests.Rank ? (own, rests) : (rests, own);
            rests.Limit ??= beside is { Rank: > 1, Limit: { } other } ? LimitAlone(other) is null ? other : new UnknownBesideLimit(other) : null;
        }

        return CombineProof(verdict, part, true);
    }

    // The rank of an Unknown part by what it rests on: a failed input whose Language record stands, 1; what a capability work read without a cause, 2, since another work's Unknown may
    // come from a limit and gets its cause behind the verdicts alone (SettleCauses); a reached limit, 3; and 4 for a part that fails by
    // itself, which keeps its record beside them, as a refutation does (SPEC 8.3.3: `P and Q`, `P` on a limit and `Q` Unknown independently of it, is unproven). A limit is every other cause: a refusal
    // or a site, whose records come later (ICheckCause), and a premise failure whose use has no Language record: none yet, a limit's, or
    // one at another node (a condition on a name that binds nothing).
    private int RestRank(ICheckCause? limit)
        => limit is null && this.capabilityConsumer is not null ? 2 : LimitAlone(limit) is null ? 4
            : limit is PremiseFailure { Use: var use } && this.SlotProblem(use) >= 0 && !this.RestsOnLimit(use) ? 1 : 3;

    // SPEC 8.3.3 Limits, 23.1.2: a judgment fails on a limit outside the channel's one slot (an ancestor conformance's own, read
    // inside its refinement's scope (JoinPart), where that scope is a judgment's own verdict scope: FailAncestorLimit,
    // OwnVerdictScope): its refusal is settled, as JoinOrSettle settles one where an answer is no longer combined (nothing combines the
    // refinement's answer and no selection holds it, and the ancestor's judgment is combined into no answer but its readers'), and its
    // site is needed, as TakeFailedCause rests the cause it hands a check; no node rests on it, so the enclosing judgment's own records
    // stay independent.
    private void FailOnLimit(ICheckCause limit)
    {
        if (limit is Refusal refusal)
        {
            refusal.Settle();
        }

        limit.Rest();
    }

    // R7-C3 (F's C2 ruling 255; AGENTS Diagnostics, SPEC 23.1.2): the declaration's record a judgment of `subject is contract` rests on
    // when it is a named unproven input of the view (NameUnprovenInput), as written or identical in the view: the proof reads that failed
    // input directly. The declaration's own checks (its frame) are the input's sites, never its readers; nothing else rests.
    private PremiseFailure? UnprovenInputRead(BoundType subject, BindingSymbol contract, BindingScope scope)
    {
        if (this.premiseFailures == 0)
        {
            return null; // Nothing failed (the Failed state's census).
        }

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (current.Constraints is not { FailedPremise: { } failure, UnprovenInputs: { Count: > 0 } inputs } || this.ChecksOwnSite(current.Owner))
            {
                continue;
            }

            foreach (var (named, namedContract) in inputs)
            {
                if (ReferenceEquals(namedContract, contract) && (ReferenceEquals(named, subject) || this.IdentityProven(subject, named, scope, out _)))
                {
                    return failure;
                }
            }
        }

        return null;
    }

    // SPEC 8.3.3 (Limits), 23.1.1 (DECISIONS BU-22's L): an analysis a judgment needs reached an implementation limit (`limit`, a
    // failure whose record's category is Resource), so its negative answer is a resource failure, never Unknown or Refuted. The
    // limit is the declaration's that reaches it, the declaration whose premise closure the request extends (`scope`'s published
    // Declaration: a block, a loop body, a match arm or a Closure inside a definition is the definition's, a conformance path's is its
    // conditional conformance's or else its Type's; for a Type's height inside a capability work, the refused formation's site's scope,
    // RefuseHeight), and is reported once (SPEC 8.3.3): its record
    // is at the first refused request's site in the run, the running site (runningSite: the use; the owner's O-321 (b)), else
    // the declaration; a record at the declaration itself (no frame open, or the declaration's own) keeps its context (RefusedAt, either
    // limit), and a later request of the run, in any of the declaration's bodies, rests on that record (Refusal.Reach), so no refusal is
    // without a node. Inside a proof the answer joins it
    // as a limit whose Use is that node: an Unknown resting on it is Error wherever it is read again (a capability result, a
    // memo, a source state), and the node is failed where such an answer is no longer combined (EndProof) or where an ancestor
    // conformance's own judgment fails on it inside its refinement's verdict scope (FailOnLimit, OwnVerdictScope), so the record exists
    // whoever reads the Error and a check failing on it derives from the record; a judgment other evidence proves stands and
    // nothing is recorded, and neither is anything inside a source-state publication, whose rounds are one proof scope. Outside
    // every proof the node's own check reads the answer as a decision, so the node is failed at once. A candidate trial's settle is
    // held for its selection (Refusal.Settle): only the selected candidate's Unknown judgments are obligations (SPEC 10.1). All of it
    // while the pass produces its failures (producing): a query after the pass (a lint, MIR, emission, the editor) fails no node, so
    // its request answers Unknown, as without the analysis (PLAN G651 U2 gives the after-run queries their outcome). Returns the
    // record's node (Refusal.Use) once the run has recorded it (settled here or earlier: Refusal.Recorded), which a check failing on
    // the refused reading rests on (rule W, RecordTypeMismatch); null while it is held (a candidate trial's, a proof's limit: no node
    // state rests on a refusal that may be dropped, G1406-16 C4) and after the pass. Its callers are ReadIdentityLimit, ExpandScopeContractPremises (a scope
    // past PremiseLimit, which then records it whatever the proof or the trial answers), TypeHeightLimit, ProveWays (a proof past ProofLimit)
    // and ContractTypeCore's closed read past PremiseClosureLimit (ReadIdentityLimit's third exception) alone (ArchitectureRulesTest).
    private Koto? RefuseProof(BindingScope scope, BindingRequirement limit)
    {
        if (!this.producing)
        {
            return null;
        }

        var owner = scope.Declaration;

        // The declaration's refusal, its row of the kept family NodeColumns.Refusals (DECISIONS BU-220), read and written here alone:
        // one cause a declaration and limit (the premise closure's, a Type's height: R7-C6 a), so an answer computed again rests on the
        // same cause (the capability engine's fixpoint compares causes by reference) and its requests share one record. A Refusal holds
        // no pass state but the run its record's node is for (Reach), so it is kept across passes, as the capability works are: a
        // refused declaration allocates it once and a warm pass reuses it (RP8's warm bytes). The library holds no row (no library node
        // is a site or an owner).
        ref var row = ref HirTables.Of(owner).Families.Refusals.Ref(owner.SyntaxId);
        var refusal = (row ??= new(this, limit)).Of(limit);
        refusal.Reach(this.runningSite.Node ?? owner);
        if (this.Combined)
        {
            this.ReadVerdict(ConstraintProof.Unknown, refusal, null);
        }
        else
        {
            refusal.Settle();
        }

        return refusal.Recorded ? refusal.Use : null;
    }

    // The node of the run's recorded refusal of `limit` that RefuseProof reaches for `scope` (its row, read here too), else null: the record
    // an after-pass answer resting on a refusal read in the pass requires (CallableUseAnswer), and the record a held agreement's limited
    // answer rests on (HeldAgreementAnswer; O-639 (e) A4-2, DECISIONS R7-M275). The library holds no row.
    private Koto? RecordedRefusal(BindingScope scope, BindingRequirement limit)
        => RefusalOf(scope, limit) is { Recorded: true } refusal ? refusal.Use : null;

    // SPEC 8.3.3 Limits, 23.1.1, 23.1.2 (O-639 (e) OE-200, OE-203): whether a declaration's failure is its own limit refusal's record
    // (its row, read here too; AnalysisLimit or TypeHeightLimit), recorded at the declaration itself (RefuseProof with no frame open, or
    // the declaration's own: a requirement's own judge, KeyRefused, a check outside every use, the declaration's own judgment). That
    // record is the limit's one report, never the declaration's failure: the declaration keeps its context (InvalidDeclarationCause), a
    // judgment reading the cut analysis refuses on its own reading and rests on the record (ReadIdentityLimit, Reach), and the
    // declaration's other judgments stand (as its premise closure's limit, KeepsPremiseErrorContext). The library holds no row.
    private bool RefusedAt(Koto declaration)
        => HirTables.Of(declaration).Families.Refusals.Get(declaration.SyntaxId)?.RecordedAt(declaration, this.RecordedFailure(declaration)) == true;

    private void ClearProofScopes()
    {
        this.trialRefusal = null;
        this.failedCause = null;
        this.judgedPart = null; // A faulted Bind leaves no check marked for the next one.
        Array.Clear(this.proofScopes);
        this.failedUnknown = null;
        this.trialUnknown = null;
        this.failedClause = null;
        this.trialClause = null;
        this.trialPending = null;
        this.trialChecked = null;
        this.frameEpoch = 0;
        this.proofNesting = 0;
        this.proofSite = null;
    }

    // SPEC 23.1.2: the Use of the cause that the Error a check just consumed rests on, and the U fact a settled Unknown left (no fact is a
    // normal state); a limit a failing check needs is published by Binding.Check.
    private (Koto? Use, CallableUnknown? Fact) TakeFailedCause()
    {
        var fact = this.failedUnknown;
        this.failedUnknown = null;
        if (this.failedCause is not { } cause)
        {
            return (null, fact);
        }

        this.failedCause = null;
        cause.Rest();
        return (cause.Use, fact);
    }

    // SPEC 3.5, 8.3.3 Limits, 23.1.2 (BU-134's dependents rule, as BU-103's Error rule for an acquisition; R7-C6 a, F's C8 rulings 7 and
    // 9): whether a judgment at `site` that read a verdict other than Proven rests on a limit's record: an Error whose cause (the
    // channel's failedCause) is a located limit's site (ComponentSite) or a node a limit's record failed. Then the judgment adds no record of its own: the refused site keeps its
    // record, and another site is its dependent (CompleteDependent). Any other verdict is the judgment's own failure, which its reader
    // records. The one place for every reader that fails on such a verdict where the answer is no longer combined (EndProof leaves its
    // cause in the channel): an acquisition's, `@copy`'s or a fill's Copy, a wrap's integer proofs, and a validation pass's proof at a use
    // (RequireConstraint: a conformance's verification, a Constraint use's clause).
    private bool ProofRestsOnLimit(Koto site, ConstraintProof proof)
    {
        if (proof != ConstraintProof.Error || this.failedCause is not { Use: { } cause } read || !(read is ComponentSite || this.LimitRecord(cause)))
        {
            return false;
        }

        this.TakeFailedCause();
        if (!ReferenceEquals(cause, site))
        {
            this.CompleteDependent(site, cause);
        }

        return true;
    }

    // SPEC 15.6.1 (design-r2 Amendment 4): a Callable proof that is Unknown only in the Origin part of its whole-contract comparison, with
    // the proposition it judged (its record's Constraint fact, R7-E4 E4e) and that comparison's failure. `Clause`: each
    // clause list hands on a copy stamped with its clause (JudgeClause), so the outermost list's is the last. Diagnostic payload only.
    internal sealed class CallableUnknown(BoundConstraint proposition, ComparisonFailure failure)
    {
        internal BoundConstraint Proposition { get; } = proposition;

        internal ComparisonFailure Failure { get; } = failure;

        internal IsKoto? Clause { get; init; }

        // Whether the comparison is the located limit (ComparedRegionLimit), recorded as Unsupported_Kd, never as an unproven Constraint.
        internal bool OnLimit => this.Failure.Kind == ComparisonFailureKind.Limit;

        // The epoch of the innermost open frame it is read in (design-r2 Amendment 5).
        internal long Epoch { get; set; }
    }

    // A clause of a clause list with its outcome (JudgeClause): Refuted, Unknown (on a limit when `Limit`), Error, or Proven, which no list
    // keeps; the Constraint as proven, none for a clause that did not bind. Diagnostic payload only (G351a).
    internal readonly record struct ClauseFact(IsKoto Clause, BoundConstraint? Constraint, ConstraintProof Outcome, bool Limit)
    {
        // The epoch of the innermost open frame it is read in (design-r2 Amendment 5).
        internal long Epoch { get; init; }

        // A Refuted clause's R fact (ProofReads.Conformance), none for any other clause (PLAN G1386).
        internal BoundConformance? Conformance { get; init; }

        // G944 (SPEC 8.15.2, 23.1.2): a step five judged per Semantics case (CheckCaseConstraints), the cases of Cases(call), bit i for case
        // i, in which this clause has this rank (the cases whose own clause fact it is); 0 for a judgment made once for every case.
        internal ulong Cases { get; init; }

        // The clause's index in its clause list: the visit order by which a judgment per Semantics case names the first
        // clause at the highest rank among its cases' facts (CheckCaseConstraints; G944).
        internal int Order { get; init; }

        // Whether it is Unknown on a located limit alone: its comparison's (CallableUnknown.OnLimit), or that of a Semantics case with premises of
        // its own (CheckCaseConstraints). It explains a list, and the cases of a call, only where no other fact is Unknown on its own (SPEC 8.3.3
        // Limits).
        internal bool Compared { get; init; }

        // R > U > L > E, the conjunction's order (JoinPart, CombineProof, DECISIONS R7-M286), a comparison's limit the last of the L: an Error
        // clause decides a list only beside Proven ones; a Proven clause has none.
        internal int Rank => this.Outcome switch
        {
            ConstraintProof.Refuted => 5,
            ConstraintProof.Unknown => this.Limit ? 3 : this.Compared ? 2 : 4,
            ConstraintProof.Error => 1,
            _ => 0,
        };
    }

    // What a proof scope read, of which it keeps what its own answer rests on (EndProof): the first limit (L, an Unknown resting on a
    // located Unsupported_Kd, on a refusal's Resource record, on a consulted failed premise's record or on a part's failed input
    // (a rested projection or a Language rest's entry: ProveProposition, IdentityPremiseErrorRead, HeldSide, the capability judge's
    // abstract arm): R7-C3, F's C2 ruling 276's
    // exit order, so valid facts that prove or refute decide first) and the first Error cause (DECISIONS BU-22, N3-1); the U fact, the first Callable comparison failure an
    // Unknown rests on (design-r2 Amendment 4); the clause fact, the clause a clause list's combined verdict rests on, handed one step
    // outward (G351a); the first Origin not proven `static` an Owned answer rests on, kept only when the answer is not Proven
    // (R4-M161, r2-1b; CapabilityWork.Origin); and the R fact, the conformance a Refuted Contract answer selected (ResolveConformance
    // writes it first in its own scope), kept only when the answer is Refuted and taken per clause into its clause fact (JudgeClause;
    // PLAN G1386). All but the causes are diagnostic payload only.
    private struct ProofReads
    {
        internal ICheckCause? Limit;
        internal ICheckCause? Error;
        internal CallableUnknown? Unknown;
        internal ClauseFact? Clause;
        internal BoundOrigin? Origin;
        internal BoundConformance? Conformance;
    }

    // What a proof that read a refused analysis rests on (RefuseProof): a declaration's limit and the node it is recorded at, failed
    // where an answer resting on it is no longer combined within the pass (Settle; an equal record is the one kept); its declaration's
    // row of NodeColumns.Refusals.
    internal sealed class Refusal(Binding binding, BindingRequirement limit) : ICheckCause
    {
        private ulong recorded; // The run (Binding.storageVersion) whose record Use holds, 0 before the first.
        private Refusal? other; // The declaration's refusal of another limit (Of), in the same row.

        // The record's node: the latest refused request's site until the run records the limit (Settle), then the recorded node,
        // on which every later request of the declaration in the run rests (SPEC 8.3.3: reported once). Set by Reach before any read.
        public Koto Use { get; private set; } = null!;

        // Whether the run recorded the limit at Use (Settle), so a node may rest on it (RefuseProof's answer).
        internal bool Recorded => this.recorded == binding.storageVersion;

        public void Rest()
        {
        }

        // The declaration's refusal of `reached`: each limit a declaration reaches is its own record (SPEC 23.1.2: independent). Its one
        // `other` slot covers exactly the two limits RefuseProof serves (AnalysisLimit, TypeHeightLimit); a third limit needs a
        // slot of its own (F's C8 ruling 29, note).
        internal Refusal Of(BindingRequirement reached) => reached == limit ? this : (this.other ??= new(binding, reached));

        // Whether the run recorded the refusal of `reached` at `node` itself (RefusedAt's read; Of's slot is not made).
        internal bool RecordedAt(Koto node, BindingRequirement reached)
            => reached == limit ? this.Recorded && ReferenceEquals(this.Use, node) : this.other?.RecordedAt(node, reached) == true;

        // A request of the declaration refused at `site` (RefuseProof).
        internal void Reach(Koto site)
        {
            if (this.recorded != binding.storageVersion)
            {
                this.Use = site;
            }
        }

        // Whether the node was failed: never after the pass; inside a selection's candidate evaluation it is held for the selection
        // (trialRefusal, under the innermost open frame), which settles its selected candidate's (SettleSelected).
        internal bool Settle()
        {
            if (!binding.producing)
            {
                return false;
            }

            if (binding.candidateTrials != 0)
            {
                binding.trialRefusal ??= (this, binding.frameEpoch);
                return false;
            }

            this.Record();
            return true;
        }

        // The record at Use, whatever the proof in progress answers and whichever candidate is selected (a cut list's, ExpandScopeContractPremises).
        internal void Record()
        {
            binding.RecordNumbered(this.Use, limit, []); // Beside another bound's analysis limit at the node (its Reason fact).
            this.recorded = binding.storageVersion;
        }
    }

    // SPEC 8.3.3 Limits (PLAN G1930): what the Unknown of a conjunction rests on that holds both an operand Unknown by itself and one that rests on `limit`: an
    // unproven requirement (LimitAlone), whose denial the limit could still prove, so `not` reads the limit again (ProveProposition).
    private sealed class UnknownBesideLimit(ICheckCause limit) : ICheckCause
    {
        public Koto Use => limit.Use;

        internal ICheckCause Limit => limit;

        public void Rest()
        {
        }
    }
}
