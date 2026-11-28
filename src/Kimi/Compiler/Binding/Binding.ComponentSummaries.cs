// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using Kimi.Compiler.Parsing;

namespace Kimi.Compiler;

// Owns the per-declaration component summaries (SPEC 15.2.3, 15.2.4, 15.3.5; DECISIONS BU-22): for each struct or enum, what its storage
// adds, in its own formals, to an instance's Owned and Transferable beyond the instance's Type and Origin arguments (Transferable's half:
// two exclusion bits and the object layers, no site of its own), as the least fixed point over the declarations one solve reaches, in one
// walk for both; the judgment of a nominal instance through it (the asked intrinsic's fields: SummaryFields); the sites of the located
// Unsupported_Kd a summary decides (a projection family, F5 (a); the bound; the owner's option 2 for a pair parameter), each a limit (L)
// a proof carries until its answer is settled (EndProof), and the cause a summary's Error rests on (ICheckCause): the stored Type it
// reads that failed, that Type's failed operand context, or the hops of a conformance resolution that re-entered itself (SPEC 8.3.3;
// the steps tested are those the hops resolved, so a step resolved through an identity premise is walked, never a re-entry; DECISIONS
// BU-22, BU-76), with the site of the stored Type read there, whose Unsupported_Kd a use takes when no hop clause failed (ReentrySite).
// Input: a declaration's stored shape (AdtDef.Types) with its Binding states; the Owned and Transferable leaves (TryLeafCapability); the
// catalog's raw exception (KimiLibraryCatalog.IsRawExempt); the summaries of the declarations its storage names; ContractType's answer
// and hops, each with the step it resolved, for a mapped projection whose base is not abstract; the premise facts DirectTarget's
// FormsUnder reads for a whole in a pair slot, each a settled symbolic work.
// Output: Summary; SummaryCapability, Owned or Transferable of D<A, o>, which rests on StorageFormation, the formation of the constrained
// instances D's storage writes and names, judged once per declaration in its formals (InstanceFormation); the sites a settled proof
// needed, which Binding.Check publishes (FailNeededSites, PublishSites).
// Invariants: storage is walked in the declaration's formals and never instantiated; a summary's projection is based at a formal or the
// pair target of its declaration, and a layer's target is a formal, the pair target or one of its projections; Transferable's half
// writes no fact Owned reads; no node is a Proven leaf for one structural intrinsic while the other descends there; a summary belongs
// to one capability epoch (ClearCapabilityResults ends it); the declarations one solve reaches are iterated together from no exclusion
// to their least fixed point, which a family cut keeps finite; a warm rebind allocates nothing; a nested definition's inherited
// arguments are parts (InheritedArguments), except for a definition the declaration D's own instance holds, read in D's formals: it
// inherits only D's slots and static (SPEC 6.3.3), which the instance's own arguments already are, so storage adds nothing for them
// (InheritedArguments' withheld answer is for a Type read outside its frame, which a summary's walk in D's formals never is).
// Must not instantiate storage, decide Copy, re-derive a leaf rule, record a Language error or cap a result silently.
public sealed partial class Binding
{
    // A projection of more steps makes its summary a family site too (F-a: a conformance binding can lengthen a projection with no
    // projection link); it only yields the located Unsupported_Kd, never a verdict (DECISIONS BU-22).
    private const int ProjectionBound = 64;

    private readonly Dictionary<BindingSymbol, ComponentSummary> summaries = new(ReferenceEqualityComparer.Instance);
    private readonly List<ComponentSummary> summarySet = []; // The declarations the solve in progress reaches, in discovery order.
    private readonly List<ComponentSite> neededSites = [];
    private readonly List<(ComponentSummary Summary, int Slot)> linkPending = [];
    private readonly HashSet<(ComponentSummary Summary, int Slot)> linkSeen = [];
    private readonly TypeMemo<BoundType, bool> summaryParts = new(); // The parts one summary walk met.
    private readonly TypeMemo<BoundType, bool> scannedParts = new(); // The parts one storage scan met.
    private readonly List<BoundType> resolvingSteps = []; // The steps the walk in progress resolved through conformance hops.
    private int summaryEpoch;
    private bool solvingSummaries;

