// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// The verdict a capability work records (SPEC 8.3.3, 15.2.3; DECISIONS BU-22, R4-M155, R4-M161), a part of the capability engine.
// - Responsibility: a work's state in the fixpoint (CapabilityWork: its proposition's Type, intrinsic and scope, its Result and Cause,
//   its queue state, its dependents) and the payload its verdict carries: the U fact, and for Owned the first Origin it rests on and each
//   part that is not Proven with its member, Origin and Type (CapabilityPart, recorded through CapabilityWork.Part on every path that
//   combines an Owned verdict); the judgment of one OwnedOrigins Origin against `static` in each borrow pattern of the cases its read
//   varies by and that have the slot it stands at (StaticOrigin); the payload's one reader, an Owned query's rest (ProveOwned with
//   OwnedRest: the subject's work, whose parts the erasure walks through each part's own work, OwnedWork, on the walk's own frames,
//   RefutedLeaf).
// - Inputs: the engine's evaluations (Binding.Capabilities: RequestCapability's dequeue loop writes a work's verdict and payload; the
//   Origin slot of the proof scope in progress, ProofReads.Origin of the channel-owned stack through ScopeReads,
//   Binding.ConstraintValidation.Proofs).
// - Outputs: a work's Result, which the fixpoint compares, its Cause, settled after the verdicts as a function of them, and its payload,
//   which the fixpoint never compares: the erasure's Owned owner reads it, for a call's applicability (SPEC 10.1 step 5,
//   ErasedArgumentsEnvironment) and for the conversion's record (OwnedMember). A part is kept only when it is not Proven, so premises
//   that prove a part leave none.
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
    // bound, one fixed at its call, a region the body carries; R7-O2 A1+A2); a raw anchor the body formed is a region with no
    // candidate, never proven (NeverStatic; the owner's O-822 (B)), and a region a nested signature names stays the
    // region (SPEC 15.3.4); every pattern is read, so the deferral fact is ORed over them, and proven until one fails. The judgment varies
    // by case only where its read takes a per-case value (ValueIn's Cased, published by its one reading): its cases are its definition's
    // (VaryingBinders of the judgment's node's definition, the definition of every region such a read takes), each read at the pattern's
    // numbers alone, as no Condition or position names a binder that does not vary (PairSlotCondition numbers a binder only where it mixes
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
    // An Unknown whose reading met a region with no answer yet (ValueIn's deferral fact) is no verdict: it depends on the body's binding (SPEC
    // 8.3.3 Finality: ReadBodyBinding), and the erasure that asked judges its Owned part once the body is bound (JudgeErasedOwned; the owner's
    // O-471 (a), O-481 (b)); the fact stays set for that asker, and beside a Proven that such a region's bounds recorded so far give
    // (SolvedStatic): a later line may take that one away, so it depends on the body's binding too (EndAnswer), and it is given only to an
    // asker that hands over what is asked again at Final (QuerySite.Owing); any other has the Unknown. A function's scope judges in its body
    // (JudgedAt): its literal stands in the enclosing body, whose `let` regions are not its values (D-862's e-owsin), and its proof is made
    // in the scope's body. A question about the literal's own value is asked in the scope around it (EvaluatedAt).
    // SPEC 10.1: in a selection's view no Origin is known to be `static`, a written `static` neither; what a signature closes is none
    // (BoundOrigin.Closed), and what a declaration requires is answered where its arguments are read (SummaryCapability).
    private ConstraintProof StaticOrigin(BoundOrigin? origin, BindingScope scope, BorrowPattern slot)
    {
        if (scope.ReadsNoOrigin)
        {
            return ReferenceEquals(origin, BoundOrigin.Closed) ? ConstraintProof.Proven : ConstraintProof.Unknown;
        }

        var held = this.readsUnboundedRegion;
        this.readsUnboundedRegion = false;
        var resolved = origin is null ? null : this.ResolveReceiver(this.CompletedOrigin(origin));
        var proven = resolved is not null;
        Koto? rests = null; // the part a pattern that held only by a resting end rests on
        Koto? function = scope.Function; // the function whose body asks, as RegionBody names a body
        if (proven)
        {
            // SPEC 15.3.6, 15.6.1 (PLAN G2990): the body being bound asks, whatever its kind: a module's top-level statements, an accessor and an
            // initializer have no function of their own in their scope, so it is named as RegionBody names a region's. When no body is bound, a
            // question without a function is the second one of top-level statements (the Final loop) or MIR's about an instance's Type, whose
            // Self can hold the Origins of several functions, none of them the instance's (VirtualApplicability): each is read in the function
            // that binds it or forms its region, with that function's premises and cases, its value being final.
            if (function is null && this.formingBody.IsBody)
            {
                function = this.formingBody.Definition?.Declaration is not FunctionKoto ? this.BodyFunction(this.formingBody)
                    : throw new InvalidOperationException("A function's body being bound asked through a scope that is not its own (InternalInvariant; PLAN G2990).");
            }
            else if (function is null && (RegionOperand(resolved!) is { Binder: { } binder } ? BodyOwner(binder) : resolved!.Binder as FunctionKoto) is { } home)
            {
                (function, scope) = (home, this.ConstraintScope(home));
            }

            var definition = Definition(JudgedAt(scope));
            var cases = this.VaryingBinders(definition);
            var (read, cased) = this.ValueIn(resolved!, function, slot & cases.GetValueOrDefault());
            if (cased && cases is null)
            {
                this.readsUnboundedRegion = held;
                return this.ReadVerdict(ConstraintProof.Error, this.NoCaseCause(definition!, scope), null);
            }

            var varying = cased ? cases.GetValueOrDefault() : BorrowPattern.None;

            var use = JudgedAt(scope);
            var body = this.JudgedBody(scope);
            var leaf = new StaticLeaf(this, use, body, function);
            var borrows = slot & varying;
            while (true)
            {
                proven &= !NeverStatic(read, body);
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

                read = this.ValueIn(resolved!, function, borrows).Read;
            }
        }

        if (proven)
        {
            var (varying, borrows) = (this.VaryingBinders(Definition(JudgedAt(scope))) ?? BorrowPattern.None, BorrowPattern.None);
            do
            {
                if ((slot & varying).PresentIn(borrows))
                {
                    this.Take(resolved!, varying, borrows);
                }
            }
            while (!(borrows = borrows.Next(varying)).IsNone);

            this.readsUnboundedRegion |= held;
            return rests is null ? ConstraintProof.Proven : this.ErrorFrom(rests);
        }

        if (this.readsUnboundedRegion)
        {
            this.ReadBodyBinding();
        }

        this.readsUnboundedRegion |= held;
        this.ScopeReads.Origin ??= origin;
        return ConstraintProof.Unknown;
    }

    // SPEC 15.2.3, 15.3.6, 8.3.3 (DECISIONS: G572 U2a, R7-O2 A1+A2): whether a call's open region of the judgment's body (a region with no slot
    // value: J2's waited regions, BU-136's), in `origin` or a meet's operand, is `static`, the oracle's reading of it through its sources
    // (UniversalRelations.Outlives, SourcesOutlive), once its bounds are complete (RegionBounded: its body is bound, or its call completed it,
    // R1-a), where each such region has a candidate (OpensWithoutCandidate; PLAN G2274, G2331), under the judgment's condition (each source
    // under it with its own Condition, the entry rule). A `var` region of that body whose bounds are not complete is read so too, by those
    // recorded so far (none: no answer), for a question that owes its second one (proofOwed; PLAN G2331), else it has no answer yet. While
    // that body is being bound a later line may take either answer away, so ValueIn's read of it leaves the deferral fact beside it
    // (StaticOrigin). A region slot or a local input (PLAN G1756) is read through ValueIn alone (its candidate in a body that reads it so; a
    // region a body only names stays the region, e-ownf). Removed with PLAN G936's late solve.
    private bool SolvedStatic(BoundOrigin origin, Koto? function, BorrowPattern condition)
    {
        if (RegionOperand(origin) is not { Binder: { } binder } region || this.OpensWithoutCandidate(origin, function, condition) ||
            !(region.IsOpenStandIn ? ReferenceEquals(BodyOwner(binder), function) && this.RegionBounded(region)
                : this.proofOwed is not null && this.OwnVarRegion(region, function)))
        {
            return false;
        }

        using var relations = this.UniversalRelationsOf(region.Body);
        relations.Close(BoundOrigin.Static, condition);
        return relations.Outlives(origin);
    }

    // An Owned query that also returns its subject's rest (R4-M161): the work that judged it, whose parts are those it found not Proven;
    // none without a work (a context that is not resolved returns before one exists).
    private ConstraintProof ProveOwned(BoundType type, QuerySite site, out OwnedRest rest)
    {
        var proposition = this.InternConstraint(new(ConstraintKind.Contract, type, contract: this.Library.Owned));
        var scope = this.ConstraintScope(EvaluatedAt(site.Node!));
        var proof = this.ProveConstraint(proposition, scope, site);
        rest = new(this.OwnedWork(type, scope, BorrowPattern.None), scope);
        return proof;
    }

    // The work of Owned over `type` at `slot` in `scope`, whose rest a part's walk reads (OwnedMember), read by the key its judge judged
    // (JudgedCapabilityKey, R7-C3 C7); none if no work judged it.
    private CapabilityWork? OwnedWork(BoundType type, BindingScope scope, BorrowPattern slot)
        => this.capabilityNodes.TryGetValue(this.JudgedCapabilityKey(this.InternConstraint(new(ConstraintKind.Contract, type, contract: this.Library.Owned)), scope, slot), out var work) ? work : null;

    private sealed class CapabilityWork(BoundType type, BindingSymbol intrinsic, BindingScope scope, bool derivation, BorrowPattern slot, bool signature)
    {
        internal BoundType Type { get; } = type;

        internal BindingSymbol Intrinsic { get; } = intrinsic;

        internal IntrinsicContract Row => IntrinsicContract.Of(this.Intrinsic.Intrinsic);

        internal BindingScope Scope { get; } = scope;

        internal bool Derivation { get; } = derivation;

        // The Condition of the slot the Type's own Origin stands at (CapabilityKey).
        internal BorrowPattern Slot { get; } = slot;

        // Whether the Type stands in a callable's call signature, where a projection has one more proof (CapabilityKey).
        internal bool Signature { get; } = signature;

        // Every work starts with no evidence (SPEC 8.3.3: no coinduction is assumed); its value only rises in the information order.
        internal ConstraintProof Result { get; set; } = ConstraintProof.Unknown;

        // A judgment over the components of a Type with structure (SPEC 15.3.5): a cycle of such works alone is coinductive
        // (Binding.AssumeResidual).
        internal bool Coinductive { get; } = !type.IsAbstract && IntrinsicContract.Of(intrinsic.Intrinsic).Components;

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

        // The limit site its own judgment answers where a callable's signature is unreadable (OwnedForm), its Use the definition (DECISIONS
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

        // A part read by an Owned judgment, on every path that combines one (G379 R5: a layer's own Origin, the components and Origin
        // parts of a structure's form (OwnedForm), a declaration's Type and Origin arguments and projections, an abstract Type's evidence): one
        // that is not Proven is kept with its member, Origin, Type and the Type's slot; returns the work's Origin so far.
        internal BoundOrigin? Part(int member, ConstraintProof proof, BoundOrigin? origin, BoundOrigin? first, BoundType? type, BorrowPattern slot = default)
        {
            if (proof == ConstraintProof.Proven || !this.Row.StaticOrigins)
            {
                return first;
            }

            (this.Parts ??= new()).Add(new(member, origin, type, slot));
            return first ?? origin;
        }
    }

    // An Owned part that is not Proven: its member (a component's index in the judged form, OwnedForm; an Origin part follows the
    // components, a layer's own Origin first), its first Origin, and its Type, whose own work at Slot (CapabilityKey) holds its parts
    // (OwnedWork); an Origin part and a limit have none.
    private readonly record struct CapabilityPart(int Member, BoundOrigin? Origin, BoundType? Type, BorrowPattern Slot);

    // An Owned query's subject rest (ProveOwned): the work that judged it (none when no work did) and its scope.
    private readonly record struct OwnedRest(CapabilityWork? Work, BindingScope Scope);

    // SPEC 15.2.3, 15.6.5 (the owner's O-766 (B), O-770 (B2), O-822 (B)): whether `origin` is or meets a raw anchor `body` formed: an inferred
    // region with no candidate, whatever its body's relations put above it, so not `static`. A relation the body requires of it is
    // another question (AnswerRequired): it asks nothing. In a body that carries it, it is a fixed Origin with no premise. The same
    // holds in every body of the Origin that a Closure's inferred result publishes for a region with no candidate (SPEC 15.8.2, 15.3.6: "never
    // replaced by `static`"; FixedByResult; PLAN G1982).
    private static bool NeverStatic(BoundOrigin origin, ExecutableBody body)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (NeverStatic(origin.Operands[i], body))
            {
                return true;
            }
        }

        return FixedByResult(origin) || (origin.Kind == OriginKind.Anchor && FormedIn(origin, body));
    }

    // SPEC 15.2.3 ("in an executable body a local region ... is read there as its candidate"), 15.3.6: whether an open region that `origin` is
    // or meets (a call's, or a `var` region of the body of `function`) has no candidate in the case (HasCandidateByRow), so that it cannot be
    // `static`, though the oracle reads every recorded bound as a source: an own relation gives none (the owner's O-984 (A)), nor do own raw
    // Borrows alone (the owner's O-822 (B)). Nor is it `static` where an own raw anchor is among the sources that take part in its value
    // (ValueSources, a `var` region's LocalRegionSources, in whatever case), which the oracle takes as above `static`: what is held during that anchor may give it a candidate
    // (HasCandidateByRow walks through it), and that candidate is no source here. One Owned reading for a region, open or solved (design
    // 4.4; F's ruling 14).
    private bool OpensWithoutCandidate(BoundOrigin origin, Koto? function, BorrowPattern condition)
    {
        for (var i = 0; i < origin.Operands.Count; i++)
        {
            if (this.OpensWithoutCandidate(origin.Operands[i], function, condition))
            {
                return true;
            }
        }

        if (!origin.IsOpenStandIn && !this.OwnVarRegion(origin, function))
        {
            return false;
        }

        foreach (var source in origin.IsOpenStandIn ? this.ValueSources(origin) : this.LocalRegionSources(origin))
        {
            if (NeverStatic(source.Origin, origin.Body))
            {
                return true;
            }
        }

        return !this.HasCandidateByRow(origin, condition);
    }

    // StaticOrigin's leaf of HoldsResting: one conjunct's proof against `static` in the judgment's body, or its solved open region. A
    // judging node that is itself a literal (JudgedAt: a function's whole expression body) is a node of that body, so its signature is no
    // premise (CallableInstance.Literal; PLAN G2245); a work is cached by its Type and scope, so no other literal of the moment is read.
    private readonly struct StaticLeaf(Binding binding, Koto use, ExecutableBody body, Koto? function) : IOriginConjunct
    {
        public bool Holds(BoundOrigin longer, BoundOrigin shorter, BorrowPattern condition)
            => binding.ProvesOriginOutlives(longer, shorter, use, body, new CallableInstance { Literal = use is FunctionKoto { IsAnonymous: true } literal ? literal : null }, new(condition)) ||
                binding.SolvedStatic(longer, function, condition);
    }
}
