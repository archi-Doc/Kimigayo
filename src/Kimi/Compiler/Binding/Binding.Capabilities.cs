// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

public sealed partial class Binding
{
    private readonly Dictionary<(BoundConstraint Proposition, BindingScope Scope, bool Derivation, BorrowPattern Slot), CapabilityWork> capabilityNodes = new();

    private readonly HashSet<(CapabilityWork Source, CapabilityWork Consumer)> capabilityEdges = new();
    private readonly Queue<CapabilityWork> capabilityQueue = new();
    private readonly List<CapabilityWork> dependentCapabilities = []; // The works whose answer depends on an open obligation (Depends).
    private readonly List<CapabilityWork> capabilityEvaluated = []; // The outermost request's evaluations: the coinductive step's candidates.
    private readonly Queue<CapabilityWork> assumptionQueue = new();
    private bool assuming; // The coinductive step is evaluating (AssumeResidual).
    private bool assumptionVoid; // It read a work never evaluated.
    private int assumptionDepth; // ObligationDepth when its evaluation began: an assumption is not read through a newer obligation.
    private int assumedReads; // The assumptions read in the running coinductive step (ProvisionalReads' temporary carrier; removal: R7-C2e2 e2-5b).
    private CapabilityWork? capabilityConsumer;
    private bool capabilitiesReady;
    private BindingMode capabilityMode;
    private int capabilityEpoch; // The capability results' lifecycle: ClearCapabilityResults ends each epoch.

    /// <summary>Gets the capability evaluations (both steps) run in this compilation, which the scaling rows read.</summary>
    internal int CapabilityEvaluationWork { get; private set; }

    /// <summary>Gets the coinductive steps (AssumeResidual with a residual) run in this compilation, which the scaling rows read.</summary>
    internal int CoinductiveStepWork { get; private set; }

    /// <summary>Queries compiler-intrinsic Copy for a complete Type under lexical Constraints.</summary>
    /// <param name="type">The complete Type.</param>
    /// <param name="context">The use site providing assumptions.</param>
    /// <returns>The proof result, without choosing any acquisition operation.</returns>
    public ConstraintProof ProveCopy(BoundType type, Koto context) => this.ProveCopy(type, this.ConstraintScope(EvaluatedAt(context)), context);

    /// <summary>Queries the recursive Owned guarantee, independently of heap/global borrow restrictions.</summary>
    /// <param name="type">The complete Type.</param>
    /// <param name="context">The use site providing assumptions.</param>
    /// <returns>The proof result; unresolved Origins remain Unknown.</returns>
    public ConstraintProof ProveOwned(BoundType type, Koto context) => this.ProveOwned(type, context, out _);