    // Whether a pair argument's outer Semantics, and so its target, is unknown in D's formals; D's own pair whole maps to D's target.
    private static bool OuterUnknown(BoundType argument)
        => argument.Kind is BoundTypeKind.TargetProjection or BoundTypeKind.AssociatedProjection ||
            argument is { Kind: BoundTypeKind.Parameter, Symbol.Kind: not BindingSymbolKind.SemanticsTarget };

    // A stored Type's own Type: a Field's annotation, or an inferred Property's.
    private static BoundType? StoredTypeOf(Koto stored) => stored.BoundType ?? (stored as PropertyKoto)?.BoundSymbol?.Type;

    // The one place that names a summarized intrinsic's fields (SPEC 8.7.1's closed set): its exclusion bits and its layer obligations.
    private static (bool Excluded, List<BoundType>? Layers) SummaryFields(ComponentSummary summary, IntrinsicKind intrinsic) => intrinsic switch
    {
        IntrinsicKind.Owned => (summary.ExcludesOwned, null),
        IntrinsicKind.Transferable => (summary.ExcludesTransferable || summary.TransferableRaw, summary.Layers),
        _ => throw new InvalidOperationException($"{intrinsic} has no component summary fields (InternalInvariant)."),
    };

    // Owned or Transferable of D<A, o> (SPEC 15.2.3, 15.2.4): Error absorbs, then Refuted, then a site (L), then Unknown. An Error rests on
    // the stored Type that decided it, a site's Unknown on the site (ReadVerdict). Each Type argument (member i), Origin argument (under
    // StaticOrigins), projection and layer, in that numbering, is a part (CapabilityWork.Part); what the summary decides in D's formals is
    // no part of an instance.
    private ConstraintProof SummaryCapability(CapabilityWork work, DeclarationContainerKoto container)
    {
        if (container.BoundSymbol is not { Adt: not null } symbol)
        {
            return ConstraintProof.Unknown;
        }

        var summary = this.Summary(symbol);
        if (summary.Error)
        {
            return this.ReadVerdict(ConstraintProof.Error, summary, null);
        }

        var row = IntrinsicContract.Of(work.Intrinsic.Intrinsic);
        var (excluded, layers) = SummaryFields(summary, work.Intrinsic.Intrinsic);
        var result = excluded ? ConstraintProof.Refuted : summary.Unresolved ? ConstraintProof.Unknown : ConstraintProof.Proven;
        var types = work.Type.Components;
        IReadOnlyList<BoundOrigin> origins = row.StaticOrigins ? work.Type.OriginArguments : []; // SPEC 15.2.4: no Origin test.
        for (var i = 0; i < types.Count; i++)
        {
            // Every complete Type argument is retained, including unused and inherited slots.
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var proof = this.RequestCapability(types[i], work.Intrinsic, work.Scope, QuerySite.Nested);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(i, proof, this.ScopeReads.Origin, saved, types[i]);
        }

        for (var i = 0; i < origins.Count; i++)
        {
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var proof = this.StaticOrigin(origins[i], work.Scope);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(types.Count + i, proof, this.ScopeReads.Origin, saved, null);
        }

        var obligations = summary.Projections.Count + (layers?.Count ?? 0);
        for (var i = 0; i < obligations; i++)
        {
            // A projection of D, then a mapped object layer F/X[A] (SPEC 15.2.4: a base-object view refutes): each is judged at the use as a
            // proposition, whose intake normalizes a concrete-rooted projection (J1).
            var saved = this.ScopeReads.Origin;
            this.ScopeReads.Origin = null;
            var stored = this.StoredType(i < summary.Projections.Count ? summary.Projections[i] : layers![i - summary.Projections.Count], work.Type);
            var proof = stored is null ? ConstraintProof.Unknown
                : this.ProveConstraint(this.InternConstraint(new(ConstraintKind.Contract, stored, contract: work.Intrinsic)), work.Scope, QuerySite.Nested);
            result = CombineProof(result, proof, true);
            this.ScopeReads.Origin = work.Part(types.Count + origins.Count + i, proof, this.ScopeReads.Origin, saved, stored);
        }

        if (result == ConstraintProof.Proven)
        {
            // The declaration's stored instances are formed once, in its formals (StorageFormation). The instance judged adds only its own
            // formation (InstanceCapability), which proves the declaration's Constraints at its arguments (SPEC 8.6.1, 8.3.3 Finality).
            result = this.RequestCapability(this.SelfType(symbol), work.Intrinsic, this.ConstraintScope(container), QuerySite.Nested, derivation: true);
        }

        return summary.Sites.Count != 0 && result is ConstraintProof.Proven or ConstraintProof.Unknown
            ? this.ReadVerdict(ConstraintProof.Unknown, summary.Sites[0], null) : result;
    }

