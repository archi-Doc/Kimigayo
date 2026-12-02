// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns a declaration's reaches and an instance's judgment of them (SPEC 15.3.5 S0, S2, 8.2.3, 5.7; PLAN G1466 part 2; the owner's O-610
// (A)): the stored projections rooted at a slot of the declaration that its chains reach (GenericSlot.Reaches), its own (ReachOf, met by
// the requirement fixed point's layer walk) and those an instance passing the slot propagates (Reached's Propagate), under BU-22's cut;
// and a slot's range in an instance (GivenRequirement), where a Stored reach binding the slot meets an abstract argument (Reached's
// Abstract), read by one closed fact of the judged Origin's binder's view (Unfixed).
// Input: the requirement fixed point's walk of a declaration's stored Types (RequirementLayer, RequirementPart) at its polarity and
// position; the reaches of the declarations its instances name; the propagation links CollectRequirementEdges records (LinkReaches)
// before any reach is joined; for a judgment, the instance, the slot, the judged Origin bound to it, the judging node and the premises
// of the view ConstraintScope gives (its Parent chain).
// Output: GenericSlot.Reaches, each a SlotReach in the declaration's terms; GivenRequirement, read by the static check, InvalidRawOrigin's
// projected arm and KeptReferents' family keeper; the node pass's one located Unsupported_Kd site (UnfixedSite).
// Invariants: Reaches only grows within a ComputeOriginRequirements call and is reset with Position (BindSchemas); a reach joins no
// OriginVariance, Position or requirement (part 1's AssociatedProjection row meets its base at sign 0 and Stored); a propagation that
// lengthens a path and lies on a cycle of propagations is not followed, and no path is longer than ProjectionBound (DECISIONS BU-22's
// F5 (a) and bound; design-s F-1 (d)), so a cut reach stays on its slot with its Path ending at the cut; Reached reads no premise and
// no binding; Unfixed reads only the view's facts and never answers Refuted; an abstract argument not Unfixed gives the empty range,
// which claims nothing.
// Must not substitute a reach except through the instance that propagates it, or record anything outside UnfixedSite's one record: the
// cut only stops a propagation, reports nothing and records no site, and no reader reads past it (an argument Reached gives Abstract is
// read by Unfixed alone, a Concrete one nowhere until PLAN G148 (1); G1466-71, design-s r3.2 R2); no reader reports for itself, and an
// Unfixed Error rests on the failed premise's record.
// Temporary: BU-22's Scan and Links stay a second producer of the projections of a formal until F-1's PLAN row moves ComponentSummary
// onto Reaches.
public sealed partial class Binding
{
    private readonly List<(GenericSlot From, GenericSlot To)> reachLinks = []; // The call's links: an own slot passed to an instance's.
    private readonly List<GenericSlot> reachPending = [];
    private readonly HashSet<GenericSlot> reachSeen = [];
    private readonly HashSet<BoundType> reachWalked = new(ReferenceEqualityComparer.Instance); // UnfixedSite's walk: each sub-Type once (N4).
    private readonly List<BoundType> reachInstances = [];

    // What an instance's argument meets (r2e.1). Propagate: the walking declaration's own slot or pair target, or a projection rooted at
    // one (S2's last sentence). Abstract: SPEC 8.2.3's abstract Type, whose binding only the premises in scope or a Contract's
    // specification supply (8.15.1). Concrete: a constructed Type, whose binding a declaration states; not read until PLAN G148 (1).
    private enum ReachOutcome : byte
    {
        Propagate,
        Abstract,
        Concrete,
    }