    /// <summary>Queries compiler-intrinsic PrimitiveInteger (SPEC 8.7.4) under lexical Constraints. Its reader, WrappingIntegerTest,
    /// observes through it that a wrapping integer Type satisfies no PrimitiveInteger (SPEC 3.1.1); no program of that class reaches
    /// the Contract with one.</summary>
    /// <param name="type">The complete Type.</param>
    /// <param name="context">The use site providing assumptions.</param>
    /// <returns>The proof result; a proven Type is an owner integer scalar in every instance.</returns>
    public ConstraintProof ProvePrimitiveInteger(BoundType type, Koto context)
        => this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, type, contract: this.Library.PrimitiveInteger)), this.ConstraintScope(context), context);

    /// <summary>Queries complete owner Core evidence without inspecting stored fields.</summary>
    /// <param name="type">The normalized complete Type.</param>
    /// <param name="context">The use site providing assumptions.</param>
    /// <returns>The four-valued Sealed proof.</returns>
    public ConstraintProof ProveSealed(BoundType type, Koto context) => this.ProveSealed(type, this.ConstraintScope(context), context);

    // The Copy, Owned and Sealed queries under a scope's premises, such as a definition's effect premises (EffectPremises), from `site`
    // (QuerySite): during the pass a judgment's query runs in its caller's consultation frame, or in a site frame at its node where none
    // is open (BeginProof), so what its proof forms past the height limit is refused at that site (Binding.TypeHeight). MIR's query is
    // QuerySite.AfterPass: after the pass a capability work's evaluation is the innermost after-run owner of a height refusal in it
    // (OpenCapabilityOwner; PLAN G651 U2b, C8 ruling 30), which fails no node: the work answers Unknown with no record, as the round
    // bound's (R7-M38; a lint's, MIR's or the editor's question is no judgment); a formation opened inside it owns its own refusal, which
    // its readers outside the work answer to their own owners, and the instance collector's own formations keep R7-T1's answer.
    internal ConstraintProof ProveCopy(BoundType type, BindingScope scope, QuerySite site) => this.ProveIntrinsic(type, this.Library.Copy, scope, site);

    internal ConstraintProof ProveOwned(BoundType type, BindingScope scope, QuerySite site) => this.ProveIntrinsic(type, this.Library.Owned, scope, site);

    internal ConstraintProof ProveSealed(BoundType type, BindingScope scope, QuerySite site) => this.RequestCapability(type, this.Library.Sealed, scope, site);

    // SPEC 3.5.2, 8.7.2, 8.7.3: what a set of outer Semantics, other than owner alone, states of an intrinsic capability of a layer
    // whatever its target: a shared or raw layer Copies and an exclusive or object layer does not; a Sealed or ObjectPayload Type has
    // an owner case. DECISIONS BU-240 (temporary, removed with (R)): read by the case set of a binding that forms no Type alone
    // (SplitCases); a formed pair layer is judged over its admitted cases by the engine (the owner's O-417 (a)), which gives these
    // verdicts case by case.
    private static ConstraintProof LayerEvidence(IntrinsicKind intrinsic, SemanticsMask mask)
    {
        const SemanticsMask copy = SemanticsMask.Ref | SemanticsMask.ObjRef | SemanticsMask.Raw;
        const SemanticsMask nonCopy = SemanticsMask.Uniq | SemanticsMask.ObjUniq | SemanticsMask.Object;
        return intrinsic switch
        {
            IntrinsicKind.Copy => (mask & ~copy) == 0 ? ConstraintProof.Proven : (mask & ~nonCopy) == 0 ? ConstraintProof.Refuted : ConstraintProof.Unknown,
            IntrinsicKind.Sealed or IntrinsicKind.ObjectPayload when (mask & SemanticsMask.Owner) == 0 => ConstraintProof.Refuted,
            _ => ConstraintProof.Unknown,
        };
    }

    // Whether a declaration (an atom's Declaration, or a Type parameter's declaration) is inherited by `function`, nested in `body`: it is
    // outside the function and is no Container that the function is a member of below the body.
    private static bool Inherited(Koto declaration, FunctionKoto function, Koto body)
        => !IsWithin(declaration, function) && !(IsWithin(function, declaration) && !IsWithin(body, declaration));

    // The body a declaration is nested in: its nearest enclosing function or accessor, the execution scope's generated function for a root
    // function (which lies there with the top-level bindings, SPEC 6.1.1); null outside every body (a Container's member).
    private static Koto? EnclosingBody(Koto declaration)
    {
        for (var current = declaration.Parent; current is not null; current = current.Parent)
        {
            if (current is FunctionKoto or PropertyAccessorKoto)
            {
                return current;
            }
        }

        return null;
    }

    // SPEC 8.15.2, 8.14: the verdict of a family judged once over its cases (an adaptation family's members, a pair layer's admitted cases,
    // SymbolicCapability): the verdict common to every case so far, else Unknown, as cases that differ decide nothing (Unknown Copy is
    // never Non-Copy); null before the first case.
    private static ConstraintProof CommonVerdict(ConstraintProof? common, ConstraintProof next)
        => common is null || common == next ? next : ConstraintProof.Unknown;

    // SPEC 15.2.3, 15.3.4 (DECISIONS BU-73): a callable's call signature as an Owned part, with the binder of its own per-call Origins: a
    // Function Type that quantifies an input is its own, under its binder (BoundType.Binder), at every instance; a Closure's is its value's (ClosureSignature), under its literal,
    // which every Closure Type names (ClosureType); a Function Item's, for a function nested in a body, root functions included
    // (EnclosingBody), is what it inherits (InheritedEnvironment), read from its declaration, and none for any other function, whose bound
    // arguments are its whole dependence.
    // A signature is unreadable, none, where its header did not bind (an Item's function, the Type FormClosure starts with).
    private (BoundType? Signature, Koto Binder)? CallSignature(BoundType type)
    {
        if (type.Kind == BoundTypeKind.Function)
        {
            return type.Binder is { } binder ? (type, binder) : null;
        }

        if (type.Kind is not (BoundTypeKind.Closure or BoundTypeKind.FunctionItem))
        {
            return null;
        }

        if (type.Symbol?.Declaration is not FunctionKoto definition)
        {
            throw new InvalidOperationException($"Callable Type `{type}` names no function (InternalInvariant; BU-73).");
        }

        if (type.Kind == BoundTypeKind.FunctionItem)
        {
            return EnclosingBody(definition) is { } body ? (this.InheritedEnvironment(definition, body), definition) : null;
        }

        return (this.ClosureSignature(type), definition);
    }

    private bool TryLeafCapability(BoundType type, IntrinsicKind kind, out ConstraintProof result)
    {
        result = ConstraintProof.Unknown;
        if (kind == IntrinsicKind.PrimitiveInteger)
        {
            // SPEC 8.7.4: exactly the twelve owner integer Cores; a symbolic Type is decided by its premises.
            if (type.IsAbstract)
            {
                return false;
            }

            result = type.Kind == BoundTypeKind.Primitive && type.Semantics == SemanticsKind.Owner && type.IsInteger ? ConstraintProof.Proven : ConstraintProof.Refuted;
            return true;
        }

        if (kind == IntrinsicKind.ObjectPayload)
        {
            if (type.Symbol?.Declaration is { } declaration && this.InvalidDeclarationCause(declaration) is not null)
            {
                result = ConstraintProof.Error;
                return true;
            }

            // SPEC 8.7.3: symbolic targets, a Contract's Self among them, are decided by their premises.
            if (type.IsAbstract)
            {
                return false;
            }

            // The judgment is shallow: outer owner Semantics, a Core other than Never, and no inherited opt-out.
            result = type.Semantics != SemanticsKind.Owner || ReferenceEquals(type, BoundType.Never) || this.ObjectPayloadOptOut(type.Symbol) is not null
                ? ConstraintProof.Refuted : ConstraintProof.Proven;
            return true;
        }

        if (kind == IntrinsicKind.Sealed)
        {
            if (type.Symbol?.Declaration is { } declaration && this.InvalidDeclarationCause(declaration) is not null)
            {
                result = ConstraintProof.Error;
                return true;
            }

            if (type.IsAbstract)
            {
                return false;
            }

            result = type.Semantics != SemanticsKind.Owner || ReferenceEquals(type, BoundType.Never) ||
                (type.Symbol?.Declaration is StructKoto structure && (structure.Modifier & ModifierKind.Open) != 0)
                ? ConstraintProof.Refuted : ConstraintProof.Proven;
            return true;
        }

        if (type.Kind is BoundTypeKind.Array or BoundTypeKind.Dictionary && kind == IntrinsicKind.Copy)
        {
            result = ConstraintProof.Refuted; // SPEC 4.5: Array is Non-Copy for every element Type.
            return true;
        }

        if (type.Semantics == SemanticsKind.Owner && type.Symbol?.LibraryDeclaration is KimiDeclarationId.FixedBuffer or KimiDeclarationId.WriteWindow or KimiDeclarationId.Utf8Writer)
        {
            result = ConstraintProof.Refuted; // Verified raw storage retains an exclusive external dependency.
            return true;
        }

        if (type.Kind == BoundTypeKind.Slice && kind == IntrinsicKind.Copy)
        {
            result = ConstraintProof.Proven;
            return true;
        }

        if (type.Kind == BoundTypeKind.FunctionItem && kind == IntrinsicKind.Copy)
        {
            // SPEC 7.7.4: an Item stores nothing, so it is Copy; it is Owned when its bound arguments and its call signature are, which
            // the structural proof decides (CallSignature).
            result = ConstraintProof.Proven;
            return true;
        }

        if (type.Kind == BoundTypeKind.Primitive || (type.Kind == BoundTypeKind.Function && kind == IntrinsicKind.Copy))
        {
            result = kind == IntrinsicKind.Owned || (type.Kind == BoundTypeKind.Primitive && type.Name != "string") ? ConstraintProof.Proven : ConstraintProof.Refuted;
            return true;
        }

        if (type.Kind == BoundTypeKind.Semantics && kind == IntrinsicKind.Copy)
        {
            result = type.Semantics is SemanticsKind.Ref or SemanticsKind.ObjRef or SemanticsKind.Raw ? ConstraintProof.Proven : ConstraintProof.Refuted;
            return true;
        }

        if (kind == IntrinsicKind.Copy && this.capabilityMode == BindingMode.Final && type.Kind != BoundTypeKind.SemanticsAdaptation && !type.IsAbstract &&
            type.Symbol?.Declaration is DeclarationContainerKoto container && !(this.copyByType.TryGetValue(container, out var copies) && copies.Count != 0))
        {
            // SPEC 3.5.2 "only by opt-in": a struct or enum without a Copy declaration is not Copy, decided from the declaration alone, also
            // while the headers are bound (G1220-1 O2). A Final pass registers every Copy declaration before its headers (BindConstraints);
            // a Provisional one can leave a clause pending, so NominalCopy answers Unknown there.
            result = ConstraintProof.Refuted;
            return true;
        }

        return false;
    }

    private void ResetCapabilities(BindingMode mode)
    {
        this.capabilitiesReady = false;
        this.capabilityMode = mode;
        this.readings.Clear();
        this.ClearClosure();
        this.ResetIdentityClasses();
        this.ClearNeededSites();
        this.ClearProofScopes();
        this.ClearCapabilityResults();
    }

    private void ClearCapabilityResults()
    {
        // Its followers, component summaries (ComponentSummary.Epoch) and inferred bindings' kept evidence answers (AssociatedBinding.Evidence):
        // an answer formed over these results ends with them.
        this.capabilityEpoch++;
        this.capabilityQueue.Clear();
        this.capabilityEdges.Clear();
        this.dependentCapabilities.Clear();
        this.capabilityEvaluated.Clear();
        this.assumptionQueue.Clear();
        this.assuming = false;
        this.capabilityConsumer = null;
        foreach (var work in this.capabilityNodes.Values)
        {
            work.Reset();
        }
    }

    // R7-C3 (C7): a capability work is keyed by the subject its judge judged (CapabilityKey): the proposition in its form in the view
    // (ProveProposition's normalization, J1), its subject read as its class's Member (RequestCapability). A reader of the work the judge
    // formed for a proposition it asked reads that key, never the proposition as written (rv.tp3-u: an anonymous function's header
    // under `U is W` forms the erasure subject). `slot` is the request's (CapabilityKey).
    private (BoundConstraint Proposition, BindingScope Scope, bool Derivation, BorrowPattern Slot) JudgedCapabilityKey(BoundConstraint asked, BindingScope scope, BorrowPattern slot)
    {
        var judged = this.NormalizeProofConstraint(asked, scope, out _);
        return this.CapabilityKey(this.MemberOf(judged.Subject!, scope, out _, out _), judged.Contract!, scope, derivation: false, slot);
    }

    // The one key of capability works: the judged subject (its class's Member) and the intrinsic Contract in the view, and `slot`, the
    // Condition of the slot the subject's own Origin stands at (SPEC 8.1.2, 8.15.2): for Owned, a pair layer's borrow case judged by
    // SymbolicCapability, whose Origin is Owned where its value is `static` in the cases that have the slot; None, every case, otherwise. The
    // same Type at another slot is another question.
    private (BoundConstraint Proposition, BindingScope Scope, bool Derivation, BorrowPattern Slot) CapabilityKey(BoundType member, BindingSymbol intrinsic, BindingScope scope, bool derivation, BorrowPattern slot)
        => (this.InternConstraint(new(ConstraintKind.Contract, member, contract: intrinsic)), scope, derivation, slot);

    // The proof of an intrinsic Contract's proposition over a Type under a scope's premises (ProveCopy, ProveOwned).
    private ConstraintProof ProveIntrinsic(BoundType type, BindingSymbol contract, BindingScope scope, QuerySite site)
        => this.ProveConstraint(this.Proposition(type, contract), scope, site);

    // A capability request from `site` (QuerySite; PLAN G651 a1): the outermost request drains the engine (a judgment's, or a
    // proposition's atom inside its proof, JudgeConstraintAtom: QuerySite.Nested), a request inside a work's evaluation is the work's
    // read (QuerySite.Nested). `slot` is the slot the subject stands at (CapabilityKey).
    private ConstraintProof RequestCapability(BoundType type, BindingSymbol intrinsic, BindingScope scope, QuerySite site, bool derivation = false, BorrowPattern slot = default)
    {
        var contexts = this.OperandContexts(type);
        if (contexts.Unresolved)
        {
            return contexts.Invalid ? ConstraintProof.Error : ConstraintProof.Unknown;
        }

        type = this.MemberOf(type, scope, out _, out _); // R7-C2c2 c2-4 (design R1.1): the capability judge's subject is its class's Member

        if (!this.capabilitiesReady)
        {
            if (this.running && !derivation && this.TryLeafCapability(type, intrinsic.Intrinsic, out var concrete))
            {
                return this.WithClassPremises(concrete, type, intrinsic, scope);
            }

            if (this.inferringHeader && !derivation)
            {
                this.DemandContainedHeaders(type, intrinsic.Intrinsic, scope); // SPEC 11.6: a fact about a Type containing the Property
            }

            return ConstraintProof.Unknown;
        }

        if (!derivation && this.TryLeafCapability(type, intrinsic.Intrinsic, out var leaf))
        {
            return this.WithClassPremises(leaf, type, intrinsic, scope);
        }

        // SPEC 8.2.3, 8.7.3 Proof, 8.3.2 (DECISIONS R7-M224): an abstract Type (a Type parameter, a pair target, a Contract's Self, an
        // unresolved projection) has no structure of its own: its only evidence is a premise or its refinement (PremiseRefines), a leaf of
        // the judgment graph (BU-199), so its request forms no work and a reader inside an evaluation (a component summary) reads its final
        // verdict. It answers in the request's own frame, which settles a limit the premises rest on as a work's request does, and keeps
        // the Error of a failed operand context, as CapabilityByStructure does for a work. A pair layer keeps its work (SymbolicCapability).
        // A rested projection (its record a reached limit's) is read in that frame as its limit, so its Unknown settles on the record
        // (SPEC 8.3.3 Limits, 23.1.2; the owner's O-690 (a)).
        if (!derivation && type.IsAbstractType)
        {
            this.BeginProof(site);
            if (type.Kind == BoundTypeKind.RestedProjection)
            {
                this.ScopeReads.Limit ??= this.ConstraintScope(type.Rest!).FailedCause(type.Rest!);
            }

            return this.EndProof(this.OperandContexts(type).Invalid ? ConstraintProof.Error
                : this.PremiseRefines(type, intrinsic, scope) ? ConstraintProof.Proven : ConstraintProof.Unknown);
        }

        // A proof can re-enter a declaration with ever larger arguments (Copy's conditional premise over a projection; Owned's projection
        // normalized at the use through a conformance binding that uses itself): each re-entry forms a higher Type, so the first one past
        // the height limit is refused where it is formed, the limit's one Resource record, which the proof rests on (SPEC 8.3.3 Limits,
        // Binding.TypeHeight; R7-C6 a, PLAN G200). No guard of the proof's own: whether the limit is reached depends on the Type alone.
        var key = this.CapabilityKey(type, intrinsic, scope, derivation, slot);
        if (!this.capabilityNodes.TryGetValue(key, out var work))
        {
            work = new(type, intrinsic, scope, derivation, slot);
            this.capabilityNodes.Add(key, work);
        }

        if (!work.Evaluated && !work.Queued)
        {
            work.Queued = true;
            this.capabilityQueue.Enqueue(work);
        }

        if (this.capabilityConsumer is { } consumer)
        {
            if (this.capabilityEdges.Add((work, consumer)))
            {
                work.Dependents.Add(consumer);
            }

            consumer.Reads.Add(work);
            if (this.assuming)
            {
                if (!work.Evaluated)
                {
                    this.assumptionVoid = true; // Queued above: the inductive step evaluates it, then the step runs again.
                }
                else if (work.Assumed && consumer.Assumed && this.ObligationDepth == this.assumptionDepth)
                {
                    this.assumedReads++;
                    return ConstraintProof.Proven;
                }
            }

            // The verdict alone: what the reader's own Cause rests on is settled after the verdicts (SettleCauses).
            this.ScopeReads.Origin ??= work.Result == ConstraintProof.Proven ? null : work.Origin;
            this.readsUnboundedRegion |= work.ReadsBodyBinding && work.Result == ConstraintProof.Proven;
            return this.ReadVerdict(work.Result, null, work.Fact);
        }

        this.BeginProof(site);
        this.BeginClearParts(); // A chain of works over shared parts walks each part once (OperandContexts; R7-C6 a).
        var parent = this.OpenCapabilityOwner(); // After the run, the works' height refusals are theirs (C8 ruling 30).
        try
        {
            do
            {
                this.EvaluateCapabilities();
            }
            while (this.AssumeResidual());
            this.SettleCauses();
        }
        finally
        {
            this.capabilityConsumer = null;
            this.assuming = false;
            this.capabilityEvaluated.Clear();
            this.EndClearParts();
            this.Restore(parent);
        }

        this.ScopeReads = default;
        this.ScopeReads.Origin = work.Result == ConstraintProof.Proven ? null : work.Origin;
        var verdict = this.EndProof(this.ReadVerdict(work.Result, work.Cause, work.Fact));
        this.ForgetDependentCapabilities();
        return verdict;
    }

    // The inductive step (SPEC 8.3.3): the worklist from the committed verdicts. Every work starts Unknown and each evaluation is
    // monotone in the information order (Unknown below Proven and Refuted, Error above both), so a verdict only rises, at most twice.
    private void EvaluateCapabilities()
    {
        while (this.capabilityQueue.TryDequeue(out var next))
        {
            next.Queued = false;
            next.Evaluated = true;
            this.capabilityEvaluated.Add(next);
            this.capabilityConsumer = next;
            this.ScopeReads = default;
            next.Parts?.Clear();
            next.Reads.Clear();
            var mark = this.BeginAnswer();
            this.CapabilityEvaluationWork++;
            var result = this.ComputeCapability(next);
            var bodyBinding = this.dependence == BodyBinding || this.readsUnboundedRegion;
            next.Depends = this.EndAnswer(mark, result);
            next.ReadsBodyBinding = next.Depends && bodyBinding;
            if (next.Depends)
            {
                this.dependentCapabilities.Add(next);
            }

            next.OwnCause = this.ProofCause(result); // Payload of the final iteration, outside the fixpoint's equality, as Fact.
            next.Fact = this.ProofFact(result);
            next.Origin = result == ConstraintProof.Proven ? null : this.ScopeReads.Origin;
            if (result == next.Result)
            {
                continue;
            }

            next.Result = result;
            this.RequeueDependents(next);
        }

        this.capabilityConsumer = null;
    }

    // The nominal obligations open (SPEC 8.3.3 Recursion's one table): an assumption is not read through one opened during the
    // evaluation that reads it (AssumeResidual). Its one reader compares two of its values within one evaluation, so the agreement
    // window conformanceChecks also counts (entered only from ContractAgreement's VerifyAgreements, ValidateConformances' final run,
    // never inside an evaluation) is not in it.
    private int ObligationDepth => this.openObligations.Count;

    // SPEC 8.3.3 Finality: the reads of a verdict not settled yet that the obligation table does not record, the running coinductive
    // step's assumptions, each valid only at the obligation depth its evaluation began (an open obligation's re-entry reads are the
    // answer's dependence: BeginAnswer, EndAnswer). An answer computed while the count grows, or that depends on an open obligation,
    // rests on one of them; any other rests on settled verdicts alone and holds at any deeper obligation (Formation's nested reads). A whole
    // request inside the computation leaves it unchanged: its step's reads end with the step. Temporary carrier with assumedReads;
    // removal: R7-C2e2 e2-5b, with e2-3's Completion on the answer, which then says whether an answer rests on a provisional verdict
    // (Formation's Settled and unsettledReads go with it).
    private int ProvisionalReads => this.assuming ? this.assumedReads : 0;

    // SPEC 8.3.3 Limits, 23.1.1 (DECISIONS BU-22): each Unknown or Error work of the request rests on the least Cause by CauseKey among
    // its own (what its last evaluation read from anything but a work) and those of the works it read that settled at its verdict.
    // The verdicts are settled, so this is a function of them: every work starts at its own Cause and only falls, at most once per
    // Cause it can reach, and the least reachable one is the same in any order. A change re-queues only this pass's readers.
    private void SettleCauses()
    {
        var evaluated = this.capabilityEvaluated;
        for (var i = 0; i < evaluated.Count; i++)
        {
            var work = evaluated[i];
            var rests = work.Result is ConstraintProof.Unknown or ConstraintProof.Error;
            work.Cause = rests ? work.OwnCause : null;
            if (rests && !work.Queued)
            {
                work.Queued = true;
                this.capabilityQueue.Enqueue(work);
            }
        }

        while (this.capabilityQueue.TryDequeue(out var next))
        {
            next.Queued = false;
            var cause = next.Cause;
            for (var i = 0; i < next.Reads.Count; i++)
            {
                var read = next.Reads[i];
                if (read.Result == next.Result && CauseKey.Less(read.Cause, cause))
                {
                    cause = read.Cause;
                }
            }

            if (ReferenceEquals(cause, next.Cause))
            {
                continue;
            }

            next.Cause = cause;
            for (var i = 0; i < next.Dependents.Count; i++)
            {
                if (next.Dependents[i] is { Queued: false } reader && reader.Result == next.Result)
                {
                    reader.Queued = true;
                    this.capabilityQueue.Enqueue(reader);
                }
            }
        }
    }

    // A fixed total order on Causes (SettleCauses): by the source of the syntax a record rests on, its position, its syntax and the kind
    // of Cause (a cause is one node, DECISIONS R7-M233); a missing Cause is above every Cause. Causes equal by key rest on the same node.
    private static class CauseKey
    {
        internal static bool Less(ICheckCause? left, ICheckCause? right) => Compare(left, right) < 0;

        private static int Compare(ICheckCause? left, ICheckCause? right)
        {
            if (ReferenceEquals(left, right))
            {
                return 0;
            }

            if (left is null || right is null)
            {
                return left is null ? 1 : -1;
            }

            var order = string.CompareOrdinal(left.Use.CodeContext.SourceName, right.Use.CodeContext.SourceName);
            order = order != 0 ? order : left.Use.Span.Start.CompareTo(right.Use.Span.Start);
            order = order != 0 ? order : left.Use.SyntaxId.CompareTo(right.Use.SyntaxId);
            return order != 0 ? order : Kind(left).CompareTo(Kind(right));
        }

        private static int Kind(ICheckCause cause)
            => cause switch { ComponentSite => 0, ComponentSummary => 1, BoundConformancePath => 2, _ => 3 };
    }

    private void RequeueDependents(CapabilityWork work)
    {
        for (var i = 0; i < work.Dependents.Count; i++)
        {
            var dependent = work.Dependents[i];
            if (!dependent.Queued)
            {
                dependent.Queued = true;
                this.capabilityQueue.Enqueue(dependent);
            }
        }
    }

    // The coinductive step (SPEC 15.3.5: Owned's structure is a greatest fixed point; SPEC 8.3.3: a nominal or Copy judgment assumes no
    // coinduction). The residual, this request's coinductive works the inductive step left Unknown, is assumed Proven: each is evaluated
    // again with the residual's verdicts read as Proven by residual works alone, never through another work or an obligation opened in
    // the evaluation; one that is not Proven so leaves the residual, and its residual readers are evaluated again. What stays is the
    // greatest such set, whatever the order (a Proven verdict survives more assumptions); it is committed Proven, an information rise,
    // and the inductive step resumes. A read of a work never evaluated voids the step: the inductive step evaluates it, then the step
    // runs again. Returns whether the inductive step must run; the rises bound the rounds, the works the voids.
    private bool AssumeResidual()
    {
        var evaluated = this.capabilityEvaluated;
        for (var i = 0; i < evaluated.Count; i++)
        {
            var work = evaluated[i];
            if (work.Coinductive && work.Result == ConstraintProof.Unknown && !work.Depends && !work.Assumed && work.Evaluated)
            {
                work.Assumed = true;
                work.Queued = true;
                this.assumptionQueue.Enqueue(work);
            }
        }

        if (this.assumptionQueue.Count == 0)
        {
            return false;
        }

        this.assuming = true;
        this.assumptionVoid = false;
        this.assumedReads = 0;
        this.CoinductiveStepWork++;
        while (!this.assumptionVoid && this.assumptionQueue.TryDequeue(out var next))
        {
            next.Queued = false;
            if (!next.Assumed)
            {
                continue;
            }

            this.capabilityConsumer = next;
            this.ScopeReads = default;
            next.Parts?.Clear();
            next.Reads.Clear();
            var mark = this.BeginAnswer();
            this.assumptionDepth = this.ObligationDepth;
            this.CapabilityEvaluationWork++;
            var result = this.ComputeCapability(next);
            this.capabilityConsumer = null;
            next.ReadsBodyBinding = this.EndAnswer(mark, result); // Of a Proven: by the bounds a region had so far, committed as such below.
            if (result != ConstraintProof.Proven)
            {
                next.Assumed = false;
                for (var i = 0; i < next.Dependents.Count; i++)
                {
                    if (next.Dependents[i] is { Assumed: true, Queued: false } reader)
                    {
                        reader.Queued = true;
                        this.assumptionQueue.Enqueue(reader);
                    }
                }
            }
        }

        this.assuming = false;
        var committed = false;
        foreach (var work in this.assumptionQueue)
        {
            work.Queued = false;
        }

        this.assumptionQueue.Clear();
        for (var i = 0; i < evaluated.Count; i++)
        {
            var work = evaluated[i];
            if (!work.Coinductive || work.Result != ConstraintProof.Unknown || work.Depends)
            {
                continue;
            }

            if (work.Assumed && !this.assumptionVoid)
            {
                work.Assumed = false;
                work.Result = ConstraintProof.Proven;
                work.Cause = null;
                work.Origin = null;
                work.Fact = null;
                committed = true;
                if (work.ReadsBodyBinding)
                {
                    work.Depends = true; // Forgotten past the outermost request, and every work that read it (ForgetDependentCapabilities).
                    this.dependentCapabilities.Add(work);
                }

                this.RequeueDependents(work);
                continue;
            }

            // Its payload is the step's: the inductive step judges it again from the committed verdicts.
            work.Assumed = false;
            if (!work.Queued)
            {
                work.Queued = true;
                this.capabilityQueue.Enqueue(work);
            }
        }

        if (!committed && !this.assumptionVoid)
        {
            // Nothing holds by coinduction: the residual is final at Unknown; one more inductive pass restores its payloads.
            this.EvaluateCapabilities();
            return false;
        }

        return true;
    }

    // SPEC 8.3.3 Finality (R7-C2e2 e2-5a, e2-3b): an evaluation whose answer depends on an open obligation (EndAnswer) supplied no
    // evidence there, and that obligation's proof may still hold; so it, and every work that read its verdict, is no fact once that
    // proof ends. None is kept past the outermost request, which has answered its requester inside that proof: each returns to its
    // initial state, keeping Depends until it is evaluated again when next requested (read as Final by the erasure's Owned owner,
    // OwnedMember). A work whose last evaluation depends on none stays, unless it read one that does (a decided reader holds whatever
    // that one settles to, EndAnswer, so evaluating it again changes no verdict: one spread for every reader). A forgotten work stays in
    // its sources' Dependents and edges: a later change of a source evaluates it again.
    private void ForgetDependentCapabilities()
    {
        var dependents = this.dependentCapabilities;
        for (var i = 0; i < dependents.Count; i++)
        {
            var work = dependents[i];
            if (!work.Depends)
            {
                continue;
            }

            foreach (var dependent in work.Dependents)
            {
                this.capabilityEdges.Remove((work, dependent));
                if (dependent.Evaluated && !dependent.Depends)
                {
                    dependent.Depends = true;
                    dependent.ReadsBodyBinding = work.ReadsBodyBinding;
                    dependents.Add(dependent);
                }
            }

            work.Forget(); // Forgotten, not judged (Depends stays): its last evaluation's answer depends on an open obligation or the body's binding (the erasure's Final, OwnedMember).
        }

        dependents.Clear();
    }

    private ConstraintProof ComputeCapability(CapabilityWork work)
        => this.WithClassPremises(this.CapabilityByStructure(work), work.Type, work.Intrinsic, work.Scope);

    // R7-C2c2 c2-4 (SPEC 8.2.3, 8.3.2): a constructed Type's premise rows are its identity class's (ClassKey), joined with its closed
    // world by PremiseJoin; every answer of the capability judge for a constructed Type passes here (the leaf shortcuts and the
    // computed work). An abstract Type reads its premises at the request boundary (RequestCapability), a pair layer in SymbolicCapability.
    private ConstraintProof WithClassPremises(ConstraintProof proof, BoundType type, BindingSymbol intrinsic, BindingScope scope)
        => PremiseJoin(proof != ConstraintProof.Error && !type.IsAbstract && HasTypeIdentity(scope) && this.PremiseRefines(type, intrinsic, scope), proof);

    private ConstraintProof CapabilityByStructure(CapabilityWork work)
    {
        var type = work.Type;
        if (this.OperandContexts(type).Invalid)
        {
            return ConstraintProof.Error;
        }

        if (this.TryLeafCapability(type, work.Intrinsic.Intrinsic, out var leaf))
        {
            return leaf;
        }

        if (type.Kind == BoundTypeKind.SemanticsAdaptation)
        {
            ConstraintProof? result = null;
            for (var i = 0; i < type.Components.Count; i++)
            {
                var saved = this.ScopeReads.Origin;
                this.ScopeReads.Origin = null;
                var child = this.RequestCapability(type.Components[i], work.Intrinsic, work.Scope, QuerySite.Nested);
                this.ScopeReads.Origin = work.Part(i, child, this.ScopeReads.Origin, saved, type.Components[i]);
                if (child == ConstraintProof.Error)
                {
                    return child;
                }

                result = CommonVerdict(result, child);
            }

            return result ?? ConstraintProof.Unknown;
        }

        if (type.IsAbstract)
        {
            // A pair layer (a pair's own `s/T`, a Semantics application) is judged over its admitted cases. An abstract Type has a work
            // only for a derivation: RequestCapability answers its other requests from its premises, with the Invalid test above.
            return this.SymbolicCapability(work);
        }

        if (work.Intrinsic.Intrinsic == IntrinsicKind.Copy)
        {
            if (type.Symbol?.Declaration is DeclarationContainerKoto container)
            {
                if (work.Derivation)
                {
                    if (HirTables.Symbol(container)?.Adt is not { } shape)
                    {
                        return ConstraintProof.Unknown;
                    }

                    return CombineProof(shape.DestructorKoto is not null ? ConstraintProof.Refuted : ConstraintProof.Proven, this.StoredCapability(work, shape), true);
                }

                return this.InstanceCapability(work, this.NominalCopy(work, container));
            }
        }
        else
        {
            if (work.Derivation)
            {
                return this.StorageFormation(work, type.Symbol!);
            }

            // A layer's own Origin is its first Origin part (CapabilityPart), judged in the cases of the slot it stands at.
            var own = type.Origin;
            var origin = own is null ? ConstraintProof.Proven : this.StaticOrigin(own, work.Scope, work.Slot);
            this.ScopeReads.Origin = work.Part(type.Components.Count, origin, own, this.ScopeReads.Origin, null);
            return this.InstanceCapability(work, CombineProof(origin, this.StructuralCapability(work), true));
        }

        return this.InstanceCapability(work, this.StructuralCapability(work));
    }

    // The capability engine stays coinductive over structure (SPEC 15.3.5); the formation of an instance it reads is a
    // nominal judgment, read inductively through the solver's re-entry rule (InstanceFormation, SPEC 8.6.1, 8.3.3).
    private ConstraintProof InstanceCapability(CapabilityWork work, ConstraintProof result)
        => result == ConstraintProof.Proven ? CombineProof(result, this.InstanceFormation(work.Type, work.Scope, QuerySite.Nested), true) : result;

    private ConstraintProof NominalCopy(CapabilityWork work, DeclarationContainerKoto container)
    {
        if (HirTables.Symbol(container)?.Adt is not { } shape)
        {
            return ConstraintProof.Unknown;
        }

        // Temporary (DECISIONS R7-M233's G2204 line), removed by G1181's fix and A1's trace: a stored node with no Type of its own that
        // FailedStoredType does not take is Unknown with no cause before the opt-in is read, as before: an inferred Property its cycle
        // left Unresolved with a published Type (PLAN G1181), a Provisional unresolved node, or an Unvisited stored syntax (A1: an
        // arity-failed generic Field Type, untraced). Every other stored read is the derivation's (StoredCapability).
        for (var i = 0; i < shape.Types.Count; i++)
        {
            if (HirTables.TypeOf(shape.Types[i]) is null && this.FailedStoredType(shape.Types[i], null) is null)
            {
                return ConstraintProof.Unknown;
            }
        }

        if (!this.copyByType.TryGetValue(container, out var declarations) || declarations.Count == 0)
        {
            return ConstraintProof.Unknown; // A Provisional pass's: a pending clause may still name Copy. At Final the leaf rule refutes it.
        }

        var result = ConstraintProof.Refuted;
        for (var i = 0; i < declarations.Count; i++)
        {
            var declaration = declarations[i];
            var validation = this.RequestCapability(this.SelfType(HirTables.Symbol(container)!), this.Library.Copy, declaration.Scope, QuerySite.Nested, derivation: true);
            // An Error derivation (a failed stored Type, StoredCapability; G2204) is a conjunct beside the condition, which can still
            // refute or leave unknown the use's own Copy (SPEC 8.8, 23.1.2); beside a Proven condition the use rests on the stored Type
            // the derivation rests on (SettleCauses), not on the opt-in's record, which rests on it too.
            if (validation != ConstraintProof.Error && HirTables.State(declaration.Clause) == BindingState.Invalid)
            {
                // SPEC 23.1.2 (R7-C6 a, F's C8 rulings 25 and 29): the failed opt-in keeps its own record, on which this Error rests (the
                // proof channel's cause): a judgment reading the Type's Copy rests on a limit's record (ProofRestsOnLimit); after a
                // Language failure its readers keep their records as before (RestsOnRecoveryOrLimit).
                return this.ReadVerdict(ConstraintProof.Error, declaration.Failed, null);
            }

            if (validation == ConstraintProof.Refuted)
            {
                return ConstraintProof.Error;
            }

            var condition = this.ProveConditionalPremises(declaration.Premises, work.Type, work.Scope, QuerySite.Nested);

            result = CombineProof(result, CombineProof(validation, condition, true), false);
        }

        return result;
    }

    private ConstraintProof StructuralCapability(CapabilityWork work)
    {
        // A Function Type is its call signature: only its own quantified Origins are closed, so querying a component separately still
        // observes its free lifetime dependency.
        var call = work.Intrinsic.Intrinsic == IntrinsicKind.Owned ? this.CallSignature(work.Type) : null;
        if (call is { Signature: { } own, Binder: var binder } && ReferenceEquals(own, work.Type))
        {
            var closed = this.ClosedSignature(own, binder, BoundOrigin.Static);
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var signature = this.RequestCapability(closed, work.Intrinsic, work.Scope, QuerySite.Nested);
            this.ScopeReads.Origin = work.Part(work.Type.Components.Count, signature, this.ScopeReads.Origin, saved, closed);
            return signature;
        }

        if (work.Type.Kind is BoundTypeKind.Array or BoundTypeKind.Dictionary)
        {
            // SPEC 4.5: collection ownership follows every stored Type, even when empty.
            if (work.Intrinsic.Intrinsic != IntrinsicKind.Owned)
            {
                return work.Intrinsic.Intrinsic == IntrinsicKind.Copy ? ConstraintProof.Refuted : ConstraintProof.Unknown;
            }

            var owned = ConstraintProof.Proven;
            var elements = new CapabilityParts(work.Type, BoundType.Unit);
            while (elements.MoveNext())
            {
                if (elements.Current.Part is { } element)
                {
                    var saved = this.ScopeReads.Origin;
                    this.ScopeReads.Origin = null;
                    var proof = this.RequestCapability(element, work.Intrinsic, work.Scope, QuerySite.Nested);
                    owned = CombineProof(owned, proof, true);
                    this.ScopeReads.Origin = work.Part(elements.Member, proof, this.ScopeReads.Origin, saved, element);
                }
            }

            return owned;
        }

        if (JudgedByDeclaration(work.Type))
        {
            return this.SummaryCapability(work, (DeclarationContainerKoto)work.Type.Symbol!.Declaration);
        }

        // Owned records each part that is not Proven with its member and Origin (CapabilityWork.Parts, R4-M161).
        var result = ConstraintProof.Proven;
        // A nested definition's inherited arguments are OwnedOrigins' parts (SPEC 15.2.3), so Owned reads them; Copy reads a Closure's
        // captures only (SPEC 3.2.1). An unreadable instance (InheritedArguments) answers BU-22's limit with the definition as the site.
        var inherited = work.Intrinsic.Intrinsic == IntrinsicKind.Owned ? this.InheritedArguments(work.Type) : BoundType.Unit;
        if (inherited is null)
        {
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var proof = this.ReadVerdict(ConstraintProof.Unknown, work.Site ??= new(this.neededSites) { Use = work.Type.Symbol!.Declaration }, null);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(work.Type.Components.Count, proof, this.ScopeReads.Origin, saved, null);
        }

        var parts = new CapabilityParts(work.Type, inherited ?? BoundType.Unit);
        while (parts.MoveNext())
        {
            var (part, origin, argument) = parts.Current;
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var proof = part is null ? (work.Intrinsic.Intrinsic == IntrinsicKind.Owned ? this.StaticOrigin(origin, work.Scope, work.Slot) : ConstraintProof.Proven)
                : argument ? this.RequestCapability(part, work.Intrinsic, work.Scope, QuerySite.Nested)
                : this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, part, contract: work.Intrinsic)), work.Scope, QuerySite.Nested);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(parts.Member, proof, this.ScopeReads.Origin, saved, part);
        }

        // A Closure's call signature, or what a Function Item inherits (InheritedEnvironment), is a part after its captures or bound
        // arguments, member Components.Count; an unreadable one (CallSignature) answers BU-22's limit with its definition as the site, on
        // which a failed definition's use rests (DECISIONS BU-73).
        if (call is { } closure)
        {
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var closed = closure.Signature is { } signature ? this.ClosedSignature(signature, closure.Binder, BoundOrigin.Static) : null;
            var proof = closed is not null ? this.RequestCapability(closed, work.Intrinsic, work.Scope, QuerySite.Nested)
                : this.ReadVerdict(ConstraintProof.Unknown, work.Site ??= new(this.neededSites) { Use = closure.Binder }, null);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(work.Type.Components.Count, proof, this.ScopeReads.Origin, saved, closed);
        }

        return result;
    }

    // SPEC 15.2.3, 15.6.1 (DECISIONS BU-73): a Type as a borrow layer stores it: a held Function Type is its closed call signature (its
    // fixed Origins are stored, its per-call Origins never are: SPEC 15.3.4), every other Type is itself. The one reading of a held Function
    // Type for the well-formedness walks of stored Origins: the stored walk (StoredOrigins), which the judged relations (RetainInnerOutlives),
    // the premises (InputPremises, AddStoredPremises) and the owned image (StoredMeet) read, and a use's walk (WellFormedPremises.EnterStored).
    private BoundType StoredSignature(BoundType type)
        => type.Kind == BoundTypeKind.Function && type.Binder is { } binder ? this.ClosedSignature(type, binder, BoundOrigin.Closed) : type;

    // SPEC 15.2.3, 15.8.2 (DECISIONS BU-73): a callable signature is Owned when it is with its own per-call Origins closed (to `static`): its
    // direct inputs, its receiver, its call result and the fixed Origin that its inferred result publishes (SPEC 15.8.2: "a per-call Origin of
    // the internal call contract"), also another literal's that it names, unless that literal encloses it (PerCallImages); every other Origin it
    // names is fixed. The closed signature is the part Owned judges, and, closed to BoundOrigin.Closed, a held Function Type's part of a borrow layer's
    // well-formedness (StoredSignature, SPEC 15.6.1). A signature nested in it is closed where its reader visits it as a part.
    private BoundType ClosedSignature(BoundType signature, Koto binder, BoundOrigin closed)
    {
        var count = InputOriginCount(binder);
        var inputs = this.originScratch.Rent(count);
        try
        {
            inputs.AsSpan(0, count).Fill(closed);
            var images = new PerCallImages(inputs.AsSpan(0, count), closed, closed, published: closed);
            return this.SubstituteSignature(signature, binder, images);
        }
        finally
        {
            this.originScratch.Return(inputs, clearArray: true);
        }
    }

    // SPEC 15.3.4 (last bullet), 15.2.3: what a named function nested in a body (a root function in the execution scope's) depends on by
    // naming it, beyond its inherited parameters (CapabilityParts' environment parts, SPEC 6.1.3), read from its declaration as its Item is
    // formed: the Origins its declared signature names whose binder lies outside it and is no Container it is a member of below that body,
    // an enclosing Container's Origin slot excepted (an inherited parameter), as one environment Tuple (EnvironmentTuple): an enclosing
    // function's Origins (SPEC 15.3: no function Origin parameter list) and a local's. Atoms bound inside its declaration (its own Origins,
    // a Constraint set's slot, a nested Function Type's inputs) are per-call, and a Type a projection or a bound argument derives from them
    // is never judged itself (15.2.3 counts the arguments). Null when a declared Type did not bind.
    private BoundType? InheritedEnvironment(FunctionKoto function, Koto body)
    {
        if (HirTables.Symbol(function)?.Type is not { } result)
        {
            return null;
        }

        var count = function.Parameters.Count;
        var declared = this.RentTypes(count + 1);
        try
        {
            for (var i = 0; i < count; i++)
            {
                if (HirTables.TypeOf(function.Parameters[i].Type) is not { } parameter)
                {
                    return null;
                }

                declared[i] = parameter;
            }

            declared[count] = result;
            var signature = this.types.Tuple(declared.AsSpan(0, count + 1));
            var summary = this.SummaryOf(signature);
            var origins = this.originScratch.Rent(summary.Nodes.Length + summary.RawNodes.Length);
            try
            {
                var o = InheritedOrigins(summary.Nodes, function, body, origins, 0);
                o = InheritedOrigins(summary.RawNodes, function, body, origins, o);
                return this.EnvironmentTuple([], origins.AsSpan(0, o));
            }
            finally
            {
                this.originScratch.Return(origins, clearArray: true);
            }
        }
        finally
        {
            this.typeScratch.Return(declared, clearArray: true);
        }

        static int InheritedOrigins(BoundOrigin[] nodes, FunctionKoto function, Koto body, BoundOrigin[] into, int count)
        {
            for (var i = 0; i < nodes.Length; i++)
            {
                if (nodes[i] is { Kind: not (OriginKind.Static or OriginKind.Intersection), Declaration: { } declaration } atom && Inherited(declaration, function, body) &&
                    !(atom.Kind == OriginKind.Parameter && declaration is DeclarationContainerKoto))
                {
                    into[count++] = atom;
                }
            }

            return count;
        }
    }

    // SPEC 3.5.2, 15.2.3, 23.1.2 (DECISIONS R7-M233; G2204): the node a capability walk's read of a stored Type rests on where that
    // Type failed, the one test of Copy's derivation (StoredCapability) and Owned's summary walk (WalkStored): its syntax when Invalid,
    // or when it is missing information (a missing name or Type, Unsupported_Kd, or a rest on a reported record, `S<Missing>`:
    // IsMissingInformation, R7-M62's one test) the Final pass left Unresolved (an inferred Property its cycle left Unresolved holds none
    // and is read as before); else the failed operand context its Type names (InvalidOperandContext, an Invalid node: DECISIONS BU-75).
    // Null where it formed, or where a Provisional pass may still resolve it; a binding node's Type has no syntax.
    private Koto? FailedStoredType(Koto? syntax, BoundType? type)
        => syntax is not null && HirTables.State(syntax) is var state && (state == BindingState.Invalid ||
            (state == BindingState.Unresolved && this.capabilityMode == BindingMode.Final && this.IsMissingInformation(syntax))) ? syntax
            : type is not null && this.OperandContexts(type).Invalid ? this.InvalidOperandContext(type) : null;

    // Copy's derivation over the stored Types of a declaration's Self (SPEC 3.5.2); Owned reads component summaries. A stored Type that
    // failed is Error resting on its node (FailedStoredType; its one cause, BindingScope.FailedCause), which the opt-in's record and a
    // use's rest on (SPEC 23.1.2).
    private ConstraintProof StoredCapability(CapabilityWork work, AdtDef shape)
    {
        var result = ConstraintProof.Proven;
        for (var i = 0; i < shape.Types.Count; i++)
        {
            var type = this.StoredType(shape.Types[i], work.Type);
            var proof = this.FailedStoredType(shape.Types[i], type) is { } failed ? this.ReadVerdict(ConstraintProof.Error, this.ConstraintScope(failed).FailedCause(failed), null)
                : type is null ? ConstraintProof.Unknown : this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, type, contract: work.Intrinsic)), work.Scope, QuerySite.Nested);
            if (work.Intrinsic.Intrinsic == IntrinsicKind.Copy && type is not null && this.HoldsHolder(type))
            {
                proof = ConstraintProof.Refuted; // SPEC 5.7: a `during self` layer makes its Type non-Copy.
            }

            result = CombineProof(result, proof, true);
        }

        return result;
    }

    // A pair layer's work (BU-228): its own premises, then the verdict common to its admitted cases; an abstract Type's derivation has
    // its premises alone.
    private ConstraintProof SymbolicCapability(CapabilityWork work)
    {
        var negative = false;
        var subject = work.Type; // its class's Member and rows reach it through RequestCapability's MemberOf and the supply's keys
        var positive = this.PremiseRefines(subject, work.Intrinsic, work.Scope); // SPEC 8.3.2's refinement row (ContractSolver).
        if (TryPairLayer(work.Type, out var pair, out _) && this.AdmittedSemantics(pair, work.Scope) is not SemanticsMask.None and var admitted)
        {
            // SPEC 8.15.2, 8.3.4, 15.6.1 (the owner's O-417 (a)): a pair layer is judged once over every case its binder admits here,
            // each case's complete Type (CaseType) a part, member its Semantics' order (read by no explanation: a pair layer's work is
            // never an erasure's subject). The verdict common to every case (CommonVerdict, a family's rule) is the layer's one
            // Semantics evidence (no premise row reads a Semantics fact's mask); cases that differ give none: Unknown Copy is never
            // Non-Copy (SPEC 8.14), and Owned's refuted case reaches the erasure through its part (OwnedMember). So Copy in every case
            // is the engine's Proven. A binder that admits no case has a failed environment, whose Error the premise loop returns.
            // A borrow case's own Origin stands at the layer's slot, so Owned asks of it with the slot's Condition (CapabilityKey); its
            // target, and any other case, is in every case of the layer.
            var use = new UseScope(JudgedAt(work.Scope));
            var slot = work.Intrinsic.Intrinsic == IntrinsicKind.Owned ? RequiredCondition(this.PairSlotCondition(work.Type, ref use, default)) : BorrowPattern.None;
            ConstraintProof? cases = null;
            for (var i = 0; i < SemanticsOrder.Length; i++)
            {
                if ((admitted & SemanticsOrder[i].ToMask()) == 0)
                {
                    continue;
                }

                var single = new PairCase(work.Type.Symbol!, SemanticsOrder[i]);
                var type = this.CaseType(work.Type, new ReadOnlySpan<PairCase>(in single));
                var saved = this.ScopeReads.Origin;
                this.ScopeReads.Origin = null;
                var at = IsBorrow(SemanticsOrder[i]) ? slot : BorrowPattern.None;
                var proof = this.RequestCapability(type, work.Intrinsic, work.Scope, QuerySite.Nested, slot: at);
                this.ScopeReads.Origin = work.Part(i, proof, this.ScopeReads.Origin, saved, type, at);
                if (proof == ConstraintProof.Error)
                {
                    return proof;
                }

                cases = CommonVerdict(cases, proof);
            }

            positive |= cases == ConstraintProof.Proven;
            negative |= cases == ConstraintProof.Refuted;
        }

        return positive && negative ? ConstraintProof.Error : positive ? ConstraintProof.Proven : negative ? ConstraintProof.Refuted : ConstraintProof.Unknown;
    }
}