    // Owned's derivation work of a declaration, as Copy's is its declaration's (ComputeCapability): the formation of each constrained
    // instance its storage writes, as written, under its own premises, and that of each declaration its storage names (SPEC 15.3.5
    // Fixed points: once per declaration, in its own Type parameters, never by expanding instantiations; SPEC 8.3.1: storage that
    // writes a Type not shown valid is no evidence). The engine's fixed point covers recursive storage, non-regular included, and an
    // instance whose formation reads an open obligation leaves the work Pending (SPEC 8.3.3).
    private ConstraintProof StorageFormation(CapabilityWork work, BindingSymbol declaration)
    {
        var summary = this.Summary(declaration);
        var result = ConstraintProof.Proven;
        for (var i = 0; i < summary.Instances.Count; i++)
        {
            result = CombineProof(result, this.InstanceFormation(summary.Instances[i], work.Scope, QuerySite.Nested), true);
        }

        for (var i = 0; i < summary.Components.Count; i++)
        {
            var component = summary.Components[i].Declaration;
            result = CombineProof(result, this.RequestCapability(this.SelfType(component), work.Intrinsic, this.ConstraintScope(component.Declaration), QuerySite.Nested, derivation: true), true);
        }

        return result;
    }

    // SPEC 23.1.1 (DECISIONS BU-76, BU-81): each site a settled proof needed fails its stored Type: in Binding.Check's Final prologue,
    // where a derived use held on it is settled, and again after the producers' loop for the sites its checks needed. The counting
    // records and counts that Use once, as PublishNeededLimits' limits.
    private void FailNeededSites()
    {
        for (var i = 0; this.capabilityMode == BindingMode.Final && i < this.neededSites.Count; i++)
        {
            this.Fail(this.neededSites[i].Use, BindingFailure.Unsupported);
        }
    }

    private void ClearNeededSites()
    {
        foreach (var site in this.neededSites)
        {
            site.Needed = false;
        }

        this.neededSites.Clear();
    }

    private ComponentSummary Summary(BindingSymbol declaration)
    {
        if (!this.summaries.TryGetValue(declaration, out var summary))
        {
            this.summaries.Add(declaration, summary = new(declaration));
        }

        if (summary.Epoch != this.summaryEpoch)
        {
            if (this.solvingSummaries)
            {
                this.Discover(summary); // A conformance binding named a declaration no written storage of the solve names.
            }
            else
            {
                this.SolveSummaries(summary);
            }
        }

        return summary;
    }

    private void SolveSummaries(ComponentSummary root)
    {
        var set = this.summarySet;
        this.solvingSummaries = true;
        try
        {
            this.Discover(root);
            var marked = 0;
            for (var changed = true; changed;)
            {
                changed = false;
                var count = set.Count;
                if (marked != count)
                {
                    this.MarkFamilies();
                    marked = count;
                }

                for (var i = count - 1; i >= 0; i--)
                {
                    changed |= this.WalkSummary(set[i]);
                }

                changed |= set.Count != count;
            }
        }
        finally
        {
            this.solvingSummaries = false;
            this.resolvingSteps.Clear();
            set.Clear();
        }
    }

    // Adds a declaration and every declaration its written storage names, transitively, at the bottom (no exclusion), with their
    // projection links: (D, i) -> (E, j) when D's storage names E with argument j equal to D's formal i, after one layer, extended by
    // projection steps.
    private void Discover(ComponentSummary root)
    {
        var set = this.summarySet;
        var start = set.Count;
        root.Reset(this.summaryEpoch);
        set.Add(root);
        for (var i = start; i < set.Count; i++)
        {
            var summary = set[i];
            var types = summary.Declaration.Adt!.Types;
            for (var t = 0; t < types.Count; t++)
            {
                if (types[t].BindingState != BindingState.Invalid && StoredTypeOf(types[t]) is { } stored)
                {
                    this.Scan(summary, stored, t, this.scannedParts.Begin(this.storageVersion));
                }
            }
        }
    }