    // SPEC 15.3.5 S2 (design-root §4.2, r2d.1): slot `slot`'s range in `instance` as `judged`, the Origin bound to it, gives it at `site`:
    // the declaration's (RequirementAt), joined with each Stored reach binding the slot whose argument is abstract in the judged Origin's
    // binder's view (AbstractRange); a Propagate argument (S2's last sentence) or a Concrete one (until PLAN G148 (1)) adds nothing, and
    // an empty range claims nothing, as RequirementOf's. Records nothing.
    internal (LoanRequirement Weakest, LoanRequirement Strongest) GivenRequirement(OriginParameter slot, BoundType instance, BoundOrigin judged, QuerySite site)
    {
        var (weakest, strongest) = this.RequirementAt(slot, instance);
        for (var i = 0; i < instance.Symbol!.Schema!.GenericSlots.Count; i++)
        {
            if (this.AbstractArgument(instance, i, slot, judged) is { } argument)
            {
                var (least, most) = this.AbstractRange(argument, judged, site);
                if (least > most)
                {
                    return (LoanRequirement.Uniq, LoanRequirement.None);
                }

                (weakest, strongest) = (Max(weakest, least), Max(strongest, most));
            }
        }

        return (weakest, strongest);
    }

    // r2e.1: what argument `argument` of an instance read in `walking` (the walking declaration's schema; null for a function's judged
    // Origin) meets, by its form only.
    private static ReachOutcome Reached(BoundType argument, DeclarationSchema? walking)
        => IsOwnPart(argument, walking) ? ReachOutcome.Propagate
            : argument.IsAbstractType ? ReachOutcome.Abstract
            : ReachOutcome.Concrete;

    private static bool IsOwnPart(BoundType argument, DeclarationSchema? walking) => RootSlot(argument, walking) is not null;

    // The slot of `walking` that `type` is, or that roots its projection chain; a Semantics argument by its target (BU-22's Scan).
    private static GenericSlot? RootSlot(BoundType type, DeclarationSchema? walking)
    {
        var root = type.Kind == BoundTypeKind.Semantics ? type.Components[0] : type;
        while (root.Kind == BoundTypeKind.AssociatedProjection)
        {
            root = root.Components[0];
        }

        for (var i = 0; walking is not null && root.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection && i < walking.GenericSlots.Count; i++)
        {
            if (ReferenceEquals(walking.GenericSlots[i].Symbol, root.Symbol))
            {
                return walking.GenericSlots[i];
            }
        }

        return null;
    }

    // Design-s N5: the slot a projection reaches, the slot or pair target of `schema` its projection chain is rooted at.
    private static GenericSlot? ReachOf(BoundType type, DeclarationSchema schema)
        => type.Kind == BoundTypeKind.AssociatedProjection ? RootSlot(type, schema) : null;

    // Appends a reach once; whether it is new, the walk's change signal, so the declarations propagating the slot are walked again.
    private static bool JoinReach(GenericSlot slot, SlotReach reach)
    {
        if (slot.Reaches?.Contains(reach) == true)
        {
            return false;
        }

        (slot.Reaches ??= []).Add(reach);
        return true;
    }

    private static OriginVariance VarianceOf(int polarity)
        => polarity == 0 ? OriginVariance.Invariant : polarity > 0 ? OriginVariance.Covariant : OriginVariance.Contravariant;

    // The schema of the declaration binding `judged` (a Type's slot), whose own parts an argument propagates; null for a function's
    // Origin or `static`.
    private static DeclarationSchema? BinderSchema(BoundOrigin judged)
        => judged.Binder?.BoundSymbol is { Kind: BindingSymbolKind.Type, Schema: { } schema } ? schema : null;

    // The links an instance in `schema`'s storage makes: an argument that is an own part of `schema` links its slot to the instance's.
    private void LinkReaches(BoundType type, DeclarationSchema schema)
    {
        if (type.Kind != BoundTypeKind.Constructed || type.Symbol?.Schema is not { } declared)
        {
            return;
        }

        for (var i = 0; i < type.Components.Count && i < declared.GenericSlots.Count; i++)
        {
            if (RootSlot(type.Components[i], schema) is { } slot)
            {
                this.reachLinks.Add((slot, declared.GenericSlots[i]));
            }
        }
    }

