// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The verdict a capability work records (SPEC 8.3.3, 15.2.3; DECISIONS BU-22, R4-M155, R4-M161), a part of the capability engine.
// - Responsibility: a work's state in the fixpoint (CapabilityWork: its proposition's Type, intrinsic and scope, its Result and Cause,
//   its queue state, its dependents) and the payload its verdict carries: the U fact, and for Owned the first Origin it rests on and each
//   part that is not Proven with its member, Origin and Type (CapabilityPart, recorded through CapabilityWork.Part on every path that
//   combines an Owned verdict); the judgment of one OwnedOrigins Origin against `static` in each borrow pattern of the cases its read
//   varies by and that have the slot it stands at (StaticOrigin); the payload's one reader, an Owned query's rest (ProveOwned with
//   OwnedRest: the subject's work, whose parts the erasure walks through each part's own work, OwnedWork).
// - Inputs: the engine's evaluations (Binding.Capabilities: RequestCapability's dequeue loop writes a work's verdict and payload; the
//   Origin slot of the proof scope in progress, ProofReads.Origin of the channel-owned stack through ScopeReads,
//   Binding.ConstraintValidation.Proofs).
// - Outputs: a work's Result, which the fixpoint compares, its Cause, settled after the verdicts as a function of them, and its payload,
//   which the fixpoint never compares: the erasure's Owned owner reads it, for a call's applicability (SPEC 10.1 step 5,
//   ErasedArgumentsEnvironment) and for the conversion's record (OwnedMember). A part is kept only when it is not Proven, so premises
//   that prove a part leave none. StaticOrigin marks each raw anchor it reads by its sources (anchorMarks), which the C1-F4 view's
//   walk reads (DECISIONS R7-M333).
// - Determinism: a dependent is queued again whenever a part's Result changes, so the final evaluation sees each part's final
//   verdict; a part's Origin can still change without a re-queue, and a Result only rises in the information order (every work starts
//   Unknown; Binding.Capabilities), so a copied Origin still fails (it may not be the first), as for the U fact; the queue order is
//   deterministic.
// - Invariants: a payload is the final evaluation's, written beside the Result and outside the fixpoint's equality; Reset returns a work
//   to its initial verdict for a new pass; an OwnedOrigins Origin that is null or not proven to outlive `static` in some borrow pattern is
//   Unknown, one read through a region of a definition with no analyzed case is an Error carrying what it rests on (NoCaseCause), one
//   that holds only through a resting end (rule W) an Error carrying that end's part (RestingPart), one with a limited pattern where
//   every other pattern holds an Error resting on the part the limit's image rests on (RegionLimit, RestingPart; Unknown where that
//   image rests on nothing), and each caller keeps its own absence rule (a missing outer Origin is Proven).
// - Prohibitions: no proof of the engine reads a payload; nothing here schedules or evaluates a work (Binding.Capabilities).
public sealed partial class Binding
{
    // SPEC 15.6.5 (the owner's O-744 (A), DECISIONS R7-M333): each raw anchor StaticOrigin read by its sources in the run (AnchorWaits' mark;
    // cleared at each run's start, BeginRun). Its one reader is the C1-F4 view's walk, which gives each its reading (anchorReadings).
    private readonly HashSet<BoundOrigin> anchorMarks = new(ReferenceEqualityComparer.Instance);

    // The node a judgment in `scope` is made at: its owner, or a function's body for the function's own scope (its literal is a node of the
    // enclosing body, so a reading there would take the enclosing body's `let` regions as values).
    private static Koto JudgedAt(BindingScope scope)
        => scope.Owner is FunctionKoto function && ((Koto?)function.Body ?? function.ExpressionBody) is { } body ? body : scope.Owner;

    // SPEC 7.7.1, 7.7.2, 7.7.4, 15.6.1 (PLAN G2245): the node from which a question about the value at `node` is asked. An anonymous
    // function's value, its captures included, is formed by the body around it: its literal's parent; the literal's signature and
    // environment are premises of its own body alone. Any other node is its own.
    private static Koto EvaluatedAt(Koto node) => node is FunctionKoto { IsAnonymous: true } ? node.Parent! : node;

    // The first local region of an Origin or of its meet's operands.
    private static BoundOrigin? RegionOperand(BoundOrigin origin)
    {
        if (IsLocalRegion(origin))
        {
            return origin;
        }

        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (RegionOperand(origin.Operands[i]) is { } region)
            {
                return region;
            }
        }