    private void Scan(ComponentSummary summary, BoundType type, int stored, uint query)
    {
        if (this.scannedParts.TryGet(type, query, out _))
        {
            return;
        }

        this.scannedParts.Set(type, query, true);
        if (type.Kind is not (BoundTypeKind.Array or BoundTypeKind.Dictionary) && type.Symbol is { Adt: not null } declaration &&
            declaration.Declaration is DeclarationContainerKoto)
        {
            if (!this.summaries.TryGetValue(declaration, out var named))
            {
                this.summaries.Add(declaration, named = new(declaration));
            }

            if (named.Epoch != this.summaryEpoch)
            {
                named.Reset(this.summaryEpoch);
                this.summarySet.Add(named);
            }

            for (var j = 0; j < type.Components.Count; j++)
            {
                var argument = type.Components[j].Kind == BoundTypeKind.Semantics ? type.Components[j].Components[0] : type.Components[j];
                var root = argument;
                while (root.Kind == BoundTypeKind.AssociatedProjection)
                {
                    root = root.Components[0];
                }

                if (root.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection && root.Symbol is { } formal &&
                    ContainerSlot(summary.Declaration.Declaration, formal) is >= 0 and var slot)
                {
                    summary.Links.Add(new(slot, named, j, argument.Kind == BoundTypeKind.AssociatedProjection, stored));
                }
            }
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.Scan(summary, type.Components[i], stored, query);
        }
    }

    // F5 (a): a projection link on a cycle of links makes a projection family. Its target's projections are not mapped (the cut), and
    // the stored Type naming the link is the site; readers meet it through the summaries they read.
    private void MarkFamilies()
    {
        foreach (var summary in this.summarySet)
        {
            foreach (var link in summary.Links)
            {
                if (link.Projection && this.Reaches(link.To, link.Index, summary, link.From))
                {
                    link.To.Family = true;
                    this.AddSite(summary, link.Stored);
                }
            }
        }
    }

    private bool Reaches(ComponentSummary from, int slot, ComponentSummary to, int target)
    {
        this.linkPending.Clear();
        this.linkSeen.Clear();
        this.linkPending.Add((from, slot));
        while (this.linkPending.Count != 0)
        {
            var (summary, index) = this.linkPending[^1];
            this.linkPending.RemoveAt(this.linkPending.Count - 1);
            if (ReferenceEquals(summary, to) && index == target)
            {
                return true;
            }

            if (summary.Epoch == this.summaryEpoch && this.linkSeen.Add((summary, index)))
            {
                foreach (var link in summary.Links)
                {
                    if (link.From == index)
                    {
                        this.linkPending.Add((link.To, link.Index));
                    }
                }
            }
        }

        return false;
    }

    // One walk of a declaration's storage, adding what it finds; the iteration repeats while any summary of the solve grows.
    private bool WalkSummary(ComponentSummary summary)
    {
        var before = (summary.ExcludesOwned, summary.ExcludesTransferable, summary.TransferableRaw, summary.Error, summary.Unresolved, summary.Family, summary.Projections.Count, summary.Layers.Count, summary.Sites.Count);
        var types = summary.Declaration.Adt!.Types;
        var query = this.summaryParts.Begin(this.storageVersion);
        for (var t = 0; t < types.Count; t++)
        {
            // As the stored walk judged an instantiated Field: Invalid is Error, an unbound or unresolved one Unknown.
            if (types[t].BindingState == BindingState.Invalid)
            {
                summary.Fail(types[t]);
            }
            else if (StoredTypeOf(types[t]) is not { } stored)
            {
                summary.Unresolved = true;
            }
            else if (this.OperandContexts(stored) is var (invalid, unresolved) && (invalid || unresolved))
            {
                summary.Unresolved |= !invalid;
                if (invalid)
                {
                    summary.Fail(this.InvalidOperandContext(stored)!); // OperandContexts' walk and predicate: an Invalid node.
                }
            }
            else
            {
                this.Walk(summary, stored, t, query);
            }
        }

        return before != (summary.ExcludesOwned, summary.ExcludesTransferable, summary.TransferableRaw, summary.Error, summary.Unresolved, summary.Family, summary.Projections.Count, summary.Layers.Count, summary.Sites.Count);
    }