    // S2's last sentence: argument `argument` of `instance`, the walking declaration's own part, passes the reaches of the instance's slot
    // `declared` to the slot it is rooted at, each mapped through the instance (its path and family) at the weaker position and the
    // composed variance. BU-22's cut: an argument that is a projection lengthens every path, so where `declared` links back to the
    // argument's slot (a cycle of propagations) the link is not followed, and a path longer than ProjectionBound is not joined; neither
    // records anything.
    private bool PropagateReaches(BoundType instance, GenericSlot declared, BoundType argument, DeclarationSchema schema, int sign, StoragePosition at)
    {
        if (declared.Reaches is not { Count: > 0 } reaches || Reached(argument, schema) != ReachOutcome.Propagate)
        {
            return false;
        }

        var lengthens = (argument.Kind == BoundTypeKind.Semantics ? argument.Components[0] : argument).Kind == BoundTypeKind.AssociatedProjection;
        if (lengthens && this.LinksBack(declared, RootSlot(argument, schema)!))
        {
            return false;
        }

        var changed = false;
        for (var i = 0; i < reaches.Count; i++)
        {
            // A path the instance cannot map rests on its failed argument, whose record is reported.
            var reach = reaches[i];
            if (this.StoredType(reach.Path, instance) is not { } path || ReachOf(path, schema) is not { } slot)
            {
                continue;
            }

            var length = 0;
            for (var step = path; step.Kind == BoundTypeKind.AssociatedProjection; step = step.Components[0])
            {
                length++;
            }

            if (length <= ProjectionBound)
            {
                changed |= JoinReach(slot, new(path, reach.Position < at ? reach.Position : at, VarianceOf(ComposePolarity(sign, reach.Variance))));
            }
        }

        return changed;
    }

    // Whether slot `from` links, through the call's links, back to slot `to` (BU-22's Reaches over the propagation links).
    private bool LinksBack(GenericSlot from, GenericSlot to)
    {
        this.reachPending.Clear();
        this.reachSeen.Clear();
        this.reachPending.Add(from);
        while (this.reachPending.Count != 0)
        {
            var slot = this.reachPending[^1];
            this.reachPending.RemoveAt(this.reachPending.Count - 1);
            if (ReferenceEquals(slot, to))
            {
                return true;
            }

            if (this.reachSeen.Add(slot))
            {
                foreach (var link in this.reachLinks)
                {
                    if (ReferenceEquals(link.From, slot))
                    {
                        this.reachPending.Add(link.To);
                    }
                }
            }
        }

        return false;
    }

    // r2d.5: `instance`'s argument at generic slot `i` (PartsOf's numbering, RequirementPart's) where a Stored reach of the slot binds
    // `slot` (its family names the slot's Origin) and the argument is Abstract in `judged`'s binder's view; otherwise null.
    private BoundType? AbstractArgument(BoundType instance, int i, OriginParameter slot, BoundOrigin judged)
    {
        if (instance.Symbol!.Schema!.GenericSlots[i].Reaches is not { } reaches)
        {
            return null;
        }

        for (var r = 0; r < reaches.Count; r++)
        {
            for (var k = 0; reaches[r].Position == StoragePosition.Stored && k < reaches[r].Family.Count; k++)
            {
                if (ContainsOrigin(reaches[r].Family[k], slot.Origin))
                {
                    var parts = this.PartsOf(instance).Types;
                    return i < parts.Count && Reached(parts[i], BinderSchema(judged)) == ReachOutcome.Abstract ? parts[i] : null;
                }
            }
        }

        return null;
    }