        return null;
    }

    // The body a judgment in `scope` is made in, the one that forms the scope's Origins (EnterBody), whoever asks and when: no body for a
    // declaration's scope and a Field initializer's, where a region or a Borrow's Origin is fixed in none.
    private ExecutableBody JudgedBody(BindingScope scope)
        => scope.Function is { } function ? AccessorBody(FunctionBody(function, this.symbols.GetValueOrDefault(function))) : default;

    // SPEC 15.2.3, 8.15.2: an Origin of a Type's OwnedOrigins is Owned when it is proven to outlive `static` in each borrow pattern of the
    // judgment's cases, from that pattern's premises (its borrows and the slot's Condition are the proof's condition, 15.6.5), each region
    // the judgment's body reads as its value in that case read so (ValueIn: a `let` region of that body, a `var` region of it once it is
    // bound, one fixed at its call, a region the body carries; R7-O2 A1+A2), and each raw anchor the body formed, itself the read or a
    // source of an open region it names (WithOpenAnchors), as the meet of its sources, itself among them (AnchorSources; 15.6.5: an inner node of the body's chains, PLAN G1997), which has no answer until the
    // body is bound (AnchorWaits) and is marked as read so (anchorMarks, DECISIONS R7-M333), a region a nested signature names staying the
    // region (SPEC 15.3.4); every pattern is read, so the deferral fact is ORed over them, and proven until one fails. The judgment varies
    // by case only where its read takes a per-case value (ValueIn's Cased, published by its one reading): its cases are its definition's
    // (VaryingBinders of the judgment's node's definition, the definition of every region such a read takes), each read at the pattern's
    // borrows alone, as no Condition or position names a binder that does not vary (PairSlotCondition numbers a binder only where it mixes
    // at the relation's scope, within that definition): so one pattern is one read, not one Semantics case, whose borrows
    // (ResolvedCases.Borrows, MirCases.Borrows) also hold the binders that admit only borrows. The first read is the first pattern's that
    // has the slot (Next's ascending order; the one pattern None where the definition varies by no binder). An Origin whose read is one
    // Origin in every case (a parameter's, `static`, a Type's or a signature's, a published value) has the one case-free judgment, under
    // the slot's Condition (8.1.2, 15.6.5: a proof under it holds in each pattern that has the slot), its first read being the same at
    // every pattern (not Cased). A null Origin argument and an unproven Origin are Unknown; where that definition has no analyzed case
    // (VaryingBinders null) a Cased judgment is an Error carrying what it rests on through the proof channel (NoCaseCause): the emptying
    // environment, or the definition's failure (CheckCaseBound), so a use resting on a CaseLimit record is its dependent. `slot` is the
    // Condition of the slot the Origin stands at (CapabilityKey; None: every case): a pattern without it has no such Origin, the layer
    // being its target there (8.1.2, 8.15.2), so it is not judged, and a judged one is proven under it too; a judgment that does not vary
    // by case is one, under the slot's Condition. SPEC 23.1.2 (DECISIONS Q13 rule W; the owner's O-708 (a)): a pattern whose read holds
    // only through an end that rests (HoldsResting with StaticLeaf, so a meet's operand that does not rest still fails on its own) makes
    // the judgment, unless another pattern is unproven, an Error carrying the part that end rests on (RestingPart), whatever the patterns'
    // order: an unproven pattern gives Unknown, else a resting part its Error, else Proven.
    // An Unknown whose reading met a region with no answer yet (ValueIn's deferral fact) is no verdict: it depends on the body's binding
    // (SPEC 8.3.3 Finality: ReadBodyBinding), and the erasure that asked judges its Owned part once the body is bound (JudgeErasedOwned;
    // the owner's O-471 (a), O-481 (b)); the fact stays set for that asker. A function's scope judges in its body (JudgedAt): its literal
    // stands in the enclosing body, whose `let` regions are not its values (D-862's e-owsin), and its proof is made in the scope's body. A
    // question about the literal's own value is asked in the scope around it (EvaluatedAt).
    private ConstraintProof StaticOrigin(BoundOrigin? origin, BindingScope scope, BorrowPattern slot)
    {
        var held = this.readsUnboundedRegion;
        this.readsUnboundedRegion = false;
        var resolved = origin is null ? null : this.ResolveReceiver(this.CompletedOrigin(origin));
        var proven = resolved is not null;
        Koto? rests = null; // the part a pattern that held only by a resting end rests on
        if (proven)
        {
            var definition = Definition(JudgedAt(scope));
            var cases = this.VaryingBinders(definition);
            var (read, cased) = this.ValueIn(resolved!, scope.Function, slot & cases.GetValueOrDefault());
            if (cased && cases is null)
            {
                this.readsUnboundedRegion = held;
                return this.ReadVerdict(ConstraintProof.Error, this.NoCaseCause(definition!, scope), null);
            }

            var varying = cased ? cases.GetValueOrDefault() : BorrowPattern.None;

            var use = JudgedAt(scope);
            var body = this.JudgedBody(scope);
            var leaf = new StaticLeaf(this, use, body, scope.Function);
            var borrows = slot & varying;
            while (true)
            {
                read = this.WithOpenAnchors(read, body, varying, borrows);
                read = this.AnchorSources(read, body);
                if (this.AnchorWaits(read, body))
                {
                    (this.readsUnboundedRegion, proven) = (true, false);
                }

                var condition = borrows | slot;
                if (proven && !leaf.Holds(read, BoundOrigin.Static, condition))
                {
                    proven = this.HoldsResting(read, BoundOrigin.Static, condition, leaf);
                    rests ??= proven ? this.RestingPart(read) : null;
                }

                do
                {
                    borrows = borrows.Next(varying);
                }
                while (!borrows.IsNone && !(slot & varying).PresentIn(borrows));
                if (borrows.IsNone)
                {
                    break;
                }

                read = this.ValueIn(resolved!, scope.Function, borrows).Read;
            }
        }

        if (proven)
        {
            this.readsUnboundedRegion = held;
            return rests is null ? ConstraintProof.Proven : this.ReadVerdict(ConstraintProof.Error, new PremiseFailure(rests, null), null);
        }

        if (this.readsUnboundedRegion)
        {
            this.ReadBodyBinding();
        }

        this.readsUnboundedRegion |= held;
        this.ScopeReads.Origin ??= origin;
        return ConstraintProof.Unknown;
    }

    // SPEC 15.3.6, 15.6.5 (PLAN G2274): StaticOrigin's read `origin` met with each raw anchor `body` formed that is a source of a call's open
    // region which `origin` is or meets. The oracle that reads such a region (SolvedStatic) takes the anchor as above every Origin of the
    // body, as a fit may; Owned asks what the body holds during it, so it reads the anchor as a direct one, by its own sources. An entry
    // absent in the pattern `borrows` of the binders that vary is no source there.
    private BoundOrigin WithOpenAnchors(BoundOrigin origin, ExecutableBody body, BorrowPattern varying, BorrowPattern borrows)
    {
        var read = origin;
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            read = this.Meet(read, this.WithOpenAnchors(origin.Operands[i], body, varying, borrows));
        }

        foreach (var source in origin.IsOpenStandIn ? this.LocalRegionSources(origin) : [])
        {
            if (source.Origin.Kind == OriginKind.Anchor && FormedIn(source.Origin, body) && (source.Condition & varying).PresentIn(borrows))
            {
                read = this.Meet(read, source.Origin);
            }
        }

        return read;
    }

    // SPEC 15.2.3, 15.3.6, 8.3.3 (DECISIONS: G572 U2a, R7-O2 A1+A2): whether a call's open region of the judgment's body (a region with no
    // slot value: J2's waited regions, BU-136's), in `origin` or a meet's operand, is `static`, the oracle's reading of it through its sources
    // (UniversalRelations.Outlives, SourcesOutlive), once its bounds are complete (RegionBounded: its body is bound, or its call completed
    // it, R1-a), under the judgment's condition (each source under it with its own Condition, the entry rule); a region variable, a region
    // slot or a local input (IsOpenStandIn false; PLAN G1756), is read through ValueIn alone (its candidate in a body that reads it so; a
    // region a body only names stays the region, e-ownf). Removed with PLAN G936's late solve.
    private bool SolvedStatic(BoundOrigin origin, Koto? function, BorrowPattern condition)
    {
        if (RegionOperand(origin) is not { Binder: { } binder } region || !region.IsOpenStandIn || !ReferenceEquals(BodyOwner(binder), function) ||
            !this.RegionBounded(region))
        {
            return false;
        }

        using var relations = this.UniversalRelationsOf(region.Body);
        relations.Close(BoundOrigin.Static, condition);
        return relations.Outlives(origin);
    }

    // An Owned query that also returns its subject's rest (R4-M161): the work that judged it, whose parts are those it found not Proven;
    // none without a work (a context that is not resolved returns before one exists).
    private ConstraintProof ProveOwned(BoundType type, Koto context, out OwnedRest rest)
    {
        var proposition = this.InternConstraint(new(ConstraintKind.Contract, type, contract: this.Library.Owned));
        var scope = this.ConstraintScope(EvaluatedAt(context));
        var proof = this.ProveConstraint(proposition, scope, context);
        rest = new(this.OwnedWork(type, scope, BorrowPattern.None), scope);
        return proof;
    }

    // The work of Owned over `type` at `slot` in `scope`, whose rest a part's walk reads (OwnedMember), read by the key its judge judged
    // (JudgedCapabilityKey, R7-C3 C7); none if no work judged it.
    private CapabilityWork? OwnedWork(BoundType type, BindingScope scope, BorrowPattern slot)
        => this.capabilityNodes.TryGetValue(this.JudgedCapabilityKey(this.InternConstraint(new(ConstraintKind.Contract, type, contract: this.Library.Owned)), scope, slot), out var work) ? work : null;

    private sealed class CapabilityWork(BoundType type, BindingSymbol intrinsic, BindingScope scope, bool derivation, BorrowPattern slot)
    {
        internal BoundType Type { get; } = type;

        internal BindingSymbol Intrinsic { get; } = intrinsic;

        internal BindingScope Scope { get; } = scope;

        internal bool Derivation { get; } = derivation;

        // The Condition of the slot the Type's own Origin stands at (CapabilityKey).
        internal BorrowPattern Slot { get; } = slot;

        // Every work starts with no evidence (SPEC 8.3.3: no coinduction is assumed); its value only rises in the information order.
        internal ConstraintProof Result { get; set; } = ConstraintProof.Unknown;

        // Owned of a Type with structure (SPEC 15.3.5): a cycle of such works alone is coinductive (Binding.AssumeResidual).
        internal bool Coinductive { get; } = intrinsic.Intrinsic == IntrinsicKind.Owned && !type.IsAbstract;

        // In the coinductive step, read as Proven by the other assumed works (Binding.AssumeResidual).
        internal bool Assumed { get; set; }

        internal bool Evaluated { get; set; }

        internal bool Queued { get; set; }

        // Whether its last evaluation's answer depends on an open obligation (Binding.EndAnswer), or it read a work that does (SPEC
        // 8.3.3 Finality): no fact past the outermost request, which returns it to its initial state but keeps this flag until its next
        // evaluation (Binding.ForgetDependentCapabilities), so the erasure's Owned owner reads a forgotten subject as Final (OwnedMember).
        internal bool Depends { get; set; }

        // Whether that dependence is the bound body's binding (Binding.BodyBinding: its evaluation read a local region with no answer yet,
        // R7-O2 A1+A2, Revision 3.2, or a program path's Unknown before the pass's final conformance decision, R7-E3 E3e ruling 20, itself
        // or through a work it read): forgotten past the outermost request with its parts kept, only its
        // verdict not cached (Forget), so the erasure's Owned owner classifies its parts as before (OwnedMember: a refuted leaf first) and
        // its obligation is judged again once the body is bound (JudgeErasedOwned).
        internal bool ReadsBodyBinding { get; set; }

        // What its Unknown (a limit, L) or Error rests on (DECISIONS BU-22): a component summary's site or Error, or a child's it read;
        // settled after the verdicts (Binding.SettleCauses), the least by CauseKey of its own and those of the works it read at its verdict.
        internal ICheckCause? Cause { get; set; }

        // The Cause its last evaluation read from anything but a work; and the works it read (Binding.SettleCauses' inputs). The list is
        // kept across passes, so a warm rebind allocates nothing.
        internal ICheckCause? OwnCause { get; set; }

        internal List<CapabilityWork> Reads { get; } = new();

        // The U fact its Unknown rests on, from the final iteration; never compared (design-r2 Amendment 4). Reset empties it, so a
        // consumer that reads the work before its next evaluation reads none, as in its first epoch (PLAN G949 S1-e).
        internal CallableUnknown? Fact { get; set; }

        // For Owned, the first Origin not proven `static` that a verdict other than Proven rests on, and the parts that are not Proven,
        // from the final iteration; never compared (R4-M161). The list is kept across passes, so a warm rebind allocates nothing.
        internal BoundOrigin? Origin { get; set; }

        internal List<CapabilityPart>? Parts { get; private set; }

        // The limit site its own judgment answers where a Closure's signature is unreadable (CallSignature), its Use the literal (DECISIONS
        // BU-73); kept across passes, so a warm rebind allocates nothing.
        internal ComponentSite? Site { get; set; }

        internal List<CapabilityWork> Dependents { get; } = new();

        internal void Reset()
        {
            this.Forget();
            this.Depends = false;
            this.ReadsBodyBinding = false;
            this.Origin = null;
            this.Parts?.Clear();
        }

        // Its verdict and the facts that rest on it are not kept (Binding.ForgetDependentCapabilities); a work that read the body's binding
        // keeps its parts and Origin, which its next evaluation replaces.
        internal void Forget()
        {
            this.Result = ConstraintProof.Unknown;
            this.Assumed = false;
            this.Evaluated = false;
            this.Queued = false;
            this.Cause = null;
            this.OwnCause = null;
            this.Fact = null;
            this.Reads.Clear();
            this.Dependents.Clear();
            if (!this.ReadsBodyBinding)
            {
                this.Origin = null;
                this.Parts?.Clear();
            }
        }

        // A part read by an Owned judgment, on every path that combines one (G379 R5: a layer's own Origin, a structure's components,
        // Origin parts and call signature, a declaration's Type and Origin arguments and projections, an abstract Type's evidence): one
        // that is not Proven is kept with its member, Origin, Type and the Type's slot; returns the work's Origin so far.
        internal BoundOrigin? Part(int member, ConstraintProof proof, BoundOrigin? origin, BoundOrigin? first, BoundType? type, BorrowPattern slot = default)
        {
            if (proof == ConstraintProof.Proven || this.Intrinsic.Intrinsic != IntrinsicKind.Owned)
            {
                return first;
            }

            (this.Parts ??= new()).Add(new(member, origin, type, slot));
            return first ?? origin;
        }
    }

    // An Owned part that is not Proven: its member (a Components index; a requirement reference's arguments are member 1; an Origin part
    // follows the components, a layer's own Origin first; a Closure's call signature is member Components.Count, which the erasure,
    // judging the environment alone, never reads), its first Origin, and its Type, whose own work at Slot (CapabilityKey) holds its parts
    // (OwnedWork); an Origin part and a limit have none.
    private readonly record struct CapabilityPart(int Member, BoundOrigin? Origin, BoundType? Type, BorrowPattern Slot);

    // An Owned query's subject rest (ProveOwned): the work that judged it (none when no work did) and its scope.
    private readonly record struct OwnedRest(CapabilityWork? Work, BindingScope Scope);

    // SPEC 15.6.5, 15.3.6 (PLAN G1997): whether `origin` is or meets a raw anchor `body` formed while that body is being bound
    // (RegionBounded): a later line can still put a source above it, so StaticOrigin's read of it has no answer yet, as a `var` region's.
    // Each anchor `body` formed that `origin` is or meets, which StaticOrigin reads by its sources (AnchorSources: itself among them, and
    // each anchor that is a source of it, read in turn), is marked as read so (anchorMarks), waiting or not: that reading is the candidate
    // the Constraint proof takes (AnchorReading; DECISIONS R7-M333).
    private bool AnchorWaits(BoundOrigin origin, ExecutableBody body)
    {
        var waits = false;
        for (var i = 0; origin.Kind == OriginKind.Intersection && i < origin.Operands.Count; i++)
        {
            waits |= this.AnchorWaits(origin.Operands[i], body);
        }

        if (origin.Kind != OriginKind.Anchor || !FormedIn(origin, body))
        {
            return waits;
        }

        this.anchorMarks.Add(origin);
        return !this.RegionBounded(origin);
    }

    // StaticOrigin's leaf of HoldsResting: one conjunct's proof against `static` in the judgment's body, or its solved open region. A
    // judging node that is itself a literal (JudgedAt: a function's whole expression body) is a node of that body, so its signature is no
    // premise (proofSubject; PLAN G2245); a work is cached by its Type and scope, so no other subject of the moment is read.
    private readonly struct StaticLeaf(Binding binding, Koto use, ExecutableBody body, Koto? function) : IOriginConjunct
    {
        public bool Holds(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
        {
            var subject = binding.proofSubject;
            binding.proofSubject = use is FunctionKoto { IsAnonymous: true } ? use : null;
            try
            {
                return binding.ProvesOriginOutlives(longer, shorter, use, body, condition) || binding.SolvedStatic(longer, function, condition);
            }
            finally
            {
                binding.proofSubject = subject;
            }
        }
    }
}