    // A component of D's storage, as the capability engine decomposes Owned and Transferable (StructuralCapability), in D's formals: one
    // visit asks both leaves and descends while either is undecided; the parts are OwnedOrigins' components for both. Invariant: no
    // node is a Proven leaf for one while the other descends there (a Refuted leaf's bit absorbs, so a descent below it decides nothing).
    private void Walk(ComponentSummary summary, BoundType type, int stored, uint query)
    {
        if (this.summaryParts.TryGet(type, query, out _))
        {
            return;
        }

        this.summaryParts.Set(type, query, true);
        var owned = this.TryLeafCapability(type, IntrinsicKind.Owned, out var leaf);
        var transferable = this.TryLeafCapability(type, IntrinsicKind.Transferable, out var other);
        if (owned != transferable && (owned ? leaf : other) == ConstraintProof.Proven)
        {
            throw new InvalidOperationException($"`{type}` is a Proven leaf for one structural intrinsic while the other descends (InternalInvariant).");
        }

        summary.ExcludesOwned |= owned && leaf == ConstraintProof.Refuted; // An Owned leaf is never Error.
        if (transferable && other == ConstraintProof.Refuted)
        {
            // SPEC 15.2.4: a raw pointer in storage is the raw bit, which a declaration the raw exception names never sets.
            if (type is { Kind: BoundTypeKind.Semantics, Semantics: SemanticsKind.Raw })
            {
                summary.TransferableRaw |= !KimiLibraryCatalog.IsRawExempt(summary.Declaration);
            }
            else
            {
                summary.ExcludesTransferable = true;
            }
        }

        if (owned && transferable)
        {
            return;
        }

        if (type.Kind == BoundTypeKind.AssociatedProjection)
        {
            this.WalkProjection(summary, type, stored, query);
            return;
        }

        if (type.Kind is BoundTypeKind.Parameter or BoundTypeKind.TargetProjection)
        {
            return; // A formal or the pair target: required as a Type argument.
        }

        if (JudgedByDeclaration(type))
        {
            if (type.Symbol!.Adt is null)
            {
                summary.Unresolved = true;
                return;
            }

            if (type.Components.Count != 0 && type.Symbol!.Declaration is DeclarationContainerKoto { ConstraintNodes.Count: > 0 })
            {
                summary.AddInstance(type);
            }

            this.WalkComponent(summary, type, stored, query);
            return;
        }

        // A nested definition's inherited arguments are parts (InheritedArguments); a withheld instance is the located limit at the
        // stored Type. A definition this declaration's own instance holds, in its identity, adds nothing (the contract's invariant).
        var own = type is { Kind: BoundTypeKind.Closure or BoundTypeKind.FunctionItem, InstanceContext: null, Symbol: { } nested } &&
            ReferenceEquals(this.types.EnclosingDeclaration(nested), summary.Declaration);
        if ((own ? BoundType.Unit : this.InheritedArguments(type)) is not { } inherited)
        {
            this.AddSite(summary, stored);
            return;
        }

        foreach (var (part, _, _) in new CapabilityParts(type, inherited))
        {
            if (part is not null)
            {
                this.Walk(summary, part, stored, query); // An Origin part is judged by the capability proof (StaticOrigin), not summarized.
            }
        }

        if (!transferable && type is { Kind: BoundTypeKind.Semantics, Semantics: >= SemanticsKind.Obj and <= SemanticsKind.ObjUniq })
        {
            this.RecordLayer(summary, type);
        }
    }