    // SPEC 15.3.5 S2, 8.15.1, 5.7 (O-610 (A); R4-S1; r2g.1): an abstract argument's range in the judged Origin's view, the one premise
    // entry (design-root §2.5: the binder's scope, or the judging node's for `static`). Unfixed (Proven): every admitted binding, (none,
    // uniq). Otherwise the empty range, which claims nothing: outside the whitelist (Unknown) it carries UnfixedSite's located
    // Unsupported_Kd; on a failed premise (Error) it rests on that premise's record.
    private (LoanRequirement Weakest, LoanRequirement Strongest) AbstractRange(BoundType argument, BoundOrigin judged, QuerySite site)
        => this.Unfixed(argument, this.JudgedView(judged, site)) == ConstraintProof.Proven ? (LoanRequirement.None, LoanRequirement.Uniq)
            : (LoanRequirement.Uniq, LoanRequirement.None);

    // Design-root §2.5, §4.2: only `static` has no binder, and it is judged only at its node.
    private BindingScope JudgedView(BoundOrigin judged, QuerySite site)
        => this.ConstraintScope(judged.Binder ?? site.Node ?? throw new InvalidOperationException($"`{judged}` has no binder and no judging node (InternalInvariant)."));

    // SPEC 8.2.3, 8.3.2, 23.1.2 (O-610 (A); r2g.1 with G1466-68's B-1 and B-2): whether the view `view` (ConstraintScope's chain through
    // Parent, as HasTypeIdentity walks it) leaves every family of the abstract argument `argument` unfixed. Only an identity fact fixes a
    // family (8.2.3). Proven: the argument is a Type parameter (a Contract's Self included), and every fact of the view that names it is
    // its own Contract bound `J is C` with no identity clause in C's closure (CarriesIdentity: HoldsIdentity's Clause). Error: a fact the
    // verdict reads is failed: an Error or Unresolved fact (its Types unknown), or a fact naming the argument whose Contract's closure is a
    // rest (8.3.2: undecided), that its environment holds failed (FactFailure) or that lies in an erroneous identity class
    // (IdentityPremiseErrorRead). Unknown: any other argument (a pair target, a projection) or fact. Error returns at once and Unknown is
    // kept, so the answer is independent of the facts' order. Reads no class table and no form; no memo (a premise may fail during the
    // node pass).
    private ConstraintProof Unfixed(BoundType argument, BindingScope view)
    {
        if (argument is not { Kind: BoundTypeKind.Parameter, Symbol: { } parameter })
        {
            return ConstraintProof.Unknown;
        }

        var answer = ConstraintProof.Proven;
        for (var scope = view; scope is not null; scope = scope.Parent)
        {
            if (scope.Constraints is not { } environment)
            {
                continue;
            }

            foreach (var fact in environment.Facts)
            {
                var names = Names(fact, parameter);
                if (fact.Kind is ConstraintKind.Error or ConstraintKind.Unresolved ||
                    (names && (fact is { Kind: ConstraintKind.Contract, Contract.Declaration.BoundSymbol.Contract.HoldsIdentity: IdentityHold.Rest } ||
                        this.FactFailure(environment, fact) is not null || this.IdentityPremiseErrorRead(view, fact.Subject, fact.RequiredType) is not null)))
                {
                    return ConstraintProof.Error;
                }

                if (names && !(fact is { Kind: ConstraintKind.Contract, CarriesIdentity: false, Subject: { Kind: BoundTypeKind.Parameter } subject } &&
                    ReferenceEquals(subject.Symbol, parameter)))
                {
                    answer = ConstraintProof.Unknown;
                }
            }
        }

        return answer;

        static bool Names(BoundConstraint fact, BindingSymbol parameter)
            => fact.Subject?.Names(parameter) == true || fact.RequiredType?.Names(parameter) == true || fact.Contract?.Type?.Names(parameter) == true ||
                (fact.Left is { } left && Names(left, parameter)) || (fact.Right is { } right && Names(right, parameter));
    }

