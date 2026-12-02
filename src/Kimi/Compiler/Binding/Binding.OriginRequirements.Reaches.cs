// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

namespace Kimi.Compiler;

// Owns a declaration's reaches (SPEC 15.3.5 S0, S2; PLAN G1466 part 2, its storage half): the stored projections rooted at a slot of the
// declaration that its chains reach (GenericSlot.Reaches), its own (ReachOf, met by the requirement fixed point's layer walk) and those
// an instance passing the slot propagates (Reached's Propagate), under BU-22's cut.
// Input: the requirement fixed point's walk of a declaration's stored Types (RequirementLayer, RequirementPart) at its polarity and
// position; the reaches of the declarations its instances name; the propagation links CollectRequirementEdges records (LinkReaches)
// before any reach is joined.
// Output: GenericSlot.Reaches, each a SlotReach in the declaration's terms.
// Invariants: Reaches only grows within a ComputeOriginRequirements call and is reset with Position (BindSchemas); a reach joins no
// OriginVariance, Position or requirement (part 1's AssociatedProjection row meets its base at sign 0 and Stored); a propagation that
// lengthens a path and lies on a cycle of propagations is not followed, and no path is longer than ProjectionBound (DECISIONS BU-22's
// F5 (a) and bound; design-s F-1 (d)), so a cut reach stays on its slot with its Path ending at the cut; Reached reads no premise and
// no binding.
// Must not substitute a reach except through the instance that propagates it, decide a requirement, or record anything: the cut only
// stops a propagation, reports nothing and records no site; §2.3's reader, where it reads through a cut reach, is the one report site
// (G1466-71, design-s r3.2 R2).
// Temporary: BU-22's Scan and Links stay a second producer of the projections of a formal until F-1's PLAN row moves ComponentSummary
// onto Reaches.
public sealed partial class Binding
{
    private readonly List<(GenericSlot From, GenericSlot To)> reachLinks = []; // The call's links: an own slot passed to an instance's.
    private readonly List<GenericSlot> reachPending = [];
    private readonly HashSet<GenericSlot> reachSeen = [];

    // What an instance's argument meets (r2e.1). Propagate: the walking declaration's own slot or pair target, or a projection rooted at
    // one (S2's last sentence). Abstract: SPEC 8.2.3's abstract Type, whose binding only the premises in scope or a Contract's
    // specification supply (8.15.1). Concrete: a constructed Type, whose binding a declaration states; not read until PLAN G148 (1).
    private enum ReachOutcome : byte
    {
        Propagate,
        Abstract,
        Concrete,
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
}