    // SPEC 15.2.4: an object layer F/X its node left undecided, after X's walk: X a formal, the pair target or one of Projections(D) (the
    // walk kept it; past the bound or cut it is a site, which decides both) joins Layers(D), judged at each use; a concrete-rooted
    // projection is judged over its resolution at once (a base-object view refutes; an unresolved answer or a re-entry is already the
    // descent's Unresolved or Error, shared), and one resolving to D's abstract Type is that Type's layer F/X'.
    private void RecordLayer(ComponentSummary summary, BoundType layer)
    {
        var target = layer.Components[0];
        var root = target;
        while (root.Kind == BoundTypeKind.AssociatedProjection)
        {
            root = root.Components[0];
        }

        if (target.Kind == BoundTypeKind.AssociatedProjection && !root.IsAbstract)
        {
            var resolved = this.ContractTypeAnswer(target, this.ConstraintScope(summary.Declaration.Declaration)).Image;
            if (!resolved.IsAbstract)
            {
                summary.ExcludesTransferable |= this.TryLeafCapability(resolved, IntrinsicKind.Sealed, out var sealedness) && sealedness == ConstraintProof.Refuted;
                return;
            }

            (target, layer) = (resolved, this.types.Reference(layer.Semantics, resolved, layer.Origin)); // Resolved to D's own abstract Type.
        }

        if (target.IsProofDecided && (target.Kind != BoundTypeKind.AssociatedProjection || summary.Projections.Contains(target)) &&
            !summary.Layers.Contains(layer))
        {
            summary.Layers.Add(layer);
        }
    }

    // E's layers under E's arguments (SPEC 15.2.4): one over a formal or the pair target at once, one over a projection of E (over) only
    // where the projection loop walks that projection's image; an image that cannot be formed records nothing (E<B>'s formation then
    // fails for both intrinsics).
    private void MapLayers(ComponentSummary summary, ComponentSummary component, BoundType? over, BoundType type, int stored, uint query)
    {
        var count = component.Layers.Count;
        for (var i = 0; i < count; i++)
        {
            var target = component.Layers[i].Components[0];
            if ((over is null ? target.Kind != BoundTypeKind.AssociatedProjection : ReferenceEquals(target, over)) &&
                this.StoredType(component.Layers[i], type) is { } image)
            {
                this.Walk(summary, image, stored, query);
            }
        }
    }

    // A nominal component E<B>: E's bits and sites, each Bj, and E's projections and layers mapped through [E's formals -> B] unless E is
    // cut (its family site decides both). E's raw bit is D's unless the raw exception names D.
    private void WalkComponent(ComponentSummary summary, BoundType type, int stored, uint query)
    {
        var component = this.Summary(type.Symbol!);
        summary.ExcludesOwned |= component.ExcludesOwned;
        summary.ExcludesTransferable |= component.ExcludesTransferable;
        summary.TransferableRaw |= component.TransferableRaw && !KimiLibraryCatalog.IsRawExempt(summary.Declaration);
        summary.Unresolved |= component.Unresolved;
        if (component.Error)
        {
            summary.Fail(component);
        }

        for (var i = 0; i < component.Sites.Count; i++)
        {
            summary.AddSite(component.Sites[i]);
        }

        if (!ReferenceEquals(component, summary) && !summary.Components.Contains(component))
        {
            summary.Components.Add(component);
        }

        for (var i = 0; i < type.Components.Count; i++)
        {
            this.Walk(summary, type.Components[i], stored, query);
        }

        if (!component.Family)
        {
            this.MapLayers(summary, component, null, type, stored, query);
        }

        var count = component.Family ? 0 : component.Projections.Count;
        for (var i = 0; i < count; i++)
        {
            var projection = component.Projections[i];
            var pair = projection;
            while (pair.Kind == BoundTypeKind.AssociatedProjection)
            {
                pair = pair.Components[0];
            }

            // Option 2 (owner, 2026-10-21): a pair target maps exactly only under a known outer Semantics: not for D's plain formal, its
            // pair target passed whole (a peel) or a projection; then the obligation is not recorded and the stored Type is a site.
            if (pair is { Kind: BoundTypeKind.TargetProjection, Symbol: { Kind: BindingSymbolKind.SemanticsTarget } target } &&
                ContainerSlot(type.Symbol!.Declaration, target) is >= 0 and var slot && slot < type.Components.Count && OuterUnknown(type.Components[slot]))
            {
                this.AddSite(summary, stored);
                continue;
            }

            if (this.StoredType(projection, type) is { } mapped)
            {
                this.Walk(summary, mapped, stored, query);
                this.MapLayers(summary, component, projection, type, stored, query);
            }
            else
            {
                summary.Unresolved = true;
            }
        }
    }