    // Design-root §4.4 (r2b.2, r2c.3 N1-N4): where `node` records its one located Unsupported_Kd, the node pass's only part 2 record: an
    // instance within its Type (at OriginFormationSite) or within a component of a call it holds (at the node), at any depth, with a Stored
    // reach binding a slot whose argument is abstract and whose Unfixed is Unknown in the view of the Origin bound to the slot; null when
    // none is (Proven, or Error, which rests on the premise's record).
    private Koto? UnfixedSite(Koto node, BoundType type)
    {
        this.reachWalked.Clear();
        this.reachInstances.Clear();
        this.CollectReached(type);
        var site = this.UnfixedReach(node) ? OriginFormationSite(node, type) : null;
        for (var ordinal = 0; site is null && CallPlan.Of(this, node, ordinal) is { } call; ordinal++)
        {
            this.CollectReached(call, node);
            site = this.UnfixedReach(node) ? node : null;
        }

        // The scratch is emptied on every exit, so it keeps no Type past the node (a library Type included).
        this.reachWalked.Clear();
        this.reachInstances.Clear();
        return site;
    }

    // R2b.2, N3: the instances with a reach in a call's components, its own walk: a value call's signature, or each input (the receiver
    // and omitted defaults included) and the result of the callee's declared signature under the call's substitution, formed inside the
    // node's query site, and only where the declared signature holds an instance with a reach.
    private void CollectReached(CallPlan call, Koto node)
    {
        this.reachWalked.Clear();
        this.reachInstances.Clear();
        if (call.Kind == CalleeKind.Value)
        {
            this.CollectReached(call.Signature);
            return;
        }

        if (call.Target is not { Declaration: FunctionKoto declaration } target)
        {
            return;
        }

        // The declared signature as written (its result, and each parameter's written Type; one not bound may hold one): a synthesized
        // callee such as `$abort` declares no parameter symbol for Signature to read, and holds no instance with a reach.
        var unbound = false;
        if (this.types.Signature(target, null, -1, out var count) is { } result)
        {
            this.CollectReached(result);
        }

        for (var slot = 0; slot < count; slot++)
        {
            if (declaration.Parameters[slot].Type?.BoundType is { } declared)
            {
                this.CollectReached(declared);
            }
            else
            {
                unbound = true;
            }
        }

        if (this.reachInstances.Count == 0 && !unbound)
        {
            return;
        }

        this.reachWalked.Clear();
        this.reachInstances.Clear();
        var subst = this.types.SubstOf(call);
        var frame = this.OpenQuerySite(node);
        for (var slot = -1; slot < count; slot++)
        {
            if (this.types.Signature(target, subst, slot, out _) is { } formed)
            {
                this.CollectReached(formed);
            }
        }

        this.CloseQuerySite(frame);
    }

    // N4: each instance within `type`, at any depth and once, whose declaration has a reach.
    private void CollectReached(BoundType type)
    {
        if (!this.reachWalked.Add(type))
        {
            return;
        }

        for (var i = 0; type.Symbol?.Schema is { } schema && i < schema.GenericSlots.Count; i++)
        {
            if (schema.GenericSlots[i].Reaches is { Count: > 0 })
            {
                this.reachInstances.Add(type);
                break;
            }
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.CollectReached(type.Components[i]);
        }
    }

    // Whether a collected instance has a slot whose bound Origin's view leaves an abstract reached argument Unknown (Unfixed).
    private bool UnfixedReach(Koto node)
    {
        foreach (var instance in this.reachInstances)
        {
            var schema = instance.Symbol!.Schema!;
            for (var k = 0; k < schema.Origins.Count && k < instance.OriginArguments.Count; k++)
            {
                for (var i = 0; i < schema.GenericSlots.Count; i++)
                {
                    if (this.AbstractArgument(instance, i, schema.Origins[k], instance.OriginArguments[k]) is { } argument &&
                        this.Unfixed(argument, this.JudgedView(instance.OriginArguments[k], node)) == ConstraintProof.Unknown)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