    // A projection based at D's formal or pair target is an obligation of D; one with a base that is not abstract is resolved under D's
    // premises, by a conformance binding or an identity premise, and walked; the steps its hops resolved through a conformance are
    // tested for re-entry, and a step resolved through an identity premise is walked untested.
    private void WalkProjection(ComponentSummary summary, BoundType projection, int stored, uint query)
    {
        var root = projection.Components[0];
        var length = 1;
        while (root.Kind == BoundTypeKind.AssociatedProjection)
        {
            root = root.Components[0];
            length++;
        }

        if (root.IsAbstract)
        {
            if (length > ProjectionBound)
            {
                summary.Family = true; // F-a's closure: the located Unsupported_Kd at the stored Type, never a verdict.
                this.AddSite(summary, stored);
            }
            else if (!summary.Projections.Contains(projection))
            {
                summary.Projections.Add(projection);
            }

            return;
        }

        (var resolved, var hops, _) = this.ContractTypeAnswer(projection, this.ConstraintScope(summary.Declaration.Declaration));
        if (resolved.Kind == BoundTypeKind.AssociatedProjection && ReferenceEquals(resolved, projection))
        {
            summary.Unresolved = true; // No conformance binding resolves it: Unknown, as an unresolved stored Type is.
            return;
        }

        if (hops is null)
        {
            // SPEC 8.2.3 (DECISIONS BU-22): an answer whose outer step is resolved through an identity premise has no hops; it is walked
            // untested, with any growth through an inner conformance. A scope's premise identities are finitely many, and a Contract's
            // own are bounded by SPEC 8.3.3 (unbounded growth through them fails the Contract, and the walk then reads a failed operand
            // context); an outer step left unresolved ends the walk as Unknown.
            this.Walk(summary, resolved, stored, query);
            return;
        }

        if (this.Reenters(hops))
        {
            // SPEC 8.3.3: a step a hop resolved re-enters a conformance binding the walk is resolving through, at a deeper instance: a
            // conformance of the resolution revisits itself and fails with its own record. Error, never a cap, resting on the hops
            // ContractType resolved through (DECISIONS BU-76); only a hop's step is tested, so an identity step of the chain never is.
            // The depth test is no proof of growth: when no hop clause fails, the use rests on the stored Type's site (DECISIONS BU-22).
            summary.Fail(hops.Use, hops.Next, this.OwnSite(summary, stored));
            return;
        }

        var depth = this.resolvingSteps.Count;
        for (var hop = hops; hop is not null; hop = hop.Inner)
        {
            this.resolvingSteps.Add(hop.Step);
        }

        this.Walk(summary, resolved, stored, query);
        this.resolvingSteps.RemoveRange(depth, this.resolvingSteps.Count - depth);
    }

    // Whether a hop's step re-enters a step the walk is resolving through: the same associated Type on the same root declaration at a
    // deeper instance (SPEC 8.3.3). The hops of one answer are not compared with each other: one answer's nesting is the projection's
    // finite syntax.
    private bool Reenters(ResolutionHops hops)
    {
        for (var hop = hops; hop is not null; hop = hop.Inner)
        {
            var root = hop.Step.Components[0];
            foreach (var outer in this.resolvingSteps)
            {
                if (ReferenceEquals(outer.Symbol, hop.Step.Symbol) && ReferenceEquals(outer.Components[0].Symbol, root.Symbol) &&
                    root.Height > outer.Components[0].Height)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private void AddSite(ComponentSummary summary, int stored) => summary.AddSite(this.OwnSite(summary, stored));

    // The site of a stored Type of the declaration, reused across passes.
    private ComponentSite OwnSite(ComponentSummary summary, int stored)
    {
        var types = summary.Declaration.Adt!.Types;
        if (summary.OwnSites.Length != types.Count)
        {
            summary.OwnSites = new ComponentSite?[types.Count];
        }

        var site = summary.OwnSites[stored] ??= new(this.neededSites);
        site.Use = types[stored];
        return site;
    }

    // A link of the projection-link graph: D's formal From reaches argument Index of To, through projection steps when Projection.
    private readonly record struct ComponentLink(int From, ComponentSummary To, int Index, bool Projection, int Stored);

    // A summary is the cause its Error rests on: the node the walk read that decided it (a stored Type or its operand context), or the
    // hops of a resolution that re-entered itself, whose candidates the summary carries with the re-entry's site (DECISIONS BU-76).
    private sealed class ComponentSummary(BindingSymbol declaration) : ICheckCause
    {
        public Koto Use { get; private set; } = null!;

        public ICheckCause? Next { get; private set; }

        public ICheckCause? ReentrySite { get; private set; }

        internal BindingSymbol Declaration { get; } = declaration;

        internal int Epoch { get; private set; } = -1;

        internal bool ExcludesOwned { get; set; }

        // SPEC 15.2.4: an excluding leaf other than raw (rc, Weak of rc, a common Function Type, a base-object view) in its storage or a
        // component's.
        internal bool ExcludesTransferable { get; set; }

        // SPEC 15.2.4: a raw pointer in its storage or a component's, never set in a declaration the raw exception names (RawExempt).
        internal bool TransferableRaw { get; set; }

        internal bool Error { get; private set; }

        internal bool Unresolved { get; set; }

        // A projection family member (F5 (a)) or past the bound: its projections are not mapped by its readers.
        internal bool Family { get; set; }

        internal List<BoundType> Projections { get; } = [];

        // Transferable's object layers F/X in its formals (SPEC 15.2.4), X a formal, the pair target or one of Projections: judged at
        // each use; finite, as Projections is.
        internal List<BoundType> Layers { get; } = [];

        // The instances of generic declarations with Constraints that its storage writes, in its formals, and the declarations its
        // storage names: what its storage's formation is judged over, once (StorageFormation). Nothing is mapped in from a component.
        internal List<BoundType> Instances { get; } = [];

        internal List<ComponentSummary> Components { get; } = [];

        // Its own sites and those of the summaries it reads, in the order met; a requiring check rests on the first.
        internal List<ComponentSite> Sites { get; } = [];

        internal List<ComponentLink> Links { get; } = [];

        // A site per stored Type of the declaration, reused across passes.
        internal ComponentSite?[] OwnSites { get; set; } = [];

        public void Rest()
        {
        }

        internal void Fail(Koto use) => this.Fail(use, null, null);

        internal void Fail(ICheckCause held) => this.Fail(held.Use, held.Next, held.ReentrySite);

        internal void Fail(Koto use, ICheckCause? next, ICheckCause? reentrySite)
        {
            if (!this.Error)
            {
                this.Error = true;
                this.Use = use;
                this.Next = next;
                this.ReentrySite = reentrySite;
            }
        }

        internal void AddInstance(BoundType type)
        {
            if (!this.Instances.Contains(type))
            {
                this.Instances.Add(type);
            }
        }

        internal void AddSite(ComponentSite site)
        {
            if (!this.Sites.Contains(site))
            {
                this.Sites.Add(site);
            }
        }

        internal void Reset(int epoch)
        {
            this.Epoch = epoch;
            this.ExcludesOwned = false;
            this.ExcludesTransferable = false;
            this.TransferableRaw = false;
            this.Error = false;
            this.Unresolved = false;
            this.Family = false;
            this.Projections.Clear();
            this.Layers.Clear();
            this.Instances.Clear();
            this.Components.Clear();
            this.Sites.Clear();
            this.Links.Clear();
        }
    }

    // A stored Type whose summary is unsupported (a projection family, the bound, the owner's option 2); one Unsupported_Kd at Use.
    private sealed class ComponentSite(List<ComponentSite> needed) : ICheckCause
    {
        public Koto Use { get; set; } = null!;

        public ICheckCause? Next => null;

        public ICheckCause? ReentrySite => null;

        internal bool Needed { get; set; }

        public void Rest()
        {
            if (!this.Needed)
            {
                this.Needed = true;
                needed.Add(this);
            }
        }
    }
}
